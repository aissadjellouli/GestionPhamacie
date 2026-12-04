-- =====================================================================
-- Retour arrière du script central 082 (Tracodex Qarib, lot C2 : publication par l'API centrale)
--   Retire la fonction cloud_poste_vitrine_publiee_depuis et reprend à l'API centrale le droit d'exécuter cloud_vitrine_envoi_purger
--   (retour à l'état du script 080 : fonction réservée au propriétaire). A lancer SEUL, par le propriétaire de la base (psql), dans
--   l'ordre INVERSE des scripts (082 avant 080) ; ce dossier n'est jamais lu par les outils de mise à jour.
--   Aucune donnée perdue. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

BEGIN;

DROP FUNCTION IF EXISTS cloud_poste_vitrine_publiee_depuis(text);
DO $droits$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') AND to_regprocedure('public.cloud_vitrine_envoi_purger(integer)') IS NOT NULL THEN
        REVOKE EXECUTE ON FUNCTION cloud_vitrine_envoi_purger(integer) FROM pharma_cloud_api;
    END IF;
END $droits$;
DO $commentaire$
BEGIN
    IF to_regprocedure('public.cloud_vitrine_envoi_purger(integer)') IS NOT NULL THEN
        COMMENT ON FUNCTION cloud_vitrine_envoi_purger(integer) IS NULL;
    END IF;
END $commentaire$;

COMMIT;
