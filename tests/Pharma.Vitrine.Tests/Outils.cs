using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging.Abstractions;
using Pharma.Shared.Vitrine;
using Pharma.Vitrine;
using Pharma.Vitrine.Donnees;
using Pharma.Vitrine.Ingestion;

namespace Pharma.Vitrine.Tests;

/// <summary>Horloge réglable des tests.</summary>
public sealed class HorlogeFixe(DateTimeOffset depart) : TimeProvider
{
    public DateTimeOffset Maintenant { get; set; } = depart;
    public override DateTimeOffset GetUtcNow() => Maintenant;
    public void Avancer(TimeSpan duree) => Maintenant += duree;
}

/// <summary>Jeu de données fictif : wilayas 16 et 31, quelques communes, officines et gardes.</summary>
public static class Jeu
{
    /// <summary>Mardi 1er décembre 2026, 10:00 à Alger (09:00 UTC).</summary>
    public static readonly DateTimeOffset Mardi10h = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    public static ReferentielVitrineV1 Referentiel() => new("050-054",
        [new WilayaVitrineV1("16", "Alger", "الجزائر"), new WilayaVitrineV1("31", "Oran", "وهران")],
        [
            new CommuneVitrineV1(1601, "16", 1601, "Alger-Centre", "الجزائر الوسطى", 36.7764, 3.0586, false),
            new CommuneVitrineV1(1602, "16", 1601, "Sidi M'Hamed", "سيدي امحمد", 36.764, 3.055, false),
            new CommuneVitrineV1(1640, "16", null, "Rouiba", "الرويبة", 36.738, 3.281, false),
            new CommuneVitrineV1(1650, "16", null, "Commune lointaine", null, 36.5, 3.5, true),
            new CommuneVitrineV1(3101, "31", 3101, "Oran", "وهران", 35.6971, -0.6308, false),
        ]);

    /// <summary>Semaine type : dimanche à jeudi 08:00–12:30 et 14:00–19:00 ; samedi 08:00–12:00 ; vendredi fermé.</summary>
    public static List<JourVitrineV1> SemaineType() =>
        [.. new[] { 7, 1, 2, 3, 4 }.Select(j => new JourVitrineV1(j, [[480, 750], [840, 1140]])), new JourVitrineV1(6, [[480, 720]])];

    public static OfficineVitrineV1 Officine(string id, int commune = 1601, string nom = "Pharmacie Exemple", IReadOnlyList<JourVitrineV1>? semaine = null,
        IReadOnlyList<ExceptionVitrineV1>? exceptions = null, string feries = "ferme") =>
        new(id, nom, "12 rue Exemple", ["0210000000"], commune, feries, semaine ?? SemaineType(), exceptions ?? [],
            new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero));

    /// <summary>Identifiant public fictif valide (12 caractères [a-z2-7]) dérivé d'un numéro.</summary>
    public static string Id(int n)
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyz234567";
        var c = new char[12];
        for (var k = 11; k >= 0; k--) { c[k] = alphabet[n % 32]; n /= 32; }
        return new string(c);
    }

    public static InstantaneVitrineV1 Instantane(long numero = 1, DateTimeOffset? genereLe = null, IReadOnlyList<OfficineVitrineV1>? officines = null,
        IReadOnlyList<GardeVitrineV1>? gardes = null, string etat = "ouverte", IReadOnlyList<FerieVitrineV1>? feries = null, MentionsVitrineV1? mentions = null) =>
        new(FormatVitrineV1.Format, numero, genereLe ?? Mardi10h.AddMinutes(-5), etat, FormatVitrineV1.FuseauAlgerie, Referentiel(),
            feries ?? [new FerieVitrineV1(new DateOnly(2026, 12, 25), "Exemple férié", "عطلة", "Holiday")],
            officines ?? [Officine(Id(1)), Officine(Id(2), 1602, "Pharmacie Deux"), Officine(Id(3), 3101, "Pharmacie Oran")],
            gardes ?? [], mentions ?? MentionsVitrineV1.Vides);
}

