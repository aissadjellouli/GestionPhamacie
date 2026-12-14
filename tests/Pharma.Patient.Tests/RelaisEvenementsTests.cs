using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Ordonnances;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Tests;

/// <summary>Événements du central : annuaire des officines, états de dossier, effacements, sanctions, activation au comptoir, recours.</summary>
public class RelaisEvenementsTests(FixtureBase fixture) : IClassFixture<FixtureBase>
{
    private Contexte Ctx(Action<OptionsPatient>? regler = null) => fixture.Nouveau(AideOrdonnances.Options(regler));

    private static string Idf() => "of" + Guid.NewGuid().ToString("N")[..10];

    // ===== Limites d'envoi réglées par l'éditeur (script central 098, qarib 005) ======================================================

    [FactBase]
    public async Task Les_limites_recues_du_central_remplacent_celles_du_fichier_et_les_bornes_sont_controlees()
    {
        var ctx = Ctx(o => { o.Ordonnances.ActivesMax = 20; o.Ordonnances.ParJourMax = 50; });
        try
        {
            Assert.Equal("limites_invalides", (await ctx.EvenementAsync(new EvenementLimitesV1(AideRelais.Id(), 0, 10))).Code);
            Assert.Equal("limites_invalides", (await ctx.EvenementAsync(new EvenementLimitesV1(AideRelais.Id(), 3, 51))).Code);
            Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementLimitesV1(AideRelais.Id(), 1, 50))).Statut);
            var s = await ctx.ActifAsync();
            var a = ctx.Officine();
            Assert.True((await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default)).Succes);
            // Une seule ordonnance en cours permise par le central, malgré les 20 du fichier de configuration
            Assert.Equal("limite_actives", (await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default)).Erreur!.Code);
        }
        finally { fixture.Base!.Executer("DELETE FROM reglage_limites"); }   // base partagée : les autres tests gardent leurs limites
    }

    // ===== Interrupteur de l'éditeur (qarib 006, « go fermeture qarib » du 2026-12-08) ================================================

    [FactBase]
    public async Task Interrupteur_coupe_au_central_refuse_nouveaux_comptes_et_envois_mais_garde_le_suivi()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var avant = (await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default)).Valeur!;
        try
        {
            // Aucun état reçu : FERMÉ (Qarib fermé par défaut, 2026-12-13) ; la base partagée des essais est ouverte par la fixture
            fixture.Base!.Executer("DELETE FROM reglage_interrupteur");
            Assert.False(await ctx.Depot.EnvoisOuvertsAsync(default));
            var ferme = await ctx.Comptes.CreerAsync(ctx.Demande(), default);
            Assert.Equal((503, "envois_suspendus"), (ferme.Erreur!.Statut, ferme.Erreur.Code));
            Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementInterrupteurV1(AideRelais.Id(), true))).Statut);
            Assert.True(await ctx.Depot.EnvoisOuvertsAsync(default));
            Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementInterrupteurV1(AideRelais.Id(), false))).Statut);
            Assert.False(await ctx.Depot.EnvoisOuvertsAsync(default));

            var compte = await ctx.Comptes.CreerAsync(ctx.Demande(), default);
            Assert.Equal((503, "envois_suspendus"), (compte.Erreur!.Statut, compte.Erreur.Code));
            var envoi = await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default);
            Assert.Equal((503, "envois_suspendus"), (envoi.Erreur!.Statut, envoi.Erreur.Code));
            // Les actions sur un envoi déjà fait restent permises (ici l'annulation d'un envoi pas encore complet)
            Assert.True((await ctx.Ordonnances.AnnulerAsync(s, avant.Id, default)).Succes);

            // Réouverture au central : tout revient
            Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementInterrupteurV1(AideRelais.Id(), true))).Statut);
            Assert.True((await ctx.Comptes.CreerAsync(ctx.Demande(), default)).Succes);
            Assert.True((await ctx.Ordonnances.CreerAsync(s, ctx.Demande(choix: a), default)).Succes);
        }
        finally { fixture.Base!.Executer(FixtureBase.OuvrirEnvois); }   // base partagée : les autres tests restent ouverts
    }

    // ===== Annuaire des officines =====================================================================================================

    [FactBase]
    public async Task Annuaire_cree_met_a_jour_desactive_et_reactive()
    {
        var ctx = Ctx();
        var commune = 70_000 + Random.Shared.Next(0, 9_000);
        var a = OfficineEssai.Adherente(Idf(), commune);
        var b = OfficineEssai.Adherente(Idf(), commune, "31", "Oran");
        var r = await ctx.EvenementAsync(new EvenementOfficinesV1(AideRelais.Id(), [a, b]));
        Assert.Equal("ok", r.Statut);
        var liste = (await ctx.Ordonnances.OfficinesAsync(commune.ToString(), default)).Valeur!;
        Assert.Equal(new[] { a.Id, b.Id }.Order(), liste.Select(o => o.Id).Order());
        Assert.Equal(("31", "Oran"), (liste.Single(o => o.Id == b.Id).Wilaya.Code, liste.Single(o => o.Id == b.Id).Wilaya.Nom));
        Assert.All(liste, o => Assert.Equal(commune, o.Commune.Id));
        Assert.Equal(OfficineEssai.CleIdDe(a.ClePublique), ctx.Fixture.Base!.Scalaire<string>("SELECT cle_id FROM officine_adherente WHERE id = @i", ("i", a.Id)));

        // Mise à jour de la clé, et b n'est plus adhérente : désactivée, jamais effacée
        var a2 = a with { Nom = "Nouveau nom", ClePublique = OfficineEssai.NouvelleClePublique() };
        await ctx.EvenementAsync(new EvenementOfficinesV1(AideRelais.Id(), [a2]));
        liste = (await ctx.Ordonnances.OfficinesAsync(commune.ToString(), default)).Valeur!;
        var seule = Assert.Single(liste);
        Assert.Equal(("Nouveau nom", a2.ClePublique), (seule.Nom, seule.ClePublique));
        Assert.Equal(1L, ctx.Fixture.Base.Scalaire<long>("SELECT count(*) FROM officine_adherente WHERE id = @i AND NOT actif", ("i", b.Id)));

        await ctx.EvenementAsync(new EvenementOfficinesV1(AideRelais.Id(), [a2, b]));
        Assert.Equal(2, (await ctx.Ordonnances.OfficinesAsync(commune.ToString(), default)).Valeur!.Count);
    }

    [FactBase]
    public async Task Les_officines_d_une_commune_suivent_un_ordre_neutre_qui_tourne_chaque_jour_jamais_alphabetique()
    {
        // Décision du titulaire du 2026-12-13 : aucun classement payé ni mise en avant ; dans une commune, ordre neutre du jour (empreinte id + jour d'Algérie)
        var ctx = Ctx();
        var commune = 70_000 + Random.Shared.Next(0, 9_000);
        var officines = Enumerable.Range(0, 8).Select(i => OfficineEssai.Adherente(Idf(), commune) with { Nom = $"Pharmacie {(char)('A' + i)}" }).ToList();
        Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementOfficinesV1(AideRelais.Id(), officines))).Statut);
        var jour = RotationNeutre.JourAlgerie(ctx.Horloge.GetUtcNow());
        var lue = (await ctx.Ordonnances.OfficinesAsync(commune.ToString(), default)).Valeur!.Select(o => o.Id).ToList();
        Assert.Equal(officines.Select(o => o.Id).OrderBy(id => RotationNeutre.Cle(id, jour), StringComparer.Ordinal).ThenBy(id => id, StringComparer.Ordinal), lue);
        // Même ordre toute la journée ; un autre jour, l'ordre change (8 officines : au moins un des sept jours suivants diffère)
        Assert.Equal(lue, (await ctx.Ordonnances.OfficinesAsync(commune.ToString(), default)).Valeur!.Select(o => o.Id));
        var autres = Enumerable.Range(1, 7).Select(d => officines.Select(o => o.Id).OrderBy(id => RotationNeutre.Cle(id, jour.AddDays(d)), StringComparer.Ordinal).ToList());
        Assert.Contains(autres, o => !o.SequenceEqual(lue));
        // Jour d'Algérie : UTC+1 (23 h 30 UTC = 00 h 30 le lendemain à Alger)
        Assert.Equal(new DateOnly(2026, 12, 14), RotationNeutre.JourAlgerie(new DateTimeOffset(2026, 12, 13, 23, 30, 0, TimeSpan.Zero)));
    }

    [FactBase]
    public async Task Annuaire_invalide_refuse_en_entier_sans_rien_changer()
    {
        var ctx = Ctx();
        var commune = 60_000 + Random.Shared.Next(0, 9_000);
        var bonne = OfficineEssai.Adherente(Idf(), commune);
        await ctx.EvenementAsync(new EvenementOfficinesV1(AideRelais.Id(), [bonne]));
        var autre = OfficineEssai.Adherente(Idf(), commune);
        var horsCourbe = OfficineEssai.DepuisBase64Url(autre.ClePublique);
        horsCourbe[64] ^= 1;
        var mauvais = new (string Nom, OfficineAdherenteV1 Officine)[]
        {
            ("clé hors courbe", autre with { ClePublique = OfficineEssai.Base64Url(horsCourbe) }),
            ("clé trop courte", autre with { ClePublique = autre.ClePublique[..80] }),
            ("identifiant invalide", autre with { Id = "pas valide" }),
            ("wilaya sur un chiffre", autre with { WilayaCode = "6" }),
            ("nom vide", autre with { Nom = "" }),
            ("adresse trop longue", autre with { Adresse = new string('a', 201) }),
            ("commune négative", autre with { CommuneId = -1 }),
            ("wilaya sans nom", autre with { WilayaNom = "" }),
        };
        foreach (var (nom, officine) in mauvais)
        {
            var r = await ctx.EvenementAsync(new EvenementOfficinesV1(AideRelais.Id(), [bonne, officine]));
            Assert.True(r.Statut == "refuse" && r.Code == "officines_invalides", nom);
        }
        var doublon = await ctx.EvenementAsync(new EvenementOfficinesV1(AideRelais.Id(), [bonne, bonne]));
        Assert.Equal("officines_invalides", doublon.Code);
        // L'annuaire de la commune est resté tel qu'il était
        Assert.Equal([bonne.Id], (await ctx.Ordonnances.OfficinesAsync(commune.ToString(), default)).Valeur!.Select(o => o.Id));
    }

    // ===== État du dossier ============================================================================================================

    [FactBase]
    public async Task Etat_du_dossier_recopie_puis_version_ancienne_ignoree()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var e = await ctx.EnvoyerAsync(s, a);
        var vue = AideRelais.Vue(e.Id, "reserve", 5, 1, reservations: [AideOrdonnances.Reservation(a.Id)]);
        var r = await ctx.EvenementAsync(new EvenementDossierV1(AideRelais.Id(), vue));
        Assert.Equal("ok", r.Statut);
        Assert.Null(r.Code);
        var d = (await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!;
        Assert.Equal(("reserve", "ABCD2345"), (d.Etat, d.Reservations[0].Code));
        // La PWA retrouve l'officine (identifiant public et commune du référentiel) sans passer par le nom de la commune
        Assert.Equal((a.Id, a.CommuneId), (d.Reservations[0].Officine.Id, d.Reservations[0].Officine.Commune.Id));
        Assert.Equal(a.Id, d.Choix[0].Officine.Id);
        Assert.Equal(a.CommuneId, d.Choix[0].Officine.Commune.Id);

        var ancienne = await ctx.EvenementAsync(new EvenementDossierV1(AideRelais.Id(), AideRelais.Vue(e.Id, "annule", 4)));
        Assert.Equal(("ok", "version_ancienne"), (ancienne.Statut, ancienne.Code));
        Assert.Equal("reserve", ctx.Etat(e.Id));
        var egale = await ctx.EvenementAsync(new EvenementDossierV1(AideRelais.Id(), AideRelais.Vue(e.Id, "annule", 5)));
        Assert.Equal("version_ancienne", egale.Code);
        Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementDossierV1(AideRelais.Id(), AideRelais.Vue(e.Id, "retire", 6, 1, reservations: [AideOrdonnances.Reservation(a.Id)])))).Statut);
        Assert.Equal("retire", ctx.Etat(e.Id));
    }

    [FactBase]
    public async Task Etat_du_dossier_invalide_ou_inconnu_refuse_avec_son_code()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var a = ctx.Officine();
        var e = await ctx.EnvoyerAsync(s, a);
        var inacheve = await ctx.CreerEnvoiAsync(s, a);
        var cas = new (string Nom, DossierVueV1 Vue, string Code)[]
        {
            ("ordonnance inconnue", AideRelais.Vue(Guid.NewGuid(), "reserve"), "ordonnance_inconnue"),
            ("envoi inachevé", AideRelais.Vue(inacheve.Id, "chez_choix_1", 1, 1), "ordonnance_inconnue"),
            ("état inconnu", AideRelais.Vue(e.Id, "bizarre"), "vue_invalide"),
            ("version nulle", AideRelais.Vue(e.Id, "reserve", 0), "vue_invalide"),
            ("choix hors bornes", AideRelais.Vue(e.Id, "reserve", 1, 4), "vue_invalide"),
            ("motif inconnu", AideRelais.Vue(e.Id, "refuse_motif", 1, 1, "autre"), "vue_invalide"),
            ("code de réservation invalide", AideRelais.Vue(e.Id, "reserve", 1, 1, reservations: [AideOrdonnances.Reservation(a.Id, 1, "a b")]), "vue_invalide"),
            ("rang invalide", AideRelais.Vue(e.Id, "reserve", 1, 1, reservations: [AideOrdonnances.Reservation(a.Id, 3)]), "vue_invalide"),
            ("réservation sans ligne", AideRelais.Vue(e.Id, "reserve", 1, 1, reservations: [new(a.Id, 1, "ABCD2345", Chemins.Depart, [])]), "vue_invalide"),
            ("quantité nulle", AideRelais.Vue(e.Id, "reserve", 1, 1, reservations: [new(a.Id, 1, "ABCD2345", Chemins.Depart, [new("X", 0)])]), "vue_invalide"),
            ("mention inconnue", AideRelais.Vue(e.Id, "reserve_partiel", 1, 1, manquants: [new("X", 1, "autre")]), "vue_invalide"),
            ("proposition d'origine inconnue", AideRelais.Vue(e.Id, "complement_en_attente_patient", 1, 1, proposition: new(a.Id, false, Chemins.Depart, "magie")), "vue_invalide"),
            ("quatre réservations", AideRelais.Vue(e.Id, "reserve", 1, 1, reservations: Enumerable.Range(0, 4).Select(_ => AideOrdonnances.Reservation(a.Id)).ToList()), "vue_invalide"),
        };
        foreach (var (nom, vue, code) in cas)
        {
            var r = await ctx.EvenementAsync(new EvenementDossierV1(AideRelais.Id(), vue));
            Assert.True(r.Statut == "refuse" && r.Code == code, $"{nom} : {r.Statut} {r.Code}");
        }
        Assert.Equal("recu", ctx.Etat(e.Id));   // rien n'a été appliqué
    }

    [FactBase]
    public async Task Un_dossier_termine_efface_toutes_les_enveloppes_restantes()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var e = await ctx.EnvoyerAsync(s, ctx.Officine(), ctx.Officine());
        Assert.Equal(6L, ctx.Morceaux(e.Id));
        await ctx.EvenementAsync(new EvenementDossierV1(AideRelais.Id(), AideRelais.Vue(e.Id, "refuse_motif", 1, 1, "expiree")));
        Assert.Equal(0L, ctx.Morceaux(e.Id));
        Assert.Equal("effacee", ctx.Statut(e.Id));
        Assert.Empty(ctx.Sortants("ordonnance", e.Id));   // le central n'aura plus rien à relever
    }

    // ===== Effacement =================================================================================================================

    [FactBase]
    public async Task Ordre_d_effacement_psychotrope_efface_tout_tout_de_suite_et_compte_le_refus()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var e = await ctx.EnvoyerAsync(s, ctx.Officine(), ctx.Officine(), ctx.Officine());
        Assert.Equal(9L, ctx.Morceaux(e.Id));
        var lot = await ctx.EvenementsAsync(
            new EvenementEffacementV1(AideRelais.Id(), e.Id, "psychotrope_sensible"),
            new EvenementRefusV1(AideRelais.Id(), s.Pseudonyme, "psychotrope_sensible", ctx.Maintenant()),
            new EvenementDossierV1(AideRelais.Id(), AideRelais.Vue(e.Id, "refuse_psychotrope", 1, 1, "psychotrope_sensible")));
        Assert.All(lot.Resultats, r => Assert.Equal("ok", r.Statut));
        Assert.Equal(0L, ctx.Morceaux(e.Id));   // les trois enveloppes, dont celles des choix 2 et 3 jamais ouverts
        Assert.Equal(("effacee", "refuse_psychotrope"), (ctx.Statut(e.Id), ctx.Etat(e.Id)));
        Assert.Empty(ctx.Sortants("ordonnance", e.Id));
        var d = (await ctx.Ordonnances.DetailAsync(s, e.Id, default)).Valeur!;
        Assert.Equal(("refuse_psychotrope", "psychotrope_sensible", false), (d.Etat, d.Motif, d.Annulable));
        // Le patient est averti (message de refus) ; un seul refus compté : compte toujours actif
        var vue = await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default);
        Assert.Contains(vue.Messages, m => m.Type == "refus" && m.Motif == "psychotrope_sensible" && m.Texte.Length > 0);
        Assert.Equal("actif", vue.Etat);
        Assert.Equal(1, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM refus_compte r JOIN compte c ON c.telephone_hmac = r.telephone_hmac WHERE c.id = @c", ("c", s.CompteId)));
    }

    [FactBase]
    public async Task Effacement_refuse_pour_une_ordonnance_inconnue_ou_un_motif_invalide()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var e = await ctx.EnvoyerAsync(s, ctx.Officine());
        Assert.Equal("ordonnance_inconnue", (await ctx.EvenementAsync(new EvenementEffacementV1(AideRelais.Id(), Guid.NewGuid(), "annulation"))).Code);
        Assert.Equal("parametres", (await ctx.EvenementAsync(new EvenementEffacementV1(AideRelais.Id(), e.Id, "Pas Valide!"))).Code);
        Assert.Equal("parametres", (await ctx.EvenementAsync(new EvenementEffacementV1(AideRelais.Id(), e.Id, ""))).Code);
        Assert.Equal(3L, ctx.Morceaux(e.Id));
    }

    // ===== Sanctions ==================================================================================================================

    [FactBase]
    public async Task Refus_comptes_rappel_dernier_avertissement_et_cloture_au_cinquieme()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        async Task<ResultatEvenementV1> Refus(string motif) => await ctx.EvenementAsync(new EvenementRefusV1(AideRelais.Id(), s.Pseudonyme, motif, ctx.Maintenant()));
        Assert.Equal("ok", (await Refus("illisible")).Statut);   // jamais compté
        Assert.Equal("ok", (await Refus("expiree")).Statut);
        Assert.Equal("ok", (await Refus("incomplete")).Statut);
        Assert.DoesNotContain((await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default)).Messages, m => m.Type is "rappel" or "dernier_avertissement");
        await Refus("falsification");   // 3e refus compté
        await Refus("expiree");         // 4e
        var vue = await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default);
        Assert.Equal(("actif", true), (vue.Etat, vue.Messages.Any(m => m.Type == "dernier_avertissement" && m.Restant == 1)));
        Assert.Contains(vue.Messages, m => m.Type == "rappel" && m.Restant == 2);
        await Refus("incomplete");      // 5e : clôture
        var clos = await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default);
        Assert.Equal("clos", clos.Etat);
        Assert.NotNull(clos.BloqueJusquau);
        Assert.Contains(clos.Messages, m => m.Type == "cloture");
        // Le numéro est bloqué : un nouveau compte avec ce numéro est refusé (423)
        var tel = await TelephoneDeAsync(ctx, s);
        Assert.Equal(423, (await ctx.Comptes.CreerAsync(ctx.Demande(tel), default)).Erreur!.Statut);
    }

    private static async Task<string> TelephoneDeAsync(Contexte ctx, LigneSession s) =>
        ctx.Fixture.Coffre.Dechiffrer((await ctx.Depot.CompteParIdAsync(s.CompteId, default))!.TelephoneChiffre, s.CompteId);

    [FactBase]
    public async Task Refus_refuse_pour_un_pseudonyme_invalide_inconnu_ou_un_motif_inconnu()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        Assert.Equal("pseudonyme_invalide", (await ctx.EvenementAsync(new EvenementRefusV1(AideRelais.Id(), "pas-un-pseudonyme", "expiree", ctx.Maintenant()))).Code);
        Assert.Equal("compte_inconnu", (await ctx.EvenementAsync(new EvenementRefusV1(AideRelais.Id(), new string('a', 32), "expiree", ctx.Maintenant()))).Code);
        Assert.Equal("motif_inconnu", (await ctx.EvenementAsync(new EvenementRefusV1(AideRelais.Id(), s.Pseudonyme, "au_hasard", ctx.Maintenant()))).Code);
    }

    [FactBase]
    public async Task Un_evenement_renvoye_sous_un_autre_numero_n_est_pas_rejoue()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var e = new EvenementRefusV1(AideRelais.Id(), s.Pseudonyme, "expiree", ctx.Maintenant());
        Assert.Equal("ok", (await ctx.EvenementAsync(e)).Statut);
        Assert.Equal("ok", (await ctx.EvenementAsync(e)).Statut);   // deuxième lot (autre numéro), même identifiant d'événement
        Assert.Equal(1, ctx.Fixture.Base!.Scalaire<long>("SELECT count(*) FROM refus_compte r JOIN compte c ON c.telephone_hmac = r.telephone_hmac WHERE c.id = @c", ("c", s.CompteId)));
        // Un refus qui avait échoué rend le même échec, sans nouvelle tentative
        var inconnu = new EvenementRefusV1(AideRelais.Id(), new string('b', 32), "expiree", ctx.Maintenant());
        Assert.Equal("compte_inconnu", (await ctx.EvenementAsync(inconnu)).Code);
        Assert.Equal(("refuse", "compte_inconnu"), ((await ctx.EvenementAsync(inconnu)).Statut, (await ctx.EvenementAsync(inconnu)).Code));
    }

    [FactBase]
    public async Task Suspension_signalement_confirme_et_retablissement()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementSuspensionV1(AideRelais.Id(), s.Pseudonyme))).Statut);
        Assert.Equal("suspendu", (await ctx.RechargerAsync(s)).Etat);
        Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementRetablissementV1(AideRelais.Id(), s.Pseudonyme))).Statut);
        Assert.Equal("actif", (await ctx.RechargerAsync(s)).Etat);
        Assert.Equal("etat_incompatible", (await ctx.EvenementAsync(new EvenementRetablissementV1(AideRelais.Id(), s.Pseudonyme))).Code);   // déjà actif

        await ctx.EvenementAsync(new EvenementSuspensionV1(AideRelais.Id(), s.Pseudonyme));
        Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementSignalementConfirmeV1(AideRelais.Id(), s.Pseudonyme))).Statut);
        var clos = await ctx.Comptes.VueAsync(await ctx.RechargerAsync(s), default);
        Assert.Equal("clos", clos.Etat);
        Assert.True(clos.BloqueJusquau > ctx.Maintenant().AddDays(700));   // 2 ans
        // Recours accepté : l'éditeur rétablit, les blocages sont levés
        Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementRetablissementV1(AideRelais.Id(), s.Pseudonyme))).Statut);
        Assert.Equal("actif", (await ctx.RechargerAsync(s)).Etat);
        Assert.Null(await ctx.Depot.BlocageActifAsync((await ctx.Depot.CompteParIdAsync(s.CompteId, default))!.TelephoneEmpreinte, ctx.Maintenant(), default));

        foreach (var pseudo in new[] { "xyz", new string('c', 32) })
        {
            var attendu = pseudo == "xyz" ? "pseudonyme_invalide" : "compte_inconnu";
            Assert.Equal(attendu, (await ctx.EvenementAsync(new EvenementSuspensionV1(AideRelais.Id(), pseudo))).Code);
            Assert.Equal(attendu, (await ctx.EvenementAsync(new EvenementSignalementConfirmeV1(AideRelais.Id(), pseudo))).Code);
            Assert.Equal(attendu, (await ctx.EvenementAsync(new EvenementRetablissementV1(AideRelais.Id(), pseudo))).Code);
            Assert.Equal(attendu, (await ctx.EvenementAsync(new EvenementAppareilRevoqueV1(AideRelais.Id(), pseudo))).Code);
        }
    }

    [FactBase]
    public async Task Appareil_revoque_ferme_les_sessions_du_compte()
    {
        var ctx = Ctx();
        var (cree, s, _) = await ctx.CreerAsync(activer: true);
        Assert.NotNull(await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default));
        Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementAppareilRevoqueV1(AideRelais.Id(), s.Pseudonyme))).Statut);
        Assert.Null(await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default));
    }

    // ===== Activation au comptoir =====================================================================================================

    [FactBase]
    public async Task Activation_au_comptoir_resume_sans_numero_entier_puis_confirmation()
    {
        var ctx = Ctx();
        var (cree, session, telephone) = await ctx.CreerAsync(activer: false, prenom: "Samira");
        var code = cree.CodeActivation;
        var resume = await ctx.EvenementAsync(new EvenementActivationResumeV1(AideRelais.Id(), code));
        Assert.Equal("ok", resume.Statut);
        Assert.Equal(("Samira", telephone[^4..], "fr", session.Pseudonyme), (resume.Donnees!.Prenom, resume.Donnees.QuatreDerniers, resume.Donnees.Langue, resume.Donnees.Pseudonyme));
        Assert.DoesNotContain(telephone, System.Text.Json.JsonSerializer.Serialize(resume, JsonRelais.Options));
        // La lecture peut se répéter : aucun effet
        Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementActivationResumeV1(AideRelais.Id(), code))).Statut);
        Assert.Equal("a_activer", (await ctx.RechargerAsync(session)).Etat);

        var confirme = await ctx.EvenementAsync(new EvenementActivationConfirmerV1(AideRelais.Id(), code, "off-ref-1"));
        Assert.Equal("ok", confirme.Statut);
        Assert.Equal(session.Pseudonyme, confirme.Donnees!.Pseudonyme);
        Assert.Null(confirme.Donnees.QuatreDerniers);
        Assert.Equal("actif", (await ctx.RechargerAsync(session)).Etat);
        Assert.Equal("code_utilise", (await ctx.EvenementAsync(new EvenementActivationConfirmerV1(AideRelais.Id(), code, null))).Code);
        Assert.Equal("code_utilise", (await ctx.EvenementAsync(new EvenementActivationResumeV1(AideRelais.Id(), code))).Code);
    }

    [FactBase]
    public async Task Activation_refusee_pour_un_code_inconnu_expire_ou_une_reference_trop_longue()
    {
        var ctx = Ctx();
        Assert.Equal("code_inconnu", (await ctx.EvenementAsync(new EvenementActivationResumeV1(AideRelais.Id(), "inconnu"))).Code);
        Assert.Equal("code_inconnu", (await ctx.EvenementAsync(new EvenementActivationConfirmerV1(AideRelais.Id(), "", null))).Code);
        var (cree, _, _) = await ctx.CreerAsync(activer: false);
        Assert.Equal("parametres", (await ctx.EvenementAsync(new EvenementActivationConfirmerV1(AideRelais.Id(), cree.CodeActivation, new string('r', 65)))).Code);
        ctx.Horloge.Avancer(TimeSpan.FromHours(49));
        Assert.Equal("code_expire", (await ctx.EvenementAsync(new EvenementActivationConfirmerV1(AideRelais.Id(), cree.CodeActivation, null))).Code);
    }

    [FactBase]
    public async Task Le_resultat_d_activation_n_est_pas_garde_en_base_avec_le_numero_du_lot()
    {
        var ctx = Ctx();
        var (cree, session, telephone) = await ctx.CreerAsync(activer: false, prenom: "Zohra");
        var lot = ctx.Central.Evenements(ctx.Maintenant(), new EvenementActivationResumeV1(AideRelais.Id(), cree.CodeActivation));
        var premiere = await ctx.AppelerAsync(lot, "evenements");
        Assert.Contains("Zohra", System.Text.Encoding.UTF8.GetString(premiere.Corps!));
        var rejeu = await ctx.AppelerAsync(lot, "evenements");
        Assert.True(rejeu.DejaRecu);
        var texte = System.Text.Encoding.UTF8.GetString(rejeu.Corps!);
        Assert.DoesNotContain("Zohra", texte);
        Assert.DoesNotContain(telephone[^4..], texte);
        Assert.DoesNotContain("Zohra", ctx.Fixture.Base!.Scalaire<string>("SELECT reponse FROM relais_numero WHERE canal = 'evenements'"));
        Assert.NotNull(session);
    }

    // ===== Recours ====================================================================================================================

    [FactBase]
    public async Task Reponse_motivee_a_un_recours_une_seule_fois()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        await ctx.EvenementAsync(new EvenementSuspensionV1(AideRelais.Id(), s.Pseudonyme));
        var recours = (await ctx.Recours.DeposerAsync(await ctx.RechargerAsync(s), "suspension", "Je conteste.", default)).Valeur!;
        Assert.Equal("recours_inconnu", (await ctx.EvenementAsync(new EvenementRecoursReponseV1(AideRelais.Id(), Guid.NewGuid(), true, "ok"))).Code);
        Assert.Equal("parametres", (await ctx.EvenementAsync(new EvenementRecoursReponseV1(AideRelais.Id(), recours.Id, true, "  "))).Code);
        Assert.Equal("parametres", (await ctx.EvenementAsync(new EvenementRecoursReponseV1(AideRelais.Id(), recours.Id, true, new string('x', 1001)))).Code);
        Assert.Equal("ok", (await ctx.EvenementAsync(new EvenementRecoursReponseV1(AideRelais.Id(), recours.Id, false, "Le signalement est maintenu : les faits sont établis."))).Statut);
        Assert.Equal("deja_repondu", (await ctx.EvenementAsync(new EvenementRecoursReponseV1(AideRelais.Id(), recours.Id, true, "autre"))).Code);
        var liste = await ctx.Recours.ListerAsync(s, default);
        var r = Assert.Single(liste);
        Assert.Equal(("refuse", "Le signalement est maintenu : les faits sont établis."), (r.Etat, r.Reponse));
        Assert.NotNull(r.ReponduLe);
    }

    // ===== Lot d'événements ===========================================================================================================

    [FactBase]
    public async Task Les_resultats_suivent_l_ordre_des_evenements_et_un_refus_n_arrete_pas_le_lot()
    {
        var ctx = Ctx();
        var s = await ctx.ActifAsync();
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();
        var lot = await ctx.EvenementsAsync(
            new EvenementSuspensionV1(ids[0], new string('d', 32)),     // refusé : compte inconnu
            new EvenementSuspensionV1(ids[1], s.Pseudonyme),            // appliqué
            new EvenementRetablissementV1(ids[2], s.Pseudonyme));       // appliqué
        Assert.Equal(ids, lot.Resultats.Select(r => r.Id));
        Assert.Equal(["refuse", "ok", "ok"], lot.Resultats.Select(r => r.Statut));
        Assert.Equal("actif", (await ctx.RechargerAsync(s)).Etat);
    }
}
