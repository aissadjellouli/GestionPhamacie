-- =====================================================================
-- Retour du 218 -- remet la liste d'auteurs du 217. Les annulations déjà notées « signalement » deviennent « central » et « compte_supprime »
-- deviennent « patient » (le journal est en ajout seul : le déclencheur est suspendu le temps de la conversion, dans un seul bloc DO : tout ou rien, sans BEGIN/COMMIT, donc sans valider la transaction d'un appelant comme le test du 218). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $r$
BEGIN
-- ACCESS EXCLUSIVE dès la première instruction (DROP CONSTRAINT) : pas de montée de verrou
ALTER TABLE patient_qarib_evenement DROP CONSTRAINT IF EXISTS ck_patient_qarib_evenement_auteur;
ALTER TABLE patient_qarib_evenement DISABLE TRIGGER trg_patient_qarib_evenement_ajout_seul;
UPDATE patient_qarib_evenement SET auteur = 'central' WHERE evenement = 'annulee' AND auteur = 'signalement';
UPDATE patient_qarib_evenement SET auteur = 'patient' WHERE evenement = 'annulee' AND auteur = 'compte_supprime';
ALTER TABLE patient_qarib_evenement ENABLE TRIGGER trg_patient_qarib_evenement_ajout_seul;
ALTER TABLE patient_qarib_evenement ADD CONSTRAINT ck_patient_qarib_evenement_auteur CHECK (
    (evenement IN ('recue', 'reservee') AND auteur IS NULL AND utilisateur_id IS NULL)
    OR (evenement IN ('conforme', 'non_conforme', 'signalee', 'declinee', 'retiree') AND auteur IS NOT NULL AND auteur = 'employe' AND utilisateur_id IS NOT NULL)
    OR (evenement = 'annulee' AND auteur IS NOT NULL AND auteur IN ('patient', 'employe', 'central', 'inconnu') AND ((auteur = 'employe') = (utilisateur_id IS NOT NULL)))
    OR (evenement = 'echue' AND auteur IS NOT NULL AND auteur = 'echeance' AND utilisateur_id IS NULL));
END $r$;
COMMENT ON COLUMN patient_qarib_evenement.auteur IS 'employe (avec utilisateur_id), patient, central ou inconnu pour une annulation ; echeance pour une réservation échue ; employe pour les étapes faites par un employé ; NULL pour reçue et réservée';
