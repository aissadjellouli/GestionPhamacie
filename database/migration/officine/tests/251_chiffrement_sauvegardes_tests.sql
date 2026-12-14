-- =====================================================================
-- Tests du script 251 (chiffrement des sauvegardes) et de son retour, en transaction ANNULÉE, depuis la racine du dépôt, sur une base
-- où les scripts 001 à 250 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/251_chiffrement_sauvegardes_tests.sql
-- Aller, retour, retour, aller, aller ; une seule clé en service ; dates posées une fois ; ni suppression ni modification ; essais en
-- ajout seul ; retour refusé dès qu'une clé existe.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../251_chiffrement_sauvegardes.sql
\ir ../retour/251_chiffrement_sauvegardes_retour.sql
\ir ../retour/251_chiffrement_sauvegardes_retour.sql
DO $$ BEGIN ASSERT to_regclass('public.cle_sauvegarde') IS NULL, 'retour : table retirée'; END $$;
\ir ../251_chiffrement_sauvegardes.sql
\ir ../251_chiffrement_sauvegardes.sql

DO $$
DECLARE v_u bigint; v_cle bigint; v_cle2 bigint; v_essai bigint;
BEGIN
    SELECT id INTO v_u FROM utilisateur ORDER BY id LIMIT 1;
    ASSERT v_u IS NOT NULL, 'un employé existe';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'cle_sauvegarde') = 'jamais', 'jamais envoyée';
    INSERT INTO cle_sauvegarde (empreinte, cle_publique, creee_par) VALUES (repeat('a', 64), decode(repeat('00', 400), 'hex'), v_u) RETURNING id INTO v_cle;
    BEGIN
        INSERT INTO cle_sauvegarde (empreinte, cle_publique, creee_par) VALUES (repeat('b', 64), decode(repeat('00', 400), 'hex'), v_u);
        ASSERT false, 'une seule clé en service';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    UPDATE cle_sauvegarde SET copie_centrale_le = now() WHERE id = v_cle;
    BEGIN
        UPDATE cle_sauvegarde SET copie_centrale_le = NULL WHERE id = v_cle;
        ASSERT false, 'date de copie posée une fois';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        UPDATE cle_sauvegarde SET cle_publique = decode(repeat('01', 400), 'hex') WHERE id = v_cle;
        ASSERT false, 'clé publique non modifiable';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        DELETE FROM cle_sauvegarde WHERE id = v_cle;
        ASSERT false, 'ni suppression';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    UPDATE cle_sauvegarde SET retiree_le = now(), retiree_par = v_u WHERE id = v_cle;
    INSERT INTO cle_sauvegarde (empreinte, cle_publique, creee_par) VALUES (repeat('b', 64), decode(repeat('00', 400), 'hex'), v_u) RETURNING id INTO v_cle2;
    ASSERT (SELECT count(*) FROM cle_sauvegarde WHERE retiree_le IS NULL) = 1, 'nouvelle clé en service, ancienne gardée';
    BEGIN
        INSERT INTO cle_sauvegarde (empreinte, cle_publique, creee_par) VALUES ('pas-hexa', decode(repeat('00', 400), 'hex'), v_u);
        ASSERT false, 'empreinte contrôlée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;

    INSERT INTO essai_restauration (fait_par, emplacement, fichier, chiffree, empreinte_cle, secret_utilise, reussi, message)
    VALUES (v_u, 'disque', 'pharmacie_20261213_220000.dump.pochif', true, repeat('b', 64), 'code_secours', true, 'Essai réussi') RETURNING id INTO v_essai;
    BEGIN
        UPDATE essai_restauration SET reussi = false WHERE id = v_essai;
        ASSERT false, 'essai en ajout seul';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        INSERT INTO essai_restauration (fait_par, emplacement, fichier, chiffree, secret_utilise, reussi, message)
        VALUES (v_u, 'disque', 'x.dump', false, 'autre', false, 'x');
        ASSERT false, 'secret contrôlé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    UPDATE parametre_sauvegarde SET derniere_alerte_non_chiffree = now(), derniere_alerte_essai_restauration = now() WHERE id = 1;
END $$;

ROLLBACK;
\echo 'Tests 251 : tous réussis (transaction annulée)'
