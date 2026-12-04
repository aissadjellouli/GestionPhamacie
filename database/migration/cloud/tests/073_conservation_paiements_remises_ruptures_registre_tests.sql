-- =====================================================================
-- Tests du script 073 (conservation au central : paiements sans vente, remises automatiques, ruptures ; registre des psychotropes
-- gardé), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/073_conservation_paiements_remises_ruptures_registre_tests.sql
-- Dates calculées depuis la limite de conservation du jour (cloud_journal_conservation_limite) : le test ne vieillit pas.
-- Catalogue (règles, passe propre, filtres de renvoi posés et retirés) ; journal du registre jamais purgé (borne 0) ; simulation ;
-- purge par lots de 2 : paiements sans vente (crédit soldé / non soldé, chèque remis / non remis / remis après la limite, avoir
-- consommé / non consommé, après la limite), remise de chèques après ses paiements, remises automatiques (fin, arrêt anticipé, en
-- cours, à venir, frontière), ruptures (terminées, en cours) ; registre, annulation et forçage gardés ; ordre de passage ; ancres et
-- journal de sécurité ; renvoi : purgées ignorées, registre, rupture en cours et nouveau paiement reçus.
-- Sur une base qui a déjà des tables miroir datées avant la limite (autres officines), la purge du test les traite aussi, puis tout est annulé.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

-- ---- Outils du test (schéma temporaire, annulés avec la transaction) ----
CREATE TEMP SEQUENCE t073_n;
CREATE FUNCTION pg_temp.ins(p_table text, p_donnees jsonb) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    EXECUTE format('INSERT INTO public.%1$I SELECT * FROM jsonb_populate_record(NULL::public.%1$I, $1)', p_table)
        USING p_donnees || jsonb_build_object('officine_id', cloud_officine_courante(), 'sync_epoque', 1, 'sync_numero', nextval('t073_n'), 'sync_recu_le', now());
