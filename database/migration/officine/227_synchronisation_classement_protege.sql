-- =====================================================================
-- 227 -- Synchronisation : classement des tables (sync_table) modifiable par les scripts seulement (revue du 2026-12-11)
--   Depuis le script 226, sync_installer_declencheurs et sync_avancer_sequences s'exécutent avec les droits du propriétaire des tables, sur
--   les tables que sync_table classe « montante » ou « bidirectionnelle ». Les journaux inaltérables y sont légitimement (journal_vente,
--   journal_audit, registre_psychotrope, sceau_integrite…, envoyés au central). Si pharma_app (compte de l'API) pouvait écrire dans
--   sync_table, un compte compromis ferait poser par le propriétaire des déclencheurs ou des verrous sur des tables choisies par lui.
--   L'application n'écrit jamais dans sync_table (seuls les scripts numérotés, rôle propriétaire) : après la séparation des rôles (111b),
--   pharma_app n'y garde que la lecture, comme pour chaine_integrite. Avant 111b, pharma_app est propriétaire : rien n'est retiré (les
--   scripts suivants, lancés par lui, écrivent dans sync_table) ; 111b retire ce droit à son tour.
--   Aucune donnée modifiée. Retour : retour/227_synchronisation_classement_protege_retour.sql. Idempotent et rejouable. A exécuter après 226.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT (SELECT p.prosecdef FROM pg_proc p WHERE p.oid = to_regprocedure('public.sync_installer_declencheurs()')) THEN
        RAISE EXCEPTION 'Passer 226_synchronisation_droits_roles_separes.sql avant 227. Rien n''a été modifié.';
    END IF;
END $prerequis$;

DO $droits$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_app')
       AND (SELECT r.rolname FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner WHERE c.oid = 'public.sync_table'::regclass) <> 'pharma_app' THEN
        REVOKE INSERT, UPDATE, DELETE, TRUNCATE ON sync_table FROM pharma_app;
        GRANT SELECT ON sync_table TO pharma_app;
    END IF;
END $droits$;
