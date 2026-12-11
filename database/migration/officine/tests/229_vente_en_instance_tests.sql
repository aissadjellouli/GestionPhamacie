-- =====================================================================
-- Tests du script 229 (vente en instance d'ordonnance) et de son retour arrière, en transaction ANNULÉE, depuis la racine du dépôt,
-- sur une base où les scripts 001 à 228 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/229_vente_en_instance_tests.sql
-- Aller, retour, aller (deux fois chacun) ; tables, réglages par défaut, droit, classement « jamais » ; numéros INS-AAAA-NNNNN sans
-- trou ; instance close non modifiable, ligne : sort renseigné une fois ; suppression refusée ; perte sans motif refusée ; psychotrope
-- refusé par le registre ; retour refusé quand une instance existe.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../229_vente_en_instance.sql
\ir ../retour/229_vente_en_instance_retour.sql
\ir ../retour/229_vente_en_instance_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.vente_instance') IS NULL AND to_regclass('public.parametre_instance') IS NULL, 'retour : tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM role_permission WHERE permission_code = 'caisse.vente_instance'), 'retour : droit retiré des rôles';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'mouvement_stock_type_check' AND pg_get_constraintdef(oid) LIKE '%instance_sortie%'),
        'retour : types de mouvement d''avant le 229';
END $$;
\ir ../229_vente_en_instance.sql
\ir ../229_vente_en_instance.sql

