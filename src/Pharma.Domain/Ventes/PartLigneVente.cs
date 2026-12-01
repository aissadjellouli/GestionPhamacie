namespace Pharma.Domain.Ventes;

/// <summary>
/// Part d'une ligne de vente (2026-12-01, caisse en tiers payant Chifa) : part de l'organisme, part du patient (réductions déduites),
/// majoration Chifa de la ligne (répartition de <see cref="RegleMajorationChifa.RepartirParLigne"/>), produit « majorable 20 % » et
/// « exclu de la 10 % » (ligne remboursée seulement), ligne remboursée au-dessus du tarif de référence (hors SHP) et écart payé par le
/// patient ; EcartAuPrixChifa : ligne reprise d'un volet, l'écart est mesuré au prix Chifa (SHP compris).
/// Sommes des lignes = totaux de la vente (part de l'organisme, part du patient, majoration) ; le FAE reste au niveau de la facture.
/// </summary>
public sealed record PartLigneVente(decimal PartOrganisme, decimal PartPatient, decimal Majoration, bool Majorable20, bool Exclu10,
    bool AuDessusTarif, decimal EcartTarif, bool EcartAuPrixChifa = false);
