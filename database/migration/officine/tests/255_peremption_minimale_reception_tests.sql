-- =====================================================================
-- Tests du script 255 (durée minimale de péremption à la réception) et de son retour, en transaction ANNULÉE, depuis la racine du
-- dépôt, sur une base où les scripts 001 à 254 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/255_peremption_minimale_reception_tests.sql
-- Aller, aller ; réglage à 6 mois, bornes 0 et 60 ; une seule ligne ; motifs de départ ; table locale ; retour, retour, aller.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../255_peremption_minimale_reception.sql
\ir ../255_peremption_minimale_reception.sql

DO $$
DECLARE v_ok boolean;
BEGIN
    ASSERT (SELECT peremption_min_mois FROM parametre_reception WHERE id = 1) = 6, '6 mois par défaut';
    ASSERT (SELECT count(*) FROM parametre_reception) = 1, 'une seule ligne';
    UPDATE parametre_reception SET peremption_min_mois = 0 WHERE id = 1;
    UPDATE parametre_reception SET peremption_min_mois = 60 WHERE id = 1;
    BEGIN
        UPDATE parametre_reception SET peremption_min_mois = 61 WHERE id = 1;
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'plus de 60 mois refusé';
    BEGIN
        UPDATE parametre_reception SET peremption_min_mois = -1 WHERE id = 1;
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'valeur négative refusée';
    BEGIN
        INSERT INTO parametre_reception (id) VALUES (2);
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'une seule ligne de réglage';

    ASSERT (SELECT count(*) FROM motif_reglable WHERE liste = 'reception_peremption_courte') = 5, 'cinq motifs de départ';
    ASSERT (SELECT systeme FROM motif_reglable WHERE liste = 'reception_peremption_courte' AND code = 'autre'), '« Autre » indispensable';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'parametre_reception') = 'jamais', 'réglage local';
END $$;

\ir ../retour/255_peremption_minimale_reception_retour.sql
\ir ../retour/255_peremption_minimale_reception_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.parametre_reception') IS NULL, 'retour : table retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM motif_reglable WHERE liste = 'reception_peremption_courte'), 'retour : motifs retirés';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'parametre_reception'), 'retour : synchronisation retirée';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_motif_reglable_liste') !~ 'reception_peremption_courte',
        'retour : liste de valeurs d''avant';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_motif_reglable_liste') ~ 'demande_malgre_stock',
        'retour : les autres listes restent';
END $$;

\ir ../255_peremption_minimale_reception.sql
DO $$
BEGIN
    ASSERT (SELECT peremption_min_mois FROM parametre_reception WHERE id = 1) = 6, 'aller après retour : 6 mois';
    ASSERT (SELECT count(*) FROM motif_reglable WHERE liste = 'reception_peremption_courte') = 5, 'aller après retour : motifs';
END $$;

ROLLBACK;
\echo 'Tests 255 : OK'
