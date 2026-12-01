-- =====================================================================
-- Tests des scripts 203 (majoration Chifa calculée, FAE, nomenclature CNAS) et 204 (liste des médicaments de la CNAS) et de leurs
-- retours arrière, en transaction ANNULÉE, depuis la racine du dépôt, sur pharmacie_test ou une copie (il faut un lot vendable) :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/tests/203_chifa_majoration_fae_nomenclature_cnas_tests.sql
-- Exemples FABRIQUÉS (jamais de vraies factures), mêmes valeurs que tests/Pharma.Domain.Tests/MajorationChifaTests.cs.
-- =====================================================================
BEGIN;

-- Aller, retour, aller (rejoué deux fois)
\ir ../migration/203_chifa_majoration_fae_nomenclature_cnas.sql
\ir ../migration/204_nomenclature_cnas_liste_medicaments.sql
\ir ../migration/retour/204_nomenclature_cnas_liste_medicaments_retour.sql
\ir ../migration/retour/203_chifa_majoration_fae_nomenclature_cnas_retour.sql
\ir ../migration/retour/203_chifa_majoration_fae_nomenclature_cnas_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('nomenclature_cnas') IS NULL, 'retour : table retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'vente' AND column_name IN ('chifa_fae', 'chifa_majoration_taux')),
        'retour : colonnes de la vente retirées';
    ASSERT (SELECT actif FROM motif_reglable WHERE liste = 'majoration_chifa' AND code = 'garde'), 'retour : Garde réactivée';
END $$;
\ir ../migration/203_chifa_majoration_fae_nomenclature_cnas.sql
\ir ../migration/204_nomenclature_cnas_liste_medicaments.sql
\ir ../migration/203_chifa_majoration_fae_nomenclature_cnas.sql
\ir ../migration/204_nomenclature_cnas_liste_medicaments.sql

-- 1. Liste CNAS et indicateurs de départ
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM nomenclature_cnas) = 7612, '7 612 codes CNAS';
    ASSERT (SELECT count(*) FROM nomenclature_cnas WHERE majorable_20) = 999, '999 majorables 20 %';
    ASSERT (SELECT count(*) FROM nomenclature_cnas WHERE a_valider AND statut_deduit IS NOT NULL) = 142, '137 algériens non majorés + 5 statuts changeants à valider';
    ASSERT (SELECT array_agg(code ORDER BY code) FROM nomenclature_cnas WHERE exclu_majoration_10) = '{03672,03719}', 'bandelettes exclues de la 10 %';
    ASSERT (SELECT majorable_20 AND num_enregistrement = '231/14 H 094/20' FROM nomenclature_cnas WHERE code = '07607'), 'VIT D3 SALEM : majorable, n° d''enregistrement';
    ASSERT NOT (SELECT actif FROM motif_reglable WHERE liste = 'majoration_chifa' AND code = 'garde'), 'Garde désactivée';
    ASSERT (SELECT count(*) FROM motif_reglable WHERE liste = 'majoration_chifa' AND code IN ('local_20', 'dix', 'aucune') AND systeme AND actif) = 3,
        'trois types indispensables';
    ASSERT (SELECT chifa_fae FROM parametre_caisse WHERE id = 1) = 5, 'FAE 5 DA par défaut';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'nomenclature_cnas') = 'jamais', 'liste CNAS jamais envoyée';
    ASSERT arrondi_centime_pair(0.125) = 0.12 AND arrondi_centime_pair(0.135) = 0.14 AND arrondi_centime_pair(-0.125) = -0.12
           AND arrondi_centime_pair(100.005) = 100.00 AND arrondi_centime_pair(66.666) = 66.67, 'arrondi au centime pair';
END $$;

