using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Échanges entre officines (script 222, décisions du titulaire du 2026-12-09) : confrères, échanges (don ou réception), règlements du
/// solde, balance, réglages. Tout est réservé au droit « stock.echanger » (les valeurs au prix d'achat y apparaissent) ; les réglages sont
/// changés par le titulaire seul (contrôle du cas d'usage).
/// </summary>
internal static class EchangesEndpoints
{
    public static void MapEchanges(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/echanges");

        g.MapGet("/confreres", async (string? texte, bool? inactifs, int? page, int? taille, GererConfreres gerer, CancellationToken ct) =>
                Results.Ok(Vers(await gerer.ListerAsync(texte, inactifs ?? false, DemandePage.Lire(page, taille), ct), VersDto)))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/confreres", async (ConfrereRequete req, GererConfreres gerer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await gerer.EnregistrerAsync(null, Saisie(req), user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPut("/confreres/{id:long}", async (long id, ConfrereRequete req, GererConfreres gerer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await gerer.EnregistrerAsync(id, Saisie(req), user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPut("/confreres/{id:long}/activation", async (long id, ActivationRequete req, GererConfreres gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await gerer.ActiverAsync(id, req.Actif, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockEchanger);

        g.MapGet("/produits/{produitId:long}/lots", async (long produitId, IEchangesOfficines echanges, CancellationToken ct) =>
                Results.Ok((await echanges.LotsAsync(produitId, ct)).Select(l => new LotEchangeableDto(l.LotId, l.ProduitId, l.Produit, l.NumeroLot,
                    l.DatePeremption, l.Quantite, l.Bloque, l.SousRegistre, l.PrixAchat, l.PrixPublic)).ToList()))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/produits/{produitId:long}", async (long produitId, IEchangesOfficines echanges, CancellationToken ct) =>
                await echanges.ProduitAsync(produitId, ct) is { } p
                    ? Results.Ok(new ProduitEchangeableDto(p.ProduitId, p.Produit, p.SousRegistre, p.DernierPrixAchat, p.PrixPublic))
                    : Results.NotFound(new ErreurDto("Produit introuvable.")))
           .ExigerPermission(Permissions.StockEchanger);

