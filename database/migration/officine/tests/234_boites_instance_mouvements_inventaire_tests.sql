-- =====================================================================
-- Tests du script 234 (boîtes identifiées d'une instance ; mouvements de stock pendant le comptage d'un inventaire) et de son retour
-- arrière, en transaction ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 001 à 233 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/234_boites_instance_mouvements_inventaire_tests.sql
-- Aller, retour, aller (deux fois chacun) ; statuts et événement ajoutés ; tables classées « jamais » ; mouvement d'un lot en cours de
-- comptage noté (net par transaction, annulé s'il revient à 0 : reprise d'instance), jamais l'ajustement d'inventaire ni un lot pas
-- encore compté ; retour refusé quand une trace existe. Les cas sur plusieurs transactions sont dans les tests C# (StockInventairesSqlTests).
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../234_boites_instance_mouvements_inventaire.sql
\ir ../retour/234_boites_instance_mouvements_inventaire_retour.sql
\ir ../retour/234_boites_instance_mouvements_inventaire_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.vente_instance_boite') IS NULL, 'retour : boîtes d''instance retirées';
    ASSERT to_regclass('public.ligne_inventaire_mouvement') IS NULL, 'retour : mouvements pendant le comptage retirés';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'trg_mouvement_pendant_comptage'), 'retour : déclencheur retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_statut_check' AND pg_get_constraintdef(oid) LIKE '%en_instance%'), 'retour : statut retiré';
    ASSERT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_statut_check' AND pg_get_constraintdef(oid) LIKE '%cedee%'), 'retour : statuts antérieurs gardés';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table IN ('vente_instance_boite', 'ligne_inventaire_mouvement')), 'retour : classement retiré';
END $$;
\ir ../234_boites_instance_mouvements_inventaire.sql
\ir ../234_boites_instance_mouvements_inventaire.sql

DO $$
BEGIN
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table IN ('vente_instance_boite', 'ligne_inventaire_mouvement') AND sens = 'jamais') = 2,
        'tables classées jamais';
    ASSERT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_statut_check' AND pg_get_constraintdef(oid) LIKE '%perdue%'), 'statut perdue';
    ASSERT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_evenement_type_check' AND pg_get_constraintdef(oid) LIKE '%''instance''%'),
        'événement instance';
    ASSERT (SELECT count(*) FROM pg_trigger WHERE tgname = 'trg_mouvement_pendant_comptage') = 1, 'un seul déclencheur';
END $$;

CREATE TEMP TABLE essai_234 ON COMMIT DROP AS
SELECT (SELECT id FROM utilisateur ORDER BY id LIMIT 1) AS u,
       (SELECT l.id FROM lot l WHERE l.quantite_disponible >= 5 AND NOT EXISTS (
            SELECT 1 FROM ligne_inventaire li JOIN inventaire i ON i.id = li.inventaire_id WHERE li.lot_id = l.id AND i.statut = 'en_cours')
        ORDER BY l.id LIMIT 1) AS lot,
       (SELECT l.id FROM lot l WHERE l.quantite_disponible >= 1 AND NOT EXISTS (
            SELECT 1 FROM ligne_inventaire li JOIN inventaire i ON i.id = li.inventaire_id WHERE li.lot_id = l.id AND i.statut = 'en_cours')
        ORDER BY l.id DESC LIMIT 1) AS autre;

