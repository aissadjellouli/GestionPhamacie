using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Pharma.Shared.Vitrine;
using Pharma.Vitrine.Donnees;

namespace Pharma.Vitrine.Ingestion;

/// <summary>Demande d'ingestion telle que reçue (en-têtes bruts, corps en flux).</summary>
public sealed record DemandeIngestion(
    X509Certificate2? Certificat,
    string? EncodageContenu,
    string? Cle,
    string? Signature,
    string? Numero,
    string? Idempotence,
    long? LongueurAnnoncee,
    Stream Corps);

/// <summary>Réponse : Statut HTTP ; Code (ProblemDetails) ou Resultat (« applique », « deja_recu ») ; Erreurs de contenu (20 au plus).</summary>
public sealed record ResultatIngestion(int Statut, string Code, string? Detail = null, long? Numero = null, IReadOnlyList<string>? Erreurs = null)
{
    public bool Succes => Statut == 200;
    public static ResultatIngestion Refus(int statut, string code, string detail, IReadOnlyList<string>? erreurs = null) => new(statut, code, detail, null, erreurs);
}

/// <summary>
/// Réception d'un instantané (plan P0 § 6.1), contrôles dans l'ordre : certificat ⇒ taille ⇒ décompression bornée ⇒ clé connue ⇒
/// signature ⇒ JSON valide et format « vitrine-v1 » ⇒ numéro du corps = en-tête (et empreinte = Idempotency-Key) ⇒ genereLe dans la
/// fenêtre (5 min d'avance, 2 h de retard) ⇒ numéro &gt; dernier appliqué (même numéro et même empreinte : « deja_recu ») ⇒ contrôles de
/// contenu ⇒ écriture atomique ⇒ bascule en mémoire. Un seul instantané traité à la fois.
/// </summary>
public sealed class ServiceIngestion
{
    private readonly OptionsVitrine options;
    private readonly IReadOnlyList<ClePubliqueVitrine> cles;
    private readonly HashSet<string> empreintesClients;
    private readonly StockInstantanes stock;
    private readonly EtatCourant etat;
    private readonly TimeProvider horloge;
    private readonly ILogger<ServiceIngestion> journal;
    private readonly SemaphoreSlim verrou = new(1, 1);

    public ServiceIngestion(OptionsVitrine options, IReadOnlyList<ClePubliqueVitrine> cles, StockInstantanes stock, EtatCourant etat,
        TimeProvider horloge, ILogger<ServiceIngestion> journal)
    {
        this.options = options;
        this.cles = cles;
        this.stock = stock;
        this.etat = etat;
        this.horloge = horloge;
        this.journal = journal;
        empreintesClients = options.Ingestion.EmpreintesClients.Select(NormaliserEmpreinte).Where(e => e.Length == 64).ToHashSet(StringComparer.Ordinal);
    }

