namespace Pharma.Shared;

// ---- Tracodex Qarib (vitrine publique), lot V1 : API locale du poste (script 207) et réponses attendues du serveur central (lot C2) ----

/// <summary>Plage d'ouverture en minutes depuis minuit, heure d'Algérie (0 à 1440 ; 1440 = minuit).</summary>
public sealed record PlageHoraireDto(int DebutMin, int FinMin);

/// <summary>Horaires d'un jour de la semaine type (jour ISO : 1 = lundi … 7 = dimanche) ; aucune plage = fermé.</summary>
public sealed record JourHoraireDto(int Jour, List<PlageHoraireDto> Plages);

/// <summary>Fiche publique de l'officine (téléphones : chiffres seuls).</summary>
public sealed record FichePubliqueDto(string? NomPublic, string? AdressePublique, string? Telephone1, string? Telephone2);

/// <summary>Dernier accord de publication (version de charte, date, auteur) et dernier retrait.</summary>
public sealed record AccordVitrineDto(bool Accord, int? CharteVersion, DateTimeOffset? AccordLe, string? AccordPar, DateTimeOffset? RetraitLe);

/// <summary>Exception (fermeture ou horaires particuliers) ; Note : motif local, jamais envoyé au serveur central.</summary>
public sealed record ExceptionVitrineDto(long Id, DateOnly Du, DateOnly Au, string Nature, List<PlageHoraireDto> Plages, string? Note);

/// <summary>Valeurs pour préremplir : identité de la pharmacie, horaire du contrôle interne ; commune du référentiel choisie ou non.</summary>
public sealed record SuggestionsVitrineDto(FichePubliqueDto Identite, PlageHoraireDto? ControleInterne, bool CommuneRenseignee);

/// <summary>
/// GET /api/vitrine : fiche, règle des fériés (ferme / normal), semaine type, exceptions à venir (première page), accord, suggestions et
/// ce qui manque pour publier (fiche_incomplete, horaires_vides, commune, accord).
/// </summary>
public sealed record VitrineLocaleDto(FichePubliqueDto Fiche, string Feries, List<JourHoraireDto> Jours, PageDto<ExceptionVitrineDto> ExceptionsAVenir,
    AccordVitrineDto Accord, SuggestionsVitrineDto Suggestions, List<string> Manquants, DateTimeOffset? ModifieLe);

/// <summary>PUT /api/vitrine/horaires : semaine type complète (jours absents = fermés) et règle des jours fériés.</summary>
public sealed record HorairesVitrineRequete(List<JourHoraireDto>? Jours, string? Feries);

/// <summary>POST /api/vitrine/exceptions : du, au (dates incluses), nature (fermee / horaires), plages (horaires seulement), note locale.</summary>
public sealed record ExceptionVitrineRequete(DateOnly Du, DateOnly Au, string? Nature, List<PlageHoraireDto>? Plages, string? Note);

/// <summary>Réponse 201 : numéro de l'exception créée.</summary>
public sealed record ExceptionVitrineCreeeDto(long Id);

/// <summary>GET /api/vitrine/charte : texte de la charte dans la langue demandée, relu au central ; empreinte SHA-256 du texte.</summary>
public sealed record CharteVitrineDto(int Version, string Langue, string Texte, string Empreinte);

/// <summary>POST /api/vitrine/accord : version et empreinte de la charte lue, langue de lecture (fr, ar, en), mot de passe ressaisi.</summary>
public sealed record AccordVitrineRequete(int Version, string? Empreinte, string? Langue, string? MotDePasse);

/// <summary>POST /api/vitrine/retrait : mot de passe ressaisi.</summary>
public sealed record RetraitVitrineRequete(string? MotDePasse);

/// <summary>Réponse de l'accord ou du retrait : statut « ok ».</summary>
public sealed record ReponseVitrineDto(string Statut);

/// <summary>
/// GET /api/vitrine/etat : état de publication relu au central (mémorisé 5 min). Disponible faux : Indisponible dit pourquoi (non_activee,
/// injoignable, service_absent). DeLaMemoire : réponse gardée, à montrer avec ReponduLe.
/// </summary>
public sealed record EtatVitrinePosteDto(bool Disponible, string? Indisponible, DateTimeOffset? ReponduLe, bool DeLaMemoire, bool ServiceOuvert, bool Publiee,
    string? Motif, int? CharteVersionExigee, DateTimeOffset? PublieeDepuis, DateTimeOffset? DernierEnvoi);

/// <summary>API centrale (lot C2), GET /api/v1/vitrine/charte?langue= : version courante, texte, empreinte SHA-256 (hexadécimal minuscule) du texte en UTF-8.</summary>
public sealed record CharteVitrineCentralDto(int Version, string Texte, string Empreinte);

/// <summary>
/// API centrale (lot C2), GET /api/v1/vitrine/etat : service ouvert par l'éditeur ; officine du certificat publiée, sinon motif ; version
/// de charte exigée ; publiée depuis ; dernier envoi appliqué par la vitrine.
/// </summary>
public sealed record EtatVitrineCentralDto(bool ServiceOuvert, bool Publiee, string? Motif, int? CharteVersionExigee, DateTimeOffset? PublieeDepuis,
    DateTimeOffset? DernierEnvoi);
