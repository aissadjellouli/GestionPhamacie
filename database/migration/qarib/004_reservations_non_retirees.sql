-- =====================================================================
-- 004 — Réservations non retirées (Tracodex Qarib, ticket de préparation, 2026-12-05)
--
-- Base PROPRE au service patient (jamais passée sur une base d'officine ni sur la base centrale). Le numéro 002 reste réservé au lot Z (promotions).
--   * suspension_reservation : suspension des RÉSERVATIONS d'un patient (5 réservations non retirées en 30 jours : valeurs réglées au serveur central, qui décide
--     et prévient le service). Gardée sous l'empreinte HMAC du numéro (comme les blocages) : effacer son compte et en rouvrir un ne la lève pas. Le compte reste
--     ouvert ; seules les nouvelles ordonnances pour réservation sont refusées jusqu'à la fin de la suspension.
--   * message_patient : trois types de plus : non_retiree (réservation annulée : vous n'êtes pas venu la retirer), rappel_non_retiree (rappel à l'ordre) et
--     reservations_suspendues (réservations suspendues jusqu'à une date).
--   * dossier_vue : motif « non_retiree » de plus (dossier annulé ou échu parce que la réservation n'a pas été retirée ; jamais un motif de refus).
--   Le compteur lui-même est tenu au central (pseudonyme et date seulement) : rien à compter ici.
-- Idempotent (rejouable). Aucune donnée n'est modifiée ni supprimée. Retour arrière :
-- database/migration/qarib/retour/004_reservations_non_retirees_retour.sql. Prérequis : 001 et 003.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.message_patient') IS NULL OR to_regclass('public.dossier_vue') IS NULL THEN
        RAISE EXCEPTION 'Scripts 001 et 003 exigés avant 004. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- suspension_reservation : par empreinte du numéro, avec date de fin (jamais le numéro lui-même)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS suspension_reservation (
    id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    telephone_hmac  bytea       NOT NULL CHECK (octet_length(telephone_hmac) = 32),
    debut_le        timestamptz NOT NULL,
    fin_le          timestamptz NOT NULL,
    CHECK (fin_le > debut_le)
);
COMMENT ON TABLE suspension_reservation IS 'Suspension des réservations après trop de réservations non retirées (décision du central) : empreinte du numéro et dates seulement ; effacée à sa fin par l''entretien.';
CREATE INDEX IF NOT EXISTS suspension_reservation_hmac_idx ON suspension_reservation (telephone_hmac, fin_le);

-- ---------------------------------------------------------------------
-- message_patient : types supplémentaires
-- ---------------------------------------------------------------------
ALTER TABLE message_patient DROP CONSTRAINT IF EXISTS message_patient_type_check;
ALTER TABLE message_patient ADD CONSTRAINT message_patient_type_check CHECK (type IN
    ('refus', 'rappel', 'dernier_avertissement', 'cloture', 'suspension', 'retablissement', 'inactivite', 'non_retiree', 'rappel_non_retiree', 'reservations_suspendues'));

-- ---------------------------------------------------------------------
-- dossier_vue : motif de fin « non_retiree » en plus (réservation annulée par le pharmacien ou échue sans retrait)
-- ---------------------------------------------------------------------
ALTER TABLE dossier_vue DROP CONSTRAINT IF EXISTS dossier_vue_motif_check;
ALTER TABLE dossier_vue ADD CONSTRAINT dossier_vue_motif_check CHECK (motif IS NULL OR motif IN
    ('illisible', 'psychotrope_sensible', 'expiree', 'incomplete', 'falsification', 'non_retiree'));

-- ---------------------------------------------------------------------
-- Droits : aucun accès public ; le rôle applicatif ne fait que lire et écrire des lignes
-- ---------------------------------------------------------------------
REVOKE ALL ON suspension_reservation FROM PUBLIC;
GRANT SELECT, INSERT, UPDATE, DELETE ON suspension_reservation TO qarib_patient_app;