END $$;
CREATE FUNCTION pg_temp.ids(p_table text) RETURNS text
LANGUAGE plpgsql AS $$
DECLARE v text;
BEGIN
    EXECUTE format('SELECT coalesce(string_agg(x.id::text, '','' ORDER BY x.id), '''') FROM public.%I x WHERE x.officine_id = cloud_officine_courante()', p_table) INTO v;
    RETURN v;
END $$;
CREATE FUNCTION pg_temp.t073_lot(p_numero bigint, p_lignes jsonb) RETURNS text
LANGUAGE plpgsql AS $$
DECLARE r record;
BEGIN
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO r FROM cloud_appliquer_lot(1, p_numero, md5(p_lignes::text) || md5(p_numero::text), 'sync-v1', convert_to(jsonb_build_object('lignes', p_lignes)::text, 'UTF8'));
    RESET ROLE;
    RETURN r.statut;
END $$;
CREATE FUNCTION pg_temp.l(p_n bigint, p_table text, p_donnees jsonb) RETURNS jsonb
LANGUAGE sql AS $$
    SELECT jsonb_build_object('n', p_n, 'table', p_table, 'id', p_donnees ->> 'id', 'op', 'creation', 'donnees', p_donnees)
$$;
CREATE FUNCTION pg_temp.filtre(p_table text) RETURNS boolean
LANGUAGE sql AS $$
    SELECT EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = ('public.' || p_table)::regclass AND tgname = 'trg_cloud_miroir_renvoi_filtre' AND tgenabled = 'O')
       AND EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = ('public.' || p_table)::regclass AND tgname = 'trg_cloud_miroir_renvoi_compter' AND tgenabled = 'O')
$$;

-- ---- 1. Catalogue, filtres de renvoi, journal du registre, droits ----
DO $$
DECLARE c cloud_conservation_miroir; g record;
BEGIN
    ASSERT NOT EXISTS (SELECT m.nom_table FROM cloud_table_miroir m EXCEPT SELECT k.nom_table FROM cloud_conservation_miroir k), 'toutes les tables miroir classées';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_conservation_miroir WHERE regle = 'a_verifier'), 'plus aucune table à vérifier';
    SELECT * INTO c FROM cloud_conservation_miroir WHERE nom_table = 'paiement';
    ASSERT c.regle = 'fille' AND c.mere = 'vente' AND c.lien = 'vente_id' AND c.colonne_date = 'cree_le' AND c.ordre_sans_mere = 35 AND c.ordre IS NULL, 'paiement : fille, passe propre sans vente';
    ASSERT (SELECT ordre FROM cloud_conservation_miroir WHERE nom_table = 'credit_mouvement') < 35 AND (SELECT ordre FROM cloud_conservation_miroir WHERE nom_table = 'vente') < 35
       AND (SELECT ordre FROM cloud_conservation_miroir WHERE nom_table = 'remise_cheques') > 35, 'passe des paiements après crédit et ventes, avant la remise de chèques';
    ASSERT (SELECT regle || ':' || ordre || ':' || colonne_date FROM cloud_conservation_miroir WHERE nom_table = 'remise_automatique') = 'mere:310:date_fin', 'remises automatiques';
    ASSERT (SELECT regle || ':' || ordre || ':' || colonne_date FROM cloud_conservation_miroir WHERE nom_table = 'rupture_grossiste') = 'mere:320:fin', 'ruptures';
    ASSERT (SELECT string_agg(nom_table || ':' || regle, ',' ORDER BY nom_table) FROM cloud_conservation_miroir
            WHERE nom_table IN ('registre_psychotrope', 'annulation_registre', 'forcage_alerte_psychotrope', 'journal_registre_psychotrope'))
         = 'annulation_registre:garde,forcage_alerte_psychotrope:garde,journal_registre_psychotrope:garde,registre_psychotrope:garde', 'registre gardé';
    ASSERT (SELECT string_agg(nom_table, ',' ORDER BY nom_table) FROM cloud_conservation_miroir WHERE regle = 'journal') = 'journal_audit,journal_vente', 'journaux purgés par le 070';
    SELECT * INTO g FROM cloud_miroir_regle('paiement');
    ASSERT g.prefiltre LIKE '%vente_id IS NULL%', 'paiement : seulement sans vente';
    -- Filtres de renvoi : posés sur les tables purgées, retirés du registre
    ASSERT pg_temp.filtre('paiement') AND pg_temp.filtre('remise_automatique') AND pg_temp.filtre('rupture_grossiste'), 'filtres posés';
    ASSERT NOT pg_temp.filtre('registre_psychotrope') AND NOT pg_temp.filtre('annulation_registre') AND NOT pg_temp.filtre('forcage_alerte_psychotrope'), 'filtres retirés du registre';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_trigger t JOIN pg_class k ON k.oid = t.tgrelid JOIN cloud_conservation_miroir m ON m.nom_table = k.relname
                       WHERE t.tgname = 'trg_cloud_miroir_renvoi_filtre' AND m.regle NOT IN ('mere', 'fille')), 'aucun filtre sur une table gardée';
    -- Journal du registre : borne 0 (jamais purgé) ; journal des ventes : borne inchangée
    ASSERT cloud_journal_purge_borne(gen_random_uuid(), 'journal_registre_psychotrope', 'officine', 100) = 0, 'registre : borne 0';
    ASSERT cloud_journal_purge_borne(gen_random_uuid(), 'journal_vente', 'officine', 100) = 100, 'journal des ventes : borne du point vérifié';
    -- Droits : propriétaire seulement
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_conservation_miroir_appliquer()', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_conservation_miroir_appliquer()', 'EXECUTE'), 'appliquer : propriétaire seulement';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_purger_miroir_auto(integer)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_api', 'cloud_purger_miroir_lot(integer)', 'EXECUTE'), 'droits inchangés';
    -- Contrainte : passe propre réservée à une fille datée
    BEGIN
        UPDATE cloud_conservation_miroir SET ordre_sans_mere = 1 WHERE nom_table = 'vente';
        RAISE EXCEPTION 'passe propre sur une mère acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- ---- 2. Données de l'officine A ----
INSERT INTO officine (id, libelle) VALUES ('a0730000-0000-0000-0000-000000000731', 'Essai 073 A');
DO $$
DECLARE L timestamptz := cloud_journal_conservation_limite(); a1 constant interval := interval '1 year'; Ld date;
BEGIN
    PERFORM set_config('app.officine_id', 'a0730000-0000-0000-0000-000000000731', true);
    Ld := (L AT TIME ZONE 'Africa/Algiers')::date;
    -- Paiements sans vente (encaissements de dette) ; le mouvement de crédit de chacun a la même date (même transaction à l'officine)
    -- 101 : crédit soldé avant la limite -> purgé ; 102 : crédit non soldé -> gardé
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 101, 'patient_id', 'P-1', 'mode', 'especes', 'montant', 100, 'numero_recu', 'RC-000001', 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 301, 'patient_id', 'P-1', 'type', 'vente_credit', 'montant', 100, 'solde_apres', 100, 'cree_le', L - 3 * a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 302, 'patient_id', 'P-1', 'type', 'remboursement', 'montant', -100, 'solde_apres', 0, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 102, 'patient_id', 'P-2', 'mode', 'especes', 'montant', 50, 'cree_le', L - a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 303, 'patient_id', 'P-2', 'type', 'vente_credit', 'montant', 100, 'solde_apres', 100, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 304, 'patient_id', 'P-2', 'type', 'remboursement', 'montant', -50, 'solde_apres', 50, 'cree_le', L - a1));
    -- 103 : chèque jamais remis -> gardé ; 104 : chèque sur une remise datée avant la limite -> purgé, puis sa remise
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 103, 'patient_id', 'P-3', 'mode', 'cheque', 'montant', 10, 'cree_le', L - a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 305, 'patient_id', 'P-3', 'type', 'vente_credit', 'montant', 10, 'solde_apres', 10, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 306, 'patient_id', 'P-3', 'type', 'remboursement', 'montant', -10, 'solde_apres', 0, 'cree_le', L - a1));
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 104, 'patient_id', 'P-4', 'mode', 'cheque', 'montant', 10, 'cree_le', L - a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 307, 'patient_id', 'P-4', 'type', 'vente_credit', 'montant', 10, 'solde_apres', 10, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 308, 'patient_id', 'P-4', 'type', 'remboursement', 'montant', -10, 'solde_apres', 0, 'cree_le', L - a1));
    PERFORM pg_temp.ins('remise_cheques', jsonb_build_object('id', 701, 'date_remise', Ld - 300));
    PERFORM pg_temp.ins('remise_cheque_paiement', jsonb_build_object('remise_id', 701, 'paiement_id', 104));
    -- 105 : payé par un avoir consommé avant la limite -> purgé ; 106 : avoir encore ouvert -> gardé
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 105, 'patient_id', 'P-5', 'mode', 'avoir', 'montant', 20, 'cree_le', L - a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 309, 'patient_id', 'P-5', 'type', 'vente_credit', 'montant', 20, 'solde_apres', 20, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 310, 'patient_id', 'P-5', 'type', 'remboursement', 'montant', -20, 'solde_apres', 0, 'cree_le', L - a1));
    PERFORM pg_temp.ins('avoir_mouvement', jsonb_build_object('id', 1201, 'patient_id', 'P-5', 'sens', 'credit', 'montant', 20, 'origine', 'saisie', 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('avoir_mouvement', jsonb_build_object('id', 1202, 'patient_id', 'P-5', 'sens', 'debit', 'montant', 20, 'origine', 'paiement', 'paiement_id', 105, 'cree_le', L - a1));
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 106, 'patient_id', 'P-6', 'mode', 'avoir', 'montant', 20, 'cree_le', L - a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 311, 'patient_id', 'P-6', 'type', 'vente_credit', 'montant', 20, 'solde_apres', 20, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 312, 'patient_id', 'P-6', 'type', 'remboursement', 'montant', -20, 'solde_apres', 0, 'cree_le', L - a1));
    PERFORM pg_temp.ins('avoir_mouvement', jsonb_build_object('id', 1203, 'patient_id', 'P-6', 'sens', 'credit', 'montant', 30, 'origine', 'saisie', 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('avoir_mouvement', jsonb_build_object('id', 1204, 'patient_id', 'P-6', 'sens', 'debit', 'montant', 20, 'origine', 'paiement', 'paiement_id', 106, 'cree_le', L - a1));
    -- 107 : après la limite -> gardé ; 108 : chèque remis APRÈS la limite -> gardé avec sa remise
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 107, 'patient_id', 'P-7', 'mode', 'especes', 'montant', 10, 'cree_le', L + interval '1 day'));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 313, 'patient_id', 'P-7', 'type', 'vente_credit', 'montant', 10, 'solde_apres', 10, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 314, 'patient_id', 'P-7', 'type', 'remboursement', 'montant', -10, 'solde_apres', 0, 'cree_le', L + interval '1 day'));
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 108, 'patient_id', 'P-8', 'mode', 'cheque', 'montant', 10, 'cree_le', L - a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 315, 'patient_id', 'P-8', 'type', 'vente_credit', 'montant', 10, 'solde_apres', 10, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 316, 'patient_id', 'P-8', 'type', 'remboursement', 'montant', -10, 'solde_apres', 0, 'cree_le', L - a1));
    PERFORM pg_temp.ins('remise_cheques', jsonb_build_object('id', 702, 'date_remise', Ld + 1));
    PERFORM pg_temp.ins('remise_cheque_paiement', jsonb_build_object('remise_id', 702, 'paiement_id', 108));
    -- Remises automatiques : 401 finie avant la limite ; 402 arrêtée avant la limite (date_fin après) ; 403 arrêtée après la limite ;
    -- 404 à venir ; 405 finie le jour de la limite (gardée) ; 406 finie la veille de la limite
    PERFORM pg_temp.ins('remise_automatique', jsonb_build_object('id', 401, 'categorie', 'c1', 'pourcentage', 5, 'date_debut', Ld - 500, 'date_fin', Ld - 365));
    PERFORM pg_temp.ins('remise_automatique', jsonb_build_object('id', 402, 'categorie', 'c1', 'pourcentage', 5, 'date_debut', Ld - 500, 'date_fin', Ld + 365, 'arretee_le', L - interval '200 days'));
    PERFORM pg_temp.ins('remise_automatique', jsonb_build_object('id', 403, 'categorie', 'c1', 'pourcentage', 5, 'date_debut', Ld - 500, 'date_fin', Ld + 365, 'arretee_le', L + interval '1 day'));
    PERFORM pg_temp.ins('remise_automatique', jsonb_build_object('id', 404, 'categorie', 'c1', 'pourcentage', 5, 'date_debut', current_date + 10, 'date_fin', current_date + 40));
    PERFORM pg_temp.ins('remise_automatique', jsonb_build_object('id', 405, 'categorie', 'c1', 'pourcentage', 5, 'date_debut', Ld - 500, 'date_fin', Ld));
    PERFORM pg_temp.ins('remise_automatique', jsonb_build_object('id', 406, 'categorie', 'c1', 'pourcentage', 5, 'date_debut', Ld - 500, 'date_fin', Ld - 1));
    -- Ruptures : 501 et 504 finies avant la limite ; 502 en cours depuis longtemps ; 503 finie après la limite
    PERFORM pg_temp.ins('rupture_grossiste', jsonb_build_object('id', 501, 'fournisseur_id', 1, 'produit_id', 1, 'debut', L - 2 * a1, 'fin', L - a1));
    PERFORM pg_temp.ins('rupture_grossiste', jsonb_build_object('id', 502, 'fournisseur_id', 1, 'produit_id', 2, 'debut', L - 3 * a1));
    PERFORM pg_temp.ins('rupture_grossiste', jsonb_build_object('id', 503, 'fournisseur_id', 1, 'produit_id', 3, 'debut', L - a1, 'fin', L + interval '1 hour'));
    PERFORM pg_temp.ins('rupture_grossiste', jsonb_build_object('id', 504, 'fournisseur_id', 1, 'produit_id', 4, 'debut', L - 2 * a1, 'fin', L - interval '1 hour'));
    -- Registre des psychotropes, son annulation, un forçage : anciens, gardés
    PERFORM pg_temp.ins('registre_psychotrope', jsonb_build_object('id', 2901, 'quantite', 1, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('annulation_registre', jsonb_build_object('id', 3001, 'registre_id', 2901, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('forcage_alerte_psychotrope', jsonb_build_object('id', 3101, 'cree_le', L - 2 * a1));
END $$;

-- ---- 3. Simulation (verrou fermé, rien n'est écrit) ----
DO $$
BEGIN
    CREATE TEMP TABLE t073_sim ON COMMIT DROP AS SELECT * FROM cloud_purger_miroir_simulation() s WHERE s.officine_id = 'a0730000-0000-0000-0000-000000000731';
    ASSERT (SELECT meres || '/' || gardees FROM t073_sim WHERE nom_table = 'remise_automatique') = '3/0', 'simulation des remises';
    ASSERT (SELECT meres || '/' || gardees FROM t073_sim WHERE nom_table = 'rupture_grossiste') = '2/0', 'simulation des ruptures';
    -- À l'état présent, chaque paiement sans vente attend encore la purge de son crédit
    ASSERT (SELECT meres || '/' || gardees FROM t073_sim WHERE nom_table = 'paiement') = '0/7',
        'simulation des paiements sans vente : ' || coalesce((SELECT meres || '/' || gardees FROM t073_sim WHERE nom_table = 'paiement'), 'aucune');
    ASSERT NOT EXISTS (SELECT 1 FROM t073_sim WHERE nom_table IN ('registre_psychotrope', 'forcage_alerte_psychotrope')), 'registre hors simulation';
END $$;

-- ---- 4. Ouverture du verrou ; purge par lots de 2 ----
DO $$
DECLARE r record; n int := 0;
BEGIN
    PERFORM cloud_regler_purge_miroir(true);
    CREATE TEMP TABLE t073_lots (k int, statut text, officine_id uuid, nom_table text, meres bigint, lignes bigint) ON COMMIT DROP;
    LOOP
        n := n + 1;
        SELECT * INTO r FROM cloud_purger_miroir_lot(2);
        INSERT INTO t073_lots VALUES (n, r.statut, r.officine_id, r.nom_table, r.meres, r.lignes);
        EXIT WHEN r.statut <> 'lot' OR n > 2000;
    END LOOP;
    ASSERT r.statut = 'termine', 'purge terminée : ' || r.statut;
    ASSERT (SELECT max(k) FROM t073_lots WHERE nom_table = 'credit_mouvement' AND meres > 0) < (SELECT min(k) FROM t073_lots WHERE nom_table = 'paiement' AND meres > 0)
       AND (SELECT max(k) FROM t073_lots WHERE nom_table = 'paiement' AND meres > 0) < (SELECT min(k) FROM t073_lots WHERE nom_table = 'remise_cheques' AND meres > 0),
        'ordre de passage : crédit, paiements sans vente, remise de chèques';
    ASSERT (SELECT max(meres) FROM t073_lots WHERE nom_table IN ('paiement', 'remise_automatique', 'rupture_grossiste')) <= 2, 'lots de 2 au plus';
END $$;

-- ---- 5. Ce qui reste ; ancres ; journal de sécurité ----
DO $$
DECLARE a cloud_miroir_ancre; L timestamptz := cloud_journal_conservation_limite();
BEGIN
    PERFORM set_config('app.officine_id', 'a0730000-0000-0000-0000-000000000731', true);
    ASSERT pg_temp.ids('paiement') = '102,103,106,107,108', 'paiements gardés (crédit non soldé, chèque non remis, avoir ouvert, récent, remis après la limite) : ' || pg_temp.ids('paiement');
    ASSERT pg_temp.ids('credit_mouvement') = '303,304,313,314', 'crédit : soldés purgés : ' || pg_temp.ids('credit_mouvement');
    ASSERT pg_temp.ids('avoir_mouvement') = '1203,1204', 'avoirs : consommé purgé, ouvert gardé';
    ASSERT pg_temp.ids('remise_cheques') = '702' AND (SELECT string_agg(remise_id || ':' || paiement_id, ',') FROM remise_cheque_paiement) = '702:108',
        'remise de chèques purgée après son paiement ; remise après la limite gardée';
    ASSERT pg_temp.ids('remise_automatique') = '403,404,405', 'remises : ' || pg_temp.ids('remise_automatique');
    ASSERT pg_temp.ids('rupture_grossiste') = '502,503', 'ruptures : ' || pg_temp.ids('rupture_grossiste');
    ASSERT pg_temp.ids('registre_psychotrope') = '2901' AND pg_temp.ids('annulation_registre') = '3001' AND pg_temp.ids('forcage_alerte_psychotrope') = '3101', 'registre gardé';
    SELECT * INTO a FROM cloud_miroir_ancre WHERE nom_table = 'paiement';
    ASSERT a.id_max = 105 AND a.lignes_purgees = 3 AND a.purge_avant = L AND a.termine_pour = L AND a.campagne_meres = 0, 'ancre des paiements : ' || row_to_json(a)::text;
    ASSERT (SELECT id_max FROM cloud_miroir_ancre WHERE nom_table = 'remise_automatique') = 406 AND (SELECT id_max FROM cloud_miroir_ancre WHERE nom_table = 'rupture_grossiste') = 504,
        'ancres des remises et des ruptures';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_miroir_ancre WHERE nom_table IN ('registre_psychotrope', 'annulation_registre', 'forcage_alerte_psychotrope')), 'registre : aucune ancre';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'miroir_purge' AND officine_id = 'a0730000-0000-0000-0000-000000000731' AND detail LIKE 'paiement : 3 fiche(s) purgée(s), 3 ligne(s)%')
       AND EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'miroir_purge' AND officine_id = 'a0730000-0000-0000-0000-000000000731' AND detail LIKE 'remise_automatique : 3 fiche(s)%')
       AND EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'miroir_purge' AND officine_id = 'a0730000-0000-0000-0000-000000000731' AND detail LIKE 'rupture_grossiste : 2 fiche(s)%')
       AND EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'miroir_purge' AND officine_id = 'a0730000-0000-0000-0000-000000000731' AND detail LIKE 'remise_cheques : 1 fiche(s) purgée(s), 2 ligne(s)%'),
        'journal de sécurité';
END $$;

-- ---- 6. Renvoi : lignes purgées ignorées ; registre, rupture en cours et nouveau paiement reçus ----
DO $$
DECLARE L timestamptz := cloud_journal_conservation_limite(); Ld date := (cloud_journal_conservation_limite() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    PERFORM set_config('app.officine_id', 'a0730000-0000-0000-0000-000000000731', true);
    ASSERT pg_temp.t073_lot(1, jsonb_build_array(
        pg_temp.l(1, 'paiement', jsonb_build_object('id', 101, 'patient_id', 'P-1', 'mode', 'especes', 'montant', 100, 'numero_recu', 'RC-000001', 'cree_le', L - interval '2 years')),
        pg_temp.l(2, 'remise_automatique', jsonb_build_object('id', 401, 'categorie', 'c1', 'pourcentage', 5, 'date_debut', Ld - 500, 'date_fin', Ld - 365)),
        pg_temp.l(3, 'rupture_grossiste', jsonb_build_object('id', 501, 'fournisseur_id', 1, 'produit_id', 1, 'debut', L - interval '2 years', 'fin', L - interval '1 year')),
        pg_temp.l(4, 'rupture_grossiste', jsonb_build_object('id', 500, 'fournisseur_id', 1, 'produit_id', 5, 'debut', L - interval '3 years')),
        pg_temp.l(5, 'registre_psychotrope', jsonb_build_object('id', 2902, 'quantite', 1, 'cree_le', L - interval '3 years')),
        pg_temp.l(6, 'paiement', jsonb_build_object('id', 9001, 'patient_id', 'P-9', 'mode', 'especes', 'montant', 5, 'cree_le', L - interval '1 year')),
        pg_temp.l(7, 'paiement', jsonb_build_object('id', 102, 'patient_id', 'P-2', 'mode', 'especes', 'montant', 51, 'cree_le', L - interval '1 year')))) = 'accepte', 'lot 1';
    PERFORM set_config('app.officine_id', 'a0730000-0000-0000-0000-000000000731', true);
    ASSERT pg_temp.ids('paiement') = '102,103,106,107,108,9001' AND (SELECT montant FROM paiement WHERE id = 102) = 51, 'paiements : purgé ignoré, gardé mis à jour, nouveau reçu : ' || pg_temp.ids('paiement');
    ASSERT pg_temp.ids('remise_automatique') = '403,404,405' AND pg_temp.ids('rupture_grossiste') = '500,502,503', 'remise purgée ignorée ; rupture en cours reçue';
    ASSERT pg_temp.ids('registre_psychotrope') = '2901,2902', 'registre : ligne ancienne reçue';
    ASSERT (SELECT string_agg(journal || ':' || lignes, ',' ORDER BY journal) FROM cloud_journal_renvoi_ignore) = 'paiement:1,remise_automatique:1,rupture_grossiste:1',
        'renvois comptés : ' || coalesce((SELECT string_agg(journal || ':' || lignes, ',' ORDER BY journal) FROM cloud_journal_renvoi_ignore), 'aucun');
    PERFORM cloud_regler_purge_miroir(false);
END $$;

\echo 'Tests 073 : tous réussis (transaction annulée)'
ROLLBACK;
