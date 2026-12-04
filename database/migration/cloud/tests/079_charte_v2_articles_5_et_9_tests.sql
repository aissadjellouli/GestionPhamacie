-- =====================================================================
-- Tests du script 079 (charte des réseaux, version 2 : articles 5 et 9 corrigés en place), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/079_charte_v2_articles_5_et_9_tests.sql
-- Nécessite psql 15 ou plus (variables ERROR et LAST_ERROR_MESSAGE).
-- Texte exact des articles 5 et 9 ; correction d'une version 2 de la première écriture du 078, version 1 sans retours chariot (base
-- de dev) ou en CRLF (installation neuve) ; installation neuve : le 078 écrit directement le texte corrigé ; rejeu sans effet ; arrêt
-- sans rien modifier ni arrêter le rejeu (signature, lecture ou adhésion sous la version 2, version 3 publiée : avertissement) ; arrêt sur
-- texte inattendu ; retour arrière refusé (lecture, adhésion, version 3), retour et repassage. Base d'essai NEUVE exigée (garde en tête).
-- =====================================================================
SET client_encoding = 'UTF8';
\set ON_ERROR_STOP on

-- Garde : base d'essai NEUVE exigée (00_creer_base_centrale.ps1 ... -AvecTests, étapes 2.1 et 2.2 de la mise en production). Ce test
-- supprime puis recrée la version 2 de la charte et compte des lignes de toute la base : il ne peut pas réussir sur la base en service
-- ni sur une copie d'un central utilisé (version 2 déjà signée, lue ou acceptée à une adhésion, version 3 publiée).
DO $garde$
DECLARE n bigint;
BEGIN
    SELECT (SELECT count(*) FROM reseau_signature WHERE version = 2) + (SELECT count(*) FROM reseau_charte_lecture WHERE version = 2)
           + (SELECT count(*) FROM reseau_defaut_adhesion WHERE charte_version = 2) INTO n;
    IF n > 0 OR (SELECT max(version) FROM reseau_charte) IS DISTINCT FROM 2 OR EXISTS (SELECT 1 FROM officine WHERE id = 'a0000000-0000-0000-0000-000000000791') THEN
        RAISE EXCEPTION 'Tests 079 : base d''essai NEUVE exigée (version 2 de la charte déjà servie, version 3 publiée ou données d''essai 079 présentes). Lancer ces tests sur une base créée par 00_creer_base_centrale.ps1 -AvecTests, jamais sur la base en service ni sur sa copie.';
    END IF;
END $garde$;BEGIN;

\ir ../079_charte_v2_articles_5_et_9.sql
\ir ../079_charte_v2_articles_5_et_9.sql

CREATE TEMP TABLE t079_res (cas text PRIMARY KEY, err boolean, msg text);

-- Version 2 attendue, calculée sans le code du script : première écriture du 078 (corrigee = false) ou texte corrigé (true)
CREATE FUNCTION pg_temp.v2_attendue(v1 text, corrigee boolean) RETURNS text LANGUAGE sql AS $$
    SELECT CASE WHEN corrigee THEN replace(replace(b, ', consultation sans réciprocité. Ces signalements', '. Ces signalements'),
                'Une nouvelle version est proposée à tous ; tant qu''elle n''est pas signée, aucune nouvelle recherche ni adhésion.',
                'Une nouvelle version est proposée à tous ; si elle ajoute une obligation, aucune nouvelle recherche ni adhésion tant qu''elle '
                'n''est pas signée ; si elle ne fait qu''en retirer, aucune nouvelle signature n''est exigée.') ELSE b END
    FROM (SELECT replace(replace(replace(v1, E'\r\n7) Respecter la réciprocité : celui qui consulte accepte d''être consultable.', ''),
                                 E'\n7) Respecter la réciprocité : celui qui consulte accepte d''être consultable.', ''),
                         'officines — version 1', 'officines — version 2') AS b) x
$$;
-- Fins de ligne de la version 1 (lf : base de dev ; crlf : installation neuve sous Windows), version 2 d'avant ou d'après le 079
CREATE FUNCTION pg_temp.etat(p_fins text, p_corrigee boolean) RETURNS void LANGUAGE plpgsql AS $$
DECLARE v1 text := replace((SELECT texte FROM reseau_charte WHERE version = 1), E'\r\n', E'\n');
BEGIN
    IF p_fins = 'crlf' THEN v1 := replace(v1, E'\n', E'\r\n'); END IF;
    UPDATE reseau_charte SET texte = v1 WHERE version = 1;
    UPDATE reseau_charte SET texte = pg_temp.v2_attendue(v1, p_corrigee) WHERE version = 2;
