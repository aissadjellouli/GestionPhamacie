using Pharma.Shared.Patient;

namespace Pharma.Patient.Ordonnances;

/// <summary>Un choix du patient dans la demande d'envoi (ordre 1 à 3, enveloppe de Taille octets envoyée en Morceaux morceaux).</summary>
public sealed record ChoixDemande(string? OfficineId, int Ordre, int Taille, int Morceaux);

/// <summary>Version d'un texte acceptée par le patient au moment de l'envoi (types « ordonnance » et « avertissement_psychotrope »).</summary>
/// <summary>Version (et, depuis le 2026-12-13, langue et empreinte SHA-256 facultatives) du texte lu par le patient.</summary>
public sealed record VersionAcceptee(string? Type, string? Version, string? Langue = null, string? Empreinte = null);

public sealed record DemandeEnvoi(IReadOnlyList<ChoixDemande>? Choix, int? NbPages, IReadOnlyList<VersionAcceptee>? Consentements);

public sealed record DemandeRenvoi(int Taille, int Morceaux, int? NbPages);

public sealed record ChoixAttendu(int Ordre, string OfficineId, int Taille, int Morceaux);

public sealed record OrdonnanceCreee(Guid Id, IReadOnlyList<ChoixAttendu> Choix, int TailleMorceauMax);

public sealed record ResultatMorceau(int N, int Recus, int Attendus, bool Complet);

// ----- lignes de la base -----------------------------------------------------------------------------------------------------

public sealed record LigneOfficine(string Id, string Nom, string Adresse, int CommuneId, string CommuneNom, string? CommuneNomAr, string WilayaCode,
    string WilayaNom, string? WilayaNomAr, string ClePublique, string CleId, bool Actif);

public sealed record LigneOrdonnance(Guid Id, Guid CompteId, string Statut, int? NbPages, string VersionOrdonnance, string VersionAvertissement, Guid? RenvoiDe,
    int RenvoiRang, DateTimeOffset CreeLe, DateTimeOffset EffaceAvant);

public sealed record LigneChoix(int Ordre, string OfficineId, int Taille, int Morceaux);

public sealed record LigneVue(Guid OrdonnanceId, string Etat, int? ChoixCourant, string? Motif, long Version, string Contenu, DateTimeOffset? PropositionRepondueLe,
    IReadOnlyList<string> Ajouts, DateTimeOffset MisAJourLe);

/// <summary>Ce que le central détaille d'un dossier (hors état et motif, gardés en colonnes), tel que stocké dans dossier_vue.contenu.</summary>
public sealed record ContenuVue(List<ReservationVueV1> Reservations, List<ManquantVueV1> Manquants, PropositionVueV1? Proposition);

public sealed record LigneRecours(Guid Id, string Decision, DateTimeOffset DecisionLe, string Etat, string? Reponse, DateTimeOffset CreeLe, DateTimeOffset? ReponduLe);

public sealed record LigneSortant(long Id, string Type, string Contenu);

// ----- formes publiques (JSON de l'API) --------------------------------------------------------------------------------------

/// <summary>Commune d'une officine : Id = identifiant du référentiel (celui de GET /officines?commune=), 0 si l'officine n'est plus dans l'annuaire.</summary>
public sealed record CommuneDto(string Nom, string? NomAr, int Id = 0);

public sealed record WilayaDto(string Code, string Nom, string? NomAr);

/// <summary>Officine telle que la PWA l'affiche : wilaya toujours avec son code ET son nom.</summary>
public sealed record OfficineDto(string Id, string Nom, string Adresse, CommuneDto Commune, WilayaDto Wilaya);

/// <summary>Commune (et sa wilaya) où au moins une officine adhérente reçoit les ordonnances (GET /lieux, 2026-12-05).</summary>
public sealed record LigneLieu(string WilayaCode, string WilayaNom, string? WilayaNomAr, int CommuneId, string CommuneNom, string? CommuneNomAr);

/// <summary>Réponse de GET /lieux : wilayas (code ET nom) et communes, sans donnée personnelle.</summary>
public sealed record LieuxDto(IReadOnlyList<WilayaDto> Wilayas, IReadOnlyList<LieuCommuneDto> Communes);
public sealed record LieuCommuneDto(int Id, string Nom, string? NomAr, string Wilaya);

public sealed record OfficineListeDto(string Id, string Nom, string Adresse, CommuneDto Commune, WilayaDto Wilaya, string ClePublique);

public sealed record ChoixDto(int Ordre, OfficineDto Officine);

/// <summary>Produit mis de côté et sa quantité. Jamais de prix (décision du titulaire du 2026-12-13).</summary>
public sealed record LigneReservationDto(string Nom, int Quantite);

public sealed record ReservationDto(OfficineDto Officine, int Rang, string Code, DateTimeOffset LimiteLe, IReadOnlyList<LigneReservationDto> Lignes);

public sealed record PropositionDto(OfficineDto Officine, bool HorsWilaya, DateTimeOffset ExpireLe, string Origine, bool Repondue);

public sealed record ResumeOrdonnanceDto(Guid Id, DateTimeOffset CreeLe, string Etat, int? ChoixCourant, OfficineDto? OfficineCourante, string? Motif = null);

public sealed record DetailOrdonnanceDto(Guid Id, DateTimeOffset CreeLe, string Etat, int? ChoixCourant, string? Motif, int? NbPages, int RenvoisRestants, Guid? RenvoiDe,
    IReadOnlyList<ChoixDto> Choix, IReadOnlyList<ReservationDto> Reservations, IReadOnlyList<ManquantVueV1> Manquants, PropositionDto? Proposition,
    IReadOnlyList<OfficineDto> Ajouts, bool Annulable, bool Renvoyable);

public sealed record RecoursDto(Guid Id, string Decision, DateTimeOffset DecisionLe, string Etat, string? Reponse, DateTimeOffset CreeLe, DateTimeOffset? ReponduLe);