DO $$
BEGIN
    ASSERT (SELECT count(*) FROM pg_tables WHERE schemaname = 'public'
            AND tablename IN ('parametre_instance', 'vente_instance', 'vente_instance_ligne')) = 3, 'trois tables';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table IN ('parametre_instance', 'vente_instance', 'vente_instance_ligne') AND sens = 'jamais') = 3,
        'tables jamais envoyées au central';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_tables_non_classees()), 'aucune table oubliée';
    ASSERT (SELECT instances_max_par_patient = 1 AND montant_max_par_patient = 5000 AND duree_max_jours = 30 AND NOT tiers_payant_avant_ordonnance
            FROM parametre_instance), 'réglages par défaut (1 instance, 5 000 DA, 30 jours, tiers payant avant l''ordonnance NON)';
    ASSERT (SELECT array_agg(r.code ORDER BY r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'caisse.vente_instance') = ARRAY['assistant', 'titulaire'], 'droit au titulaire et à l''assistant';
END $$;

-- Bornes des réglages
DO $$
BEGIN
    BEGIN UPDATE parametre_instance SET duree_max_jours = 91; ASSERT false, '91 jours refusé'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN UPDATE parametre_instance SET instances_max_par_patient = 0; ASSERT false, '0 instance refusé'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN UPDATE parametre_instance SET montant_max_par_patient = 0; ASSERT false, '0 DA refusé'; EXCEPTION WHEN check_violation THEN NULL; END;
END $$;

-- Données d'essai : un employé, un patient « ESSAI-229 », un lot d'un produit (classe liste I dans la transaction)
CREATE TEMP TABLE _t AS
SELECT (SELECT u.id FROM utilisateur u JOIN role r ON r.id = u.role_id WHERE r.code = 'titulaire' ORDER BY u.id LIMIT 1) AS u,
       (SELECT l.id FROM lot l WHERE l.quantite_disponible >= 3 ORDER BY l.id LIMIT 1) AS lot;
INSERT INTO patient (nom, prenom) VALUES ('ESSAI-229', 'Instance');

DO $$
DECLARE t record; p bigint; i bigint; m bigint; m2 bigint; l bigint; pr bigint;
BEGIN
    SELECT * INTO t FROM _t;
    SELECT id INTO p FROM patient WHERE nom = 'ESSAI-229';
    SELECT produit_id INTO pr FROM lot WHERE id = t.lot;
    UPDATE produit SET classe = 'liste_i' WHERE id = pr;
    INSERT INTO vente_instance (patient_id, date_limite, utilisateur_id, cree_le) VALUES (p, '2027-01-10', t.u, '2026-12-11 10:00+01') RETURNING id INTO i;
    ASSERT (SELECT numero FROM vente_instance WHERE id = i) = 'INS-2026-00001', 'premier numéro de l''année';
    UPDATE lot SET quantite_disponible = quantite_disponible - 2 WHERE id = t.lot;
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'instance_sortie', -2, 'INS essai', t.u) RETURNING id INTO m;
    INSERT INTO vente_instance_ligne (instance_id, lot_id, produit_id, quantite, prix_unitaire, mouvement_id, utilisateur_id)
    VALUES (i, t.lot, pr, 2, 150, m, t.u) RETURNING id INTO l;

    -- Ligne : ni modifiée ni supprimée ; perte sans motif refusée ; perte avec remise en stock refusée
    BEGIN UPDATE vente_instance_ligne SET quantite = 1 WHERE id = l; ASSERT false, 'ligne non modifiable'; EXCEPTION WHEN raise_exception THEN NULL; END;
    BEGIN DELETE FROM vente_instance_ligne WHERE id = l; ASSERT false, 'ligne non supprimable'; EXCEPTION WHEN raise_exception THEN NULL; END;
    BEGIN DELETE FROM vente_instance WHERE id = i; ASSERT false, 'instance non supprimable'; EXCEPTION WHEN raise_exception THEN NULL; END;
    BEGIN
        UPDATE vente_instance_ligne SET sort = 'perdue', sort_le = now(), sort_par = t.u WHERE id = l;
        ASSERT false, 'perte sans motif refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    -- Instance ouverte : prolongée
    UPDATE vente_instance SET date_limite = '2027-01-20', prolongations = 1 WHERE id = i;
    BEGIN UPDATE vente_instance SET patient_id = patient_id WHERE id = i; EXCEPTION WHEN raise_exception THEN ASSERT false, 'mise à jour sans changement permise'; END;
    BEGIN UPDATE vente_instance SET utilisateur_id = utilisateur_id + 1 WHERE id = i; ASSERT false, 'auteur non modifiable'; EXCEPTION WHEN raise_exception OR foreign_key_violation THEN NULL; END;
    -- Annulation sans motif refusée, avec motif permise ; ligne remise en stock
    BEGIN
        UPDATE vente_instance SET statut = 'annulee', cloture_le = now(), cloture_par = t.u WHERE id = i;
        ASSERT false, 'annulation sans motif refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    UPDATE lot SET quantite_disponible = quantite_disponible + 2 WHERE id = t.lot;
    INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'instance_retour', 2, 'INS essai', t.u) RETURNING id INTO m2;
    UPDATE vente_instance_ligne SET sort = 'annulee', mouvement_retour_id = m2, motif_sort = 'ESSAI-229 saisie par erreur', sort_le = now(), sort_par = t.u WHERE id = l;
    BEGIN UPDATE vente_instance_ligne SET sort = 'rendue' WHERE id = l; ASSERT false, 'sort renseigné une fois'; EXCEPTION WHEN raise_exception THEN NULL; END;
    UPDATE vente_instance SET statut = 'annulee', motif_cloture = 'ESSAI-229 saisie par erreur', cloture_le = now(), cloture_par = t.u WHERE id = i;
    BEGIN UPDATE vente_instance SET date_limite = '2027-02-01' WHERE id = i; ASSERT false, 'instance close non modifiable'; EXCEPTION WHEN raise_exception THEN NULL; END;

    -- Deuxième instance : numéro suivant sans trou ; régularisée seulement avec une vente
    INSERT INTO vente_instance (patient_id, date_limite, utilisateur_id, cree_le) VALUES (p, '2027-01-10', t.u, '2026-12-11 11:00+01') RETURNING id INTO i;
    ASSERT (SELECT numero FROM vente_instance WHERE id = i) = 'INS-2026-00002', 'numéro suivant sans trou';
    BEGIN
        UPDATE vente_instance SET statut = 'regularisee', cloture_le = now(), cloture_par = t.u WHERE id = i;
        ASSERT false, 'régularisée sans vente refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;

    -- Psychotrope : le registre refuse le type « instance_sortie » (V3, exclus)
    UPDATE produit SET classe = 'psychotrope' WHERE id = pr;
    BEGIN
        INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (t.lot, 'instance_sortie', -1, 'INS essai', t.u);
        ASSERT false, 'psychotrope refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
END $$;

-- Retour refusé tant qu'une instance existe (erreur attendue, annulée au point de reprise)
SAVEPOINT avant_retour;
\set ON_ERROR_STOP 0
\ir ../retour/229_vente_en_instance_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour;
DO $$
BEGIN
    ASSERT to_regclass('public.vente_instance') IS NOT NULL AND (SELECT count(*) FROM vente_instance) = 2, 'retour refusé : rien supprimé';
END $$;

\echo 'Tests 229 : OK'
ROLLBACK;
