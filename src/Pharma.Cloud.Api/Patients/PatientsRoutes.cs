using System.Text.RegularExpressions;
using Npgsql;
using Pharma.Cloud.Api.Reception;
using Pharma.Cloud.Api.Securite;
using Pharma.Shared;
using Pharma.Shared.Patient;

namespace Pharma.Cloud.Api.Patients;

/// <summary>
/// Routes de Tracodex Qarib « ordonnance et réservation » pour le poste d'une officine (lot C5) sous <c>/api/v1/patients</c>, au certificat et au jeton de l'officine
/// (comme <c>GET /api/v1/gardes</c>) ; contrat dans <c>docs/taches/2026-12-01-application-patient/contrat-api-ordonnance.md</c>. Chaque route est mince : le contrôle de
/// forme, puis la fonction centrale (scripts 091 à 093) qui porte toutes les règles. Résultat métier : 200 avec un « statut » stable ; 401 certificat ou jeton refusé ;
/// 400 forme ; 404 service non configuré ; 503 base saturée ou service patient injoignable. Jamais de donnée de santé ni de téléphone dans les journaux.
/// </summary>
public static partial class PatientsRoutes
{
    public delegate Task<(AppelantSync?, IResult?)> Authentifier(HttpContext ctx, CancellationToken ct);

    [GeneratedRegex("^[A-Za-z0-9_-]{16,128}$")]
    private static partial Regex JetonActivation();

    [GeneratedRegex("^[A-Za-z0-9_.:-]{1,64}$")]
    private static partial Regex ReferenceVente();

    private const long EmployeMax = 9_000_000_000_000_000L;

