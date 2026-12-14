using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Caisse;
using Pharma.Application.Securite;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

internal static class AuthEndpoints
{
    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        // PC non autorisé (décision du titulaire du 2026-11-27) : seul le titulaire se connecte, pour l'Administration seulement (jeton marqué,
        // aucun poste lié : ce PC n'est pas un poste) ; tout autre employé est refusé (403, message clair)
        app.MapPost("/api/auth/connexion", async (ConnexionRequete req, SeConnecter seConnecter, HttpRequest requete, CancellationToken ct) =>
        {
            var pcNonProuve = AccesAdministrationSeule.PcNonProuve(requete.HttpContext);
            return await seConnecter.ExecuterAsync(req.Identifiant, req.MotDePasse, ct, pcNonProuve ? null : requete.Poste(), titulaireSeulement: pcNonProuve,
                    adresse: requete.HttpContext.Connection.RemoteIpAddress?.ToString()) is { } session
                ? Results.Ok(session.VersDto() with { AdministrationSeule = pcNonProuve })
                : Results.Json(new ErreurDto("Identifiant ou mot de passe incorrect."), statusCode: 401);
        });

        // Déconnexion : le jeton présenté est révoqué (refusé jusqu'à son expiration), surtout pour la page mobile dont le jeton ne tient à aucun poste
        // (révocation gardée en base locale, script 186 : durable au redémarrage et partagée avec le 2e serveur)
        app.MapPost("/api/auth/deconnexion", async (HttpRequest requete, RevocationJetons revocation, CancellationToken ct) =>
            {
                var porteur = requete.Headers.Authorization.FirstOrDefault()?.Split(' ', 2) is { Length: 2 } p ? p[1] : null;
                if (porteur is not null && new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler().ReadJsonWebToken(porteur) is { } jeton)
                    await revocation.RevoquerAsync(jeton.Id, jeton.ValidTo, ct);
                return Results.NoContent();
            })
           .ExigerConnexion(motDePasseProvisoire: true, superAdmin: true);

        // L'employé connecté change son mot de passe (obligatoire avec un mot de passe provisoire) : nouveau jeton, droits du rôle
        app.MapPost("/api/auth/mot-de-passe", async (ChangementMotDePasseRequete req, ChangerMonMotDePasse changer, ClaimsPrincipal user, HttpRequest requete, CancellationToken ct) =>
                Results.Ok((await changer.ExecuterAsync(user.UtilisateurId(), req.Actuel, req.Nouveau, req.Confirmation, ct,
                    AccesAdministrationSeule.Demande(requete.HttpContext) ? null : requete.Poste())).VersDto()
                    with { AdministrationSeule = AccesAdministrationSeule.Demande(requete.HttpContext) }))
           .ExigerConnexion(motDePasseProvisoire: true)
           .GererErreursMetier();

        // Changement d'utilisateur au comptoir : seulement sur un poste dont la caisse est ouverte ; jeton limité au comptoir
        app.MapPost("/api/auth/connexion-code", async (ConnexionCodeRequete req, SeConnecterParCode seConnecter, HttpRequest requete, CancellationToken ct) =>
            Results.Ok((await seConnecter.ExecuterAsync(req.Identifiant, req.Code, requete.Poste(), ct)).VersDto()));

        // Droits de l'employé connecté : le poste s'en sert pour griser ce qui est refusé (le serveur revérifie toujours)
        app.MapGet("/api/auth/permissions", async (ListerMesPermissions lister, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(await lister.ExecuterAsync(user.UtilisateurId(), ct)))
           .ExigerConnexion(motDePasseProvisoire: true, superAdmin: true);

        // Affichage du poste choisi par l'employé (clair, sombre, auto) : aucun droit particulier, code comptoir compris
        app.MapGet("/api/auth/affichage", async (LireAffichage lire, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new AffichageDto(await lire.ExecuterAsync(user.UtilisateurId(), ct))))
           .ExigerConnexion(motDePasseProvisoire: true, superAdmin: true);

        app.MapPut("/api/auth/affichage", async (AffichageDto req, ChoisirAffichage choisir, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await choisir.ExecuterAsync(user.UtilisateurId(), req.Affichage, ct);
                return Results.NoContent();
            })
           .ExigerConnexion(motDePasseProvisoire: true, superAdmin: true);

        // Export protégé (décision C du titulaire, 2026-12-13) : tout export de données redemande le mot de passe de l'employé connecté, même session
        // ouverte ; jeton à usage unique, valable 2 minutes, lié à l'employé, à sa session et à la famille d'export. Mot de passe faux : compté comme à
        // la connexion (blocage après 5 refus) et inscrit au journal. Permise en lecture seule de l'offre (préfixe /api/auth).
        app.MapPost("/api/auth/export/jeton", async (DemandeJetonExportDto req, Pharma.Application.SecuriteBase.DemanderJetonExport demander, ClaimsPrincipal user,
                HttpRequest requete, CancellationToken ct) =>
            {
                var (jeton, expire) = await demander.ExecuterAsync(user.UtilisateurId(), SessionJeton.Identifiant(requete.HttpContext), req.MotDePasse, req.Objet, ct);
                return Results.Ok(new JetonExportDto(jeton, expire));
            })
           .ExigerConnexion()
           .GererErreursMetier();

        // Export fabriqué par le poste (le serveur ne voit pas le fichier) : déclaré AVANT l'écriture ; consomme le jeton et inscrit l'export au journal
        app.MapPost("/api/auth/export/declaration", async (DeclarationExportDto req, Pharma.Application.SecuriteBase.JetonsExport jetons,
                Pharma.Application.Commun.IJournal journal, ClaimsPrincipal user, HttpRequest requete, CancellationToken ct) =>
            {
                var id = user.UtilisateurId();
                if (!Pharma.Application.SecuriteBase.ObjetsExport.Connu(req.Objet)
                    || jetons.Consommer(req.Jeton, id, SessionJeton.Identifiant(requete.HttpContext), req.Objet) != Pharma.Application.SecuriteBase.IssueJetonExport.Valable)
                {
                    await journal.EcrireAsync(id, "export_refuse", null, null, new Dictionary<string, object?> { ["objet"] = req.Objet, ["motif"] = "jeton absent ou refusé" }, null, ct);
                    return Results.Json(new ErreurDto("Autorisation d’export expirée ou déjà utilisée : saisissez de nouveau votre mot de passe pour exporter.",
                        null, false, EnteteExport.CodeInvalide), statusCode: StatusCodes.Status403Forbidden);
                }
                await journal.EcrireAsync(id, "export_donnees", null, null, new Dictionary<string, object?>
                    { ["objet"] = req.Objet, ["lignes"] = req.Lignes, ["detail"] = req.Detail is { Length: > 200 } d ? d[..200] : req.Detail, ["origine"] = "poste" }, null, ct);
                return Results.NoContent();
            })
           .ExigerConnexion()
           .GererErreursMetier();

        // L'employé choisit son code comptoir (connexion par mot de passe exigée)
        app.MapPut("/api/auth/code-comptoir", async (CodeComptoirRequete req, DefinirCodeComptoir definir, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await definir.ExecuterAsync(user.UtilisateurId(), user.ParCodeComptoir(), req.Code, ct, req.MotDePasseActuel);
                return Results.NoContent();
            })
           .ExigerConnexion();
    }
}
