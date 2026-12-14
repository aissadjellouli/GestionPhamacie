namespace Pharma.Shared;

// ---- Protection des données : carnet des opérations et inventaire des violations (loi 18-07 modifiée par la loi 25-11 ; script 253) ----

/// <summary>
/// Ligne du carnet : Source « journal » (action d'un employé ou du poste) ou « transmission » (lot transmis au serveur central, sous-traitant).
/// Objet : « table n° id » ou « lot n° … (n lignes) ». Details : détails techniques de l'action (JSON), montrés à l'écran, jamais dans l'extrait.
/// </summary>
public sealed record LigneCarnetDto(string Source, long Id, DateTime Le, string? Employe, string Action, string Objet, string MotifCode, string Motif,
    string? MotifTexte, string? Poste, string DestinataireCode, string Destinataire, string? Details);

public sealed record ElementCarnetDto(string Code, string Libelle);
public sealed record EmployeCarnetDto(long Id, string Nom);

/// <summary>Listes des filtres du carnet : motifs, destinataires (interne, central, organisme, confrère, patient, ANPDP), employés.</summary>
public sealed record ReferentielCarnetDto(IReadOnlyList<ElementCarnetDto> Motifs, IReadOnlyList<ElementCarnetDto> Destinataires, IReadOnlyList<EmployeCarnetDto> Employes);

/// <summary>Extrait remis : fichier (base 64), nom, type, empreinte SHA-256 en hexadécimal (inscrite au carnet), nombre de lignes.</summary>
public sealed record ExtraitCarnetDto(string NomFichier, string TypeContenu, string ContenuBase64, string Empreinte, int Lignes);

/// <summary>
/// Violation de données inscrite (ajout seul). Etat : « notifiee », « en_retard » (échéance de 5 jours dépassée sans notification à l'ANPDP),
/// « proche » (2 jours ou moins) ou « a_notifier » ; JoursRestants négatif après l'échéance.
/// </summary>
public sealed record ViolationDonneesDto(long Id, DateTime DecouverteLe, DateOnly? SurvenueLe, string Origine, string Nature, string Description,
    string DonneesTouchees, string PersonnesTouchees, int? NombrePersonnes, string? Consequences, string Mesures, DateTime CreeLe, string CreePar,
    DateOnly EcheanceNotification, DateOnly? NotifieeLe, string? ReferenceAnpdp, DateOnly? InformationPersonnesLe, DateOnly? ClotureeLe, int Suivis,
    string Etat, int JoursRestants);

public sealed record SuiviViolationDto(long Id, string Type, DateOnly Le, string? Texte, string? Reference, DateTime CreeLe, string CreePar);

public sealed record ViolationDetailDto(ViolationDonneesDto Violation, IReadOnlyList<SuiviViolationDto> Suivis);

/// <summary>Saisie d'une violation : DecouverteLe en heure locale du poste (convertie par le serveur).</summary>
public sealed record InscrireViolationRequete(DateTime? DecouverteLe, DateOnly? SurvenueLe, string? Origine, string? Nature, string? Description,
    string? DonneesTouchees, string? PersonnesTouchees, int? NombrePersonnes, string? Consequences, string? Mesures);

/// <summary>Suite d'une violation : notification_anpdp, information_personnes, mesure (texte obligatoire), cloture.</summary>
public sealed record SuiviViolationRequete(string? Type, DateOnly? Le, string? Texte, string? Reference);
