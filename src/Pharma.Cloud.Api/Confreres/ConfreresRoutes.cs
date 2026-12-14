using Npgsql;
using Pharma.Cloud.Api.Patients;
using Pharma.Cloud.Api.Reception;
using Pharma.Cloud.Api.Securite;
using Pharma.Shared;

namespace Pharma.Cloud.Api.Confreres;

/// <summary>
/// Routes des demandes entre officines du groupe (lot 2c, script central 109) sous <c>/api/v1/confreres</c>, au certificat et au jeton de
/// l'officine. Routes minces : les règles sont dans les fonctions cloud_poste_confrere_*. Résultat métier : 200 avec un « statut » stable ;
/// 401 certificat ou jeton refusé ; 503 réponse vide de la base. Aucun nom de produit, d'employé ni raison dans les journaux.
/// </summary>
public static class ConfreresRoutes
{
    public static void Mapper(RouteGroupBuilder v1, PatientsRoutes.Authentifier appelantAsync)
    {
        v1.MapGet("/confreres/officines", (HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => ConfreresPoste.OfficinesAsync(db, a.Officine, a.EmpreinteCertificat, ct))).RequireRateLimiting("officine");

        v1.MapGet("/confreres/demandes", (DateTimeOffset? depuis, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => ConfreresPoste.FileAsync(db, a.Officine, a.EmpreinteCertificat, depuis, ct))).RequireRateLimiting("officine");

        v1.MapPost("/confreres/demandes", (EnvoiDemandeOfficineDto d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Ecrire(ctx, appelantAsync, ct, "demande envoyée", a => ConfreresPoste.DemanderAsync(db, a.Officine, a.EmpreinteCertificat, d, ct))).RequireRateLimiting("officine");

        v1.MapPost("/confreres/demandes/{id:guid}/reponse", (Guid id, ReponseConfrereRequete r, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Ecrire(ctx, appelantAsync, ct, "réponse", a => ConfreresPoste.RepondreAsync(db, a.Officine, a.EmpreinteCertificat, id, r, ct))).RequireRateLimiting("officine");

        v1.MapPost("/confreres/demandes/{id:guid}/remise", (Guid id, RemiseConfrereRequete r, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Ecrire(ctx, appelantAsync, ct, "remise", a => ConfreresPoste.RemettreAsync(db, a.Officine, a.EmpreinteCertificat, id, r, ct))).RequireRateLimiting("officine");

        v1.MapPost("/confreres/demandes/{id:guid}/annulation", (Guid id, AnnulationConfrereRequete r, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Ecrire(ctx, appelantAsync, ct, "annulation", a => ConfreresPoste.AnnulerAsync(db, a.Officine, a.EmpreinteCertificat, id, r, ct))).RequireRateLimiting("officine");

        v1.MapPost("/confreres/demandes/{id:guid}/cloture", (Guid id, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Ecrire(ctx, appelantAsync, ct, "clôture", a => ConfreresPoste.CloturerAsync(db, a.Officine, a.EmpreinteCertificat, id, ct))).RequireRateLimiting("officine");

        // H2-1 (script 121) : mise en relation avec une officine légère par son n° d'agrément (jamais écrit dans les journaux), retrait, liste
        v1.MapGet("/confreres/relations", (HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => ConfreresPoste.RelationsAsync(db, a.Officine, a.EmpreinteCertificat, ct))).RequireRateLimiting("officine");

        v1.MapPost("/confreres/relations", (DemandeRelationLegereRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Relation(ctx, appelantAsync, ct, "demande", a => ConfreresPoste.DemanderRelationAsync(db, a.Officine, a.EmpreinteCertificat, d, ct))).RequireRateLimiting("officine");

        v1.MapPost("/confreres/relations/{id:guid}/retrait", (Guid id, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Relation(ctx, appelantAsync, ct, "retrait", a => ConfreresPoste.RetirerRelationAsync(db, a.Officine, a.EmpreinteCertificat, id, ct))).RequireRateLimiting("officine");

        // Script 131 : relations reprises de la version légère, vues et retirées par l'ancienne officine légère passée au logiciel complet
        v1.MapGet("/confreres/relations/passees", (HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => ConfreresPoste.RelationsPasseesAsync(db, a.Officine, a.EmpreinteCertificat, ct))).RequireRateLimiting("officine");

        v1.MapPost("/confreres/relations/passees/{id:guid}/retrait", (Guid id, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Relation(ctx, appelantAsync, ct, "retrait (relation passée)", a => ConfreresPoste.RetirerRelationPasseeAsync(db, a.Officine, a.EmpreinteCertificat, id, ct))).RequireRateLimiting("officine");

        // H2-4 (script 124) : règlements et échanges hors demande avec une officine légère reliée ; montant ni produit dans les journaux
        v1.MapPost("/confreres/legeres/reglements", (AnnonceReglementLegereRequete r, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Mouvement(ctx, appelantAsync, ct, "règlement annoncé", a => ConfreresPoste.AnnoncerReglementAsync(db, a.Officine, a.EmpreinteCertificat, r, ct))).RequireRateLimiting("officine");

        v1.MapPost("/confreres/legeres/echanges", (AnnonceEchangeLegereRequete e, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Mouvement(ctx, appelantAsync, ct, "échange annoncé", a => ConfreresPoste.AnnoncerEchangeAsync(db, a.Officine, a.EmpreinteCertificat, e, ct))).RequireRateLimiting("officine");

        v1.MapPost("/confreres/legeres/mouvements/{id:guid}/traitement", (Guid id, TraitementMouvementLegereRequete t, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Mouvement(ctx, appelantAsync, ct, "réponse", a => ConfreresPoste.TraiterAsync(db, a.Officine, a.EmpreinteCertificat, id, t, ct))).RequireRateLimiting("officine");

        v1.MapGet("/confreres/legeres/mouvements", (DateTimeOffset? depuis, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => ConfreresPoste.MouvementsAsync(db, a.Officine, a.EmpreinteCertificat, depuis, ct))).RequireRateLimiting("officine");

        // H2-6 (script 127) : reprise des échanges d'une ancienne officine légère par son poste (une seule fois) ; nombres seulement au journal
        v1.MapGet("/confreres/legeres/reprise/etat", (HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => ConfreresPoste.RepriseEtatAsync(db, a.Officine, a.EmpreinteCertificat, ct))).RequireRateLimiting("officine");

        v1.MapGet("/confreres/legeres/reprise", (HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => ConfreresPoste.RepriseAsync(db, a.Officine, a.EmpreinteCertificat, ct))).RequireRateLimiting("officine");

        v1.MapPost("/confreres/legeres/reprise/notee", (RepriseLegereNoteeRequete r, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Mouvement(ctx, appelantAsync, ct, "reprise notée", a => ConfreresPoste.RepriseNoterAsync(db, a.Officine, a.EmpreinteCertificat, r, ct))).RequireRateLimiting("officine");

        // H2-7 (script 128) : invitation d'une pharmacie hors Tracodex (nom, wilaya, commune, téléphone de l'officine ; 10 par jour)
        v1.MapPost("/confreres/legeres/invitations", (InvitationLegereRequete r, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Mouvement(ctx, appelantAsync, ct, "invitation", a => ConfreresPoste.InviterAsync(db, a.Officine, a.EmpreinteCertificat, r, ct))).RequireRateLimiting("officine");
    }

    private static Task<IResult> Mouvement(HttpContext ctx, PatientsRoutes.Authentifier appelantAsync, CancellationToken ct, string action,
        Func<AppelantSync, Task<ReponseMouvementLegereDto>> ecriture) =>
        Poste(ctx, appelantAsync, ct, async a =>
        {
            var r = await ecriture(a);
            Journal(ctx).LogInformation("Officine {Officine} : mouvement avec une officine légère, {Action}, statut {Statut}", a.Officine, action, r.Statut);
            return r;
        });


    private static Task<IResult> Relation(HttpContext ctx, PatientsRoutes.Authentifier appelantAsync, CancellationToken ct, string action,
        Func<AppelantSync, Task<ReponseRelationLegereDto>> ecriture) =>
        Poste(ctx, appelantAsync, ct, async a =>
        {
            var r = await ecriture(a);
            Journal(ctx).LogInformation("Officine {Officine} : mise en relation avec une officine légère, {Action}, statut {Statut}", a.Officine, action, r.Statut);
            return r;
        });

    private static ILogger Journal(HttpContext ctx) => ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Pharma.Cloud.Confreres");

    private static Task<IResult> Ecrire(HttpContext ctx, PatientsRoutes.Authentifier appelantAsync, CancellationToken ct, string action,
        Func<AppelantSync, Task<ReponseDemandeOfficineDto>> ecriture) =>
        Poste(ctx, appelantAsync, ct, async a =>
        {
            var r = await ecriture(a);
            Journal(ctx).LogInformation("Officine {Officine} : demande entre officines, {Action}, statut {Statut}", a.Officine, action, r.Statut);
            return r;
        });

    /// <summary>Authentifie l'officine (certificat et jeton), pose « no-store », exécute l'action ; certificat révoqué : 401 ; réponse vide de la base : 503.</summary>
    private static async Task<IResult> Poste<T>(HttpContext ctx, PatientsRoutes.Authentifier appelantAsync, CancellationToken ct, Func<AppelantSync, Task<T>> action)
    {
        var (appelant, refus) = await appelantAsync(ctx, ct);
        if (appelant is null) return refus!;
        ctx.Response.Headers.CacheControl = "no-store";
        try
        {
            return Results.Ok(await action(appelant));
        }
        catch (PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        catch (ReponseCentraleVideException v)
        {
            Journal(ctx).LogError("Officine {Officine} : aucune ligne rendue par {Fonction}", appelant.Officine, v.Message);
            return Results.Problem("Serveur central momentanément indisponible : nouvel essai plus tard.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
