namespace Pharma.Shared;

// Historique des échanges entre officines (demande du titulaire du 2026-12-09, « go points 1 à 4 ») : totaux de la liste filtrée, historique
// d'un confrère avec le solde après chaque ligne, balance par produit, balance à une date (réponse de /balance/confreres).

/// <summary>Totaux du filtre de la liste : nombre d'échanges, boîtes et valeur données et reçues, écart (donné − reçu).</summary>
public sealed record TotauxEchangesDto(int Nombre, int BoitesDonnees, decimal ValeurDonnee, int BoitesRecues, decimal ValeurRecue, decimal Ecart);

/// <summary>Ligne de l'historique : Nature donne, recu, argent_recu ou argent_verse ; solde après la ligne (positif : le confrère vous doit).</summary>
public sealed record MouvementConfrereDto(DateTime Le, string Nature, string Reference, string? Detail, int? Boites, decimal Montant, decimal SoldeApres);

public sealed record HistoriqueConfrereDto(long ConfrereId, string Confrere, decimal SoldeDebut, PageDto<MouvementConfrereDto> Mouvements, decimal SoldeFin);

/// <summary>Balance d'un produit avec un confrère : boîtes et valeur données et reçues.</summary>
public sealed record BalanceProduitDto(long ConfrereId, string Confrere, long ProduitId, string Produit, int BoitesDonnees, decimal ValeurDonnee,
    int BoitesRecues, decimal ValeurRecue);

public sealed record BalanceParProduitDto(PageDto<BalanceProduitDto> Lignes, BalanceProduitDto Totaux);
