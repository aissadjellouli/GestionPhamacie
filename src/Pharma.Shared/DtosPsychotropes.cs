namespace Pharma.Shared;

// ---- Registre des psychotropes renforcé (lot 8, script 117) ----

public sealed record LignePsychotropeDto(long ProduitId, int Quantite);

/// <summary>Délivrance à contrôler ou à forcer : patient, prescripteur, n° d'ordonnance, produits (les autres sont ignorés).</summary>
public sealed record DelivrancePsychotropeDto(long? PatientId, long? MedecinId, string? NumeroOrdonnance, DateOnly? DatePrescription,
    IReadOnlyList<LignePsychotropeDto> Lignes, int? DureeTraitementJours = null);

public sealed record AlertePsychotropeDto(string Code, string Libelle, string Message, bool ExigeValideur);

/// <summary>Avis : messages non bloquants (ex. « wilaya du prescripteur à renseigner », 2026-11-16).</summary>
/// Script 250 : RisqueAvere (produits « à risque avéré », arrêté du 11/08/2021) et rappel du sort des exemplaires (décret 19-379, art. 26).
public sealed record ControleDelivranceDto(IReadOnlyList<AlertePsychotropeDto> Alertes, string? Repertoire, IReadOnlyList<string>? Avis = null,
    IReadOnlyList<string>? RisqueAvere = null, string? RappelExemplaires = null);

public sealed record ForcageRequete(DelivrancePsychotropeDto Delivrance, string? Motif);

/// <summary>
/// UnitesParJour : quantité anormale, unités par jour de traitement (vide : contrôle boîtes × contenance inactif).
/// PeriodeJours vide (script 153) : « sans limite » (ordonnance réutilisée) ou sans objet (traitement en cours).
/// </summary>
public sealed record RegleAlertePsychotropeDto(string Code, string Libelle, bool Active, int Seuil, int? PeriodeJours, bool ExigerValideur,
    int? UnitesParJour = null);

// ---- Wilayas et zone de l'officine (script 118) ----

public sealed record WilayaDto(string Code, string Nom);

/// <summary>Zone de l'officine : sa wilaya et des wilayas voisines (codes 01 à 69).</summary>
public sealed record ZoneOfficineDto(string? Officine, IReadOnlyList<string> Voisines);

public sealed record ForcageAlerteDto(long Id, DateTime Date, string Employe, string? Valideur, IReadOnlyList<string> Codes, string Messages,
    string Motif, string? Patient, string? Medecin, string? NumeroOrdonnance, string Produits);

public sealed record AnnulationEcritureRequete(string? Motif);

public sealed record ClasseSuivieDto(string Code, string Libelle, bool Active, int NombreDci);
public sealed record DciClasseDto(long DciId, string Nom);
public sealed record LigneSuiviClasseDto(string Dci, int Annee, int Mois, int Boites, int Delivrances);

// ---- Registre des psychotropes conforme au décret 19-379 (script 250) ----

public sealed record IdentiteReglementaireDto(string? NumeroAgrement, string? NumeroOrdre, DateTime? ModifieLe = null);

public sealed record ParametresRegistreLegalDto(DateOnly RappelsDepuis, bool RecapitulatifMensuel);

public sealed record ObligationsPsychotropesDto(IReadOnlyList<DateOnly> JoursNonImprimes, int DechargesASigner, int NotificationsADeposer,
    int ReceptionsSansServiceFait, int EcartsAJustifier, IReadOnlyList<string> TrimestresADeposer, int SignalementsNonTransmis,
    bool IdentiteIncomplete, DateOnly RappelsDepuis, int Total);

public sealed record EditionLegaleDto(long Id, string Nature, string Libelle, DateOnly? Jour, DateOnly? Du, DateOnly? Au, long? ObjetId, int Lignes,
    string Empreinte, bool NomsAbreges, string Employe, string? Poste, DateTime Le);

public sealed record ProduitRisqueAvereDto(long ProduitId, string Produit, string? NumeroEnregistrement, string? Code, string? Dci, bool? Choix,
    string? Motif, bool RisqueAvere);

public sealed record MarqueRisqueAvereRequete(bool? Choix, string? Motif);

public sealed record EcartPsychotropeDto(long LigneInventaireId, long InventaireId, DateTime ComptageLe, string Produit, string NumeroLot,
    int Theorique, int Compte, int Ecart, string? Justification, string? JustifiePar, DateTime? JustifieLe);

public sealed record JustificationEcartRequete(string? Justification);

public sealed record DepotTrimestreRequete(int Annee, int Trimestre, DateOnly DeposeLe);

public sealed record SuiviDechargeDto(long EchangeId, string NumeroEchange, string Numero, DateTime Le, string Sens, string Confrere,
    DateOnly? SigneeLe, DateOnly? NotifieLe);

public sealed record DateRequete(DateOnly Le);

public sealed record ReceptionPsychotropesDto(long ReceptionId, DateTime Le, string Fournisseur, string? NumeroFacture, string? NumeroBl,
    int Produits, int Boites, DateTime? ServiceFaitLe, string? ServiceFaitPar, bool? Conforme, string? Observation);

public sealed record ServiceFaitRequete(bool FactureConforme, bool LotsConformes, bool QuantitesConformes, bool PeremptionsConformes, string? Observation);

public sealed record SignalementDspDto(long Id, string Motif, string MotifLibelle, string Description, string? NumeroOrdonnance, DateOnly? DatePrescription,
    string? Prescripteur, string? Patient, DateTime ConstateLe, string Employe, DateOnly? TransmisLe, string? TransmisPar, string? ModeTransmission);

public sealed record SignalementDspRequete(string? Motif, string? Description, string? NumeroOrdonnance, DateOnly? DatePrescription,
    long? MedecinId, string? PrescripteurTexte, long? PatientId);

public sealed record TransmissionDspRequete(DateOnly Le, string? Mode);
