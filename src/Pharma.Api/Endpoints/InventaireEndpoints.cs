using Pharma.Application.Offre;
using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Stock;
using Pharma.Domain.Securite;
using Pharma.Domain.Stock;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>Inventaire tournant : comptage d'un rayon (stock.ajuster), validation des gros écarts (titulaire).</summary>
internal static class InventaireEndpoints
{
    public static void MapInventaire(this RouteGroupBuilder api)
    {
        var inv = api.MapGroup("/inventaires");

        inv.MapGet("", async (ObtenirTableauInventaire obtenir, CancellationToken ct) =>
            {
                var t = await obtenir.ExecuterAsync(ct);
                return Results.Ok(new TableauInventaireDto(
                    t.Rayons.Select(r => new RayonInventaireDto(r.Rayon, r.DernierInventaire, r.NombreLots, r.LotsDateAVerifier, r.EnCoursId)).ToList(),
                    t.Propose?.Rayon, new ParametresInventaireDto(t.Parametres.SeuilBoites, t.Parametres.SeuilMontant),
                    t.EcartsAValider.Select(VersDto).ToList(),
                    t.Sensibles is { } s ? new EtatSensiblesDto(s.Produits, s.Dernier, s.EnCoursId) : null));
            })
           .ExigerPermission(Permissions.StockConsulter)
           .AvecEtatReglageCentral(Pharma.Domain.Reglages.TablesMutualisables.Inventaire);

        // Historique des inventaires par page et filtré (règle des listes)
        inv.MapGet("/historique", async (string? rayon, string? statut, DateOnly? du, DateOnly? au, int? page, int? taille,
                ConsulterHistoriqueInventaires consulter, CancellationToken ct) =>
            {
                var p = await consulter.ExecuterAsync(FiltreHistoriqueInventaire.Lire(rayon, statut, du, au), Pharma.Application.Commun.DemandePage.Lire(page, taille), ct);
                return Results.Ok(new PageDto<InventaireResumeDto>(p.Lignes.Select(h => new InventaireResumeDto(h.Id, h.Rayon, h.Statut, h.CommenceLe, h.CommencePar,
                    h.TermineLe, h.Lignes, h.Ecarts, h.AValider, h.ValeurEcarts)).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.StockConsulter);

        inv.MapPost("", async (CommencerInventaireRequete req, CommencerInventaire commencer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await commencer.ExecuterAsync(req.Rayon, user.UtilisateurId(), req.Aide, ct))))
           .ExigerPermission(Permissions.StockAjuster).ExigerPack(PacksOffre.Inventaire);

        // Comptage des produits sensibles (choisis par le titulaire)
        inv.MapPost("/sensibles", async (CommencerInventaireSensibles commencer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await commencer.ExecuterAsync(user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.StockAjuster).ExigerPack(PacksOffre.Inventaire);

        // Inventaire d'un produit, depuis l'alerte « ancien lot délaissé » (titulaire seul)
        inv.MapPost("/produit/{produitId:long}", async (long produitId, CommencerInventaireProduit commencer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await commencer.ExecuterAsync(produitId, user.UtilisateurId(), ct))))
           .ExigerTitulaire().ExigerPack(PacksOffre.Inventaire);

        inv.MapGet("/{id:long}", async (long id, ObtenirInventaire obtenir, ClaimsPrincipal user, CancellationToken ct) =>
            {
                if (await obtenir.ExecuterAsync(id, ct) is not { } d) return Results.NotFound(new ErreurDto("Inventaire introuvable."));
                var moi = user.UtilisateurId();
                return Results.Ok(new InventaireDto(d.Id, d.Rayon, d.Statut, d.CommenceLe, d.CommencePar, d.TermineLe,
                    d.Lignes.Select(l => new LigneInventaireDto(l.Id, l.LotId, l.Produit, l.NumeroLot, l.DatePeremption, l.DateAVerifier,
                        l.Emplacement, l.Compte, l.DateVerifiee, l.Statut, l.Theorique, l.Ecart, l.ValeurEcart,
                        (l.Comptes ?? []).Select(c => new CompteInventaireEmployeDto(c.UtilisateurId, c.Nom, c.Compte, c.UtilisateurId == moi)).ToList(),
                        l.Comptes?.FirstOrDefault(c => c.UtilisateurId == moi)?.Compte,
                        d.Statut == "en_cours" ? l.TenuParNom : null, d.Statut == "en_cours" && l.TenuPar is { } t && t != moi,
                        d.Statut == "en_cours" ? RegleInventaireEquipe.DejaCompte((l.Comptes ?? []).Select(c => (c.UtilisateurId, c.Nom, c.Compte)), moi) : null,
                        // Vente au détail (script 257) : unités des boîtes ouvertes, théorique caché pendant le comptage (à l'aveugle)
                        l.UnitesACompter, l.CompteUnites, d.Statut == "en_cours" ? null : l.TheoriqueUnites))
                    .ToList()));
            })
           .ExigerPermission(Permissions.StockAjuster);

        // Inventaire à plusieurs employés (script 230) : réglages, rayons de l'inventaire complet de l'employé connecté
        inv.MapGet("/equipe", async (ConsulterEquipeInventaire consulter, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var e = await consulter.ExecuterAsync(user.UtilisateurId(), ct);
                return Results.Ok(new EquipeInventaireDto(new ParametresEquipeInventaireDto(e.Parametres.Comptage, e.Parametres.Repartition), e.CampagneId,
                    e.Rayons.Select(r => new RayonEquipeDto(r.Rayon, r.NombreLots, r.InventaireId, r.Statut, r.Mien,
                        r.Attribues.Select(a => new EmployeInventaireDto(a.Id, a.Nom)).ToList())).ToList(),
                    e.Employes.Select(a => new EmployeInventaireDto(a.Id, a.Nom)).ToList()));
            })
           .ExigerPermission(Permissions.StockConsulter);

        inv.MapPut("/equipe/parametres", async (ParametresEquipeInventaireDto req, ModifierParametresEquipeInventaire modifier, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await modifier.ExecuterAsync(new ParametresEquipeInventaire(req.Comptage, req.Repartition), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerTitulaire().ExigerPack(PacksOffre.Inventaire);

        // Le téléphone ouvre un produit : rayon permis et, en « un seul employé par produit », produit réservé ou refus « en cours de comptage par … »
        inv.MapPost("/{id:long}/lignes/{ligneId:long}/ouvrir", async (long id, long ligneId, OuvrirProduitInventaire ouvrir, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await ouvrir.ExecuterAsync(id, ligneId, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockAjuster).ExigerPack(PacksOffre.Inventaire);

        // Le titulaire libère un produit tenu par un employé (tracé au journal)
        inv.MapPost("/{id:long}/lignes/{ligneId:long}/liberer", async (long id, long ligneId, LibererProduitInventaire liberer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await liberer.ExecuterAsync(id, ligneId, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerTitulaire().ExigerPack(PacksOffre.Inventaire);

        // Produit libéré (un seul employé par produit) : le suivant remet à zéro les comptes déjà saisis et recompte tout (journalisé)
        inv.MapPost("/{id:long}/lignes/{ligneId:long}/repartir-de-zero", async (long id, long ligneId, RepartirDeZeroInventaire repartir,
                ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new RemiseAZeroInventaireDto((await repartir.ExecuterAsync(id, ligneId, user.UtilisateurId(), ct)).BoitesIdentifieesGardees)))
           .ExigerPermission(Permissions.StockAjuster).ExigerPack(PacksOffre.Inventaire);

        inv.MapPut("/{id:long}/lignes/{ligneId:long}", async (long id, long ligneId, ComptageRequete req, CompterLot compter, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await compter.ExecuterAsync(id, ligneId, req.Compte, req.DateVerifiee, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockAjuster);

        // Vente au détail (script 257) : unités comptées dans les boîtes ouvertes du lot
        inv.MapPut("/{id:long}/lignes/{ligneId:long}/unites", async (long id, long ligneId, ComptageUnitesRequete req, CompterUnitesLot compter,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                await compter.ExecuterAsync(id, ligneId, req.Unites, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockAjuster);

        inv.MapPost("/{id:long}/scan", async (long id, ScanInventaireRequete req, ScannerBoiteInventaire scanner, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await scanner.ExecuterAsync(id, req.Code, user.UtilisateurId(), ct);
                return Results.Ok(new ScanInventaireDto(r.LigneId, r.Produit, r.NumeroLot, r.Compte, r.DonneesNonLues));
            })
           .ExigerPermission(Permissions.StockAjuster);

        // Mouvements de stock pendant le comptage (script 234) : questions « les aviez-vous comptées ? » et réponses (poste et téléphone)
        inv.MapGet("/{id:long}/questions", async (long id, ListerMouvementsComptage lister, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await lister.ExecuterAsync(id, user.UtilisateurId(), ct)).Select(v => QuestionDto(v.Mouvement, v.PourMoi, v.PeutRepondre)).ToList()))
           .ExigerPermission(Permissions.StockAjuster);

        // Saisie à la main (script 238) : lot ouvert (saisie touchée), ses mouvements sont notés dès maintenant ; sans pack (pas de réservation)
        inv.MapPost("/{id:long}/lignes/{ligneId:long}/ouverture", async (long id, long ligneId, NoterOuvertureInventaire noter, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await noter.ExecuterAsync(id, ligneId, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockAjuster);

        inv.MapPost("/{id:long}/questions/{mouvementId:long}", async (long id, long mouvementId, ReponseComptageRequete req,
                RepondreMouvementComptage repondre, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(QuestionDto(await repondre.ExecuterAsync(id, mouvementId, req.Reponse, req.Comptees, user.UtilisateurId(), ct), true, true)))
           .ExigerPermission(Permissions.StockAjuster);

        // Comptage récent d'un collègue (moins de 10 minutes) : refus « … terminer quand même ? » sans ?confirme=true (journalisé avec)
        inv.MapPost("/{id:long}/terminer", async (long id, bool? confirme, TerminerInventaire terminer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var b = await terminer.ExecuterAsync(id, user.UtilisateurId(), ct, confirme == true);
                return Results.Ok(new BilanInventaireDto(b.Lignes, b.Conformes, b.Ajustes, b.AValider, b.BoitesEcart, b.ValeurEcart, b.UnitesEcart));
            })
           .ExigerPermission(Permissions.StockAjuster);

        inv.MapPost("/{id:long}/annuler", async (long id, AnnulerInventaire annuler, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await annuler.ExecuterAsync(id, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockAjuster);

        inv.MapPost("/ecarts/{ligneId:long}", async (long ligneId, DecisionEcartRequete req, DeciderEcartInventaire decider, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await decider.ExecuterAsync(ligneId, req.Valider, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerTitulaire();

        inv.MapPut("/parametres", async (ParametresInventaireDto req, ModifierParametresInventaire modifier, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await modifier.ExecuterAsync(new ParametresInventaire(req.SeuilBoites, req.SeuilMontant), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerTitulaire().ExigerPack(PacksOffre.Inventaire);
    }

    private static QuestionComptageDto QuestionDto(MouvementPendantComptage m, bool pourMoi, bool peutRepondre) =>
        new(m.Id, m.LigneId, m.Produit, m.NumeroLot, m.Quantite, m.Heure, m.Question, m.Reponse, m.Comptees, m.Automatique, m.Correction,
            m.AttenduDeNoms, pourMoi, peutRepondre, m.AttenduDe?.Select(e => new EmployeInventaireDto(e.Id, e.Nom)).ToList());

    private static EcartAValiderDto VersDto(EcartAValider e) =>
        new(e.LigneId, e.InventaireId, e.Rayon, e.Produit, e.NumeroLot, e.Theorique, e.Compte, e.Ecart, e.ValeurEcart, e.ComptePar, e.CompteLe,
            e.EcartUnites, e.ValeurEcartUnites);
}
