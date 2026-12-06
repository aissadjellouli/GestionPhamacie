using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Notifications;
using Pharma.Application.Sauvegardes;
using Pharma.Domain.Commun;
using Pharma.Domain.Notifications;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Notifications : réservées au pharmacien titulaire (lui seul renseigne les destinataires).
/// Sauvegardes : droit admin.sauvegardes.
/// </summary>
internal static class NotificationsEndpoints
{
    public static void MapNotifications(this RouteGroupBuilder api)
    {
        var n = api.MapGroup("/admin/notifications");

        n.MapGet("/reglages", async (ObtenirReglagesNotification obtenir, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(VersDto(await obtenir.ExecuterAsync(user.UtilisateurId(), ct))))
           .ExigerTitulaire();

        n.MapPut("/reglages", async (ModificationReglagesNotificationDto d, ModifierReglagesNotification modifier, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await modifier.ExecuterAsync(new ModificationReglagesNotification(d.SmtpServeur, d.SmtpPort, d.SmtpTls, d.SmtpExpediteur,
                    d.SmtpIdentifiant, d.NouveauMotDePasse, d.ModemPort, d.HeureRapport, d.SmsSeuilEcart, d.SmsLotBloque, d.SmsSauvegarde,
                    d.SignalerSansDestinataire),
                    user.UtilisateurId(), ct, d.MotDePasseTitulaire);
                return Results.NoContent();
            })
           .ExigerTitulaire();

        n.MapGet("/destinataires", async (ListerDestinataires lister, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await lister.ExecuterAsync(user.UtilisateurId(), ct)).Select(VersDto)))
           .ExigerTitulaire();

        n.MapPost("/destinataires", async (SaisieDestinataireDto d, EnregistrerDestinataire enregistrer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await enregistrer.ExecuterAsync(null, VersSaisie(d), user.UtilisateurId(), ct))))
           .ExigerTitulaire();

