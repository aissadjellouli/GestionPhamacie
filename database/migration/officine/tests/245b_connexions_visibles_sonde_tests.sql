-- =====================================================================
-- Tests du script administrateur 245b (fonction connexions_base_visibles) et de son retour, depuis la racine du dépôt, sur une base
-- JETABLE, avec un SUPERUTILISATEUR (le script l'exige) :
--   psql -U postgres -d <base jetable> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/245b_connexions_visibles_sonde_tests.sql
-- Avec un compte non superutilisateur (pharma_app), le test est IGNORÉ avec un message, sans échec.
-- Aller, retour, retour, aller, aller : la fonction apparaît, disparaît, revient ; seul pharma_app peut l'exécuter ; elle ne rend ni requête ni
-- la session qui lit.
-- =====================================================================
SELECT (SELECT rolsuper FROM pg_roles WHERE rolname = current_user)
       AND EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_app') AS peut_tester \gset
\if :peut_tester
BEGIN;

-- Fonction déjà présente au compte de l'API (restauration --no-owner) : le 245b la rend au superutilisateur
CREATE OR REPLACE FUNCTION public.connexions_base_visibles() RETURNS TABLE (pid integer, compte text, application text, debut_session timestamptz, adresse inet)
LANGUAGE sql STABLE AS $f$ SELECT NULL::integer, NULL::text, NULL::text, NULL::timestamptz, NULL::inet WHERE false $f$;
ALTER FUNCTION public.connexions_base_visibles() OWNER TO pharma_app;
\ir ../../../init/officine/07_245b_connexions_visibles_sonde.sql
SELECT (SELECT r.rolsuper FROM pg_proc p JOIN pg_roles r ON r.oid = p.proowner WHERE p.oid = 'public.connexions_base_visibles()'::regprocedure) AS proprietaire_aller \gset
SELECT to_regprocedure('public.connexions_base_visibles()') IS NOT NULL AS fonction_aller \gset
SELECT has_function_privilege('pharma_app', 'public.connexions_base_visibles()', 'EXECUTE') AS droit_aller \gset
\ir ../retour/245b_connexions_visibles_sonde_retour.sql
\ir ../retour/245b_connexions_visibles_sonde_retour.sql
SELECT to_regprocedure('public.connexions_base_visibles()') IS NULL AS fonction_retour \gset
\ir ../../../init/officine/07_245b_connexions_visibles_sonde.sql
\ir ../../../init/officine/07_245b_connexions_visibles_sonde.sql
SELECT to_regprocedure('public.connexions_base_visibles()') IS NOT NULL AS fonction_rejeu \gset
-- Aucune session n'est rendue deux fois ni celle qui lit ; aucune colonne de texte de requête
SELECT count(*) FILTER (WHERE pid = pg_backend_pid()) = 0 AS sans_soi,
       (SELECT count(*) FROM information_schema.routines r JOIN information_schema.parameters p ON p.specific_name = r.specific_name
         WHERE r.routine_name = 'connexions_base_visibles' AND p.parameter_mode = 'OUT' AND p.parameter_name = 'query') = 0 AS sans_requete
FROM connexions_base_visibles() \gset
-- PUBLIC n'a pas le droit d'exécuter
SELECT NOT has_function_privilege('public', 'public.connexions_base_visibles()', 'EXECUTE') AS public_sans_droit \gset

SELECT :'fonction_aller' = 't' AND :'droit_aller' = 't' AND :'fonction_retour' = 't' AND :'fonction_rejeu' = 't'
       AND :'sans_soi' = 't' AND :'sans_requete' = 't' AND :'public_sans_droit' = 't' AND :'proprietaire_aller' = 't' AS ok \gset
\if :ok
    \echo 'Tests 245b : tous réussis (aller, retour, aller ; transaction annulée)'
\else
    DO $$ BEGIN RAISE EXCEPTION '245b : fonction attendue (aller, retour, aller ; droit pharma_app seul ; ni requête ni session qui lit)'; END $$;
\endif
ROLLBACK;
\else
    \echo 'IGNORÉ : 245b exige un superutilisateur et le rôle pharma_app (compte courant non superutilisateur ou rôle absent)'
\endif
