-- =====================================================================
-- 245b — Visibilité des connexions à la base pour la sonde de l'API (lot « export », décisions du titulaire du 2026-12-13).
-- SCRIPT D'ADMINISTRATEUR (superutilisateur PostgreSQL), hors suite numérotée, sur le modèle de 111b et 163b. Rangé dans
-- database/init/officine (07_245b_connexions_visibles_sonde.sql), lancé par creer_base_officine et mettre_a_jour_base_officine comme 163b.
--
-- Pourquoi : la sonde de l'API relève les sessions ouvertes sur la base par autre chose que l'API (psql, pgAdmin, outil tiers, compte
-- postgres…). CONSTAT sur pharmacie_test (PostgreSQL 18) : le compte de l'API (pharma_app) ne voit, pour les sessions des AUTRES comptes,
-- que le pid et le compte ; la base, le nom d'application, le début de session et l'adresse restent masqués. Sans ce script la sonde ne
-- distingue donc pas une session de la base de l'officine d'une session sur une autre base, et ne peut pas la nommer.
--
-- Droit ciblé (moindre privilège) : PAS d'appartenance de pharma_app à pg_read_all_stats ni pg_monitor (elle lirait le texte des requêtes
-- des autres sessions). Une fonction à droits de son propriétaire (le superutilisateur qui lance ce script) rend SEULEMENT pid, compte,
-- nom d'application, début de session et adresse des sessions « client backend » de la base courante, jamais le texte des requêtes ;
-- pharma_app reçoit le droit de l'exécuter, personne d'autre.
--
-- Mode d'emploi (par base, une fois ; la fonction est propre à chaque base : à refaire après une restauration sur une base neuve) :
--   psql -U postgres -d <base> -v ON_ERROR_STOP=1 -f 07_245b_connexions_visibles_sonde.sql
-- Retour arrière : database/migration/officine/retour/245b_connexions_visibles_sonde_retour.sql. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $$
BEGIN
    IF NOT (SELECT rolsuper FROM pg_roles WHERE rolname = current_user) THEN
        RAISE EXCEPTION '245b : à exécuter par un superutilisateur PostgreSQL (pas par pharma_app)';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_app') THEN
        RAISE EXCEPTION '245b : le rôle pharma_app (compte de l''API) n''existe pas';
    END IF;
END;
$$;

CREATE OR REPLACE FUNCTION public.connexions_base_visibles()
RETURNS TABLE (pid integer, compte text, application text, debut_session timestamptz, adresse inet)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
AS $fn$
    SELECT a.pid, a.usename::text, a.application_name, a.backend_start, a.client_addr
    FROM pg_catalog.pg_stat_activity a
    WHERE a.datname = pg_catalog.current_database()
      AND a.backend_type = 'client backend'
      AND a.pid <> pg_catalog.pg_backend_pid()
$fn$;
-- Propriétaire : le superutilisateur qui lance ce script, même si la fonction existait déjà (CREATE OR REPLACE garde l'ancien propriétaire ;
-- une restauration --no-owner la recrée au compte de l'API, qui ne voit pas les sessions des autres comptes : sonde aveugle)
ALTER FUNCTION public.connexions_base_visibles() OWNER TO CURRENT_USER;
COMMENT ON FUNCTION public.connexions_base_visibles() IS 'Script 245b : sessions client de la base courante (pid, compte, application, début, adresse) pour la sonde de l''API ; jamais le texte des requêtes';
REVOKE ALL ON FUNCTION public.connexions_base_visibles() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.connexions_base_visibles() TO pharma_app;

-- Contrôle (à lire dans la sortie) : doit afficher « t »
SELECT has_function_privilege('pharma_app', 'public.connexions_base_visibles()', 'EXECUTE') AS pharma_app_voit_les_connexions,
       (SELECT r.rolsuper FROM pg_proc p JOIN pg_roles r ON r.oid = p.proowner WHERE p.oid = 'public.connexions_base_visibles()'::regprocedure) AS proprietaire_superutilisateur;
