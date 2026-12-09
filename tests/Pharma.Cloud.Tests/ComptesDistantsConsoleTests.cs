using Npgsql;
using Pharma.Cloud.Api;
using Pharma.Cloud.Api.Comptes;
using BaseCentraleJetable = Pharma.Cloud.Tests.DescendantsMutuV1Tests.BaseCentraleJetable;

namespace Pharma.Cloud.Tests;

/// <summary>Lots S7.1 et S7.2a : commandes console des comptes distants (scripts centraux 030 et 032).</summary>
public class ComptesDistantsConsoleTests
{
    [Fact]
    public void Commandes_reconnues_et_arguments_controles()
    {
        foreach (var c in new[] { "--creer-compte-editeur", "--creer-compte-titulaire", "--code-rattachement", "--comptes-distants", "--desactiver-compte", "--deverrouiller-compte" })
            Assert.True(ConsoleAdministration.Concerne([c]));
        Assert.Equal(("editeur.dev", "Éditeur", (string?)null, (string?)"e@exemple.org"),
            ComptesDistantsAdministration.LireCreation(["--creer-compte-editeur", "Editeur.Dev", "--nom", " Éditeur ", "--email", "e@exemple.org"]));
        Assert.Equal("+213555000001", ComptesDistantsAdministration.LireCreation(["--creer-compte-editeur", "a.b.c", "--nom", "A", "--telephone", "+213 555 000 001"]).Telephone);
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.LireCreation(["--creer-compte-editeur", "ab", "--nom", "A", "--email", "e@exemple.org"]));
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.LireCreation(["--creer-compte-editeur", "a.b.c", "--email", "e@exemple.org"]));
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.LireCreation(["--creer-compte-editeur", "a.b.c", "--nom", "A"]));
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.LireCreation(["--creer-compte-editeur", "a.b.c", "--nom", "A", "--telephone", "12"]));
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.LireCreation(["--creer-compte-editeur", "a.b.c", "--nom", "A", "--email", "pas une adresse"]));
    }

    [FactBaseCentrale]
    public async Task Creation_liste_desactivation_et_deblocage_sur_une_base_jetable()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var sortie = new StringWriter();
        Assert.Equal(0, await ComptesDistantsAdministration.ExecuterAsync(db, ["--creer-compte-editeur", "editeur.console", "--nom", "Éditeur console", "--email", "c@exemple.org"], sortie));
        var provisoire = sortie.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Last();
        Assert.Equal(16, provisoire.Length);
        await using (var cmd = db.CreateCommand("SELECT empreinte_mot_de_passe, mot_de_passe_provisoire, role FROM compte_distant WHERE identifiant = 'editeur.console'"))
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            Assert.True(await r.ReadAsync());
            Assert.StartsWith("$2", r.GetString(0));
            Assert.True(BCrypt.Net.BCrypt.Verify(provisoire, r.GetString(0)));
            Assert.True(r.GetBoolean(1));
            Assert.Equal("editeur", r.GetString(2));
        }
        await Assert.ThrowsAsync<ArgumentException>(() => ComptesDistantsAdministration.ExecuterAsync(db,
            ["--creer-compte-editeur", "editeur.console", "--nom", "Doublon", "--email", "d@exemple.org"], new StringWriter()));

        sortie = new StringWriter();
        await ComptesDistantsAdministration.ExecuterAsync(db, ["--comptes-distants"], sortie);
        Assert.Contains("editeur.console", sortie.ToString());
        Assert.DoesNotContain("$2", sortie.ToString());
        Assert.DoesNotContain("c@exemple.org", sortie.ToString());

        await using (var cmd = db.CreateCommand("UPDATE compte_distant SET verrouille_jusqu_au = now() + interval '1 hour', echecs = 3 WHERE identifiant = 'editeur.console'"))
            await cmd.ExecuteNonQueryAsync();
        Assert.Equal(0, await ComptesDistantsAdministration.ExecuterAsync(db, ["--deverrouiller-compte", "editeur.console"], new StringWriter()));
        Assert.Equal(0, await ComptesDistantsAdministration.ExecuterAsync(db, ["--desactiver-compte", "editeur.console"], new StringWriter()));
        Assert.Equal(1, await ComptesDistantsAdministration.ExecuterAsync(db, ["--desactiver-compte", "editeur.console"], new StringWriter()));
        await using (var cmd = db.CreateCommand("SELECT actif::text || '|' || (verrouille_jusqu_au IS NULL)::text FROM compte_distant WHERE identifiant = 'editeur.console'"))
            Assert.Equal("false|true", await cmd.ExecuteScalarAsync());
        // Journal des accès : création, déblocage, désactivation, sans identifiant
        await using (var cmd = db.CreateCommand("SELECT string_agg(evenement || ':' || coalesce(objet, ''), ',' ORDER BY id) FROM journal_acces_distant"))
            Assert.Equal("compte_cree:console:editeur,compte_deverrouille:console,compte_desactive:console", await cmd.ExecuteScalarAsync());
    }

    [Fact]
    public void Arguments_du_titulaire_et_du_code_de_rattachement_controles()
    {
        var officine = Guid.NewGuid();
        Assert.Equal(("titulaire.dev", officine, "Mme Essai"),
            ComptesDistantsAdministration.LireCodeRattachement(["--code-rattachement", "Titulaire.Dev", officine.ToString(), "--auteur", " Mme Essai "]));
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.LireCodeRattachement(["--code-rattachement", "titulaire.dev", officine.ToString()]));
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.LireCodeRattachement(["--code-rattachement", "titulaire.dev", "pas-un-uuid", "--auteur", "A"]));
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.LireCodeRattachement(["--code-rattachement", "--auteur", "A"]));
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.Auteur(["--creer-compte-titulaire", "t.a", "--auteur", new string('a', 101)]));
        Assert.Equal("Essai", ComptesDistantsAdministration.Auteur(["--creer-compte-titulaire", "t.a", "--auteur", "Essai"]));
    }

    [FactBaseCentrale]
    public async Task Titulaire_et_code_de_rattachement_sur_une_base_jetable_puis_tests_sql_030_a_037()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        // Sans --auteur : refus, rien n'est créé
        await Assert.ThrowsAsync<ArgumentException>(() => ComptesDistantsAdministration.ExecuterAsync(db,
            ["--creer-compte-titulaire", "titulaire.console", "--nom", "Titulaire console", "--email", "t@exemple.org"], new StringWriter()));
        var sortie = new StringWriter();
        Assert.Equal(0, await ComptesDistantsAdministration.ExecuterAsync(db,
            ["--creer-compte-titulaire", "titulaire.console", "--nom", "Titulaire console", "--email", "t@exemple.org", "--auteur", "Auteur essai"], sortie));
        var provisoire = sortie.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Last();
        Assert.Equal(16, provisoire.Length);
        Assert.Contains("Compte titulaire", sortie.ToString());
        await using (var cmd = db.CreateCommand("SELECT role || '|' || cree_par FROM compte_distant WHERE identifiant = 'titulaire.console'"))
            Assert.Equal("titulaire|Auteur essai", await cmd.ExecuteScalarAsync());

        Guid officine;
        await using (var cmd = db.CreateCommand("INSERT INTO officine (libelle) VALUES ('Officine console') RETURNING id"))
            officine = (Guid)(await cmd.ExecuteScalarAsync())!;
        sortie = new StringWriter();
        Assert.Equal(0, await ComptesDistantsAdministration.ExecuterAsync(db, ["--code-rattachement", "titulaire.console", officine.ToString(), "--auteur", "Auteur essai"], sortie));
        var code = sortie.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Last();
        Assert.Matches("^[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}$", code);
        // Empreinte seule en base, jamais le code ; 30 minutes ; journaux
        await using (var cmd = db.CreateCommand("SELECT empreinte_code FROM code_rattachement WHERE officine_id = $1"))
        {
            cmd.Parameters.AddWithValue(officine);
            Assert.Equal(Pharma.Shared.ComptesDistants.EmpreinteCodeRattachement(code), await cmd.ExecuteScalarAsync());
        }
        await using (var cmd = db.CreateCommand("""
            SELECT count(*) FROM journal_securite WHERE detail LIKE '%' || $1 || '%' OR detail LIKE '%' || replace($1, '-', '') || '%'
            """))
        {
            cmd.Parameters.AddWithValue(code);
            Assert.Equal(0L, await cmd.ExecuteScalarAsync());
        }
        await using (var cmd = db.CreateCommand("SELECT string_agg(evenement || ':' || coalesce(objet, ''), ',' ORDER BY id) FROM journal_acces_distant"))
            Assert.Equal("compte_cree:console:titulaire,code_rattachement_cree:console", await cmd.ExecuteScalarAsync());
        // Refus : éditeur, officine inconnue
        Assert.Equal(0, await ComptesDistantsAdministration.ExecuterAsync(db, ["--creer-compte-editeur", "editeur.console2", "--nom", "Éditeur", "--email", "e@exemple.org"], new StringWriter()));
        sortie = new StringWriter();
        Assert.Equal(1, await ComptesDistantsAdministration.ExecuterAsync(db, ["--code-rattachement", "editeur.console2", officine.ToString(), "--auteur", "A"], sortie));
        Assert.Contains("n'est pas un compte titulaire", sortie.ToString());
        Assert.Equal(1, await ComptesDistantsAdministration.ExecuterAsync(db, ["--code-rattachement", "titulaire.console", Guid.NewGuid().ToString(), "--auteur", "A"], new StringWriter()));

        // Tests SQL des écrans (transaction annulée) sur la même base : 030 à 069, 074 à 081, 083 à 090, 102
        foreach (var t in new[] { "030_comptes_distants_tests.sql", "031_ecrans_editeur_tests.sql", "032_ecrans_titulaire_tests.sql", "033_code_rattachement_poste_tests.sql",
                     "034_titulaire_multi_officines_ordres_tests.sql", "035_reglages_communs_titulaire_tests.sql",
                     "036_lignes_absentes_ecrans_tests.sql", "037_envoi_codes_reglage_tests.sql",
                     "038_remise_mot_de_passe_retrait_message_tests.sql", "039_creation_compte_ecran_tests.sql",
                     "040_import_comptes_duree_provisoire_tests.sql", "041_delai_provisoire_comptes_anterieurs_tests.sql",
                     "042_deconnexion_motif_inactivite_tests.sql", "043_regles_rattachement_ordres_central_tests.sql",
                     "044_ordre_activation_offre_tests.sql", "045_reseau_disponibilite_tests.sql", "046_reseau_groupe_tests.sql",
                     "047_reseau_charte_reseaux_defaut_tests.sql", "048_reseau_sans_gps_tests.sql", "049_reseau_entraide_tests.sql", "050_ref_commune_position_tests.sql",
                     "051_referentiels_ecarts_tests.sql", "052_ecrans_editeur_reseau_tests.sql",
                     "053_reseau_votes_plaintes_sanctions_tests.sql", "054_ref_wilayas_orthographe_jo_tests.sql", "055_droit_reseaux_tests.sql",
                     "056_resume_reseaux_titulaire_tests.sql", "057_charte_lecture_obligatoire_tests.sql",
                     "058_reseau_corrections_groupe_entraide_tests.sql",
                     "059_reseau_corrections_votes_plaintes_tests.sql", "060_reseau_groupe_confirme_faute_grave_tests.sql",
                     "061_reseau_poste_mes_reseaux_tests.sql", "062_reseau_rs4_zone_entraide_tests.sql",
                     "063_pharmacies_de_garde_tests.sql", "064_gardes_import_liste_officielle_tests.sql", "065_code_autre_action_tests.sql", "066_reseau_exceptions_poste_tests.sql",
                     "067_reseau_recherche_cascade_tests.sql", "068_reseau_recherche_detenteurs_tests.sql",
                     "069_reseau_journal_consultations_tests.sql", "074_reseau_votes_objet_demandeur_tests.sql", "075_reseau_adresse_regle_unique_tests.sql",
                     "076_reseau_appartenance_seule_tests.sql", "077_reseau_sans_reciprocite_retiree_tests.sql", "078_charte_v2_sans_reciprocite_tests.sql",
                     "079_charte_v2_articles_5_et_9_tests.sql", "080_vitrine_publique_tests.sql", "081_referentiel_commune_1384_espace_tests.sql", "083_vitrine_ecrans_exclusions_cles_tests.sql", "084_vitrine_diffusion_tests.sql", "085_vitrine_mentions_tests.sql", "086_derniers_numeros_jamais_purges_tests.sql", "087_ref_wilaya_nom_arabe_tests.sql", "088_vitrine_alerte_cle_secours_tests.sql", "089_filtres_listes_ecrans_tests.sql", "090_ecrans_wilayas_nom_tests.sql",
                     "102_materiel_fournisseurs_catalogue_tests.sql", "103_materiel_commandes_tests.sql", "104_materiel_marques_modeles_tests.sql", "105_materiel_parc_garanties_tests.sql", "106_materiel_interventions_tests.sql", "107_materiel_droit_prix_achat_tests.sql",
                     "108_materiel_demandes_poste_tests.sql", "109_demandes_entre_officines_tests.sql" })
            base_.Rejouer(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "tests", t));
    }

    [Fact]
    public void Contact_compte_arguments_controles()
    {
        Assert.Equal(("editeur.x", "n@exemple.org", (string?)null, "installateur"),
            ComptesDistantsAdministration.LireContact(["--contact-compte", "editeur.x", "--email", "n@exemple.org", "--auteur", "installateur"]));
        Assert.Equal(("editeur.x", "", "0555000099", "a"),
            ComptesDistantsAdministration.LireContact(["--contact-compte", "editeur.x", "--email", "-", "--telephone", "0555 000 099", "--auteur", "a"]));
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.LireContact(["--contact-compte", "editeur.x", "--auteur", "a"]));
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.LireContact(["--contact-compte", "editeur.x", "--email", "pas-une-adresse", "--auteur", "a"]));
        Assert.Throws<ArgumentException>(() => ComptesDistantsAdministration.LireContact(["--contact-compte", "editeur.x", "--email", "n@exemple.org"]));
    }

    [FactBaseCentrale]
    public async Task Contact_compte_change_sur_le_serveur_sans_adresse_au_journal()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var sortie = new StringWriter();
        Assert.Equal(0, await ComptesDistantsAdministration.ExecuterAsync(db, ["--creer-compte-editeur", "editeur.contact", "--nom", "Éditeur contact", "--email", "ancien@exemple.org"], sortie));

        Assert.Equal(0, await ComptesDistantsAdministration.ExecuterAsync(db, ["--contact-compte", "editeur.contact", "--email", "nouveau@exemple.org", "--auteur", "installateur"], sortie));
        async Task<string> Contact()
        {
            await using var cmd = db.CreateCommand("SELECT coalesce(email, '-') || '|' || coalesce(telephone, '-') FROM compte_distant WHERE identifiant = 'editeur.contact'");
            return (string)(await cmd.ExecuteScalarAsync())!;
        }
        Assert.Equal("nouveau@exemple.org|-", await Contact());

        // Aucun contact restant : refusé, rien ne change ; avec un téléphone, l'e-mail peut être retiré
        Assert.Equal(1, await ComptesDistantsAdministration.ExecuterAsync(db, ["--contact-compte", "editeur.contact", "--email", "-", "--auteur", "installateur"], sortie));
        Assert.Equal("nouveau@exemple.org|-", await Contact());
        Assert.Equal(0, await ComptesDistantsAdministration.ExecuterAsync(db, ["--contact-compte", "editeur.contact", "--telephone", "0555000099", "--email", "-", "--auteur", "installateur"], sortie));
        Assert.Equal("-|0555000099", await Contact());
        Assert.Equal(1, await ComptesDistantsAdministration.ExecuterAsync(db, ["--contact-compte", "inconnu.x", "--email", "a@exemple.org", "--auteur", "installateur"], sortie));

        // Journaux : jamais l'adresse ni le numéro ; journal des accès toujours chaîné
        await using (var cmd = db.CreateCommand("""
            SELECT (SELECT count(*) FROM journal_securite WHERE evenement = 'compte_contact_modifie' AND (detail LIKE '%@%' OR detail LIKE '%0555000099%'))
                 + (SELECT count(*) FROM journal_acces_distant WHERE evenement = 'compte_contact_modifie' AND (objet LIKE '%@%' OR objet LIKE '%0555000099%'))
            """))
            Assert.Equal(0L, await cmd.ExecuteScalarAsync());
        await using (var cmd = db.CreateCommand("SELECT count(*) FROM journal_securite WHERE evenement = 'compte_contact_modifie' AND detail LIKE 'console (installateur)%'"))
            Assert.Equal(2L, await cmd.ExecuteScalarAsync());
        await using (var cmd = db.CreateCommand("SELECT premiere_rupture FROM cloud_ecran_verifier_journal_acces()"))
            Assert.Equal(DBNull.Value, await cmd.ExecuteScalarAsync());
    }
}
