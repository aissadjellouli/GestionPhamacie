-- =====================================================================
-- 226 -- Synchronisation : deux fonctions exécutées avec les droits du propriétaire des tables (revue complète du 2026-12-11)
--   Après la séparation des rôles (111b), pharma_app (compte de l'API) n'est plus propriétaire des tables et n'a pas le droit TRIGGER :
--   * sync_installer_declencheurs (appelée par sync_definir_active et sync_definir_options, donc par Admin › Synchronisation) supprime
--     et crée les déclencheurs zz_sync_sortie : l'activation de la synchronisation et l'enregistrement de ses réglages échouaient (42501) ;
--   * sync_avancer_sequences (avance des n° après un retour en arrière) verrouille chaque table en SHARE ROW EXCLUSIVE, mode qui exige
--     UPDATE, DELETE ou TRUNCATE : refusé sur les journaux inaltérables (ajout seul pour pharma_app), donc avance jamais terminée.
--   Les deux fonctions passent SECURITY DEFINER (propriétaire : pharma_app avant 111b, pharma_proprietaire après), search_path fixé,
--   exécution retirée à PUBLIC et accordée à pharma_app seul. Leur corps ne change pas : elles ne touchent que les déclencheurs
--   zz_sync_sortie des tables de sync_table et les séquences id de ces tables (jamais en arrière). Le droit TRIGGER n'est PAS donné à
--   pharma_app (il permettrait de poser n'importe quel déclencheur sur les journaux).
--   Les scripts 127 et 149 (CREATE OR REPLACE, rejoués depuis 001) remettent ces fonctions en SECURITY INVOKER : ce script, rejoué après
--   eux, rétablit les attributs. Aucune donnée modifiée.
--   Retour : retour/226_synchronisation_droits_roles_separes_retour.sql. Idempotent et rejouable. A exécuter après 225.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.demande_confrere_recue') IS NULL OR to_regprocedure('public.sync_installer_declencheurs()') IS NULL
       OR to_regprocedure('public.sync_avancer_sequences(jsonb)') IS NULL THEN
        RAISE EXCEPTION 'Passer 225_demandes_confrere_reseau.sql avant 226. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER FUNCTION sync_installer_declencheurs() SECURITY DEFINER SET search_path = public, pg_temp;
ALTER FUNCTION sync_avancer_sequences(jsonb) SECURITY DEFINER SET search_path = public, pg_temp;

REVOKE ALL ON FUNCTION sync_installer_declencheurs() FROM PUBLIC;
REVOKE ALL ON FUNCTION sync_avancer_sequences(jsonb) FROM PUBLIC;
DO $droits$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_app') THEN
        GRANT EXECUTE ON FUNCTION sync_installer_declencheurs() TO pharma_app;
        GRANT EXECUTE ON FUNCTION sync_avancer_sequences(jsonb) TO pharma_app;
    END IF;
END $droits$;

