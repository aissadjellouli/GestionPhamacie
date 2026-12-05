-- =====================================================================
-- 005 — Limites d'envoi réglées par l'éditeur (Tracodex Qarib, « go A B » du titulaire, 2026-12-05, lot B4)
--
-- Base PROPRE au service patient (jamais passée sur une base d'officine ni sur la base centrale). Le numéro 002 reste réservé au lot Z (promotions).
--   * reglage_limites (une ligne, id = 1) : ordonnances en cours au plus par patient (1 à 20) et envois au plus sur 24 heures glissantes (1 à 50),
--     reçus du serveur central par le relais (script central 098). Sans ligne, le service applique les limites de son fichier de configuration.
--     Appliquées aux NOUVEAUX envois seulement : aucune ordonnance déjà envoyée n'est refusée après coup.
-- Idempotent (rejouable). Aucune donnée n'est modifiée ni supprimée. Retour arrière :
-- database/migration/qarib/retour/005_limites_envoi_retour.sql. Prérequis : 001.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'qarib_patient_app') THEN
        RAISE EXCEPTION 'Script 001 exigé avant 005. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS reglage_limites (
    id                       smallint    PRIMARY KEY CHECK (id = 1),
    ordonnances_actives_max  smallint    NOT NULL CHECK (ordonnances_actives_max BETWEEN 1 AND 20),
    ordonnances_jour_max     smallint    NOT NULL CHECK (ordonnances_jour_max BETWEEN 1 AND 50),
    recu_le                  timestamptz NOT NULL
);
COMMENT ON TABLE reglage_limites IS 'Limites d''envoi réglées par l''éditeur au serveur central (script central 098), reçues par le relais ; sans ligne : limites du fichier de configuration';

REVOKE ALL ON reglage_limites FROM PUBLIC;
GRANT SELECT, INSERT, UPDATE ON reglage_limites TO qarib_patient_app;