-- 2. Les choix du titulaire ne sont jamais écrasés au rejeu ; « Garde » réactivée par le titulaire reste active
UPDATE nomenclature_cnas SET majorable_20 = false, a_valider = false, valide_par = (SELECT min(id) FROM utilisateur), valide_le = now() WHERE code = '07607';
UPDATE motif_reglable SET actif = true WHERE liste = 'majoration_chifa' AND code = 'garde';
\ir ../migration/203_chifa_majoration_fae_nomenclature_cnas.sql
\ir ../migration/204_nomenclature_cnas_liste_medicaments.sql
DO $$ BEGIN
    ASSERT NOT (SELECT majorable_20 FROM nomenclature_cnas WHERE code = '07607'), 'choix du titulaire gardé';
    ASSERT (SELECT actif FROM motif_reglable WHERE liste = 'majoration_chifa' AND code = 'garde'), 'Garde réactivée gardée';
END $$;

-- 3. Code CNAS d'un produit : l'association manuelle passe avant la nomenclature
DO $$
DECLARE v_prod bigint := (SELECT min(id) FROM produit WHERE actif);
BEGIN
    INSERT INTO chifa_code_produit (code, produit_id) VALUES ('03672', v_prod) ON CONFLICT (code) DO UPDATE SET produit_id = EXCLUDED.produit_id, associe_le = now();
    ASSERT (SELECT code FROM v_produit_code_cnas WHERE produit_id = v_prod) IN (SELECT code FROM chifa_code_produit WHERE produit_id = v_prod),
        'association manuelle prioritaire';
    ASSERT (SELECT source FROM v_produit_code_cnas WHERE produit_id = v_prod) = 'association', 'source : association';
    ASSERT NOT EXISTS (SELECT 1 FROM v_cnas_produit c JOIN nomenclature_cnas n ON n.code = c.code
                       WHERE n.niveau_correspondance NOT IN ('dci_marque_dosage_cond', 'dci_marque_dosage')), 'correspondance sûre seulement';
    ASSERT NOT EXISTS (SELECT code FROM v_cnas_produit GROUP BY code HAVING count(*) > 1), 'un seul produit par code';
END $$;

-- 4. Créance : majoration calculée et FAE, rejouée après un retour (exemples fabriqués)
CREATE TEMP TABLE t203 (cle text PRIMARY KEY, id bigint NOT NULL) ON COMMIT DROP;
DO $$
DECLARE
    v_user bigint := (SELECT min(id) FROM utilisateur);
    v_lot  bigint;
    v_prod bigint;
    v_org  bigint;
    v_id   bigint;
