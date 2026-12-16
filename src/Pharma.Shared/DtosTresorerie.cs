namespace Pharma.Shared;

/// <summary>Type : coffre ou banque.</summary>
public sealed record CompteTresorerieDto(long Id, string Type, string Nom, string? Banque, string? NumeroCompte, bool RecoitCarte, bool Actif,
    decimal SoldeInitial, DateOnly DateInitiale, decimal Solde);

public sealed record CompteTresorerieRequete(string Nom, string? Banque, string? NumeroCompte, bool RecoitCarte, decimal SoldeInitial, DateOnly DateInitiale, bool Actif);

/// <summary>Sens : entree ou sortie. Origine : saisi ou calcule.</summary>
public sealed record MouvementTresorerieDto(DateOnly Date, string Sens, decimal Montant, string Nature, string? Categorie, string Libelle,
    string? Reference, string? Employe, string Origine);

/// <summary>Page de mouvements d'un compte ; totaux de tout le filtre (toutes pages) ; employés de la période pour le filtre.</summary>
public sealed record MouvementsTresoreriePageDto(PageDto<MouvementTresorerieDto> Page, decimal TotalEntrees, decimal TotalSorties, List<string> Employes);

public sealed record ChequeARemettreDto(long PaiementId, DateTime Date, decimal Montant, string Origine, string? Patient, long? PatientId = null);
public sealed record CaisseAVerserDto(long SessionId, string Poste, DateTime FermeeLe, string OuvertePar, decimal Compte, decimal Propose);
/// <summary>Bordereau Chifa / MDN déposé en attente de paiement : Montant = reste à recevoir (script 110).</summary>
public sealed record BordereauEnvoyeDto(long Id, long OrganismeId, string Organisme, string Numero, decimal Montant,
    decimal Attendu = 0, decimal Verse = 0, decimal Rejete = 0, DateOnly? DateDepot = null, string? Centre = null);

/// <summary>Part d'un versement d'organisme imputée à un bordereau (script 110).</summary>
public sealed record ImputationBordereauDto(long BordereauId, decimal Montant);
public sealed record AVerserDto(int ChequesEnAttente, IReadOnlyList<CaisseAVerserDto> Caisses, IReadOnlyList<BordereauEnvoyeDto> Bordereaux);
/// <summary>GET /tresorerie/cheques-a-remettre : une page de chèques à remettre ; Montant : somme de tout le filtre (toutes les pages).</summary>
public sealed record ChequesARemettrePageDto(PageDto<ChequeARemettreDto> Page, decimal Montant);
/// <summary>POST /tresorerie/cheques-a-remettre/selection : chèques cochés au poste, à relire en base.</summary>
public sealed record SelectionChequesRequete(IReadOnlyList<long> Paiements);
/// <summary>Chèque coché encore à remettre, avec son montant relu en base.</summary>
public sealed record ChequeChoisiDto(long PaiementId, decimal Montant);

/// <summary>
/// Nature : depense, encaissement ou versement_organisme. Bordereaux : parts du versement imputées aux bordereaux Chifa / MDN (script 110) ;
/// BordereauId seul : tout le versement sur ce bordereau ; StatutBordereau : ignoré (statut calculé).
/// </summary>
public sealed record MouvementTresorerieRequete(long CompteId, DateOnly? Date, string Nature, decimal Montant, string? Categorie, string? Libelle,
    string? Reference, long? OrganismeId, long? BordereauId, string? StatutBordereau, IReadOnlyList<long>? Factures = null,
    IReadOnlyList<ImputationBordereauDto>? Bordereaux = null);

public sealed record TransfertRequete(long De, long Vers, DateOnly? Date, decimal Montant, string? Reference);
/// <summary>Chèque remis en banque (script 258) ; DateRejet renseignée s'il est revenu impayé.</summary>
public sealed record ChequeRemisDto(long PaiementId, DateTime Recu, decimal Montant, string? Numero, string? Banque, DateOnly? DateCheque, string? Tireur,
    long? PatientId, string? Patient, string Origine, DateOnly DateRemise, string Compte, DateOnly? DateRejet, bool VenteAnnulee);

/// <summary>Déclaration d'un chèque revenu impayé : date du rejet, frais bancaires, motif.</summary>
public sealed record ChequeImpayeRequete(DateOnly DateRejet, decimal Frais, string? Motif);

public sealed record ChequeImpayeDto(long Id, string Patient, int ImpayesDuPatient);

public sealed record RemiseChequesRequete(long CompteId, DateOnly? Date, string? Reference, IReadOnlyList<long> Paiements);
public sealed record MontantRequete(decimal Montant);
public sealed record CodeLibelleDto(string Code, string Libelle);
public sealed record CompteBancaireDto(long Id, string Nom, bool RecoitCarte);
public sealed record CompteDto(int Nombre);
