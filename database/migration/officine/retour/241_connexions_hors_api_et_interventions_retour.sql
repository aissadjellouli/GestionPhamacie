-- =====================================================================
-- Retour du script 241 : retire les journaux des connexions hors API et des interventions d'un tiers, leurs déclencheurs et leur
-- classement de synchronisation. REFUSÉ dès qu'une connexion ou une intervention est inscrite (journaux de sécurité jamais effacés,
-- revue du 2026-12-14). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $garde$
DECLARE v_lignes boolean := false;
BEGIN
    IF to_regclass('public.connexion_base_externe') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM connexion_base_externe)' INTO v_lignes;
    END IF;
    IF NOT v_lignes AND to_regclass('public.intervention_technique') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM intervention_technique)' INTO v_lignes;
    END IF;
    IF v_lignes THEN
        RAISE EXCEPTION 'Retour 241 refusé : des connexions hors API ou des interventions sont inscrites (journaux de sécurité gardés). Rien n''a été modifié.';
    END IF;
END $garde$;

DROP TABLE IF EXISTS connexion_base_externe;
DROP TABLE IF EXISTS intervention_technique;
DROP FUNCTION IF EXISTS connexion_base_externe_controler_modification();
DROP FUNCTION IF EXISTS intervention_technique_controler_modification();
DROP FUNCTION IF EXISTS journal_securite_refuser_effacement();
DELETE FROM sync_table WHERE nom_table IN ('connexion_base_externe', 'intervention_technique');
