using Pharma.Patient;
using Pharma.Patient.Comptes;
using Pharma.Patient.Donnees;
using Pharma.Patient.Securite;

namespace Pharma.Patient.Tests;

/// <summary>Sessions : jeton opaque, expiration glissante bornée, révocation.</summary>
[Collection("base")]
public class SessionsTests(FixtureBase fixture)
{
    [FactBase]
    public async Task Jetons_absents_inconnus_ou_trop_longs_ne_donnent_pas_de_session()
    {
        var ctx = fixture.Nouveau();
        Assert.Null(await ctx.Sessions.AuthentifierAsync(null, default));
        Assert.Null(await ctx.Sessions.AuthentifierAsync("", default));
        Assert.Null(await ctx.Sessions.AuthentifierAsync("inconnu", default));
        Assert.Null(await ctx.Sessions.AuthentifierAsync(new string('a', 500), default));
        Assert.Null(await ctx.Sessions.AuthentifierAsync("' OR 1=1 --", default));
    }

    [FactBase]
    public async Task Session_expire_apres_l_inactivite()
    {
        var ctx = fixture.Nouveau();
        var (cree, _, _) = await ctx.CreerAsync();
        ctx.Horloge.Avancer(TimeSpan.FromDays(29));
        Assert.NotNull(await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default));   // prolongée de 30 jours à partir de J+29
        ctx.Horloge.Avancer(TimeSpan.FromDays(29));
        Assert.NotNull(await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default));
        ctx.Horloge.Avancer(TimeSpan.FromDays(31));
        Assert.Null(await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default));
    }

    [FactBase]
    public async Task Session_ne_depasse_jamais_la_duree_absolue()
    {
        var ctx = fixture.Nouveau();
        var (cree, _, _) = await ctx.CreerAsync();
        for (var i = 0; i < 3; i++)
        {
            ctx.Horloge.Avancer(TimeSpan.FromDays(25));
            Assert.NotNull(await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default));
        }
        ctx.Horloge.Avancer(TimeSpan.FromDays(25));   // J+100 > 90
        Assert.Null(await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default));
    }

    [FactBase]
    public async Task Prolongation_au_plus_une_fois_par_dix_minutes_et_trace_l_activite()
    {
        var ctx = fixture.Nouveau();
        var (cree, _, _) = await ctx.CreerAsync();
        var b = fixture.Base!;
        ctx.Horloge.Avancer(TimeSpan.FromMinutes(5));
        await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default);
        Assert.Equal(Chemins.Depart, new DateTimeOffset(DateTime.SpecifyKind(b.Scalaire<DateTime>("SELECT vu_le FROM session WHERE compte_id = @c", ("c", cree.CompteId)), DateTimeKind.Utc)));   // moins de 10 min : pas d'écriture
        ctx.Horloge.Avancer(TimeSpan.FromMinutes(6));
        await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default);
        var vu = new DateTimeOffset(DateTime.SpecifyKind(b.Scalaire<DateTime>("SELECT vu_le FROM session WHERE compte_id = @c", ("c", cree.CompteId)), DateTimeKind.Utc));
        Assert.Equal(ctx.Horloge.Maintenant, vu);
        var act = new DateTimeOffset(DateTime.SpecifyKind(b.Scalaire<DateTime>("SELECT derniere_activite_le FROM compte WHERE id = @c", ("c", cree.CompteId)), DateTimeKind.Utc));
        Assert.Equal(ctx.Horloge.Maintenant, act);
    }

    [FactBase]
    public async Task Session_revoquee_ou_appareil_revoque_n_est_plus_valide()
    {
        var ctx = fixture.Nouveau();
        var (cree, _, _) = await ctx.CreerAsync();
        fixture.Base!.Executer("UPDATE session SET revoque_le = now() WHERE compte_id = @c", ("c", cree.CompteId));
        Assert.Null(await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default));
        var (cree2, _, _) = await ctx.CreerAsync();
        fixture.Base.Executer("UPDATE appareil SET revoque_le = now() WHERE compte_id = @c", ("c", cree2.CompteId));
        Assert.Null(await ctx.Sessions.AuthentifierAsync(cree2.JetonSession, default));
    }

    [FactBase]
    public async Task Une_session_ne_donne_acces_qu_a_son_compte()
    {
        var ctx = fixture.Nouveau();
        var (a, sa, _) = await ctx.CreerAsync(prenom: "Alice");
        var (b, sb, _) = await ctx.CreerAsync(prenom: "Bruno");
        Assert.Equal(a.CompteId, sa.CompteId);
        Assert.Equal(b.CompteId, sb.CompteId);
        Assert.NotEqual(sa.CompteId, sb.CompteId);
        Assert.Equal("Alice", sa.Prenom);
        Assert.Equal("Bruno", sb.Prenom);
    }
}

