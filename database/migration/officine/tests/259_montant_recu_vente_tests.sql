-- =====================================================================
-- Tests du script 259 (montant reçu en espèces) et de son retour, en transaction ANNULÉE, depuis la racine du dépôt, sur une base
-- où les scripts 001 à 258 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/259_montant_recu_vente_tests.sql
-- Aller, aller ; contrainte (espèces seulement, au moins le montant) ; gardé à l'officine ; retour, retour, aller.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../259_montant_recu_vente.sql
\ir ../259_montant_recu_vente.sql

DO $$
DECLARE
    v_ok boolean;
    v_user bigint := (SELECT min(id) FROM utilisateur);
    v_vente bigint;
BEGIN
    ASSERT (SELECT colonnes_exclues FROM sync_table WHERE nom_table = 'paiement') @> '{montant_recu,cheque_tireur}', 'gardé à l''officine';
    INSERT INTO vente (numero, type, utilisateur_id, statut, montant_total, part_patient)
    VALUES ('T259-1', 'libre', v_user, 'validee', 750, 750) RETURNING id INTO v_vente;
    INSERT INTO paiement (vente_id, mode, montant, utilisateur_id, montant_recu) VALUES (v_vente, 'especes', 750, v_user, 1000);
    ASSERT (SELECT montant_recu - montant FROM paiement WHERE vente_id = v_vente) = 250, 'rendu déduit';
    BEGIN
        INSERT INTO paiement (vente_id, mode, montant, utilisateur_id, montant_recu) VALUES (v_vente, 'especes', 750, v_user, 700);
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'reçu inférieur au montant refusé';
    BEGIN
        INSERT INTO paiement (vente_id, mode, montant, utilisateur_id, montant_recu) VALUES (v_vente, 'carte', 750, v_user, 750);
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'montant reçu sur une carte refusé';
END $$;

\ir ../retour/259_montant_recu_vente_retour.sql
\ir ../retour/259_montant_recu_vente_retour.sql

DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'paiement' AND column_name = 'montant_recu'), 'colonne retirée';
    ASSERT NOT ((SELECT colonnes_exclues FROM sync_table WHERE nom_table = 'paiement') @> '{montant_recu}'), 'exclusion retirée';
END $$;

\ir ../259_montant_recu_vente.sql

DO $$
BEGIN
    ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'paiement' AND column_name = 'montant_recu'), 'aller après retour';
    RAISE NOTICE 'Tests 259 : OK';
END $$;

ROLLBACK;
