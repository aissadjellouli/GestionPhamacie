-- =====================================================================
-- Tests du script 179 (réseau d'officines : droit « reseau.consulter ») et de son retour arrière, en transaction ANNULÉE, depuis la
-- racine du dépôt, après 178 :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/179_reseau_officines_consulter_tests.sql
-- Droit présent et donné au titulaire ; rejeu sans erreur ; aller, retour, aller.
-- =====================================================================
BEGIN;

\ir ../migration/179_reseau_officines_consulter.sql
\ir ../migration/179_reseau_officines_consulter.sql
SELECT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id WHERE r.code = 'titulaire' AND rp.permission_code = 'reseau.consulter') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'droit reseau.consulter attendu pour le titulaire'; END $$;
\endif

\ir ../migration/retour/179_reseau_officines_consulter_retour.sql
\ir ../migration/retour/179_reseau_officines_consulter_retour.sql
SELECT NOT EXISTS (SELECT 1 FROM permission WHERE code = 'reseau.consulter') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour doit retirer le droit'; END $$;
\endif
\ir ../migration/179_reseau_officines_consulter.sql
SELECT EXISTS (SELECT 1 FROM permission WHERE code = 'reseau.consulter') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour : droit attendu'; END $$;
\endif

\echo 'Tests 179 : OK (transaction annulée)'
ROLLBACK;