/// <summary>Consentements : versions, droits selon l'état du compte, avertissement « psychotrope ».</summary>
[Collection("base")]
public class ConsentementsTests(FixtureBase fixture)
{
    [FactBase]
    public async Task Avertissement_et_ordonnance_exigent_un_compte_actif()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync();
        var r = await ctx.Consentements.DonnerAsync(s, "avertissement_psychotrope", ctx.Options.Textes.VersionAvertissement, default);
        Assert.Equal((403, "compte_non_actif"), (r.Erreur!.Statut, r.Erreur.Code));
        Assert.Equal(403, (await ctx.Consentements.DonnerAsync(s, "ordonnance", ctx.Options.Textes.VersionOrdonnance, default)).Erreur!.Statut);
        Assert.False(await ctx.Consentements.PeutEnvoyerOrdonnanceAsync(s, default));
    }

    [FactBase]
    public async Task Version_obsolete_ou_type_inconnu_est_refuse()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        Assert.Equal((422, "version_obsolete"), Cle(await ctx.Consentements.DonnerAsync(s, "avertissement_psychotrope", "1999", default)));
        Assert.Equal((400, "type_inconnu"), Cle(await ctx.Consentements.DonnerAsync(s, "autre", "x", default)));
        Assert.Equal((400, "type_inconnu"), Cle(await ctx.Consentements.DonnerAsync(s, null, "x", default)));
        Assert.Equal((400, "parametres"), Cle(await ctx.Consentements.DonnerAsync(s, "ordonnance", " ", default)));
        Assert.Equal((400, "type_inconnu"), Cle(await ctx.Consentements.RetirerAsync(s, "autre", default)));
    }

    private static (int, string) Cle<T>(Resultat<T> r) => (r.Erreur!.Statut, r.Erreur.Code);

    // ---- Consentement lié à l'empreinte SHA-256 du texte accepté (script qarib 008, décision du titulaire du 2026-12-13) ----

    [FactBase]
    public async Task Chaque_consentement_trace_la_langue_et_l_empreinte_du_texte_accepte()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, _) = await ctx.CreerAsync(activer: true);
        var b = fixture.Base!;
        string Empreinte(string type) => b.Scalaire<string>("SELECT texte_empreinte FROM consentement WHERE compte_id = @c AND type = @t AND retire_le IS NULL", ("c", cree.CompteId), ("t", type));
        // Création du compte (langue de la création) : empreinte du texte « compte » relue par la base
        Assert.Equal(TextesConsentement.Empreinte(TypesConsentement.Compte, "fr"), Empreinte("compte"));
        // Empreinte envoyée par l'application : contrôlée ; autre langue lue : tracée
        var mauvaise = await ctx.Consentements.DonnerAsync(s, "ordonnance", ctx.Options.Textes.VersionOrdonnance, default, "ar", TextesConsentement.Empreinte(TypesConsentement.Ordonnance, "fr"));
        Assert.Equal((422, "texte_modifie"), Cle(mauvaise));
        Assert.Equal((400, "langue_invalide"), Cle(await ctx.Consentements.DonnerAsync(s, "ordonnance", ctx.Options.Textes.VersionOrdonnance, default, "de")));
        var bonne = await ctx.Consentements.DonnerAsync(s, "ordonnance", ctx.Options.Textes.VersionOrdonnance, default, "ar", TextesConsentement.Empreinte(TypesConsentement.Ordonnance, "ar"));
        Assert.True(bonne.Succes);
        Assert.Equal(TextesConsentement.Empreinte(TypesConsentement.Ordonnance, "ar"), Empreinte("ordonnance"));
        Assert.Equal("ar", b.Scalaire<string>("SELECT langue FROM consentement WHERE compte_id = @c AND type = 'ordonnance' AND retire_le IS NULL", ("c", cree.CompteId)));
    }

    [FactBase]
    public async Task Un_texte_change_sans_nouvelle_version_empeche_le_demarrage()
    {
        var ctx = fixture.Nouveau();
        var version = "essai-" + Guid.NewGuid().ToString("N")[..8];
        fixture.Base!.Executer("INSERT INTO texte_consentement (type, version, langue, texte, empreinte) VALUES ('compte', @v, 'fr', 'Ancien texte', repeat('0', 64))", ("v", version));
        var o = new OptionsTextes { VersionConditions = version };
        await Assert.ThrowsAsync<TexteConsentementModifieException>(() => ctx.Depot.EnregistrerTextesConsentementAsync(o, default));
        // Même texte déjà enregistré : rien ne change (rejouable)
        await ctx.Depot.EnregistrerTextesConsentementAsync(ctx.Options.Textes, default);
        Assert.Equal(TextesConsentement.Empreinte(TypesConsentement.Avertissement, "en"),
            fixture.Base.Scalaire<string>("SELECT empreinte FROM texte_consentement WHERE type = 'avertissement_psychotrope' AND version = @v AND langue = 'en'", ("v", ctx.Options.Textes.VersionAvertissement)));
    }

    [Fact]
    public void Les_textes_disent_sans_prix_sans_obligation_liberation_automatique_et_psychotropes_exclus()
    {
        Assert.Equal("2026-12-13-1", new OptionsTextes().VersionConditions);
        var ordonnance = TextesConsentement.Texte(TypesConsentement.Ordonnance, "fr");
        foreach (var attendu in new[] { "sans prix", "sans paiement", "sans obligation", "limitée dans le temps", "libérée automatiquement", "au comptoir" })
            Assert.Contains(attendu, ordonnance);
        Assert.Contains("aucun prix", TextesConsentement.Texte(TypesConsentement.Compte, "fr"));
        Assert.Contains("ni mise de côté", TextesConsentement.Texte(TypesConsentement.Avertissement, "fr"));
        Assert.Contains("no price", TextesConsentement.Texte(TypesConsentement.Ordonnance, "en"));
        foreach (var type in new[] { TypesConsentement.Compte, TypesConsentement.Ordonnance, TypesConsentement.Avertissement })
        {
            var textes = TextesConsentement.Langues.Select(l => TextesConsentement.Texte(type, l)).ToList();
            Assert.Equal(3, textes.Distinct().Count());
            Assert.All(textes, t => Assert.DoesNotMatch(@"\d+[.,]?\d*\s*(DA|DZD|دج)", t));
        }
        Assert.Equal("2d711642b726b04401627ca9fbac32f5c8530fb1903cc4db02258717921a4881", TextesConsentement.Empreinte("x"));   // SHA-256 de « x » (UTF-8), comme sha256() de PostgreSQL
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("ar")]
    [InlineData("en")]
    public void L_application_patient_montre_exactement_les_memes_textes_que_le_service(string langue)
    {
        // Sans texte servi (simulation, service injoignable), l'application montre ses propres textes : ils doivent être identiques
        var chemin = Path.Combine(Chemins.DossierPatient(), "..", "..", "..", "src", "Pharma.Vitrine", "wwwroot", "i18n", langue + ".json");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(chemin));
        string Cle(string c) => doc.RootElement.GetProperty(c).GetString()!;
        Assert.Equal(TextesConsentement.Texte(TypesConsentement.Compte, langue), Cle("pat.creer.consentement"));
        Assert.Equal(TextesConsentement.Texte(TypesConsentement.Ordonnance, langue), Cle("pat.rec.consentement"));
        Assert.Equal(TextesConsentement.Texte(TypesConsentement.Avertissement, langue), Cle("pat.avert.phrase"));
        var config = File.ReadAllText(Path.Combine(Chemins.DossierPatient(), "..", "..", "..", "src", "Pharma.Vitrine", "wwwroot", "js", "config.js"));
        Assert.Contains($"compte: '{TextesConsentement.Version}', ordonnance: '{TextesConsentement.Version}', avertissement_psychotrope: '{TextesConsentement.Version}'", config);
    }

    [FactBase]
    public async Task Envoi_d_ordonnance_possible_seulement_avec_les_deux_consentements_a_jour()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        Assert.False(await ctx.Consentements.PeutEnvoyerOrdonnanceAsync(s, default));
        Assert.True((await ctx.Consentements.DonnerAsync(s, "ordonnance", ctx.Options.Textes.VersionOrdonnance, default)).Succes);
        Assert.False(await ctx.Consentements.PeutEnvoyerOrdonnanceAsync(s, default));   // sans l'avertissement : non
        var a = await ctx.Consentements.DonnerAsync(s, "avertissement_psychotrope", ctx.Options.Textes.VersionAvertissement, default);
        Assert.True(a.Succes);
        Assert.Equal(ctx.Options.Textes.VersionAvertissement, a.Valeur!.Version);
        Assert.True(await ctx.Consentements.PeutEnvoyerOrdonnanceAsync(s, default));
        var vue = await ctx.Comptes.VueAsync(s, default);
        Assert.True(vue.AvertissementAJour && vue.OrdonnanceAJour);
    }

    [FactBase]
    public async Task Nouvelle_version_de_l_avertissement_impose_un_nouveau_consentement_et_garde_la_trace()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        await ctx.Consentements.DonnerAsync(s, "ordonnance", ctx.Options.Textes.VersionOrdonnance, default);
        await ctx.Consentements.DonnerAsync(s, "avertissement_psychotrope", ctx.Options.Textes.VersionAvertissement, default);
        Assert.True(await ctx.Consentements.PeutEnvoyerOrdonnanceAsync(s, default));

        var ctx2 = fixture.Nouveau(new OptionsPatient { Ouvert = true, Textes = { VersionAvertissement = "2027-01-01-1" } });
        Assert.False(await ctx2.Consentements.PeutEnvoyerOrdonnanceAsync(s, default));
        Assert.Equal(422, (await ctx2.Consentements.DonnerAsync(s, "avertissement_psychotrope", ctx.Options.Textes.VersionAvertissement, default)).Erreur!.Statut);
        Assert.True((await ctx2.Consentements.DonnerAsync(s, "avertissement_psychotrope", "2027-01-01-1", default)).Succes);
        Assert.True(await ctx2.Consentements.PeutEnvoyerOrdonnanceAsync(s, default));
        // Les deux versions restent tracées (l'ancienne est retirée, jamais effacée)
        Assert.Equal(2L, fixture.Base!.Scalaire<long>("SELECT count(*) FROM consentement WHERE compte_id = @c AND type = 'avertissement_psychotrope'", ("c", s.CompteId)));
        Assert.Equal(1L, fixture.Base.Scalaire<long>("SELECT count(*) FROM consentement WHERE compte_id = @c AND type = 'avertissement_psychotrope' AND retire_le IS NULL", ("c", s.CompteId)));
    }

    [FactBase]
    public async Task Donner_deux_fois_la_meme_version_ne_cree_pas_de_doublon()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        var v = ctx.Options.Textes.VersionOrdonnance;
        var a = await ctx.Consentements.DonnerAsync(s, "ordonnance", v, default);
        ctx.Horloge.Avancer(TimeSpan.FromHours(1));
        var b = await ctx.Consentements.DonnerAsync(s, "ordonnance", v, default);
        Assert.Equal(a.Valeur!.DonneLe, b.Valeur!.DonneLe);
        Assert.Equal(1L, fixture.Base!.Scalaire<long>("SELECT count(*) FROM consentement WHERE compte_id = @c AND type = 'ordonnance'", ("c", s.CompteId)));
    }

    [FactBase]
    public async Task Retrait_possible_sauf_pour_le_consentement_compte()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        await ctx.Consentements.DonnerAsync(s, "ordonnance", ctx.Options.Textes.VersionOrdonnance, default);
        Assert.True((await ctx.Consentements.RetirerAsync(s, "ordonnance", default)).Succes);
        Assert.Equal((404, "consentement_absent"), Cle(await ctx.Consentements.RetirerAsync(s, "ordonnance", default)));
        Assert.Equal((409, "consentement_obligatoire"), Cle(await ctx.Consentements.RetirerAsync(s, "compte", default)));
    }

    [FactBase]
    public async Task Retrait_possible_meme_pour_un_compte_suspendu()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        await ctx.Consentements.DonnerAsync(s, "avertissement_psychotrope", ctx.Options.Textes.VersionAvertissement, default);
        await ctx.Sanctions.SuspendreAsync(fixture.Coffre.Pseudonyme(s.CompteId), default);
        Assert.True((await ctx.Consentements.RetirerAsync(s with { Etat = EtatsCompte.Suspendu }, "avertissement_psychotrope", default)).Succes);
    }
}

