using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.Patients;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Droits des patients (loi 18-07, art. 35 ; script 243) : demandes d'accès et de rectification, gratuites, sous 10 jours. Droit
/// « patients.droits_personnes » sur toutes les routes, revérifié par le cas d'usage. Donnée personnelle et de santé : jamais gardée en cache.
/// </summary>
internal static class DroitsPersonnesEndpoints
{
    public static void MapDroitsPersonnes(this RouteGroupBuilder api)
    {
        var groupe = api.MapGroup("/patients/droits-personnes");

        // Patients inactifs (script 248) : anonymisation désactivée par défaut, titulaire seul (réglage, simulation, passage)
        var inactifs = api.MapGroup("/patients/inactifs");
        inactifs.MapGet("/anonymisation", async (AnonymiserPatientsInactifs a, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await a.LireAsync(user.UtilisateurId(), ct);
                return Results.Ok(new ReglageAnonymisationDto(r.Active, r.Annees, r.DerniereExecution, r.DernierNombre));
            })
           .ExigerTitulaire()
           .GererErreursMetier();
        inactifs.MapPut("/anonymisation", async (ReglageAnonymisationRequete r, AnonymiserPatientsInactifs a, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await a.ReglerAsync(r.Active, r.Annees, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerTitulaire()
           .GererErreursMetier();
        inactifs.MapPost("/anonymisation/executer", async (bool? simulation, AnonymiserPatientsInactifs a, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new NombreAnonymisesDto(await a.ExecuterAsync(simulation != false, user.UtilisateurId(), ct))))
           .ExigerTitulaire()
           .GererErreursMetier();

        groupe.MapGet("", async (string? statut, string? nature, DateOnly? du, DateOnly? au, bool? enRetard, string? q, long? patientId, int? page, int? taille,
                DroitsPersonnes droits, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                var p = await droits.ListerAsync(statut, nature, du, au, enRetard == true, q, patientId, DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                http.Response.Headers.CacheControl = "no-store";
                return Results.Ok(new PageDto<DemandeDroitPersonneDto>(p.Lignes.Select(VersDto).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.PatientsDroitsPersonnes)
           .GererErreursMetier();

        groupe.MapGet("/{id:long}", async (long id, DroitsPersonnes droits, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                var d = await droits.LireAsync(id, user.UtilisateurId(), ct);
                http.Response.Headers.CacheControl = "no-store";
                return Results.Ok(VersDto(d));
            })
           .ExigerPermission(Permissions.PatientsDroitsPersonnes)
           .GererErreursMetier();

        groupe.MapPost("", async (EnregistrerDemandeDroitRequete r, DroitsPersonnes droits, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await droits.EnregistrerAsync(r.PatientId, r.Nature, r.RecueLe, r.IdentiteVerifiee, r.Objet, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.PatientsDroitsPersonnes)
           .GererErreursMetier();

        // PDF de toutes les données du patient (demande d'accès) : gratuit, journalisé à chaque édition, jamais gardé en cache
        groupe.MapGet("/{id:long}/donnees.pdf", async (long id, DroitsPersonnes droits, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                var (pdf, nom) = await droits.EditerDonneesAsync(id, user.UtilisateurId(), ct);
                http.Response.Headers.CacheControl = "no-store";
                return Results.File(pdf, "application/pdf", nom);
            })
           .ExigerPermission(Permissions.PatientsDroitsPersonnes)
           .GererErreursMetier();

        groupe.MapPost("/{id:long}/traiter", async (long id, TraiterDemandeDroitRequete r, DroitsPersonnes droits, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await droits.TraiterAsync(id, r.Rectification, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.PatientsDroitsPersonnes)
           .GererErreursMetier();

        groupe.MapPost("/{id:long}/refuser", async (long id, RefuserDemandeDroitRequete r, DroitsPersonnes droits, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await droits.RefuserAsync(id, r.Motif, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.PatientsDroitsPersonnes)
           .GererErreursMetier();
    }

    private static DemandeDroitPersonneDto VersDto(DemandeDroitPersonne d) =>
        new(d.Id, d.PatientId, d.Patient, d.Nature, d.RecueLe, d.EcheanceLe, d.IdentiteVerifiee, d.Objet, d.Statut, d.AccesEditeLe, d.TraiteeLe, d.TraiteePar,
            d.Rectification, d.RefusMotif, d.CreeLe, d.CreePar, d.JoursRestants, d.Delai);
}