        g.MapGet("", async (long? confrere, string? sens, DateOnly? du, DateOnly? au, string? produit, bool? aNotifier, int? page, int? taille,
                ConsulterEchanges consulter, CancellationToken ct) =>
                Results.Ok(Vers(await consulter.EchangesAsync(new FiltreEchanges(confrere, string.IsNullOrWhiteSpace(sens) ? null : sens.Trim(), du, au, produit,
                    aNotifier ?? false), DemandePage.Lire(page, taille), ct), VersDto)))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/{id:long}", async (long id, ConsulterEchanges consulter, CancellationToken ct) =>
                await consulter.EchangeAsync(id, ct) is { } e ? Results.Ok(VersDto(e)) : Results.NotFound(new ErreurDto("Échange introuvable.")))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/{id:long}/bon.pdf", async (long id, ImprimerBonEchange imprimer, CancellationToken ct) =>
                await imprimer.ExecuterAsync(id, ct) is { } f
                    ? Results.File(f.Pdf, "application/pdf", f.NomFichier)
                    : Results.NotFound(new ErreurDto("Échange introuvable.")))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("", async (EchangeRequete req, EnregistrerEchange enregistrer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var e = await enregistrer.ExecuterAsync(new SaisieEchange(req.ConfrereId, req.Sens, req.Valorisation, req.Commentaire,
                    Lignes(req.Lignes), req.DemandeId),
                    user.UtilisateurId(), ct);
                return Results.Ok(new EchangeEcritDto(e.Id, e.Numero, e.Valeur));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPut("/{id:long}/notification", async (long id, NotificationCommissionRequete req, EnregistrerEchange enregistrer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await enregistrer.NoterNotificationAsync(id, req.Le, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockEchanger);

        g.MapGet("/reglements", async (long? confrere, DateOnly? du, DateOnly? au, int? page, int? taille, ConsulterEchanges consulter, CancellationToken ct) =>
                Results.Ok(Vers(await consulter.ReglementsAsync(confrere, du, au, DemandePage.Lire(page, taille), ct),
                    r => new ReglementEchangeDto(r.Id, r.Le, r.ConfrereId, r.Confrere, r.Sens, r.Mode, r.Montant, r.Reference, r.Employe, r.Source,
                        r.PartTiroir, r.SessionOuverte, r.AnnuleId, r.MotifAnnulation, r.Annule, r.NumeroBon, r.FigeLegere))))
           .ExigerPermission(Permissions.StockEchanger);
        // Espèces (script 223) : tiroir de la caisse ouverte du poste, ou coffre (droit de gérer la trésorerie, vérifié par le cas d'usage)
        g.MapPost("/reglements", async (ReglementEchangeRequete req, HttpRequest requete, EnregistrerEchange enregistrer, ClaimsPrincipal user,
                    CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await enregistrer.ReglerAsync(new SaisieReglementEchange(req.ConfrereId, req.Sens, req.Mode, req.Montant,
                    req.Reference, req.Commentaire, req.Source, req.PartTiroir), user.UtilisateurId(), ct, requete.Poste()))))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/reglements/{id:long}/annuler", async (long id, AnnulationReglementEchangeRequete req, EnregistrerEchange enregistrer, ClaimsPrincipal user,
                    CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await enregistrer.AnnulerReglementAsync(id, req.Motif, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.StockEchanger);

        // Lot 6 H2-4 (scripts 236 et central 124) : règlements et échanges avec les officines légères reliées, vus du central ; contestation
        g.MapGet("/legeres", async (bool? aTraiter, int? page, int? taille, GererMouvementsLegeres gerer, CancellationToken ct) =>
                Results.Ok(Vers(await gerer.ListerAsync(aTraiter == true, DemandePage.Lire(page, taille), ct),
                    m => new MouvementLegereLocalDto(m.Id, m.Nature, m.ConfrereId, m.Confrere, m.DeclarePar, m.Sens, m.Mode, m.Montant, m.Reference,
                        m.DemandeNumero, m.Etat, m.Raison, m.DecisionEnAttente, m.DeclareLe, m.AConfirmer, m.Contestable))))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/legeres/a-traiter", async (GererMouvementsLegeres gerer, CancellationToken ct) => Results.Ok(await gerer.ATraiterAsync(ct)))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/legeres/{id:long}/contester", async (long id, ContestationMouvementLegereRequete req, GererMouvementsLegeres gerer, ClaimsPrincipal user,
                    CancellationToken ct) =>
            {
                await gerer.ContesterAsync(id, req.Raison, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockEchanger);

        // Lot 6 H2-7 (script central 128) : invitation d'une pharmacie hors Tracodex (données de l'officine seulement)
        g.MapPost("/confreres/{id:long}/invitation", async (long id, InviterConfrereRequete req, InviterConfrere inviter, ClaimsPrincipal user,
                CancellationToken ct) =>
                Results.Ok(new InvitationConfrereDto(await inviter.ExecuterAsync(id, req.Telephone, req.TelephoneOfficine, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.StockEchanger);

        // Lot 6 H2-6 (scripts 237 et central 127) : reprise des échanges de la version légère (une fois) et historique repris, en lecture
        g.MapGet("/reprise-legere", async (ReprendreEchangesLegere reprise, CancellationToken ct) =>
            {
                var e = await reprise.EtatAsync(ct);
                return Results.Ok(new RepriseLegereLocaleDto(e.Etat ?? RegleRepriseLegere.Aucune, e.Confreres, e.Lignes, e.FaiteLe, e.NoteeCentral, e.Geles));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/reprise-legere", async (ReprendreEchangesLegere reprise, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await reprise.ExecuterAsync(user.UtilisateurId(), ct);
                return Results.Ok(new RepriseLegereLocaleDto(RegleRepriseLegere.Faite, r.Confreres, r.Lignes, null, r.NoteeCentral));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/reprise-legere/historique", async (long? confrere, int? page, int? taille, ReprendreEchangesLegere reprise, CancellationToken ct) =>
                Results.Ok(Vers(await reprise.HistoriqueAsync(confrere, DemandePage.Lire(page, taille), ct),
                    h => new HistoriqueLegereDto(h.Id, h.ConfrereId, h.Confrere, h.Nature, h.Sens, h.Le, h.Numero, h.Montant, h.Etat, h.Mode, h.Reference,
                        h.Detail, h.Raison))))
           .ExigerPermission(Permissions.StockEchanger);

        // Décision du 2026-12-09 : balance par confrère (tableau) et échanges sans paiement non compensés d'un confrère
        g.MapGet("/balance/confreres", async (DateOnly du, DateOnly au, bool? nonRegles, int? page, int? taille, ConsulterEchanges consulter,
                CancellationToken ct) =>
            {
                var b = await consulter.BalanceParConfrereAsync(du, au, nonRegles == true, DemandePage.Lire(page, taille), ct);
                return Results.Ok(new BalanceParConfrereDto(Vers(b.Confreres, VersDto), VersDto(b.Totaux)));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/balance/confreres/{id:long}/non-compenses", async (long id, ConsulterEchanges consulter, CancellationToken ct) =>
            {
                var n = await consulter.NonCompensesAsync(id, ct);
                return Results.Ok(new NonCompensesDto(n.ConfrereId, n.Confrere, n.Solde,
                    n.Echanges.Select(e => new EchangeNonCompenseDto(e.Id, e.Numero, e.Le, e.Sens, e.Valeur, e.Reste)).ToList(), n.Tronque));
            })
           .ExigerPermission(Permissions.StockEchanger);
        // Historique du 2026-12-09 (points 1 à 4) : totaux de la liste, historique d'un confrère, balance par produit, balance à une date
        g.MapGet("/totaux", async (long? confrere, string? sens, DateOnly? du, DateOnly? au, string? produit, bool? aNotifier, ConsulterEchanges consulter,
                CancellationToken ct) =>
            {
                var t = await consulter.TotauxAsync(new FiltreEchanges(confrere, string.IsNullOrWhiteSpace(sens) ? null : sens.Trim(), du, au, produit,
                    aNotifier ?? false), ct);
                return Results.Ok(new TotauxEchangesDto(t.Nombre, t.BoitesDonnees, t.ValeurDonnee, t.BoitesRecues, t.ValeurRecue, t.Ecart));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/balance/confreres/{id:long}/historique", async (long id, DateOnly du, DateOnly au, int? page, int? taille, ConsulterEchanges consulter,
                CancellationToken ct) =>
            {
                var h = await consulter.HistoriqueAsync(id, du, au, DemandePage.Lire(page, taille), ct);
                return Results.Ok(new HistoriqueConfrereDto(h.ConfrereId, h.Confrere, h.SoldeDebut,
                    Vers(h.Mouvements, m => new MouvementConfrereDto(m.Le, m.Nature, m.Reference, m.Detail, m.Boites, m.Montant, m.SoldeApres)), h.SoldeFin));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/balance/produits", async (long? confrere, DateOnly du, DateOnly au, string? produit, int? page, int? taille, ConsulterEchanges consulter,
                CancellationToken ct) =>
            {
                var b = await consulter.BalanceParProduitAsync(confrere, du, au, produit, DemandePage.Lire(page, taille), ct);
                static BalanceProduitDto Dto(BalanceProduit x) => new(x.ConfrereId, x.Confrere, x.ProduitId, x.Produit, x.BoitesDonnees, x.ValeurDonnee,
                    x.BoitesRecues, x.ValeurRecue);
                return Results.Ok(new BalanceParProduitDto(Vers(b.Lignes, Dto), Dto(b.Totaux)));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/balance/a-date", async (DateOnly le, bool? nonRegles, int? page, int? taille, ConsulterEchanges consulter, CancellationToken ct) =>
            {
                var b = await consulter.BalanceALaDateAsync(le, nonRegles == true, DemandePage.Lire(page, taille), ct);
                return Results.Ok(new BalanceParConfrereDto(Vers(b.Confreres, VersDto), VersDto(b.Totaux)));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/balance", async (long? confrere, DateOnly du, DateOnly au, string? pas, ConsulterEchanges consulter, CancellationToken ct) =>
            {
                var b = await consulter.BalanceAsync(confrere, du, au, pas, ct);
                return Results.Ok(new BalanceEchangesDto(b.SoldeDebut, b.Periodes.Select(p => new PeriodeBalanceDto(p.Debut, p.Donne, p.Recu,
                    p.ArgentRecu, p.ArgentVerse, p.SoldeFin)).ToList(), b.SoldeFin));
            })
           .ExigerPermission(Permissions.StockEchanger);

        g.MapGet("/parametres", async (ReglerEchanges regler, CancellationToken ct) =>
            {
                var p = await regler.LireAsync(ct);
                return Results.Ok(new ParametresEchangeDto(p.PsychotropesAutorises, p.ValorisationDefaut, p.EntreeDemande));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPut("/parametres", async (ParametresEchangeDto req, ReglerEchanges regler, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await regler.EnregistrerAsync(new ParametresEchange(req.PsychotropesAutorises, req.ValorisationDefaut,
                    string.IsNullOrWhiteSpace(req.EntreeDemande) ? RegleDemandesConfrere.Choix : req.EntreeDemande.Trim()), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerTitulaire();

        // Script 223 : demandes à un confrère (honorer l'ordonnance) : liste filtrée et paginée, annulation, relance, achat au confrère.
        // L'arrivée par échange reçu passe par POST /echanges (DemandeId). L'achat exige aussi achats.receptionner et prix.modifier (réception).
        g.MapGet("/demandes", async (string? etat, long? confrere, DateOnly? du, DateOnly? au, int? page, int? taille, GererDemandesConfrere gerer,
                Pharma.Application.Commun.IHorloge horloge, CancellationToken ct) =>
            {
                var p = await gerer.ListerAsync(new FiltreDemandesConfrere(etat, confrere, du, au), DemandePage.Lire(page, taille), ct);
                return Results.Ok(Vers(p, d => VersDto(d, horloge.MaintenantUtc)));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/demandes/{id:long}", async (long id, GererDemandesConfrere gerer, Pharma.Application.Commun.IHorloge horloge, CancellationToken ct) =>
                await gerer.LireAsync(id, ct) is { } d ? Results.Ok(VersDto(d, horloge.MaintenantUtc)) : Results.NotFound(new ErreurDto("Demande introuvable.")))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/demandes/{id:long}/annuler", async (long id, AnnulationDemandeConfrereRequete req, GererDemandesConfrere gerer, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                await gerer.AnnulerAsync(id, req.Raison, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/demandes/{id:long}/relancer", async (long id, RelanceDemandeConfrereRequete req, GererDemandesConfrere gerer, ClaimsPrincipal user,
                CancellationToken ct) =>
                Results.Ok(new DemandeRelanceeDto(await gerer.RelancerAsync(id, req.ConfrereId, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/demandes/{id:long}/achat", async (long id, AchatDemandeConfrereRequete req, GererDemandesConfrere gerer, ClaimsPrincipal user,
                CancellationToken ct) => Results.Ok(Vers(await gerer.AcheterAsync(id, Achat(req), user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/demandes/{id:long}/echange", async (long id, EchangeDemandeConfrereRequete req, GererDemandesConfrere gerer, EnregistrerEchange enregistrer,
                ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(Vers(await gerer.RecevoirParEchangeAsync(id, Echange(req), enregistrer, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.StockEchanger);

        // Lot 2c (script 225) : demandes reçues d'une officine du groupe par le central (pastille, liste, acceptation, refus) et lien
        // d'une fiche confrère à une officine du groupe (vide : pharmacie hors Tracodex, circuit local).
        g.MapGet("/recues", async (string? etat, int? page, int? taille, GererDemandesRecues gerer, Pharma.Application.Commun.IHorloge horloge, CancellationToken ct) =>
                Results.Ok(Vers(await gerer.ListerAsync(etat, DemandePage.Lire(page, taille), ct), d => VersDto(d, horloge.MaintenantUtc))))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/recues/a-traiter", async (GererDemandesRecues gerer, CancellationToken ct) =>
                Results.Ok(new DemandesRecuesATraiterDto(await gerer.ATraiterAsync(ct))))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/recues/{id:long}", async (long id, GererDemandesRecues gerer, Pharma.Application.Commun.IHorloge horloge, CancellationToken ct) =>
                await gerer.LireAsync(id, ct) is { } d ? Results.Ok(VersDto(d, horloge.MaintenantUtc)) : Results.NotFound(new ErreurDto("Demande introuvable.")))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/recues/{id:long}/accepter", async (long id, AcceptationDemandeRecueRequete req, GererDemandesRecues gerer, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                await gerer.AccepterAsync(id, req.Quantites?.Select(q => new QuantiteAccordee(q.Rang, q.Quantite)).ToList(), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/recues/{id:long}/refuser", async (long id, RefusDemandeRecueRequete req, GererDemandesRecues gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await gerer.RefuserAsync(id, req.Code, req.Texte, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockEchanger);
        // Lot 2c-4 : remise d'une demande acceptée (échange donné, lots annoncés au central)
        g.MapGet("/recues/{id:long}/remise", async (long id, GererDemandesRecues gerer, ClaimsPrincipal user, Pharma.Application.Commun.IHorloge horloge,
                CancellationToken ct) =>
            {
                var p = await gerer.PreparerRemiseAsync(id, user.UtilisateurId(), ct);
                return Results.Ok(new PreparationRemiseDto(VersDto(p.Demande, horloge.MaintenantUtc),
                    p.Lignes.Select(l => new LigneRemiseDto(l.Rang, l.ProduitDemande, l.Demandee, l.Accordee, l.ProduitId, l.ProduitLocal,
                        l.Lots.Select(x => new LotRemisableDto(x.LotId, x.NumeroLot, x.DatePeremption, x.Quantite)).ToList())).ToList(),
                    p.ValorisationDefaut == RegleEchanges.Public ? RegleEchanges.Public : RegleEchanges.Achat));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/recues/{id:long}/remettre", async (long id, RemiseDemandeRecueRequete req, GererDemandesRecues gerer, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                var r = await gerer.RemettreAsync(id, req.Valorisation, req.Lots?.Select(l => new SaisieLotRemis(l.Rang, l.LotId, l.Quantite, l.Boites)).ToList(),
                    user.UtilisateurId(), ct);
                return Results.Ok(new ResultatRemiseDto(r.Echange.Id, r.Echange.Numero, r.Echange.Valeur, r.Avertissement));
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapGet("/groupe", async (GererDemandesRecues gerer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await gerer.OfficinesGroupeAsync(user.UtilisateurId(), ct))
                    .Select(o => new OfficineGroupePosteDto(o.Id, o.Nom, o.Telephone, o.WilayaCode, o.Commune)).ToList()))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPut("/confreres/{id:long}/officine", async (long id, LienOfficineRequete req, GererDemandesRecues gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await gerer.RelierAsync(id, req.Officine, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockEchanger);
        // H2-1 (script 235, central 121) : mise en relation de la fiche avec une officine légère (n° d'agrément), retrait
        g.MapPost("/confreres/{id:long}/relation-legere", async (long id, DemandeRelationLegereRequete req, GererDemandesRecues gerer, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                await gerer.DemanderRelationAsync(id, req.Agrement, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/confreres/{id:long}/relation-legere/retrait", async (long id, GererDemandesRecues gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await gerer.RetirerRelationAsync(id, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockEchanger);
        // Script central 131 : relations reprises de la version légère (ancienne officine légère passée au logiciel complet), retrait depuis la fiche
        g.MapGet("/relations-passees", async (GererDemandesRecues gerer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await gerer.RelationsPasseesAsync(user.UtilisateurId(), ct))
                    .Select(r => new OfficineGroupePosteDto(r.Officine, r.Nom ?? "Officine", null, r.WilayaCode, r.Commune)).ToList()))
           .ExigerPermission(Permissions.StockEchanger);
        g.MapPost("/confreres/{id:long}/relation-passee/retrait", async (long id, GererDemandesRecues gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await gerer.RetirerRelationPasseeAsync(id, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.StockEchanger);
    }

    private static DemandeRecueDto VersDto(DemandeRecue d, DateTime maintenantUtc) => new(d.Id, d.Numero, d.OfficineNom, d.OfficineTelephone, d.OfficineWilaya,
        d.ConfrereId, d.Employe, d.PatientAttend,
        d.Lignes.Select(l => new LigneDemandeRecueDto(l.Rang, l.Produit, l.NumEnregistrement, l.CodeBarre, l.Quantite,
            d.Reponse?.FirstOrDefault(q => q.Rang == l.Rang)?.Quantite)).ToList(),
        d.Etat, d.ATraiter(maintenantUtc), d.Raison, d.Remise?.Select(l => new LotRemisPosteDto(l.Rang, l.Lot, l.Peremption, l.Quantite)).ToList(),
        d.EcheanceUtc, d.EnvoyeeLeUtc, d.RecueLeUtc, d.ReponduePar, d.RepondueLeUtc, d.EchangeId, d.EchangeNumero);

    /// <summary>
    /// Décision du 2026-12-09 : le vendeur reçoit à la Caisse, sur la vente en attente, le produit demandé à un confrère (échange reçu ou achat
    /// selon le réglage du titulaire) ; droit de vendre ; un prix d'achat différent du proposé exige le droit de modifier un prix.
    /// </summary>
    public static void MapDemandesConfrereCaisse(this RouteGroupBuilder caisse)
    {
        caisse.MapGet("/demandes-confrere/{id:long}", async (long id, GererDemandesConfrere gerer, ReglerEchanges regler,
                Pharma.Application.Commun.IHorloge horloge, CancellationToken ct) =>
                await gerer.LireAsync(id, ct) is { } d && await regler.LireAsync(ct) is { } p
                    ? Results.Ok(new DemandeCaisseDto(VersDto(d, horloge.MaintenantUtc), p.EntreeDemande, p.ValorisationDefaut))
                    : Results.NotFound(new ErreurDto("Demande introuvable.")))
           .ExigerPermission(Permissions.CaisseVendre);
        caisse.MapPost("/demandes-confrere/{id:long}/achat", async (long id, AchatDemandeConfrereRequete req, GererDemandesConfrere gerer,
                ClaimsPrincipal user, CancellationToken ct) => Results.Ok(Vers(await gerer.AcheterAsync(id, Achat(req), user.UtilisateurId(), ct, depuisCaisse: true))))
           .ExigerPermission(Permissions.CaisseVendre);
        caisse.MapPost("/demandes-confrere/{id:long}/echange", async (long id, EchangeDemandeConfrereRequete req, GererDemandesConfrere gerer,
                EnregistrerEchange enregistrer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(Vers(await gerer.RecevoirParEchangeAsync(id, Echange(req), enregistrer, user.UtilisateurId(), ct, depuisCaisse: true))))
           .ExigerPermission(Permissions.CaisseVendre);
    }

    private static List<SaisieLigneEchange> Lignes(List<LigneEchangeRequete>? lignes) => (lignes ?? [])
        .Select(l => new SaisieLigneEchange(l.LotId, l.ProduitId, l.NumeroLot, l.DatePeremption, l.Quantite, l.PrixUnitaire, l.PrixAchatLot, l.Boites)).ToList();

    private static SaisieAchatDemande Achat(AchatDemandeConfrereRequete req) => new(req.NumeroPiece,
        (req.Lignes ?? []).Select(l => new LigneAchatDemande(l.ProduitId, l.NumeroLot, l.DatePeremption, l.Quantite, l.PrixAchatHt)).ToList());

    private static SaisieEchange Echange(EchangeDemandeConfrereRequete req) =>
        new(0, RegleEchanges.Recu, req.Valorisation, req.Commentaire, Lignes(req.Lignes));

    private static ArriveeDemandeDto Vers(ArriveeDemande a) =>
        new(a.Id, a.Numero, a.Stocks.Select(s => new StockProduitDto(s.ProduitId, s.Produit, s.Avant, s.Apres)).ToList());

    private static BalanceConfrereDto VersDto(BalanceConfrere b) =>
        new(b.ConfrereId, b.Confrere, b.SoldeDebut, b.Donne, b.Recu, b.ArgentRecu, b.ArgentVerse, b.SoldeFin);

    private static DemandeConfrereDto VersDto(DemandeConfrere d, DateTime maintenantUtc) => new(d.Id, d.Numero, d.CreeLe, d.PanierAttenteId,
        d.VenteLibelle, d.ConfrereId, d.Confrere, d.ConfrereTelephone, d.PatientAttend, d.Statut, d.Expiree(maintenantUtc), d.ExpireLe, d.Arrivee,
        d.EchangeNumero, d.ReceptionId, d.RaisonAnnulation, d.Employe,
        d.Lignes.Select(l => new LigneDemandeConfrereDto(l.ProduitId, l.Produit, l.Quantite, l.PrixPropose, l.Stock)).ToList(), d.RaisonMalgreStock, d.StockVu,
        d.Canal, d.CentralEtat, d.CentralRaison, d.CentralReponse?.Select(q => new QuantiteAccordeeDto(q.Rang, q.Quantite)).ToList(),
        d.CentralRemise?.Select(l => new LotRemisPosteDto(l.Rang, l.Lot, l.Peremption, l.Quantite)).ToList());

    private static SaisieConfrere Saisie(ConfrereRequete r) =>
        new(r.Nom, r.Pharmacien, r.Adresse, r.WilayaCode, r.CommuneId, r.Telephone, r.Email, r.EquipeTracodex, r.Note, r.NumeroAgrement, r.NumeroOrdre);

    private static PageDto<TDto> Vers<T, TDto>(Page<T> p, Func<T, TDto> convertir) => new(p.Lignes.Select(convertir).ToList(), p.Total, p.Numero, p.Taille);

    private static ConfrereDto VersDto(Confrere c) => new(c.Id, c.Nom, c.Pharmacien, c.Adresse, c.WilayaCode, c.Wilaya, c.CommuneId, c.Commune,
        c.Telephone, c.Email, c.EquipeTracodex, c.Note, c.Actif, c.Solde, c.OfficineReseau,
        c.OfficineLegere, c.RelationEtat, c.RelationConflit, c.NumeroAgrement, c.NumeroOrdre);

    private static EchangeDto VersDto(Echange e) => new(e.Id, e.Numero, e.Le, e.ConfrereId, e.Confrere, e.Sens, e.Valorisation, e.Valeur, e.Boites,
        e.SousRegistre, e.NotifieLe, e.Employe, e.Commentaire,
        e.Lignes.Select(l => new LigneEchangeDto(l.Produit, l.NumeroLot, l.DatePeremption, l.Quantite, l.PrixUnitaire)).ToList());
}
