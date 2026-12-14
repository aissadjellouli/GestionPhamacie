using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.Psychotropes;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Registre des psychotropes conforme au décret exécutif 19-379 (script 250). Droits revérifiés par chaque cas d'usage ; éditions qui portent des
/// noms de malades (registre, signalement à la DSP) protégées par le jeton d'export du registre, comme l'export du registre.
/// </summary>
internal static class RegistreLegalEndpoints
{
    public static void MapRegistreLegal(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/registre-legal").ExigerConnexion();

        // Identité réglementaire (art. 9) : lecture par tout employé connecté (bons de commande, décharges), changement par le titulaire
        g.MapGet("/identite", async (ReglerIdentiteReglementaire regler, CancellationToken ct) =>
        {
            var i = await regler.LireAsync(ct);
            return Results.Ok(new IdentiteReglementaireDto(i.NumeroAgrement, i.NumeroOrdre, i.ModifieLe));
        });
        g.MapPut("/identite", async (IdentiteReglementaireDto req, ReglerIdentiteReglementaire regler, ClaimsPrincipal user, CancellationToken ct) =>
        {
            await regler.EnregistrerAsync(user.UtilisateurId(), req.NumeroAgrement, req.NumeroOrdre, ct);
            return Results.NoContent();
        });
        g.MapGet("/reglages", async (ReglerRegistreLegal regler, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var p = await regler.LireAsync(user.UtilisateurId(), ct);
            return Results.Ok(new ParametresRegistreLegalDto(p.RappelsDepuis, p.RecapitulatifMensuel));
        });
        g.MapPut("/reglages", async (ParametresRegistreLegalDto req, ReglerRegistreLegal regler, ClaimsPrincipal user, CancellationToken ct) =>
        {
            await regler.EnregistrerAsync(user.UtilisateurId(), new ParametresRegistreLegal(req.RappelsDepuis, req.RecapitulatifMensuel), ct);
            return Results.NoContent();
        });

        // Obligations en attente (rappels) et historique des éditions
        g.MapGet("/obligations", async (ConsulterObligationsPsychotropes consulter, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var o = await consulter.ExecuterAsync(user.UtilisateurId(), ct);
            return Results.Ok(new ObligationsPsychotropesDto(o.JoursNonImprimes, o.DechargesASigner, o.NotificationsADeposer, o.ReceptionsSansServiceFait,
                o.EcartsAJustifier, o.TrimestresADeposer, o.SignalementsNonTransmis, o.IdentiteIncomplete, o.RappelsDepuis, o.Total));
        });
        g.MapGet("/editions", async (string? nature, DateOnly? du, DateOnly? au, int? page, int? taille, ConsulterObligationsPsychotropes consulter,
            IHorloge horloge, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var fin = au ?? horloge.Aujourdhui;
            var p = await consulter.EditionsAsync(user.UtilisateurId(), nature, du ?? fin.AddMonths(-1), fin, DemandePage.Lire(page, taille), ct);
            return Results.Ok(new PageDto<EditionLegaleDto>(p.Lignes.Select(e => new EditionLegaleDto(e.Id, e.Nature, NaturesEditionLegale.Libelle(e.Nature),
                e.Jour, e.Du, e.Au, e.ObjetId, e.Lignes, e.Empreinte, e.NomsAbreges, e.Employe, e.Poste, e.Le)).ToList(), p.Total, p.Numero, p.Taille));
        });

        // Éditions du registre (annexes 12 et 13, quotidienne, inspection) : jeton d'export du registre
        g.MapGet("/edition.pdf", async (string? nature, DateOnly? du, DateOnly? au, EditerRegistreLegal editer, ClaimsPrincipal user, HttpRequest requete,
                CancellationToken ct) =>
            {
                var (pdf, nom) = await editer.ExecuterAsync(user.UtilisateurId(), nature, du, au, requete.Poste(), ct);
                return Results.File(pdf, "application/pdf", nom);
            })
           .ExigerPermission(Permissions.PsychotropesRegistre)   // avant le jeton : un refus de droit ne le consomme pas (revue du 2026-12-14)
           .ExigerJetonExport(Pharma.Application.SecuriteBase.ObjetsExport.Registre);

        // « À risque avéré » (arrêté du 11/08/2021)
        g.MapGet("/risque-avere", async (string? texte, bool? seulement, int? page, int? taille, GererRisqueAvere gerer, ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var p = await gerer.ListerAsync(user.UtilisateurId(), texte, seulement ?? false, DemandePage.Lire(page, taille), ct);
            return Results.Ok(new PageDto<ProduitRisqueAvereDto>(p.Lignes.Select(r => new ProduitRisqueAvereDto(r.ProduitId, r.Produit, r.NumeroEnregistrement,
                r.Code, r.Dci, r.Choix, r.Motif, r.RisqueAvere)).ToList(), p.Total, p.Numero, p.Taille));
        });
        g.MapPut("/risque-avere/{produitId:long}", async (long produitId, MarqueRisqueAvereRequete req, GererRisqueAvere gerer, ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            await gerer.MarquerAsync(user.UtilisateurId(), produitId, req.Choix, req.Motif, ct);
            return Results.NoContent();
        });

        // Art. 26 : exemplaires blanc et jaune présentés (caisse)
        g.MapPost("/exemplaires", async (DelivrancePsychotropeDto d, AttesterExemplairesPsychotrope attester, ClaimsPrincipal user, HttpRequest requete,
            CancellationToken ct) =>
        {
            var id = await attester.ExecuterAsync(user.UtilisateurId(), RegistreEndpoints.Vers(d), requete.Poste(), ct);
            return Results.Ok(new IdentifiantDto(id ?? 0));
        });

        // Inventaire trimestriel (art. 35) et écarts (art. 36)
        g.MapPost("/inventaire", async (InventairePsychotropes inventaire, ClaimsPrincipal user, CancellationToken ct) =>
            Results.Ok(new IdentifiantDto(await inventaire.CommencerAsync(user.UtilisateurId(), ct))));
        g.MapGet("/ecarts", async (bool? aJustifier, int? page, int? taille, InventairePsychotropes inventaire, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var p = await inventaire.EcartsAsync(user.UtilisateurId(), aJustifier ?? false, DemandePage.Lire(page, taille), ct);
            return Results.Ok(new PageDto<EcartPsychotropeDto>(p.Lignes.Select(e => new EcartPsychotropeDto(e.LigneInventaireId, e.InventaireId, e.ComptageLe,
                e.Produit, e.NumeroLot, e.Theorique, e.Compte, e.Ecart, e.Justification, e.JustifiePar, e.JustifieLe)).ToList(), p.Total, p.Numero, p.Taille));
        });
        g.MapPost("/ecarts/{ligneId:long}/justification", async (long ligneId, JustificationEcartRequete req, InventairePsychotropes inventaire,
            ClaimsPrincipal user, CancellationToken ct) =>
        {
            await inventaire.JustifierAsync(user.UtilisateurId(), ligneId, req.Justification, ct);
            return Results.NoContent();
        });
        g.MapGet("/inventaire/{annee:int}/{trimestre:int}.pdf", async (int annee, int trimestre, InventairePsychotropes inventaire, ClaimsPrincipal user,
            HttpRequest requete, CancellationToken ct) =>
        {
            var (pdf, nom) = await inventaire.EditerAsync(user.UtilisateurId(), annee, trimestre, requete.Poste(), ct);
            return Results.File(pdf, "application/pdf", nom);
        });
        g.MapPost("/inventaire/depot", async (DepotTrimestreRequete req, InventairePsychotropes inventaire, ClaimsPrincipal user, CancellationToken ct) =>
        {
            await inventaire.NoterDepotAsync(user.UtilisateurId(), req.Annee, req.Trimestre, req.DeposeLe, ct);
            return Results.NoContent();
        });

        // Décharges et notifications des échanges (art. 29)
        g.MapGet("/decharges", async (bool? enAttente, int? page, int? taille, DechargesPsychotropes decharges, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var p = await decharges.SuiviAsync(user.UtilisateurId(), enAttente ?? false, DemandePage.Lire(page, taille), ct);
            return Results.Ok(new PageDto<SuiviDechargeDto>(p.Lignes.Select(d => new SuiviDechargeDto(d.EchangeId, d.NumeroEchange, d.Numero, d.Le, d.Sens,
                d.Confrere, d.SigneeLe, d.NotifieLe)).ToList(), p.Total, p.Numero, p.Taille));
        });
        g.MapGet("/decharges/{echangeId:long}/decharge.pdf", async (long echangeId, DechargesPsychotropes decharges, ClaimsPrincipal user,
            HttpRequest requete, CancellationToken ct) =>
        {
            var (pdf, nom) = await decharges.DechargeAsync(user.UtilisateurId(), echangeId, requete.Poste(), ct);
            return Results.File(pdf, "application/pdf", nom);
        });
        g.MapGet("/decharges/{echangeId:long}/notification.pdf", async (long echangeId, DechargesPsychotropes decharges, ClaimsPrincipal user,
            HttpRequest requete, CancellationToken ct) =>
        {
            var (pdf, nom, _) = await decharges.NotificationAsync(user.UtilisateurId(), echangeId, requete.Poste(), ct);
            return Results.File(pdf, "application/pdf", nom);
        });
        g.MapGet("/decharges/recapitulatif/{annee:int}/{mois:int}.pdf", async (int annee, int mois, DechargesPsychotropes decharges, ClaimsPrincipal user,
            HttpRequest requete, CancellationToken ct) =>
        {
            var (pdf, nom) = await decharges.RecapitulatifAsync(user.UtilisateurId(), annee, mois, requete.Poste(), ct);
            return Results.File(pdf, "application/pdf", nom);
        });
        g.MapPost("/decharges/{echangeId:long}/signature", async (long echangeId, DateRequete req, DechargesPsychotropes decharges, ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            await decharges.SignerAsync(user.UtilisateurId(), echangeId, req.Le, ct);
            return Results.NoContent();
        });

        // Service fait (art. 11)
        g.MapGet("/receptions", async (bool? sansServiceFait, int? page, int? taille, ServiceFaitPsychotropes service, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var p = await service.ListerAsync(user.UtilisateurId(), sansServiceFait ?? false, DemandePage.Lire(page, taille), ct);
            return Results.Ok(new PageDto<ReceptionPsychotropesDto>(p.Lignes.Select(r => new ReceptionPsychotropesDto(r.ReceptionId, r.Le, r.Fournisseur,
                r.NumeroFacture, r.NumeroBl, r.Produits, r.Boites, r.ServiceFaitLe, r.ServiceFaitPar, r.Conforme, r.Observation)).ToList(), p.Total, p.Numero, p.Taille));
        });
        g.MapPost("/receptions/{receptionId:long}/service-fait", async (long receptionId, ServiceFaitRequete req, ServiceFaitPsychotropes service,
            ClaimsPrincipal user, CancellationToken ct) =>
        {
            await service.NoterAsync(user.UtilisateurId(), receptionId, new SaisieServiceFait(req.FactureConforme, req.LotsConformes, req.QuantitesConformes,
                req.PeremptionsConformes, req.Observation), ct);
            return Results.NoContent();
        });

        // Signalements à la DSP (loi 23-05, art. 5 bis 7)
        g.MapGet("/signalements", async (bool? nonTransmis, int? page, int? taille, SignalementsDsp signalements, ClaimsPrincipal user, CancellationToken ct) =>
        {
            var p = await signalements.ListerAsync(user.UtilisateurId(), nonTransmis ?? false, DemandePage.Lire(page, taille), ct);
            return Results.Ok(new PageDto<SignalementDspDto>(p.Lignes.Select(s => new SignalementDspDto(s.Id, s.Motif,
                SignalementsDsp.Motifs.GetValueOrDefault(s.Motif, s.Motif), s.Description, s.NumeroOrdonnance, s.DatePrescription, s.Prescripteur, s.Patient,
                s.ConstateLe, s.Employe, s.TransmisLe, s.TransmisPar, s.ModeTransmission is { } m ? SignalementsDsp.Modes.GetValueOrDefault(m, m) : null)).ToList(),
                p.Total, p.Numero, p.Taille));
        });
        g.MapPost("/signalements", async (SignalementDspRequete req, SignalementsDsp signalements, ClaimsPrincipal user, CancellationToken ct) =>
            Results.Ok(new IdentifiantDto(await signalements.CreerAsync(user.UtilisateurId(), new SaisieSignalementDsp(req.Motif, req.Description,
                req.NumeroOrdonnance, req.DatePrescription, req.MedecinId, req.PrescripteurTexte, req.PatientId), ct))));
        g.MapGet("/signalements/{id:long}/signalement.pdf", async (long id, SignalementsDsp signalements, ClaimsPrincipal user, HttpRequest requete,
                CancellationToken ct) =>
            {
                var (pdf, nom) = await signalements.EditerAsync(user.UtilisateurId(), id, requete.Poste(), ct);
                return Results.File(pdf, "application/pdf", nom);
            })
           .ExigerPermission(Permissions.PsychotropesRegistre)   // avant le jeton : un refus de droit ne le consomme pas (revue du 2026-12-14)
           .ExigerJetonExport(Pharma.Application.SecuriteBase.ObjetsExport.Registre);
        g.MapPost("/signalements/{id:long}/transmission", async (long id, TransmissionDspRequete req, SignalementsDsp signalements, ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            await signalements.NoterTransmissionAsync(user.UtilisateurId(), id, req.Le, req.Mode, ct);
            return Results.NoContent();
        });
    }
}