END $$;
CREATE FUNCTION pg_temp.v2_corrigee() RETURNS boolean LANGUAGE sql AS $$
    SELECT (SELECT texte FROM reseau_charte WHERE version = 2) = pg_temp.v2_attendue((SELECT texte FROM reseau_charte WHERE version = 1), true)
$$;
CREATE FUNCTION pg_temp.v2_avant() RETURNS boolean LANGUAGE sql AS $$
    SELECT (SELECT texte FROM reseau_charte WHERE version = 2) = pg_temp.v2_attendue((SELECT texte FROM reseau_charte WHERE version = 1), false)
$$;

-- ---- Texte exact des articles 5 et 9 de la version 2 ----
DO $$
DECLARE v2 text := (SELECT texte FROM reseau_charte WHERE version = 2);
BEGIN
    ASSERT pg_temp.v2_corrigee(), 'après le 079 : version 2 corrigée';
    ASSERT (SELECT count(*) FROM cloud_charte_parties(v2)) = 10, 'toujours 10 parties';
    ASSERT (SELECT texte FROM cloud_charte_parties(v2) WHERE partie = 6) LIKE E'5. Contrôles automatiques\r\nLe logiciel limite%'
        OR (SELECT texte FROM cloud_charte_parties(v2) WHERE partie = 6) LIKE E'5. Contrôles automatiques\nLe logiciel limite%', 'partie 6 : article 5';
    ASSERT strpos(v2, 'Le logiciel limite les recherches et signale les comportements anormaux : limites dépassées plusieurs jours, essais de '
                      'quantités successifs, dépannages ou offres non honorés. Ces signalements sont visibles des membres, sans aucun détail de stock.') > 0,
        'article 5 : sans « consultation sans réciprocité », le reste inchangé';
    ASSERT strpos(v2, 'la version de la charte. Une nouvelle version est proposée à tous ; si elle ajoute une obligation, aucune nouvelle recherche '
                      'ni adhésion tant qu''elle n''est pas signée ; si elle ne fait qu''en retirer, aucune nouvelle signature n''est exigée. '
                      'Le texte signé reste consultable à tout moment.') > 0, 'article 9 : nouvelle règle, le reste inchangé';
    ASSERT strpos(v2, 'réciprocité') = 0 AND strpos(v2, 'tant qu''elle n''est pas signée, aucune') = 0, 'plus d''ancienne phrase';
    ASSERT (SELECT texte FROM reseau_charte WHERE version = 1) LIKE '%consultation sans réciprocité%', 'version 1 inchangée';
    ASSERT (SELECT signatures_anterieures_valables FROM reseau_charte WHERE version = 2), 'version 2 : signatures antérieures toujours valables';
END $$;

-- ---- Base de dev (version 1 sans retours chariot) : version 2 de la première écriture du 078 corrigée ----
SELECT pg_temp.etat('lf', false);
DO $$ BEGIN ASSERT pg_temp.v2_avant() AND NOT pg_temp.v2_corrigee(), 'lf : état d''avant'; END $$;
\ir ../079_charte_v2_articles_5_et_9.sql
\ir ../079_charte_v2_articles_5_et_9.sql
DO $$ BEGIN
    ASSERT pg_temp.v2_corrigee(), 'lf : version 2 corrigée (rejeu sans effet)';
    ASSERT strpos((SELECT texte FROM reseau_charte WHERE version = 2), E'\r') = 0, 'lf : aucun retour chariot ajouté';
END $$;

-- ---- Installation en CRLF : même correction, fins de ligne gardées ----
SELECT pg_temp.etat('crlf', false);
\ir ../079_charte_v2_articles_5_et_9.sql
DO $$
DECLARE v2 text := (SELECT texte FROM reseau_charte WHERE version = 2);
BEGIN
    ASSERT pg_temp.v2_corrigee(), 'crlf : version 2 corrigée';
    ASSERT strpos(v2, E'\r\n') > 0 AND strpos(replace(v2, E'\r\n', ''), E'\n') = 0, 'crlf : fins de ligne CRLF gardées';
