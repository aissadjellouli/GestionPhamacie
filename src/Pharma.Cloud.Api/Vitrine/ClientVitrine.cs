using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Pharma.Shared.Vitrine;

namespace Pharma.Cloud.Api.Vitrine;

/// <summary>Instantané signé, prêt à partir : octets canoniques, empreinte SHA-256, clé et signature.</summary>
public sealed record InstantaneSigne(long Numero, DateTimeOffset GenereLe, string Etat, int NbOfficines, int NbGardes, byte[] Octets, string Empreinte,
    string CleId, string Signature);

/// <summary>
/// Issue d'un essai d'envoi. Resultat : « applique » | « deja_recu » (succès), « refuse » (4xx : pas de nouvel essai du même instantané),
/// « echec » (réseau, délai, 5xx, 408 ou 429 : reprise). Code : code d'erreur de la vitrine (ProblemDetails), sans donnée reçue.
/// </summary>
public sealed record ReponseVitrine(string Resultat, int? CodeHttp, string? Code, int DureeMs)
{
    public bool Succes => Resultat is "applique" or "deja_recu";
    public bool Definitif => Resultat == "refuse";
}

public interface IClientVitrine
{
    Task<ReponseVitrine> EnvoyerAsync(InstantaneSigne instantane, CancellationToken ct);
}

/// <summary>
/// Client du port d'ingestion de la vitrine (plan P0 § 6.1) : POST HTTPS avec le certificat client du central, corps gzip, en-têtes de
/// clé, signature, numéro et clé d'idempotence. Sens unique : seule la réponse HTTP (statut, résultat, code d'erreur) est lue. Le certificat
/// TLS de la vitrine est validé par le système, ou épinglé par son empreinte SHA-256 (réglage EmpreinteServeur).
/// </summary>
public sealed class ClientVitrine : IClientVitrine, IDisposable
{
    private readonly HttpClient http;

    public ClientVitrine(HttpClient http) => this.http = http;

    /// <summary>Client réel : certificat client chargé du PFX, TLS 1.2 ou plus, empreinte du serveur épinglée si elle est donnée.</summary>
    public static ClientVitrine Creer(OptionsPublicationVitrine o, string? motDePasseCertificat)
    {
        if (string.IsNullOrWhiteSpace(o.Adresse)) throw new InvalidOperationException("Vitrine:Publication:Adresse absente.");
        // Variables d'environnement admises dans le chemin (%PHARMA_CLOUD_DOSSIER%…), comme le dossier et le certificat de la vitrine
        var fichier = string.IsNullOrWhiteSpace(o.CertificatClient) ? null : Environment.ExpandEnvironmentVariables(o.CertificatClient);
        if (fichier is null || !File.Exists(fichier))
            throw new InvalidOperationException("Vitrine:Publication:CertificatClient : fichier PFX du certificat client du central introuvable.");
        var certificat = X509CertificateLoader.LoadPkcs12FromFile(fichier, motDePasseCertificat);
        if (!certificat.HasPrivateKey) throw new InvalidOperationException("Vitrine:Publication:CertificatClient : le PFX ne contient pas de clé privée.");
        var epingle = NormaliserEmpreinte(o.EmpreinteServeur);
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(15),
            AutomaticDecompression = DecompressionMethods.None,
            SslOptions = new SslClientAuthenticationOptions
            {
                ClientCertificates = [certificat],
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                RemoteCertificateValidationCallback = epingle is null ? null : (_, cert, _, _) => cert is not null && EmpreinteCertificat(cert) == epingle,
            },
        };
        return new ClientVitrine(new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = new Uri(o.Adresse, UriKind.Absolute),
            Timeout = TimeSpan.FromSeconds(o.DelaiEnvoiSecondes),
        });
    }

    public async Task<ReponseVitrine> EnvoyerAsync(InstantaneSigne i, CancellationToken ct)
    {
        var debut = Stopwatch.GetTimestamp();
        int Duree() => (int)Stopwatch.GetElapsedTime(debut).TotalMilliseconds;
        try
        {
            using var requete = new HttpRequestMessage(HttpMethod.Post, SignatureInstantane.RouteIngestion.TrimStart('/'))
            {
                Content = new ByteArrayContent(Compresser(i.Octets)),
            };
            requete.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            requete.Content.Headers.ContentEncoding.Add("gzip");
            requete.Headers.TryAddWithoutValidation(SignatureInstantane.EnteteCle, i.CleId);
            requete.Headers.TryAddWithoutValidation(SignatureInstantane.EnteteSignature, i.Signature);
            requete.Headers.TryAddWithoutValidation(SignatureInstantane.EnteteNumero, i.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture));
            requete.Headers.TryAddWithoutValidation(SignatureInstantane.EnteteIdempotence, i.Empreinte);
            using var reponse = await http.SendAsync(requete, HttpCompletionOption.ResponseHeadersRead, ct);
            var code = (int)reponse.StatusCode;
            var corps = await LireCorpsAsync(reponse, ct);
            if (reponse.IsSuccessStatusCode)
            {
                var resultat = CodeDe(corps, "resultat");
                return new ReponseVitrine(resultat is "deja_recu" ? "deja_recu" : "applique", code, null, Duree());
            }
            // 408 et 429 : transitoires, même instantané ressayé ; autre 4xx : refus définitif de CET instantané (alerte, pas de nouvel essai)
            var erreur = CodeDe(corps, "code") ?? CodeDe(corps, "title");
            return code is 408 or 429 or >= 500
                ? new ReponseVitrine("echec", code, erreur, Duree())
                : code is >= 400 and < 500
                    ? new ReponseVitrine("refuse", code, erreur, Duree())
                    : new ReponseVitrine("echec", code, erreur, Duree());   // 1xx ou 3xx : réponse inattendue, jamais prise pour un succès
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or AuthenticationException && !ct.IsCancellationRequested)
        {
            // Réseau, délai ou TLS : le détail de l'exception n'est pas gardé (aucune donnée reçue ni adresse dans le journal de base)
            return new ReponseVitrine("echec", null, e.GetType().Name, Duree());
        }
    }

    internal static byte[] Compresser(byte[] octets)
    {
        using var sortie = new MemoryStream();
        using (var gz = new GZipStream(sortie, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(octets);
        return sortie.ToArray();
    }

    /// <summary>Lit au plus 64 Kio de la réponse (un ProblemDetails est court) ; jamais davantage.</summary>
    private static async Task<byte[]> LireCorpsAsync(HttpResponseMessage reponse, CancellationToken ct)
    {
        await using var flux = await reponse.Content.ReadAsStreamAsync(ct);
        using var m = new MemoryStream();
        var tampon = new byte[4096];
        int n;
        while (m.Length < 65_536 && (n = await flux.ReadAsync(tampon, ct)) > 0) m.Write(tampon, 0, n);
        return m.ToArray();
    }

    private static string? CodeDe(byte[] corps, string propriete)
    {
        if (corps.Length == 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(corps);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(propriete, out var v) && v.ValueKind == JsonValueKind.String
                ? Borner(v.GetString()) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Borner(string? s) => s is null ? null : s.Length <= 80 ? s : s[..80];

    public static string? NormaliserEmpreinte(string? texte) =>
        string.IsNullOrWhiteSpace(texte) ? null : texte.Replace(":", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();

    public static string EmpreinteCertificat(X509Certificate certificat)
    {
        using var c2 = new X509Certificate2(certificat);
        return Convert.ToHexStringLower(SHA256.HashData(c2.RawData));
    }

    public void Dispose() => http.Dispose();
}
