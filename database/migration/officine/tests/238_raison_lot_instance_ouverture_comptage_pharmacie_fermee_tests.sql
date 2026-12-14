-- =====================================================================
-- Tests du script 238 (raison du lot à la prise en instance ; lot d'inventaire ouvert ; pharmacie fermée dans la transaction ; fiche en
-- conflit d'une mise en relation ; mouvements gelés de la reprise) et de son retour arrière, en transaction ANNULÉE, depuis la racine du
-- dépôt, sur une base où les scripts 001 à 237 sont passés et où aucun inventaire complet n'est en cours :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/238_raison_lot_instance_ouverture_comptage_pharmacie_fermee_tests.sql
-- Aller, retour, aller (deux fois chacun) ; raison du lot (liste fermée) ; mouvement d'un lot ouvert mais pas encore compté noté ;
-- pharmacie fermée : vente refusée (P0001), ajustement d'un lot de la campagne accepté, ajustement d'un autre lot refusé, pharmacie
-- ouverte : rien de refusé ; fiche en conflit (pas elle-même, pas une fiche reliée) ; nombre gelé borné ; retour refusé quand une
-- raison de lot est enregistrée. Les cas sur plusieurs transactions (lancement pendant une vente) sont dans les tests C#.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../238_raison_lot_instance_ouverture_comptage_pharmacie_fermee.sql
\ir ../retour/238_raison_lot_instance_ouverture_comptage_pharmacie_fermee_retour.sql
\ir ../retour/238_raison_lot_instance_ouverture_comptage_pharmacie_fermee_retour.sql
DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'vente_instance_ligne' AND column_name = 'raison_lot'), 'retour : raison retirée';
    ASSERT to_regclass('public.ligne_inventaire_ouverture') IS NULL, 'retour : ouvertures retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'trg_mouvement_pharmacie_fermee'), 'retour : contrôle en base retiré';
    ASSERT (SELECT count(*) FROM pg_trigger WHERE tgname = 'trg_mouvement_pendant_comptage') = 1, 'retour : déclencheur du 234 gardé';
    ASSERT position('ligne_inventaire_ouverture' IN pg_get_functiondef('noter_mouvement_pendant_comptage()'::regprocedure)) = 0,
        'retour : fonction du 234 rétablie';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'confrere' AND column_name = 'relation_conflit_id'), 'retour : conflit retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'legere_reprise' AND column_name = 'geles'), 'retour : gelés retirés';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'ligne_inventaire_ouverture'), 'retour : classement retiré';
END $$;
\ir ../238_raison_lot_instance_ouverture_comptage_pharmacie_fermee.sql
\ir ../238_raison_lot_instance_ouverture_comptage_pharmacie_fermee.sql

DO $$
BEGIN
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'ligne_inventaire_ouverture') = 'jamais', 'table classée jamais';
    ASSERT (SELECT count(*) FROM pg_trigger WHERE tgname IN ('trg_mouvement_pendant_comptage', 'trg_mouvement_pharmacie_fermee')) = 2, 'déclencheurs posés une fois';
    ASSERT (SELECT count(*) FROM pg_constraint WHERE conname IN ('ck_vente_instance_ligne_raison_lot', 'fk_confrere_relation_conflit',
            'ck_confrere_relation_conflit', 'ck_legere_reprise_geles')) = 4, 'contraintes posées une fois';
    ASSERT NOT EXISTS (SELECT 1 FROM campagne_inventaire WHERE statut = 'en_cours'), 'aucun inventaire complet en cours sur la base de test';
END $$;

CREATE TEMP TABLE essai_238 ON COMMIT DROP AS
SELECT (SELECT id FROM utilisateur ORDER BY id LIMIT 1) AS u,
       (SELECT l.id FROM lot l WHERE l.quantite_disponible >= 5 AND NOT EXISTS (
            SELECT 1 FROM ligne_inventaire li JOIN inventaire i ON i.id = li.inventaire_id WHERE li.lot_id = l.id AND i.statut = 'en_cours')
        ORDER BY l.id LIMIT 1) AS lot,
       (SELECT l.id FROM lot l WHERE l.quantite_disponible >= 1 AND NOT EXISTS (
            SELECT 1 FROM ligne_inventaire li JOIN inventaire i ON i.id = li.inventaire_id WHERE li.lot_id = l.id AND i.statut = 'en_cours')
        ORDER BY l.id DESC LIMIT 1) AS autre;

-- A. Raison du lot : liste fermée (protection d'ajout seul des lignes d'instance suspendue dans cette transaction annulée)
ALTER TABLE vente_instance_ligne DISABLE TRIGGER USER;
DO $$
BEGIN
    BEGIN
        UPDATE vente_instance_ligne SET raison_lot = 'inconnue' WHERE id = (SELECT min(id) FROM vente_instance_ligne);
        IF FOUND THEN RAISE EXCEPTION 'raison hors liste acceptée'; END IF;
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- B. Lot ouvert pas encore compté : mouvement noté
DO $$
DECLARE t record; v_inv bigint; v_ligne bigint; v_autre bigint;
BEGIN
    SELECT * INTO t FROM essai_238;
    ASSERT t.u IS NOT NULL AND t.lot IS NOT NULL AND t.autre IS NOT NULL AND t.lot <> t.autre, 'un employé et deux lots sont nécessaires au test';
    INSERT INTO inventaire (rayon, commence_par) VALUES ('ESSAI-238-TEST', t.u) RETURNING id INTO v_inv;
    INSERT INTO ligne_inventaire (inventaire_id, lot_id) VALUES (v_inv, t.lot) RETURNING id INTO v_ligne;
    INSERT INTO ligne_inventaire (inventaire_id, lot_id) VALUES (v_inv, t.autre) RETURNING id INTO v_autre;
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'vente', -1, 'ESSAI-238', t.u);
    ASSERT NOT EXISTS (SELECT 1 FROM ligne_inventaire_mouvement WHERE ligne_id = v_ligne), 'lot ni ouvert ni compté : rien de noté';
    INSERT INTO ligne_inventaire_ouverture (ligne_id, utilisateur_id) VALUES (v_ligne, t.u);
    BEGIN
        INSERT INTO ligne_inventaire_ouverture (ligne_id, utilisateur_id) VALUES (v_ligne, t.u);
        RAISE EXCEPTION 'deux ouvertures du même employé';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'vente', -2, 'ESSAI-238', t.u);
    ASSERT (SELECT quantite FROM ligne_inventaire_mouvement WHERE ligne_id = v_ligne) = -2, 'lot ouvert : vente notée dès l''ouverture';
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.autre, 'vente', -1, 'ESSAI-238', t.u);
    ASSERT NOT EXISTS (SELECT 1 FROM ligne_inventaire_mouvement WHERE ligne_id = v_autre), 'autre lot pas ouvert : rien de noté';
    UPDATE inventaire SET statut = 'annule' WHERE id = v_inv;
