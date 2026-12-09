-- =====================================================================
-- Retour du 108 -- écran « Matériel et service » du poste (lot 5). Supprime les fonctions du poste et des écrans de l'éditeur pour les
-- demandes, les tables des demandes de devis (DONNÉES PERDUES : demandes et leurs lignes) et les colonnes origine / employé des interventions
-- (DONNÉES PERDUES : on ne sait plus qu'une intervention a été signalée depuis le poste ; les interventions elles-mêmes sont gardées).
-- Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DO $retour$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
             AND (p.proname LIKE 'cloud\_poste\_materiel\_%' OR p.proname LIKE 'cloud\_ecran\_matdemande\_%'
                  OR p.proname IN ('cloud_materiel_article_propose', 'cloud_materiel_formule_proposee', 'cloud_materiel_formule_prix')) LOOP
        EXECUTE format('DROP FUNCTION IF EXISTS %s', f);
    END LOOP;
END $retour$;
DROP TABLE IF EXISTS materiel_demande_ligne;
DROP TABLE IF EXISTS materiel_demande;
DROP INDEX IF EXISTS ix_materiel_intervention_signalee;
ALTER TABLE materiel_intervention DROP CONSTRAINT IF EXISTS ck_materiel_intervention_origine;
ALTER TABLE materiel_intervention DROP COLUMN IF EXISTS demande_par_employe;
ALTER TABLE materiel_intervention DROP COLUMN IF EXISTS origine;
