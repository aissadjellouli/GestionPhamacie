namespace Pharma.Shared;

// ---- Ruptures et substitution (lot 7, M3b) -----------------------------------------

public sealed record RuptureProduitDto(long ProduitId, string Produit, int Grossistes, DateTime Depuis, int StockOfficine, int PatientsEnAttente);

public sealed record PeriodeRuptureDto(long Id, long ProduitId, string Produit, long FournisseurId, string Grossiste, DateTime Debut, DateTime? Fin);

/// <summary>
/// Demande « Prévenir quand disponible ». Disponible : stock reçu ou grossiste qui le déclare disponible. ConsentementSms : accord unique
/// « être prévenu par message (SMS ou e-mail) » ; PrevenirSms/Email/Appel : canaux choisis par le patient (script 254) ; AppelAFaire :
/// « À appeler » ; Relais : ce qui a pris la suite du SMS et pourquoi ; CoordonneeManquante : canal choisi sans sa coordonnée valable.
/// </summary>
public sealed record DemandePatientDto(long Id, long PatientId, string Patient, string? Telephone, bool ConsentementSms, DateTime? ConsentementSmsLe,
    long ProduitId, string Produit, int Quantite, DateTime CreeLe, string Statut, DateTime? PrevenuLe, string? PrevenuCanal, string? SmsErreur,
    int StockOfficine, bool DisponibleGrossiste, bool Disponible, bool PrevenirSms = false, bool PrevenirEmail = false, bool PrevenirAppel = false,
    bool AppelAFaire = false, string? Relais = null, string? CoordonneeManquante = null);

public sealed record ProduitDuEnAttenteDto(long PanierId, string Libelle, long ProduitId, string Produit, int Quantite, DateTime CreeLe,
    int StockOfficine, bool DisponibleGrossiste);

public sealed record AlertesDisponibiliteDto(IReadOnlyList<DemandePatientDto> Patients, IReadOnlyList<ProduitDuEnAttenteDto> VentesEnAttente);

public sealed record NouvelleDemandePatientRequete(long PatientId, long ProduitId, int Quantite = 1);

/// <summary>Mode : « prevenir » (SMS puis relais e-mail / appel), « comptoir » (prévenu de vive voix), « appel_fait » (relais par appel fait).</summary>
public sealed record PrevenirPatientRequete(string? Mode = null);

/// <summary>
/// Résultat de « Prévenir », montré au vendeur : canal réellement utilisé (null : personne n'a été joint), appel à faire, et message qui
/// dit quel canal a pris la suite du SMS et pourquoi (2026-12-15).
/// </summary>
public sealed record ResultatPrevenirDto(string Statut, string? Canal, bool AppelAFaire, string Message);

/// <summary>Servie : produit remis au patient ; sinon demande annulée.</summary>
public sealed record CloturerDemandeRequete(bool Servie);

/// <summary>
/// Comment prévenir le patient (fiche, script 254) : Accord unique « par message » (SMS ou e-mail) et sa date ; canaux choisis ; coordonnées
/// de la fiche ; formats reconnus par le serveur (TelephoneMobile : peut recevoir un SMS ; TelephoneValide : peut être appelé).
/// </summary>
public sealed record ConsentementSmsDto(bool Accord, DateTime? Le, bool FormulaireRecu = false, DateTime? FormulaireRecuLe = null,
    bool Sms = false, bool Email = false, bool Appel = false, string? Telephone = null, string? AdresseEmail = null,
    bool TelephoneMobile = false, bool TelephoneValide = false, bool EmailValide = false);

/// <summary>
/// Choix du patient (SMS, e-mail, appel) avec, si elle manque, la coordonnée saisie sur place (enregistrée sur sa fiche) ; null ou vide :
/// celle de la fiche. Refusé si un canal choisi n'a pas sa coordonnée valable : rien n'est enregistré.
/// </summary>
public sealed record ChoixPrevenirRequete(bool Sms, bool Email, bool Appel, string? Telephone = null, string? AdresseEmail = null);
/// <summary>« Formulaire d'accord SMS signé reçu » (2026-11-16, script 123).</summary>
public sealed record FormulaireSmsRecuRequete(bool Recu);
/// <summary>Texte du formulaire d'accord SMS réglé par le titulaire ; vide = texte par défaut.</summary>
public sealed record TexteFormulaireSmsDto(string Texte, bool ParDefaut);

public sealed record ParametreSubstitutionDto(bool EquivalentExactSeulement, DateTime? ModifieLe, string? ModifiePar);

public sealed record LienListeBlancheDto(long ProduitId, string Produit, long RemplacantId, string Remplacant, DateTime CreeLe, string? CreePar);

public sealed record LienListeBlancheRequete(long ProduitId, long RemplacantId);

public sealed record ProduitFabricationDto(long ProduitId, string Produit, string? Laboratoire, bool? Saisie, bool? Nomenclature);

/// <summary>Null : reprendre la nomenclature nationale importée.</summary>
public sealed record FabricationLocaleRequete(bool? FabricationLocale);
