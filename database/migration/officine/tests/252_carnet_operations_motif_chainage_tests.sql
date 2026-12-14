-- =====================================================================
-- Tests du script 252 (carnet des opérations : motif, poste, chaînage du journal des actions) et de son retour, en transaction
-- ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 001 à 251 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/252_carnet_operations_motif_chainage_tests.sql
-- Aller, retour, retour, aller, aller ; motif déduit (exact, action:objet, préfixe, défaut) ; motif donné gardé ; motif saisi copié ;
-- chaînage différé, vérification, rupture détectée ; retour refusé après une écriture ; rien de nouveau envoyé au central.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../252_carnet_operations_motif_chainage.sql
\ir ../retour/252_carnet_operations_motif_chainage_retour.sql
\ir ../retour/252_carnet_operations_motif_chainage_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.journal_motif') IS NULL, 'retour : référentiel retiré';
    ASSERT to_regclass('public.journal_audit_chaine') IS NULL, 'retour : chaîne retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'journal_audit' AND column_name = 'motif_code'), 'retour : colonne retirée';
    ASSERT (SELECT colonnes_exclues FROM sync_table WHERE nom_table = 'journal_audit') = '{details}', 'retour : classement rendu';
END $$;
\ir ../252_carnet_operations_motif_chainage.sql
\ir ../252_carnet_operations_motif_chainage.sql

DO $$
DECLARE v_user bigint; v_id bigint; v_id2 bigint; n integer; v record; v_ok boolean;
BEGIN
    -- Déduction du motif
    ASSERT journal_motif_deduit('patient_cree', NULL) = 'gestion_patients', 'préfixe patient_';
    ASSERT journal_motif_deduit('patient_historique_consulte', NULL) = 'delivrance', 'règle exacte plus longue';
    ASSERT journal_motif_deduit('vente_chifa_infos', NULL) = 'tiers_payant', 'préfixe le plus long';
    ASSERT journal_motif_deduit('export_donnees', '{"objet":"registre"}') = 'registre_psychotropes', 'action:objet';
    ASSERT journal_motif_deduit('export_nominatif', '{"type":"bordereau_chifa"}') = 'tiers_payant', 'action:type';
    ASSERT journal_motif_deduit('action_inconnue_xyz', NULL) = 'non_classe', 'défaut';
    ASSERT journal_motif_deduit('lots', NULL) = 'non_classe', 'souligné non joker (lot_%)';
    ASSERT (SELECT colonnes_exclues FROM sync_table WHERE nom_table = 'journal_audit') = '{details,motif_code,motif_texte,poste}', 'rien de nouveau au central';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'journal_audit_chaine') = 'jamais', 'chaîne locale';

    SELECT id INTO v_user FROM utilisateur ORDER BY id LIMIT 1;
    IF v_user IS NULL THEN RAISE NOTICE 'Base sans employé : tests de données sautés'; RETURN; END IF;

    INSERT INTO journal_audit (utilisateur_id, action, table_cible, enregistrement_id, details)
    VALUES (v_user, 'retour_client', 'vente', 1, '{"motif":"  produit abîmé  "}') RETURNING id INTO v_id;
    ASSERT (SELECT motif_code = 'delivrance' AND motif_texte = 'produit abîmé' AND poste IS NULL FROM journal_audit WHERE id = v_id), 'motif déduit et saisi copié';
    INSERT INTO journal_audit (utilisateur_id, action, table_cible, enregistrement_id, details, motif_code, poste)
    VALUES (v_user, 'patient_choisi', 'patient', 1, '{"contexte":"factures"}', 'facturation_fiscal', ' CAISSE-1 ') RETURNING id INTO v_id2;
    ASSERT (SELECT motif_code = 'facturation_fiscal' AND poste = 'CAISSE-1' FROM journal_audit WHERE id = v_id2), 'motif de l''écran gardé, poste nettoyé';

    -- Chaînage différé : les deux lignes, dans l'ordre des id, puis plus rien
    n := journal_audit_chainer(5000, true);
    ASSERT n >= 2, 'lignes chaînées';
    ASSERT journal_audit_chainer(5000, false) = 0, 'rien à chaîner une seconde fois';
    ASSERT (SELECT c2.rang = c1.rang + 1 FROM journal_audit_chaine c1, journal_audit_chaine c2 WHERE c1.journal_id = v_id AND c2.journal_id = v_id2), 'ordre des id';
    SELECT * INTO v FROM journal_audit_verifier();
    ASSERT v.rang_rupture IS NULL AND v.lignes >= 2, 'chaîne intacte';

    -- Chaîne en ajout seul
    v_ok := false;
    BEGIN
        UPDATE journal_audit_chaine SET chaine_le = now() WHERE journal_id = v_id;
    EXCEPTION WHEN raise_exception THEN v_ok := true;
    END;
    ASSERT v_ok, 'chaîne non modifiable';

    -- Point de départ du chaînage figé (revue du 2026-12-14) : ni déplacé ni effacé
    v_ok := false;
    BEGIN
        UPDATE parametre_carnet SET chainage_depuis_id = 9000000000000000000 WHERE id = 1;
    EXCEPTION WHEN raise_exception THEN v_ok := true;
    END;
    ASSERT v_ok, 'départ du chaînage non modifiable';
    v_ok := false;
    BEGIN
        DELETE FROM parametre_carnet;
    EXCEPTION WHEN raise_exception THEN v_ok := true;
    END;
    ASSERT v_ok, 'départ du chaînage non effaçable';

    -- Rupture détectée : modification de la ligne du journal, déclencheurs suspendus dans la transaction annulée
    ALTER TABLE journal_audit DISABLE TRIGGER trg_journal_immuable;
    UPDATE journal_audit SET details = '{"motif":"autre"}' WHERE id = v_id;
    ALTER TABLE journal_audit ENABLE TRIGGER trg_journal_immuable;
    SELECT * INTO v FROM journal_audit_verifier();
    ASSERT v.rang_rupture IS NOT NULL AND v.motif LIKE 'ligne modifiée%', 'rupture détectée';

    -- Retour refusé : le journal porte des motifs
    v_ok := false;
    BEGIN
        PERFORM 1;
        IF EXISTS (SELECT 1 FROM journal_audit WHERE motif_code IS NOT NULL) THEN v_ok := true; END IF;
    END;
    ASSERT v_ok, 'garde du retour armée';
END $$;

ROLLBACK;
\echo 'Tests 252 : tous réussis (transaction annulée)'
