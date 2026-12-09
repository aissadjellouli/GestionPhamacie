using Npgsql;
using Pharma.Cloud.Api.Patients;
using Pharma.Cloud.Api.Reception;
using Pharma.Cloud.Api.Securite;
using Pharma.Shared;

namespace Pharma.Cloud.Api.Materiel;

/// <summary>
/// Routes du service matériel pour le poste d'une officine (lot 5, script central 108) sous <c>/api/v1/materiel</c>, au certificat et au jeton de
/// l'officine (comme <c>GET /api/v1/gardes</c>). Routes minces : les règles sont dans les fonctions cloud_poste_materiel_*. Résultat métier :
/// 200 avec un « statut » stable ; 401 certificat ou jeton refusé ; 503 réponse vide de la base. Aucun texte saisi dans les journaux.
/// </summary>
public static class MaterielRoutes
{
    public static void Mapper(RouteGroupBuilder v1, PatientsRoutes.Authentifier appelantAsync)
    {
        v1.MapGet("/materiel", (HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => MaterielPoste.EtatAsync(db, a.Officine, a.EmpreinteCertificat, ct))).RequireRateLimiting("officine");

        v1.MapGet("/materiel/demandes/{id:long}/lignes", (long id, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => MaterielPoste.LignesAsync(db, a.Officine, a.EmpreinteCertificat, "demande", id, ct))).RequireRateLimiting("officine");

        v1.MapGet("/materiel/devis/{id:long}/lignes", (long id, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => MaterielPoste.LignesAsync(db, a.Officine, a.EmpreinteCertificat, "devis", id, ct))).RequireRateLimiting("officine");

        v1.MapPost("/materiel/devis", (DemandeDevisMaterielCentralDto d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a =>
            {
                var r = await MaterielPoste.DemanderDevisAsync(db, a.Officine, a.EmpreinteCertificat, d, ct);
                Journal(ctx).LogInformation("Officine {Officine} : demande de devis de matériel depuis le poste, statut {Statut}", a.Officine, r.Statut);
                return r;
            })).RequireRateLimiting("officine");

        v1.MapPost("/materiel/pannes", (SignalementMaterielCentralDto d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a =>
            {
                var r = await MaterielPoste.SignalerAsync(db, a.Officine, a.EmpreinteCertificat, d, ct);
                Journal(ctx).LogInformation("Officine {Officine} : panne de matériel signalée depuis le poste, statut {Statut}", a.Officine, r.Statut);
                return r;
            })).RequireRateLimiting("officine");
    }

    private static ILogger Journal(HttpContext ctx) => ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Pharma.Cloud.Materiel");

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