BEGIN
    SELECT l.id, l.produit_id INTO v_lot, v_prod FROM lot l JOIN produit p ON p.id = l.produit_id
    WHERE COALESCE(p.taux_tva, 0) = 0 AND l.date_peremption > current_date + 60 AND NOT l.bloque AND NOT p.bloque_vente AND p.actif
    ORDER BY l.id LIMIT 1;
    IF v_lot IS NULL THEN RAISE EXCEPTION 'Base de test sans lot vendable à TVA 0 %%'; END IF;
    INSERT INTO organisme (code, nom) VALUES ('ZZ203', 'Organisme test 203') RETURNING id INTO v_org;
    INSERT INTO t203 VALUES ('utilisateur', v_user);
    -- Vente V20 : A local 2 boîtes (part 1 000), B importé (part 2 000), C local à 80 % (part 333,33) -> majoration 200 + 66,67 = 266,67, FAE 5
    INSERT INTO vente (numero, utilisateur_id, type, organisme_id, montant_total, part_organisme, part_patient, statut, canal_organisme,
                       chifa_majoration_code, chifa_majoration_montant, chifa_majoration_taux, chifa_majoration_par_ligne, chifa_fae)
    VALUES ('ZZ203-20', v_user, 'libre', v_org, 3416.66, 3333.33, 83.33, 'en_cours', 'chifa', 'local_20', 266.67, 20, true, 5)
    RETURNING id INTO v_id;
    INSERT INTO t203 VALUES ('v20', v_id);
    INSERT INTO ligne_vente (vente_id, produit_id, lot_id, quantite, prix_unitaire, base_remboursement, taux_remboursement, montant_organisme, montant_patient, chifa_dans_majoration)
    VALUES (v_id, v_prod, v_lot, 2, 500, 500, 100, 1000, 0, true) RETURNING id INTO v_id;
    INSERT INTO t203 VALUES ('a', v_id);
    INSERT INTO ligne_vente (vente_id, produit_id, lot_id, quantite, prix_unitaire, base_remboursement, taux_remboursement, montant_organisme, montant_patient, chifa_dans_majoration)
    SELECT id, v_prod, v_lot, 1, 2000, 2000, 100, 2000, 0, false FROM t203 WHERE cle = 'v20' RETURNING id INTO v_id;
    INSERT INTO t203 VALUES ('b', v_id);
    INSERT INTO ligne_vente (vente_id, produit_id, lot_id, quantite, prix_unitaire, base_remboursement, taux_remboursement, montant_organisme, montant_patient, chifa_dans_majoration)
    SELECT id, v_prod, v_lot, 1, 416.66, 416.66, 80, 333.33, 83.33, true FROM t203 WHERE cle = 'v20' RETURNING id INTO v_id;
    INSERT INTO t203 VALUES ('c', v_id);
    UPDATE vente SET statut = 'validee' WHERE id = (SELECT id FROM t203 WHERE cle = 'v20');
    -- Vente V10 : deux lignes au tarif, parts 600,00 (2 boîtes) et 400,05 -> 10 % de 1 000,05 = 100,005 -> 100,00 (au pair), FAE 5
    INSERT INTO vente (numero, utilisateur_id, type, organisme_id, montant_total, part_organisme, part_patient, statut, canal_organisme,
                       chifa_majoration_code, chifa_majoration_montant, chifa_majoration_taux, chifa_majoration_par_ligne, chifa_fae)
    VALUES ('ZZ203-10', v_user, 'libre', v_org, 1000.05, 1000.05, 0, 'en_cours', 'chifa', 'dix', 100.00, 10, false, 5)
    RETURNING id INTO v_id;
    INSERT INTO t203 VALUES ('v10', v_id);
    INSERT INTO ligne_vente (vente_id, produit_id, lot_id, quantite, prix_unitaire, base_remboursement, taux_remboursement, montant_organisme, montant_patient, chifa_dans_majoration)
    VALUES (v_id, v_prod, v_lot, 2, 300, 300, 100, 600, 0, true) RETURNING id INTO v_id;
    INSERT INTO t203 VALUES ('d', v_id);
    INSERT INTO ligne_vente (vente_id, produit_id, lot_id, quantite, prix_unitaire, base_remboursement, taux_remboursement, montant_organisme, montant_patient, chifa_dans_majoration)
    SELECT id, v_prod, v_lot, 1, 400.05, 400.05, 100, 400.05, 0, true FROM t203 WHERE cle = 'v10' RETURNING id INTO v_id;
    INSERT INTO t203 VALUES ('e', v_id);
    UPDATE vente SET statut = 'validee' WHERE id = (SELECT id FROM t203 WHERE cle = 'v10');
END $$;
SET CONSTRAINTS ALL IMMEDIATE;
SET CONSTRAINTS ALL DEFERRED;

CREATE FUNCTION pg_temp.retour203(p_vente text, p_ligne text, p_quantite int, p_organisme numeric) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    v_user bigint := (SELECT id FROM t203 WHERE cle = 'utilisateur');
    v_ret  bigint;
BEGIN
    INSERT INTO retour_client (vente_id, motif, utilisateur_id, valide_par, mode, montant_rembourse)
    VALUES ((SELECT id FROM t203 WHERE cle = p_vente), 'Test 203', v_user, v_user, 'especes', 0) RETURNING id INTO v_ret;
    INSERT INTO retour_client_ligne (retour_id, ligne_vente_id, quantite, destination, montant, montant_organisme)
    VALUES (v_ret, (SELECT id FROM t203 WHERE cle = p_ligne), p_quantite, 'stock', 0, p_organisme);
