-- =====================================================================
-- Tests du script 263 (paiement d'un service ponctuel) et de son retour, en transaction ANNULÉE, depuis la racine du dépôt, sur une base
-- où les scripts 001 à 262 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/263_service_ponctuel_tests.sql
-- Aller, aller ; contraintes ; classement de synchronisation ; retour, retour, aller.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../263_service_ponctuel.sql
\ir ../263_service_ponctuel.sql

DO $$
DECLARE v_ok boolean; v_user bigint; v_compte bigint; v_mvt bigint;
BEGIN
    ASSERT (SELECT count(*) FROM sync_table WHERE sens = 'jamais' AND nom_table = 'paiement_service') = 1, 'gardée dans l''officine';
    ASSERT (SELECT systeme AND actif FROM motif_reglable WHERE liste = 'charge' AND code = 'services'), 'catégorie « services » réservée';
    SELECT min(id) INTO v_user FROM utilisateur;
    SELECT min(id) INTO v_compte FROM compte_tresorerie WHERE type = 'coffre';
    IF v_user IS NOT NULL AND v_compte IS NOT NULL THEN
        BEGIN
            INSERT INTO paiement_service (date_paiement, beneficiaire, service, montant, source, utilisateur_id)
            VALUES (current_date, 'Personne fictive', 'menage', 1500, 'tiroir', v_user);
            v_ok := false;
        EXCEPTION WHEN check_violation THEN v_ok := true;
        END;
        ASSERT v_ok, 'paiement du tiroir lié à sa sortie du tiroir';
        INSERT INTO mouvement_tresorerie (compte_id, date_mouvement, sens, montant, nature, categorie, libelle, utilisateur_id)
        VALUES (v_compte, current_date, 'sortie', 1500, 'depense', 'services', 'Paiement d''un service', v_user) RETURNING id INTO v_mvt;
        BEGIN
            INSERT INTO paiement_service (date_paiement, beneficiaire, service, montant, source, mouvement_tresorerie_id, utilisateur_id)
            VALUES (current_date, 'Personne fictive', 'autre', 1500, 'tresorerie', v_mvt, v_user);
            v_ok := false;
        EXCEPTION WHEN check_violation THEN v_ok := true;
        END;
        ASSERT v_ok, '« autre service » précisé';
        INSERT INTO paiement_service (date_paiement, beneficiaire, service, montant, source, mouvement_tresorerie_id, utilisateur_id)
        VALUES (current_date, 'Personne fictive', 'livraison', 1500, 'tresorerie', v_mvt, v_user);
        BEGIN
            UPDATE paiement_service SET annulee_le = now() WHERE mouvement_tresorerie_id = v_mvt;
            v_ok := false;
        EXCEPTION WHEN check_violation THEN v_ok := true;
        END;
        ASSERT v_ok, 'annulation avec motif et auteur';
    END IF;
END $$;

\ir ../retour/263_service_ponctuel_retour.sql
\ir ../retour/263_service_ponctuel_retour.sql

DO $$
BEGIN
    ASSERT to_regclass('public.paiement_service') IS NULL, 'table retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'paiement_service'), 'classement retiré';
END $$;

\ir ../263_service_ponctuel.sql

ROLLBACK;
