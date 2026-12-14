using Npgsql;
using BaseCentraleJetable = Pharma.Cloud.Tests.DescendantsMutuV1Tests.BaseCentraleJetable;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Rejeu des scripts centraux (database/migration/cloud/NNN_*.sql) : après une installation complète, repasser tous les scripts un par un, dans l'ordre,
/// ne doit rien changer (définitions des fonctions du schéma public, déclencheurs et leurs fonctions, contraintes, droits d'exécution).
/// Garde-fou contre le retour d'une ancienne définition (gardes « DO $rejeu$ » des scripts anciens). Base centrale JETABLE
/// « pharmacie_cloud_jetable_m11_… », supprimée à la fin ; sans serveur PostgreSQL joignable, sans psql ou sans droit CREATEDB, le test ne fait rien.
/// </summary>
public class RejeuScriptsCentrauxTests
{
    /// <summary>
    /// Empreinte de l'état : fonctions (md5 de la définition), déclencheurs (table, nom, fonction appelée ; partitions de lot_recu et, depuis le
    /// script 069, partitions quotidiennes du journal reseau_consultation_detail exclues : leur liste suit la date du jour),
    /// contraintes (md5 de la définition), droits d'exécution des fonctions (dont ceux des écrans, scripts 030 à 032, rôle pharma_cloud_ecrans)
    /// et droits par colonnes (script 029, rôle pharma_cloud_etat).
    /// </summary>
    private const string Empreinte = """
        SELECT 'f', p.oid::regprocedure::text, md5(pg_get_functiondef(p.oid)) FROM pg_proc p
          WHERE p.pronamespace = 'public'::regnamespace AND p.prokind IN ('f', 'p')
        UNION ALL SELECT 't', t.tgrelid::regclass::text || '.' || t.tgname, t.tgfoid::regproc::text FROM pg_trigger t
          WHERE NOT t.tgisinternal AND t.tgrelid::regclass::text !~ '^(lot_recu_|reseau_consultation_detail_)'
        UNION ALL SELECT 'c', conrelid::regclass::text || '.' || conname, md5(pg_get_constraintdef(oid)) FROM pg_constraint
          WHERE connamespace = 'public'::regnamespace AND conrelid::regclass::text !~ '^(lot_recu_|reseau_consultation_detail_)'
        UNION ALL SELECT 'a', p.oid::regprocedure::text, coalesce(p.proacl::text, '') FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
        UNION ALL SELECT 'g', a.attrelid::regclass::text || '.' || a.attname, a.attacl::text FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid
          WHERE c.relnamespace = 'public'::regnamespace AND a.attacl IS NOT NULL AND c.relname !~ '^(lot_recu_|reseau_consultation_detail_)'
        ORDER BY 1, 2, 3
        """;

    [FactBaseCentrale]
    public async Task Rejouer_tous_les_scripts_un_par_un_ne_change_aucune_definition()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        var avant = await Lire(db, ct);
        Assert.True(avant.Count > 200, $"empreinte trop courte ({avant.Count} lignes) : la requête ne lit pas la base");

        var scripts = Directory.GetFiles(Path.Combine(Depot.Racine(), "database", "migration", "cloud"), "???_*.sql").Order(StringComparer.Ordinal).ToList();
        Assert.True(scripts.Count >= 32, $"scripts attendus : au moins 32, trouvés {scripts.Count}");
        foreach (var script in scripts) base_.Rejouer(script);

