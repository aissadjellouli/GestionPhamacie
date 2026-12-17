namespace Pharma.Shared;

// ---- Paie et avances du personnel (titulaire seul, script 262) ----

/// <summary>
/// Membre et sa situation du mois : AvancesDuMois, AvancesNonRetenues (à retenir sur les prochains salaires), PlafondDuMois (null : aucun),
/// MoisVerse : salaire du mois déjà versé.
/// </summary>
public sealed record MembrePersonnelDto(long Id, string Nom, string? Fonction, long? UtilisateurId, string? Compte, decimal SalaireNet, decimal? PlafondAvance,
    DateOnly? DateEntree, bool Actif, decimal AvancesDuMois, decimal AvancesNonRetenues, decimal? PlafondDuMois, bool MoisVerse);

/// <summary>Compte de trésorerie où prendre l'argent (actif), avec son solde.</summary>
public sealed record CompteSourceDto(long Id, string Nom, decimal Solde);

public sealed record CompteSansFicheDto(long UtilisateurId, string Nom, string Identifiant, string? Role = null);

/// <summary>Écran Personnel : membres du mois, plafond général (%), comptes de trésorerie, comptes de connexion sans fiche ;
/// MoisCourant : mois en cours selon l'horloge du serveur (les avances s'y versent toujours ; revue du 2026-12-17).</summary>
public sealed record PersonnelDto(DateOnly Mois, IReadOnlyList<MembrePersonnelDto> Membres, decimal? PlafondPourcentage, IReadOnlyList<CompteSourceDto> Comptes,
    IReadOnlyList<CompteSansFicheDto> ComptesSansFiche, DateOnly? MoisCourant = null);

/// <summary>Origine : n° du bon de sortie du tiroir ou nom du compte.</summary>
public sealed record AvancePersonnelDto(long Id, DateOnly Date, decimal Montant, string Source, string Origine, string? Note, string Employe,
    DateTime? AnnuleeLe, string? MotifAnnulation);

public sealed record VersementPersonnelDto(long Id, DateOnly Mois, DateOnly Date, decimal Salaire, decimal Retenue, decimal Verse, decimal Report,
    string? Source, string? Origine, string? Note, string Employe, DateTime? AnnuleeLe, string? MotifAnnulation);

public sealed record FichePersonnelDto(MembrePersonnelDto Membre, IReadOnlyList<AvancePersonnelDto> Avances, IReadOnlyList<VersementPersonnelDto> Versements);

public sealed record MembrePersonnelRequete(string? Nom, string? Fonction, long? UtilisateurId, decimal SalaireNet, decimal? PlafondAvance,
    DateOnly? DateEntree, bool Actif);

public sealed record PlafondPersonnelRequete(decimal? Pourcentage);

/// <summary>Source : tiroir (caisse ouverte du poste) ou tresorerie (CompteId).</summary>
public sealed record AvancePersonnelRequete(decimal Montant, string? Source, long? CompteId, string? Note);

/// <summary>Salaire du mois (null : salaire de la fiche) ; Mois null : mois en cours.</summary>
public sealed record VersementPersonnelRequete(DateOnly? Mois, decimal? Salaire, string? Source, long? CompteId, string? Note);

public sealed record ApercuVersementDto(decimal Salaire, decimal Retenue, decimal Verse, decimal Report);

public sealed record AnnulationPersonnelRequete(string? Motif);

// ---- Services ponctuels (script 263) ----

/// <summary>Paiement d'un service ponctuel ; Origine : n° du bon du tiroir ou nom du compte.</summary>
public sealed record PaiementServiceDto(long Id, DateOnly Date, string Beneficiaire, string Service, string ServiceLibelle, string? Precision,
    decimal Montant, string Source, string Origine, string? Note, string Employe, DateTime? AnnuleeLe, string? MotifAnnulation);

public sealed record ServiceProposeDto(string Code, string Libelle);

/// <summary>Onglet « Services ponctuels » : page de paiements, services proposés, personnes déjà payées.</summary>
public sealed record ServicesPonctuelsDto(PageDto<PaiementServiceDto> Page, IReadOnlyList<ServiceProposeDto> Services, IReadOnlyList<string> Beneficiaires,
    IReadOnlyList<CompteSourceDto> Comptes);

/// <summary>Source : tiroir (caisse ouverte du poste) ou tresorerie (CompteId).</summary>
public sealed record PaiementServiceRequete(string? Beneficiaire, string? Service, string? Precision, decimal Montant, string? Source, long? CompteId,
    string? Note);
