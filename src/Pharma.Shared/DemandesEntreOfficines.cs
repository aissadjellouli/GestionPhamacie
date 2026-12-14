namespace Pharma.Shared;

// Lot 2c (« go lot 2c » du 2026-12-09, script central 109) : demande d'un produit à une officine du groupe, par le central.
// Échanges entre l'API de l'officine et le central (routes /api/v1/confreres) ; jamais de donnée du patient.

/// <summary>Officine du groupe du titulaire à qui demander un produit. Relation (central 121) : « groupe », ou « legere » (officine légère
/// reliée par une mise en relation acceptée) ; absente d'un central plus ancien : « groupe ».</summary>
public sealed record OfficineGroupeDto(Guid OfficineId, string Nom, string? Telephone, string? WilayaCode, string? Commune, string? Relation = null);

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

// H2-1 (« go all H2 » du 2026-12-11, script central 121) : mise en relation d'une officine équipée avec une officine légère.

/// <summary>Demande de mise en relation par le n° d'agrément de l'officine légère.</summary>
public sealed record DemandeRelationLegereRequete(string? Agrement);

/// <summary>Résultat d'une demande ou d'un retrait de mise en relation : statut stable (envoyee, non_trouvee, deja_reliee, limite ; ok, inconnu).</summary>
/// <summary>Script central 131 : relation acceptée avant le passage de l'officine du certificat (ancienne légère) au logiciel complet.</summary>
public sealed record RelationPasseeDto(Guid RelationId, Guid Officine, string? Nom, string? WilayaCode, string? Commune);

public sealed record ReponseRelationLegereDto(string Statut, Guid? RelationId = null);

/// <summary>Mise en relation vue par l'officine équipée : identité de la légère seulement une fois acceptée ; RetireePar : equipee ou legere.
/// Passee (script central 129) : relation acceptée dont la légère est passée au logiciel complet (continuité des relations).</summary>
public sealed record RelationLegereDto(Guid RelationId, string Etat, Guid? Legere, string? Nom, string? Telephone, string? WilayaCode, string? Commune,
    string? RetireePar, DateTimeOffset ModifieLe, bool Passee = false);

// H2-4 (« go all H2 » du 2026-12-11, script central 124) : règlements et échanges hors demande entre une officine équipée et une officine
// légère reliée. Sens vu du POSTE ; montant en dinars ; aucun patient, aucun employé.

/// <summary>Règlement local d'une fiche reliée annoncé au central (Ref : id local ; AnnuleRef : règlement local annulé par celui-ci).</summary>
public sealed record AnnonceReglementLegereRequete(Guid Legere, long Ref, string Sens, string Mode, decimal Montant, string? Reference, long? AnnuleRef);

/// <summary>Produit d'un échange hors demande annoncé au central (péremption AAAA-MM-JJ).</summary>
public sealed record LigneEchangeLegereDto(string Produit, string? NumEnregistrement, string? Lot, string? Peremption, int Quantite, decimal Prix);

/// <summary>Échange hors demande d'une fiche reliée annoncé au central (Ref : id local ; Numero : ECH-AAAA-NNNNN).</summary>
public sealed record AnnonceEchangeLegereRequete(Guid Legere, long Ref, string? Numero, string Sens, List<LigneEchangeLegereDto> Lignes);

/// <summary>Réponse du poste à un mouvement de la légère : contester (règlement à confirmer, ou valeur d'une remise de moins de 30 jours).</summary>
public sealed record TraitementMouvementLegereRequete(string Nature, string Decision, string? Raison, long? Ref);

/// <summary>Résultat d'une annonce : statut stable (ok, confirme, annule, relation, service, sens, mode, montant, lignes, reference) et id au central.</summary>
public sealed record ReponseMouvementLegereDto(string Statut, Guid? Id = null);