        var apres = await Lire(db, ct);
        var ecarts = avant.Except(apres).Concat(apres.Except(avant)).Distinct().Order(StringComparer.Ordinal).Take(10).ToList();
        Assert.True(ecarts.Count == 0, "Écarts après rejeu complet : " + string.Join(" | ", ecarts));
    }

    [FactBaseCentrale]
    public async Task Rejouer_le_040_seul_apres_le_041_ne_ramene_pas_l_ancienne_echeance_du_provisoire()
    {
        // Revue du 2026-11-23 : le 040 redéfinissait cloud_compte_provisoire_echeance sans garde (le 041 la remplace)
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        var avant = await Lire(db, ct);
        base_.Rejouer(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "040_import_comptes_duree_provisoire.sql"));
        var apres = await Lire(db, ct);
        var ecarts = avant.Except(apres).Concat(apres.Except(avant)).Distinct().Order(StringComparer.Ordinal).Take(10).ToList();
        Assert.True(ecarts.Count == 0, "Écarts après rejeu du 040 seul : " + string.Join(" | ", ecarts));
        await using var cmd = db.CreateCommand("SELECT pg_get_functiondef('cloud_compte_provisoire_echeance(timestamptz, timestamptz)'::regprocedure)");
        Assert.Contains("provisoire_controle_depuis", (string)(await cmd.ExecuteScalarAsync(ct))!);
    }

    [Fact]
    public async Task Rejouer_seul_un_ancien_script_des_reseaux_ne_ramene_aucune_ancienne_definition()
    {
        // Revue du 2026-11-29 : 046, 047, 049 et 051 redéfinissaient sans garde des fonctions remplacées plus tard (058 à 060, 053, 055)
        using var base_ = BaseCentraleJetable.Creer();
        if (base_ is null) return;
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        var avant = await Lire(db, ct);
        foreach (var nom in new[] { "046_reseau_groupe.sql", "047_reseau_charte_reseaux_defaut.sql", "049_reseau_entraide.sql", "051_referentiels_ecarts.sql", "031_ecrans_editeur.sql", "052_ecrans_editeur_reseau.sql", "053_reseau_votes_plaintes_sanctions.sql", "057_charte_lecture_obligatoire.sql", "058_reseau_corrections_groupe_entraide.sql", "059_reseau_corrections_votes_plaintes.sql" })
        {
            base_.Rejouer(Path.Combine(Depot.Racine(), "database", "migration", "cloud", nom));
            var apres = await Lire(db, ct);
            var ecarts = avant.Except(apres).Concat(apres.Except(avant)).Distinct().Order(StringComparer.Ordinal).Take(10).ToList();
            Assert.True(ecarts.Count == 0, $"Écarts après rejeu de {nom} seul : " + string.Join(" | ", ecarts));
        }
    }

    [FactBaseCentrale]
    public async Task Rejouer_seul_012_022_023_ou_027_apres_le_070_garde_la_reprise_a_l_ancre_de_conservation()
    {
        // Script 070 (2026-11-30) : redéfinit des fonctions de 012, 022, 023 et 027 ; leurs gardes de rejeu (marqueur cloud_journal_ancre) les gardent
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        var avant = await Lire(db, ct);
        foreach (var nom in new[] { "012_verification_integrite_central.sql", "022_integrite_restauration_tables.sql", "023_integrite_verification_branches.sql",
                                    "027_depart_effacement_elements_techniques.sql" })
        {
            base_.Rejouer(Path.Combine(Depot.Racine(), "database", "migration", "cloud", nom));
            var apres = await Lire(db, ct);
            var ecarts = avant.Except(apres).Concat(apres.Except(avant)).Distinct().Order(StringComparer.Ordinal).Take(10).ToList();
            Assert.True(ecarts.Count == 0, $"Écarts après rejeu de {nom} seul : " + string.Join(" | ", ecarts));
        }
        await using var cmd = db.CreateCommand("""
            SELECT pg_get_functiondef('cloud_integrite_verifier_chaine_lineaire(text, text, boolean, interval)'::regprocedure) LIKE '%cloud_journal_ancre_de%'
               AND pg_get_functiondef('cloud_integrite_ajout_seul()'::regprocedure) LIKE '%cloud_journal_purge_permise%'
               AND pg_get_functiondef('cloud_integrite_verifier_tickets(boolean, interval)'::regprocedure) LIKE '%cloud_journal_ancre%'
               AND 'cloud_journal_ancre' = ANY (cloud_effacement_tables_techniques())
            """);
        Assert.Equal(true, await cmd.ExecuteScalarAsync(ct));
    }

    [FactBaseCentrale]
    public async Task Rejouer_seul_020_024_027_ou_070_apres_le_071_garde_les_definitions_de_conservation_des_tables_miroir()
    {
        // Script 071 (2026-11-30) : redéfinit des fonctions de 020, 024 et 070 ; leurs gardes de rejeu (marqueur cloud_miroir_ancre) les gardent
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        var avant = await Lire(db, ct);
        foreach (var nom in new[] { "020_restauration_officine_archive.sql", "024_dernier_ticket_officine.sql", "027_depart_effacement_elements_techniques.sql",
                                    "070_conservation_journaux_chaines.sql", "012_verification_integrite_central.sql" })
        {
            base_.Rejouer(Path.Combine(Depot.Racine(), "database", "migration", "cloud", nom));
            var apres = await Lire(db, ct);
            var ecarts = avant.Except(apres).Concat(apres.Except(avant)).Distinct().Order(StringComparer.Ordinal).Take(10).ToList();
            Assert.True(ecarts.Count == 0, $"Écarts après rejeu de {nom} seul : " + string.Join(" | ", ecarts));
        }
        await using var cmd = db.CreateCommand("""
            SELECT pg_get_functiondef('cloud_maximums_officine()'::regprocedure) LIKE '%cloud_miroir_ancre%'
               AND pg_get_functiondef((CASE WHEN to_regclass('public.cloud_numero_emis') IS NULL THEN 'cloud_dernier_ticket()' ELSE 'cloud_ticket_lu()' END)::regprocedure) LIKE '%cloud_miroir_ancre%'
               AND pg_get_functiondef('cloud_integrite_verifier_tickets(boolean, interval)'::regprocedure) LIKE '%cloud_miroir_ancre%'
               AND pg_get_functiondef('cloud_journal_purger_audit(uuid, timestamptz, integer)'::regprocedure) ~ 'set_config\(''cloud\.journal_purge''.*DELETE FROM journal_audit'
               AND 'cloud_miroir_ancre' = ANY (cloud_effacement_tables_techniques())
            """);
        Assert.Equal(true, await cmd.ExecuteScalarAsync(ct));
    }

    [FactBaseCentrale]
    public async Task Rejouer_seul_070_ou_071_apres_le_073_garde_les_regles_de_conservation_du_073()
    {
        // Script 073 (2026-11-30) : redéfinit une fonction du 070 et quatre du 071, change des règles du catalogue du 071 (registre gardé,
        // paiements sans vente, remises, ruptures) ; leurs gardes de rejeu (marqueur cloud_conservation_miroir.ordre_sans_mere) les gardent
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        var avant = await Lire(db, ct);
        foreach (var nom in new[] { "070_conservation_journaux_chaines.sql", "071_conservation_tables_miroir.sql" })
        {
            base_.Rejouer(Path.Combine(Depot.Racine(), "database", "migration", "cloud", nom));
            var apres = await Lire(db, ct);
            var ecarts = avant.Except(apres).Concat(apres.Except(avant)).Distinct().Order(StringComparer.Ordinal).Take(10).ToList();
            Assert.True(ecarts.Count == 0, $"Écarts après rejeu de {nom} seul : " + string.Join(" | ", ecarts));
        }
        await using var cmd = db.CreateCommand("""
            SELECT (SELECT string_agg(nom_table || ':' || regle, ',' ORDER BY nom_table) FROM cloud_conservation_miroir
                    WHERE nom_table IN ('registre_psychotrope', 'journal_registre_psychotrope', 'remise_automatique', 'rupture_grossiste'))
                   = 'journal_registre_psychotrope:garde,registre_psychotrope:garde,remise_automatique:mere,rupture_grossiste:mere'
               AND (SELECT ordre_sans_mere FROM cloud_conservation_miroir WHERE nom_table = 'paiement') = 35
               AND NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = 'registre_psychotrope'::regclass AND tgname = 'trg_cloud_miroir_renvoi_filtre')
               AND pg_get_functiondef('cloud_journal_purge_borne(uuid, text, text, bigint)'::regprocedure) LIKE '%cloud_conservation_miroir%'
               AND pg_get_functiondef('cloud_miroir_regle(text)'::regprocedure) LIKE '%rupture_grossiste%'
            """);
        Assert.Equal(true, await cmd.ExecuteScalarAsync(ct));
    }
    [FactBaseCentrale]
    public async Task Rejouer_seul_024_027_070_071_ou_072_apres_le_086_garde_la_table_des_derniers_numeros_emis()
    {
        // Script 086 (2026-12-01) : redéfinit cloud_derniers_numeros (072), cloud_dernier_ticket (071) et la liste d'effacement (071) ;
        // leurs gardes de rejeu (marqueur : table cloud_numero_emis) les gardent
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        var avant = await Lire(db, ct);
        foreach (var nom in new[] { "072_derniers_numeros_officine.sql", "071_conservation_tables_miroir.sql", "070_conservation_journaux_chaines.sql",
                                    "027_depart_effacement_elements_techniques.sql", "024_dernier_ticket_officine.sql", "086_derniers_numeros_jamais_purges.sql" })
        {
            base_.Rejouer(Path.Combine(Depot.Racine(), "database", "migration", "cloud", nom));
            var apres = await Lire(db, ct);
            var ecarts = avant.Except(apres).Concat(apres.Except(avant)).Distinct().Order(StringComparer.Ordinal).Take(10).ToList();
            Assert.True(ecarts.Count == 0, $"Écarts après rejeu de {nom} seul : " + string.Join(" | ", ecarts));
        }
        await using var cmd = db.CreateCommand("""
            SELECT pg_get_functiondef('cloud_derniers_numeros()'::regprocedure) LIKE '%cloud_numero_emis%'
               AND pg_get_functiondef('cloud_dernier_ticket()'::regprocedure) LIKE '%cloud_numero_emis%'
               AND 'cloud_numero_emis' = ANY (cloud_effacement_tables_techniques())
               AND NOT EXISTS (SELECT 1 FROM cloud_conservation_miroir WHERE nom_table = 'cloud_numero_emis')
            """);
        Assert.Equal(true, await cmd.ExecuteScalarAsync(ct));
    }

    [FactBaseCentrale]
    public async Task Rejouer_seul_053_059_062_ou_063_apres_le_075_garde_les_votes_lisibles_et_la_regle_unique_de_l_adresse()
    {
        // Scripts 074 (votes : objet, demandeur masqué, faits) et 075 (adresse jamais tronquée), 2026-11-30 : gardes de rejeu dans 059, 062 et 063
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        var avant = await Lire(db, ct);
        foreach (var nom in new[] { "053_reseau_votes_plaintes_sanctions.sql", "059_reseau_corrections_votes_plaintes.sql", "062_reseau_rs4_zone_entraide.sql",
                                    "063_pharmacies_de_garde.sql" })
        {
            base_.Rejouer(Path.Combine(Depot.Racine(), "database", "migration", "cloud", nom));
            var apres = await Lire(db, ct);
            var ecarts = avant.Except(apres).Concat(apres.Except(avant)).Distinct().Order(StringComparer.Ordinal).Take(10).ToList();
            Assert.True(ecarts.Count == 0, $"Écarts après rejeu de {nom} seul : " + string.Join(" | ", ecarts));
        }
        await using var cmd = db.CreateCommand("""
            SELECT pg_get_functiondef('cloud_ecran_titulaire_reseau_votes(text, uuid)'::regprocedure) LIKE '%cloud_reseau_vote_faits%'
               AND pg_get_functiondef('cloud_reseau_pharmacie_adresse_change()'::regprocedure) LIKE '%cloud_reseau_adresse_appliquer%'
               AND pg_get_functiondef('cloud_garde_pharmacie_change()'::regprocedure) LIKE '%cloud_reseau_adresse_appliquer%'
            """);
        Assert.Equal(true, await cmd.ExecuteScalarAsync(ct));
    }

    [FactBaseCentrale]
    public async Task Rejouer_seul_047_055_056_ou_057_apres_le_078_garde_la_charte_version_2_sans_nouvelle_signature()
    {
        // Script 078 (2026-11-30) : redéfinit des fonctions du 047/055, du 056 et du 057 ; gardes de rejeu (marqueur « Script 078 ») dans 056 et 057.
        // Script 079 (2026-11-30) : articles 5 et 9 de la version 2 corrigés ; rejouer le 078 ou le 079 ne change pas le texte
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        var avant = await Lire(db, ct);
        foreach (var nom in new[] { "047_reseau_charte_reseaux_defaut.sql", "055_droit_reseaux.sql", "056_resume_reseaux_titulaire.sql", "057_charte_lecture_obligatoire.sql",
                                    "078_charte_v2_sans_reciprocite.sql", "079_charte_v2_articles_5_et_9.sql" })
        {
            base_.Rejouer(Path.Combine(Depot.Racine(), "database", "migration", "cloud", nom));
            var apres = await Lire(db, ct);
            var ecarts = avant.Except(apres).Concat(apres.Except(avant)).Distinct().Order(StringComparer.Ordinal).Take(10).ToList();
            Assert.True(ecarts.Count == 0, $"Écarts après rejeu de {nom} seul : " + string.Join(" | ", ecarts));
        }
        await using var cmd = db.CreateCommand("""
            SELECT pg_get_functiondef('cloud_charte_signature_conforme(uuid, integer)'::regprocedure) LIKE '%cloud_charte_version_exigee%'
               AND pg_get_functiondef('cloud_ecran_titulaire_charte_lire(text, uuid, integer, integer)'::regprocedure) LIKE '%cloud_charte_signature_affichee%'
               AND pg_get_functiondef('cloud_ecran_titulaire_reseaux_resume(text)'::regprocedure) LIKE '%charte_version_signee%'
               AND (SELECT count(*) FROM reseau_charte) = 2
               AND (SELECT strpos(texte, 'réciprocité') = 0 AND strpos(texte, 'si elle ne fait qu''en retirer, aucune nouvelle signature n''est exigée.') > 0
                    FROM reseau_charte WHERE version = 2)
            """);
        Assert.Equal(true, await cmd.ExecuteScalarAsync(ct));
    }

    [FactBaseCentrale]
    public async Task Rejouer_seul_091_a_096_ou_124_apres_le_137_et_le_134_garde_Qarib_sans_prix_et_les_mouvements_geles()
    {
        // Revue du 2026-12-14 : 091 à 096 redéfinissaient les fonctions Qarib du 137 (prix de nouveau rendus, psychotrope non reconnu par sa
        // classe) et le 124 celle du 134 (mouvements d'une légère passée de nouveau modifiables) ; gardes de rejeu « Script 137 » et « Script 134 »
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        // Seules les fonctions redéfinies par le 137 et le 134 sont contrôlées : ces anciens scripts ramènent d'autres définitions plus
        // anciennes quand on les rejoue seuls (constaté, antérieur à la nuit du 2026-12-13 : rejeu seul hors procédure, non traité ici)
        var dossier = Path.Combine(Depot.Racine(), "database", "migration", "cloud");
        var fonctions = new (string Signature, string Marqueur)[]
        {
            ("cloud_patient_dossier_resume(uuid)", "Script 137"), ("cloud_poste_patient_designer_lignes(text,uuid,jsonb,bigint)", "Script 137"),
            ("cloud_poste_patient_complement_repondre(text,bigint,boolean,text,jsonb,bigint)", "Script 137"),
            ("cloud_poste_patient_retrait_ouvrir(text,text)", "Script 137"), ("cloud_patient_relais_vue(uuid)", "Script 137"),
            ("cloud_poste_patient_reservations(text,uuid)", "Script 137"), ("cloud_poste_legere_traiter(text,text,uuid,text,text,bigint)", "Script 134")
        };
        foreach (var numero in new[] { "091", "092", "093", "095", "096", "124" })
        {
            var nom = Directory.GetFiles(dossier, numero + "_*.sql").Single();
            base_.Rejouer(nom);
            foreach (var (signature, marqueur) in fonctions)
            {
                await using var cmd = db.CreateCommand($"SELECT pg_get_functiondef('{signature}'::regprocedure) LIKE '%{marqueur}%'");
                Assert.True(await cmd.ExecuteScalarAsync(ct) is true, $"Rejeu de {Path.GetFileName(nom)} seul : {signature} a perdu la définition du « {marqueur} »");
            }
        }
    }

    [Fact]
    public async Task Retour_du_062_seul_retire_rs4_puis_le_repassage_redonne_le_meme_etat()
    {
        // RS4 : le retour 062 supprime l'interrupteur, les fonctions de recherche et rend les anciennes définitions (053, 058, 059), puis le 062 repasse.
        // Les retours se lancent du dernier au premier : le 066 (exceptions par réseau, qui redéfinit des fonctions du 062) est d'abord retiré, puis repassé.
        // Le 069 (journal découpé par jour) passe en premier : il redonne la table reseau_consultation classique que le retour 062 modifie.
        // Avant lui, le 077 et le 076 (appartenance seule, détection « sans réciprocité » retirée), qui redéfinissent des fonctions du 062 au 069.
        // Avant lui, le 122 (sa table référence demande_officine), puis le 121 (relations avec une officine légère), qui redéfinit des
        // fonctions du 109 ; tous deux repassés tout à la fin (121 puis 122).
        // Avant eux, le 129 (avis de mise en relation, table qui référence relation_legere) : retiré en premier, repassé tout à la fin.
        // Tout premier, le 130 (stock réseau : redéfinit la recherche du 076 et le journal du 069) : retiré en premier, repassé tout à la fin.
        // Avant lui encore, le 131 (retrait par une ancienne légère, appuyé sur le 121 et le 129) : retiré en premier, repassé tout à la fin.
        // Puis le 109 (demandes entre officines), dont les fonctions lisent l'interrupteur RS4 ; repassé avant le 121.
        // Tout premier encore, le 133 (purge des pages vues du stock : remplace le déclencheur d'ajout seul posé par le 130) : retiré en premier,
        // repassé tout à la fin, après le 130.
        // Avant tout, le 136 (page du stock du groupe : redéfinit cloud_poste_reseau_groupe_stock du 130) : retiré en premier, repassé
        // tout à la fin, après le 133 (sinon le retour du 130 emporte sa définition et le 130 repassé ramène l'ancienne).
        using var base_ = BaseCentraleJetable.Creer();
        if (base_ is null) return;
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        var avant = await Lire(db, ct);
        var cloud = Path.Combine(Depot.Racine(), "database", "migration", "cloud");
        base_.Rejouer(Path.Combine(cloud, "retour", "136_restes_relecture_annulation_legere_page_stock_groupe_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "133_purge_pages_vues_stock_groupe_et_rappel_nomenclature_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "131_relation_passee_retrait_par_ancienne_legere_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "130_stock_reseau_groupe_et_majorite_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "129_relations_legeres_courriel_passage_purge_invitations_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "122_reponse_officine_legere_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "121_relations_officine_legere_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "109_demandes_entre_officines_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "077_reseau_sans_reciprocite_retiree_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "076_reseau_appartenance_seule_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "069_reseau_journal_consultations_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "068_reseau_recherche_detenteurs_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "067_reseau_recherche_cascade_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "066_reseau_exceptions_poste_retour.sql"));
        base_.Rejouer(Path.Combine(cloud, "retour", "062_reseau_rs4_zone_entraide_retour.sql"));
        await using (var cmd = db.CreateCommand("""
            SELECT to_regclass('public.reseau_rs4_reglage') IS NULL AND to_regprocedure('public.cloud_poste_reseau_zone(text,text,text,text,integer)') IS NULL
               AND to_regprocedure('public.cloud_poste_reseau_rs4_etat(text)') IS NULL
               AND NOT EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND prosrc LIKE '%reseau_rs4_reglage%')
               AND pg_get_functiondef('public.cloud_poste_reseau_groupe(text,text,text,integer)'::regprocedure) LIKE '%FOR g IN%'
            """))
            Assert.True((bool)(await cmd.ExecuteScalarAsync(ct))!, "après le retour 062 : RS4 retiré, anciennes définitions de retour");
        base_.Rejouer(Path.Combine(cloud, "062_reseau_rs4_zone_entraide.sql"));
        base_.Rejouer(Path.Combine(cloud, "066_reseau_exceptions_poste.sql"));
        base_.Rejouer(Path.Combine(cloud, "067_reseau_recherche_cascade.sql"));
        base_.Rejouer(Path.Combine(cloud, "068_reseau_recherche_detenteurs.sql"));
        base_.Rejouer(Path.Combine(cloud, "069_reseau_journal_consultations.sql"));
        base_.Rejouer(Path.Combine(cloud, "076_reseau_appartenance_seule.sql"));
        base_.Rejouer(Path.Combine(cloud, "077_reseau_sans_reciprocite_retiree.sql"));
        base_.Rejouer(Path.Combine(cloud, "109_demandes_entre_officines.sql"));
        base_.Rejouer(Path.Combine(cloud, "121_relations_officine_legere.sql"));
        base_.Rejouer(Path.Combine(cloud, "122_reponse_officine_legere.sql"));
        base_.Rejouer(Path.Combine(cloud, "129_relations_legeres_courriel_passage_purge_invitations.sql"));
        base_.Rejouer(Path.Combine(cloud, "130_stock_reseau_groupe_et_majorite.sql"));
        base_.Rejouer(Path.Combine(cloud, "131_relation_passee_retrait_par_ancienne_legere.sql"));
        base_.Rejouer(Path.Combine(cloud, "133_purge_pages_vues_stock_groupe_et_rappel_nomenclature.sql"));
        base_.Rejouer(Path.Combine(cloud, "136_restes_relecture_annulation_legere_page_stock_groupe.sql"));
        // Le 139 (carnet des opérations : lectures tracées des légères et du réseau) redéfinit des fonctions du 109 au 126 que les retours
        // ci-dessus emportent : repassé tout à la fin (idempotent, sans retour : il refuse dès qu'une ligne porte un motif).
        base_.Rejouer(Path.Combine(cloud, "139_carnet_operations_central_motif_lectures.sql"));
        var apres = await Lire(db, ct);
        var ecarts = avant.Except(apres).Concat(apres.Except(avant)).Distinct().Order(StringComparer.Ordinal).Take(10).ToList();
        Assert.True(ecarts.Count == 0, "Écarts après retour 062 et repassage : " + string.Join(" | ", ecarts));
    }

    [Fact]
    public async Task Retours_arriere_centraux_de_045_au_dernier_puis_repassage_redonnent_le_meme_etat()
    {
        // Un retour par script de 045 au dernier (database/migration/cloud/retour), lancés du dernier au premier, puis la suite repassée
        using var base_ = BaseCentraleJetable.Creer();
        if (base_ is null) return;
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;
        var avant = await Lire(db, ct);
        var cloud = Path.Combine(Depot.Racine(), "database", "migration", "cloud");
        var scripts = Directory.GetFiles(cloud, "???_*.sql").Where(f => string.CompareOrdinal(Path.GetFileName(f)[..3], "045") >= 0).Order(StringComparer.Ordinal).ToList();
        foreach (var script in scripts)
        {
            var numero = Path.GetFileName(script)[..3];
            Assert.True(Directory.GetFiles(Path.Combine(cloud, "retour"), numero + "_*_retour.sql").Length == 1, $"retour arrière manquant pour le script {numero}");
        }
        foreach (var script in Enumerable.Reverse(scripts))
            base_.Rejouer(Directory.GetFiles(Path.Combine(cloud, "retour"), Path.GetFileName(script)[..3] + "_*_retour.sql").Single());
        await using (var cmd = db.CreateCommand("SELECT to_regclass('public.reseau_disponibilite') IS NULL AND to_regclass('public.reseau_entraide') IS NULL"))
            Assert.True((bool)(await cmd.ExecuteScalarAsync(ct))!, "après les retours, les tables des réseaux n'existent plus");
        foreach (var script in scripts) base_.Rejouer(script);
        var apres = await Lire(db, ct);
        var ecarts = avant.Except(apres).Concat(apres.Except(avant)).Distinct().Order(StringComparer.Ordinal).Take(10).ToList();
        Assert.True(ecarts.Count == 0, "Écarts après retours et repassage : " + string.Join(" | ", ecarts));
    }

    private static async Task<List<string>> Lire(NpgsqlDataSource db, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(Empreinte);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<string>();
        while (await r.ReadAsync(ct)) liste.Add($"{r.GetString(0)}|{r.GetString(1)}|{r.GetString(2)}");
        return liste;
    }
}
