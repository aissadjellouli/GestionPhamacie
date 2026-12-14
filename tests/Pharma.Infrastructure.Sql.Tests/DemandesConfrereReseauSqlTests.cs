using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Infrastructure.Lecture;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Lot 2c (script 225) sur une vraie base : demande « réseau » à transmettre (lignes avec rang, nom de l'employé), marquée envoyée ; état au
/// central appliqué seulement s'il est plus récent ; demande reçue insérée une fois puis mise à jour, reliée à la fiche du confrère ; curseur
/// avancé ; réponse enregistrée ; une officine du groupe reliée à une seule fiche ; demande close avant l'envoi abandonnée sans appel.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class DemandesConfrereReseauSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private static JournalDansTransaction J(string action) => new(action, "demande_confrere_recue", null, new Dictionary<string, object?>(), null);

    private async Task<(long Utilisateur, long Confrere, Guid Officine)> ConfrereReseauAsync()
    {
        var u = await copie.Donnees.UtilisateurAsync("Amina Benali");
        var officine = Guid.NewGuid();
        var c = await copie.Donnees.InsererAsync("INSERT INTO confrere (nom, officine_reseau, cree_par) VALUES (@n, @o, @u) RETURNING id",
            ("n", "Pharmacie du Groupe " + Donnees.Suivant()), ("o", officine), ("u", u));
        return (u, c, officine);
    }

    private async Task<long> DemandeAsync(long utilisateur, long confrere, string canal = "reseau", string? etat = "a_envoyer", string statut = "ouverte")
    {
        var p = await copie.Donnees.ProduitAsync();
        var id = await copie.Donnees.InsererAsync("""
            INSERT INTO demande_confrere (vente_libelle, confrere_id, patient_attend, expire_le, utilisateur_id, canal, central_etat)
            VALUES ('Vente essai', @c, true, now() + interval '1 day', @u, @canal, @etat) RETURNING id
            """, ("c", confrere), ("u", utilisateur), ("canal", canal), ("etat", etat));
        await copie.Donnees.ExecuterAsync("INSERT INTO demande_confrere_ligne (demande_id, produit_id, quantite) VALUES (@d, @p, 2)", ("d", id), ("p", p));
        if (statut != "ouverte")
            await copie.Donnees.ExecuterAsync("UPDATE demande_confrere SET statut = @s, raison_annulation = 'Patient parti', cloturee_le = now() WHERE id = @d",
                ("s", statut), ("d", id));
        return id;
    }

    [FactSql]
    public async Task Demande_reseau_transmise_puis_etat_du_central_applique_s_il_est_plus_recent()
    {
        var sql = new DemandesConfrereReseauSql(copie.Source);
        var (u, c, officine) = await ConfrereReseauAsync();
        var id = await DemandeAsync(u, c);
        var locale = await DemandeAsync(u, c, canal: "local", etat: null);

        var a = (await sql.AEnvoyerAsync(500)).Single(x => x.Id == id);
        Assert.DoesNotContain(await sql.AEnvoyerAsync(500), x => x.Id == locale);
        Assert.Equal(officine, a.Destinataire);
        Assert.Equal("Amina Benali", a.Employe);
        Assert.Equal(1, Assert.Single(a.Lignes).Rang);
        Assert.Equal(2, a.Lignes[0].Quantite);

        var central = Guid.NewGuid();
        await sql.MarquerEnvoyeeAsync(id, central);
        Assert.DoesNotContain(await sql.AEnvoyerAsync(500), x => x.Id == id);

        var t = DateTime.UtcNow;
        DemandeCentraleConfrere Vue(string etat, DateTime maj) => new("envoyee", central, "DEM-2026-00001", officine, "Groupe", null, null, "Amina", true,
            a.Lignes, etat, null, etat == "acceptee" ? [new QuantiteAccordee(1, 1)] : null, null, t.AddDays(1), t, maj);
        Assert.Equal(1, (await sql.AppliquerAsync([Vue("acceptee", t)], t)).Changees);
        Assert.Equal(0, (await sql.AppliquerAsync([Vue("refusee", t.AddMinutes(-1))], t)).Changees);   // plus ancien : ignoré
        var d = await new DemandesConfrereSql(copie.Source).LireAsync(id);
        Assert.Equal("reseau", d!.Canal);
        Assert.Equal("acceptee", d.CentralEtat);
        Assert.Equal(1, Assert.Single(d.CentralReponse!).Quantite);
    }

    [FactSql]
    public async Task Refus_de_transmission_garde_la_demande_ouverte_avec_la_raison()
    {
        var sql = new DemandesConfrereReseauSql(copie.Source);
        var (u, c, _) = await ConfrereReseauAsync();
        var id = await DemandeAsync(u, c);
        await sql.MarquerNonTransmiseAsync(id, "Cette officine ne fait plus partie de votre groupe : appelez le confrère.");
        var d = await new DemandesConfrereSql(copie.Source).LireAsync(id);
        Assert.Equal("ouverte", d!.Statut);
        Assert.Equal("refusee", d.CentralEtat);
        Assert.StartsWith("Cette officine", d.CentralRaison);
    }

    [FactSql]
    public async Task Demande_close_avant_l_envoi_abandonnee_et_annulation_a_transmettre_reperee()
    {
        var sql = new DemandesConfrereReseauSql(copie.Source);
        var (u, c, _) = await ConfrereReseauAsync();
        var jamaisEnvoyee = await DemandeAsync(u, c, statut: "annulee");
        Assert.True(await sql.AbandonnerNonTransmisesAsync() >= 1);
        Assert.Equal("annulee", await copie.Donnees.LireAsync<string>("SELECT central_etat FROM demande_confrere WHERE id = @d", ("d", jamaisEnvoyee)));

        var envoyee = await DemandeAsync(u, c);
        var central = Guid.NewGuid();
        await sql.MarquerEnvoyeeAsync(envoyee, central);
        await copie.Donnees.ExecuterAsync("UPDATE demande_confrere SET statut = 'annulee', raison_annulation = 'Patient parti', cloturee_le = now() WHERE id = @d", ("d", envoyee));
        var annuler = (await sql.AAnnulerAsync(500)).Single(x => x.Id == envoyee);
        Assert.Equal(central, annuler.CentralId);
        Assert.Equal("Patient parti", annuler.Raison);
        // Demande close : l'état au central change encore (protection redéfinie par le 225)
        await sql.MarquerEtatAsync(envoyee, RegleDemandesReseau.Annulee);
        Assert.DoesNotContain(await sql.AAnnulerAsync(500), x => x.Id == envoyee);
    }

    [FactSql]
    public async Task Demande_recue_inseree_une_fois_reliee_a_la_fiche_puis_repondue()
    {
        var sql = new DemandesConfrereReseauSql(copie.Source);
        var (u, c, officine) = await ConfrereReseauAsync();
        var central = Guid.NewGuid();
        var t = DateTime.UtcNow;
        DemandeCentraleConfrere Vue(DateTime maj) => new("recue", central, "DEM-2026-00042", officine, "Pharmacie du Groupe", "021", "16", "Karim", false,
            [new(1, "Doliprane 1 g", "09/01A/001", null, 3)], "envoyee", null, null, null, t.AddDays(1), t, maj);

        Assert.Equal(new BilanFileConfreres(1, 0), await sql.AppliquerAsync([Vue(t)], t));
        Assert.Equal(new BilanFileConfreres(0, 0), await sql.AppliquerAsync([Vue(t)], t));        // relue (chevauchement) : rien
        Assert.Equal(new BilanFileConfreres(0, 1), await sql.AppliquerAsync([Vue(t.AddSeconds(1))], t.AddSeconds(1)));
        Assert.True(Math.Abs(((await sql.CurseurAsync())!.Value - t.AddSeconds(1)).TotalMilliseconds) < 1, "curseur avancé");

        var page = await sql.RecuesAsync("a_traiter", new DemandePage(1, 500));
        var r = page.Lignes.Single(x => x.CentralId == central);
        Assert.Equal(c, r.ConfrereId);
        Assert.Equal("Karim", r.Employe);
        Assert.StartsWith("16 · ", r.OfficineWilaya);   // code de wilaya avec son nom
        Assert.True(await sql.RecuesATraiterAsync() >= 1);

        await sql.EnregistrerReponseAsync(r.Id, "acceptee", null, [new QuantiteAccordee(1, 2)], u, J("demande_recue_acceptee"));
        var apres = await sql.RecueAsync(r.Id);
        Assert.Equal("acceptee", apres!.Etat);
        Assert.Equal("Amina Benali", apres.ReponduePar);
        Assert.Equal(2, Assert.Single(apres.Reponse!).Quantite);
    }

    // Lot 2c-4 : remise d'une demande acceptée par un échange donné
    [FactSql]
    public async Task Remise_reliee_dans_la_transaction_de_l_echange_annoncee_puis_jamais_effacee_par_la_file()
    {
        var sql = new DemandesConfrereReseauSql(copie.Source);
        var echanges = new EchangesOfficinesSql(copie.Source);
        var (u, c, officine) = await ConfrereReseauAsync();
        var produit = await copie.Donnees.ProduitAsync();
        var nom = await copie.Donnees.LireAsync<string>("SELECT nom_commercial FROM produit WHERE id = @p", ("p", produit));
        var lot = await copie.Donnees.LotAsync(produit, 10, new DateOnly(2030, 6, 30));
        var numeroLot = await copie.Donnees.LireAsync<string>("SELECT numero_lot FROM lot WHERE id = @l", ("l", lot));
        var central = Guid.NewGuid();
        var t = DateTime.UtcNow;
        IReadOnlyList<LigneDemandeReseau> lignes = [new(1, nom.ToUpperInvariant(), null, null, 3), new(2, "Produit inconnu ici " + Guid.NewGuid(), null, null, 1)];
        DemandeCentraleConfrere Vue(string etat, DateTime maj, IReadOnlyList<LotRemis>? remise = null) => new("recue", central, "DEM-2026-00077", officine,
            "Pharmacie du Groupe", null, null, "Karim", true, lignes, etat, null, [new QuantiteAccordee(1, 3), new QuantiteAccordee(2, 0)], remise,
            t.AddDays(1), t, maj);
        await sql.AppliquerAsync([Vue("envoyee", t)], t);
        var r = (await sql.RecuesAsync(null, new DemandePage(1, 500))).Lignes.Single(x => x.CentralId == central);
        await sql.EnregistrerReponseAsync(r.Id, "acceptee", null, [new QuantiteAccordee(1, 3), new QuantiteAccordee(2, 0)], u, J("demande_recue_acceptee"));

        // Produit reconnu par son nom (casse ignorée) ; produit inconnu : absent
        var produits = await sql.ProduitsLocauxAsync(lignes);
        Assert.Equal(produit, produits[1]);
        Assert.False(produits.ContainsKey(2));

        LotRemis[] lots = [new(1, numeroLot, new DateOnly(2030, 6, 30), 3)];
        EchangeAEcrire Echange() => new(c, "Pharmacie du Groupe", "donne", "public", null, false,
            [new LigneEchangeAEcrire(lot, produit, nom, numeroLot, new DateOnly(2030, 6, 30), 3, 100m, 60m)], u, null,
            new RemiseDemandeRecue(r.Id, r.Numero, lots));
        var ecrit = await echanges.EcrireEchangeAsync(Echange(), e => new JournalDansTransaction("echange_donne", "echange_officine", e.Id, null, null));
        Assert.Equal(7, await copie.Donnees.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)));
        var servie = await sql.RecueAsync(r.Id);
        Assert.Equal(ecrit.Id, servie!.EchangeId);
        Assert.Equal(lots, servie.Remise);

        // Une seconde remise de la même demande est refusée, rien n'est écrit (stock inchangé)
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            echanges.EcrireEchangeAsync(Echange(), e => new JournalDansTransaction("echange_donne", "echange_officine", e.Id, null, null)));
        Assert.Equal(7, await copie.Donnees.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)));

        // La file du central (encore « acceptée », sans remise) n'efface pas les lots gardés pour l'annonce
        await sql.AppliquerAsync([Vue("acceptee", t.AddSeconds(1))], t.AddSeconds(1));
        var aRemettre = (await sql.ARemettreAsync(500)).Single(x => x.Id == r.Id);
        Assert.Equal(lots, aRemettre.Lots);
        await sql.MarquerRemiseAsync(r.Id);
        Assert.DoesNotContain(await sql.ARemettreAsync(500), x => x.Id == r.Id);
        Assert.Equal("remise", (await sql.RecueAsync(r.Id))!.Etat);
    }

    // Historique du 2026-12-09 : totaux, solde après chaque ligne (même calcul que echange_solde), balance par produit
    [FactSql]
    public async Task Historique_du_confrere_solde_apres_chaque_ligne_totaux_et_balance_par_produit()
    {
        var echanges = new EchangesOfficinesSql(copie.Source);
        var (u, c, _) = await ConfrereReseauAsync();
        var produit = await copie.Donnees.ProduitAsync();
        var lot = await copie.Donnees.LotAsync(produit, 20, new DateOnly(2030, 6, 30));
        var numeroLot = await copie.Donnees.LireAsync<string>("SELECT numero_lot FROM lot WHERE id = @l", ("l", lot));
        EchangeAEcrire Don(int q) => new(c, "Confrère", "donne", "libre", null, false,
            [new LigneEchangeAEcrire(lot, produit, "P", numeroLot, new DateOnly(2030, 6, 30), q, 100m, 60m)], u);
        JournalDansTransaction J2(EchangeEcrit e) => new("echange_donne", "echange_officine", e.Id, null, null);
        await echanges.EcrireEchangeAsync(Don(3), J2);   // +300
        await echanges.EcrireEchangeAsync(Don(2), J2);   // +200
        await copie.Donnees.ExecuterAsync("INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id) VALUES (@c, 'recu', 'cheque', 150, @u)",
            ("c", c), ("u", u));   // −150

        var jour = DateOnly.FromDateTime(DateTime.Now);
        var h = (await echanges.HistoriqueAsync(c, jour.AddDays(-1), jour, new DemandePage(1, 50)))!;
        Assert.Equal(0, h.SoldeDebut);
        Assert.Equal(350m, h.SoldeFin);
        Assert.Equal([350m, 500m, 300m], h.Mouvements.Lignes.Select(m => m.SoldeApres));   // plus récentes d'abord
        Assert.Equal(["argent_recu", "donne", "donne"], h.Mouvements.Lignes.Select(m => m.Nature));
        Assert.Equal(("", "cheque"), (h.Mouvements.Lignes[0].Reference, h.Mouvements.Lignes[0].Detail));
        Assert.Equal(2, h.Mouvements.Lignes[1].Boites);

        var t = await echanges.TotauxEchangesAsync(new FiltreEchanges(c));
        Assert.Equal((2, 5, 500m, 0, 0m), (t.Nombre, t.BoitesDonnees, t.ValeurDonnee, t.BoitesRecues, t.ValeurRecue));

        var bp = await echanges.BalanceParProduitAsync(c, jour.AddDays(-1), jour, null, new DemandePage(1, 50));
        var ligne = Assert.Single(bp.Lignes.Lignes);
        Assert.Equal((produit, 5, 500m), (ligne.ProduitId, ligne.BoitesDonnees, ligne.ValeurDonnee));
        Assert.Null(await echanges.HistoriqueAsync(-1, jour, jour, new DemandePage(1, 50)));
    }

    [FactSql]
    public async Task Une_officine_du_groupe_n_est_reliee_qu_a_une_fiche()
    {
        var sql = new DemandesConfrereReseauSql(copie.Source);
        var (u, c, officine) = await ConfrereReseauAsync();
        var autre = await copie.Donnees.InsererAsync("INSERT INTO confrere (nom, cree_par) VALUES (@n, @u) RETURNING id", ("n", "Pharmacie hors Tracodex " + Donnees.Suivant()), ("u", u));
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => sql.RelierAsync(autre, officine, u, J("confrere_relie_reseau")));
        Assert.Contains("déjà reliée", e.Message);
        await sql.RelierAsync(c, null, u, J("confrere_relie_reseau"));
        await sql.RelierAsync(autre, officine, u, J("confrere_relie_reseau"));
        Assert.Equal(officine, await copie.Donnees.LireAsync<Guid>("SELECT officine_reseau FROM confrere WHERE id = @c", ("c", autre)));
    }

    [FactSql]
    public async Task Demande_creee_a_la_caisse_part_par_le_central_seulement_pour_une_fiche_reliee()
    {
        var (u, c, _) = await ConfrereReseauAsync();
        var horsTracodex = await copie.Donnees.InsererAsync("INSERT INTO confrere (nom, cree_par) VALUES (@n, @u) RETURNING id", ("n", "Pharmacie voisine " + Donnees.Suivant()), ("u", u));
        var p = await copie.Donnees.ProduitAsync();
        var attente = new Pharma.Infrastructure.Caisse.VentesEnAttenteSql(copie.Source);
        async Task<(string Canal, string Etat)> CreerAsync(long confrere)
        {
            var motif = new Pharma.Application.Caisse.MotifAttente(RegleDemandesConfrere.MotifCode, null, [new(p, "Produit essai", 1)], new DemandeAConfrere(confrere, true));
            var panier = await attente.EnregistrerAsync("poste-" + Donnees.Suivant(), u, "Vente essai", 1, 10m, "{}", motif);
            return (await copie.Donnees.LireAsync<string>("SELECT canal FROM demande_confrere WHERE panier_attente_id = @p", ("p", panier)),
                await copie.Donnees.LireAsync<string>("SELECT coalesce(central_etat, '(aucun)') FROM demande_confrere WHERE panier_attente_id = @p", ("p", panier)));
        }
        Assert.Equal(("reseau", "a_envoyer"), await CreerAsync(c));
        Assert.Equal(("local", "(aucun)"), await CreerAsync(horsTracodex));   // pharmacie hors Tracodex : circuit local
    }

    [Fact]
    public async Task Demande_servie_par_le_confrere_marquee_dans_la_liste_et_comptee_pour_la_barre()
    {
        var (u, c, _) = await ConfrereReseauAsync();
        var p = await copie.Donnees.ProduitAsync();
        var attente = new Pharma.Infrastructure.Caisse.VentesEnAttenteSql(copie.Source);
        var demandes = new DemandesConfrereSql(copie.Source);
        var motif = new Pharma.Application.Caisse.MotifAttente(RegleDemandesConfrere.MotifCode, null, [new(p, "Produit essai", 1)], new DemandeAConfrere(c, true));
        var panier = await attente.EnregistrerAsync("poste-" + Donnees.Suivant(), u, "Vente essai", 1, 10m, "{}", motif);
        var avant = await demandes.ServiesAsync();
        Assert.False((await attente.ListerToutesAsync()).Single(v => v.Id == panier).Demande!.Servie);

        // 2c-4 : le confrère a remis par le central ; la relève a appliqué l'état « remise »
        await copie.Donnees.ExecuterAsync("UPDATE demande_confrere SET central_etat = 'remise' WHERE panier_attente_id = @p", ("p", panier));
        Assert.True((await attente.ListerToutesAsync()).Single(v => v.Id == panier).Demande!.Servie);
        Assert.Equal(avant + 1, await demandes.ServiesAsync());

        // Annulée (ou reçue) : plus servie à recevoir
        await copie.Donnees.ExecuterAsync("UPDATE demande_confrere SET statut = 'annulee', raison_annulation = 'essai', cloturee_le = now() WHERE panier_attente_id = @p", ("p", panier));
        Assert.Equal(avant, await demandes.ServiesAsync());
    }

    // ---- H2-1 (script 235, central 121) : mise en relation d'une fiche avec une officine légère ----

    [FactSql]
    public async Task Relation_legere_demandee_acceptee_a_la_releve_puis_retiree()
    {
        var sql = new DemandesConfrereReseauSql(copie.Source);
        var echanges = new EchangesOfficinesSql(copie.Source);
        var u = await copie.Donnees.UtilisateurAsync("Amina Benali");
        var nom = "Pharmacie Légère " + Donnees.Suivant();
        var c = await copie.Donnees.InsererAsync("INSERT INTO confrere (nom, cree_par) VALUES (@n, @u) RETURNING id", ("n", nom), ("u", u));
        var relation = Guid.NewGuid();
        var legere = Guid.NewGuid();

        await sql.EnregistrerRelationAsync(c, relation, u, new JournalDansTransaction("confrere_relation_legere_demandee", "confrere", c,
            new Dictionary<string, object?> { ["agrement"] = "AG-1" }, null));
        var f = await echanges.ConfrereAsync(c);
        Assert.Equal(("demandee", false, relation), (f!.RelationEtat, f.OfficineLegere, f.RelationLegere));
        Assert.True(await sql.RelationsASuivreAsync());
        // Une fiche en attente ne reçoit pas une seconde demande
        await Assert.ThrowsAsync<RegleMetierException>(() => sql.EnregistrerRelationAsync(c, Guid.NewGuid(), u,
            new JournalDansTransaction("confrere_relation_legere_demandee", "confrere", c, new Dictionary<string, object?>(), null)));

        // Relève : « demandee » ne s'applique jamais ; acceptée : fiche reliée à la légère, journal sans utilisateur
        var t = DateTime.UtcNow;
        Assert.Equal(0, await sql.AppliquerRelationsAsync([new(relation, "demandee", null, null, null, null, null, null, t)]));
        Assert.Equal(1, await sql.AppliquerRelationsAsync([new(relation, "acceptee", legere, nom, null, "31", null, null, t)]));
        Assert.Equal(0, await sql.AppliquerRelationsAsync([new(relation, "acceptee", legere, nom, null, "31", null, null, t)]));   // idempotente
        f = await echanges.ConfrereAsync(c);
        Assert.Equal(("acceptee", true, (Guid?)legere), (f!.RelationEtat, f.OfficineLegere, f.OfficineReseau));
        Assert.Equal(1L, await copie.Donnees.LireAsync<long>(
            "SELECT count(*) FROM journal_audit WHERE action = 'confrere_relation_legere_acceptee' AND enregistrement_id = @c AND utilisateur_id IS NULL", ("c", c)));
        // La liste paginée relit les colonnes de la fiche (total après les 18 colonnes)
        var page = await echanges.ConfreresAsync(nom, false, new DemandePage(1, 15));
        Assert.True(Assert.Single(page.Lignes).OfficineLegere);
        Assert.Equal(1, page.Total);

        // Retrait depuis la fiche : déliée, état « retiree » ; une relève en retard ne la rouvre pas
        await sql.RetirerRelationAsync(c, u, new JournalDansTransaction("confrere_relation_legere_retiree", "confrere", c, new Dictionary<string, object?>(), null));
        Assert.Equal(0, await sql.AppliquerRelationsAsync([new(relation, "acceptee", legere, nom, null, "31", null, null, t)]));
        f = await echanges.ConfrereAsync(c);
        Assert.Equal(("retiree", false, (Guid?)null), (f!.RelationEtat, f.OfficineLegere, f.OfficineReseau));
        Assert.False(f.RelationOuverte);
    }

    [FactSql]
    public async Task Relation_legere_refusee_ou_retiree_par_la_legere_delie_la_fiche()
    {
        var sql = new DemandesConfrereReseauSql(copie.Source);
        var echanges = new EchangesOfficinesSql(copie.Source);
        var u = await copie.Donnees.UtilisateurAsync("Amina Benali");
        var (c1, c2) = (await copie.Donnees.InsererAsync("INSERT INTO confrere (nom, cree_par) VALUES (@n, @u) RETURNING id", ("n", "Légère A " + Donnees.Suivant()), ("u", u)),
            await copie.Donnees.InsererAsync("INSERT INTO confrere (nom, cree_par) VALUES (@n, @u) RETURNING id", ("n", "Légère B " + Donnees.Suivant()), ("u", u)));
        var (r1, r2, legere) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var j = new JournalDansTransaction("confrere_relation_legere_demandee", "confrere", null, new Dictionary<string, object?>(), null);
        await sql.EnregistrerRelationAsync(c1, r1, u, j);
        await sql.EnregistrerRelationAsync(c2, r2, u, j);
        var t = DateTime.UtcNow;
        Assert.Equal(2, await sql.AppliquerRelationsAsync([new(r1, "refusee", null, null, null, null, null, null, t),
            new(r2, "acceptee", legere, "L", null, null, null, null, t)]));
        Assert.Equal("refusee", (await echanges.ConfrereAsync(c1))!.RelationEtat);
        Assert.Equal(1, await sql.AppliquerRelationsAsync([new(r2, "retiree", null, null, null, null, null, "legere", t.AddMinutes(1))]));
        var f = await echanges.ConfrereAsync(c2);
        Assert.Equal(("retiree", false, (Guid?)null), (f!.RelationEtat, f.OfficineLegere, f.OfficineReseau));
        // Nouvelle demande permise après une relation close
        await sql.EnregistrerRelationAsync(c1, Guid.NewGuid(), u, j);
        Assert.Equal("demandee", (await echanges.ConfrereAsync(c1))!.RelationEtat);
    }

    [FactSql]
    public async Task Relation_reprise_de_la_version_legere_retiree_fiche_deliee_et_journalisee()
    {
        // Script central 131 : l'ancienne légère retire une relation reprise ; la fiche (reliée par la reprise) est déliée
        var sql = new DemandesConfrereReseauSql(copie.Source);
        var echanges = new EchangesOfficinesSql(copie.Source);
        var (u, c, officine) = await ConfrereReseauAsync();
        await sql.RetirerRelationPasseeAsync(c, officine, u, new JournalDansTransaction("confrere_relation_passee_retiree", "confrere", c,
            new Dictionary<string, object?> { ["confrere"] = "essai" }, null));
        Assert.Null((await echanges.ConfrereAsync(c))!.OfficineReseau);
        await using var cmd = copie.Verif.CreateCommand(
            "SELECT count(*) FROM journal_audit WHERE action = 'confrere_relation_passee_retiree' AND enregistrement_id = $1 AND utilisateur_id = $2");
        cmd.Parameters.AddWithValue(c);
        cmd.Parameters.AddWithValue(u);
        Assert.Equal(1L, (long)(await cmd.ExecuteScalarAsync())!);
        // Fiche reliée entre-temps à une autre officine : jamais déliée par erreur
        var autre = Guid.NewGuid();
        await copie.Donnees.ExecuterAsync("UPDATE confrere SET officine_reseau = @o WHERE id = @c", ("o", autre), ("c", c));
        await sql.RetirerRelationPasseeAsync(c, officine, u, new JournalDansTransaction("confrere_relation_passee_retiree", "confrere", c,
            new Dictionary<string, object?>(), null));
        Assert.Equal(autre, (await echanges.ConfrereAsync(c))!.OfficineReseau);
    }
}
