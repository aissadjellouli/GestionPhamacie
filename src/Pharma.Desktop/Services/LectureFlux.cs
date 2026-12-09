namespace Pharma.Desktop.Services;

/// <summary>Règles de l'écoute du flux d'événements du serveur (EcouteCaisse, 2026-11-29), sans réseau ni interface : testées à part.</summary>
public static class RegleEcoute
{
    public const string Route = "api/caisse/evenements";
    /// <summary>Sans aucune ligne pendant ce délai (le serveur en écrit une toutes les 15 s), la connexion est tenue pour morte.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan[] Attentes = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)];

    /// <summary>Attente avant la reprise n (0 : première) : 1, 2, 5, 10 puis 30 s, plus 0 à 1 s de hasard (les postes ne reviennent pas ensemble).</summary>
    public static TimeSpan AttenteAvant(int tentative) =>
        Attentes[Math.Clamp(tentative, 0, Attentes.Length - 1)] + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 1000));

    /// <summary>Ouvrir le flux pour cette session ? Employé connecté, ni super admin, ni Administration seulement (PC non autorisé).</summary>
    public static bool Ouvrable(bool connecte, bool superAdmin, bool administrationSeule) => connecte && !superAdmin && !administrationSeule;
}

/// <summary>
/// Lecture d'un flux « text/event-stream » ligne par ligne : « event: x » puis « data: n » puis une ligne vide donnent le signal « x ».
/// Commentaires (« : ok »), « retry » et la version de départ (« event: version ») ne donnent rien. Sorte inconnue : ignorée.
/// </summary>
public sealed class LectureFlux
{
    private static readonly HashSet<string> Sortes = new(StringComparer.Ordinal) { "attentes", "dispo", "compteurs", "reseau_dispo", "qarib_file", "qarib_relance", "confreres" };
    private string? evenement;

    public string? Lire(string ligne)
    {
        if (ligne.Length == 0)
        {
            var e = evenement;
            evenement = null;
            return e is not null && Sortes.Contains(e) ? e : null;
        }
        if (ligne.StartsWith(':')) return null;
        if (ligne.StartsWith("event:", StringComparison.Ordinal)) evenement = ligne[6..].Trim();
        return null;
    }
}