    public static string NormaliserEmpreinte(string empreinte) =>
        new string(empreinte.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();

    /// <summary>Vrai si le certificat client est présent, en cours de validité et épinglé (SHA-256 du certificat).</summary>
    public bool CertificatAccepte(X509Certificate2? certificat)
    {
        if (certificat is null || empreintesClients.Count == 0) return false;
        var maintenant = horloge.GetUtcNow().UtcDateTime;
        if (maintenant < certificat.NotBefore.ToUniversalTime() || maintenant > certificat.NotAfter.ToUniversalTime()) return false;
        return empreintesClients.Contains(Convert.ToHexStringLower(SHA256.HashData(certificat.RawData)));
    }

    public async Task<ResultatIngestion> RecevoirAsync(DemandeIngestion d, CancellationToken ct)
    {
        var r = await TraiterAsync(d, ct);
        if (r.Succes) journal.LogInformation("Instantané {Resultat} : numéro {Numero}", r.Code, r.Numero);
        else journal.LogWarning("Instantané refusé : {Statut} {Code} ({Detail})", r.Statut, r.Code, r.Detail);
        return r;
    }

    private async Task<ResultatIngestion> TraiterAsync(DemandeIngestion d, CancellationToken ct)
    {
        // 1. Certificat client épinglé
        if (!CertificatAccepte(d.Certificat))
            return ResultatIngestion.Refus(401, "certificat", "Certificat client absent, expiré ou non reconnu.");

        // 2. Taille (annoncée puis lue) ; 3. décompression bornée (bombe de compression)
        var ingestion = options.Ingestion;
        if (d.LongueurAnnoncee > ingestion.TailleCompresseeMaxOctets)
            return ResultatIngestion.Refus(413, "trop_gros", "Corps trop volumineux.");
        var encodage = (d.EncodageContenu ?? "").Trim().ToLowerInvariant();
        if (encodage is not ("" or "identity" or "gzip"))
            return ResultatIngestion.Refus(400, "format", "Encodage du contenu non pris en charge (gzip attendu).");
        byte[] json;
        try
        {
            var brut = await LireBorneAsync(d.Corps, ingestion.TailleCompresseeMaxOctets, ct);
            if (brut is null) return ResultatIngestion.Refus(413, "trop_gros", "Corps trop volumineux.");
            if (encodage == "gzip")
            {
                await using var gz = new GZipStream(new MemoryStream(brut, writable: false), CompressionMode.Decompress);
                var decompresse = await LireBorneAsync(gz, ingestion.TailleDecompresseeMaxOctets, ct);
                if (decompresse is null) return ResultatIngestion.Refus(413, "trop_gros", "Contenu décompressé trop volumineux.");
                json = decompresse;
            }
            else
            {
                if (brut.LongLength > ingestion.TailleDecompresseeMaxOctets) return ResultatIngestion.Refus(413, "trop_gros", "Contenu trop volumineux.");
                json = brut;
            }
        }
        catch (InvalidDataException)
        {
            return ResultatIngestion.Refus(400, "format", "Contenu gzip illisible.");
        }

        // 4. Clé connue ; 5. signature
        switch (SignatureInstantane.Verifier(json, d.Cle?.Trim(), d.Signature, cles))
        {
            case VerificationSignature.CleInconnue:
                return ResultatIngestion.Refus(403, "signature", "Clé de signature inconnue.");
            case VerificationSignature.SignatureInvalide:
                return ResultatIngestion.Refus(403, "signature", "Signature invalide.");
        }

        // 6. JSON valide et format
        if (!FormatAnnonce(json)) return ResultatIngestion.Refus(400, "format", "JSON invalide ou format autre que « vitrine-v1 ».");
        InstantaneVitrineV1 instantane;
        try { instantane = FormatVitrineV1.Lire(json); }
        catch (InstantaneIllisibleException e) { return ResultatIngestion.Refus(422, "contenu", "Contenu refusé.", [e.Message + " : propriété inconnue, manquante, nulle à tort ou de type invalide"]); }
        if (!FormatVitrineV1.EstCanonique(json, instantane))
            return ResultatIngestion.Refus(422, "contenu", "Contenu refusé.", ["forme non canonique (ordre, tri ou espaces)"]);

        // 7. Numéro du corps = en-tête ; empreinte = Idempotency-Key
        if (!long.TryParse(d.Numero, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var numeroEntete) || numeroEntete != instantane.Numero)
            return ResultatIngestion.Refus(400, "format", "Numéro de l'en-tête différent de celui du contenu.");
        var empreinte = SignatureInstantane.Empreinte(json);
        if (!string.Equals(d.Idempotence?.Trim(), empreinte, StringComparison.OrdinalIgnoreCase))
            return ResultatIngestion.Refus(400, "format", "Idempotency-Key différente de l'empreinte SHA-256 du contenu.");

        // 8. Fenêtre de temps (rejeu d'un ancien envoi refusé)
        var maintenant = horloge.GetUtcNow();
        if (instantane.GenereLe > maintenant.AddMinutes(ingestion.AvanceMaxMinutes) || instantane.GenereLe < maintenant.AddMinutes(-ingestion.RetardMaxMinutes))
            return ResultatIngestion.Refus(422, "contenu", "Contenu refusé.", ["genereLe : hors de la fenêtre acceptée"]);

        await verrou.WaitAsync(ct);
        try
        {
            // 9. Numéro croissant
            var courant = etat.Index;
            if (courant is not null)
            {
                if (instantane.Numero == courant.Numero && empreinte == courant.Empreinte)
                    return new ResultatIngestion(200, "deja_recu", null, instantane.Numero);
                if (instantane.Numero <= courant.Numero)
                    return ResultatIngestion.Refus(409, "numero_ancien", "Numéro inférieur ou égal au dernier appliqué.");
            }

            // 10. Contenu
            var erreurs = ControleContenu.Controler(instantane);
            if (erreurs.Count > 0) return ResultatIngestion.Refus(422, "contenu", "Contenu refusé.", erreurs);

            // 11. Écriture atomique ; 12. bascule
            var index = IndexVitrine.Construire(instantane, empreinte, options.Limites.RayonVoisinageKm);
            try { stock.Ecrire(instantane.Numero, json, d.Signature!.Trim()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                journal.LogError("Écriture de l'instantané {Numero} impossible : {Type}", instantane.Numero, e.GetType().Name);
                return ResultatIngestion.Refus(503, "disque", "Écriture impossible ; réessayer plus tard.");
            }
            etat.Basculer(index);
            return new ResultatIngestion(200, "applique", null, instantane.Numero);
        }
        finally
        {
            verrou.Release();
        }
    }

    /// <summary>JSON bien formé dont la racine porte « format » = « vitrine-v1 » (sinon 400 format).</summary>
    private static bool FormatAnnonce(byte[] json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("format", out var f) && f.ValueKind == JsonValueKind.String
                   && f.GetString() == FormatVitrineV1.Format;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Lit au plus « max » octets ; null si le flux en contient davantage.</summary>
    private static async Task<byte[]?> LireBorneAsync(Stream flux, long max, CancellationToken ct)
    {
        using var memoire = new MemoryStream();
        var tampon = new byte[81920];
        long total = 0;
        int n;
        while ((n = await flux.ReadAsync(tampon, ct)) > 0)
        {
            total += n;
            if (total > max) return null;
            memoire.Write(tampon, 0, n);
        }
        return memoire.ToArray();
    }

    /// <summary>
    /// Démarrage : charge le plus grand numéro dont la signature est valide (avec l'une des clés connues) et dont le contenu est
    /// conforme ; aucun : état indisponible (API publique en 503). La fenêtre de temps ne s'applique pas ici (instantané déjà accepté).
    /// </summary>
    public void ChargerAuDemarrage()
    {
        foreach (var (numero, lireJson, lireSignature) in stock.Lister())
        {
            try
            {
                var json = lireJson();
                if (!SignatureInstantane.VerifierAvecUneDes(json, lireSignature(), cles))
                {
                    journal.LogWarning("Instantané {Numero} sur disque ignoré : signature invalide", numero);
                    continue;
                }
                var instantane = FormatVitrineV1.Lire(json);
                if (instantane.Numero != numero || !FormatVitrineV1.EstCanonique(json, instantane) || ControleContenu.Controler(instantane).Count > 0)
                {
                    journal.LogWarning("Instantané {Numero} sur disque ignoré : contenu non conforme", numero);
                    continue;
                }
                etat.Basculer(IndexVitrine.Construire(instantane, SignatureInstantane.Empreinte(json), options.Limites.RayonVoisinageKm));
                journal.LogInformation("Instantané {Numero} chargé au démarrage", numero);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstantaneIllisibleException)
            {
                journal.LogWarning("Instantané {Numero} sur disque ignoré : {Type}", numero, e.GetType().Name);
            }
        }
        journal.LogWarning("Aucun instantané valide sur disque : service indisponible jusqu'au prochain envoi");
    }
}
