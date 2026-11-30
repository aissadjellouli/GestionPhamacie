-- =====================================================================
-- Tests du script 195 (codes d'étiquettes internes sautés, promotion reconnue par instance PostgreSQL) et de son retour arrière, en
-- transaction ANNULÉE, depuis la racine du dépôt, sur une base JETABLE (jamais sur une base de travail) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/195_bascule_saut_codes_internes_instance_tests.sql
-- Instances simulées par les identifiants 111 et 222 (paramètre p_systeme). Un setval de séquence n'est pas annulé par ROLLBACK : la
-- base jetable en garde la trace (sans effet sur les tests).
-- =====================================================================
BEGIN;

-- Aller, retour, aller (avant tout saut, le retour passe)
\ir ../migration/195_bascule_saut_codes_internes_instance.sql
\ir ../migration/195_bascule_saut_codes_internes_instance.sql
\ir ../migration/retour/195_bascule_saut_codes_internes_instance_retour.sql
\ir ../migration/retour/195_bascule_saut_codes_internes_instance_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('bascule_saut_promotion(integer)') IS NOT NULL AND to_regprocedure('bascule_saut_promotion(integer, bigint)') IS NULL,
        'retour : version à un paramètre remise';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'bascule_promotion' AND column_name = 'systeme'), 'retour : colonne systeme retirée';
END $$;
\ir ../migration/195_bascule_saut_codes_internes_instance.sql

DO $$ BEGIN
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_bascule_saut_compteur' AND conrelid = 'bascule_saut'::regclass) LIKE '%code_interne%',
        'compteur code_interne admis';
    ASSERT to_regprocedure('bascule_saut_promotion(integer)') IS NULL, 'une seule version de la fonction (appel sans argument non ambigu)';
    ASSERT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ux_bascule_promotion_systeme_timeline'), 'clé unique (instance, timeline)';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ux_bascule_promotion_timeline'), 'clé unique sur la timeline seule retirée';
    PERFORM bascule_systeme_courant();   -- jamais d'erreur, droit 163b ou non
END $$;

SELECT setval('seq_code_interne', 500, true), setval('seq_numero_retour', 5, true) \gset

-- Instance 111 : première note sans saut (même si d'autres lignes existent), puis promotion en timeline 2
DO $$
DECLARE r record;
BEGIN
    SELECT * INTO r FROM bascule_saut_promotion(1, 111);
    ASSERT NOT r.saut_fait, 'première note de l''instance 111 : pas de saut';
    ASSERT (SELECT last_value FROM seq_code_interne) = 500, 'codes internes inchangés à la première note';
    SELECT * INTO r FROM bascule_saut_promotion(2, 111);
    ASSERT r.saut_fait AND r.compteurs_sautes >= 9, format('promotion : au moins 9 compteurs sautés, obtenu %s', r.compteurs_sautes);
    ASSERT (SELECT last_value FROM seq_code_interne) = 10500, 'codes internes : +10 000 (revue n° 36)';
    ASSERT (SELECT last_value FROM seq_numero_retour) = 1005, 'R- : +1 000 (inchangé)';
    ASSERT (SELECT s.detail || ':' || s.ancienne || '>' || s.nouvelle || ':' || s.reserve FROM bascule_saut s JOIN bascule_promotion p ON p.id = s.promotion_id
            WHERE p.systeme = 111 AND p.timeline = 2 AND s.compteur = 'code_interne') = '20:500>10500:10000', 'saut des codes internes noté';
    ASSERT (SELECT count(*) FROM journal_audit WHERE action = 'saut_compteur_bascule' AND details ->> 'compteur' = 'code_interne') >= 1, 'saut journalisé';
    SELECT * INTO r FROM bascule_saut_promotion(2, 111);
    ASSERT NOT r.saut_fait, 'relance : pas de second saut';
    ASSERT (SELECT last_value FROM seq_code_interne) = 10500, 'rien ne bouge à la relance';
END $$;

-- Base restaurée sur une instance neuve (222) : la timeline repart à 1 ; 2e serveur recréé puis promu en timeline 2 : saut (revue n° 37)
DO $$
DECLARE r record;
BEGIN
    SELECT * INTO r FROM bascule_saut_promotion(1, 222);
    ASSERT NOT r.saut_fait, 'instance neuve : première note sans saut';
    ASSERT (SELECT motif FROM bascule_promotion WHERE systeme = 222 AND timeline = 1) LIKE 'Première note de cette instance%', 'motif de la première note d''une instance';
    SELECT * INTO r FROM bascule_saut_promotion(2, 222);
    ASSERT r.saut_fait, 'timeline 2 déjà notée pour 111 : saut quand même pour 222 (avant 195 : aucun saut)';
    ASSERT (SELECT last_value FROM seq_code_interne) = 20500, 'codes internes : second saut';
    ASSERT (SELECT count(*) FROM bascule_promotion WHERE timeline = 2 AND saut) = 2, 'même timeline notée pour deux instances';
END $$;

-- Retour refusé après un saut des codes internes (trace à conserver)
SAVEPOINT avant_retour;
\set ON_ERROR_STOP off
\ir ../migration/retour/195_bascule_saut_codes_internes_instance_retour.sql
\set retour_en_erreur :ERROR
\set ON_ERROR_STOP on
ROLLBACK TO SAVEPOINT avant_retour;
\if :retour_en_erreur
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour arrière aurait dû être refusé après un saut des codes internes'; END $$;
\endif

ROLLBACK;
\echo '195 : tous réussis'
