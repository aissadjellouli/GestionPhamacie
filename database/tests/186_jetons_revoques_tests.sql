-- =====================================================================
-- Tests du script 186 (jetons révoqués à la déconnexion) et de son retour arrière, en transaction ANNULÉE, depuis la racine du dépôt :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/186_jetons_revoques_tests.sql
-- Table ordinaire (journalisée, donc répliquée vers le 2e serveur), forme de l'identifiant, un seul enregistrement par jeton,
-- purge des expirés, rejeu sans effet, retour (table supprimée), puis aller.
-- =====================================================================
BEGIN;

\ir ../migration/186_jetons_revoques.sql
\ir ../migration/186_jetons_revoques.sql

DO $$ BEGIN
    ASSERT to_regclass('public.jeton_revoque') IS NOT NULL, 'table créée';
    ASSERT (SELECT relpersistence FROM pg_class WHERE oid = 'public.jeton_revoque'::regclass) = 'p', 'table journalisée (jamais UNLOGGED : répliquée vers le 2e serveur)';
    ASSERT EXISTS (SELECT 1 FROM pg_indexes WHERE tablename = 'jeton_revoque' AND indexname = 'ix_jeton_revoque_expire'), 'index de purge';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'jeton_revoque') = 'jamais', 'classée « jamais » dans sync_table (jamais envoyée au central)';
    -- Clé primaire et contrôle de forme seulement (PostgreSQL 18 range aussi les NOT NULL dans pg_constraint, type « n »)
    ASSERT (SELECT count(*) FROM pg_constraint WHERE conrelid = 'public.jeton_revoque'::regclass AND contype IN ('p', 'c')) = 2, 'clé primaire et forme de l''identifiant';

    INSERT INTO jeton_revoque (jti, expire_le) VALUES ('0123456789abcdef0123456789abcdef', now() + interval '2 hours'),
                                                      ('fedcba9876543210fedcba9876543210', now() - interval '1 hour');
    -- Un jeton déjà révoqué ne s'enregistre pas deux fois (la requête de l'API le remplace)
    INSERT INTO jeton_revoque (jti, expire_le) VALUES ('0123456789abcdef0123456789abcdef', now() + interval '3 hours')
        ON CONFLICT (jti) DO UPDATE SET expire_le = EXCLUDED.expire_le;
    ASSERT (SELECT count(*) FROM jeton_revoque) = 2, 'un seul enregistrement par jeton';
    BEGIN
        INSERT INTO jeton_revoque (jti, expire_le) VALUES ('0123456789abcdef0123456789abcdef', now() + interval '1 hour');
        RAISE EXCEPTION 'doublon accepté';
    EXCEPTION WHEN unique_violation THEN NULL; END;
    BEGIN
        INSERT INTO jeton_revoque (jti, expire_le) VALUES ('court', now() + interval '1 hour');
        RAISE EXCEPTION 'identifiant trop court accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN
        INSERT INTO jeton_revoque (jti, expire_le) VALUES ('forme libre; DROP TABLE x', now() + interval '1 hour');
        RAISE EXCEPTION 'identifiant de forme libre accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN
        INSERT INTO jeton_revoque (jti, expire_le) VALUES ('aaaaaaaaaaaaaaaa', NULL);
        RAISE EXCEPTION 'fin de validité absente acceptée';
    EXCEPTION WHEN not_null_violation THEN NULL; END;

    -- Purge (requête de l'API) : seul le jeton expiré disparaît
    DELETE FROM jeton_revoque WHERE expire_le <= now();
    ASSERT (SELECT count(*) FROM jeton_revoque) = 1 AND EXISTS (SELECT 1 FROM jeton_revoque WHERE jti = '0123456789abcdef0123456789abcdef'), 'purge des expirés';
    ASSERT (SELECT revoque_le FROM jeton_revoque LIMIT 1) IS NOT NULL, 'date de révocation notée';
END $$;

-- Rejeu du script : les lignes sont gardées
\ir ../migration/186_jetons_revoques.sql
SELECT (SELECT count(*) FROM jeton_revoque) = 1 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le rejeu ne doit pas toucher aux lignes'; END $$;
\endif

-- Retour arrière : table supprimée ; rejouable ; puis aller
\ir ../migration/retour/186_jetons_revoques_retour.sql
\ir ../migration/retour/186_jetons_revoques_retour.sql
SELECT to_regclass('public.jeton_revoque') IS NULL AND NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'jeton_revoque') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour supprime la table'; END $$;
\endif
\ir ../migration/186_jetons_revoques.sql
SELECT to_regclass('public.jeton_revoque') IS NOT NULL AND (SELECT count(*) FROM jeton_revoque) = 0 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour : table vide recréée'; END $$;
\endif

\echo 'Tests 186 : OK (transaction annulée)'
ROLLBACK;