END $$;

-- ---- Installation neuve : le 078 écrit directement le texte corrigé (LF et CRLF), le 079 n'a rien à faire ----
SET client_min_messages = warning;
SELECT pg_temp.etat('lf', false);
DELETE FROM reseau_charte WHERE version = 2;
\ir ../078_charte_v2_sans_reciprocite.sql
DO $$ BEGIN ASSERT pg_temp.v2_corrigee(), '078 neuf (lf) : texte corrigé'; END $$;
SELECT pg_temp.etat('crlf', false);
DELETE FROM reseau_charte WHERE version = 2;
\ir ../078_charte_v2_sans_reciprocite.sql
\ir ../079_charte_v2_articles_5_et_9.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT pg_temp.v2_corrigee() AND strpos((SELECT texte FROM reseau_charte WHERE version = 2), E'\r\n') > 0, '078 neuf (crlf) : texte corrigé';
    ASSERT (SELECT signatures_anterieures_valables FROM reseau_charte WHERE version = 2), '078 neuf : signatures antérieures valables';
END $$;

-- ---- Version 2 déjà servie ou version 3 publiée : avertissement, rien n'est modifié, le rejeu continue (ON_ERROR_STOP actif) ----
INSERT INTO officine (id, libelle) VALUES ('a0000000-0000-0000-0000-000000000791', 'Essai 079 A');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t79', 'Titulaire 079', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't79@exemple.invalid', 'tests 079');
END $$;
SET client_min_messages = error;