DO $$
DECLARE t record; v_inv bigint; v_ligne bigint; v_autre bigint; r record; ok boolean;
BEGIN
    SELECT * INTO t FROM essai_234;
    ASSERT t.u IS NOT NULL AND t.lot IS NOT NULL AND t.autre IS NOT NULL AND t.lot <> t.autre, 'un employé et deux lots sont nécessaires au test';
    INSERT INTO inventaire (rayon, commence_par) VALUES ('ESSAI-234-TEST', t.u) RETURNING id INTO v_inv;
    -- Ligne déjà comptée (comptage en cours) ; l'autre lot pas encore compté
    INSERT INTO ligne_inventaire (inventaire_id, lot_id, compte, theorique, compte_par, compte_le, statut)
    VALUES (v_inv, t.lot, 4, 5, t.u, now(), 'compte') RETURNING id INTO v_ligne;
    INSERT INTO ligne_inventaire (inventaire_id, lot_id) VALUES (v_inv, t.autre) RETURNING id INTO v_autre;

    -- Lot pas encore compté : rien n'est noté ; ajustement d'inventaire : jamais noté
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.autre, 'vente', -1, 'ESSAI-234', t.u);
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'ajustement_inventaire', -1, 'ESSAI-234', t.u);
    ASSERT NOT EXISTS (SELECT 1 FROM ligne_inventaire_mouvement), 'rien noté hors comptage ni pour un ajustement';

    -- Reprise d'une instance : boîtes remises (+2) puis vendues (-2) dans la même transaction : rien à demander
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'instance_retour', 2, 'ESSAI-234', t.u);
    ASSERT (SELECT quantite FROM ligne_inventaire_mouvement WHERE ligne_id = v_ligne) = 2, 'entrée notée';
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'vente', -2, 'ESSAI-234', t.u);
    ASSERT NOT EXISTS (SELECT 1 FROM ligne_inventaire_mouvement WHERE ligne_id = v_ligne), 'entrée et sortie de la même transaction annulées';

    -- Vente pendant le comptage : notée sur la ligne, nette par transaction, types et mouvements gardés
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'vente', -1, 'ESSAI-234', t.u);
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'instance_sortie', -2, 'ESSAI-234', t.u);
    SELECT * INTO r FROM ligne_inventaire_mouvement WHERE ligne_id = v_ligne;
    ASSERT r.quantite = -3, 'sorties cumulées';
    ASSERT r.types = ARRAY['instance_sortie', 'vente'], 'types gardés';
    ASSERT cardinality(r.mouvements) = 2, 'mouvements gardés';
    ASSERT r.reponse IS NULL AND NOT r.automatique, 'question en attente';

    -- Réponse : cohérente (réponse, nombre, date ensemble)
    ok := false;
    BEGIN UPDATE ligne_inventaire_mouvement SET reponse = 'comptees' WHERE id = r.id;
    EXCEPTION WHEN check_violation THEN ok := true; END;
    ASSERT ok, 'réponse sans nombre refusée';
    UPDATE ligne_inventaire_mouvement SET reponse = 'en_partie', comptees = 1, repondu_par = t.u, repondu_le = now() WHERE id = r.id;

    -- Ligne supprimée : ses mouvements aussi (ON DELETE CASCADE)
    DELETE FROM ligne_inventaire WHERE id = v_ligne;
    ASSERT NOT EXISTS (SELECT 1 FROM ligne_inventaire_mouvement), 'mouvements supprimés avec la ligne';
    INSERT INTO ligne_inventaire (inventaire_id, lot_id, compte, theorique, compte_par, compte_le, statut)
    VALUES (v_inv, t.lot, 4, 5, t.u, now(), 'compte');
END $$;

-- Relecture du 2026-12-11 : heure réelle du mouvement (pas le début de la transaction) et lot verrouillé par le déclencheur
DO $$
BEGIN
    ASSERT (SELECT pg_get_expr(d.adbin, d.adrelid) FROM pg_attrdef d JOIN pg_attribute a ON a.attrelid = d.adrelid AND a.attnum = d.adnum
            WHERE d.adrelid = 'public.ligne_inventaire_mouvement'::regclass AND a.attname = 'le') = 'clock_timestamp()', 'le : clock_timestamp()';
    ASSERT position('FOR NO KEY UPDATE' IN pg_get_functiondef('public.noter_mouvement_pendant_comptage'::regproc)) > 0, 'lot verrouillé';
    ASSERT position('clock_timestamp()' IN pg_get_functiondef('public.noter_mouvement_pendant_comptage'::regproc)) > 0, 'heure réelle';
END $$;

-- Retour refusé quand un mouvement noté existe (le DO du retour lève une exception : rien n'est modifié)
DO $$
DECLARE t record;
BEGIN
    SELECT * INTO t FROM essai_234;
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'retour_client', 1, 'ESSAI-234', t.u);
    ASSERT EXISTS (SELECT 1 FROM ligne_inventaire_mouvement), 'entrée notée';
END $$;
SAVEPOINT avant_retour;
\set ON_ERROR_STOP 0
\ir ../retour/234_boites_instance_mouvements_inventaire_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour;
DO $$
BEGIN
    ASSERT to_regclass('public.ligne_inventaire_mouvement') IS NOT NULL, 'retour refusé : table gardée';
END $$;

ROLLBACK;
\echo 'Tests du script 234 : OK (transaction annulée)'
