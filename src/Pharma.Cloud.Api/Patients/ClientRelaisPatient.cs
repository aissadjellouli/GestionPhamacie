using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Pharma.Shared.Patient;

namespace Pharma.Cloud.Api.Patients;

/// <summary>Refus ou panne du service patient. Statut : code HTTP (0 : réseau, délai ou TLS) ; Code : code stable du ProblemDetails (jamais de donnée reçue).</summary>
public sealed class RelaisPatientException(int statut, string code) : Exception($"relais patient : {statut} {code}")
{
    public int Statut { get; } = statut;
    public string Code { get; } = code;

    /// <summary>Panne probablement passagère (réseau, 408, 429, 5xx) : le même appel peut être refait plus tard.</summary>
    public bool Transitoire => Statut is 0 or 408 or 429 or >= 500;
}

/// <summary>Appels du central vers le port de relais du service patient (contrat « qarib-relais-v1 »).</summary>
public interface IClientRelaisPatient
{
    Task<ReponseReleveV1> ReleverAsync(DemandeReleveV1 demande, CancellationToken ct);

    /// <summary>Un morceau d'enveloppe chiffrée ; null si le service ne l'a plus (effacé ou annulé : 404).</summary>
    Task<byte[]?> MorceauAsync(Guid ordonnance, int ordre, int n, CancellationToken ct);

    Task<ReponseEvenementsV1> EvenementsAsync(LotEvenementsV1 lot, CancellationToken ct);

    /// <summary>Un morceau de la pièce chiffrée d'une première demande (version légère, 1f) ; null s'il n'existe plus (404).</summary>
    Task<byte[]?> MorceauDemandeAsync(Guid demande, int n, CancellationToken ct);

    Task SanteAsync(CancellationToken ct);
}

/// <summary>
/// Client HTTPS du relais : certificat client du central (épinglé par le service), certificat TLS du service validé par le système ou épinglé (EmpreinteServeur),
/// signature ECDSA P-256 de chaque appel (voir <see cref="SignatureRelais"/>), numéro strictement croissant par canal (millisecondes depuis 1970, ou le précédent + 1),
/// clé d'idempotence = SHA-256 du corps. Un appel refait après une panne reçoit un NOUVEAU numéro : le service rend alors les mêmes éléments (relève) ou
/// reconnaît les événements déjà traités (identifiants). Le détail d'un refus n'est pas gardé.
/// </summary>
public sealed class ClientRelaisPatient(HttpClient http, CleSignatureRelais cle, TimeProvider temps) : IClientRelaisPatient, IDisposable
{
    private readonly Dictionary<string, long> derniers = new() { [SignatureRelais.CanalReleve] = 0, [SignatureRelais.CanalEvenements] = 0 };
    private readonly object verrou = new();
    // Un seul appel à la fois par canal : le service refuse un numéro plus ancien que le dernier traité (409 « numero_ancien »)
    private readonly Dictionary<string, SemaphoreSlim> canaux = new() { [SignatureRelais.CanalReleve] = new(1, 1), [SignatureRelais.CanalEvenements] = new(1, 1) };

