using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Offre;
using Pharma.Application.Reseau;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Réseau d'officines, socle (lot RS1, script 178) : localisation de la pharmacie et adhésion aux cercles (groupe du titulaire,
/// réseaux d'entraide, zone), avec leurs restrictions. Droit « reseau.regler » ; pack G (le partage passe par le serveur central).
/// </summary>
internal static class ReseauEndpoints
{
    public static void MapReseau(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/reseau");
        // Pack G recentré (décision du titulaire du 2026-12-11) : réglages, adhésions, exceptions, sortie d'un réseau et communes ouverts sans le
        // pack G ; groupe du titulaire, recherche de disponibilité (zone, cascade, équivalent, lieux), consultations et reprises restent au pack G.

        g.MapGet("/reglages", async (ConsulterReseau c, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(VersDto(await c.ExecuterAsync(user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.ReseauRegler);

        g.MapPut("/reglages", async (ReglagesReseauDto d, ModifierReseau m, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await m.ExecuterAsync(new ReglagesReseau(
                    new LocalisationPharmacie(d.Localisation.WilayaCode, d.Localisation.Commune, d.Localisation.Adresse, d.Localisation.CommuneId),
                    d.Adhesions.Select(a => new AdhesionReseau(a.Cercle, a.Actif, a.Niveau, a.ExclurePsychotropes, a.ExclureSensibles,
                        a.PlafondBoites, a.ReserveBoites, a.RecherchesJour, a.VoirToutStock)).ToList()), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.ReseauRegler);

        // Script central 060 (décision M3) : le titulaire confirme, depuis le poste, que cette officine fait partie du groupe de son compte ;
        // le groupe n'est actif que si chaque officine du groupe a confirmé. L'enregistrement est fait par le serveur central.
        g.MapGet("/groupe/confirmation", async (ConsulterConfirmationGroupe c, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(VersDto(await c.ExecuterAsync(user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.ReseauRegler)
           .ExigerPack(PacksOffre.MultiOfficines);

        g.MapPut("/groupe/confirmation", async (DemandeConfirmationGroupeDto d, ConfirmerGroupe c, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(VersDto(await c.ExecuterAsync(d.Confirme, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.ReseauRegler)
           .ExigerPack(PacksOffre.MultiOfficines);

        // « Mes réseaux » (script central 061) : réseaux de l'officine relus au serveur central, en lecture seule ; l'adhésion se fait au central.
        // Central injoignable ou synchronisation non activée : 200 avec Disponible faux (l'écran n'est jamais bloqué).
        g.MapGet("/mes-reseaux", async (ConsulterMesReseaux c, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(VersDto(await c.ExecuterAsync(user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.ReseauRegler);

        // Exceptions de réglage par réseau (script 192) : le réglage de la catégorie (reglages) reste la valeur par défaut, une exception ne porte que
        // ce qui diffère ; la supprimer revient à la catégorie. Droit « reseau.regler », journal avant et après.
        g.MapGet("/exceptions", async (ConsulterExceptionsReseau c, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await c.ExecuterAsync(user.UtilisateurId(), ct)).Select(VersDto).ToList()))
           .ExigerPermission(Permissions.ReseauRegler);

        g.MapPut("/exceptions", async (ExceptionReseauDto d, EnregistrerExceptionReseau e, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await e.ExecuterAsync(new ExceptionReseau(d.Reseau, d.Actif, d.ExclurePsychotropes, d.ExclureSensibles, d.PlafondBoites, d.ReserveBoites,
                    d.RecherchesJour), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.ReseauRegler);

        g.MapDelete("/exceptions", async (string reseau, RetirerExceptionReseau r, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await r.ExecuterAsync(reseau, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.ReseauRegler);

        // Quitter un réseau (par défaut ou d'entraide) depuis le poste (script central 066) : droit « reseau.regler » ET mot de passe de l'employé
        // ressaisi ; le serveur central applique les règles de ses écrans. Rejoindre reste au central (charte, vote, invitation).
        g.MapPost("/quitter", async (DemandeQuitterReseauDto d, QuitterReseau q, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new ReponseQuitterReseauDto((await q.ExecuterAsync(d.Reseau, d.MotDePasse, user.UtilisateurId(), ct)).Dissous)))
           .ExigerPermission(Permissions.ReseauRegler);

        // Référentiel des communes (script 180) : communes d'une wilaya, pour choisir celle de la pharmacie
        g.MapGet("/communes", async (string? wilaya, ListerCommunes l, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await l.ExecuterAsync(wilaya, user.UtilisateurId(), ct)).Select(c => new CommuneDto(c.Id, c.Nom, c.Daira, c.DairaAConfirmer)).ToList()))
           .ExigerPermission(Permissions.ReseauRegler);

        // Lot RS2 (scripts 179 et central 046) : stock du groupe du titulaire ; qui a consulté mon stock
        g.MapGet("/groupe", async (long produitId, int? quantite, ChercherStockGroupe c, ClaimsPrincipal user, HttpRequest req, CancellationToken ct) =>
            {
                var r = await c.ExecuterAsync(produitId, quantite ?? 1, user.UtilisateurId(), ct, req.Poste());
                return Results.Ok(VersDto(r));
            })
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        // Décision du titulaire du 2026-11-30 : central injoignable, dernière réponse gardée pour ce produit et cette quantité (aucun appel au
        // central, aucune consultation comptée) ; liste vide si aucune
        g.MapGet("/groupe/gardee", async (long produitId, int? quantite, ChercherStockGroupe c, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(await c.ReponseGardeeAsync(produitId, quantite ?? 1, user.UtilisateurId(), ct) is { } r ? new List<StockGroupeDto> { VersDto(r) } : new List<StockGroupeDto>()))
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        // Retour du service (2026-11-30) : recherches de CE poste et de CET employé refusées pour indisponibilité, prêtes à relancer (signal
        // « reseau_dispo » du flux des postes) ; « fermer » : relancée ou écartée par le vendeur. Jamais de recherche relancée d'elle-même.
        g.MapGet("/reprises", (DemandesReseauEnAttente d, ClaimsPrincipal user, HttpRequest req) =>
                Results.Ok(req.Poste() is { Length: > 0 } poste
                    ? d.Pretes(poste, user.UtilisateurId()).Select(x => new RepriseReseauDto(x.Id, x.ProduitId, x.Produit, x.Quantite, x.Recherche, x.Reseau,
                        new DateTimeOffset(DateTime.SpecifyKind(x.LeUtc, DateTimeKind.Utc)))).ToList()
                    : []))
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        g.MapPost("/reprises/{id:guid}/fermer", (Guid id, DemandesReseauEnAttente d, ClaimsPrincipal user, HttpRequest req) =>
                req.Poste() is { Length: > 0 } poste && d.Fermer(id, poste, user.UtilisateurId()) ? Results.NoContent() : Results.NotFound())
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        // Lot RS4 (script central 062), DÉSACTIVÉ par l'interrupteur « RS4 activé » de l'éditeur (central) jusqu'à la levée des conditions R1 à R5 :
        // état (le poste n'affiche rien de RS4 tant qu'il est faux) et recherche oui/non dans un réseau par défaut ou d'entraide de l'officine.
        g.MapGet("/zone/etat", async (ConsulterEtatZone c, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await c.ExecuterAsync(user.UtilisateurId(), ct);
                var b = r.Blocage;
                return Results.Ok(new EtatZonePosteDto(r.Indisponible is null, r.Indisponible, r.Actif,
                    r.Reseaux.Select(x => new ReseauRechercheDto(x.Reseau, x.Libelle, x.Pret)).ToList(), r.Membre, b?.Code, b?.Message));
            })
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        g.MapGet("/zone", async (long produitId, string? reseau, int? quantite, ChercherZone c, ClaimsPrincipal user, HttpRequest req, CancellationToken ct) =>
            {
                var r = await c.ExecuterAsync(produitId, reseau, quantite ?? 1, user.UtilisateurId(), ct, req.Poste());
                return Results.Ok(new ZoneReseauDto(r.Produit, r.Quantite, r.Reseau, r.Officines.Select(o => new OfficineZoneDto(o.Nom, o.Telephone, o.Adresse,
                    o.WilayaCode, o.Commune, o.Zone, o.DistanceKm,
                    o.MajLeUtc is { } m ? new DateTimeOffset(DateTime.SpecifyKind(m, DateTimeKind.Utc)) : null, o.Resultat)).ToList(),
                    DateTime.SpecifyKind(r.ReponduLeUtc, DateTimeKind.Utc)));
            })
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        // « Go cascade » (script central 067) : recherche en cascade dans tous les réseaux (groupe, réseaux privés, commune, daïra, wilaya, région,
        // national ; une officine interrogée une seule fois), lieu préféré du patient facultatif, « Élargir » par la recherche précédente
        g.MapGet("/cascade", async (long produitId, int? quantite, string? lieuType, string? lieu, Guid? precedente, ChercherCascade c, ClaimsPrincipal user,
                HttpRequest req, CancellationToken ct) =>
            {
                var r = await c.ExecuterAsync(produitId, quantite ?? 1, lieuType, lieu, precedente, user.UtilisateurId(), ct, req.Poste());
                return Results.Ok(new CascadeReseauDto(r.Produit, r.Quantite, r.RechercheId, r.Lieu?.Type, r.Lieu?.Id,
                    r.Officines.Select(o => new OfficineCascadeDto(o.Niveau, o.Reseau, o.Libelle ?? ChercherCascade.LibelleNiveau(o.Niveau), o.Nom, o.Telephone,
                        o.Adresse, o.WilayaCode, o.Commune, o.DistanceKm, o.Resultat, o.Quantite, o.PeremptionProche,
                        o.MajLeUtc is { } m ? new DateTimeOffset(DateTime.SpecifyKind(m, DateTimeKind.Utc)) : null)).ToList(),
                    r.Sautes.Select(s => new NiveauSautePosteDto(s.Niveau, s.Libelle ?? ChercherCascade.LibelleNiveau(s.Niveau), ChercherCascade.RaisonSaut(s.Raison))).ToList(),
                    DateTime.SpecifyKind(r.ReponduLeUtc, DateTimeKind.Utc)));
            })
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        // Script 202 : « Disponible ailleurs » sur un produit en rupture dont un équivalent (même DCI, dosage et forme) est en stock vendable :
        // vérification légère au clic, puis raison (liste réglable) et droit « caisse.chercher_malgre_equivalent » ou code d'un responsable.
        // Les recherches (groupe, réseau, cascade) refusent ce produit tant que la raison n'est pas donnée (GardeEquivalentAilleurs).
        g.MapGet("/equivalent", async (long produitId, VerifierEquivalentAilleurs v, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await v.ExecuterAsync(produitId, user.UtilisateurId(), ct);
                return Results.Ok(new EquivalentAilleursDto(r.Equivalent is { } e ? new EquivalentEnStockDto(e.ProduitId, e.NomCommercial, e.Dosage, e.Forme, e.Stock) : null,
                    r.Justifiee, r.DroitPoursuivre));
            })
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        g.MapPost("/equivalent/justification", async (JustificationAilleursRequete d, JustifierRechercheAilleurs j, ClaimsPrincipal user, HttpRequest req,
                CancellationToken ct) =>
            {
                var r = await j.ExecuterAsync(d.ProduitId, d.MotifCode, d.MotifTexte, user.UtilisateurId(), req.Poste(), ct);
                return Results.Ok(new JustificationAilleursDto(r.Requise, r.AutoriseePar));
            })
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        g.MapGet("/lieux", async (string? texte, RechercherLieux l, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await l.ExecuterAsync(texte, user.UtilisateurId(), ct)).Select(x => new LieuReferentielDto(x.Type, x.Id, x.Libelle, x.Detail, x.ParentType, x.ParentId, x.ParentLibelle)).ToList()))
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        g.MapGet("/consultations", async (int? page, int? taille, ConsulterConsultationsReseau c, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await c.ExecuterAsync(Pharma.Application.Commun.DemandePage.Lire(page, Math.Clamp(taille ?? 20, 10, 100)), user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<ConsultationReseauDto>(p.Lignes.Select(l => new ConsultationReseauDto(
                    new DateTimeOffset(DateTime.SpecifyKind(l.LeUtc, DateTimeKind.Utc)), l.Officine, l.Cercle, l.Cle, l.QuantiteDemandee, l.Resultat)).ToList(),
                    p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        // « Go stock réseau » (scripts 239 et central 130) : liste du stock d'une officine du groupe du titulaire qui l'a ouverte (réglage
        // « Les officines du groupe peuvent voir tout mon stock ») ; jamais hors groupe. Filtre et pagination faits par le serveur central,
        // chaque page vue notée et montrée à l'officine consultée.
        g.MapGet("/groupe/stock/officines", async (ListerOfficinesStockGroupe l, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await l.ExecuterAsync(user.UtilisateurId(), ct)).Select(o => new OfficineStockGroupeDto(o.Officine, o.Nom, o.WilayaCode, o.Commune,
                    o.MajLeUtc is { } m ? new DateTimeOffset(DateTime.SpecifyKind(m, DateTimeKind.Utc)) : null)).ToList()))
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        g.MapGet("/groupe/stock", async (Guid officine, string? filtre, int? page, int? taille, ConsulterListeStockGroupe c, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                var p = await c.ExecuterAsync(officine, filtre, page, taille, user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<LigneStockGroupeDto>(p.Lignes.Select(l => new LigneStockGroupeDto(l.Nom, l.Dosage, l.Forme, l.Quantite,
                    l.PeremptionProche, l.MajLeUtc is { } m ? new DateTimeOffset(DateTime.SpecifyKind(m, DateTimeKind.Utc)) : null)).ToList(),
                    p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);

        g.MapGet("/groupe/stock/vues", async (int? page, int? taille, ConsulterVuesStockGroupe c, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var p = await c.ExecuterAsync(Pharma.Application.Commun.DemandePage.Lire(page, Math.Clamp(taille ?? 20, 10, 100)), user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<VueStockGroupeDto>(p.Lignes.Select(l => new VueStockGroupeDto(
                    new DateTimeOffset(DateTime.SpecifyKind(l.LeUtc, DateTimeKind.Utc)), l.Officine, l.Page, l.Filtre)).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.ReseauConsulter)
           .ExigerPack(PacksOffre.MultiOfficines);
    }

    private static MesReseauxDto VersDto(ResultatMesReseaux r)
    {
        var e = r.Etat;
        DateTimeOffset? le = r.ReponduLeUtc is { } l ? new DateTimeOffset(DateTime.SpecifyKind(l, DateTimeKind.Utc)) : null;
        if (e is null) return new MesReseauxDto(false, r.Indisponible, le, false, null, null, false, false, false, 0, 0, 0, 0, [], [], []);
        return new MesReseauxDto(true, null, le, r.DeLaMemoire, e.CharteVersion, e.CharteSigneeVersion, e.CharteSignee, e.GroupeConfirme, e.GroupeActif,
            e.AutresOfficines, e.AutresConfirmees, e.DemandesEnAttente, e.VotesEnAttente,
            e.Defaut.Select(d => new ReseauDefautPosteDto(d.Niveau, d.Libelle)).ToList(),
            e.Entraide.Select(x => new ReseauEntraidePosteDto(x.Intitule, x.Prive, x.Membres, x.DemandesEnAttente, x.VotesEnAttente)).ToList(),
            e.Reseaux.Select(x => new ReseauPosteDto(x.Reseau, x.Genre, x.Niveau, x.Libelle, x.Prive, x.Rejoint, x.Membres, x.DemandesEnAttente,
                x.VotesEnAttente, x.Indisponible)).ToList());
    }

    private static StockGroupeDto VersDto(ResultatStockGroupe r) => new(r.Produit, r.Quantite, r.Officines.Select(o => new DisponibiliteReseauDto(o.Officine,
        o.Nom, o.Telephone, o.WilayaCode, o.Commune, o.Resultat, o.Quantite, o.PeremptionProche,
        o.MajLeUtc is { } m ? new DateTimeOffset(DateTime.SpecifyKind(m, DateTimeKind.Utc)) : null)).ToList(),
        DateTime.SpecifyKind(r.ReponduLeUtc, DateTimeKind.Utc), r.DeLaMemoire);

    private static ExceptionReseauDto VersDto(ExceptionReseau e) => new(e.Reseau, e.Actif, e.ExclurePsychotropes, e.ExclureSensibles, e.PlafondBoites,
        e.ReserveBoites, e.RecherchesJour);

    private static ConfirmationGroupeDto VersDto(EtatConfirmationGroupe e) => new(e.Confirme,
        e.ConfirmeLeUtc is { } l ? new DateTimeOffset(DateTime.SpecifyKind(l, DateTimeKind.Utc)) : null, e.AutresOfficines, e.AutresConfirmees, e.GroupeActif);

    private static ReglagesReseauDto VersDto(ReglagesReseau r) => new(
        new LocalisationPharmacieDto(r.Localisation.WilayaCode, r.Localisation.Commune, r.Localisation.Adresse, r.Localisation.CommuneId),
        r.Adhesions.Select(a => new AdhesionReseauDto(a.Cercle, a.Actif, a.Niveau, a.ExclurePsychotropes, a.ExclureSensibles,
            a.PlafondBoites, a.ReserveBoites, a.RecherchesJour, a.VoirToutStock)).ToList());
}
