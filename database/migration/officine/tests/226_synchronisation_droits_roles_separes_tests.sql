-- Tests du script 226 (à passer après 226, dans une transaction annulée, par le propriétaire de la base ou un superutilisateur).
-- Attributs des deux fonctions ; si les rôles sont séparés (111b) et que le compte de test peut prendre le rôle pharma_app : activation de
-- la synchronisation (déclencheurs posés puis retirés) et avance des n° d'un journal en ajout seul, sous pharma_app ; retour puis aller.
SET client_encoding = 'UTF8';
BEGIN;
DO $t$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['sync_installer_declencheurs()', 'sync_avancer_sequences(jsonb)'] LOOP
        IF NOT (SELECT p.prosecdef AND 'search_path=public, pg_temp' = ANY (p.proconfig) FROM pg_proc p WHERE p.oid = f::regprocedure) THEN
            RAISE EXCEPTION '226 : % pas en SECURITY DEFINER avec search_path fixé', f;
        END IF;
        IF has_function_privilege('public', f, 'EXECUTE') THEN RAISE EXCEPTION '226 : % encore exécutable par PUBLIC', f; END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_app') AND NOT has_function_privilege('pharma_app', f, 'EXECUTE') THEN
            RAISE EXCEPTION '226 : % non exécutable par pharma_app', f;
        END IF;
    END LOOP;
    RAISE NOTICE 'Tests 226 (attributs) : OK';
END $t$;

-- Sous pharma_app, seulement si les rôles sont séparés (pharma_app n'est plus propriétaire de sync_table) et si le rôle peut être pris
SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_app')
       AND pg_has_role(current_user, 'pharma_app', 'USAGE')
       AND (SELECT r.rolname FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner WHERE c.oid = 'public.sync_table'::regclass) <> 'pharma_app'
       AS roles_separes \gset
\if :roles_separes
SET ROLE pharma_app;
DO $t$
DECLARE n int; r record;
BEGIN
    UPDATE sync_parametre SET active = true WHERE id = 1;
    n := sync_installer_declencheurs();
    IF n < 1 OR NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'zz_sync_sortie') THEN
        RAISE EXCEPTION '226 : aucun déclencheur posé sous pharma_app (%)', n;
    END IF;
    UPDATE sync_parametre SET active = false WHERE id = 1;
    PERFORM sync_installer_declencheurs();
    IF EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'zz_sync_sortie') THEN RAISE EXCEPTION '226 : déclencheurs non retirés sous pharma_app'; END IF;
    -- Avance des n° : aucune table en échec de droits (journal_audit, en ajout seul pour pharma_app, compris s'il est envoyé)
    FOR r IN SELECT * FROM sync_avancer_sequences((SELECT jsonb_object_agg(s.nom_table, 1) FROM sync_table s WHERE s.cle_colonnes = '{id}')) LOOP
        IF r.erreur LIKE '42501%' THEN RAISE EXCEPTION '226 : avance refusée sous pharma_app pour % (%)', r.nom_table, r.erreur; END IF;
    END LOOP;
    RAISE NOTICE 'Tests 226 (sous pharma_app) : OK';
END $t$;
RESET ROLE;
\else
\echo 'Tests 226 : rôles non séparés ou pharma_app non accessible, essai sous pharma_app non fait'
\endif

\ir ../retour/226_synchronisation_droits_roles_separes_retour.sql
\ir ../retour/226_synchronisation_droits_roles_separes_retour.sql
DO $t$ BEGIN
    IF (SELECT prosecdef FROM pg_proc WHERE oid = 'sync_installer_declencheurs()'::regprocedure) THEN RAISE EXCEPTION '226 : retour non fait'; END IF;
END $t$;
\ir ../226_synchronisation_droits_roles_separes.sql
\ir ../226_synchronisation_droits_roles_separes.sql
DO $t$ BEGIN
    IF NOT (SELECT prosecdef FROM pg_proc WHERE oid = 'sync_avancer_sequences(jsonb)'::regprocedure) THEN RAISE EXCEPTION '226 : aller rejoué non fait'; END IF;
    RAISE NOTICE 'Tests 226 : OK';
END $t$;
ROLLBACK;
