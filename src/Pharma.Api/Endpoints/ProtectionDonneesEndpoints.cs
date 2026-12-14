using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.ProtectionDonnees;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Protection des données (loi 18-07 modifiée par la loi 25-11 ; script 253) : carnet des opérations (journal des actions et transmissions au
/// central) avec son extrait pour l'ANPDP, et inventaire des violations de données. Droit « protection.donnees » (titulaire par défaut) sur
/// toutes les routes, revérifié par les cas d'usage. Données personnelles : jamais gardées en cache.
/// </summary>
internal static class ProtectionDonneesEndpoints
{
    public static void MapProtectionDonnees(this RouteGroupBuilder api)
    {
        var groupe = api.MapGroup("/protection-donnees");

        groupe.MapGet("/carnet", async (DateOnly? du, DateOnly? au, string? motif, string? destinataire, long? employe, string? source, int? page, int? taille,
                CarnetDesOperations carnet, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                var p = await carnet.PageAsync(new FiltreCarnet(du, au, motif, destinataire, employe, source), DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                http.Response.Headers.CacheControl = "no-store";
                return Results.Ok(new PageDto<LigneCarnetDto>(p.Lignes.Select(l => new LigneCarnetDto(l.Source, l.Id, l.Le, l.Employe, l.Action,
                    CarnetDesOperations.Objet(l), l.MotifCode, l.Motif, l.MotifTexte, l.Poste, l.DestinataireCode, l.Destinataire, l.DetailsJson)).ToList(),
                    p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.ProtectionDonnees)
           .GererErreursMetier();

        groupe.MapGet("/carnet/referentiel", async (CarnetDesOperations carnet, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                var r = await carnet.ReferentielAsync(user.UtilisateurId(), ct);
                http.Response.Headers.CacheControl = "no-store";
                return Results.Ok(new ReferentielCarnetDto(r.Motifs.Select(m => new ElementCarnetDto(m.Code, m.Libelle)).ToList(),
                    r.Destinataires.Select(d => new ElementCarnetDto(d.Code, d.Libelle)).ToList(),
                    r.Employes.Select(e => new EmployeCarnetDto(e.Id, e.Nom)).ToList()));
            })
           .ExigerPermission(Permissions.ProtectionDonnees)
           .GererErreursMetier();

        // Extrait pour l'ANPDP (PDF ou CSV) : export protégé (mot de passe ressaisi, jeton à usage unique de la famille « carnet ») ;
        // empreinte SHA-256 rendue au poste (affichée) et inscrite au carnet (« carnet_extrait »)
        groupe.MapPost("/carnet/extrait", async (string? format, DateOnly? du, DateOnly? au, string? motif, string? destinataire, long? employe, string? source,
                CarnetDesOperations carnet, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                var e = await carnet.ExtraireAsync(new FiltreCarnet(du, au, motif, destinataire, employe, source), format, user.UtilisateurId(),
                    user.FindFirst(ClaimTypes.Name)?.Value, ct);
                http.Response.Headers.CacheControl = "no-store";
                return Results.Ok(new ExtraitCarnetDto(e.NomFichier, e.TypeContenu, Convert.ToBase64String(e.Contenu), e.Empreinte, e.Lignes));
            })
           .ExigerPermission(Permissions.ProtectionDonnees)
           .ExigerJetonExport(Pharma.Application.SecuriteBase.ObjetsExport.Carnet)
           .GererErreursMetier();

        var violations = groupe.MapGroup("/violations");

        violations.MapGet("", async (string? etat, DateOnly? du, DateOnly? au, int? page, int? taille, InventaireViolations inventaire, ClaimsPrincipal user,
                HttpContext http, CancellationToken ct) =>
            {
                var p = await inventaire.ListerAsync(etat, du, au, DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                http.Response.Headers.CacheControl = "no-store";
                return Results.Ok(new PageDto<ViolationDonneesDto>(p.Lignes.Select(VersDto).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.ProtectionDonnees)
           .GererErreursMetier();

        violations.MapGet("/{id:long}", async (long id, InventaireViolations inventaire, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                var (v, suivis) = await inventaire.LireAsync(id, user.UtilisateurId(), ct);
                http.Response.Headers.CacheControl = "no-store";
                return Results.Ok(new ViolationDetailDto(VersDto(v), suivis.Select(s => new SuiviViolationDto(s.Id, s.Type, s.Le, s.Texte, s.Reference,
                    s.CreeLe, s.CreePar)).ToList()));
            })
           .ExigerPermission(Permissions.ProtectionDonnees)
           .GererErreursMetier();

        violations.MapPost("", async (InscrireViolationRequete r, InventaireViolations inventaire, ClaimsPrincipal user, CancellationToken ct) =>
            {
                // Heure du poste (locale) : convertie en UTC ; une heure déjà en UTC est gardée
                DateTime? decouverte = r.DecouverteLe is { } d ? (d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Local).ToUniversalTime()) : null;
                var id = await inventaire.InscrireAsync(new SaisieViolation(decouverte, r.SurvenueLe, r.Origine, r.Nature, r.Description, r.DonneesTouchees,
                    r.PersonnesTouchees, r.NombrePersonnes, r.Consequences, r.Mesures), user.UtilisateurId(), ct);
                return Results.Ok(new IdentifiantDto(id));
            })
           .ExigerPermission(Permissions.ProtectionDonnees)
           .GererErreursMetier();

        violations.MapPost("/{id:long}/suivis", async (long id, SuiviViolationRequete r, InventaireViolations inventaire, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await inventaire.AjouterSuiviAsync(id, r.Type, r.Le, r.Texte, r.Reference, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.ProtectionDonnees)
           .GererErreursMetier();
    }

    private static ViolationDonneesDto VersDto(ViolationDonnees v) => new(v.Id, v.DecouverteLe, v.SurvenueLe, v.Origine, v.Nature, v.Description,
        v.DonneesTouchees, v.PersonnesTouchees, v.NombrePersonnes, v.Consequences, v.Mesures, v.CreeLe, v.CreePar, v.EcheanceNotification, v.NotifieeLe,
        v.ReferenceAnpdp, v.InformationPersonnesLe, v.ClotureeLe, v.Suivis, v.Etat, v.JoursRestants);
}