/// <summary>Mouvement vu du central (file du poste) : nature reglement ou echange ; declare_par poste ou legere ; état annonce, confirme, conteste, annule.</summary>
public sealed record MouvementLegereDto(string Nature, Guid Id, Guid Legere, string? LegereNom, string Sens, string? Mode, decimal Montant, string? Reference,
    string DeclarePar, string Etat, string? Raison, long? PosteRef, string? DemandeNumero, DateTimeOffset DeclareLe, DateTimeOffset ModifieLe);

/// <summary>Mouvement avec une officine légère vu au poste (écran Échanges › Règlements).</summary>
public sealed record MouvementLegereLocalDto(long Id, string Nature, long ConfrereId, string Confrere, string DeclarePar, string Sens, string? Mode,
    decimal Montant, string? Reference, string? DemandeNumero, string Etat, string? Raison, bool DecisionEnAttente, DateTime DeclareLe,
    bool AConfirmer, bool Contestable);

/// <summary>Contestation décidée au poste (raison de 3 à 300 caractères).</summary>
public sealed record ContestationMouvementLegereRequete(string? Raison);

// ---- Lot 6 H2-6 (scripts 237 et central 127) : reprise des échanges de la version légère par le poste de l'officine passée ----

/// <summary>État de la reprise au central : statut aucune, disponible ou faite ; nombres de confrères et de lignes.</summary>
/// <remarks>Geles (script central 129) : mouvements « à confirmer » ou « contestés », hors du solde d'ouverture.</remarks>
public sealed record RepriseLegereEtatDto(string Statut, int? Confreres, int? Lignes, DateTimeOffset? RepriseLe, int? Geles = null);

/// <summary>Confrère repris : officine au central, fiche, relation (acceptee, retiree), solde d'ouverture (positif : le confrère doit à l'officine).</summary>
public sealed record ConfrereRepriseDto(Guid Officine, string? Nom, string? Telephone, string? WilayaCode, string? Commune, string? Relation, decimal Solde);

/// <summary>Ligne d'historique reprise (sens vu de l'officine) : nature echange ou reglement ; état confirme, annonce, conteste, annule.</summary>
public sealed record LigneRepriseDto(Guid Id, Guid Confrere, string Nature, string Sens, DateTimeOffset Le, string? Numero, decimal Montant, string Etat,
    string? Mode, string? Reference, string? Detail, string? Raison);

/// <summary>Reprise rendue par le central : statut (ok, aucune, faite, volume), confrères et historique.</summary>
public sealed record RepriseLegereDto(string Statut, List<ConfrereRepriseDto>? Confreres, List<LigneRepriseDto>? Historique);

/// <summary>Reprise faite par le poste, à noter au central (nombres seulement).</summary>
public sealed record RepriseLegereNoteeRequete(int Confreres, int Lignes);

/// <summary>Écran Échanges du poste : état local de la reprise (aucune, disponible, faite), nombres, date et notée au central.</summary>
public sealed record RepriseLegereLocaleDto(string Etat, int? Confreres, int? Lignes, DateTime? FaiteLe, bool NoteeCentral, int? Geles = null);

/// <summary>Ligne de l'historique de la version légère vue au poste (en lecture).</summary>
public sealed record HistoriqueLegereDto(long Id, long ConfrereId, string Confrere, string Nature, string Sens, DateTime Le, string? Numero, decimal Montant,
    string Etat, string? Mode, string? Reference, string? Detail, string? Raison);

// ---- Lot 6 H2-7 (script central 128) : invitation d'une pharmacie hors Tracodex depuis le poste (données de l'officine seulement) ----

/// <summary>Invitation envoyée au central : n° de la fiche au poste, nom, wilaya, commune (texte) et téléphone de l'officine invitée.</summary>
public sealed record InvitationLegereRequete(long Ref, string Nom, string WilayaCode, string? Commune, string Telephone);

/// <summary>Écran Échanges du poste : invitation d'une fiche confrère (téléphone de l'officine, confirmé par l'employé).</summary>
public sealed record InviterConfrereRequete(string? Telephone, bool TelephoneOfficine);

/// <summary>Résultat de l'invitation : message à afficher.</summary>
public sealed record InvitationConfrereDto(string Message);