END;
$$;

DO $$ BEGIN
    ASSERT (SELECT part_organisme_retenue FROM v_vente_part_organisme WHERE vente_id = (SELECT id FROM t203 WHERE cle = 'v20')) = 3605.00,
        '20 % : 3 333,33 + 266,67 + FAE 5 = 3 605,00';
    ASSERT (SELECT majoration_chifa FROM v_vente_part_organisme WHERE vente_id = (SELECT id FROM t203 WHERE cle = 'v20')) = 266.67, '20 % : 266,67';
    ASSERT (SELECT part_organisme_retenue FROM v_vente_part_organisme WHERE vente_id = (SELECT id FROM t203 WHERE cle = 'v10')) = 1105.05,
        '10 % : 1 000,05 + 100,00 + 5';
END $$;

-- Retour d'une boîte de A (part 500) : majoration rejouée sur ce qui reste = 100,00 + 66,67
SELECT pg_temp.retour203('v20', 'a', 1, 500);
SET CONSTRAINTS ALL IMMEDIATE;
SET CONSTRAINTS ALL DEFERRED;
DO $$ BEGIN
    ASSERT (SELECT majoration_chifa FROM v_vente_part_organisme WHERE vente_id = (SELECT id FROM t203 WHERE cle = 'v20')) = 166.67, 'retour partiel : 166,67';
    ASSERT (SELECT part_organisme_retenue FROM v_vente_part_organisme WHERE vente_id = (SELECT id FROM t203 WHERE cle = 'v20')) = 3005.00,
        'retour partiel : 2 833,33 + 166,67 + 5';
    ASSERT majoration_chifa_restante((SELECT id FROM t203 WHERE cle = 'v20')) = 166.67, 'fonction : 166,67';
END $$;

-- Retour d'une boîte de D (part 300) sur la 10 % : 10 % de 700,05 = 70,005 -> 70,00
SELECT pg_temp.retour203('v10', 'd', 1, 300);
SET CONSTRAINTS ALL IMMEDIATE;
SET CONSTRAINTS ALL DEFERRED;
DO $$ BEGIN
    ASSERT (SELECT majoration_chifa FROM v_vente_part_organisme WHERE vente_id = (SELECT id FROM t203 WHERE cle = 'v10')) = 70.00, '10 % après retour : 70,00';
END $$;

-- Tout ce qui est remboursé est rendu : ni majoration, ni FAE
SELECT pg_temp.retour203('v20', 'a', 1, 500);
SELECT pg_temp.retour203('v20', 'b', 1, 2000);
SELECT pg_temp.retour203('v20', 'c', 1, 333.33);
SET CONSTRAINTS ALL IMMEDIATE;
DO $$ BEGIN
    ASSERT (SELECT part_organisme_retenue FROM v_vente_part_organisme WHERE vente_id = (SELECT id FROM t203 WHERE cle = 'v20')) = 0,
        'tout rendu : créance 0 (ni majoration, ni FAE)';
END $$;

-- 5. Contrôles de la vente
DO $$
BEGIN
    UPDATE vente SET chifa_fae = -1 WHERE id = (SELECT id FROM t203 WHERE cle = 'v10');
    RAISE EXCEPTION 'FAE négatif accepté';
EXCEPTION WHEN check_violation THEN NULL;
END $$;
DO $$
BEGIN
    UPDATE parametre_caisse SET chifa_fae = 1001 WHERE id = 1;
    RAISE EXCEPTION 'FAE au-delà de 1 000 accepté';
EXCEPTION WHEN check_violation THEN NULL;
END $$;

ROLLBACK;
\echo '203 et 204 : tous réussis'
