using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Offre;
using Pharma.Application.Patients.Qarib;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Statistiques Tracodex Qarib du poste (pack Pilotage, droit « rapports.ventes ») : lecture seule, aucune donnée du patient. Les noms d'employés
/// ne sont rendus qu'au titulaire, et le filtre « utilisateurId » lui est réservé (403 sinon, refusé par le cas d'usage). Paramètre invalide : 422 ProblemDetails (gestionnaire d'erreurs commun).
/// </summary>
internal static class PilotageQaribEndpoints
{
    public static void MapPilotageQarib(this RouteGroupBuilder api)
    {
        var groupe = api.MapGroup("/pilotage/qarib");

        // ?du=AAAA-MM-JJ&au=AAAA-MM-JJ&utilisateurId=&grain=semaine|mois
        groupe.MapGet("", async (DateOnly? du, DateOnly? au, long? utilisateurId, string? grain, ObtenirStatistiquesQarib obtenir, ClaimsPrincipal user, CancellationToken ct) =>
            {
                if (du is null || au is null) return Results.Problem("Les dates du et au sont obligatoires.", statusCode: StatusCodes.Status400BadRequest);
                return Results.Ok(VersDto(await obtenir.ExecuterAsync(du.Value, au.Value, utilisateurId, grain, user.UtilisateurId(), ct)));
            })
           .ExigerPermission(Permissions.RapportsVentes).ExigerPack(PacksOffre.Pilotage);

        // ?indicateur=...&du=&au=&utilisateurId=&motif=&auteur=&famille=qarib|autres&page=&taille=
        groupe.MapGet("/detail", async (string? indicateur, DateOnly? du, DateOnly? au, long? utilisateurId, string? motif, string? auteur, string? famille, int? page, int? taille,
                ListerDetailStatistiquesQarib lister, ClaimsPrincipal user, CancellationToken ct) =>
            {
                if (du is null || au is null) return Results.Problem("Les dates du et au sont obligatoires.", statusCode: StatusCodes.Status400BadRequest);
                var p = await lister.ExecuterAsync(indicateur, du.Value, au.Value, utilisateurId, motif, auteur, famille, page, taille, user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<LigneStatQaribDto>(
                    p.Lignes.Select(l => new LigneStatQaribDto(new DateTimeOffset(DateTime.SpecifyKind(l.LeUtc, DateTimeKind.Utc)), l.Evenement, l.Motif, l.Auteur, l.Employe, l.VenteNumero, l.Montant)).ToList(),
                    p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.RapportsVentes).ExigerPack(PacksOffre.Pilotage);
    }

    private static StatistiquesQaribDto VersDto(StatistiquesQaribResultat r)
    {
        static VentesCompareesDto V(VentesComparees v) => new(v.Nombre, v.ChiffreAffaires, v.PanierMoyen, v.PartCaPct, v.Annulees, v.TauxAnnulationPct, v.PartTiersPayantPct, v.Retours, v.MontantRendu, v.PerteDetruite);
        return new StatistiquesQaribDto(r.Du, r.Au, r.DonneesDepuis, r.AttributionPartielle, r.RejetsNominatifsMasques,
            new EntonnoirQaribDto(r.Entonnoir.Recues, r.Entonnoir.Conformes, r.Entonnoir.NonConformes, r.Entonnoir.Signalees, r.Entonnoir.Declinees, r.Entonnoir.Reservees, r.Entonnoir.Retirees, r.Entonnoir.Annulees, r.Entonnoir.Echues),
            new ReservationsNonHonoreesDto(r.ReservationsNonHonorees.Annulees, r.ReservationsNonHonorees.Echues, r.ReservationsNonHonorees.MontantAnnonceNonVendu),
            r.RejetsParMotif.Select(c => new CompteMotifDto(c.Code, c.Libelle, c.Nombre)).ToList(), r.RejetsParEmploye.Select(c => new CompteEmployeDto(c.UtilisateurId, c.Nom, c.Nombre)).ToList(),
            r.AnnulationsParAuteur.Select(c => new CompteMotifDto(c.Code, c.Libelle, c.Nombre)).ToList(), r.AnnulationsParEmploye.Select(c => new CompteEmployeDto(c.UtilisateurId, c.Nom, c.Nombre)).ToList(),
            V(r.Qarib), V(r.AutresOrdonnances), r.Evolution.Select(p => new PointEvolutionDto(p.Debut, p.Qarib, p.AutresOrdonnances, p.CaQarib, p.CaAutres)).ToList());
    }
}
