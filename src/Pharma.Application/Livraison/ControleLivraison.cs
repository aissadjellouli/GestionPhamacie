namespace Pharma.Application.Livraison;

/// <summary>Résultat du contrôle d'une livraison. Les écarts ne contiennent que des chemins relatifs : jamais de clé ni de chemin de clé.</summary>
public sealed record ResultatControleLivraison(bool Conforme, IReadOnlyList<string> Ecarts, int FichiersVerifies, bool Essai)
{
    public string Resume(int max = 10) => Conforme
        ? $"{FichiersVerifies} fichier(s) conformes au manifeste signé."
        : string.Join(" ; ", Ecarts.Take(max)) + (Ecarts.Count > max ? $" … (+{Ecarts.Count - max})" : "");
}

/// <summary>
/// Contrôle d'une livraison installée (lot S2) : le manifeste signé par l'éditeur est lu, puis chaque fichier des dossiers demandés doit
/// exister avec la taille et l'empreinte SHA-256 du manifeste ; un programme ou un script (.dll, .exe, .ps1…) absent du manifeste est un écart.
/// Les autres fichiers (configuration écrite sur le PC : appsettings.Https.json, appsettings.Production.json) ne sont pas contrôlés.
/// Limite assumée : un administrateur du PC peut modifier le contrôle lui-même ; c'est un frein, pas une barrière (docs/protection-du-code.md § 10).
/// </summary>
public static class ControleLivraison
{
    /// <summary>Extensions qui s'exécutent : une telle extension absente du manifeste, dans un dossier contrôlé, est refusée.</summary>
    public static readonly string[] ExtensionsExecutables =
        [".dll", ".exe", ".ps1", ".psm1", ".psd1", ".cmd", ".bat", ".vbs", ".js", ".msi", ".sys"];

    public static async Task<ResultatControleLivraison> ControlerAsync(string racine, IReadOnlyCollection<string> dossiers,
        IReadOnlyList<byte[]> clesPubliques, CancellationToken ct = default)
    {
        var fichierManifeste = Path.Combine(racine, ManifesteLivraison.NomManifeste);
        var fichierSignature = Path.Combine(racine, ManifesteLivraison.NomSignature);
        if (!File.Exists(fichierManifeste) || !File.Exists(fichierSignature))
            return new ResultatControleLivraison(false, [$"manifeste de livraison absent ({ManifesteLivraison.NomManifeste} et {ManifesteLivraison.NomSignature} à la racine de la livraison)"], 0, false);
        if (clesPubliques.Count == 0)
            return new ResultatControleLivraison(false, ["aucune clé publique de livraison dans ce programme : contrôle impossible"], 0, false);

        ManifesteLivraison manifeste;
        try
        {
            var contenu = await File.ReadAllBytesAsync(fichierManifeste, ct);
            var signature = Convert.FromBase64String((await File.ReadAllTextAsync(fichierSignature, ct)).Trim());
            manifeste = ManifesteLivraison.Lire(contenu, signature, clesPubliques);
        }
        catch (FormatException) { return new ResultatControleLivraison(false, ["signature du manifeste illisible"], 0, false); }
        catch (LivraisonInvalideException e) { return new ResultatControleLivraison(false, [e.Message], 0, false); }

        var ecarts = new List<string>();
        var verifies = 0;
        var parChemin = manifeste.Fichiers.ToDictionary(f => ManifesteLivraison.Normaliser(f.Chemin), StringComparer.OrdinalIgnoreCase);
        foreach (var dossier in dossiers)
        {
            var dir = Path.Combine(racine, dossier);
            var prefixe = ManifesteLivraison.Normaliser(dossier).TrimEnd('/') + "/";
            var attendus = parChemin.Values.Where(f => ManifesteLivraison.Normaliser(f.Chemin).StartsWith(prefixe, StringComparison.OrdinalIgnoreCase)).ToList();
            if (attendus.Count == 0) { ecarts.Add($"{dossier} : aucun fichier de ce dossier dans le manifeste"); continue; }
            foreach (var f in attendus)
            {
                ct.ThrowIfCancellationRequested();
                var chemin = Path.Combine(racine, ManifesteLivraison.Normaliser(f.Chemin).Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(chemin)) { ecarts.Add($"{f.Chemin} : fichier absent"); continue; }
                try
                {
                    await using var flux = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
                    if (flux.Length != f.Taille) { ecarts.Add($"{f.Chemin} : taille modifiée"); continue; }
                    var empreinte = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(flux, ct));
                    if (!string.Equals(empreinte, f.Sha256, StringComparison.OrdinalIgnoreCase)) { ecarts.Add($"{f.Chemin} : contenu modifié"); continue; }
                    verifies++;
                }
                catch (IOException e) { ecarts.Add($"{f.Chemin} : illisible ({e.GetType().Name})"); }
                catch (UnauthorizedAccessException) { ecarts.Add($"{f.Chemin} : accès refusé"); }
            }
            if (!Directory.Exists(dir)) continue;
            foreach (var present in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (!ExtensionsExecutables.Contains(Path.GetExtension(present), StringComparer.OrdinalIgnoreCase)) continue;
                var relatif = ManifesteLivraison.Normaliser(Path.GetRelativePath(racine, present));
                if (!parChemin.ContainsKey(relatif)) ecarts.Add($"{relatif} : fichier exécutable absent du manifeste");
            }
        }
        return new ResultatControleLivraison(ecarts.Count == 0, ecarts, verifies, manifeste.Essai);
    }

    /// <summary>
    /// Manifeste d'un dossier de livraison : tous les fichiers de la racine et de ses sous-dossiers, sauf le manifeste lui-même. Triés par chemin (octets identiques d'une fabrication à l'autre pour le même contenu, hors date).
    /// </summary>
    public static async Task<ManifesteLivraison> ConstruireAsync(string racine, bool essai, DateTime creeLeUtc, CancellationToken ct = default)
    {
        var fichiers = new List<FichierLivre>();
        foreach (var chemin in Directory.EnumerateFiles(racine, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var relatif = ManifesteLivraison.Normaliser(Path.GetRelativePath(racine, chemin));
            if (relatif is ManifesteLivraison.NomManifeste or ManifesteLivraison.NomSignature) continue;
            await using var flux = File.OpenRead(chemin);
            var taille = flux.Length;
            fichiers.Add(new FichierLivre(relatif, Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(flux, ct)), taille));
        }
        fichiers.Sort((a, b) => string.CompareOrdinal(a.Chemin, b.Chemin));
        return new ManifesteLivraison(ManifesteLivraison.VersionCourante, DateTime.SpecifyKind(creeLeUtc, DateTimeKind.Utc), essai, fichiers);
    }
}
