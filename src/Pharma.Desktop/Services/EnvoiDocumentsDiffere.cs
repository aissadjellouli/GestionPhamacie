using System.IO;

namespace Pharma.Desktop.Services;

/// <summary>Revue n° 89 : envoi différé des documents gardés sur le poste, sans dépendre du client HTTP (testable).</summary>
public static class EnvoiDocumentsDiffere
{
    /// <summary>Champ des refus propres au document renvoyé par le serveur (même valeur que DeposerDocumentGed.ChampDocument).</summary>
    public const string ChampDocument = "document";

    /// <summary>
    /// Revue n° 89 : refus définitif de la GED = document trop gros (413), type de contenu refusé (415), ou refus marqué « document »
    /// par le serveur (400 ou 422 : type, nom, taille, contenu). Tout autre refus (autre règle métier, refus de la base, démonstration,
    /// requête coupée, panne, session, droits, serveur en veille) est réessayé à la prochaine connexion : le document n'est pas mis de côté.
    /// </summary>
    public static bool EstRefusDefinitif(int statut, string? champ) =>
        statut is 413 or 415 || (statut is 400 or 422 && champ == ChampDocument);

    /// <summary>
    /// Revue n° 89 : envoi des documents d'un dossier par la fonction donnée. Refus définitif : le fichier est mis de côté dans
    /// <paramref name="refuses"/> et la suite continue ; panne : arrêt (réessayé à la prochaine connexion) ; fichier illisible
    /// (ouvert ailleurs, droits) : ignoré cette fois.
    /// </summary>
    public static async Task<(int Envoyes, List<string> Refuses, bool Panne)> EnvoyerDossierAsync(string dossier, string refuses,
        Func<string, byte[], Task<(string? Erreur, bool RefusDefinitif)>> deposer)
    {
        var (envoyes, ecartes) = (0, new List<string>());
        foreach (var f in Directory.EnumerateFiles(dossier).ToList())
        {
            byte[] contenu;
            try { contenu = await File.ReadAllBytesAsync(f); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }   // ouvert ailleurs, droits : plus tard
            if (contenu.Length == 0) continue;
            var (erreur, refusDefinitif) = await deposer(Path.GetFileName(f), contenu);
            if (erreur is not null && !refusDefinitif) return (envoyes, ecartes, true);   // serveur injoignable : réessayé à la prochaine connexion
            try
            {
                if (erreur is null) { File.Delete(f); envoyes++; continue; }
                Directory.CreateDirectory(refuses);
                var cible = Path.Combine(refuses, Path.GetFileName(f));
                if (File.Exists(cible)) cible = Path.Combine(refuses, $"{Path.GetFileNameWithoutExtension(f)} ({DateTime.Now:yyyyMMdd-HHmmss}){Path.GetExtension(f)}");
                File.Move(f, cible);
                ecartes.Add($"{Path.GetFileName(f)} : {erreur}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return (envoyes, ecartes, false);
    }
}
