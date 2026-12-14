-- =====================================================================
-- Retour du 009 — carnet des opérations de la base Qarib : déclencheurs et fonctions retirés, tables journal_operation et reglage_carnet
-- SUPPRIMÉES (DESTRUCTIF : tout le carnet est perdu ; faire une sauvegarde pg_dump -Fc avant, et la garder pendant toute la durée de
-- conservation du carnet). À passer avec le binaire du service d'avant le 2026-12-14 seulement, et AVANT les retours du 008, 007, 003, 001.
-- Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DO $retour$
BEGIN
    IF to_regclass('public.compte') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS compte_carnet_ajout_trg ON compte;
        DROP TRIGGER IF EXISTS compte_carnet_etat_trg ON compte;
        DROP TRIGGER IF EXISTS compte_carnet_effacement_trg ON compte;
    END IF;
    IF to_regclass('public.consentement') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS consentement_carnet_ajout_trg ON consentement;
        DROP TRIGGER IF EXISTS consentement_carnet_retrait_trg ON consentement;
    END IF;
    IF to_regclass('public.ordonnance') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS ordonnance_carnet_statut_trg ON ordonnance;
        DROP TRIGGER IF EXISTS ordonnance_carnet_effacement_trg ON ordonnance;
    END IF;
    IF to_regclass('public.demande_depot') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS demande_depot_carnet_ajout_trg ON demande_depot;
        DROP TRIGGER IF EXISTS demande_depot_carnet_statut_trg ON demande_depot;
        DROP TRIGGER IF EXISTS demande_depot_carnet_effacement_trg ON demande_depot;
    END IF;
    IF to_regclass('public.lien_demande') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS lien_demande_carnet_ajout_trg ON lien_demande;
        DROP TRIGGER IF EXISTS lien_demande_carnet_effacement_trg ON lien_demande;
    END IF;
END $retour$;
DROP TABLE IF EXISTS journal_operation;
DROP TABLE IF EXISTS reglage_carnet;
DROP FUNCTION IF EXISTS qarib_carnet_purger();
DROP FUNCTION IF EXISTS qarib_carnet_reglage();
DROP FUNCTION IF EXISTS qarib_carnet_lien_demande();
DROP FUNCTION IF EXISTS qarib_carnet_demande();
DROP FUNCTION IF EXISTS qarib_carnet_ordonnance();
DROP FUNCTION IF EXISTS qarib_carnet_consentement();
DROP FUNCTION IF EXISTS qarib_carnet_compte();
DROP FUNCTION IF EXISTS qarib_carnet_garde();
DROP FUNCTION IF EXISTS qarib_carnet_noter(text, text, text, bytea, uuid, text, jsonb, text);
