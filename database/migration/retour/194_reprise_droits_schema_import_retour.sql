-- =====================================================================
-- Retour arrière du script 194 (droits du compte de l'API sur le schéma « import »)
--   Base aux rôles séparés : retire à pharma_app les droits sur le schéma import et ses objets, et les droits par défaut posés par
--   194 (la reprise redevient impossible sur cette base, comme avant 194). Base non séparée (pharma_app propriétaire) : rien à faire.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $retour$
DECLARE
    v_proprietaire text;
BEGIN
    IF to_regnamespace('import') IS NULL OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_app') THEN
        RETURN;
    END IF;
    SELECT pg_get_userbyid(nspowner) INTO v_proprietaire FROM pg_namespace WHERE nspname = 'import';
    IF v_proprietaire = 'pharma_app' THEN
        RETURN;
    END IF;
    IF pg_has_role(current_user, v_proprietaire, 'USAGE') THEN
        EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA import REVOKE SELECT, INSERT, UPDATE, DELETE ON TABLES FROM pharma_app', v_proprietaire);
        EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA import REVOKE USAGE, SELECT, UPDATE ON SEQUENCES FROM pharma_app', v_proprietaire);
        EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE %I IN SCHEMA import REVOKE EXECUTE ON FUNCTIONS FROM pharma_app', v_proprietaire);
    END IF;
    REVOKE EXECUTE ON ALL FUNCTIONS IN SCHEMA import FROM pharma_app;
    REVOKE USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA import FROM pharma_app;
    REVOKE SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA import FROM pharma_app;
    REVOKE USAGE ON SCHEMA import FROM pharma_app;
END $retour$;
