-- =====================================================================
-- Retour arrière du script 221 (raison du refus gardée avec la retenue d'une ordonnance Tracodex Qarib)
--   Supprime le déclencheur, sa fonction, les quatre contraintes et les trois colonnes ajoutées à patient_ordonnance_locale.
--   PERDU : la raison des refus EN COURS au moment du retour (retenue de 10 minutes au plus). Les refus déjà enregistrés
--   (patient_refus_reception_locale) ne sont pas touchés.
--   A faire avec une API d'avant le 221 : l'API de cette version écrit ces colonnes à chaque refus à la réception, elle serait en erreur.
--   Sans effet si le 221 n'est pas passé. Un seul bloc DO, sans BEGIN ni COMMIT. Rejouable sans erreur.
--   A lancer seul, hors de la suite numérotée.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF to_regclass('public.patient_ordonnance_locale') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS trg_patient_ordonnance_locale_refus_retenu ON patient_ordonnance_locale;
        ALTER TABLE patient_ordonnance_locale DROP CONSTRAINT IF EXISTS ck_patient_ordonnance_locale_refus_retenu;
        ALTER TABLE patient_ordonnance_locale DROP CONSTRAINT IF EXISTS ck_patient_ordonnance_locale_refus_motif;
        ALTER TABLE patient_ordonnance_locale DROP CONSTRAINT IF EXISTS ck_patient_ordonnance_locale_refus_commentaire;
        ALTER TABLE patient_ordonnance_locale DROP CONSTRAINT IF EXISTS ck_patient_ordonnance_locale_refus_poste;
        ALTER TABLE patient_ordonnance_locale DROP COLUMN IF EXISTS refus_motif;
        ALTER TABLE patient_ordonnance_locale DROP COLUMN IF EXISTS refus_commentaire;
        ALTER TABLE patient_ordonnance_locale DROP COLUMN IF EXISTS refus_poste;
    END IF;
    DROP FUNCTION IF EXISTS patient_ordonnance_locale_refus_retenu();
END $retour$;