/// <summary>Sanctions : refus comptés, rappel, dernier avertissement, clôture, suspension, signalement, rétablissement.</summary>
[Collection("base")]
public class SanctionsTests(FixtureBase fixture)
{
    private string Pseudo(LigneSession s) => fixture.Coffre.Pseudonyme(s.CompteId);

    private static (int, string) Cle<T>(Resultat<T> r) => (r.Erreur!.Statut, r.Erreur.Code);

    [FactBase]
    public async Task Refus_de_1_a_5_rappel_au_3e_dernier_avertissement_au_4e_cloture_au_5e()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, tel) = await ctx.CreerAsync(activer: true);
        var attendu = new[] { SuiteRefus.Aucune, SuiteRefus.Aucune, SuiteRefus.Rappel, SuiteRefus.DernierAvertissement, SuiteRefus.Cloture };
        for (var i = 1; i <= 5; i++)
        {
            ctx.Horloge.Avancer(TimeSpan.FromDays(1));
            var r = await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "psychotrope_sensible", null, default);
            Assert.True(r.Succes);
            Assert.Equal(i, r.Valeur!.NombreCompte);
            Assert.Equal(attendu[i - 1], r.Valeur.Suite);
        }
        var clos = await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default);
        Assert.Equal(EtatsCompte.Clos, clos!.Etat);
        // Messages : rappel « encore 2 », dernier avertissement « encore 1 », clôture avec la date de fin (1 an)
        var vue = await ctx.Comptes.VueAsync(clos, default);
        Assert.Equal(2, vue.Messages.Single(m => m.Type == "rappel").Restant);
        Assert.Equal(1, vue.Messages.Single(m => m.Type == "dernier_avertissement").Restant);
        Assert.Equal(ctx.Horloge.Maintenant.AddDays(365), vue.Messages.Single(m => m.Type == "cloture").FinLe);
        Assert.Equal(5, vue.Messages.Count(m => m.Type == "refus"));
        // Numéro bloqué un an
        var bloque = await ctx.Comptes.CreerAsync(ctx.Demande(tel), default);
        Assert.Equal(423, bloque.Erreur!.Statut);
        Assert.Equal(ctx.Horloge.Maintenant.AddDays(365), bloque.Erreur.FinLe);
    }

    [FactBase]
    public async Task Illisible_n_est_pas_compte_mais_le_patient_est_averti()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        for (var i = 0; i < 10; i++)
        {
            var r = await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "illisible", null, default);
            Assert.Equal((0, SuiteRefus.Aucune), (r.Valeur!.NombreCompte, r.Valeur.Suite));
        }
        Assert.Equal(0L, fixture.Base!.Scalaire<long>("SELECT count(*) FROM refus_compte r JOIN compte c ON c.telephone_hmac = r.telephone_hmac WHERE c.id = @c", ("c", s.CompteId)));
        var vue = await ctx.Comptes.VueAsync(s, default);
        Assert.Equal(10, vue.Messages.Count(m => m.Type == "refus" && m.Motif == "illisible"));
        Assert.Equal(EtatsCompte.Actif, (await ctx.Depot.CompteParIdAsync(s.CompteId, default))!.Etat);
    }

    [FactBase]
    public async Task Les_quatre_motifs_comptes_comptent_chacun_pour_un()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        foreach (var (motif, n) in new[] { ("psychotrope_sensible", 1), ("expiree", 2), ("incomplete", 3), ("falsification", 4) })
            Assert.Equal(n, (await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), motif, null, default)).Valeur!.NombreCompte);
    }

    [FactBase]
    public async Task Hors_de_la_periode_de_30_jours_le_compteur_repart()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        for (var i = 0; i < 4; i++) await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", null, default);
        ctx.Horloge.Avancer(TimeSpan.FromDays(31));
        var r = await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", null, default);
        Assert.Equal((1, SuiteRefus.Aucune), (r.Valeur!.NombreCompte, r.Valeur.Suite));
        Assert.Equal(EtatsCompte.Actif, (await ctx.Depot.CompteParIdAsync(s.CompteId, default))!.Etat);
    }

    [FactBase]
    public async Task Date_du_refus_donnee_par_le_central_est_bornee_a_maintenant()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        // Un refus daté de 40 jours ne compte pas dans la période ; un refus daté du futur compte à maintenant
        Assert.Equal(0, (await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", ctx.Horloge.Maintenant.AddDays(-40), default)).Valeur!.NombreCompte);
        Assert.Equal(1, (await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", ctx.Horloge.Maintenant.AddDays(10), default)).Valeur!.NombreCompte);
        ctx.Horloge.Avancer(TimeSpan.FromDays(31));
        Assert.Equal(1, (await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", null, default)).Valeur!.NombreCompte);
    }

    [FactBase]
    public async Task Seuils_reglables_et_motif_ou_compte_inconnu()
    {
        var options = new OptionsPatient { Ouvert = true, Sanctions = { SeuilRappel = 1, SeuilDernierAvertissement = 2, SeuilCloture = 3, BlocageClotureJours = 10 } };
        var ctx = fixture.Nouveau(options);
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        Assert.Equal(SuiteRefus.Rappel, (await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", null, default)).Valeur!.Suite);
        Assert.Equal(SuiteRefus.DernierAvertissement, (await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", null, default)).Valeur!.Suite);
        var cloture = await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", null, default);
        Assert.Equal(SuiteRefus.Cloture, cloture.Valeur!.Suite);
        Assert.Equal(ctx.Horloge.Maintenant.AddDays(10), cloture.Valeur.BloqueJusquau);
        Assert.Equal((400, "motif_inconnu"), Cle(await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "autre", null, default)));
        Assert.Equal((404, "compte_inconnu"), Cle(await ctx.Sanctions.EnregistrerRefusAsync(new string('a', 32), "expiree", null, default)));
    }

    [FactBase]
    public async Task Un_compte_clos_ne_recoit_plus_de_refus()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        await ComptesTests.ClorePar5RefusAsync(ctx, s);
        var r = await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", null, default);
        Assert.Equal((0, SuiteRefus.Aucune), (r.Valeur!.NombreCompte, r.Valeur.Suite));
        Assert.Equal(1L, fixture.Base!.Scalaire<long>("SELECT count(*) FROM blocage_numero b JOIN compte c ON c.telephone_hmac = b.telephone_hmac WHERE c.id = @c", ("c", s.CompteId)));
    }

    [FactBase]
    public async Task Les_refus_comptes_survivent_a_la_suppression_du_compte_et_au_nouveau_compte()
    {
        var ctx = fixture.Nouveau();
        var (_, s, tel) = await ctx.CreerAsync(activer: true);
        for (var i = 0; i < 3; i++) await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", null, default);
        Assert.True((await ctx.Comptes.SupprimerAsync(s, default)).Succes);
        var (_, s2, _) = await ctx.CreerAsync(activer: true, telephone: tel);
        // Repartir de zéro en supprimant son compte est impossible : le 4e refus est bien le 4e
        var r = await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s2), "expiree", null, default);
        Assert.Equal((4, SuiteRefus.DernierAvertissement), (r.Valeur!.NombreCompte, r.Valeur.Suite));
    }

    [FactBase]
    public async Task Les_refus_comptes_ne_gardent_que_la_date_et_le_motif()
    {
        var colonnes = fixture.Base!.Scalaire<string>("SELECT string_agg(column_name, ',' ORDER BY column_name) FROM information_schema.columns WHERE table_name = 'refus_compte'");
        Assert.Equal("id,motif,survenu_le,telephone_hmac", colonnes);
        await Task.CompletedTask;
    }

    [FactBase]
    public async Task Suspension_signalement_confirme_ou_infirme()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, tel) = await ctx.CreerAsync(activer: true);
        Assert.True((await ctx.Sanctions.SuspendreAsync(Pseudo(s), default)).Succes);
        Assert.True((await ctx.Sanctions.SuspendreAsync(Pseudo(s), default)).Succes);   // idempotent
        var suspendu = (await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default))!;
        Assert.Equal(EtatsCompte.Suspendu, suspendu.Etat);
        Assert.Equal(1, (await ctx.Comptes.VueAsync(suspendu, default)).Messages.Count(m => m.Type == "suspension"));
        // Un compte suspendu ne peut pas donner un consentement d'ordonnance
        Assert.Equal(403, (await ctx.Consentements.DonnerAsync(suspendu, "ordonnance", ctx.Options.Textes.VersionOrdonnance, default)).Erreur!.Statut);

        // Infirmé : compte rétabli
        Assert.True((await ctx.Sanctions.RetablirAsync(Pseudo(s), default)).Succes);
        Assert.Equal(EtatsCompte.Actif, (await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default))!.Etat);
        Assert.Equal((409, "etat_incompatible"), Cle(await ctx.Sanctions.RetablirAsync(Pseudo(s), default)));

        // Confirmé : compte clos et numéro bloqué 2 ans
        await ctx.Sanctions.SuspendreAsync(Pseudo(s), default);
        var fin = await ctx.Sanctions.ConfirmerSignalementAsync(Pseudo(s), default);
        Assert.Equal(ctx.Horloge.Maintenant.AddDays(730), fin.Valeur);
        Assert.Equal(EtatsCompte.Clos, (await ctx.Sessions.AuthentifierAsync(cree.JetonSession, default))!.Etat);
        Assert.Equal(423, (await ctx.Comptes.CreerAsync(ctx.Demande(tel), default)).Erreur!.Statut);
        ctx.Horloge.Avancer(TimeSpan.FromDays(729));
        Assert.Equal(423, (await ctx.Comptes.CreerAsync(ctx.Demande(tel), default)).Erreur!.Statut);

        // Révision sur demande : blocage levé, compte rétabli
        Assert.True((await ctx.Sanctions.RetablirAsync(Pseudo(s), default)).Succes);
        Assert.Equal(EtatsCompte.Actif, (await ctx.Depot.CompteParIdAsync(cree.CompteId, default))!.Etat);   // la session a expiré depuis : lecture directe
        Assert.Null(await ctx.Depot.BlocageActifAsync(fixture.Coffre.EmpreinteTelephone("+213" + tel[1..]), ctx.Horloge.Maintenant, default));
    }

    [FactBase]
    public async Task Suspendre_un_compte_clos_ou_inconnu_est_refuse()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        await ComptesTests.ClorePar5RefusAsync(ctx, s);
        Assert.Equal((409, "etat_incompatible"), Cle(await ctx.Sanctions.SuspendreAsync(Pseudo(s), default)));
        Assert.Equal((404, "compte_inconnu"), Cle(await ctx.Sanctions.SuspendreAsync(new string('b', 32), default)));
        Assert.Equal((404, "compte_inconnu"), Cle(await ctx.Sanctions.ConfirmerSignalementAsync(new string('b', 32), default)));
        Assert.Equal((404, "compte_inconnu"), Cle(await ctx.Sanctions.RetablirAsync(new string('b', 32), default)));
    }

    [FactBase]
    public async Task Refus_simultanes_ne_comptent_chacun_qu_une_fois()
    {
        var ctx = fixture.Nouveau();
        var (_, s, _) = await ctx.CreerAsync(activer: true);
        var rs = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", null, default)));
        Assert.Equal(new[] { 1, 2, 3, 4 }, rs.Select(r => r.Valeur!.NombreCompte).Order().ToArray());
    }
}

