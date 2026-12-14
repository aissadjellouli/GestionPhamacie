-- =====================================================================
-- Tests du script 242 (n° d'attestation de classification d'un produit) et de son retour arrière, en transaction ANNULÉE, depuis la
-- racine du dépôt, sur une base où les scripts 001 à 241 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/242_produit_numero_attestation_classification_tests.sql
-- Aller, retour, retour, aller, aller ; colonne facultative bornée ; valeurs existantes inchangées.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../242_produit_numero_attestation_classification.sql
\ir ../retour/242_produit_numero_attestation_classification_retour.sql
\ir ../retour/242_produit_numero_attestation_classification_retour.sql
DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'produit' AND column_name = 'numero_attestation_classification'),
        'retour : colonne retirée';
END $$;
\ir ../242_produit_numero_attestation_classification.sql
\ir ../242_produit_numero_attestation_classification.sql

DO $$
DECLARE v_id bigint;
BEGIN
    ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'produit' AND column_name = 'numero_attestation_classification'
                   AND is_nullable = 'YES'), 'colonne facultative';
    ASSERT NOT EXISTS (SELECT 1 FROM produit WHERE numero_attestation_classification IS NOT NULL), 'aucune donnée posée par le script';
    SELECT id INTO v_id FROM produit LIMIT 1;
    IF v_id IS NOT NULL THEN
        UPDATE produit SET numero_attestation_classification = 'ATT-2026-001' WHERE id = v_id;
        BEGIN
            UPDATE produit SET numero_attestation_classification = '' WHERE id = v_id;
            ASSERT false, 'vide refusé';
        EXCEPTION WHEN check_violation THEN NULL;
        END;
        BEGIN
            UPDATE produit SET numero_attestation_classification = ' ATT ' WHERE id = v_id;
            ASSERT false, 'espaces en tête ou en queue refusés';
        EXCEPTION WHEN check_violation THEN NULL;
        END;
        BEGIN
            UPDATE produit SET numero_attestation_classification = repeat('A', 61) WHERE id = v_id;
            ASSERT false, '61 caractères refusés';
        EXCEPTION WHEN check_violation THEN NULL;
        END;
        UPDATE produit SET numero_attestation_classification = repeat('A', 60) WHERE id = v_id;
        UPDATE produit SET numero_attestation_classification = NULL WHERE id = v_id;
    END IF;
END $$;

\echo 'Tests 242 : tous réussis (transaction annulée)'
ROLLBACK;