/// <summary>Clés, certificats, envois signés.</summary>
public sealed class Cles : IDisposable
{
    public ECDsa Principale { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public ECDsa Secours { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public ECDsa Etrangere { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public static string Spki(ECDsa cle) => Convert.ToBase64String(cle.ExportSubjectPublicKeyInfo());
    public static string Id(ECDsa cle) => SignatureInstantane.IdentifiantCle(cle.ExportSubjectPublicKeyInfo());

    public IReadOnlyList<ClePubliqueVitrine> Connues() =>
        [ClePubliqueVitrine.Depuis(Spki(Principale), "principale"), ClePubliqueVitrine.Depuis(Spki(Secours), "secours")];

    public List<OptionsCle> Options() =>
        [new OptionsCle { Cle = Spki(Principale), Role = "principale" }, new OptionsCle { Cle = Spki(Secours), Role = "secours" }];

    public void Dispose()
    {
        Principale.Dispose();
        Secours.Dispose();
        Etrangere.Dispose();
    }

    public static byte[] Gzip(byte[] octets)
    {
        using var m = new MemoryStream();
        using (var gz = new GZipStream(m, CompressionLevel.SmallestSize, leaveOpen: true)) gz.Write(octets);
        return m.ToArray();
    }

    /// <summary>Certificat auto-signé (ECDSA P-256) avec clé privée utilisable par TLS sous Windows.</summary>
    public static X509Certificate2 Certificat(string nom, bool serveur = false)
    {
        using var cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var demande = new CertificateRequest("CN=" + nom, cle, HashAlgorithmName.SHA256);
        if (serveur)
        {
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(System.Net.IPAddress.Loopback);
            san.AddDnsName("localhost");
            demande.CertificateExtensions.Add(san.Build());
        }
        using var temp = demande.CreateSelfSigned(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), DateTimeOffset.UtcNow.AddYears(1));   // couvre l'horloge fixe des tests (2026-12-01) quel que soit le jour du lancement
        return X509CertificateLoader.LoadPkcs12(temp.Export(X509ContentType.Pfx), null);
    }

    public static string Empreinte(X509Certificate2 c) => Convert.ToHexStringLower(SHA256.HashData(c.RawData));
}

/// <summary>Contexte d'ingestion sans réseau : options, stock dans un dossier temporaire, service, certificat client épinglé.</summary>
public sealed class ContexteIngestion : IDisposable
{
    public Cles Cles { get; } = new();
    public string Dossier { get; } = Path.Combine(Path.GetTempPath(), "vitrine-tests-" + Guid.NewGuid().ToString("N"));
    public HorlogeFixe Horloge { get; } = new(Jeu.Mardi10h);
    public X509Certificate2 CertificatClient { get; } = Cles.Certificat("Central essai");
    public OptionsVitrine Options { get; }
    public EtatCourant Etat { get; private set; } = new();
    public ServiceIngestion Service { get; private set; }

    public ContexteIngestion()
    {
        Options = new OptionsVitrine { Dossier = Dossier, Ouverte = true };
        Options.Ingestion.EmpreintesClients.Add(Cles.Empreinte(CertificatClient));
        Service = Creer();
    }

    private ServiceIngestion Creer() =>
        new(Options, Cles.Connues(), new StockInstantanes(Dossier, Options.Ingestion.InstantanesGardes), Etat, Horloge, NullLogger<ServiceIngestion>.Instance);

    /// <summary>Simule un redémarrage : nouvel état vide, nouveau service, chargement depuis le disque.</summary>
    public void Redemarrer()
    {
        Etat = new EtatCourant();
        Service = Creer();
        Service.ChargerAuDemarrage();
    }

    public DemandeIngestion Demande(byte[] json, ECDsa? cle = null, string? numero = null, string? idempotence = null, bool gzip = true,
        string? signature = null, X509Certificate2? certificat = null, bool sansCertificat = false, string? cleId = null)
    {
        cle ??= Cles.Principale;
        var corps = gzip ? Cles.Gzip(json) : json;
        return new DemandeIngestion(sansCertificat ? null : certificat ?? CertificatClient, gzip ? "gzip" : null, cleId ?? Cles.Id(cle),
            signature ?? SignatureInstantane.Signer(json, cle), numero ?? FormatVitrineV1.Lire(json).Numero.ToString(System.Globalization.CultureInfo.InvariantCulture),
            idempotence ?? SignatureInstantane.Empreinte(json), corps.Length, new MemoryStream(corps));
    }

    public Task<ResultatIngestion> EnvoyerAsync(InstantaneVitrineV1 i, ECDsa? cle = null) =>
        Service.RecevoirAsync(Demande(FormatVitrineV1.Serialiser(i), cle), CancellationToken.None);

    public void Dispose()
    {
        Cles.Dispose();
        CertificatClient.Dispose();
        try { Directory.Delete(Dossier, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
