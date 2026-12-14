using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Pharma.Patient.Comptes;
using Pharma.Patient.Ordonnances;

namespace Pharma.Patient.Api;

/// <summary>Corps de POST /ordonnances : choix ordonnés (une enveloppe chiffrée par officine) et versions des textes acceptés.</summary>
public sealed record CreationOrdonnanceDto(List<ChoixOrdonnanceDto>? Choix, int? NbPages, List<VersionTexteDto>? Consentements);

public sealed record ChoixOrdonnanceDto(string? OfficineId, int Ordre, int Taille, int Morceaux);

public sealed record VersionTexteDto(string? Type, string? Version, string? Langue = null, string? Empreinte = null);

/// <summary>Corps de POST /ordonnances/{id}/renvoyer : taille de la nouvelle enveloppe et nombre de morceaux (même officine que le refus).</summary>
public sealed record RenvoiOrdonnanceDto(int Taille, int Morceaux, int? NbPages);

public sealed record PropositionReponseDto(bool Accepte, bool AccordHorsWilaya);

public sealed record AjoutOfficineDto(string? OfficineId);

public sealed record RecoursDemandeDto(string? Decision, string? Texte);

/// <summary>
/// Routes publiques du lot Q2 (plan § 6.1), cookie de session comme au lot Q1 : officines, envoi d'ordonnance en morceaux, suivi, renvoi,
/// proposition, ajout d'officine, annulation, recours. Aucune route ne renvoie de téléphone ni d'image.
/// </summary>
public static partial class ApiOrdonnances
{
    [GeneratedRegex("^/api/patient/v1/ordonnances/[0-9a-fA-F-]{36}/morceaux/?$", RegexOptions.IgnoreCase)]
    private static partial Regex RouteMorceau();

    /// <summary>Vrai pour la seule route qui reçoit des octets (application/octet-stream) et non du JSON : POST /ordonnances/{id}/morceaux.</summary>
    public static bool EstRouteMorceau(string? chemin) => chemin is not null && RouteMorceau().IsMatch(chemin);

