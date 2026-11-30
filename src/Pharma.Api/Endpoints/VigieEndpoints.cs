using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Npgsql;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.SecondServeur;
using Pharma.Infrastructure.SecondServeur;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Lecteur de l'état du serveur 1 pour la vigie : appel signé de GET /api/inter-serveurs/etat (V2-2) converti en <see cref="EtatServeur1"/>.
/// Null si la réponse n'est pas fiable (réseau, délai, non signée, 401/403, code autre que 200) : jamais de décision sur une erreur d'outillage.
/// </summary>
public sealed class LecteurEtatServeur1Signe(Pharma.Api.Securite.IClientInterServeurs client) : ILecteurEtatServeur1
{
    public async Task<EtatServeur1?> EtatServeur1Async(CancellationToken ct = default)
    {
        var r = await client.LireEtatAutreAsync(ct);
        return r is { Issue: Pharma.Api.Securite.IssueInterServeurs.Ok, Statut: 200, Etat: { } e }
            ? new EtatServeur1(e.Serveur, e.Role, e.Timeline, e.EnRecovery, e.VersionApi, e.EmpreinteJeton)
            : null;
    }
}

/// <summary>État de l'autre serveur pour la levée automatique de l'isolement : appel signé (V2-2). Joignable = réponse valable (200 signée) seulement.</summary>
public sealed class LecteurEtatAutreServeurSigne(Pharma.Api.Securite.IClientInterServeurs client) : ILecteurEtatAutreServeur
{
    public async Task<EtatAutreServeurLu> LireAsync(CancellationToken ct = default)
    {
        var r = await client.LireEtatAutreAsync(ct);
        return r is { Issue: Pharma.Api.Securite.IssueInterServeurs.Ok, Statut: 200, Etat: { } e } ? new EtatAutreServeurLu(true, e.Role, e.EnRecovery) : new EtatAutreServeurLu(false);
    }
}

public static class VigieServices
{
    /// <summary>Enregistre la vigie du 2e serveur (V2-3). Réglages : section SecondServeur:Bascule, bornés. Journal : dossier des journaux du serveur.</summary>
    public static IServiceCollection AjouterVigieSecondServeur(this IServiceCollection services, IConfiguration config, string dossierJournaux)
    {
        var reglages = config.GetSection(ReglagesBascule.Section).Get<ReglagesBascule>() ?? new ReglagesBascule();
        services.AddSingleton(reglages.Borner());
        services.AddSingleton<RegistreRapportsPostes>();
        // Présence des postes (script 165) : lecture des postes connus (V2-3) et écriture de la présence (V2-1b), même table
        services.AddSingleton<PresencePostesSql>(sp => new PresencePostesSql(sp.GetRequiredService<NpgsqlDataSource>()));
        services.AddSingleton<IPostesConnusDepot>(sp => sp.GetRequiredService<PresencePostesSql>());
        services.AddSingleton<IPresenceDepot>(sp => sp.GetRequiredService<PresencePostesSql>());
        services.AddSingleton<RegistrePostesVus>();
        services.AddSingleton<PresencePostes>();
        // Serveur 1 isolé (Q32) : copie connectée ? état signé du 2e serveur, décision toutes les 5 s (tâche SurveillanceIsolementTache)
        services.AddSingleton<ICopieConnectee>(sp => new CopieConnecteeSql(sp.GetRequiredService<NpgsqlDataSource>()));
        services.AddSingleton<ILecteurEtatAutreServeur, LecteurEtatAutreServeurSigne>();
        services.AddSingleton<SurveillerIsolement>();
        services.AddSingleton<IJournalDecisions>(sp => new JournalDecisionsFichier(dossierJournaux, () => sp.GetRequiredService<IHorloge>().MaintenantUtc,
            sp.GetRequiredService<ILogger<JournalDecisionsFichier>>()));
        services.AddSingleton<ILecteurEtatServeur1, LecteurEtatServeur1Signe>();
        services.AddSingleton<SondeServeur1>();
        services.AddSingleton<VigieSecondServeur>();
        // Lot V2-4 : exécutant de la promotion automatique (retrait signé, preuves, fichier de décision, pg_promote) ; jamais en démonstration ni pendant une restauration de base
        services.AddSingleton<IClientRetraitServeur1, ClientRetraitServeur1Signe>();
        services.AddSingleton<IAlertesVersServeur1, AlertesVersServeur1Signe>();
        services.AddSingleton<IFichiersDecisionBascule>(_ => new FichiersDecisionBascule(dossierJournaux));
        services.AddSingleton(sp => new ExecutantPromotion(sp.GetRequiredService<VigieSecondServeur>(), sp.GetRequiredService<RegistreRapportsPostes>(),
            sp.GetRequiredService<SondeServeur1>(), sp.GetRequiredService<IReleveServeurs>(), sp.GetRequiredService<IBasePromotion>(),
            sp.GetRequiredService<IClientRetraitServeur1>(), sp.GetRequiredService<IAlertesVersServeur1>(), sp.GetRequiredService<LimiteAlertesHoraire>(),
            sp.GetRequiredService<IFichiersDecisionBascule>(), sp.GetRequiredService<IJournalDecisions>(), sp.GetRequiredService<IVeilleServeur>(),
            sp.GetRequiredService<IHorloge>(), sp.GetRequiredService<ReglagesBascule>(),
            () => sp.GetRequiredService<Pharma.Application.Demo.ModeDemo>().Actif || sp.GetRequiredService<Pharma.Application.SuperAdmin.RestaurationsSuperAdmin>().BaseEnCours));
        return services;
    }
}

