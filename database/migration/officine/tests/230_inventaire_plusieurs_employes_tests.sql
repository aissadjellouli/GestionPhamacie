-- =====================================================================
-- Tests du script 230 (inventaire à plusieurs employés, répartition des rayons) et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, sur une base où les scripts 001 à 229 sont passés (au moins un lot et un employé) :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/230_inventaire_plusieurs_employes_tests.sql
-- Aller, retour, aller (deux fois chacun) ; tables, réglages par défaut, listes de valeurs, classement « jamais » ; reprise des
-- lignes déjà comptées d'un inventaire en cours (une seule fois) ; une réservation par produit et par inventaire ; rayon attribué
-- une fois par employé ; total gardé par le retour.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../230_inventaire_plusieurs_employes.sql
\ir ../retour/230_inventaire_plusieurs_employes_retour.sql
\ir ../retour/230_inventaire_plusieurs_employes_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.ligne_inventaire_compte') IS NULL AND to_regclass('public.parametre_inventaire_equipe') IS NULL
       AND to_regclass('public.inventaire_reservation') IS NULL AND to_regclass('public.campagne_rayon_employe') IS NULL, 'retour : tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table IN ('parametre_inventaire_equipe', 'ligne_inventaire_compte',
        'inventaire_reservation', 'campagne_rayon_employe')), 'retour : classement retiré';
END $$;

-- Inventaire en cours déjà compté avant le 230 (ligne comptée 7 par un employé) : repris au nom de cet employé
CREATE TEMP TABLE essai_230 ON COMMIT DROP AS
SELECT (SELECT id FROM utilisateur ORDER BY id LIMIT 1) AS u, (SELECT id FROM lot ORDER BY id LIMIT 1) AS lot, 0::bigint AS inv, 0::bigint AS ligne;
DO $$
DECLARE t record; v_inv bigint; v_ligne bigint;
BEGIN
    SELECT * INTO t FROM essai_230;
    ASSERT t.u IS NOT NULL AND t.lot IS NOT NULL, 'un employé et un lot sont nécessaires au test';
    INSERT INTO inventaire (rayon, commence_par) VALUES ('ESSAI-230-TEST', t.u) RETURNING id INTO v_inv;
    INSERT INTO ligne_inventaire (inventaire_id, lot_id, compte, theorique, compte_par, compte_le, statut)
    VALUES (v_inv, t.lot, 7, 7, t.u, now(), 'compte') RETURNING id INTO v_ligne;
    UPDATE essai_230 SET inv = v_inv, ligne = v_ligne;
END $$;

\ir ../230_inventaire_plusieurs_employes.sql
\ir ../230_inventaire_plusieurs_employes.sql

DO $$
DECLARE t record;
BEGIN
    SELECT * INTO t FROM essai_230;
    ASSERT (SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tablename IN ('parametre_inventaire_equipe', 'ligne_inventaire_compte',
            'inventaire_reservation', 'campagne_rayon_employe')) = 4, 'quatre tables';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table IN ('parametre_inventaire_equipe', 'ligne_inventaire_compte', 'inventaire_reservation',
            'campagne_rayon_employe') AND sens = 'jamais') = 4, 'tables jamais envoyées au central';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_tables_non_classees()), 'aucune table oubliée';
    ASSERT (SELECT comptage = 'plusieurs' AND repartition = 'conseilles' FROM parametre_inventaire_equipe), 'réglages par défaut (plusieurs, conseillés)';
    ASSERT (SELECT count(*) FROM parametre_inventaire_equipe) = 1, 'une seule ligne de réglages';
    -- Reprise : une seule ligne (deux passages), au nom du dernier employé, même total
    ASSERT (SELECT count(*) FROM ligne_inventaire_compte WHERE ligne_id = t.ligne) = 1, 'reprise faite une seule fois';
    ASSERT (SELECT compte = 7 AND utilisateur_id = t.u FROM ligne_inventaire_compte WHERE ligne_id = t.ligne), 'reprise au nom du dernier employé';
END $$;

-- Listes de valeurs
DO $$
BEGIN
    BEGIN
        UPDATE parametre_inventaire_equipe SET comptage = 'tous';
        ASSERT false, 'comptage hors liste refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE parametre_inventaire_equipe SET repartition = 'libre';
        ASSERT false, 'répartition hors liste refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    UPDATE parametre_inventaire_equipe SET comptage = 'un_seul', repartition = 'imposes';
    BEGIN
        INSERT INTO parametre_inventaire_equipe (id) VALUES (2);
        ASSERT false, 'une seule ligne de réglages';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Comptes, réservations, rayons attribués
DO $$
DECLARE t record; v_campagne bigint; v_produit bigint;
BEGIN
    SELECT * INTO t FROM essai_230;
    SELECT produit_id INTO v_produit FROM lot WHERE id = t.lot;
    BEGIN
        INSERT INTO ligne_inventaire_compte (ligne_id, utilisateur_id, compte) VALUES (t.ligne, t.u, 3);
        ASSERT false, 'un seul compte par employé et par ligne';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    BEGIN
        UPDATE ligne_inventaire_compte SET compte = -1 WHERE ligne_id = t.ligne;
        ASSERT false, 'compte négatif refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    INSERT INTO inventaire_reservation (inventaire_id, produit_id, utilisateur_id) VALUES (t.inv, v_produit, t.u);
    BEGIN
        INSERT INTO inventaire_reservation (inventaire_id, produit_id, utilisateur_id) VALUES (t.inv, v_produit, t.u);
        ASSERT false, 'un seul employé par produit et par inventaire';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    INSERT INTO campagne_inventaire (mode, statut, commence_par) VALUES ('ouverte', 'annulee', t.u) RETURNING id INTO v_campagne;
    INSERT INTO campagne_rayon_employe (campagne_id, rayon, utilisateur_id, nature, par) VALUES (v_campagne, 'ESSAI-230-TEST', t.u, 'attribue', t.u);
    BEGIN
        INSERT INTO campagne_rayon_employe (campagne_id, rayon, utilisateur_id, nature, par) VALUES (v_campagne, 'ESSAI-230-TEST', t.u, 'aide', t.u);
        ASSERT false, 'un rayon une fois par employé';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO campagne_rayon_employe (campagne_id, rayon, utilisateur_id, nature, par) VALUES (v_campagne, 'ESSAI-230-AUTRE', t.u, 'chef', t.u);
        ASSERT false, 'nature hors liste refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Retour avec des données : le total de la ligne reste
\ir ../retour/230_inventaire_plusieurs_employes_retour.sql
DO $$
DECLARE t record;
BEGIN
    SELECT * INTO t FROM essai_230;
    ASSERT (SELECT compte FROM ligne_inventaire WHERE id = t.ligne) = 7, 'retour : total de la ligne gardé';
END $$;
\ir ../230_inventaire_plusieurs_employes.sql

\echo 'Tests 230 : OK'
ROLLBACK;
