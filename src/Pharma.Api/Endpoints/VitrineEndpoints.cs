using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.Vitrine;
using Pharma.Domain.Securite;
using Pharma.Domain.Vitrine;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Tracodex Qarib (vitrine publique), lot V1 (script 207) : horaires publics, exceptions, fiche publique, accord de publication et son
/// retrait ; relais de l'état de publication et du texte de la charte, lus au serveur central. Droit « vitrine.regler » sur chaque route,
/// vérifié par le serveur ; accord et retrait : pharmacien titulaire seul, mot de passe ressaisi. Aucun pack exigé (décision Q19 : la
/// synchronisation avec le central suffit, comme les gardes). Refus métier : 422 avec le champ en cause (convention de l'API locale).
/// </summary>
internal static class VitrineEndpoints
{
    public static void MapVitrine(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/vitrine");

        g.MapGet("", async (ConsulterVitrine c, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(VersDto(await c.ExecuterAsync(user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.VitrineRegler);

        g.MapPut("/horaires", async (HorairesVitrineRequete d, EnregistrerHorairesVitrine e, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await e.ExecuterAsync((d.Jours ?? []).Select(j => new JourHoraire(j.Jour, (j.Plages ?? []).Select(VersPlage).ToList())).ToList(), d.Feries,
                    user.UtilisateurId(), ct);
                return Results.Ok(new ReponseVitrineDto("ok"));
            })
           .ExigerPermission(Permissions.VitrineRegler);

        g.MapGet("/exceptions", async (int? page, int? taille, bool? aVenir, ListerExceptionsVitrine l, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await l.ExecuterAsync(aVenir, DemandePage.Lire(page, Math.Clamp(taille ?? 20, 10, 100)), user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<ExceptionVitrineDto>(p.Lignes.Select(VersDto).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.VitrineRegler);

        g.MapPost("/exceptions", async (ExceptionVitrineRequete d, AjouterExceptionVitrine a, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await a.ExecuterAsync(d.Du, d.Au, d.Nature, (d.Plages ?? []).Select(VersPlage).ToList(), d.Note, user.UtilisateurId(), ct);
                return r.Id is { } id
                    ? Results.Created($"/api/vitrine/exceptions/{id}", new ExceptionVitrineCreeeDto(id))
                    : Results.Json(new ErreurDto(AjouterExceptionVitrine.RefusChevauchement, "du"), statusCode: StatusCodes.Status409Conflict);
            })
           .ExigerPermission(Permissions.VitrineRegler);

        g.MapDelete("/exceptions/{id:long}", async (long id, RetirerExceptionVitrine r, ClaimsPrincipal user, CancellationToken ct) =>
                await r.ExecuterAsync(id, user.UtilisateurId(), ct)
                    ? Results.NoContent()
                    : Results.Json(new ErreurDto("Exception introuvable (déjà retirée ?)."), statusCode: StatusCodes.Status404NotFound))
           .ExigerPermission(Permissions.VitrineRegler);

        g.MapPut("/fiche", async (FichePubliqueDto d, EnregistrerFicheVitrine e, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await e.ExecuterAsync(new FichePublique(d.NomPublic, d.AdressePublique, d.Telephone1, d.Telephone2), user.UtilisateurId(), ct);
                return Results.Ok(new ReponseVitrineDto("ok"));
            })
           .ExigerPermission(Permissions.VitrineRegler);

        // Relais du serveur central (lot C2) : 503 avec le motif quand il ne répond pas (synchronisation non activée, injoignable, route absente)
        g.MapGet("/charte", async (string? langue, LireCharteVitrine l, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await l.ExecuterAsync(langue, user.UtilisateurId(), ct);
                return r.Charte is { } c
                    ? Results.Ok(new CharteVitrineDto(c.Version, c.Langue, c.Texte, c.Empreinte))
                    : Indisponible(r.Indisponible);
            })
           .ExigerPermission(Permissions.VitrineRegler);

        g.MapPost("/accord", async (AccordVitrineRequete d, DonnerAccordVitrine a, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await a.ExecuterAsync(d.Version, d.Empreinte, d.Langue, d.MotDePasse, user.UtilisateurId(), ct);
                return r.Statut switch
                {
                    ResultatAccordVitrine.Ok => Results.Ok(new ReponseVitrineDto("ok")),
                    ResultatAccordVitrine.VersionDepassee => Results.Json(new ErreurDto(
                        $"La charte a changé au serveur central (version {r.VersionCourante}) : relisez-la avant de donner votre accord.", "charte"),
                        statusCode: StatusCodes.Status409Conflict),
                    _ => Indisponible(r.Motif)
                };
            })
           .ExigerPermission(Permissions.VitrineRegler);

        g.MapPost("/retrait", async (RetraitVitrineRequete d, RetirerAccordVitrine r, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await r.ExecuterAsync(d.MotDePasse, user.UtilisateurId(), ct);
                return Results.Ok(new ReponseVitrineDto("ok"));
            })
           .ExigerPermission(Permissions.VitrineRegler);

        // Affiche A4 personnalisée (chantier « Diffusion ») : 200 avec Disponible faux et la raison tant que l'adresse officielle n'est pas réglée au central
        g.MapGet("/affiche", async (ConsulterAfficheVitrine c, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var a = await c.ExecuterAsync(user.UtilisateurId(), ct);
                var message = a.Raison switch
                {
                    ConsulterAfficheVitrine.AdresseAbsente => ConsulterAfficheVitrine.MessageAdresseAbsente,
                    ConsulterAfficheVitrine.NonRecue => ConsulterAfficheVitrine.MessageNonRecue,
                    ConsulterAfficheVitrine.NonPubliee => ConsulterAfficheVitrine.MessageNonPubliee,
                    _ => null
                };
                return Results.Ok(new AfficheVitrineDto(a.AdresseQr is not null, a.Raison, message, a.AdresseQr, a.AdresseOfficielle, a.Publiee, VersDto(a.Fiche),
                    a.Horaires.Select(j => new JourHoraireDto(j.Jour, j.Plages.Select(VersDto).ToList())).ToList(), a.Feries));
            })
           .ExigerPermission(Permissions.VitrineRegler);

        // Jamais bloquant : 200 avec Disponible faux et le motif quand le central ne répond pas
        g.MapGet("/etat", async (ConsulterEtatVitrine c, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await c.ExecuterAsync(user.UtilisateurId(), ct);
                DateTimeOffset? le = r.ReponduLeUtc is { } l ? Utc(l) : null;
                return Results.Ok(r.Etat is { } e
                    ? new EtatVitrinePosteDto(true, null, le, r.DeLaMemoire, e.ServiceOuvert, e.Publiee, e.Motif, e.CharteVersionExigee,
                        e.PublieeDepuisUtc is { } p ? Utc(p) : null, e.DernierEnvoiUtc is { } n ? Utc(n) : null)
                    : new EtatVitrinePosteDto(false, r.Indisponible, le, false, false, false, null, null, null, null));
            })
           .ExigerPermission(Permissions.VitrineRegler);
    }

    private static IResult Indisponible(string? motif) =>
        Results.Json(new ErreurDto(CentralVitrine.Message(motif ?? CentralVitrine.Injoignable), motif), statusCode: StatusCodes.Status503ServiceUnavailable);

    private static DateTimeOffset Utc(DateTime d) => new(DateTime.SpecifyKind(d, DateTimeKind.Utc));

    private static PlageHoraire VersPlage(PlageHoraireDto p) => new(p.DebutMin, p.FinMin);
    private static PlageHoraireDto VersDto(PlageHoraire p) => new(p.DebutMin, p.FinMin);

    private static ExceptionVitrineDto VersDto(ExceptionVitrine e) => new(e.Id, e.Du, e.Au, e.Nature, e.Plages.Select(VersDto).ToList(), e.Note);

    private static FichePubliqueDto VersDto(FichePublique f) => new(f.Nom, f.Adresse, f.Telephone1, f.Telephone2);

    private static VitrineLocaleDto VersDto(VitrineLocale v)
    {
        var a = v.Publication.Accord;
        var x = v.ExceptionsAVenir;
        return new VitrineLocaleDto(VersDto(v.Publication.Fiche), v.Publication.Feries,
            v.Horaires.Select(j => new JourHoraireDto(j.Jour, j.Plages.Select(VersDto).ToList())).ToList(),
            new PageDto<ExceptionVitrineDto>(x.Lignes.Select(VersDto).ToList(), x.Total, x.Numero, x.Taille),
            new AccordVitrineDto(a.Accord, a.CharteVersion, a.AccordLeUtc is { } l ? Utc(l) : null, a.AccordParNom, a.RetraitLeUtc is { } r ? Utc(r) : null),
            new SuggestionsVitrineDto(VersDto(v.Suggestions.Identite), v.Suggestions.ControleInterne is { } c ? VersDto(c) : null, v.Suggestions.CommuneRenseignee),
            v.Manquants.ToList(), v.Publication.ModifieLeUtc is { } m ? Utc(m) : null);
    }
}
