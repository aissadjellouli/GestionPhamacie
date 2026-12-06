-- =====================================================================
-- 218 -- Tracodex Qarib : auteurs distincts d'une annulation dans le journal statistique du poste.
-- Élargit le CHECK d'auteur du 217 : une annulation peut aussi avoir pour auteur « signalement » (annulée après le signalement d'une ordonnance)
-- ou « compte_supprime » (annulée par la suppression du compte du patient), comme au central (script central 100). Aucune donnée modifiée.
-- Idempotent : la contrainte est remplacée seulement si elle n'a pas déjà la nouvelle liste.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $m$
BEGIN
    IF to_regclass('patient_qarib_evenement') IS NULL THEN
        RAISE EXCEPTION '218 : le script 217 doit être passé avant (table patient_qarib_evenement absente)';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'patient_qarib_evenement'::regclass AND conname = 'ck_patient_qarib_evenement_auteur'
                   AND pg_get_constraintdef(oid) LIKE '%compte_supprime%') THEN
        ALTER TABLE patient_qarib_evenement DROP CONSTRAINT IF EXISTS ck_patient_qarib_evenement_auteur;
        ALTER TABLE patient_qarib_evenement ADD CONSTRAINT ck_patient_qarib_evenement_auteur CHECK (
            (evenement IN ('recue', 'reservee') AND auteur IS NULL AND utilisateur_id IS NULL)
            OR (evenement IN ('conforme', 'non_conforme', 'signalee', 'declinee', 'retiree') AND auteur IS NOT NULL AND auteur = 'employe' AND utilisateur_id IS NOT NULL)
            OR (evenement = 'annulee' AND auteur IS NOT NULL AND auteur IN ('patient', 'employe', 'central', 'signalement', 'compte_supprime', 'inconnu')
                AND ((auteur = 'employe') = (utilisateur_id IS NOT NULL)))
            OR (evenement = 'echue' AND auteur IS NOT NULL AND auteur = 'echeance' AND utilisateur_id IS NULL));
    END IF;
END $m$;

COMMENT ON COLUMN patient_qarib_evenement.auteur IS 'employe (avec utilisateur_id), patient, central, signalement, compte_supprime ou inconnu pour une annulation ; echeance pour une réservation échue ; employe pour les étapes faites par un employé ; NULL pour reçue et réservée';
