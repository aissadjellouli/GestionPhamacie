-- Tests du script 227 (à passer après 227, dans une transaction annulée, par le propriétaire de la base ou un superutilisateur).
-- Rôles séparés (111b) : pharma_app lit sync_table mais n'y écrit plus, et l'activation de la synchronisation marche toujours sous
-- pharma_app ; rôles non séparés : rien n'est retiré au propriétaire. Retour puis aller.
SET client_encoding = 'UTF8';
BEGIN;
SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_app')
       AND (SELECT r.rolname FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner WHERE c.oid = 'public.sync_table'::regclass) <> 'pharma_app'
       AS roles_separes \gset
\if :roles_separes
DO $t$ BEGIN
    IF NOT has_table_privilege('pharma_app', 'sync_table', 'SELECT') THEN RAISE EXCEPTION '227 : lecture de sync_table retirée à pharma_app'; END IF;
    IF has_table_privilege('pharma_app', 'sync_table', 'INSERT') OR has_table_privilege('pharma_app', 'sync_table', 'UPDATE')
       OR has_table_privilege('pharma_app', 'sync_table', 'DELETE') OR has_table_privilege('pharma_app', 'sync_table', 'TRUNCATE') THEN
        RAISE EXCEPTION '227 : pharma_app peut encore écrire dans sync_table';
    END IF;
END $t$;
\ir ../retour/227_synchronisation_classement_protege_retour.sql
DO $t$ BEGIN
    IF NOT has_table_privilege('pharma_app', 'sync_table', 'UPDATE') THEN RAISE EXCEPTION '227 : retour non fait'; END IF;
END $t$;
\ir ../227_synchronisation_classement_protege.sql
\ir ../227_synchronisation_classement_protege.sql
DO $t$ BEGIN
    IF has_table_privilege('pharma_app', 'sync_table', 'UPDATE') THEN RAISE EXCEPTION '227 : aller rejoué non fait'; END IF;
END $t$;
SELECT pg_has_role(current_user, 'pharma_app', 'USAGE') AS peut_prendre_app \gset
\if :peut_prendre_app
SET ROLE pharma_app;
DO $t$
DECLARE refuse boolean := false;
BEGIN
    BEGIN
        INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES ('essai_227', 'montante', '{}', '{}', false, NULL);
    EXCEPTION WHEN insufficient_privilege THEN refuse := true;
    END;
    IF NOT refuse THEN RAISE EXCEPTION '227 : écriture dans sync_table acceptée sous pharma_app'; END IF;
    UPDATE sync_parametre SET active = true WHERE id = 1;
    IF sync_installer_declencheurs() < 1 THEN RAISE EXCEPTION '227 : activation impossible sous pharma_app'; END IF;
END $t$;
RESET ROLE;
\endif
\echo 'Tests 227 (rôles séparés) : OK'
\else
DO $t$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_app') AND NOT has_table_privilege('pharma_app', 'sync_table', 'INSERT') THEN
        RAISE EXCEPTION '227 : droit retiré au propriétaire pharma_app (les scripts suivants ne passeraient plus)';
    END IF;
END $t$;
\echo 'Tests 227 (rôles non séparés) : OK'
\endif
ROLLBACK;
