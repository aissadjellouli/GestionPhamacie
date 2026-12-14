-- =====================================================================
-- Tests du script 240 (début de la période d'essai sans code lié au serveur) et de son retour arrière, en transaction ANNULÉE, depuis la
-- racine du dépôt, sur une base où les scripts 001 à 239 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/240_offre_debut_essai_tests.sql
-- Aller, retour, aller (deux fois chacun) ; une seule ligne ; jamais modifiée, effacée ni vidée ; table locale (jamais envoyée).
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../240_offre_debut_essai.sql
\ir ../retour/240_offre_debut_essai_retour.sql
\ir ../retour/240_offre_debut_essai_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.offre_essai') IS NULL, 'retour : table retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'offre_essai'), 'retour : classement retiré';
END $$;
\ir ../240_offre_debut_essai.sql
\ir ../240_offre_debut_essai.sql

DO $$
DECLARE v_debut timestamptz;
BEGIN
    ASSERT (SELECT count(*) FROM offre_essai) = 1, 'une seule ligne';
    SELECT debut_le INTO v_debut FROM offre_essai;
    ASSERT v_debut <= now(), 'début posé au passage';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'offre_essai') = 'jamais', 'table locale';
    ASSERT (SELECT count(*) FROM pg_trigger WHERE tgrelid = 'offre_essai'::regclass AND NOT tgisinternal) = 2, 'deux déclencheurs';
    BEGIN
        UPDATE offre_essai SET debut_le = now() + interval '1 year';
        ASSERT false, 'modification refusée';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        DELETE FROM offre_essai;
        ASSERT false, 'effacement refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        TRUNCATE offre_essai;
        ASSERT false, 'vidage refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        INSERT INTO offre_essai (id) VALUES (2);
        ASSERT false, 'seconde ligne refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    ASSERT (SELECT debut_le FROM offre_essai) = v_debut, 'début inchangé';
END $$;

\echo 'Tests 240 : tous réussis (transaction annulée)'
ROLLBACK;
