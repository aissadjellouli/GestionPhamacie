namespace Pharma.Shared;

// Vente en instance d'ordonnance (script 229, décisions du titulaire du 2026-12-09, V1 à V4, Q1 à Q6)

/// <summary>Boites : boîtes identifiées scannées (Data Matrix ou étiquette de la pharmacie), gardées avec la ligne d'instance (script 234).
/// RaisonLot : raison du lot servi quand un lot plus ancien est en stock, comme à la vente (script 238).</summary>
public sealed record LignePriseInstanceRequete(long ProduitId, long LotId, int Quantite, IReadOnlyList<long>? Boites = null, string? RaisonLot = null);

/// <summary>Prise : patient, lignes du panier, délai (nouvelle instance), instance où ajouter (facultatif), nouvelle instance forcée.</summary>
/// RepriseAttenteId : vente en attente reprise par ce poste dont le panier est pris en instance ; supprimée par le serveur dans la
/// transaction de la prise (correction du 2026-12-11 : sinon elle réapparaissait et ses boîtes pouvaient sortir deux fois).
public sealed record PriseInstanceRequete(long PatientId, IReadOnlyList<LignePriseInstanceRequete> Lignes, int? DelaiJours, long? InstanceId,
    bool Nouvelle, string? Commentaire, long? RepriseAttenteId = null);

public sealed record PriseInstanceDto(long InstanceId, string Numero, bool Nouvelle, decimal Valeur, DateOnly DateLimite);

public sealed record LigneInstanceDto(long Id, long ProduitId, string Produit, long LotId, string NumeroLot, DateOnly Peremption, int Quantite,
    decimal PrixUnitaire, DateTime PriseLe, string? Sort, string? MotifSort);

/// <summary>Instance : JoursRestants (négatif : délai dépassé de tant de jours), valeur à la prise.</summary>
public sealed record InstanceDto(long Id, string Numero, long PatientId, string Patient, string Statut, DateOnly DateLimite, int JoursRestants,
    int Prolongations, decimal Valeur, int Boites, DateTime CreeLe, long EmployeId, string Employe, string? Commentaire, string? MotifCloture,
    DateTime? ClotureLe, long? VenteId, string? VenteNumero, IReadOnlyList<LigneInstanceDto> Lignes);

/// <summary>Liste : page et totaux (encours du filtre et de toute l'officine, instances ouvertes et échues).</summary>
public sealed record PageInstancesDto(PageDto<InstanceDto> Instances, decimal EncoursFiltre, decimal EncoursTotal, int Ouvertes, int Echues);

public sealed record SituationInstancesPatientDto(int Ouvertes, decimal Encours, IReadOnlyList<InstanceDto> Instances);

/// <summary>TiersPayantResteOrdonnance (script 232) : tiers payant sur la délivrance d'un reste d'ordonnance, désactivé par défaut.</summary>
public sealed record ReglagesInstanceDto(int InstancesMaxParPatient, decimal MontantMaxParPatient, int DureeMaxJours, bool TiersPayantAvantOrdonnance,
    bool TiersPayantResteOrdonnance = false);

public sealed record ProlongationInstanceRequete(int Jours);

public sealed record MotifInstanceRequete(string? Motif);

/// <summary>Médicament rendu : lignes intactes (remises en stock si non périmées), motif des autres.</summary>
public sealed record RenduInstanceRequete(IReadOnlyList<long> LignesIntactes, string? Motif);

// ---- Reste d'ordonnance à délivrer (script 231, lot 3b) ----

/// <summary>Produit de l'ordonnance délivré en partie : boîtes prescrites (les boîtes délivrées sont celles du panier).</summary>
public sealed record PrescritDto(long ProduitId, int QuantitePrescrite);

/// <summary>Reste d'ordonnance : Restant = prescrit − délivré ; médecin et date de l'ordonnance d'origine pour la délivrance suivante.</summary>
public sealed record ResteOrdonnanceDto(long Id, long PatientId, string Patient, long ProduitId, string Produit, int QuantitePrescrite,
    int QuantiteDelivree, int Restant, string Statut, DateTime CreeLe, DateOnly DatePrescription, string? NumeroOrdonnance, long? MedecinId,
    string? Medecin, string? MedecinWilaya, string VenteNumero, string? MotifCloture, DateTime? ClotureLe, DateTime? DerniereDelivrance);

public sealed record MotifResteRequete(string? Motif);

// ---- Délivrance sur une ancienne ordonnance du patient (script 233, décisions du titulaire du 2026-12-09, A1 à A4) ----

/// <summary>Produit de l'ancienne ordonnance : Quantite délivrée à l'origine (maximum de la nouvelle délivrance) ; Raison si non délivrable.</summary>
public sealed record ProduitAncienneOrdonnanceDto(long ProduitId, string Produit, int Quantite, bool Delivrable, string? Raison);

/// <summary>Ancienne ordonnance proposée à la Caisse : date, médecin, n°, vente d'origine, produits, compteur et maximum (vide : sans maximum).</summary>
public sealed record AncienneOrdonnanceDto(long Id, long PatientId, DateOnly DatePrescription, string? Numero, long? MedecinId, string? Medecin,
    bool Image, string VenteOrigine, DateTime VenteLe, IReadOnlyList<ProduitAncienneOrdonnanceDto> Produits, int Delivrances, int? DelivrancesMax,
    bool MaximumAtteint, DateTime? DerniereDelivrance);

/// <summary>Réglages du titulaire : âge maximal (mois) et maximum de délivrances sur une même ancienne ordonnance (vide : sans maximum).</summary>
public sealed record ReglagesAncienneOrdonnanceDto(int AgeMaxMois, int? DelivrancesMax);

/// <summary>Ancienne ordonnance rattachée au panier, gardée avec une vente en attente et rendue à la reprise (rien n'est perdu).</summary>
public sealed record AncienneOrdonnanceAttenteDto(long OrdonnanceId, DateOnly DatePrescription, string? Medecin, string? Numero, string VenteOrigine,
    IReadOnlyList<long> Produits);
