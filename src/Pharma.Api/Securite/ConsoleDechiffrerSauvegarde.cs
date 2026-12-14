using System.Text;
using Pharma.Application.Sauvegardes;
using Pharma.Domain.Commun;

namespace Pharma.Api.Securite;

/// <summary>
/// Restauration SANS l'application (procédure « Sauvegardes chiffrées » de docs/mise-en-production.md) : déchiffre une sauvegarde de la
/// base ou la copie de la GED avant restaurer_pharmacie.ps1 ou basculer-pc-secours.ps1, qui refusent les fichiers chiffrés.
///   Tracodex.Api.exe --dechiffrer-sauvegarde &lt;fichier .dump.pochif | dossier GED&gt; --cle &lt;fichier .porest&gt; --sortie &lt;dossier du serveur&gt;
/// Le mot de passe ou le code de secours est tapé (saisie masquée), jamais passé en argument. Chaque fichier est déchiffré ENTIER et
/// contrôlé (AES-GCM) avant d'apparaître sous son nom ; un fichier altéré n'est jamais écrit. Rien n'est supprimé ni remplacé par un
/// fichier plus ancien. Aucune base n'est touchée : la restauration reste à faire par les scripts.
/// </summary>
public static class ConsoleDechiffrerSauvegarde
{
    public const string Argument = "--dechiffrer-sauvegarde";

    public static bool Concerne(string[] args) => args.Contains(Argument);

    public static int Executer(string[] args, Func<string, string>? lireSecret = null)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var source = Valeur(args, Argument);
        var fichierCle = Valeur(args, "--cle");
        var sortie = Valeur(args, "--sortie");
        if (source is null || fichierCle is null || sortie is null || (!File.Exists(source) && !Directory.Exists(source)) || !File.Exists(fichierCle))
            return Echec("Usage : Tracodex.Api.exe --dechiffrer-sauvegarde <fichier .dump.pochif ou dossier GED> --cle <fichier .porest> --sortie <dossier sur le serveur>");
        try
        {
            var secret = (lireSecret ?? LireSecret)("Mot de passe de la clé de restauration, ou code de secours (feuille imprimée) : ");
            using var cle = CleRestauration.Ouvrir(File.ReadAllBytes(fichierCle), secret);
            Console.WriteLine($"Clé ouverte avec le {(cle.SecretUtilise == CleRestauration.CodeSecours ? "code de secours" : "mot de passe")} (empreinte {CleRestauration.EmpreinteCourte(cle.Empreinte)}).");
            Directory.CreateDirectory(sortie);
            if (File.Exists(source))
            {
                var cible = Path.Combine(sortie, Path.GetFileName(ChiffrementSauvegarde.NomEnClair(source)));
                if (File.Exists(cible)) return Echec($"{cible} existe déjà : rien n'est remplacé. Choisissez un autre dossier --sortie.");
                ChiffrementSauvegarde.DechiffrerFichier(source, cible, cle.ClePrivee);
                Console.WriteLine($"Sauvegarde déchiffrée et intégrité vérifiée : {cible}");
                return 0;
            }
            var (dechiffres, copies, refuses) = (0, 0, new List<string>());
            foreach (var f in Directory.EnumerateFiles(source, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                if (f.EndsWith(".partiel", StringComparison.OrdinalIgnoreCase)) continue;
                var chiffre = ChiffrementSauvegarde.EstChiffre(f);
                var cible = Path.Combine(sortie, Path.GetRelativePath(source, chiffre ? ChiffrementSauvegarde.NomEnClair(f) : f));
                var date = File.GetLastWriteTimeUtc(f);
                if (File.Exists(cible) && File.GetLastWriteTimeUtc(cible) >= date) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(cible)!);
                try
                {
                    if (chiffre) { ChiffrementSauvegarde.DechiffrerFichier(f, cible, cle.ClePrivee); dechiffres++; }
                    else { File.Copy(f, cible, overwrite: true); copies++; }
                    File.SetLastWriteTimeUtc(cible, date);
                }
                catch (RegleMetierException) { refuses.Add(Path.GetRelativePath(source, f)); }
            }
            Console.WriteLine($"GED : {dechiffres} document(s) déchiffré(s) et vérifié(s), {copies} document(s) en clair recopié(s) dans {sortie}.");
            if (refuses.Count == 0) return 0;
            Console.Error.WriteLine($"{refuses.Count} document(s) altéré(s) ou d'une autre clé, NON écrit(s) : {string.Join(", ", refuses.Take(20))}");
            return 2;
        }
        catch (RegleMetierException e) { return Echec(e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Echec(e.Message); }
    }

    private static string? Valeur(string[] args, string nom)
    {
        var i = Array.IndexOf(args, nom);
        return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
    }

    private static int Echec(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    /// <summary>Saisie masquée (sauf entrée redirigée).</summary>
    private static string LireSecret(string invite)
    {
        Console.Write(invite);
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var sb = new StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(intercept: true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; continue; }
            if (!char.IsControl(k.KeyChar)) sb.Append(k.KeyChar);
        }
        Console.WriteLine();
        return sb.ToString();
    }
}