/// <summary>Entretien : effacements périodiques.</summary>
[Collection("base")]
public class EntretienTests(FixtureBase fixture)
{
    private string Pseudo(LigneSession s) => fixture.Coffre.Pseudonyme(s.CompteId);

    [FactBase]
    public async Task Comptes_jamais_actives_sont_effaces_apres_7_jours()
    {
        var ctx = fixture.Nouveau();
        var (cree, _, _) = await ctx.CreerAsync();
        ctx.Horloge.Avancer(TimeSpan.FromDays(6));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.NotNull(await ctx.Depot.CompteParIdAsync(cree.CompteId, default));
        ctx.Horloge.Avancer(TimeSpan.FromDays(2));
        var r = await ctx.Entretien.ExecuterAsync(default);
        Assert.True(r.ComptesNonActives >= 1);
        Assert.Null(await ctx.Depot.CompteParIdAsync(cree.CompteId, default));
    }

    [FactBase]
    public async Task Compte_actif_est_ferme_apres_2_ans_sans_connexion_avec_un_message_30_jours_avant()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, _) = await ctx.CreerAsync(activer: true);
        ctx.Horloge.Avancer(TimeSpan.FromDays(699));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.DoesNotContain(await ctx.Depot.MessagesAsync(cree.CompteId, 10, default), m => m.Type == "inactivite");

        ctx.Horloge.Avancer(TimeSpan.FromDays(2));   // J+701 : dans les 30 derniers jours
        var r1 = await ctx.Entretien.ExecuterAsync(default);
        Assert.True(r1.Avertis >= 1);
        var message = Assert.Single(await ctx.Depot.MessagesAsync(cree.CompteId, 10, default), m => m.Type == "inactivite");
        Assert.Equal(Chemins.Depart.AddDays(730), message.FinLe);
        await ctx.Entretien.ExecuterAsync(default);   // un seul avertissement
        Assert.Single(await ctx.Depot.MessagesAsync(cree.CompteId, 10, default), m => m.Type == "inactivite");

        // Une connexion remet le compteur à zéro et permet un nouvel avertissement plus tard
        ctx.Horloge.Avancer(TimeSpan.FromDays(1));
        await ctx.Depot.ProlongerSessionAsync(s.SessionId, s.CompteId, ctx.Horloge.Maintenant, ctx.Horloge.Maintenant.AddDays(30), default);
        await ctx.Entretien.ExecuterAsync(default);
        Assert.NotNull(await ctx.Depot.CompteParIdAsync(cree.CompteId, default));

        ctx.Horloge.Avancer(TimeSpan.FromDays(731));
        var r2 = await ctx.Entretien.ExecuterAsync(default);
        Assert.True(r2.ComptesInactifs >= 1);
        Assert.Null(await ctx.Depot.CompteParIdAsync(cree.CompteId, default));
    }

    [FactBase]
    public async Task Sessions_et_codes_perimes_sont_effaces()
    {
        var ctx = fixture.Nouveau();
        var (cree, _, _) = await ctx.CreerAsync(activer: true);
        ctx.Horloge.Avancer(TimeSpan.FromDays(32));
        var r = await ctx.Entretien.ExecuterAsync(default);
        Assert.True(r.Sessions >= 1);
        Assert.True(r.Activations >= 1);
        Assert.Equal(0L, fixture.Base!.Scalaire<long>("SELECT count(*) FROM session WHERE compte_id = @c", ("c", cree.CompteId)));
        Assert.Equal(0L, fixture.Base.Scalaire<long>("SELECT count(*) FROM activation WHERE compte_id = @c", ("c", cree.CompteId)));
        Assert.NotNull(await ctx.Depot.CompteParIdAsync(cree.CompteId, default));
    }

    [FactBase]
    public async Task Fin_de_cloture_efface_le_compte_clos_la_trace_des_refus_et_le_blocage()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, tel) = await ctx.CreerAsync(activer: true);
        await ComptesTests.ClorePar5RefusAsync(ctx, s);
        var empreinte = fixture.Coffre.EmpreinteTelephone("+213" + tel[1..]);
        var refus = "SELECT count(*) FROM refus_compte WHERE telephone_hmac = @h";

        // Pendant la clôture : la trace des refus est gardée même hors période de 30 jours
        ctx.Horloge.Avancer(TimeSpan.FromDays(200));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.Equal(5L, fixture.Base!.Scalaire<long>(refus, ("h", empreinte)));
        Assert.NotNull(await ctx.Depot.CompteParIdAsync(cree.CompteId, default));

        // À la fin : tout est effacé et le numéro est libre
        ctx.Horloge.Avancer(TimeSpan.FromDays(166));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.Null(await ctx.Depot.CompteParIdAsync(cree.CompteId, default));
        Assert.Equal(0L, fixture.Base.Scalaire<long>(refus, ("h", empreinte)));
        Assert.Equal(0L, fixture.Base.Scalaire<long>("SELECT count(*) FROM blocage_numero WHERE telephone_hmac = @h", ("h", empreinte)));
        Assert.True((await ctx.Comptes.CreerAsync(ctx.Demande(tel), default)).Succes);
    }

    [FactBase]
    public async Task Refus_hors_periode_sans_cloture_sont_effaces()
    {
        var ctx = fixture.Nouveau();
        var (_, s, tel) = await ctx.CreerAsync(activer: true);
        await ctx.Sanctions.EnregistrerRefusAsync(Pseudo(s), "expiree", null, default);
        var empreinte = fixture.Coffre.EmpreinteTelephone("+213" + tel[1..]);
        ctx.Horloge.Avancer(TimeSpan.FromDays(29));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.Equal(1L, fixture.Base!.Scalaire<long>("SELECT count(*) FROM refus_compte WHERE telephone_hmac = @h", ("h", empreinte)));
        ctx.Horloge.Avancer(TimeSpan.FromDays(2));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.Equal(0L, fixture.Base.Scalaire<long>("SELECT count(*) FROM refus_compte WHERE telephone_hmac = @h", ("h", empreinte)));
    }

    [FactBase]
    public async Task Compte_suspendu_n_est_jamais_efface_par_l_entretien()
    {
        var ctx = fixture.Nouveau();
        var (cree, s, _) = await ctx.CreerAsync(activer: true);
        await ctx.Sanctions.SuspendreAsync(Pseudo(s), default);
        ctx.Horloge.Avancer(TimeSpan.FromDays(1000));
        await ctx.Entretien.ExecuterAsync(default);
        Assert.NotNull(await ctx.Depot.CompteParIdAsync(cree.CompteId, default));
    }
}
