-- =====================================================================
-- Retour du 109 -- demandes entre officines par le central (lot 2c). Supprime les fonctions cloud_poste_confrere_* et cloud_confrere_*
-- et la table demande_officine (DONNÉES PERDUES : demandes en cours et closes ; chaque officine garde sa propre trace locale).
-- Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DO $retour$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
             AND (p.proname LIKE 'cloud\_poste\_confrere\_%' OR p.proname LIKE 'cloud\_confrere\_%') LOOP
        EXECUTE format('DROP FUNCTION %s', f);
    END LOOP;
END $retour$;
DROP TABLE IF EXISTS demande_officine;
