using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Chifa;
using Pharma.Application.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Volet Chifa : compléments (2026-11-15, script 100) : centres payeurs (liste : droit de vendre ; ajout et modification : admin.parametres),
/// informations Chifa d'une vente (droit de vendre), exclusion du traitement et rétablissement (chifa.exclure), liste des ventes Chifa.
/// </summary>
internal static class ChifaEndpoints
{
    public static void MapChifaComplements(this RouteGroupBuilder api)
    {
        api.MapGet("/centres-payeurs", async (long? organismeId, bool? actif, string? q, int? page, int? taille, CentresPayeurs centres,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await centres.ListerAsync(organismeId, actif, q, DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<CentrePayeurDto>(p.Lignes.Select(Dto).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        api.MapPost("/centres-payeurs", async (CentrePayeurSaisie s, CentresPayeurs centres, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(Dto(await centres.EnregistrerAsync(null, s.OrganismeId, s.Code, s.Nom, s.Actif, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.AdminParametres)
           .GererErreursMetier();

        api.MapPut("/centres-payeurs/{id:long}", async (long id, CentrePayeurSaisie s, CentresPayeurs centres, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(Dto(await centres.EnregistrerAsync(id, s.OrganismeId, s.Code, s.Nom, s.Actif, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.AdminParametres)
           .GererErreursMetier();

        // Ventes Chifa : exclues = non (défaut), oui, tous
        api.MapGet("/chifa/ventes", async (string? q, long? centrePayeurId, string? exclues, int? page, int? taille, ConsulterVentesChifa consulter,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await consulter.ListerAsync(new FiltreVentesChifa(q, centrePayeurId, FiltreVentesChifa.Lire(exclues)),
                    DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<VenteChifaDto>(p.Lignes.Select(Dto).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        api.MapGet("/chifa/ventes/{id:long}", async (long id, ConsulterVentesChifa consulter, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(Dto(await consulter.LireAsync(id, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        // Retours avec part organisme à corriger dans CHIFA-Officine (script 155) : etat = a_corriger (défaut), corriges, tous
        api.MapGet("/chifa/retours-a-corriger", async (string? q, string? etat, int? page, int? taille, ConsulterVentesChifa consulter,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await consulter.RetoursACorrigerAsync(new FiltreRetoursACorriger(q, FiltreRetoursACorriger.Lire(etat)),
                    DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<RetourACorrigerChifaDto>(p.Lignes.Select(r => new RetourACorrigerChifaDto(r.RetourId, r.RetourLe, r.RetourPar,
                    r.VenteId, r.Numero, r.DateVente, r.Patient, r.NumAssure, r.FactureChifa, r.Produits, r.PartOrganisme, r.Deposee, r.CorrigeLe,
                    r.CorrigePar)).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        api.MapPost("/chifa/retours-a-corriger/{retourId:long}/corrige", async (long retourId, EnregistrerInfosChifa enregistrer, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                await enregistrer.MarquerRetourCorrigeAsync(retourId, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        api.MapGet("/chifa/employes", async (ConsulterVentesChifa consulter, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await consulter.EmployesAsync(user.UtilisateurId(), ct)).Select(e => new EmployeChoixDto(e.Id, e.Nom)).ToList()))
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        api.MapPut("/ventes/{id:long}/chifa", async (long id, ChifaInfosSaisie s, EnregistrerInfosChifa enregistrer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await enregistrer.ExecuterAsync(id, new InfosChifa(s.DateSoins, s.CentrePayeurId, s.SaisiParId, s.MajorationType, s.MajorationMontant),
                    s.RetenirCentre, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        api.MapPost("/ventes/{id:long}/chifa/exclusion", async (long id, ExclusionChifaRequete r, ExclureVenteChifa exclure, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await exclure.ExclureAsync(id, r.MotifCode, r.Texte, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.ChifaExclure)
           .GererErreursMetier();

        api.MapDelete("/ventes/{id:long}/chifa/exclusion", async (long id, ExclureVenteChifa exclure, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await exclure.RetablirAsync(id, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.ChifaExclure)
           .GererErreursMetier();

        // Conflits de n° de facture Chifa (script 101, fusion vers chifa_facture) : titulaire
        // Filtré et paginé par le serveur : etat = a_trancher (défaut), tranches, tous ; période sur la date de vente ; q = n° de vente ou de facture
        api.MapGet("/chifa/conflits-facture", async (string? etat, DateOnly? du, DateOnly? au, string? q, int? page, int? taille,
                ConflitsFactureChifa conflits, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await conflits.ListerAsync(Pharma.Application.Chifa.FiltreConflitsFacture.Lire(etat, du, au, q),
                    Pharma.Application.Commun.DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<ConflitFactureDto>(p.Lignes.Select(c => new ConflitFactureDto(c.VenteId, c.NumeroVente, c.DateVente,
                    c.AncienNumero, c.NumeroActuel, c.ValeurRetenue, c.TrancheLe, c.TranchePar)).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerTitulaire()
           .GererErreursMetier();

        api.MapPost("/chifa/conflits-facture/{venteId:long}", async (long venteId, TrancherConflitFactureRequete r, ConflitsFactureChifa conflits,
                ClaimsPrincipal user, CancellationToken ct) =>
                await conflits.TrancherAsync(venteId, r.ValeurRetenue, user.UtilisateurId(), ct) ? Results.NoContent() : Results.NotFound())
           .ExigerTitulaire()
           .GererErreursMetier();

        // Nomenclature CNAS et indicateurs de majoration (script 203) : titulaire ; etat = a_valider (défaut), majorables, exclus, tous
        api.MapGet("/chifa/nomenclature-cnas", async (string? q, string? etat, string? laboratoire, int? page, int? taille, NomenclatureCnasService service,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                var (p, s) = await service.ListerAsync(new FiltreNomenclatureCnas(q, etat ?? "", laboratoire), DemandePage.Lire(page, taille),
                    user.UtilisateurId(), ct);
                return Results.Ok(new NomenclatureCnasDto(new PageDto<CodeCnasDto>(p.Lignes.Select(Dto).ToList(), p.Total, p.Numero, p.Taille),
                    s.Codes, s.AValider, s.Majorables, s.ProduitsSansCode, s.LiensIncertains));
            })
           .ExigerTitulaire()
           .GererErreursMetier();

        // Validation groupée (page ou tout le filtre) : Confirmer = false compte seulement les codes touchés
        api.MapPost("/chifa/nomenclature-cnas/lot", async (LotCodesCnasRequete r, NomenclatureCnasService service, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new LotCodesCnasDto((await service.ValiderLotAsync(new FiltreNomenclatureCnas(r.Recherche, r.Etat ?? "", r.Laboratoire), r.Codes,
                    r.Majorable20, r.Confirmer, user.UtilisateurId(), ct)).Nombre)))
           .ExigerTitulaire()
           .GererErreursMetier();

        api.MapPut("/chifa/nomenclature-cnas/{code}", async (string code, IndicateursCnasSaisie s, NomenclatureCnasService service, ClaimsPrincipal user,
                CancellationToken ct) =>
                Results.Ok(Dto(await service.ModifierAsync(code, s.Majorable20, s.Exclu10, user.UtilisateurId(), ct))))
           .ExigerTitulaire()
           .GererErreursMetier();

        MapBordereaux(api);
        MapChifaOfficine(api);
    }

    /// <summary>
    /// Lot B Chifa (script 206) : copie de STOCK.mdb lue en lecture seule (chifa.importer), « CHIFA non traitées » (droit de vendre),
    /// exclusion du traitement d'une facture et rétablissement (chifa.exclure), contrôle de notre vente avant signature (droit de vendre).
    /// </summary>
    private static void MapChifaOfficine(RouteGroupBuilder api)
    {
        api.MapGet("/chifa/officine/etat", async (FacturesChifaOfficineService service, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var (reglee, fichier, derniere) = await service.EtatAsync(user.UtilisateurId(), ct);
                return Results.Ok(new EtatChifaOfficineDto(reglee, fichier, derniere is null ? null : Dto(derniere)));
            })
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        api.MapPost("/chifa/officine/lecture", async (FacturesChifaOfficineService service, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(Dto(await service.LireCopieAsync(user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.ChifaImporter)
           .GererErreursMetier();

        // etat = non_traitees (défaut), rapprochees, exclues, toutes ; mois = aaaa-mm (vide : tous)
        api.MapGet("/chifa/officine/factures", async (string? q, string? mois, string? etat, int? page, int? taille, FacturesChifaOfficineService service,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                var (p, s) = await service.ListerAsync(new FiltreFacturesChifaOfficine(q, mois, FiltreFacturesChifaOfficine.LireEtat(etat)),
                    DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                return Results.Ok(new ListeChifaOfficineDto(new PageDto<FactureChifaOfficineDto>(p.Lignes.Select(Dto).ToList(), p.Total, p.Numero, p.Taille),
                    s.NonTraitees, s.TotalNonTraitees));
            })
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        api.MapGet("/chifa/officine/factures/{numero}", async (string numero, FacturesChifaOfficineService service, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var (f, lignes) = await service.DetailAsync(numero, user.UtilisateurId(), ct);
                return Results.Ok(new FicheFactureChifaOfficineDto(Dto(f), lignes.Select(l => new LigneFactureChifaOfficineDto(l.Rang, l.CodeCnas, l.NomCnas,
                    l.ProduitId, l.Produit, l.Prix, l.Quantite, l.DureeJours, l.Montant, l.PartAssure, l.PartOrganisme, l.StockVendable)).ToList()));
            })
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        api.MapPost("/chifa/officine/factures/{numero}/exclusion", async (string numero, ExclusionChifaRequete r, FacturesChifaOfficineService service,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                await service.ExclureAsync(numero, r.MotifCode, r.Texte, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.ChifaExclure)
           .GererErreursMetier();

        api.MapDelete("/chifa/officine/factures/{numero}/exclusion", async (string numero, FacturesChifaOfficineService service, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                await service.RetablirAsync(numero, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.ChifaExclure)
           .GererErreursMetier();

        // Contrôle avant signature : lecture seule, rien n'est écrit
        api.MapPost("/chifa/controle-vente", async (ControleChifaRequete r, ControlerVenteChifa controler, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await controler.ExecuterAsync(r.Lignes?.Select(l => new LigneControleChifa(l.ProduitId, l.Quantite, l.Prix, l.PrixChifa)).ToList(),
                        user.UtilisateurId(), ct))
                    .Select(x => new ResultatControleChifaDto(x.ProduitId, x.Produit, x.CodeCnas, x.NomCnas, x.Quantite, x.Stock, x.Prix, x.TarifReference,
                        x.Differences.Select(d => new DifferenceChifaDto(d.Code, d.Texte, d.Rouge)).ToList(), x.Rouge)).ToList()))
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        // Liste CHIFA de la vente (passerelle P1) : code CNAS, nom CNAS, quantité, durée ; lecture seule, rien n'est écrit
        api.MapPost("/chifa/liste-vente", async (ListeChifaRequete r, ListerChifaVente lister, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await lister.ExecuterAsync(r.Lignes?.Select(l => new EntreeListeChifa(l.ProduitId, l.Quantite)).ToList(), r.DureeTraitementJours,
                        user.UtilisateurId(), ct, ConversionsDto.Traitements(r.Traitements)))
                    .Select(ConversionsDto.Dto).ToList()))
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        // Durée et posologie des médicaments d'une vente avec ordonnance, Chifa ou non (2026-12-16) ; lecture seule, rien n'est écrit
        api.MapPost("/caisse/traitements-vente", async (ListeChifaRequete r, ListerChifaVente lister, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await lister.TraitementsAsync(r.Lignes?.Select(l => new EntreeListeChifa(l.ProduitId, l.Quantite)).ToList(), r.DureeTraitementJours,
                        user.UtilisateurId(), ct, ConversionsDto.Traitements(r.Traitements)))
                    .Select(ConversionsDto.Dto).ToList()))
           .ExigerPermission(Permissions.CaisseVendre)
           .GererErreursMetier();

        // Durées et posologies Chifa (lot 2 du connecteur Chifa, script 261) : durée générale et réglage par produit (droit admin.parametres)
        api.MapGet("/admin/chifa/traitements", async (ReglerTraitementsChifa regler, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var (general, produits) = await regler.ListerAsync(user.UtilisateurId(), ct);
                return Results.Ok(new TraitementsChifaDto(general,
                    produits.Select(p => new DefautTraitementProduitDto(p.ProduitId, p.Produit, p.DureeJours, ConversionsDto.Dto(p.Posologie))).ToList(),
                    RegleTraitementChifa.DureesProposees, RegleTraitementChifa.UnitesProposees));
            })
           .ExigerPermission(Permissions.AdminParametres)
           .GererErreursMetier();
        api.MapPut("/admin/chifa/traitements/general", async (DureeGeneraleChifaRequete r, ReglerTraitementsChifa regler, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                await regler.ReglerDureeGeneraleAsync(r.Duree, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.AdminParametres)
           .GererErreursMetier();
        api.MapPut("/admin/chifa/traitements/produits/{produitId:long}", async (long produitId, TraitementProduitChifaRequete r, ReglerTraitementsChifa regler,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                await regler.ReglerProduitAsync(produitId, r.DureeJours, ConversionsDto.Posologie(r.Posologie), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.AdminParametres)
           .GererErreursMetier();
    }

    private static LectureChifaOfficineDto Dto(LectureChifaOfficine l) => new(l.Id, l.LuLe, l.LuPar, l.Fichier, l.Octets, l.CopieDu, l.Factures, l.Lignes,
        l.Nouvelles, l.Modifiees, l.Ignorees);

    private static FactureChifaOfficineDto Dto(FactureChifaOfficine f) => new(f.Numero, f.DateFacture, f.DateSoins, f.NumBordereau, f.EtatBordereau, f.Caisse,
        f.Lignes, f.Boites, f.MontantOrdonnance, f.PartAssure, f.PartOrganisme, f.MajorationType, f.MajorationMontant, f.Fae, f.TotalOrganisme, f.VenteId,
        f.VenteNumero, f.ExclueLe, f.ExcluePar, f.Exclusion, f.AbsenteDerniereCopie, f.PremiereLecture);

    /// <summary>Bordereaux Chifa / MDN (script 110) : droit chifa.bordereaux pour tout (consultation, création, dépôt, rejets).</summary>
    private static void MapBordereaux(RouteGroupBuilder api)
    {
        var b = api.MapGroup("/chifa/bordereaux").ExigerPermission(Permissions.ChifaBordereaux);

        b.MapGet("", async (long? organismeId, string? etat, string? q, int? page, int? taille, GererBordereaux gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await gerer.ListerAsync(new FiltreBordereaux(organismeId, string.IsNullOrWhiteSpace(etat) ? null : etat.Trim(), q),
                    DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<BordereauDto>(p.Lignes.Select(Dto).ToList(), p.Total, p.Numero, p.Taille));
            }).GererErreursMetier();

        b.MapGet("/compteurs", async (GererBordereaux gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var c = await gerer.CompteursAsync(user.UtilisateurId(), ct);
                return Results.Ok(new CompteursBordereauxDto(c.VentesADeposer, c.VentesEnRetard, c.MontantADeposer, c.BordereauxImpayes, c.MontantImpaye, c.RejetsATraiter));
            }).GererErreursMetier();

        b.MapGet("/a-deposer", async (long? organismeId, long? centrePayeurId, string? q, bool? retard, bool? sansCentre, int? page, int? taille,
                GererBordereaux gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await gerer.VentesADeposerAsync(new FiltreVentesADeposer(organismeId, centrePayeurId, q, retard == true, sansCentre == true),
                    DemandePage.Lire(page, taille),
                    user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<VenteADeposerDto>(p.Lignes.Select(v => new VenteADeposerDto(v.VenteId, v.Numero, v.Date, v.OrganismeId, v.Organisme,
                    v.Canal, v.CentrePayeurId, v.CentrePayeur, v.PatientId, v.Patient, v.FactureChifa, v.PartOrganisme, v.Redeposee, v.EnRetard)).ToList(),
                    p.Total, p.Numero, p.Taille));
            }).GererErreursMetier();

        b.MapGet("/{id:long}", async (long id, GererBordereaux gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var (bo, lignes, versements) = await gerer.FicheAsync(id, user.UtilisateurId(), ct);
                return Results.Ok(new FicheBordereauDto(Dto(bo), lignes.Select(Dto).ToList(),
                    versements.Select(v => new VersementBordereauDto(v.MouvementId, v.Date, v.Compte, v.Reference, v.Montant)).ToList()));
            }).GererErreursMetier();

        b.MapGet("/{id:long}/historique", async (long id, GererBordereaux gerer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await gerer.HistoriqueAsync(id, user.UtilisateurId(), ct))
                    .Select(h => new HistoriqueBordereauDto(h.Date, h.Employe, h.Action, h.DetailsJson)).ToList()))
            .GererErreursMetier();

        b.MapGet("/{id:long}/pdf", async (long id, GererBordereaux gerer, IDocumentsBordereau documents,
                Pharma.Application.Administration.IPharmacie pharmacie, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var (bo, lignes, versements) = await gerer.FicheAsync(id, user.UtilisateurId(), ct);
                var nom = $"bordereau_{bo.Organisme}_{string.Concat(bo.Numero.Where(char.IsLetterOrDigit))}.pdf";
                return Results.File(documents.Bordereau(bo, lignes, versements, (await pharmacie.LireAsync(ct))?.Nom), "application/pdf", nom);
            }).GererErreursMetier().JournaliserExportNominatif("bordereau_chifa");

        b.MapPost("", async (BordereauSaisie s, GererBordereaux gerer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(Dto(await gerer.CreerAsync(s.OrganismeId, s.CentrePayeurId, s.Numero, s.PeriodeDebut, s.PeriodeFin, s.MontantDeclare,
                    user.UtilisateurId(), ct))))
            .GererErreursMetier();

        b.MapPut("/{id:long}", async (long id, BordereauSaisie s, GererBordereaux gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await gerer.ModifierAsync(id, s.Numero, s.PeriodeDebut, s.PeriodeFin, s.MontantDeclare, user.UtilisateurId(), ct);
                return Results.NoContent();
            }).GererErreursMetier();

        b.MapPost("/{id:long}/ventes", async (long id, AjoutVentesBordereauRequete r, GererBordereaux gerer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new IdentifiantDto(await gerer.AjouterVentesAsync(id, r.Ventes,
                    r.Toutes is { } t ? new FiltreVentesADeposer(null, t.CentrePayeurId, t.Recherche, t.RetardSeulement) : null, user.UtilisateurId(), ct))))
            .GererErreursMetier();

        b.MapPost("/{id:long}/factures", async (long id, AjoutFactureBordereauRequete r, GererBordereaux gerer, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new CodeLibelleDto("vente", await gerer.AjouterParFactureAsync(id, r.FactureChifa, user.UtilisateurId(), ct))))
            .GererErreursMetier();

        b.MapDelete("/{id:long}/ventes/{venteId:long}", async (long id, long venteId, GererBordereaux gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await gerer.RetirerVenteAsync(id, venteId, user.UtilisateurId(), ct);
                return Results.NoContent();
            }).GererErreursMetier();

        b.MapPost("/{id:long}/depot", async (long id, DepotBordereauRequete r, GererBordereaux gerer, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await gerer.DeposerAsync(id, r.Date, user.UtilisateurId(), ct);
                return Results.NoContent();
            }).GererErreursMetier();

        b.MapPost("/{id:long}/ventes/{venteId:long}/rejet", async (long id, long venteId, RejetChifaRequete r, GererBordereaux gerer, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                await gerer.RejeterAsync(id, venteId, r.MotifCode, r.Texte, r.Montant, r.Suite, user.UtilisateurId(), ct);
                return Results.NoContent();
            }).GererErreursMetier();

        b.MapPost("/{id:long}/ventes/{venteId:long}/suite", async (long id, long venteId, SuiteRejetRequete r, GererBordereaux gerer, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                await gerer.TraiterRejetAsync(id, venteId, r.Suite, user.UtilisateurId(), ct);
                return Results.NoContent();
            }).GererErreursMetier();
    }

    private static BordereauDto Dto(Bordereau b) => new(b.Id, b.OrganismeId, b.Organisme, b.Canal, b.CentrePayeurId, b.CentrePayeur, b.Numero,
        b.PeriodeDebut, b.PeriodeFin, b.DateDepot, b.Statut, RegleBordereau.Libelle(b.Statut), b.MontantDeclare, b.Ventes, b.Attendu, b.Rejete,
        b.RejetsATraiter, b.Verse, b.Reste, b.Ecart, b.CreeLe, b.CreePar, b.Impaye);

    private static LigneBordereauDto Dto(LigneBordereau l) => new(l.VenteId, l.NumeroVente, l.DateVente, l.PatientId, l.Patient, l.FactureChifa,
        l.PartOrganisme, l.AjouteLe, l.RejeteLe, l.Motif, l.MontantRejete, l.Suite, l.RejeteLe is null ? null : RegleBordereau.LibelleSuite(l.Suite),
        l.SuiteLe, l.SuitePar);

    private static CentrePayeurDto Dto(CentrePayeur c) => new(c.Id, c.OrganismeId, c.OrganismeCode, c.Code, c.Nom, c.Actif);

    private static VenteChifaDto Dto(VenteChifa v) => new(v.Id, v.Numero, v.Date, v.Statut, v.DansBordereau, v.Rattachee, v.PatientId, v.Patient, v.NumAssure,
        v.OrganismeId, v.Organisme, v.Vendeur, v.VendeurId, v.Total, v.PartOrganisme, v.FactureChifa,
        v.Infos.DateSoins, v.Infos.CentrePayeurId, v.CentrePayeur, v.Infos.SaisiPar, v.SaisiPar, v.Infos.MajorationCode, v.Majoration, v.Infos.MajorationMontant,
        v.ExclueLe, v.ExcluePar, v.Exclusion, v.CentreHabituelId, v.Fae, v.MajorationCalculee);

    private static CodeCnasDto Dto(CodeCnas c) => new(c.Code, c.Nom, c.Dosage, c.Conditionnement, c.Forme, c.Dci, c.NumEnregistrement, c.Niveau, c.Pays,
        c.ProduitId, c.Produit, c.StatutDeduit, c.Majorable20, c.Exclu10, c.AValider, c.ValidePar, c.ValideLe, c.Laboratoire, c.LienIncertain, c.Candidats);
}
