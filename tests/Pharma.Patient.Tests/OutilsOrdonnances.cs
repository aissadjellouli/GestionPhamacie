using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Pharma.Patient.Comptes;
using Pharma.Patient.Ordonnances;
using Pharma.Patient.Relais;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Tests;

/// <summary>Le central de l'essai : clés de signature, certificat client épinglé, appels signés du relais.</summary>
public sealed class CentralEssai : IDisposable
{
    /// <summary>Numéros croissants pour tout le processus des tests (les bases d'essai gardent le dernier numéro).</summary>
    private static long compteur = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public ECDsa Cle { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public ECDsa CleEtrangere { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public X509Certificate2 Certificat { get; } = Certificat_("Central essai");
    public X509Certificate2 CertificatEtranger { get; } = Certificat_("Autre central");
    public ClePubliqueRelais ClePublique { get; }
    public string CleId => ClePublique.Id;
    public string Empreinte => Convert.ToHexStringLower(SHA256.HashData(Certificat.RawData));

    public CentralEssai() => ClePublique = ClePubliqueRelais.Depuis(Convert.ToBase64String(Cle.ExportSubjectPublicKeyInfo()), "principale");

    public static long Numero() => Interlocked.Increment(ref compteur);

    /// <summary>Certificat auto-signé valable autour de l'heure réelle ET de l'heure fixe des tests.</summary>
    private static X509Certificate2 Certificat_(string nom, bool serveur = false)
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
        var debut = (DateTimeOffset.UtcNow < Chemins.Depart ? DateTimeOffset.UtcNow : Chemins.Depart).AddDays(-30);
        var fin = (DateTimeOffset.UtcNow > Chemins.Depart ? DateTimeOffset.UtcNow : Chemins.Depart).AddDays(30);
        using var temp = demande.CreateSelfSigned(debut, fin);
        return X509CertificateLoader.LoadPkcs12(temp.Export(X509ContentType.Pfx), null);
    }

    public static X509Certificate2 CertificatServeur() => Certificat_("localhost", serveur: true);

    /// <summary>Appel POST signé du canal « releve » ou « evenements ».</summary>
    public DemandeRelais Post(string route, object corps, DateTimeOffset maintenant, long? numero = null)
    {
        var octets = JsonSerializer.SerializeToUtf8Bytes(corps, corps.GetType(), JsonRelais.Options);
        return Signer("POST", route, octets, maintenant, numero ?? Numero());
    }

    public DemandeRelais Releve(DateTimeOffset maintenant, IEnumerable<long>? accuses = null, int limite = 100, long? numero = null) =>
        Post(SignatureRelais.RouteReleve, new DemandeReleveV1(SignatureRelais.Format, (accuses ?? []).ToList(), limite), maintenant, numero);

    public DemandeRelais Evenements(DateTimeOffset maintenant, params EvenementRelaisV1[] evenements) =>
        Post(SignatureRelais.RouteEvenements, new LotEvenementsV1(SignatureRelais.Format, evenements.ToList()), maintenant);

    public DemandeRelais Lecture(Guid ordonnanceId, int ordre, int n, DateTimeOffset maintenant) =>
        Signer("GET", SignatureRelais.RouteEnveloppe(ordonnanceId, ordre, n), [], maintenant, 0, 0);

    public DemandeRelais Signer(string methode, string chemin, byte[] corps, DateTimeOffset maintenant, long numero, long? numeroSigne = null)
    {
        var date = maintenant.ToUnixTimeSeconds();
        var signature = SignatureRelais.Signer(methode, chemin, numeroSigne ?? numero, date, corps, Cle);
        return new DemandeRelais(Certificat, methode, chemin, CleId, signature, numero.ToString(System.Globalization.CultureInfo.InvariantCulture),
            date.ToString(System.Globalization.CultureInfo.InvariantCulture), SignatureRelais.Empreinte(corps), corps);
    }

    public void Dispose()
    {
        Cle.Dispose();
        CleEtrangere.Dispose();
        Certificat.Dispose();
        CertificatEtranger.Dispose();
    }
}

/// <summary>Officine d'essai : clé ECDH P-256 (jamais utilisée pour déchiffrer ici) enregistrée dans l'annuaire du service.</summary>
public sealed record OfficineEssai(string Id, string ClePublique, string CleId, int CommuneId, string Wilaya)
{
    public static OfficineAdherenteV1 Adherente(string id, int communeId = 1601, string wilayaCode = "16", string wilayaNom = "Alger", string? cle = null) =>
        new(id, "Pharmacie " + id, "12 rue d'essai", communeId, "Alger-Centre", "الجزائر الوسطى", wilayaCode, wilayaNom, "الجزائر", cle ?? NouvelleClePublique());

    public static string NouvelleClePublique()
    {
        using var e = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var p = e.ExportParameters(false);
        var octets = new byte[65];
        octets[0] = 4;
        p.Q.X!.CopyTo(octets, 1);
        p.Q.Y!.CopyTo(octets, 33);
        return Base64Url(octets);
    }

    public static string Base64Url(byte[] octets) => Convert.ToBase64String(octets).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] DepuisBase64Url(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/') + "=");

    /// <summary>Enveloppe de FORME valide (le service ne déchiffre rien) : en-tête v1 pour cette clé, point éphémère valide, puis octets quelconques.</summary>
    public static byte[] Enveloppe(string cleId, int taille)
    {
        using var e = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var p = e.ExportParameters(false);
        var octets = new byte[taille];
        RandomNumberGenerator.Fill(octets);
        octets[0] = 1;
        Convert.FromHexString(cleId).CopyTo(octets, 1);
        octets[9] = 4;
        p.Q.X!.CopyTo(octets, 10);
        p.Q.Y!.CopyTo(octets, 42);
        return octets;
    }

    public static string CleIdDe(string clePublique) => EnveloppeV1.CleId(DepuisBase64Url(clePublique));
}

/// <summary>Vecteurs communs du format d'enveloppe v1 (docs/qarib-vecteurs-enveloppe-v1.json), partagés avec la PWA et l'officine.</summary>
public static class Vecteurs
{
    public static JsonElement Charger()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "docs", "qarib-vecteurs-enveloppe-v1.json");
            if (File.Exists(f)) return JsonDocument.Parse(File.ReadAllText(f)).RootElement.Clone();
        }
        throw new FileNotFoundException("docs/qarib-vecteurs-enveloppe-v1.json introuvable depuis " + AppContext.BaseDirectory);
    }
}
