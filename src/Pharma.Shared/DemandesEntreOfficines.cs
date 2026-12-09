namespace Pharma.Shared;

// Lot 2c (« go lot 2c » du 2026-12-09, script central 109) : demande d'un produit à une officine du groupe, par le central.
// Échanges entre l'API de l'officine et le central (routes /api/v1/confreres) ; jamais de donnée du patient.

/// <summary>Officine du groupe du titulaire à qui demander un produit.</summary>
public sealed record OfficineGroupeDto(Guid OfficineId, string Nom, string? Telephone, string? WilayaCode, string? Commune);

/// <summary>Ligne d'une demande : produit (nom, n° d'enregistrement, code-barres) et quantité ; rang donné par le central (1, 2…).</summary>
public sealed record LigneDemandeOfficineDto(int Rang, string Produit, string? NumEnregistrement, string? CodeBarre, int Quantite);

/// <summary>Envoi d'une demande : n° DEM de l'officine qui demande (idempotence), nom de l'employé, patient qui attend ou revient.</summary>
public sealed record EnvoiDemandeOfficineDto(Guid Destinataire, string Numero, string Employe, bool PatientAttend, List<LigneDemandeOfficineDto> Lignes);

/// <summary>Résultat d'une écriture au central : statut stable (ok, destinataire, indisponible_rs4, hors_groupe, inconnu, fige…).</summary>
public sealed record ReponseDemandeOfficineDto(string Statut, Guid? DemandeId = null);

/// <summary>Quantité accordée par l'officine destinataire pour une ligne (0 : refusée pour cette ligne).</summary>
public sealed record QuantiteAccordeeDto(int Rang, int Quantite);

/// <summary>Lot remis par l'officine destinataire (échange donné) : rang de la ligne, n° de lot, péremption, boîtes.</summary>
public sealed record LotRemisDto(int Rang, string Lot, DateOnly Peremption, int Quantite);

/// <summary>Demande vue par une officine : « recue » (elle est la destinataire) ou « envoyee » ; l'autre officine (nom, téléphone, wilaya).</summary>
public sealed record DemandeOfficineDto(string Sens, Guid Id, string Numero, Guid OfficineId, string OfficineNom, string? OfficineTelephone,
    string? OfficineWilaya, string Employe, bool PatientAttend, List<LigneDemandeOfficineDto> Lignes, string Etat, string? Raison,
    List<QuantiteAccordeeDto>? Reponse, List<LotRemisDto>? Remise, DateTimeOffset Echeance, DateTimeOffset CreeLe, DateTimeOffset ModifieLe);

/// <summary>File des demandes modifiées depuis une date (relève de l'officine).</summary>
public sealed record FileDemandesOfficineDto(List<DemandeOfficineDto> Demandes);

/// <summary>Réponse de l'officine destinataire : quantités accordées, ou refus avec une raison (3 à 200 caractères).</summary>
public sealed record ReponseConfrereRequete(bool Accepte, string? Raison, List<QuantiteAccordeeDto>? Quantites);

/// <summary>Remise annoncée par l'officine destinataire : lots de l'échange donné.</summary>
public sealed record RemiseConfrereRequete(List<LotRemisDto> Lots);

/// <summary>Annulation par l'officine qui demande : raison de 3 à 200 caractères.</summary>
public sealed record AnnulationConfrereRequete(string? Raison);
