-- =====================================================================
-- Pharma Officine : RÔLES DE LA BASE CENTRALE (installation neuve, avant 02_schema_central.sql)
--
-- pg_dump ne crée pas les rôles : ce fichier reprend ceux des scripts 001 (pharma_cloud_api), 029 (pharma_cloud_etat) et
-- 030 (pharma_cloud_ecrans), tous SANS connexion (LOGIN et mot de passe posés au déploiement, jamais ici). Le compte propriétaire
-- peut les prendre (SET) pour les tests en transaction annulée, comme dans les scripts. Idempotent.
-- =====================================================================

DO $$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_etat', 'pharma_cloud_ecrans'] LOOP
        IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('CREATE ROLE %I NOLOGIN NOINHERIT', r);
        END IF;
        BEGIN
            EXECUTE format('GRANT %I TO %I WITH SET TRUE', r, current_user);
        EXCEPTION WHEN others THEN
            RAISE NOTICE 'Droit SET sur % non accordé à % : %', r, current_user, SQLERRM;
        END;
    END LOOP;
END $$;
