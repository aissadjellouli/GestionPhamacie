namespace Pharma.Domain.Ventes;

/// <summary>
/// Part d'une ligne de vente (2026-12-01, caisse en tiers payant Chifa) : part de l'organisme, part du patient (réductions déduites),
/// majoration Chifa de la ligne (répartition de <see cref="RegleMajorationChifa.RepartirParLigne"/>), produit « majorable 20 % » et
/// « exclu de la 10 % » (ligne remboursée seulement), ligne au-dessus du tarif de référence et écart payé par le patient.
/// Sommes des lignes = totaux de la vente (part de l'organisme, part du patient, majoration) ; le FAE reste au niveau de la facture.
/// </summary>
public sealed record PartLigneVente(decimal PartOrganisme, decimal PartPatient, decimal Majoration, bool Majorable20, bool Exclu10,
    bool AuDessusTarif, decimal EcartTarif);
