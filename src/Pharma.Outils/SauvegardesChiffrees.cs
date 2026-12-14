namespace Pharma.Outils;

/// <summary>
/// Sauvegardes chiffrées (script 251 de la base de l'officine) : les scripts de restauration ne les déchiffrent pas eux-mêmes (aucune clé ni
/// secret ne passe par eux). Fichier chiffré choisi, ou plus récent que la dernière sauvegarde en clair : arrêt AVANT toute action, avec la
/// commande de déchiffrement à lancer (Tracodex.Api.exe --dechiffrer-sauvegarde). Format repris de ChiffrementSauvegarde (Pharma.Application).
/// </summary>
public static class SauvegardesChiffrees
{
    public const string Extension = ".pochif";
    private static readonly byte[] Magique = "PHOSAV01"u8.ToArray();

    public static bool EstChiffre(string fichier)
    {
        if (fichier.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using var f = File.OpenRead(fichier);
            var debut = new byte[Magique.Length];
            return f.ReadAtLeast(debut, debut.Length, throwOnEndOfStream: false) == debut.Length && debut.AsSpan().SequenceEqual(Magique);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Sauvegarde chiffrée la plus récente du dossier (pharmacie_*.dump.pochif), ou null.</summary>
    public static FileInfo? PlusRecente(string dossier) =>
        Directory.Exists(dossier)
            ? new DirectoryInfo(dossier).GetFiles("pharmacie_*.dump" + Extension).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()
            : null;

    public static string MessageBase(string fichier) =>
        $"Sauvegarde chiffrée : {fichier}. Déchiffrez-la d'abord sur ce PC (clé USB de restauration, mot de passe ou code de secours) :{Environment.NewLine}"
        + $"  Tracodex.Api.exe --dechiffrer-sauvegarde \"{fichier}\" --cle <E:\\cle-restauration-….porest> --sortie <dossier sur ce PC>{Environment.NewLine}"
        + "puis relancez avec -Fichier \"<dossier>\\pharmacie_….dump\" (docs/mise-en-production.md, « Sauvegardes chiffrées »). Rien n'a été modifié.";

    public static string MessageGed(string source) =>
        $"Copie de la GED chiffrée : {source}. Déchiffrez-la d'abord sur ce PC :{Environment.NewLine}"
        + $"  Tracodex.Api.exe --dechiffrer-sauvegarde \"{source}\" --cle <E:\\cle-restauration-….porest> --sortie <dossier sur ce PC>{Environment.NewLine}"
        + "puis relancez avec -SourceGed \"<dossier>\" (docs/mise-en-production.md, « Sauvegardes chiffrées »). Rien n'a été modifié.";

    /// <summary>Vrai si le dossier (sous-dossiers compris) contient un document chiffré.</summary>
    public static bool GedChiffree(string source) =>
        Directory.Exists(source)
        && Directory.EnumerateFiles(source, "*" + Extension, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Any();
}
