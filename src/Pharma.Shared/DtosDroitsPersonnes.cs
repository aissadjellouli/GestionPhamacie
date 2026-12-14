namespace Pharma.Shared;

// ---- Droits des patients : accès et rectification gratuits sous 10 jours (loi 18-07, art. 35 ; script 243) ----

/// <summary>
/// Demande d'un patient (droit « patients.droits_personnes »). Nature : « acces » ou « rectification » ; Statut : « recue », « traitee » ou « refusee » ;
/// Delai : « en_retard », « proche » (3 jours ou moins), « dans_les_temps » ou « close » ; JoursRestants négatif quand l'échéance est dépassée.
/// IdentiteVerifiee : comment l'identité a été vérifiée (jamais le numéro de pièce).
/// </summary>
public sealed record DemandeDroitPersonneDto(long Id, long PatientId, string Patient, string Nature, DateOnly RecueLe, DateOnly EcheanceLe,
    string IdentiteVerifiee, string? Objet, string Statut, DateTime? AccesEditeLe, DateTime? TraiteeLe, string? TraiteePar, string? Rectification,
    string? RefusMotif, DateTime CreeLe, string CreePar, int JoursRestants, string Delai);

/// <summary>RecueLe : date de réception (aujourd'hui si absente). L'échéance (+10 jours) est calculée par le serveur.</summary>
public sealed record EnregistrerDemandeDroitRequete(long PatientId, string Nature, DateOnly? RecueLe, string IdentiteVerifiee, string? Objet);

/// <summary>Rectification : ce qui a été rectifié (obligatoire pour une demande de rectification, ignoré pour un accès).</summary>
public sealed record TraiterDemandeDroitRequete(string? Rectification);

public sealed record RefuserDemandeDroitRequete(string Motif);

/// <summary>Anonymisation des patients inactifs (script 248) : réglage (désactivé par défaut), dernier passage.</summary>
public sealed record ReglageAnonymisationDto(bool Active, int Annees, DateTime? DerniereExecution, int? DernierNombre);

public sealed record ReglageAnonymisationRequete(bool Active, int Annees);

/// <summary>Nombre de patients anonymisés (ou concernés, en simulation).</summary>
public sealed record NombreAnonymisesDto(int Nombre);
