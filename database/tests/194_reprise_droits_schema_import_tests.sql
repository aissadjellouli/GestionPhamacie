-- =====================================================================
-- Tests du script 194 (droits du compte de l'API sur le schéma « import ») et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, sur une base JETABLE (jamais sur une base de travail), par pharma_app (droit CREATEROLE) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/194_reprise_droits_schema_import_tests.sql
-- Séparation des rôles simulée : un rôle d'essai devient propriétaire du schéma import et de import.session (comme pharma_proprietaire
-- après 111b) ; pharma_app en est membre SANS hériter de ses droits. Le rôle d'essai disparaît avec l'annulation.
-- =====================================================================
BEGIN;

-- Base non séparée : rien n'est écrit
\ir ../migration/194_reprise_droits_schema_import.sql
\ir ../migration/194_reprise_droits_schema_import.sql

CREATE ROLE essai_proprietaire_194 NOLOGIN;
GRANT essai_proprietaire_194 TO pharma_app WITH INHERIT FALSE, SET TRUE;
DO $$ BEGIN EXECUTE format('GRANT CREATE ON DATABASE %I TO essai_proprietaire_194', current_database()); END $$;
GRANT CREATE ON SCHEMA import TO essai_proprietaire_194;   -- exigé pour lui donner une table du schéma
-- Tout le schéma import change de propriétaire, comme REASSIGN OWNED dans 111b (tables, séquences, vues, fonctions)
DO $$
DECLARE o record;
BEGIN
    FOR o IN SELECT c.oid::regclass AS nom, c.relkind FROM pg_class c
             WHERE c.relnamespace = 'import'::regnamespace AND c.relkind IN ('r', 'v', 'm', 'p') LOOP
        EXECUTE format('ALTER TABLE %s OWNER TO essai_proprietaire_194', o.nom);   -- séquences liées : suivent leur table
    END LOOP;
    FOR o IN SELECT c.oid::regclass AS nom FROM pg_class c
             WHERE c.relnamespace = 'import'::regnamespace AND c.relkind = 'S' AND pg_get_userbyid(c.relowner) = 'pharma_app' LOOP
        EXECUTE format('ALTER SEQUENCE %s OWNER TO essai_proprietaire_194', o.nom);
    END LOOP;
    FOR o IN SELECT p.oid::regprocedure AS nom FROM pg_proc p WHERE p.pronamespace = 'import'::regnamespace LOOP
        EXECUTE format('ALTER ROUTINE %s OWNER TO essai_proprietaire_194', o.nom);
    END LOOP;
END $$;
ALTER SCHEMA import OWNER TO essai_proprietaire_194;

DO $$ BEGIN
    ASSERT NOT has_schema_privilege('pharma_app', 'import', 'USAGE'), 'avant 194 : aucun droit sur le schéma import (défaut constaté par la revue n° 10)';
    ASSERT NOT has_table_privilege('pharma_app', (SELECT c.oid FROM pg_class c WHERE c.relnamespace = 'import'::regnamespace AND c.relname = 'session'), 'INSERT'), 'avant 194 : aucun droit sur import.session';
END $$;

-- Aller (deux fois), comme le fait la mise à jour après 111b : scripts lancés par le propriétaire
SET ROLE essai_proprietaire_194;
\ir ../migration/194_reprise_droits_schema_import.sql
\ir ../migration/194_reprise_droits_schema_import.sql
RESET ROLE;

DO $$ BEGIN
    ASSERT has_schema_privilege('pharma_app', 'import', 'USAGE'), 'après 194 : USAGE sur le schéma import';
    ASSERT has_table_privilege('pharma_app', (SELECT c.oid FROM pg_class c WHERE c.relnamespace = 'import'::regnamespace AND c.relname = 'session'), 'SELECT, INSERT, UPDATE, DELETE'), 'après 194 : lecture et écriture de import.session';
    ASSERT EXISTS (SELECT 1 FROM pg_default_acl d WHERE d.defaclnamespace = 'import'::regnamespace
                   AND d.defaclrole = 'essai_proprietaire_194'::regrole AND d.defaclobjtype = 'r'), 'droits par défaut posés pour les tables futures';
END $$;

-- Un objet créé ensuite par le propriétaire est accessible à pharma_app
SET ROLE essai_proprietaire_194;
CREATE TABLE import.essai_194 (id int);
RESET ROLE;
DO $$ BEGIN
    ASSERT has_table_privilege('pharma_app', (SELECT c.oid FROM pg_class c WHERE c.relnamespace = 'import'::regnamespace AND c.relname = 'essai_194'), 'INSERT'), 'table créée après 194 : droits par défaut appliqués';
END $$;

-- Retour (deux fois), puis aller de nouveau
SET ROLE essai_proprietaire_194;
\ir ../migration/retour/194_reprise_droits_schema_import_retour.sql
\ir ../migration/retour/194_reprise_droits_schema_import_retour.sql
RESET ROLE;
DO $$ BEGIN
    ASSERT NOT has_schema_privilege('pharma_app', 'import', 'USAGE'), 'après le retour : plus de droit sur le schéma import';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_default_acl d WHERE d.defaclnamespace = 'import'::regnamespace AND d.defaclrole = 'essai_proprietaire_194'::regrole),
        'après le retour : droits par défaut retirés';
END $$;
SET ROLE essai_proprietaire_194;
\ir ../migration/194_reprise_droits_schema_import.sql
RESET ROLE;
DO $$ BEGIN
    ASSERT has_table_privilege('pharma_app', (SELECT c.oid FROM pg_class c WHERE c.relnamespace = 'import'::regnamespace AND c.relname = 'session'), 'INSERT'), 'aller après retour : droits rendus';
END $$;

ROLLBACK;
\echo '194 : tous réussis'
