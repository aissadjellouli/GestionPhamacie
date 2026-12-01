using System.Globalization;

namespace Pharma.Vitrine.Donnees;

/// <summary>
/// Instantanés gardés sur disque (plan P0 § 4.3) : « instantanes/vitrine-&lt;numero&gt;.json » (octets exacts reçus, décompressés) et
/// « vitrine-&lt;numero&gt;.sig » (signature base64). Écriture dans des fichiers temporaires vidés sur le disque, puis renommage : la
/// signature d'abord, le JSON ensuite (un JSON présent a toujours sa signature complète). Les N derniers sont gardés.
/// </summary>
public sealed class StockInstantanes
{
    private const string Prefixe = "vitrine-";
    private readonly string dossier;
    private readonly int gardes;

    public StockInstantanes(string dossierDonnees, int instantanesGardes)
    {
        dossier = Path.Combine(dossierDonnees, "instantanes");
        gardes = instantanesGardes;
    }

    public string Dossier => dossier;

    /// <summary>Écrit un instantané de façon atomique, puis supprime les plus anciens. IOException : disque plein ou interdit.</summary>
    public void Ecrire(long numero, ReadOnlySpan<byte> json, string signatureBase64)
    {
        Directory.CreateDirectory(dossier);
        var nom = Prefixe + numero.ToString(CultureInfo.InvariantCulture);
        var cheminJson = Path.Combine(dossier, nom + ".json");
        var sig = Path.Combine(dossier, nom + ".sig");
        var jeton = Guid.NewGuid().ToString("N");
        var tmpJson = cheminJson + "." + jeton + ".tmp";
        var tmpSig = sig + "." + jeton + ".tmp";
        try
        {
            EcrireVide(tmpJson, json);
            EcrireVide(tmpSig, System.Text.Encoding.ASCII.GetBytes(signatureBase64));
            File.Move(tmpSig, sig, overwrite: true);
            File.Move(tmpJson, cheminJson, overwrite: true);
        }
        finally
        {
            Supprimer(tmpJson);
            Supprimer(tmpSig);
        }
        Purger();
    }

    private static void EcrireVide(string chemin, ReadOnlySpan<byte> octets)
    {
        using var f = new FileStream(chemin, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough);
        f.Write(octets);
        f.Flush(flushToDisk: true);
    }

    /// <summary>Instantanés présents, du plus grand numéro au plus petit (octets et signature lus à la demande).</summary>
    public IEnumerable<(long Numero, Func<byte[]> Json, Func<string?> Signature)> Lister()
    {
        if (!Directory.Exists(dossier)) yield break;
        var numeros = new List<long>();
        foreach (var f in Directory.EnumerateFiles(dossier, Prefixe + "*.json"))
        {
            var milieu = Path.GetFileNameWithoutExtension(f)[Prefixe.Length..];
            if (long.TryParse(milieu, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0) numeros.Add(n);
        }
        foreach (var n in numeros.OrderDescending())
        {
            var nom = Path.Combine(dossier, Prefixe + n.ToString(CultureInfo.InvariantCulture));
            yield return (n, () => File.ReadAllBytes(nom + ".json"),
                () => File.Exists(nom + ".sig") ? File.ReadAllText(nom + ".sig", System.Text.Encoding.ASCII).Trim() : null);
        }
    }

    /// <summary>Garde les N plus grands numéros ; supprime aussi les fichiers temporaires abandonnés (arrêt brutal).</summary>
    public void Purger()
    {
        if (!Directory.Exists(dossier)) return;
        foreach (var (numero, _, _) in Lister().Skip(gardes))
        {
            var nom = Path.Combine(dossier, Prefixe + numero.ToString(CultureInfo.InvariantCulture));
            Supprimer(nom + ".json");
            Supprimer(nom + ".sig");
        }
        foreach (var tmp in Directory.EnumerateFiles(dossier, Prefixe + "*.tmp"))
            if (File.GetLastWriteTimeUtc(tmp) < DateTime.UtcNow.AddMinutes(-10)) Supprimer(tmp);
    }

    private static void Supprimer(string chemin)
    {
        try { if (File.Exists(chemin)) File.Delete(chemin); }
        catch (IOException) { /* repris à la prochaine purge */ }
        catch (UnauthorizedAccessException) { /* idem */ }
    }
}