    public static void Mapper(RouteGroupBuilder v1, Authentifier appelantAsync)
    {
        // ---- état, charte, file ----
        v1.MapGet("/patients/etat", (HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => PatientsPoste.EtatAsync(db, a.Officine, a.EmpreinteCertificat, ct))).RequireRateLimiting("officine");

        v1.MapGet("/patients/charte", (string? langue, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste<object?>(ctx, appelantAsync, ct, async a => await PatientsPoste.CharteAsync(db, a.Officine, a.EmpreinteCertificat, langue, ct) is { } charte
                ? charte : Results.Problem("Aucune version de la charte n'est publiée.", statusCode: 404))).RequireRateLimiting("officine");

        v1.MapGet("/patients/file", (DateTimeOffset? depuis, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => PatientsPoste.FileAsync(db, a.Officine, a.EmpreinteCertificat, depuis?.ToUniversalTime(), ct))).RequireRateLimiting("officine");

        // ---- enveloppe chiffrée, accusés ----
        v1.MapGet("/patients/dossiers/{id:guid}/enveloppe", (Guid id, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste<object?>(ctx, appelantAsync, ct, async a =>
            {
                var (statut, contenu, empreinte, cleId) = await PatientsPoste.EnveloppeAsync(db, a.Officine, a.EmpreinteCertificat, id, ct);
                if (statut == "ok" && contenu is not null)
                {
                    ctx.Response.Headers["X-Qarib-Empreinte"] = empreinte;
                    ctx.Response.Headers["X-Qarib-Cle"] = cleId;
                    return Results.File(contenu, "application/octet-stream");
                }
                return Results.Problem(statut == "efface" ? "Enveloppe déjà effacée." : "Dossier inconnu pour cette officine.", statusCode: statut == "efface" ? 410 : 404);
            })).RequireRateLimiting("officine");

        v1.MapPost("/patients/dossiers/{id:guid}/accuse", (Guid id, AccuseEnveloppeQaribRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a => d.Empreinte is { Length: 64 } && d.Empreinte.All(Uri.IsHexDigit)
                ? (object)new StatutQaribCentralDto(await PatientsPoste.AccuserAsync(db, a.Officine, a.EmpreinteCertificat, id, d.Empreinte.ToLowerInvariant(), ct))
                : Results.Problem("Empreinte SHA-256 (64 hexadécimaux) attendue.", statusCode: 400))).RequireRateLimiting("officine");

        v1.MapPost("/patients/dossiers/{id:guid}/effacement", (Guid id, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a => new StatutQaribCentralDto(await PatientsPoste.EffacementAccuserAsync(db, a.Officine, a.EmpreinteCertificat, id, ct)))).RequireRateLimiting("officine");

        v1.MapPost("/patients/dossiers/{id:guid}/prendre", (Guid id, PrendreQaribRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a => EmployeValide(d.Employe)
                ? (object)new StatutQaribCentralDto(await PatientsPoste.PrendreAsync(db, a.Officine, a.EmpreinteCertificat, id, d.Employe, ct))
                : Results.Problem("Identifiant d'employé invalide.", statusCode: 400))).RequireRateLimiting("officine");

        // ---- jugement, lignes, signalement ----
        v1.MapPost("/patients/dossiers/{id:guid}/juger", (Guid id, JugerQaribRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a =>
            {
                if (!EmployeValide(d.Employe) || d.Decision is not ("conforme" or "non_conforme") || (d.Motif?.Length ?? 0) > 40 || (d.Commentaire?.Length ?? 0) > 600)
                    return Results.Problem("Jugement invalide : décision, motif ou employé.", statusCode: 400);
                return (object)await PatientsPoste.JugerAsync(db, a.Officine, a.EmpreinteCertificat, id, d, ct);
            })).RequireRateLimiting("officine");

        v1.MapPost("/patients/dossiers/{id:guid}/lignes", (Guid id, DesignerLignesQaribRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a =>
            {
                if (!EmployeValide(d.Employe) || d.Lignes is not { Count: >= 1 and <= 30 } lignes
                    || lignes.Any(l => string.IsNullOrWhiteSpace(l.Libelle) || l.Libelle.Length > 200 || l.Quantite is < 1 or > 999 || l.ProduitId is <= 0 || l.Prix is < 0 or > 100_000_000m))
                    return Results.Problem("Lignes invalides : de 1 à 30, libellé, quantité de 1 à 999, produit et prix valides.", statusCode: 400);
                return (object)await PatientsPoste.DesignerLignesAsync(db, a.Officine, a.EmpreinteCertificat, id, d, ct);
            })).RequireRateLimiting("officine");

        // Refus à la réception sans ouvrir la photo (script 099) : passage au choix suivant du patient
        v1.MapPost("/patients/dossiers/{id:guid}/decliner", (Guid id, DeclinerQaribRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a => EmployeValide(d.Employe) && d.Motif is "pas_de_pharmacien" or "fermeture" or "surcharge" or "autre"
                ? (object)await PatientsPoste.DeclinerAsync(db, a.Officine, a.EmpreinteCertificat, id, d, ct)
                : Results.Problem("Refus invalide : motif ou employé.", statusCode: 400))).RequireRateLimiting("officine");
        v1.MapPost("/patients/dossiers/{id:guid}/signaler", (Guid id, SignalerQaribRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a => EmployeValide(d.Employe) && !string.IsNullOrWhiteSpace(d.Motif) && d.Motif.Length <= 40 && (d.Commentaire?.Length ?? 0) <= 600
                ? (object)await PatientsPoste.SignalerAsync(db, a.Officine, a.EmpreinteCertificat, id, d, ct)
                : Results.Problem("Signalement invalide : motif, commentaire ou employé.", statusCode: 400))).RequireRateLimiting("officine");

        // ---- proposition d'officine pour le complément, compléments à confirmer ----
        v1.MapGet("/patients/dossiers/{id:guid}/officines-proposables", (Guid id, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => PatientsPoste.PropositionAsync(db, a.Officine, a.EmpreinteCertificat, id, ct))).RequireRateLimiting("officine");

        v1.MapPost("/patients/dossiers/{id:guid}/proposer", (Guid id, ProposerQaribCentralRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a => EmployeValide(d.Employe) && d.OfficineId != Guid.Empty
                ? (object)await PatientsPoste.ProposerAsync(db, a.Officine, a.EmpreinteCertificat, id, d, ct)
                : Results.Problem("Proposition invalide : officine ou employé.", statusCode: 400))).RequireRateLimiting("officine");

        v1.MapGet("/patients/complements", (HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => PatientsPoste.ComplementsAsync(db, a.Officine, a.EmpreinteCertificat, ct))).RequireRateLimiting("officine");

        v1.MapPost("/patients/complements/{id:long}/repondre", (long id, RepondreComplementQaribRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a =>
            {
                if (!EmployeValide(d.Employe) || (d.Motif?.Length ?? 0) > 20 || d.Lignes is { Count: > 30 }
                    || d.Lignes?.Any(l => l.Ligne is < 1 or > 30 || l.ProduitId <= 0 || l.Prix is < 0 or > 100_000_000m) == true)
                    return Results.Problem("Réponse invalide : employé, motif ou lignes.", statusCode: 400);
                return (object)await PatientsPoste.RepondreComplementAsync(db, a.Officine, a.EmpreinteCertificat, id, d, ct);
            })).RequireRateLimiting("officine");

        // ---- retrait par code ----
        v1.MapPost("/patients/retrait/ouvrir", (RetraitOuvrirQaribRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a => !string.IsNullOrWhiteSpace(d.Code) && d.Code.Length <= 40
                ? (object)await PatientsPoste.RetraitOuvrirAsync(db, a.Officine, a.EmpreinteCertificat, d.Code, ct)
                : Results.Problem("Code de retrait attendu.", statusCode: 400))).RequireRateLimiting("officine");

        v1.MapPost("/patients/retrait/consommer", (RetraitConsommerQaribRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a => EmployeValide(d.Employe) && d.ReservationId != Guid.Empty && d.Reference is not null && ReferenceVente().IsMatch(d.Reference)
                ? (object)new StatutQaribCentralDto(await PatientsPoste.RetraitConsommerAsync(db, a.Officine, a.EmpreinteCertificat, d.ReservationId, d.Reference, d.Employe, ct))
                : Results.Problem("Retrait invalide : réservation, référence de vente ou employé.", statusCode: 400))).RequireRateLimiting("officine");

        // ---- réservations d'un dossier (ticket de préparation) et annulation sans encaissement : le patient n'est pas venu (script 096) ----
        v1.MapGet("/patients/dossiers/{id:guid}/reservations", (Guid id, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => PatientsPoste.ReservationsAsync(db, a.Officine, a.EmpreinteCertificat, id, ct))).RequireRateLimiting("officine");

        v1.MapGet("/patients/reservations", (HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, a => PatientsPoste.ReservationsAsync(db, a.Officine, a.EmpreinteCertificat, null, ct))).RequireRateLimiting("officine");

        // Réservations terminées (annulées ou échues) avec l'auteur de la fin, pour le journal statistique du poste (script 101)
        v1.MapGet("/patients/reservations/terminees", (DateTimeOffset? depuis, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a => depuis is { } d && (d < DateTimeOffset.UtcNow.AddDays(-31) || d > DateTimeOffset.UtcNow.AddDays(1))
                ? (object)Results.Problem("Date de départ hors de la fenêtre permise (31 jours).", statusCode: 400)
                : await PatientsPoste.ReservationsTermineesAsync(db, a.Officine, a.EmpreinteCertificat, depuis, ct))).RequireRateLimiting("officine");

        v1.MapPost("/patients/reservations/{id:guid}/annuler", (Guid id, AnnulerReservationQaribRequete d, HttpContext ctx, NpgsqlDataSource db, CancellationToken ct) =>
            Poste(ctx, appelantAsync, ct, async a => EmployeValide(d.Employe)
                ? (object)await PatientsPoste.AnnulerReservationAsync(db, a.Officine, a.EmpreinteCertificat, id, d.Employe, ct)
                : Results.Problem("Identifiant d'employé invalide.", statusCode: 400))).RequireRateLimiting("officine");

        // ---- activation d'un compte au comptoir (QR) : le service patient répond, le central relaie ----
        v1.MapPost("/patients/activation/lecture", (ActivationQaribRequete d, HttpContext ctx, NpgsqlDataSource db, FournisseurRelaisPatient relais, CancellationToken ct) =>
            Poste<object?>(ctx, appelantAsync, ct, async a =>
            {
                if (!EmployeValide(d.Employe) || d.Jeton is null || !JetonActivation().IsMatch(d.Jeton)) return Results.Problem("QR d'activation invalide.", statusCode: 400);
                var service = relais.ObtenirOuNull();
                if (service is null) return Results.Problem("Le service patient n'est pas configuré sur ce serveur central.", statusCode: 404);
                var autorise = await PatientsPoste.ActivationLireAutoriseAsync(db, a.Officine, a.EmpreinteCertificat, d.Jeton, d.Employe, ct);
                if (autorise != "ok") return new ActivationLueQaribCentralDto(autorise, null, null);
                try
                {
                    var (statut, prenom, quatre) = await service.ActivationResumeAsync(d.Jeton, ct);
                    return new ActivationLueQaribCentralDto(statut, prenom, quatre);
                }
                catch (RelaisPatientException e) when (e.Statut != 0 || !ct.IsCancellationRequested) { return IndisponibleRelais(ctx, e); }
            })).RequireRateLimiting("officine");

        v1.MapPost("/patients/activation", (ActivationQaribRequete d, HttpContext ctx, NpgsqlDataSource db, FournisseurRelaisPatient relais, CancellationToken ct) =>
            Poste<object?>(ctx, appelantAsync, ct, async a =>
            {
                if (!EmployeValide(d.Employe) || d.Jeton is null || !JetonActivation().IsMatch(d.Jeton)) return Results.Problem("QR d'activation invalide.", statusCode: 400);
                var service = relais.ObtenirOuNull();
                if (service is null) return Results.Problem("Le service patient n'est pas configuré sur ce serveur central.", statusCode: 404);
                var (statut, id) = await PatientsPoste.ActiverAsync(db, a.Officine, a.EmpreinteCertificat, d.Jeton, d.Employe, ct);
                if (statut != "ok" || id is not { } activation) return new StatutQaribCentralDto(statut);
                try { await service.PousserMaintenantAsync(TimeSpan.FromSeconds(5), ct); }
                catch (RelaisPatientException) { /* le moteur reprend au passage suivant ; on attend le résultat ci-dessous */ }
                for (var essai = 0; essai < 12; essai++)
                {
                    if (service.ResultatActivation(activation) is { } code) return new StatutQaribCentralDto(code);
                    var (_, etat) = await PatientsPoste.ActivationEtatAsync(db, a.Officine, a.EmpreinteCertificat, activation, ct);
                    if (etat == "actif") return new StatutQaribCentralDto("ok");
                    if (etat is "expire") return new StatutQaribCentralDto("code_expire");
                    if (etat is "refuse") return new StatutQaribCentralDto("refuse");
                    await Task.Delay(500, ct);
                }
                ctx.Response.Headers.RetryAfter = "5";
                return Results.Problem("Le service patient n'a pas encore répondu : nouvel essai dans quelques secondes.", statusCode: 503);
            })).RequireRateLimiting("officine");
    }

    private static bool EmployeValide(long employe) => employe is > 0 and < EmployeMax;

    private static IResult IndisponibleRelais(HttpContext ctx, RelaisPatientException e)
    {
        ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Pharma.Cloud.Patients").LogWarning("Lecture d'un QR d'activation : service patient injoignable ({Code})", e.Code);
        ctx.Response.Headers.RetryAfter = "5";
        return Results.Problem("Le service patient est momentanément injoignable : nouvel essai dans quelques secondes.", statusCode: 503);
    }

    /// <summary>Authentifie l'officine (certificat et jeton), pose « no-store », exécute l'action ; certificat révoqué : 401 ; réponse vide de la base : 503.</summary>
    private static async Task<IResult> Poste<T>(HttpContext ctx, Authentifier appelantAsync, CancellationToken ct, Func<AppelantSync, Task<T>> action)
    {
        var (appelant, refus) = await appelantAsync(ctx, ct);
        if (appelant is null) return refus!;
        ctx.Response.Headers.CacheControl = "no-store";
        try
        {
            var r = await action(appelant);
            return r as IResult ?? Results.Ok(r);
        }
        catch (PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        catch (ReponseCentraleVideException v)
        {
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Pharma.Cloud.Patients").LogError("Officine {Officine} : aucune ligne rendue par {Fonction}", appelant.Officine, v.Fonction);
            return Results.Problem("Serveur central momentanément indisponible : nouvel essai plus tard.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
