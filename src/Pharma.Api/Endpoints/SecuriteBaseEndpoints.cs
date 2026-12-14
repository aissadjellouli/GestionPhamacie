using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.SecuriteBase;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Sécurité de la base (lot « export », 2026-12-13) : connexions à la base qui ne viennent pas de l'API, contrôle de la séparation des rôles (111b),
/// interventions d'un tiers sur le PC serveur. Réservé au pharmacien titulaire (rôle système, comme Notifications).
/// </summary>
internal static class SecuriteBaseEndpoints
{
    public static void MapSecuriteBase(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/admin/securite-base").ExigerTitulaire().GererErreursMetier();

        // État : pastille de la barre d'état (connexion non vue, rôles non séparés) et rubrique « Contrôles »
        g.MapGet("/etat", async (ConsulterSecuriteBase consulter, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var e = await consulter.EtatAsync(user.UtilisateurId(), ct);
            return Results.Ok(new EtatSecuriteBaseDto(e.ConnexionsNonVues, e.SeparationRolesFaite,
                e.JournauxNonProteges.Select(j => new JournalNonProtegeDto(j.Table, j.Proprietaire, j.ProprietaireEstApi, j.DeclencheurDesactive)).ToList(),
                e.SondeActive, e.DerniereLectureUtc, e.DerniereErreurUtc, e.EchecsConsecutifs, e.SessionsApi, e.SessionsHorsApi, e.IntervalleSecondes,
                e.VisibiliteComplete, e.Alerte));
        });

        // Connexions hors API, paginées et filtrées par le serveur : période (jour de détection), vues ou non, outil Tracodex ou non
        g.MapGet("/connexions", async (DateOnly? du, DateOnly? au, bool? vues, bool? outil, int? page, int? taille, ConsulterSecuriteBase consulter,
                ClaimsPrincipal user, CancellationToken ct) =>
        {
            var p = await consulter.ConnexionsAsync(user.UtilisateurId(), new FiltreConnexions(du, au, vues, outil), DemandePage.Lire(page, taille), ct);
            return Results.Ok(new PageDto<ConnexionExterneDto>(p.Lignes.Select(c => new ConnexionExterneDto(c.Id, c.DetecteeLe, c.Pid, c.DebutSession, c.Compte,
                c.Application, c.Adresse, c.OutilTracodex, c.InterventionId, c.AlerteEnvoyee, c.VueLe, c.VuePar)).ToList(), p.Total, p.Numero, p.Taille));
        });

        g.MapPost("/connexions/{id:long}/vue", async (long id, ConsulterSecuriteBase consulter, ClaimsPrincipal user, CancellationToken ct) =>
        {
            await consulter.MarquerVueAsync(user.UtilisateurId(), id, ct);
            return Results.NoContent();
        });

        g.MapGet("/interventions", async (int? page, int? taille, ConsulterSecuriteBase consulter, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var p = await consulter.InterventionsAsync(user.UtilisateurId(), DemandePage.Lire(page, taille), ct);
            return Results.Ok(new PageDto<InterventionTechniqueDto>(p.Lignes.Select(Vers).ToList(), p.Total, p.Numero, p.Taille));
        });

        // Détail d'une intervention, rapport compris (ouvert dans une fenêtre du poste)
        g.MapGet("/interventions/{id:long}", async (long id, ConsulterSecuriteBase consulter, ClaimsPrincipal user, CancellationToken ct) =>
            await consulter.InterventionAsync(user.UtilisateurId(), id, ct) is { } i
                ? Results.Ok(Vers(i))
                : Results.NotFound(new ErreurDto("Intervention introuvable.")));
    }

    private static InterventionTechniqueDto Vers(InterventionTechnique i) => new(i.Id, i.OuverteLe, i.FinPrevueLe, i.FermeeLe, i.CompteWindows, i.Intervenant,
        i.Societe, i.Motif, i.OuvertePar, i.Rapport, i.ARapport, i.RapportEnvoyeLe);
}
