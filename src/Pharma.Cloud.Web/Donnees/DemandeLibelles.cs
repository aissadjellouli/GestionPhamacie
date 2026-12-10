namespace Pharma.Cloud.Web.Donnees;

/// <summary>
/// Version légère, sous-lot 1f (script central 113) : premières demandes d'adhésion, écran de l'éditeur. Listes fermées (contraintes de la base) ;
/// une valeur hors liste est ignorée, jamais recopiée.
/// </summary>
public static class DemandeLibelles
{
    public const string Page = "/legeres/demandes";
    public const string RoutePiece = "/legeres/demandes/piece";

    /// <summary>États d'une demande reçue (ck de demande_premiere).</summary>
    public static readonly (string Cle, string Libelle)[] Etats =
        [("recue", "Reçue, à traiter"), ("legere_creee", "Officine légère créée"), ("suite_commerciale", "Suite commerciale"), ("refusee", "Refusée")];

    public static readonly (string Cle, string Libelle)[] Formules = [("legere", "Version légère"), ("complete", "Version complète")];

    /// <summary>États d'un lien (ck de demande_lien).</summary>
    public static readonly (string Cle, string Libelle)[] EtatsLien =
        [("actif", "Actif"), ("utilise", "Utilisé"), ("annule", "Annulé"), ("expire", "Échu"), ("bloque", "Bloqué (5 codes faux)")];

    /// <summary>Sort d'un courriel (lien, code).</summary>
    public static string Envoi(object? v) => (v as string) switch { "ok" => "parti", "echec" => "échec", "sans_reglage" => "aucun réglage", _ => "—" };

    /// <summary>Rubriques de la fenêtre d'une demande.</summary>
    public static readonly (string Cle, string Libelle)[] Rubriques =
        [("fiche", "Demande"), ("modifier", "Corriger"), ("piece", "Photo de l'agrément"), ("decider", "Décision"), ("effacer", "Effacer")];

    /// <summary>
    /// Indice de l'adresse e-mail montré au pharmacien sur la page publique (« p***@exemple.dz ») : première lettre et domaine, jamais l'adresse.
    /// Null si l'adresse n'a pas la forme attendue (la base la refuse alors).
    /// </summary>
    public static string? Indice(string? email)
    {
        var e = email?.Trim().ToLowerInvariant();
        var at = e?.IndexOf('@') ?? -1;
        if (e is null || at < 1 || at != e.LastIndexOf('@') || at == e.Length - 1) return null;
        var indice = $"{e[0]}***{e[at..]}";
        return indice.Length <= 80 ? indice : null;
    }
}