public static class VigieEndpoints
{
    public static void MapVigie(this RouteGroupBuilder api)
    {
        // POST /api/vigie/rapport : serveur 2 (veille) seulement ; jeton FACULTATIF (invalide = traité comme absent, jamais 401)
        api.MapPost("/vigie/rapport", async (RapportPosteDto? d, HttpContext http, IVeilleServeur mode, IServeurEcarteDetecte ecart,
            Microsoft.Extensions.Options.IOptions<Pharma.Api.Securite.ReglagesSecondServeur> reglagesSecond,
            VigieSecondServeur vigie, ILogger<VigieSecondServeur> log, CancellationToken ct) =>
        {
            if (!mode.EstVeille)
            {
                // Serveur principal (2e serveur promu) : « basculer » au poste qui a perdu son serveur, « rester » sinon ; sans état, sans vote
                var consignePrincipal = ConsigneDuVerdict.PourPrincipal(DeuxServeursDeclares.Est(reglagesSecond.Value.AutreServeur), ecart.Ecart is not null,
                    d?.Serveur1Joint ?? true);
                if (consignePrincipal is null)
                    return Results.Problem(title: "Introuvable", detail: "Ce serveur n'a pas de vigie.", statusCode: StatusCodes.Status404NotFound,
                        type: "urn:pharmaofficine:erreur:introuvable", extensions: new Dictionary<string, object?> { ["code"] = "introuvable" });
                if (Invalide(d) is { } motifPrincipal)
                    return Results.Problem(title: "Rapport invalide", detail: motifPrincipal, statusCode: StatusCodes.Status400BadRequest,
                        type: "urn:pharmaofficine:erreur:rapport_invalide", extensions: new Dictionary<string, object?> { ["code"] = "rapport_invalide" });
                return Results.Ok(new ConsigneVigieDto(RoleServeur.Principal, consignePrincipal,
                    consignePrincipal == ConstantesVigie.Basculer ? ConsigneDuVerdict.MessageBasculer : null));
            }
            if (Invalide(d) is { } motif)
                return Results.Problem(title: "Rapport invalide", detail: motif, statusCode: StatusCodes.Status400BadRequest,
                    type: "urn:pharmaofficine:erreur:rapport_invalide", extensions: new Dictionary<string, object?> { ["code"] = "rapport_invalide" });
            var poste = NomPoste.Clair(d!.Poste)!;   // forme canonique, la même que celle de l'en-tête décodé et du claim du jeton
            var authentifie = false;
            // Liste des postes autorisés (modes « transition » et « exige ») : seul vote un rapport PROUVÉ par la signature du poste (clé publique de la copie
            // répliquée), sous le nom de la table (celui du corps est ignoré) ; sans preuve, rapport anonyme (ne vote jamais). Mode « inactif » : jeton, comme avant.
            if (PreuvePosteMiddleware.Mode(http) != PreuvePoste.ModeInactif)
            {
                if (http.PosteProuve() is { } prouve)
                {
                    poste = prouve.Nom;
                    authentifie = true;
                }
            }
            else if (http.Request.Headers.ContainsKey("Authorization"))
            {
                var r = await http.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
                authentifie = r.Succeeded && string.Equals(r.Principal?.FindFirst(PorteeConnexion.RevendicationPoste)?.Value, poste, StringComparison.Ordinal);
            }
            var adresse = http.Connection.RemoteIpAddress?.ToString() ?? "inconnue";
            var reponse = await vigie.TraiterRapportAsync(new RapportPoste(poste, d.Serveur1Joint, d.EchecDepuisUtc, d.VersionPoste ?? "", d.AdresseServeur1 ?? ""), adresse, authentifie, ct);
            switch (reponse.Statut)
            {
                case StatutRapport.TropRapide:
                    // Niveau Debug : route ouverte au réseau, un journal par refus ne doit pas pouvoir être noyé ; activé pour diagnostiquer un poste qui ne vote pas
                    log.LogDebug("Rapport refusé pour le poste {Poste} : moins d'une seconde après le précédent (même poste prouvé, ou même adresse pour un rapport anonyme)", poste);
                    return Results.Problem(title: "Trop de rapports", detail: "Plus d'un rapport par seconde depuis cette adresse.", statusCode: StatusCodes.Status429TooManyRequests,
                        type: "urn:pharmaofficine:erreur:trop_de_rapports", extensions: new Dictionary<string, object?> { ["code"] = "trop_de_rapports" });
                case StatutRapport.Ignore:
                    log.LogWarning("Rapport ignoré pour le poste {Poste} : nom déjà tenu par une autre adresse ou par un rapport authentifié récent", poste);
                    break;
            }
            var c = reponse.Consigne!;
            return Results.Ok(new ConsigneVigieDto(c.Role, c.Consigne, c.Message));
        }).AllowAnonymous();
    }

    private static string? Invalide(RapportPosteDto? d)
    {
        if (d is null) return "Corps absent.";
        if (NomPoste.Clair(d.Poste) is null) return "Le nom du poste est obligatoire (1 à 100 caractères).";
        if ((d.VersionPoste?.Length ?? 0) > 50 || (d.AdresseServeur1?.Length ?? 0) > 300) return "Version ou adresse trop longue.";
        return null;
    }
}