-- Signature de la version 2 (d'avant la correction)
SELECT pg_temp.etat('lf', false);
SAVEPOINT s_sig;
INSERT INTO reseau_signature (officine_id, version, compte_id, signe_le, lecture_verifiee)
SELECT 'a0000000-0000-0000-0000-000000000791', 2, c.id, now(), true FROM compte_distant c WHERE c.identifiant = 'titulaire.t79';
\ir ../079_charte_v2_articles_5_et_9.sql
\ir ../079_charte_v2_articles_5_et_9.sql
DO $$ BEGIN ASSERT pg_temp.v2_avant(), 'signature : sans arrêt, texte inchangé'; END $$;
ROLLBACK TO SAVEPOINT s_sig;

-- Lecture enregistrée de la version 2
SAVEPOINT s_lec;
INSERT INTO reseau_charte_lecture (officine_id, version, compte_id, partie, affichee_le)
SELECT 'a0000000-0000-0000-0000-000000000791', 2, c.id, 1, now() FROM compte_distant c WHERE c.identifiant = 'titulaire.t79';
\ir ../079_charte_v2_articles_5_et_9.sql
DO $$ BEGIN ASSERT pg_temp.v2_avant(), 'lecture : sans arrêt, texte inchangé'; END $$;

-- Retour refusé quand la version 2 corrigée a été lue
SELECT pg_temp.etat('lf', true);
\set ON_ERROR_STOP off
SAVEPOINT s1;
\ir ../retour/079_charte_v2_articles_5_et_9_retour.sql
\set err :ERROR
\set msg :'LAST_ERROR_MESSAGE'
ROLLBACK TO SAVEPOINT s1;
\set ON_ERROR_STOP on
INSERT INTO t079_res VALUES ('retour_lecture', :err, :msg);
DO $$ BEGIN ASSERT (SELECT err AND msg LIKE 'Retour du 079 refusé%0 signature(s), 1 lecture(s), 0 adhésion(s)%' FROM t079_res WHERE cas = 'retour_lecture'), 'arrêt attendu : retour_lecture'; END $$;
DO $$ BEGIN ASSERT pg_temp.v2_corrigee(), 'retour refusé (lecture) : texte corrigé gardé'; END $$;
ROLLBACK TO SAVEPOINT s_lec;

-- Adhésion à un réseau par défaut sous la version 2, sans signature ni lecture de la version 2
SELECT pg_temp.etat('lf', false);
SAVEPOINT s_adh;
INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
SELECT 'a0000000-0000-0000-0000-000000000791', 'national', 'dz', 2, c.id FROM compte_distant c WHERE c.identifiant = 'titulaire.t79';
\ir ../079_charte_v2_articles_5_et_9.sql
DO $$ BEGIN ASSERT pg_temp.v2_avant(), 'adhésion : sans arrêt, texte inchangé'; END $$;
SELECT pg_temp.etat('lf', true);
\set ON_ERROR_STOP off
SAVEPOINT s1;
\ir ../retour/079_charte_v2_articles_5_et_9_retour.sql
\set err :ERROR
\set msg :'LAST_ERROR_MESSAGE'
ROLLBACK TO SAVEPOINT s1;
\set ON_ERROR_STOP on
INSERT INTO t079_res VALUES ('retour_adhesion', :err, :msg);
DO $$ BEGIN ASSERT (SELECT err AND msg LIKE 'Retour du 079 refusé%0 signature(s), 0 lecture(s), 1 adhésion(s)%' FROM t079_res WHERE cas = 'retour_adhesion'), 'arrêt attendu : retour_adhesion'; END $$;
DO $$ BEGIN ASSERT pg_temp.v2_corrigee(), 'retour refusé (adhésion) : texte corrigé gardé'; END $$;
ROLLBACK TO SAVEPOINT s_adh;

-- Version 3 déjà publiée (version 2 d'avant la correction, puis corrigée pour le retour)
SELECT pg_temp.etat('lf', false);
SAVEPOINT s_v3;
INSERT INTO reseau_charte (version, texte)
SELECT 3, 'Charte de test 079, version 3' || E'\n\n' || 'Préambule' || E'\n' || repeat('Texte du préambule. ', 5) || E'\n\n' || '1. Article' || E'\n' || repeat('Texte de l''article. ', 5);
\ir ../079_charte_v2_articles_5_et_9.sql
DO $$ BEGIN ASSERT pg_temp.v2_avant(), 'version 3 : sans arrêt, version 2 inchangée'; END $$;
SELECT pg_temp.etat('lf', true);
\set ON_ERROR_STOP off
SAVEPOINT s1;
\ir ../retour/079_charte_v2_articles_5_et_9_retour.sql
\set err :ERROR
\set msg :'LAST_ERROR_MESSAGE'
ROLLBACK TO SAVEPOINT s1;
\set ON_ERROR_STOP on
INSERT INTO t079_res VALUES ('retour_version3', :err, :msg);
DO $$ BEGIN ASSERT (SELECT err AND msg LIKE 'Retour du 079 refusé%n''est plus la version courante%' FROM t079_res WHERE cas = 'retour_version3'), 'arrêt attendu : retour_version3'; END $$;
DO $$ BEGIN ASSERT pg_temp.v2_corrigee(), 'retour refusé (version 3) : texte corrigé gardé'; END $$;
ROLLBACK TO SAVEPOINT s_v3;
RESET client_min_messages;

-- ---- Texte inattendu : seul cas d'arrêt, rien n'est modifié ----
SELECT pg_temp.etat('lf', false);
UPDATE reseau_charte SET texte = texte || ' Ajout.' WHERE version = 2;
\set ON_ERROR_STOP off
SAVEPOINT s1;
\ir ../079_charte_v2_articles_5_et_9.sql
\set err :ERROR
\set msg :'LAST_ERROR_MESSAGE'
ROLLBACK TO SAVEPOINT s1;
\set ON_ERROR_STOP on
INSERT INTO t079_res VALUES ('inattendu', :err, :msg);
DO $$ BEGIN ASSERT (SELECT err AND msg LIKE '%texte inattendu%Rien n''a été modifié.' FROM t079_res WHERE cas = 'inattendu'), 'arrêt attendu : inattendu'; END $$;
DO $$ BEGIN ASSERT (SELECT texte FROM reseau_charte WHERE version = 2) LIKE '% Ajout.', 'texte inattendu : inchangé'; END $$;

-- ---- Retour arrière puis repassage (CRLF) ----
SELECT pg_temp.etat('crlf', true);
\ir ../retour/079_charte_v2_articles_5_et_9_retour.sql
\ir ../retour/079_charte_v2_articles_5_et_9_retour.sql
DO $$ BEGIN ASSERT pg_temp.v2_avant(), 'retour : texte de la première écriture du 078 (rejouable)'; END $$;
\ir ../079_charte_v2_articles_5_et_9.sql
DO $$ BEGIN ASSERT pg_temp.v2_corrigee(), 'repassage : texte corrigé'; END $$;

\echo 'Tests 079 : tous réussis (transaction annulée)'
ROLLBACK;