    /// <summary>Client réel : certificat client du PFX, TLS 1.2 ou plus, empreinte du serveur épinglée si elle est donnée.</summary>
    public static ClientRelaisPatient Creer(OptionsRelaisPatient o, string? motDePasseCertificat, CleSignatureRelais cle, TimeProvider temps)
    {
        if (string.IsNullOrWhiteSpace(o.Adresse)) throw new InvalidOperationException("Patient:Relais:Adresse absente.");
        var fichier = string.IsNullOrWhiteSpace(o.CertificatClient) ? null : Environment.ExpandEnvironmentVariables(o.CertificatClient);
        if (fichier is null || !File.Exists(fichier))
            throw new InvalidOperationException("Patient:Relais:CertificatClient : fichier PFX du certificat client du central introuvable.");
        var certificat = X509CertificateLoader.LoadPkcs12FromFile(fichier, motDePasseCertificat);
        if (!certificat.HasPrivateKey) throw new InvalidOperationException("Patient:Relais:CertificatClient : le PFX ne contient pas de clé privée.");
        var epingle = Vitrine.ClientVitrine.NormaliserEmpreinte(o.EmpreinteServeur);
        var gestionnaire = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(15),
            AutomaticDecompression = DecompressionMethods.None,
            SslOptions = new SslClientAuthenticationOptions
            {
                ClientCertificates = [certificat],
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                RemoteCertificateValidationCallback = epingle is null ? null : (_, cert, _, _) => cert is not null && Vitrine.ClientVitrine.EmpreinteCertificat(cert) == epingle,
            },
        };
        return new ClientRelaisPatient(new HttpClient(gestionnaire, disposeHandler: true)
        {
            BaseAddress = new Uri(o.Adresse, UriKind.Absolute),
            Timeout = TimeSpan.FromSeconds(o.DelaiAppelSecondes),
            MaxResponseContentBufferSize = 16 * 1024 * 1024,
        }, cle, temps);
    }

    public Task<ReponseReleveV1> ReleverAsync(DemandeReleveV1 demande, CancellationToken ct) =>
        PosterAsync<ReponseReleveV1>(SignatureRelais.RouteReleve, SignatureRelais.CanalReleve, JsonSerializer.SerializeToUtf8Bytes(demande, JsonRelais.Options), ct);

    public Task<ReponseEvenementsV1> EvenementsAsync(LotEvenementsV1 lot, CancellationToken ct) =>
        PosterAsync<ReponseEvenementsV1>(SignatureRelais.RouteEvenements, SignatureRelais.CanalEvenements, JsonSerializer.SerializeToUtf8Bytes(lot, JsonRelais.Options), ct);

    public async Task<byte[]?> MorceauAsync(Guid ordonnance, int ordre, int n, CancellationToken ct)
    {
        var chemin = SignatureRelais.RouteEnveloppe(ordonnance, ordre, n);
        using var requete = Signee(HttpMethod.Get, chemin, 0, []);
        var (statut, corps) = await EnvoyerAsync(requete, ct);
        if (statut == 404) return null;
        if (statut != 200) throw new RelaisPatientException(statut, CodeDe(corps));
        return corps;
    }

    public async Task<byte[]?> MorceauDemandeAsync(Guid demande, int n, CancellationToken ct)
    {
        using var requete = Signee(HttpMethod.Get, SignatureRelais.RouteMorceauDemande(demande, n), 0, []);
        var (statut, corps) = await EnvoyerAsync(requete, ct);
        if (statut == 404) return null;
        if (statut != 200) throw new RelaisPatientException(statut, CodeDe(corps));
        return corps;
    }

    public async Task SanteAsync(CancellationToken ct)
    {
        using var requete = Signee(HttpMethod.Get, SignatureRelais.RouteSante, 0, []);
        var (statut, corps) = await EnvoyerAsync(requete, ct);
        if (statut != 200) throw new RelaisPatientException(statut, CodeDe(corps));
    }

    private async Task<T> PosterAsync<T>(string chemin, string canal, byte[] corps, CancellationToken ct)
    {
        byte[] octets;
        await canaux[canal].WaitAsync(ct);
        try
        {
            using var requete = Signee(HttpMethod.Post, chemin, ProchainNumero(canal), corps);
            var (statut, recu) = await EnvoyerAsync(requete, ct);
            if (statut != 200) throw new RelaisPatientException(statut, CodeDe(recu));
            octets = recu;
        }
        finally
        {
            canaux[canal].Release();
        }
        try
        {
            return JsonSerializer.Deserialize<T>(octets, JsonRelais.Options) ?? throw new RelaisPatientException(200, "reponse_vide");
        }
        catch (JsonException)
        {
            throw new RelaisPatientException(200, "reponse_illisible");
        }
    }

    private long ProchainNumero(string canal)
    {
        lock (verrou)
        {
            var numero = Math.Max(derniers[canal] + 1, temps.GetUtcNow().ToUnixTimeMilliseconds());
            derniers[canal] = numero;
            return numero;
        }
    }

    private HttpRequestMessage Signee(HttpMethod methode, string chemin, long numero, byte[] corps)
    {
        var date = temps.GetUtcNow().ToUnixTimeSeconds();
        var requete = new HttpRequestMessage(methode, chemin.TrimStart('/'));
        if (methode == HttpMethod.Post)
        {
            requete.Content = new ByteArrayContent(corps);
            requete.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        }
        requete.Headers.TryAddWithoutValidation(SignatureRelais.EnteteCle, cle.Id);
        requete.Headers.TryAddWithoutValidation(SignatureRelais.EnteteSignature, cle.Signer(methode.Method, chemin, numero, date, corps));
        requete.Headers.TryAddWithoutValidation(SignatureRelais.EnteteNumero, numero.ToString(CultureInfo.InvariantCulture));
        requete.Headers.TryAddWithoutValidation(SignatureRelais.EnteteDate, date.ToString(CultureInfo.InvariantCulture));
        requete.Headers.TryAddWithoutValidation(SignatureRelais.EnteteIdempotence, SignatureRelais.Empreinte(corps));
        return requete;
    }

    private async Task<(int Statut, byte[] Corps)> EnvoyerAsync(HttpRequestMessage requete, CancellationToken ct)
    {
        try
        {
            using var reponse = await http.SendAsync(requete, HttpCompletionOption.ResponseContentRead, ct);
            return ((int)reponse.StatusCode, await reponse.Content.ReadAsByteArrayAsync(ct));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or AuthenticationException && !ct.IsCancellationRequested)
        {
            // Réseau, délai ou TLS : ni adresse ni détail dans l'exception rendue
            throw new RelaisPatientException(0, e.GetType().Name);
        }
    }

    /// <summary>Code stable d'un ProblemDetails (borné à 80 caractères) ; jamais autre chose que ce code.</summary>
    private static string CodeDe(byte[] corps)
    {
        if (corps.Length == 0) return "vide";
        try
        {
            using var doc = JsonDocument.Parse(corps);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var nom in new[] { "code", "title" })
                    if (doc.RootElement.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { } s)
                        return s.Length <= 80 ? s : s[..80];
        }
        catch (JsonException)
        {
        }
        return "inconnu";
    }

    public void Dispose() => http.Dispose();
}
