using System.Text.RegularExpressions;
using Pharma.Application.Ordonnances;

namespace Pharma.Infrastructure.Ordonnances;

/// <summary>
/// Images d'ordonnances dans un dossier du serveur (réglage Ordonnances:Dossier), à inclure dans la sauvegarde.
/// Le nom de fichier est généré ici : un jeton reçu du poste n'est accepté que s'il a exactement cette forme.
/// </summary>
public sealed partial class StockageOrdonnancesFichiers(string dossier) : IStockageOrdonnances
{
    public async Task<string> EnregistrerAsync(byte[] contenu, string extension, CancellationToken ct = default)
    {
        Directory.CreateDirectory(dossier);
        var jeton = $"{Guid.NewGuid():N}.{extension}";
        await File.WriteAllBytesAsync(Path.Combine(dossier, jeton), contenu, ct);
        return jeton;
    }

    public bool Existe(string jeton) => Jeton().IsMatch(jeton) && File.Exists(Path.Combine(dossier, jeton));

    /// <summary>Le jeton est contrôlé avant tout accès au disque : aucun chemin fourni par l'appelant n'est jamais lu.</summary>
    public async Task<byte[]?> LireAsync(string jeton, CancellationToken ct = default)
    {
        if (!Jeton().IsMatch(jeton)) return null;
        try { return await File.ReadAllBytesAsync(Path.Combine(dossier, jeton), ct); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    [GeneratedRegex("^[0-9a-f]{32}\\.(jpg|png)$")]
    private static partial Regex Jeton();
}
