-- =====================================================================
-- Retour du script 227 : pharma_app retrouve l'écriture dans sync_table (droits donnés par 111b à toutes les tables).
-- Aucune donnée modifiée. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_app') AND to_regclass('public.sync_table') IS NOT NULL
       AND (SELECT r.rolname FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner WHERE c.oid = 'public.sync_table'::regclass) <> 'pharma_app' THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON sync_table TO pharma_app;
    END IF;
END $retour$;
