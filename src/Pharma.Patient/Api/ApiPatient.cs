using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Securite;

namespace Pharma.Patient.Api;

/// <summary>Corps de POST /comptes. Le téléphone n'est jamais renvoyé, ni journalisé.</summary>
public sealed record CreationCompteDto(string? Telephone, string? Prenom, string? Langue, string? VersionConditions, string? EmpreinteConditions = null);

/// <summary>Corps de POST /consentements/{type} : version du texte lu par le patient (langue et empreinte SHA-256 du texte facultatives, contrôlées si présentes).</summary>
public sealed record ConsentementDto(string? Version, string? Langue = null, string? Empreinte = null);

/// <summary>
/// Routes publiques du service patient, lot Q1 (plan § 6.1) : comptes, activation, /moi, consentements, avertissement. Cookie de session
/// HttpOnly + Secure + SameSite=Strict ; erreurs en ProblemDetails (code stable). Les routes d'ordonnances, de recours et d'officines (lot Q2) sont dans ApiOrdonnances.
/// </summary>
public static class ApiPatient
{
    public const string Racine = "/api/patient/v1";

    public static void Mapper(WebApplication app)
    {
        var g = app.MapGroup(Racine);

        g.MapGet("/avertissement", async (OptionsPatient o, DepotPatient depot, CancellationToken ct) => Json(200, new
        {
            // Interrupteur de l'éditeur (script 006) : faux = nouveaux comptes et nouveaux envois refusés, le suivi reste ouvert
            envois = await depot.EnvoisOuvertsAsync(ct),
            version = o.Textes.VersionAvertissement,
            textes = new { fr = Textes.Avertissement("fr"), ar = Textes.Avertissement("ar"), en = Textes.Avertissement("en") },
            empreintes = new { fr = TextesConsentement.Empreinte(TypesConsentement.Avertissement, "fr"), ar = TextesConsentement.Empreinte(TypesConsentement.Avertissement, "ar"), en = TextesConsentement.Empreinte(TypesConsentement.Avertissement, "en") },
            caseAcceptation = new { fr = Textes.CaseJAiCompris("fr"), ar = Textes.CaseJAiCompris("ar"), en = Textes.CaseJAiCompris("en") },
            versions = new { conditions = o.Textes.VersionConditions, ordonnance = o.Textes.VersionOrdonnance, avertissement = o.Textes.VersionAvertissement },
        }));

        // Textes exacts des consentements (version, texte, empreinte SHA-256) : l'application montre CE texte et renvoie son empreinte (2026-12-13)
        g.MapGet("/consentements/textes", (OptionsPatient o) => Json(200, new
        {
            textes = TextesConsentement.AEnregistrer(o.Textes).Select(x => new { type = x.Type, version = x.Version, langue = x.Langue, texte = x.Texte, empreinte = TextesConsentement.Empreinte(x.Texte) }),
        }));

        g.MapPost("/comptes", async (HttpContext ctx, CreationCompteDto dto, ServiceComptes comptes, LimitesPatient limites, CoffreCles coffre, OptionsPatient o, TimeProvider horloge, CancellationToken ct) =>
        {
            // Limite par numéro avant tout accès à la base (empreinte seulement) ; un numéro invalide est refusé par le service
            if (Saisies.TryNormaliserTelephone(dto.Telephone, out var e164) && limites.AcquerirNumero(coffre.EmpreinteTelephone(e164)) is { } attente)
            {
                ctx.Response.Headers.RetryAfter = LimitesPatient.EnTeteRetryAfter(attente);
                return Erreur(ctx, new Refus(429, "trop_de_requetes"), o);
            }
            var r = await comptes.CreerAsync(new DemandeCreation(dto.Telephone, dto.Prenom, dto.Langue, dto.VersionConditions, dto.EmpreinteConditions), ct);
            if (!r.Succes) return Erreur(ctx, r.Erreur!, o);
            var c = r.Valeur!;
            PoserCookie(ctx, o, c.JetonSession, c.SessionExpireLe, horloge.GetUtcNow());
            return Json(201, new
            {
                compte = new { prenom = c.Prenom, langue = c.Langue, etat = EtatsCompte.AActiver },
                activation = new { code = c.CodeActivation, expireLe = Textes.HeureAlgerie(c.ActivationExpireLe) },
                session = new { expireLe = Textes.HeureAlgerie(c.SessionExpireLe) },
            });
        });

        g.MapGet("/comptes/activation", (HttpContext ctx, ServiceComptes comptes, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            AvecSession(ctx, sessions, o, ct, async s =>
            {
                var e = await comptes.EtatActivationAsync(s, ct);
                return Json(200, new { etat = e.Etat, expireLe = e.ExpireLe is { } x ? Textes.HeureAlgerie(x) : (DateTimeOffset?)null });
            }));

        g.MapPost("/comptes/activation/renouveler", (HttpContext ctx, ServiceComptes comptes, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            AvecSession(ctx, sessions, o, ct, async s =>
            {
                var r = await comptes.RenouvelerActivationAsync(s, ct);
                return r.Succes ? Json(200, new { code = r.Valeur!.Code, expireLe = Textes.HeureAlgerie(r.Valeur.ExpireLe) }) : Erreur(ctx, r.Erreur!, o);
            }));

        g.MapGet("/moi", (HttpContext ctx, ServiceComptes comptes, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            AvecSession(ctx, sessions, o, ct, async s => Json(200, await comptes.VueAsync(s, ct))));

        g.MapGet("/moi/donnees", (HttpContext ctx, ServiceComptes comptes, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            AvecSession(ctx, sessions, o, ct, async s => await comptes.ExporterAsync(s, ct) is { } export ? Json(200, export) : Erreur(ctx, new Refus(401, "non_connecte"), o)));

        g.MapDelete("/moi", (HttpContext ctx, ServiceComptes comptes, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            AvecSession(ctx, sessions, o, ct, async s =>
            {
                var r = await comptes.SupprimerAsync(s, ct);
                if (!r.Succes) return Erreur(ctx, r.Erreur!, o);
                EffacerCookie(ctx, o);
                return Json(202, new { suppression = "effectuee" });
            }));

        g.MapPost("/consentements/{type}", (HttpContext ctx, string type, ConsentementDto dto, ServiceConsentements consentements, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            AvecSession(ctx, sessions, o, ct, async s =>
            {
                var r = await consentements.DonnerAsync(s, type, dto.Version, ct, dto.Langue, dto.Empreinte);
                return r.Succes ? Json(200, r.Valeur) : Erreur(ctx, r.Erreur!, o);
            }));

        g.MapDelete("/consentements/{type}", (HttpContext ctx, string type, ServiceConsentements consentements, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            AvecSession(ctx, sessions, o, ct, async s =>
            {
                var r = await consentements.RetirerAsync(s, type, ct);
                return r.Succes ? Json(200, new { retire = true }) : Erreur(ctx, r.Erreur!, o);
            }));

        ApiOrdonnances.Mapper(g);
        ApiDemandes.Mapper(g);
    }

    internal static async Task<IResult> AvecSession(HttpContext ctx, ServiceSessions sessions, OptionsPatient o, CancellationToken ct, Func<LigneSession, Task<IResult>> suite)
    {
        var s = await sessions.AuthentifierAsync(ctx.Request.Cookies[o.Sessions.NomCookie], ct);
        if (s is null)
        {
            EffacerCookie(ctx, o);
            return Erreur(ctx, new Refus(401, "non_connecte"), o);
        }
        return await suite(s);
    }

    internal static IResult Json(int statut, object? corps) => Results.Json(corps, Problemes.Json, "application/json; charset=utf-8", statut);

    internal static IResult Erreur(HttpContext ctx, Refus r, OptionsPatient o) =>
        new ResultatProbleme(r.Statut, r.Code, o.Public.UrlPublique, r.FinLe);

    private static void PoserCookie(HttpContext ctx, OptionsPatient o, string jeton, DateTimeOffset expire, DateTimeOffset maintenant) =>
        ctx.Response.Cookies.Append(o.Sessions.NomCookie, jeton, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true,
            Expires = expire,
            MaxAge = expire - maintenant,
        });

    private static void EffacerCookie(HttpContext ctx, OptionsPatient o) =>
        ctx.Response.Cookies.Delete(o.Sessions.NomCookie, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true });

    private sealed class ResultatProbleme(int statut, string code, string urlPublique, DateTimeOffset? finLe) : IResult
    {
        public Task ExecuteAsync(HttpContext ctx) => Problemes.EcrireAsync(ctx, statut, code, urlPublique, finLe);
    }
}
