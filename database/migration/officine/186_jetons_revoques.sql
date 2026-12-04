-- =====================================================================
-- 186 -- Jetons révoqués à la déconnexion : stockés en base, durables et partagés entre les deux serveurs
--   Décision du titulaire du 2026-11-29. Avant : l'API gardait en mémoire les jetons révoqués par POST /api/auth/deconnexion : liste perdue
--   au redémarrage et inconnue de l'autre serveur. Maintenant : jeton_revoque (identifiant du jeton « jti », fin de validité du jeton) ;
--   l'API la lit (avec un cache mémoire court) et la purge des jetons expirés à chaque révocation.
--   Réplication entre les deux serveurs : la copie du 2e serveur est une réplication PostgreSQL EN CONTINU de TOUTE la base du PC serveur
--   (docs/procedure-deux-serveurs.md) : la table y est recopiée comme toutes les autres, sans réglage. Table ordinaire (jamais UNLOGGED :
--   une table non journalisée n'est pas répliquée). Le 2e serveur, en veille, la lit en lecture seule ; l'écriture se fait sur le serveur
--   en écriture (principal, ou 2e serveur promu).
--   Aucune donnée personnelle : seulement l'identifiant aléatoire du jeton et sa fin de validité.
--   Retour arrière : database/migration/officine/retour/186_jetons_revoques_retour.sql (les révocations en cours sont perdues : les jetons
--   concernés redeviennent valables jusqu'à leur expiration, comme avant le script).
-- Idempotent et rejouable sur une base plus récente.
-- A exécuter après 187 (ou 185 : aucune dépendance autre que la numérotation).
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

CREATE TABLE IF NOT EXISTS jeton_revoque (
    jti        text        NOT NULL,
    expire_le  timestamptz NOT NULL,
    revoque_le timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT jeton_revoque_pkey PRIMARY KEY (jti),
    CONSTRAINT ck_jeton_revoque_jti CHECK (jti ~ '^[A-Za-z0-9_-]{8,64}$')
);
CREATE INDEX IF NOT EXISTS ix_jeton_revoque_expire ON jeton_revoque (expire_le);
COMMENT ON TABLE jeton_revoque IS 'Jetons de connexion révoqués par la déconnexion (script 186) : refusés jusqu''à leur fin de validité, puis purgés ; répliquée avec toute la base vers le 2e serveur.';
COMMENT ON COLUMN jeton_revoque.jti IS 'Identifiant aléatoire du jeton (revendication jti) ; jamais le jeton lui-même.';
COMMENT ON COLUMN jeton_revoque.expire_le IS 'Fin de validité du jeton : au-delà, la ligne ne sert plus et est purgée.';

-- Même forme que le script 172 (lue par le générateur du miroir du central) : jamais envoyée au central
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('jeton_revoque', 'jamais', '{jti}', '{}', '{}', false, 'Jetons révoqués à la déconnexion, script 186')
ON CONFLICT (nom_table) DO NOTHING;
