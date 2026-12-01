using System.Globalization;

namespace Pharma.Cloud.Web.Donnees;

/// <summary>
/// Tracodex Qarib (vitrine publique), lot C3 : libellés et règles pures des écrans de l'éditeur (listes fermées, jamais saisies).
/// Les motifs sont ceux de cloud_vitrine_evaluer (script central 080) ; les résultats d'envoi sont ceux de vitrine_envoi_essai.
/// </summary>
public static class VitrineLibelles
{
    /// <summary>Route de l'écran d'accueil (tableau) ; les autres écrans en dépendent : /vitrine/officines, /exclusions, /chartes, /feries, /envois, /cles.</summary>
    public const string Page = "/vitrine";

    /// <summary>Motifs de publication d'une officine (« publiee » ou le premier motif de retrait), dans l'ordre d'affichage, avec leur libellé.</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Motifs =
    [
        ("publiee", "Publiée"),
        ("sans_accord", "Sans accord du titulaire"),
        ("charte_ancienne", "Charte récente non acceptée"),
        ("charte_incoherente", "Accord incohérent avec la charte"),
        ("fiche_incomplete", "Fiche incomplète (nom, adresse ou téléphone)"),
        ("sans_commune", "Commune non renseignée"),
        ("donnees_invalides", "Données invalides (horaires, téléphone…)"),
        ("silencieuse", "Silencieuse (aucun envoi récent)"),
        ("exclue", "Exclue par l'éditeur"),
        ("resiliee", "Officine partie"),
    ];

    /// <summary>Résultats d'un essai d'envoi à la vitrine.</summary>
    private static readonly Dictionary<string, string> Resultats = new()
    {
        ["applique"] = "Appliqué", ["deja_recu"] = "Déjà reçu", ["refuse"] = "Refusé par la vitrine", ["echec"] = "Échec (vitrine injoignable)",
    };

    public static string LibelleMotif(string? cle) => Motifs.FirstOrDefault(m => m.Cle == cle).Libelle ?? cle ?? "—";

    /// <summary>Classe de la pastille d'un motif (charte : ok, attention, urgent) : publiée en vert, retrait par l'éditeur ou officine partie en rouge, autres motifs en ambre.</summary>
    public static string ClassePastille(string? cle) => cle switch { "publiee" => "ok", "exclue" or "resiliee" => "urgent", _ => "attention" };

    public static bool MotifConnu(string? cle) => Motifs.Any(m => m.Cle == cle);

    public static string LibelleResultat(string? cle) => cle is not null && Resultats.TryGetValue(cle, out var l) ? l : cle ?? "—";

    /// <summary>Instantané envoyé : « ouverte » (officines publiées) ou « fermee » (interrupteur coupé : aucune officine).</summary>
    public static string LibelleEtatInstantane(string? etat) => etat switch { "ouverte" => "ouvert", "fermee" => "fermé", _ => etat ?? "—" };

    public static string LibelleRole(string? role) => role switch { "principale" => "Principale", "secours" => "Secours", _ => role ?? "—" };

    /// <summary>Statut d'une exclusion : en cours ou levée.</summary>
    public static string LibelleExclusion(bool levee) => levee ? "Levée" : "En cours";

    /// <summary>Filtre d'état des exclusions (liste fermée) : « active », « levee » ou null (toutes).</summary>
    public static string? EtatExclusion(string? etat) => etat is "active" or "levee" ? etat : null;

    /// <summary>Année demandée d'une liste de jours fériés : 2000 à 2100, sinon null (année courante d'Algérie).</summary>
    public static int? Annee(int? annee) => annee is >= 2000 and <= 2100 ? annee : null;

    /// <summary>Jour saisi (AAAA-MM-JJ) ; null si illisible (la base refuse alors avec « jour »).</summary>
    public static DateOnly? Jour(string? texte) =>
        DateOnly.TryParseExact(texte?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var j) ? j : null;

    /// <summary>Entier saisi (chiffres seuls) ; null si illisible (la base refuse alors avec le statut du champ).</summary>
    public static int? Entier(string? texte) =>
        int.TryParse(texte?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Clé publique abrégée pour le tableau (début et fin) ; la clé entière reste dans l'infobulle.</summary>
    public static string CleAbregee(string? cle) => cle is { Length: > 24 } ? cle[..12] + "…" + cle[^8..] : cle ?? "—";
}
