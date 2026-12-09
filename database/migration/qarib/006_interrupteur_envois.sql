-- =====================================================================
-- 006 — Interrupteur de l'éditeur reçu du central (Tracodex Qarib, « go fermeture qarib » du titulaire, 2026-12-08)
--
-- Base PROPRE au service patient (jamais passée sur une base d'officine ni sur la base centrale).
--   * reglage_interrupteur (une ligne, id = 1) : envois des patients ouverts ou non, reçu du serveur central par le relais (interrupteur
--     « ordonnance et réservation » de l'éditeur, scripts central 091 et 092). Fermé : le service refuse les NOUVEAUX comptes et les
--     NOUVEAUX envois d'ordonnance (503 « envois_suspendus ») ; le suivi, l'annulation, les recours et la suppression du compte restent
--     permis. Sans ligne (aucun état encore reçu) : envois ouverts, comme avant ce script ; le central remet l'état à chaque changement et
--     au battement de l'annuaire.
-- Idempotent (rejouable). Aucune donnée n'est modifiée ni supprimée. Retour arrière :
-- database/migration/qarib/retour/006_interrupteur_envois_retour.sql. Prérequis : 001.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'qarib_patient_app') THEN
        RAISE EXCEPTION 'Script 001 exigé avant 006. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS reglage_interrupteur (
    id              smallint    PRIMARY KEY CHECK (id = 1),
    envois_ouverts  boolean     NOT NULL,
    recu_le         timestamptz NOT NULL
);
COMMENT ON TABLE reglage_interrupteur IS 'Interrupteur « ordonnance et réservation » de l''éditeur, reçu du central par le relais ; fermé : nouveaux comptes et nouveaux envois refusés ; sans ligne : ouverts';

REVOKE ALL ON reglage_interrupteur FROM PUBLIC;
GRANT SELECT, INSERT, UPDATE ON reglage_interrupteur TO qarib_patient_app;
