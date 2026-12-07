-- =====================================================================
-- 221 -- Tracodex Qarib : raison du refus gardée avec la retenue de l'ordonnance (revue du 2026-12-07, décision du titulaire)
--   Un refus à la réception retient l'ordonnance pendant l'appel au serveur central, puis s'enregistre ici. Si l'API s'arrêtait entre
--   l'accord du central et cet enregistrement, le refus n'était compté nulle part (ni suivi du vendeur, ni seuils d'alerte).
--   * patient_ordonnance_locale.refus_motif, refus_commentaire, refus_poste : raison, commentaire et poste du refus EN COURS, écrits avec
--     la retenue, avant l'appel au central. Quand l'ordre d'effacement du central arrive pour une ordonnance encore retenue, la relève
--     enregistre le refus avec ces valeurs (employé : pris_par).
--   * Ces trois colonnes ne vivent que pendant la retenue (état « a_juger » et pris_par renseigné) : contrainte
--     ck_patient_ordonnance_locale_refus_retenu, et déclencheur trg_patient_ordonnance_locale_refus_retenu qui les vide dès que la retenue
--     est levée ou que l'état change (ordonnance rendue, ouverte, jugée, effacée, purgée), quelle que soit l'écriture qui le fait.
--   Un refus non confirmé n'entre jamais dans patient_refus_reception_locale : le suivi ne compte que des refus acceptés par le central.
--   Aucune donnée existante modifiée. Retour : retour/221_qarib_refus_retenu_motif_retour.sql. Idempotent et rejouable. A exécuter après 220.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.vente_duree') IS NULL OR to_regclass('public.patient_ordonnance_locale') IS NULL
       OR to_regclass('public.patient_refus_reception_locale') IS NULL THEN
        RAISE EXCEPTION 'Passer 220_durees_vente_attente.sql avant 221. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE patient_ordonnance_locale ADD COLUMN IF NOT EXISTS refus_motif text;
ALTER TABLE patient_ordonnance_locale ADD COLUMN IF NOT EXISTS refus_commentaire text;
ALTER TABLE patient_ordonnance_locale ADD COLUMN IF NOT EXISTS refus_poste text;

-- Vidage automatique hors retenue : posé avant la contrainte, pour qu'aucune écriture existante (fonctions du script 212, API) ne soit refusée
CREATE OR REPLACE FUNCTION patient_ordonnance_locale_refus_retenu() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF NEW.pris_par IS NULL OR NEW.etat <> 'a_juger' THEN
        NEW.refus_motif := NULL;
        NEW.refus_commentaire := NULL;
        NEW.refus_poste := NULL;
    END IF;
    RETURN NEW;
END $$;
COMMENT ON FUNCTION patient_ordonnance_locale_refus_retenu() IS 'Tracodex Qarib (script 221) : vide la raison du refus en cours dès que l''ordonnance n''est plus retenue (pris_par vide ou état autre que « a_juger »)';

DROP TRIGGER IF EXISTS trg_patient_ordonnance_locale_refus_retenu ON patient_ordonnance_locale;
CREATE TRIGGER trg_patient_ordonnance_locale_refus_retenu BEFORE INSERT OR UPDATE ON patient_ordonnance_locale
    FOR EACH ROW EXECUTE FUNCTION patient_ordonnance_locale_refus_retenu();

DO $contraintes$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_patient_ordonnance_locale_refus_retenu') THEN
        ALTER TABLE patient_ordonnance_locale ADD CONSTRAINT ck_patient_ordonnance_locale_refus_retenu CHECK (
            (refus_motif IS NULL AND refus_commentaire IS NULL AND refus_poste IS NULL)
            OR (refus_motif IS NOT NULL AND pris_par IS NOT NULL AND etat = 'a_juger'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_patient_ordonnance_locale_refus_motif') THEN
        ALTER TABLE patient_ordonnance_locale ADD CONSTRAINT ck_patient_ordonnance_locale_refus_motif CHECK (
            refus_motif IS NULL OR refus_motif IN ('pas_de_pharmacien', 'fermeture', 'surcharge', 'autre'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_patient_ordonnance_locale_refus_commentaire') THEN
        ALTER TABLE patient_ordonnance_locale ADD CONSTRAINT ck_patient_ordonnance_locale_refus_commentaire CHECK (
            (COALESCE(refus_motif, '') <> 'autre' OR (refus_commentaire IS NOT NULL AND char_length(btrim(refus_commentaire)) BETWEEN 3 AND 300))
            AND (refus_commentaire IS NULL OR (char_length(refus_commentaire) <= 300 AND refus_commentaire !~ '[<>[:cntrl:]]')));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_patient_ordonnance_locale_refus_poste') THEN
        ALTER TABLE patient_ordonnance_locale ADD CONSTRAINT ck_patient_ordonnance_locale_refus_poste CHECK (
            refus_poste IS NULL OR char_length(refus_poste) BETWEEN 1 AND 64);
    END IF;
END $contraintes$;

COMMENT ON COLUMN patient_ordonnance_locale.refus_motif IS 'Script 221 : raison du refus à la réception EN COURS (liste fermée du script 216), gardée pendant la retenue ; vide hors retenue';
COMMENT ON COLUMN patient_ordonnance_locale.refus_commentaire IS 'Script 221 : commentaire du refus en cours (obligatoire pour « autre ») ; vide hors retenue';
COMMENT ON COLUMN patient_ordonnance_locale.refus_poste IS 'Script 221 : poste d''où le refus en cours a été demandé ; vide hors retenue';
