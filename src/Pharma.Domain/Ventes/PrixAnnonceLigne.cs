namespace Pharma.Domain.Ventes;

/// <summary>Ce que la caisse a fait du prix annoncé au patient pour une ligne d'un retrait Tracodex Qarib.</summary>
public static class PrixAnnonceStatut
{
    /// <summary>Prix annoncé appliqué (plus bas que le prix de la caisse).</summary>
    public const string Applique = "applique";
    /// <summary>Prix annoncé appliqué hors SHP : le SHP n'est jamais réduit.</summary>
    public const string HorsShp = "hors_shp";
    /// <summary>Prix de la caisse conservé : il est inférieur ou égal au prix annoncé.</summary>
    public const string CaisseInferieure = "caisse_inferieure";
    /// <summary>Prix de la caisse conservé : tiers payant, prix réglementé.</summary>
    public const string TiersPayant = "tiers_payant";
    /// <summary>Prix de la caisse conservé : produit remboursable, prix réglementé.</summary>
    public const string Remboursable = "remboursable";
    /// <summary>Prix de la caisse conservé : produit ou boîtes absents de la réservation.</summary>
    public const string HorsReservation = "hors_reservation";
    /// <summary>Prix de la caisse conservé : le serveur n'a pas pu relire les prix annoncés de la réservation.</summary>
    public const string NonVerifie = "non_verifie";
}

/// <summary>
/// Ligne du panier d'un retrait Qarib (Index : ordre des lignes) : prix annoncé (null si inconnu), prix de la caisse (par boîte), prix appliqué en moyenne par boîte,
/// boîtes concernées par le prix annoncé et statut (<see cref="PrixAnnonceStatut"/>).
/// </summary>
public sealed record PrixAnnonceLigne(int Index, long ProduitId, decimal? PrixAnnonce, decimal PrixCaisse, decimal PrixApplique, int Boites, string Statut);
