using Pharma.Domain.Commun;

namespace Pharma.Domain.Stock;

/// <summary>
/// Mouvements de stock pendant le comptage d'une ligne d'inventaire (décision du titulaire du 2026-12-11, script 234). Un mouvement est
/// noté quand la ligne a déjà un compte (premier compte ou scan) et que l'inventaire est en cours ; il compte pour l'écart s'il a eu lieu
/// avant le dernier enregistrement du compte de la ligne (après, le stock théorique relu à cet enregistrement le contient déjà).
/// L'employé dit s'il avait compté les boîtes : sortie (vente, instance, échange donné…) de q boîtes dont c comptées : le compte retire c ;
/// entrée (retour client, réception…) de q boîtes dont c comptées : le compte ajoute q − c. Boîtes toutes identifiées : réponse
/// automatique (sortie : comptées si scannées dans ce comptage avant le mouvement ; entrée : comptées si scannées après).
/// </summary>
public static class RegleMouvementsComptage
{
    public const string Comptees = "comptees", NonComptees = "non_comptees", EnPartie = "en_partie";
    public const string ChampQuestions = "questions_comptage";

    /// <summary>Réponse de l'employé : nombre de boîtes comptées (oui : toutes, non : aucune, en partie : de 1 à q − 1).</summary>
    public static int NombreCompte(string? reponse, int? nombre, int quantite)
    {
        var q = Math.Abs(quantite);
        return reponse switch
        {
            Comptees => q,
            NonComptees => 0,
            EnPartie when nombre is { } n && n >= 1 && n < q => n,
            EnPartie => throw new RegleMetierException($"En partie : indiquez combien de boîtes vous aviez comptées (de 1 à {q - 1}).", "comptees"),
            _ => throw new RegleMetierException("Répondez : oui, non ou en partie.", "reponse")
        };
    }

    /// <summary>Correction du compte de la ligne pour un mouvement : sortie −comptées ; entrée q − comptées.</summary>
    public static int Correction(int quantite, int comptees) => quantite < 0 ? -comptees : quantite - comptees;

    /// <summary>Question posée à l'employé (sans jamais dire le stock du logiciel) ; heure locale de l'officine (HH:mm).</summary>
    public static string Question(int quantite, IReadOnlyCollection<string> types, string heure)
    {
        var q = Math.Abs(quantite);
        if (quantite > 0)
            return $"{q} boîte(s) de ce lot entrée(s) en stock pendant votre comptage (à {heure}) : les avez-vous comptées ?";
        var quoi = types.Count > 0 && types.All(t => t == "vente") ? "vendue(s)" : "sortie(s) du stock";
        return $"{q} boîte(s) de ce lot {quoi} pendant votre comptage (à {heure}) : les aviez-vous comptées ?";
    }
}
