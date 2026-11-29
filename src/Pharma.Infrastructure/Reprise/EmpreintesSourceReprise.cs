using System.Data.Odbc;
using System.Security.Cryptography;
using Pharma.Application.Reprise;
using Pharma.Domain.Commun;
using Pharma.Domain.Reprise;

namespace Pharma.Infrastructure.Reprise;

/// <summary>
/// Empreinte SHA-256 des fichiers que la reprise va lire (rapport de reprise) : fichier CSV de la table, classeur .xlsx, ou fichier de base
/// désigné par la chaîne de connexion (.mdb, .dbf, SQLite…). Une source sans fichier (serveur, source ODBC déclarée) n'a pas d'empreinte :
/// l'entrée est gardée avec une empreinte vide, et le rapport le signale. Les fichiers sont ouverts en lecture seule, jamais modifiés ;
/// seul le nom du fichier (sans son dossier) est gardé.
/// </summary>
public sealed class EmpreintesSourceReprise : IFichiersSourceReprise
{
    public async Task<IReadOnlyList<FichierRapport>> EmpreintesAsync(string chaineConnexion, IReadOnlyList<(CibleReprise Cible, string Table)> tables,
        CancellationToken ct = default)
    {
        var deja = new Dictionary<string, (long Octets, string Sha256)>(StringComparer.OrdinalIgnoreCase);
        var resultat = new List<FichierRapport>();
        foreach (var (cible, table) in tables)
        {
            var code = RapportsReprise.Code(cible);
            var chemin = Chemin(chaineConnexion, table);
            if (chemin is null)
            {
                resultat.Add(new FichierRapport(code, table, null, null, null));
                continue;
            }
            if (!deja.TryGetValue(chemin, out var empreinte))
            {
                try
                {
                    empreinte = await Empreinte(chemin, ct);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new RegleMetierException($"Impossible de lire le fichier « {Path.GetFileName(chemin)} » pour en calculer l’empreinte : {e.Message}");
                }
                deja[chemin] = empreinte;
            }
            resultat.Add(new FichierRapport(code, table, Path.GetFileName(chemin), empreinte.Octets, empreinte.Sha256));
        }
        return resultat;
    }

    /// <summary>SHA-256 en minuscules (64 caractères hexadécimaux) et taille du fichier, lus en flux.</summary>
    internal static async Task<(long Octets, string Sha256)> Empreinte(string chemin, CancellationToken ct)
    {
        await using var flux = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(flux, ct);
        return (flux.Length, Convert.ToHexStringLower(hash));
    }

    /// <summary>Fichier lu pour cette table, ou null si la source n'est pas un fichier.</summary>
    internal static string? Chemin(string chaine, string table)
    {
        if (LecteurCsv.EstCsv(chaine, out var csv))
            return Directory.Exists(csv.Dossier)
                ? Directory.EnumerateFiles(csv.Dossier).FirstOrDefault(f => string.Equals(Path.GetFileName(f), table, StringComparison.OrdinalIgnoreCase))
                : null;
        if (LecteurExcel.EstExcel(chaine, out var xlsx)) return File.Exists(xlsx) ? xlsx : null;

        OdbcConnectionStringBuilder b;
        try { b = new OdbcConnectionStringBuilder(chaine); }
        catch (ArgumentException) { return null; }
        foreach (var cle in new[] { "Dbq", "Database", "Data Source", "DefaultDir" })
        {
            if (!b.TryGetValue(cle, out var v) || v?.ToString() is not { Length: > 0 } valeur) continue;
            valeur = valeur.Trim();
            if (File.Exists(valeur)) return valeur;
            if (Directory.Exists(valeur))
                return Directory.EnumerateFiles(valeur).FirstOrDefault(f =>
                    string.Equals(Path.GetFileName(f), table, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetFileNameWithoutExtension(f), table, StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }
}
