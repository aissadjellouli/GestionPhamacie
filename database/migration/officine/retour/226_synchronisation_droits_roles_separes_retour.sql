-- =====================================================================
-- Retour du script 226 : les deux fonctions de synchronisation repassent SECURITY INVOKER (droits de l'appelant), comme après 127 et 149.
-- Après la séparation des rôles (111b), l'activation de la synchronisation et l'avance des n° sur les journaux échouent de nouveau.
-- Aucune donnée modifiée. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF to_regprocedure('public.sync_installer_declencheurs()') IS NOT NULL THEN
        ALTER FUNCTION sync_installer_declencheurs() SECURITY INVOKER RESET search_path;
        GRANT EXECUTE ON FUNCTION sync_installer_declencheurs() TO PUBLIC;
    END IF;
    IF to_regprocedure('public.sync_avancer_sequences(jsonb)') IS NOT NULL THEN
        ALTER FUNCTION sync_avancer_sequences(jsonb) SECURITY INVOKER RESET search_path;
        GRANT EXECUTE ON FUNCTION sync_avancer_sequences(jsonb) TO PUBLIC;
    END IF;
END $retour$;
