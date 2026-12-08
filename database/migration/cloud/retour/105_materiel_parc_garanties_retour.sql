-- =====================================================================
-- Retour du 105 -- service matériel, lot 3 : parc installé et garanties. Les fonctions et la table disparaissent (DONNÉES PERDUES : matériel
-- posé, garanties, fiches de mise en service). Catalogue, référentiel et commandes (scripts 102 à 104) intacts. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DO $retour$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
             AND (p.proname LIKE 'cloud\_ecran\_matparc\_%' OR p.proname = 'cloud_materiel_fin_garantie') LOOP
        EXECUTE format('DROP FUNCTION %s', f);
    END LOOP;
END $retour$;
DROP TABLE IF EXISTS materiel_parc;
