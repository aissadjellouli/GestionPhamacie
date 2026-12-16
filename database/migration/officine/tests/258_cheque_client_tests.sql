-- =====================================================================
-- Tests du script 258 (chèque client) et de son retour, en transaction ANNULÉE, depuis la racine du dépôt, sur une base où
-- les scripts 001 à 257 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/258_cheque_client_tests.sql
-- Aller, aller ; colonnes et contraintes du chèque ; impayé d'une vente payée par chèque (dette rattachée à la vente, sortie du
-- compte bancaire, un seul impayé par chèque) ; retour, retour, aller.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../258_cheque_client.sql
\ir ../258_cheque_client.sql

-- Cas d'essai annulé ensuite (ses mouvements de dette ne s'effacent pas et bloqueraient le retour, voulu)
SAVEPOINT essai;
DO $$
DECLARE
    v_ok boolean;
    v_user bigint := (SELECT min(id) FROM utilisateur);
    v_patient bigint;
    v_vente bigint;
    v_paiement bigint;
    v_compte bigint;
    v_remise bigint;
    v_impaye bigint;
BEGIN
    ASSERT (SELECT count(*) FROM information_schema.columns WHERE table_name = 'paiement'
            AND column_name IN ('cheque_numero', 'cheque_banque', 'cheque_date', 'cheque_tireur')) = 4, 'colonnes du chèque';
    ASSERT (SELECT NOT convalidated FROM pg_constraint WHERE conname = 'ck_paiement_cheque_complet'), 'anciens paiements non contrôlés';
    ASSERT (SELECT colonnes_exclues FROM sync_table WHERE nom_table = 'paiement') @> '{cheque_tireur,cheque_numero}', 'coordonnées gardées à l''officine';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'cheque_impaye') = 'montante', 'impayés montants';

    INSERT INTO patient (nom, prenom) VALUES ('Essai258', 'Patient') RETURNING id INTO v_patient;
    INSERT INTO vente (numero, type, patient_id, utilisateur_id, statut, montant_total, part_patient)
    VALUES ('T258-1', 'libre', v_patient, v_user, 'validee', 1500, 1500) RETURNING id INTO v_vente;

    -- Chèque incomplet ou sans patient : refusé
    BEGIN
        INSERT INTO paiement (vente_id, patient_id, mode, montant, utilisateur_id) VALUES (v_vente, v_patient, 'cheque', 1500, v_user);
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'chèque sans n° refusé';
    BEGIN
        INSERT INTO paiement (vente_id, mode, montant, utilisateur_id, cheque_numero, cheque_banque, cheque_date, cheque_tireur)
        VALUES (v_vente, 'cheque', 1500, v_user, '1234567', 'BNA', current_date, 'Essai Tireur');
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'chèque sans patient refusé';
    BEGIN
        INSERT INTO paiement (vente_id, patient_id, mode, montant, utilisateur_id, cheque_numero) VALUES (v_vente, v_patient, 'especes', 1500, v_user, '1');
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'n° de chèque sur des espèces refusé';

    INSERT INTO paiement (vente_id, patient_id, mode, montant, utilisateur_id, cheque_numero, cheque_banque, cheque_date, cheque_tireur)
    VALUES (v_vente, v_patient, 'cheque', 1500, v_user, '1234567', 'BNA', current_date, 'Essai Tireur') RETURNING id INTO v_paiement;
    INSERT INTO compte_tresorerie (nom, type) VALUES ('Banque essai 258', 'banque') RETURNING id INTO v_compte;
    INSERT INTO remise_cheques (compte_id, date_remise, utilisateur_id) VALUES (v_compte, current_date, v_user) RETURNING id INTO v_remise;
    INSERT INTO remise_cheque_paiement (remise_id, paiement_id) VALUES (v_remise, v_paiement);
    ASSERT NOT EXISTS (SELECT 1 FROM v_vente_credit WHERE vente_id = v_vente), 'vente payée : aucun crédit';

    -- Impayé : dette du patient rattachée à la vente, sortie du compte (montant + frais)
    PERFORM credit_contexte('cheque_impaye', v_vente, v_user, NULL, 'Chèque n° 1234567 impayé');
    UPDATE patient SET solde_credit = solde_credit + 1500 WHERE id = v_patient;
    INSERT INTO cheque_impaye (paiement_id, remise_id, patient_id, date_rejet, montant, frais, motif, credit_mouvement_id, utilisateur_id)
    VALUES (v_paiement, v_remise, v_patient, current_date, 1500, 200, 'Sans provision',
            currval(pg_get_serial_sequence('credit_mouvement', 'id')), v_user) RETURNING id INTO v_impaye;
    INSERT INTO cheque_impaye_vente (cheque_impaye_id, vente_id, montant) VALUES (v_impaye, v_vente, 1500);
    ASSERT (SELECT type FROM credit_mouvement WHERE id = (SELECT credit_mouvement_id FROM cheque_impaye WHERE id = v_impaye)) = 'cheque_impaye',
        'mouvement de dette « cheque_impaye »';
    ASSERT (SELECT reste FROM v_vente_credit WHERE vente_id = v_vente) = 1500, 'reste dû sur la vente';
    ASSERT (SELECT montant FROM v_mouvement_tresorerie WHERE nature = 'cheque_impaye' AND source_id = v_impaye AND sens = 'sortie') = 1700,
        'sortie du compte : montant et frais';
    BEGIN
        INSERT INTO cheque_impaye (paiement_id, remise_id, patient_id, date_rejet, montant, motif, credit_mouvement_id, utilisateur_id)
        VALUES (v_paiement, v_remise, v_patient, current_date, 1500, 'Deux fois', currval(pg_get_serial_sequence('credit_mouvement', 'id')), v_user);
        v_ok := false;
    EXCEPTION WHEN unique_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'un seul impayé par chèque';
END $$;
ROLLBACK TO SAVEPOINT essai;

\ir ../retour/258_cheque_client_retour.sql
\ir ../retour/258_cheque_client_retour.sql

DO $$
BEGIN
    ASSERT to_regclass('public.cheque_impaye') IS NULL, 'table retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'paiement' AND column_name = 'cheque_tireur'), 'colonne retirée';
    ASSERT pg_get_viewdef('v_credit_accorde'::regclass) !~ 'cheque_impaye', 'crédit d''avant';
    ASSERT pg_get_viewdef('v_mouvement_tresorerie'::regclass) !~ 'cheque_impaye', 'trésorerie d''avant';
    ASSERT pg_get_viewdef('v_mouvement_tresorerie'::regclass) ~ 'remboursement_carte', 'branches d''avant gardées';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'credit_mouvement_type_check') !~ 'cheque_impaye', 'types d''avant';
END $$;

\ir ../258_cheque_client.sql

DO $$
BEGIN
    ASSERT to_regclass('public.cheque_impaye') IS NOT NULL, 'aller après retour';
    RAISE NOTICE 'Tests 258 : OK';
END $$;

ROLLBACK;