    public static void Mapper(RouteGroupBuilder g)
    {
        // Lieux où une officine adhérente reçoit les ordonnances (2026-12-05) : sert au choix de la wilaya et de la commune dans Qarib
        g.MapGet("/lieux", (HttpContext ctx, ServiceOrdonnances service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async _ => ApiPatient.Json(200, await service.LieuxAsync(ct))));

        g.MapGet("/officines", (HttpContext ctx, string? commune, ServiceOrdonnances service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async _ =>
            {
                var r = await service.OfficinesAsync(commune, ct);
                return r.Succes ? ApiPatient.Json(200, r.Valeur) : ApiPatient.Erreur(ctx, r.Erreur!, o);
            }));

        g.MapPost("/ordonnances", (HttpContext ctx, CreationOrdonnanceDto dto, ServiceOrdonnances service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async s =>
            {
                var r = await service.CreerAsync(s, new DemandeEnvoi(dto.Choix?.Select(c => new ChoixDemande(c.OfficineId, c.Ordre, c.Taille, c.Morceaux)).ToList(), dto.NbPages,
                    dto.Consentements?.Select(v => new VersionAcceptee(v.Type, v.Version, v.Langue, v.Empreinte)).ToList()), ct);
                return r.Succes ? ApiPatient.Json(202, r.Valeur) : ApiPatient.Erreur(ctx, r.Erreur!, o);
            }));

        g.MapPost("/ordonnances/{id:guid}/morceaux", (HttpContext ctx, Guid id, string? officine, int? n, ServiceOrdonnances service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async s =>
            {
                if (n is null) return ApiPatient.Erreur(ctx, new Refus(400, "parametres"), o);
                var max = o.Ordonnances.TailleMorceauMaxOctets;
                if (ctx.Request.ContentLength > max) return ApiPatient.Erreur(ctx, new Refus(413, "trop_gros"), o);
                // Le corps de cette route (octets chiffrés) dépasse la limite générale : relevée ici, avant toute lecture
                if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } taille) taille.MaxRequestBodySize = max + 1;
                var corps = await LireBorneAsync(ctx.Request.Body, max, ct);
                if (corps is null) return ApiPatient.Erreur(ctx, new Refus(413, "trop_gros"), o);
                var r = await service.RecevoirMorceauAsync(s, id, officine, n.Value, corps, ct);
                return r.Succes ? ApiPatient.Json(200, r.Valeur) : ApiPatient.Erreur(ctx, r.Erreur!, o);
            }));

        g.MapGet("/ordonnances", (HttpContext ctx, ServiceOrdonnances service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async s => ApiPatient.Json(200, await service.ListerAsync(s, ct))));

        g.MapGet("/ordonnances/{id:guid}", (HttpContext ctx, Guid id, ServiceOrdonnances service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async s =>
            {
                var r = await service.DetailAsync(s, id, ct);
                return r.Succes ? ApiPatient.Json(200, r.Valeur) : ApiPatient.Erreur(ctx, r.Erreur!, o);
            }));

        g.MapPost("/ordonnances/{id:guid}/renvoyer", (HttpContext ctx, Guid id, RenvoiOrdonnanceDto dto, ServiceOrdonnances service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async s =>
            {
                var r = await service.RenvoyerAsync(s, id, new DemandeRenvoi(dto.Taille, dto.Morceaux, dto.NbPages), ct);
                return r.Succes ? ApiPatient.Json(202, r.Valeur) : ApiPatient.Erreur(ctx, r.Erreur!, o);
            }));

        g.MapPost("/ordonnances/{id:guid}/proposition", (HttpContext ctx, Guid id, PropositionReponseDto dto, ServiceOrdonnances service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async s =>
            {
                var r = await service.RepondreAsync(s, id, dto.Accepte, dto.AccordHorsWilaya, ct);
                return r.Succes ? ApiPatient.Json(200, new { envoye = true }) : ApiPatient.Erreur(ctx, r.Erreur!, o);
            }));

        g.MapPost("/ordonnances/{id:guid}/ajouter-officine", (HttpContext ctx, Guid id, AjoutOfficineDto dto, ServiceOrdonnances service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async s =>
            {
                var r = await service.AjouterOfficineAsync(s, id, dto.OfficineId, ct);
                return r.Succes ? ApiPatient.Json(202, new { envoye = true }) : ApiPatient.Erreur(ctx, r.Erreur!, o);
            }));

        g.MapDelete("/ordonnances/{id:guid}", (HttpContext ctx, Guid id, ServiceOrdonnances service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async s =>
            {
                var r = await service.AnnulerAsync(s, id, ct);
                return r.Succes ? Results.NoContent() : ApiPatient.Erreur(ctx, r.Erreur!, o);
            }));

        g.MapPost("/recours", (HttpContext ctx, RecoursDemandeDto dto, ServiceRecours service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async s =>
            {
                var r = await service.DeposerAsync(s, dto.Decision, dto.Texte, ct);
                return r.Succes ? ApiPatient.Json(202, r.Valeur) : ApiPatient.Erreur(ctx, r.Erreur!, o);
            }));

        g.MapGet("/recours", (HttpContext ctx, ServiceRecours service, ServiceSessions sessions, OptionsPatient o, CancellationToken ct) =>
            ApiPatient.AvecSession(ctx, sessions, o, ct, async s => ApiPatient.Json(200, await service.ListerAsync(s, ct))));
    }

    /// <summary>Lit au plus « max » octets ; null si le flux en contient davantage.</summary>
    internal static async Task<byte[]?> LireBorneAsync(Stream flux, long max, CancellationToken ct)
    {
        using var memoire = new MemoryStream();
        var tampon = new byte[81920];
        long total = 0;
        int lus;
        while ((lus = await flux.ReadAsync(tampon, ct)) > 0)
        {
            total += lus;
            if (total > max) return null;
            memoire.Write(tampon, 0, lus);
        }
        return memoire.ToArray();
    }
}