END $$;

-- C. Pharmacie fermée : contrôle dans la transaction
DO $$
DECLARE t record; v_c bigint; v_inv bigint; ok boolean;
BEGIN
    SELECT * INTO t FROM essai_238;
    -- Pharmacie ouverte : rien de refusé
    INSERT INTO campagne_inventaire (mode, commence_par) VALUES ('ouverte', t.u) RETURNING id INTO v_c;
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'vente', -1, 'ESSAI-238', t.u);
    UPDATE campagne_inventaire SET statut = 'annulee' WHERE id = v_c;
    -- Pharmacie fermée
    INSERT INTO campagne_inventaire (mode, commence_par) VALUES ('fermee', t.u) RETURNING id INTO v_c;
    ok := false;
    BEGIN
        INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'vente', -1, 'ESSAI-238', t.u);
    EXCEPTION WHEN raise_exception THEN ok := SQLERRM LIKE 'Inventaire complet en cours, pharmacie fermée%';
    END;
    ASSERT ok, 'pharmacie fermée : vente refusée en base';
    ok := false;
    BEGIN
        INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'ajustement_inventaire', -1, 'ESSAI-238', t.u);
    EXCEPTION WHEN raise_exception THEN ok := true;
    END;
    ASSERT ok, 'pharmacie fermée : ajustement d''un lot hors campagne refusé';
    INSERT INTO inventaire (rayon, commence_par, campagne_id) VALUES ('ESSAI-238-CAMPAGNE', t.u, v_c) RETURNING id INTO v_inv;
    INSERT INTO ligne_inventaire (inventaire_id, lot_id) VALUES (v_inv, t.lot);
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'ajustement_inventaire', -1, 'ESSAI-238', t.u);
    UPDATE inventaire SET statut = 'annule' WHERE id = v_inv;
    UPDATE campagne_inventaire SET statut = 'annulee' WHERE id = v_c;
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'vente', -1, 'ESSAI-238', t.u);
END $$;

-- D. Fiche en conflit, E. nombre gelé
DO $$
DECLARE t record; c1 bigint; c2 bigint;
BEGIN
    SELECT * INTO t FROM essai_238;
    INSERT INTO confrere (nom, cree_par, officine_reseau, equipe_tracodex) VALUES ('Pharmacie Essai 238 reliée', t.u, gen_random_uuid(), true) RETURNING id INTO c1;
    INSERT INTO confrere (nom, cree_par, relation_legere, relation_etat, relation_maj) VALUES ('Pharmacie Essai 238 en attente', t.u, gen_random_uuid(), 'demandee', now())
        RETURNING id INTO c2;
    UPDATE confrere SET relation_conflit_id = c1 WHERE id = c2;
    BEGIN
        UPDATE confrere SET relation_conflit_id = c2 WHERE id = c2;
        RAISE EXCEPTION 'fiche en conflit avec elle-même';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE confrere SET relation_conflit_id = c2 WHERE id = c1;
        RAISE EXCEPTION 'conflit sans mise en relation';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    DELETE FROM confrere WHERE id = c1;
    ASSERT (SELECT relation_conflit_id FROM confrere WHERE id = c2) IS NULL, 'fiche supprimée : conflit effacé';
    IF NOT EXISTS (SELECT 1 FROM legere_reprise) THEN INSERT INTO legere_reprise (etat) VALUES ('disponible'); END IF;
    UPDATE legere_reprise SET geles = 3;
    BEGIN
        UPDATE legere_reprise SET geles = -1;
        RAISE EXCEPTION 'nombre gelé négatif';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Retour refusé quand une raison de lot est enregistrée
ALTER TABLE vente_instance_ligne DISABLE TRIGGER USER;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM vente_instance_ligne) THEN
        UPDATE vente_instance_ligne SET raison_lot = 'abimee' WHERE id = (SELECT min(id) FROM vente_instance_ligne);
    END IF;
END $$;
ALTER TABLE vente_instance_ligne ENABLE TRIGGER USER;
SAVEPOINT avant_retour;
\set ON_ERROR_STOP 0
\ir ../retour/238_raison_lot_instance_ouverture_comptage_pharmacie_fermee_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour;
DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM vente_instance_ligne) OR EXISTS (SELECT 1 FROM information_schema.columns
        WHERE table_name = 'vente_instance_ligne' AND column_name = 'raison_lot'), 'retour refusé : raison gardée';
END $$;

ROLLBACK;
\echo 'Tests du script 238 : OK (transaction annulée)'
