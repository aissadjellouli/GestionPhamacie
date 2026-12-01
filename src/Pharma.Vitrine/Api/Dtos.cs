namespace Pharma.Vitrine.Api;

// ---- Contrat de l'API publique (plan P0 § 5.3) : record immuables, System.Text.Json en camelCase ----

public sealed record EtatVitrineDto(string Etat /* ouverte|fermee|indisponible */, DateTimeOffset? MajLe, bool GardesAJour, string? VersionReferentiel);

public sealed record PageDto<T>(IReadOnlyList<T> Elements, int Page, int Taille, int Total /* ≤ 100 */, DateTimeOffset MajLe);

public sealed record LieuDto(string Code, string Nom);

public sealed record PositionDto(double Lat, double Lon, string Precision); // "commune" | "commune_approchee"

public sealed record StatutOuvertureDto(
    string Code,            // ouverte | fermee | de_garde | fermee_exceptionnellement | inconnu
    string Libelle,
    DateTimeOffset? Jusqua,
    DateTimeOffset? ProchaineOuverture,
    DateTimeOffset CalculeLe);

public sealed record OfficineResumeDto(
    string Id, string Nom, string Adresse, LieuDto Commune, LieuDto Wilaya,
    string Telephone, string? Telephone2, StatutOuvertureDto Statut,
    double? DistanceKm, bool MemeCommune, bool DeGarde);

public sealed record PlageDto(string Debut, string Fin);

public sealed record JourHorairesDto(int Jour /* 1=lundi…7=dimanche */, string Libelle, IReadOnlyList<PlageDto> Plages);

public sealed record ExceptionDto(DateOnly Du, DateOnly Au, string Nature /* fermee|horaires */, IReadOnlyList<PlageDto> Plages);

public sealed record GardeResumeDto(string Type /* nuit|week_end|ferie */, DateTimeOffset Debut, DateTimeOffset Fin);

public sealed record OfficineFicheDto(
    string Id, string Nom, string Adresse, LieuDto Commune, LieuDto? Daira, LieuDto Wilaya, PositionDto Position,
    string Telephone, string? Telephone2, StatutOuvertureDto Statut,
    IReadOnlyList<JourHorairesDto> Semaine, IReadOnlyList<ExceptionDto> Exceptions /* 30 prochains jours */,
    string Feries /* ferme|normal */, IReadOnlyList<GardeResumeDto> Gardes /* 8 prochains jours */,
    string LienItineraire, DateTimeOffset MajLe);

public sealed record GardeDto(
    string? OfficineId, string Nom, string? Adresse, string? Telephone,
    LieuDto Commune, LieuDto Wilaya, string Type, string Zone /* commune|wilaya */,
    DateTimeOffset Debut, DateTimeOffset Fin, bool EnCours, double? DistanceKm, bool MemeCommune);

public sealed record GardesDto(bool AJour, DateTimeOffset? MajLe, string Quand, IReadOnlyList<GardeDto> Gardes /* ≤ 50 */);

public sealed record CommuneRefDto(int Id, string Wilaya, int? Daira, string Nom, string? NomAr, double Lat, double Lon, bool Approchee);

public sealed record WilayaRefDto(string Code, string Nom, string? NomAr);

public sealed record ReferentielDto(string Version, IReadOnlyList<WilayaRefDto> Wilayas, IReadOnlyList<CommuneRefDto> Communes);

/// <summary>Mentions légales (GET /api/v1/mentions) : chaque valeur est null tant que l'éditeur ne l'a pas renseignée.</summary>
public sealed record MentionsDto(MentionsEditeurDto Editeur, MentionsHebergeurDto Hebergeur, MentionsDroitsDto Droits, int? JournalProxyJours);

public sealed record MentionsEditeurDto(string? RaisonSociale, string? FormeJuridique, string? Adresse, string? Rc, string? Nif, string? Directeur, string? Telephone, string? Courriel);

public sealed record MentionsHebergeurDto(string? Nom, string? Adresse, string? Telephone);

public sealed record MentionsDroitsDto(string? Adresse, string? Courriel);