        n.MapPut("/destinataires/{id:long}", async (long id, SaisieDestinataireDto d, EnregistrerDestinataire enregistrer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await enregistrer.ExecuterAsync(id, VersSaisie(d), user.UtilisateurId(), ct))))
           .ExigerTitulaire();

        // Vérification par code : « Vérifier » envoie le code au destinataire, le titulaire saisit le code reçu
        n.MapPost("/destinataires/{id:long}/code", async (long id, EnvoyerCodeVerification envoyer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new { nombre = await envoyer.ExecuterAsync(id, user.UtilisateurId(), ct) }))
           .ExigerTitulaire();

        n.MapPost("/destinataires/{id:long}/verification", async (long id, CodeVerificationDto d, VerifierCodeDestinataire verifier, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await verifier.ExecuterAsync(id, d.Code, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerTitulaire();

        n.MapPost("/destinataires/{id:long}/validation", async (long id, ValidationDestinataireDto d, ValiderDestinataire valider, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await valider.ExecuterAsync(id, d.Valide, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerTitulaire();

        n.MapPost("/destinataires/{id:long}/test", async (long id, EnvoyerMessageTest test, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new NombreDto(await test.ExecuterAsync(id, user.UtilisateurId(), ct))))
           .ExigerTitulaire();

        // Rapport du jour envoyé tout de suite (vérification des réglages) ; n'empêche pas l'envoi automatique du soir
        n.MapPost("/rapport", async (EnvoyerRapportQuotidien rapport, Pharma.Application.Commun.IHorloge horloge, CancellationToken ct) =>
                Results.Ok(new NombreDto(await rapport.EnvoyerAsync(horloge.Aujourdhui, ct))))
           .ExigerTitulaire().ExigerPack(Pharma.Application.Offre.PacksOffre.Pilotage);

        // File des messages, paginée et filtrée : ?page=&taille=&type=&statut=&du=&au=
        n.MapGet("/file", async (int? page, int? taille, string? type, string? statut, DateOnly? du, DateOnly? au, ConsulterFileMessages consulter,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await consulter.PageAsync(Pharma.Application.Commun.DemandePage.Lire(page, taille),
                    new FiltreFile(string.IsNullOrWhiteSpace(type) ? null : type, string.IsNullOrWhiteSpace(statut) ? null : statut, du, au), user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<MessageSortantDto>(p.Lignes.Select(m => new MessageSortantDto(
                    m.Id, m.Canal.Code(), m.Destinataire, m.Adresse, m.Type.Code(), m.Objet, m.Corps, m.Statut, m.Tentatives,
                    m.ProchaineTentative, m.DerniereErreur, m.CreeLe, m.EnvoyeLe)).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerTitulaire()
           .GererErreursMetier();

        // Alertes qui n'ont pas pu partir : bandeau de l'accueil du titulaire, marquées vues par lui
        n.MapGet("/non-envoyees", async (string? q, int? page, int? taille, ConsulterAlertesNonEnvoyees consulter, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var a = await consulter.ExecuterAsync(user.UtilisateurId(), q, Pharma.Application.Commun.DemandePage.Lire(page, taille), ct);
                return Results.Ok(new AlertesNonEnvoyeesDto(a.Nombre,
                    a.Dernieres.Select(x => new AlerteNonEnvoyeeDto(x.Id, x.Type, x.Objet, x.Raison, x.CreeLe)).ToList()));
            })
           .ExigerTitulaire();

        n.MapPost("/non-envoyees/vues", async (AlertesVuesRequete d, MarquerAlertesNonEnvoyeesVues marquer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new NombreDto(await marquer.ExecuterAsync(d.JusquA, user.UtilisateurId(), ct))))
           .ExigerTitulaire()
           .GererErreursMetier();

        // ---- Sauvegardes ----
        var s = api.MapGroup("/admin/sauvegardes");

        s.MapGet("", async (ObtenirSauvegardes obtenir, IConfiguration config, Pharma.Application.Ged.ReglagesGed ged, Pharma.Application.Commun.IHorloge horloge,
                CancellationToken ct) =>
            {
                var r = await obtenir.ExecuterAsync(ct);
                var reussie = await obtenir.DerniereReussieAsync(ct);
                var enRetard = (reussie ?? r.SuiviDisqueDepuisUtc) is { } reference
                    && SurveillerSauvegardeDisque.EnRetard(reference, r.AlerteSansDisqueJours, horloge.MaintenantUtc);
                // Base sauvegardée, à titre d'information : nom et serveur seulement, jamais le mot de passe
                var cnx = new Npgsql.NpgsqlConnectionStringBuilder(config.GetConnectionString("Pharmacie") ?? "");
                return Results.Ok(new EtatSauvegardesDto(
                    new ReglagesSauvegardeDto(r.Actif, r.Dossier, r.Heure, r.Conservation, r.DerniereExecution, r.RetentionGedJours, ged.RetentionSauvegardesJours,
                        r.NettoyageGedAnnees, ged.Racine, r.AlerteSansDisqueJours),
                    cnx.Database, cnx.Host is { } h ? $"{h}:{cnx.Port}" : null, reussie, enRetard));
            })
           .ExigerPermission(Permissions.AdminSauvegardes);

        // Journal des sauvegardes par page et filtré (règle des listes)
        s.MapGet("/journal", async (string? statut, DateOnly? du, DateOnly? au, int? page, int? taille, ObtenirSauvegardes obtenir, CancellationToken ct) =>
            {
                var p = await obtenir.JournalAsync(Pharma.Application.Sauvegardes.FiltreJournalSauvegarde.Lire(statut, du, au),
                    Pharma.Application.Commun.DemandePage.Lire(page, taille), ct);
                return Results.Ok(new PageDto<EntreeSauvegardeDto>(p.Lignes.Select(j => new EntreeSauvegardeDto(j.Id, j.Debut, j.Fin, j.Statut, j.Declenchement,
                    j.Fichier, j.TailleOctets, j.Message, j.Utilisateur)).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.AdminSauvegardes);

        s.MapPut("/reglages", async (ReglagesSauvegardeDto d, ModifierReglagesSauvegarde modifier, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await modifier.ExecuterAsync(d.Actif, d.Dossier, d.Heure, d.Conservation, user.UtilisateurId(), ct, d.RetentionGedJours, d.NettoyageGedAnnees,
                    d.AlerteSansDisqueJours);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.AdminSauvegardes);

        s.MapPost("/lancer", async (LancerSauvegarde lancer, Pharma.Application.Commun.IHorloge horloge, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await lancer.ExecuterAsync(false, user.UtilisateurId(), horloge.MaintenantLocal, ct);
                return Results.Ok(new ResultatSauvegardeDto(r.Statut, r.Fichier, r.TailleOctets, r.Message));
            })
           .ExigerPermission(Permissions.AdminSauvegardes);

        // ---- Copie de secours (PC de secours) : second emplacement, état, test de restauration (titulaire) ----
        s.MapGet("/secours", (ICopieSecoursDepot depot, Pharma.Application.Commun.IHorloge horloge) =>
            {
                var (r, e) = (depot.Reglages(), depot.Etat());
                var reference = e.DerniereCopieUtc ?? r.RegleLeUtc;
                var enRetard = r.Dossier is not null && reference is { } d && horloge.MaintenantUtc - d >= TimeSpan.FromHours(r.AlerteHeures);
                return Results.Ok(new CopieSecoursDto(r.Dossier, r.AlerteHeures, e.DerniereCopieUtc, e.DerniereCopie, e.Taille, e.Sha256,
                    e.DernierEchecUtc, e.DernierEchec, e.DernierTestUtc, e.DernierTestReussi, e.DernierTestMessage, enRetard));
            })
           .ExigerPermission(Permissions.AdminSauvegardes);

        s.MapPut("/secours", async (ReglagesCopieSecoursDto d, ModifierReglagesCopieSecours modifier, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await modifier.ExecuterAsync(d.Dossier, d.AlerteHeures, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.AdminSauvegardes);

        s.MapPost("/secours/tester", async (TesterRestaurationCopie tester, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await tester.ExecuterAsync(user.UtilisateurId(), ct);
                return Results.Ok(new ResultatTestRestaurationDto(r.Reussi, r.Fichier, r.Message));
            })
           .ExigerTitulaire();
    }

    private static ReglagesNotificationDto VersDto(ReglagesNotification r) =>
        new(r.SmtpServeur, r.SmtpPort, r.SmtpTls, r.SmtpExpediteur, r.SmtpIdentifiant, r.MotDePasseEnregistre,
            r.ModemPort, r.HeureRapport, r.DernierRapport, r.SmsSeuilEcart, r.SmsLotBloque, r.SmsSauvegarde, r.SignalerSansDestinataire);

    private static DestinataireDto VersDto(Destinataire d) =>
        new(d.Id, d.Nom, d.Email, d.Telephone, d.CanalEmail, d.CanalSms,
            CodesNotification.Abonnables.Where(d.Types.Contains).Select(t => t.Code()).ToList(), d.Valide, d.Actif);

    private static SaisieDestinataire VersSaisie(SaisieDestinataireDto d)
    {
        TypeNotification[] types;
        try { types = (d.Types ?? []).Select(CodesNotification.TypeDepuisCode).ToArray(); }
        catch (ArgumentException) { throw new RegleMetierException("Type de message inconnu."); }
        return new SaisieDestinataire(d.Nom, d.Email, d.Telephone, d.CanalEmail, d.CanalSms, types, d.Actif);
    }
}
