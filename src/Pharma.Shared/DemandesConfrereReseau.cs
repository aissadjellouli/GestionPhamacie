namespace Pharma.Shared;

// Lot 2c (script 225) : routes du poste pour les demandes entre officines du groupe par le central (API de l'officine, api/echanges/...).

/// <summary>Officine du groupe proposée pour relier une fiche confrère.</summary>
public sealed record OfficineGroupePosteDto(Guid Id, string Nom, string? Telephone, string? Wilaya, string? Commune);

/// <summary>Lien d'une fiche confrère à une officine du groupe (null : déliée, circuit local).</summary>
public sealed record LienOfficineRequete(Guid? Officine);

/// <summary>Produit demandé par l'officine du groupe : rang, nom, n° d'enregistrement, code-barres, boîtes ; accordées (après acceptation).</summary>
public sealed record LigneDemandeRecueDto(int Rang, string Produit, string? NumEnregistrement, string? CodeBarre, int Quantite, int? Accordee);

/// <summary>Lot remis (échange donné).</summary>
public sealed record LotRemisPosteDto(int Rang, string Lot, DateOnly Peremption, int Quantite);

/// <summary>Demande reçue d'une officine du groupe. Wilaya : « code · nom ». ATraiter : envoyée, non échue.</summary>
public sealed record DemandeRecueDto(long Id, string Numero, string Officine, string? Telephone, string? Wilaya, long? ConfrereId, string Employe,
    bool PatientAttend, List<LigneDemandeRecueDto> Lignes, string Etat, bool ATraiter, string? Raison, List<LotRemisPosteDto>? Remise,
    DateTime Echeance, DateTime EnvoyeeLe, DateTime RecueLe, string? ReponduePar, DateTime? RepondueLe, long? EchangeId, string? EchangeNumero);

/// <summary>Nombre de demandes reçues à traiter (pastille des postes).</summary>
public sealed record DemandesRecuesATraiterDto(int Nombre);

/// <summary>Acceptation : quantité accordée par ligne (0 : ligne non servie).</summary>
public sealed record AcceptationDemandeRecueRequete(List<QuantiteAccordeeDto>? Quantites);

/// <summary>Refus : raison de la liste « refus_demande_confrere » (« autre » : texte obligatoire).</summary>
public sealed record RefusDemandeRecueRequete(string? Code, string? Texte);

// Lot 2c-4 : remise d'une demande acceptée par un échange donné (lots choisis, stock sorti, lots annoncés au central).

/// <summary>Lot qui peut être donné : n° de lot, péremption, boîtes en stock.</summary>
public sealed record LotRemisableDto(long LotId, string NumeroLot, DateOnly Peremption, int Stock);

/// <summary>Ligne accordée à servir : produit demandé, produit reconnu ici (null : introuvable dans le stock), lots proposés (péremption la plus proche d'abord).</summary>
public sealed record LigneRemiseDto(int Rang, string ProduitDemande, int Demandee, int Accordee, long? ProduitId, string? ProduitLocal, List<LotRemisableDto> Lots);

/// <summary>Préparation de la remise : demande, lignes accordées, valeur proposée de l'échange (achat ou public).</summary>
public sealed record PreparationRemiseDto(DemandeRecueDto Demande, List<LigneRemiseDto> Lignes, string Valorisation);

/// <summary>Boîtes d'un lot remises pour une ligne.</summary>
public sealed record LotRemisSaisiDto(int Rang, long LotId, int Quantite, List<string>? Boites = null);   // boîtes scannées (revue du 2026-12-16)

/// <summary>Remise : valeur de l'échange (achat ou public) et lots ; chaque ligne accordée servie en entier.</summary>
public sealed record RemiseDemandeRecueRequete(string? Valorisation, List<LotRemisSaisiDto>? Lots);

/// <summary>Remise faite : échange donné ; Avertissement : remise pas encore prise par le central (ou plus acceptée).</summary>
public sealed record ResultatRemiseDto(long EchangeId, string Numero, decimal Valeur, string? Avertissement);
