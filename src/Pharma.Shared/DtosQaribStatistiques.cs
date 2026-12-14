namespace Pharma.Shared;

// Statistiques Tracodex Qarib du poste (GET /api/pilotage/qarib et /api/pilotage/qarib/detail) : aucune donnée du patient.
// Noms d'employés réservés au titulaire (listes vides sinon, RejetsNominatifsMasques = vrai).

public sealed record StatistiquesQaribDto(DateOnly Du, DateOnly Au, DateOnly? DonneesDepuis, bool AttributionPartielle, bool RejetsNominatifsMasques,
    EntonnoirQaribDto Entonnoir, ReservationsNonHonoreesDto ReservationsNonHonorees, IReadOnlyList<CompteMotifDto> RejetsParMotif, IReadOnlyList<CompteEmployeDto> RejetsParEmploye,
    IReadOnlyList<CompteMotifDto> AnnulationsParAuteur, IReadOnlyList<CompteEmployeDto> AnnulationsParEmploye, VentesCompareesDto Qarib, VentesCompareesDto AutresOrdonnances,
    IReadOnlyList<PointEvolutionDto> Evolution);

public sealed record EntonnoirQaribDto(int Recues, int Conformes, int NonConformes, int Signalees, int Declinees, int Reservees, int Retirees, int Annulees, int Echues);

/// <summary>Réservations non honorées : annulées ou échues sans retrait. Le montant est « annoncé non vendu » (indicatif, la boîte reste en stock), jamais une perte.</summary>
/// <summary>Réservations annulées ou échues ; aucun montant (Qarib ne donne jamais de prix, 2026-12-13).</summary>
public sealed record ReservationsNonHonoreesDto(int Annulees, int Echues);

/// <summary>Code : « non_conforme:&lt;motif&gt;», « declinee:&lt;motif&gt;» pour les rejets (« sans_motif » quand le motif est absent) ; patient, employe, central, signalement, compte_supprime, echeance ou inconnu pour les annulations.</summary>
public sealed record CompteMotifDto(string Code, string Libelle, int Nombre);

public sealed record CompteEmployeDto(long UtilisateurId, string Nom, int Nombre);

/// <summary>ChiffreAffaires : ventes validées moins montants rendus (même définition que l'écran Rapports). MontantRendu : remboursé ou en avoir (pas une perte). PerteDetruite : boîtes rendues détruites à la valeur d'achat du lot.</summary>
public sealed record VentesCompareesDto(int Nombre, decimal ChiffreAffaires, decimal PanierMoyen, decimal PartCaPct, int Annulees, decimal TauxAnnulationPct,
    decimal PartTiersPayantPct, int Retours, decimal MontantRendu, decimal PerteDetruite);

/// <summary>Débuts de semaine (lundi) ou de mois ; CA brut des ventes validées de la famille.</summary>
public sealed record PointEvolutionDto(DateOnly Debut, int Qarib, int AutresOrdonnances, decimal CaQarib, decimal CaAutres);

public sealed record LigneStatQaribDto(DateTimeOffset Le, string Evenement, string? Motif, string? Auteur, string? Employe, string? VenteNumero, decimal? Montant);
