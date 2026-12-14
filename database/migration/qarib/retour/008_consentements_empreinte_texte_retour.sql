-- =====================================================================
-- Retour du 008 — consentements liés au texte accepté : déclencheurs retirés, colonnes langue et texte_empreinte et table texte_consentement
-- SUPPRIMÉES (destructif pour ces seules colonnes : la preuve du texte accepté est perdue ; faire une sauvegarde avant). Le commentaire de
-- reglage_interrupteur reprend celui du 006. À passer avec le binaire d'avant le 2026-12-13 seulement. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DROP TRIGGER IF EXISTS consentement_empreinte_trg ON consentement;
DROP FUNCTION IF EXISTS qarib_consentement_empreinte();
ALTER TABLE consentement DROP CONSTRAINT IF EXISTS consentement_texte_empreinte_ck;
ALTER TABLE consentement DROP CONSTRAINT IF EXISTS consentement_langue_ck;
ALTER TABLE consentement DROP COLUMN IF EXISTS texte_empreinte;
ALTER TABLE consentement DROP COLUMN IF EXISTS langue;
DROP TABLE IF EXISTS texte_consentement;
DROP FUNCTION IF EXISTS qarib_texte_consentement_garde();
DO $retour$
BEGIN
    IF to_regclass('public.reglage_interrupteur') IS NOT NULL THEN
        COMMENT ON TABLE reglage_interrupteur IS 'Interrupteur « ordonnance et réservation » de l''éditeur, reçu du central par le relais ; fermé : nouveaux comptes et nouveaux envois refusés ; sans ligne : ouverts';
    END IF;
END $retour$;
