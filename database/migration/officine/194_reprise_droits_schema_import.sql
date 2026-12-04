-- =====================================================================
-- 194 -- Reprise de l'ancien logiciel : droits du compte de l'API sur le schéma « import » (revue de code du 2026-11-30, n° 10)
--   Sur une base aux rôles séparés (script administrateur 111b), REASSIGN OWNED donne le schéma import et ses objets (sessions,
--   fichiers sources, anomalies, doublons, profils et rapports de reprise) à pharma_proprietaire, mais 111b n'accordait des droits
--   au compte de l'API (pharma_app) que sur le schéma public : toute reprise échouait (« permission denied for schema import »).
--   * Base aux rôles séparés (schéma import possédé par un autre rôle que pharma_app) : USAGE sur le schéma ; lecture, ajout,
--     modification, suppression sur ses tables ; séquences ; exécution de ses fonctions ; mêmes droits par défaut pour les objets
--     créés ensuite par le propriétaire du schéma (le rôle qui lance les scripts après 111b).
--   * Base non séparée (pharma_app propriétaire, bases de développement et de démonstration) : rien à faire, rien n'est écrit.
--   111b (database/init/officine) accorde désormais les mêmes droits à la mise en production ; ce script rattrape les bases déjà séparées.
--   Retour arrière : database/migration/officine/retour/194_reprise_droits_schema_import_retour.sql.
-- Idempotent et rejouable sur une base plus récente. A exécuter après 193_saisons_horizon_sujet_commandes_gardes.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $droits$
DECLARE
    v_proprietaire text;
BEGIN
    IF to_regnamespace('import') IS NULL OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_app') THEN
        RETURN;
    END IF;
    SELECT pg_get_userbyid(nspowner) INTO v_proprietaire FROM pg_namespace WHERE nspname = 'import';
    IF v_proprietaire = 'pharma_app' THEN
        RAISE NOTICE '194 : schéma import possédé par pharma_app (rôles non séparés) : aucun droit à accorder';
        RETURN;
    END IF;
    GRANT USAGE ON SCHEMA import TO pharma_app;
    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA import TO pharma_app;
    GRANT USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA import TO pharma_app;
    GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA import TO pharma_app;
    -- Objets créés ensuite par le propriétaire du schéma (scripts lancés avec « SET ROLE pharma_proprietaire ») : mêmes droits
    IF pg_has_role(current_user, v_proprietaire, 'USAGE') THEN
        EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA import GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO pharma_app', v_proprietaire);
        EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA import GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO pharma_app', v_proprietaire);
        EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA import GRANT EXECUTE ON FUNCTIONS TO pharma_app', v_proprietaire);
    ELSE
        RAISE NOTICE '194 : droits par défaut du schéma import non posés (% n''est pas membre de %) : relancer 111b', current_user, v_proprietaire;
    END IF;
END $droits$;
