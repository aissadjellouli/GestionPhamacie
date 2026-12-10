-- =====================================================================
-- 007 — Lien sécurisé de première demande (version légère, étape 1, sous-lot 1f ; « go 1f » du titulaire, 2026-12-10)
--
-- Base PROPRE au service patient (jamais passée sur une base d'officine ni sur la base centrale).
--   * lien_demande : lien créé par l'éditeur au central, reçu par le relais (événement « lien_demande »). Seules des EMPREINTES sont gardées :
--     SHA-256 du jeton du lien (jamais le jeton), SHA-256 du code envoyé au courriel par le central (jamais le code). Usage unique, 7 jours,
--     5 essais de code puis blocage ; annulable par l'éditeur. Clé publique de l'éditeur pour chiffrer la pièce dans le navigateur.
--   * demande_depot, demande_morceau : la demande déposée (champs sans texte libre) et la photo de la pièce, CHIFFRÉE dans le navigateur
--     (enveloppe pour la clé de l'éditeur ; ce service ne la voit jamais en clair), en 16 morceaux au plus ; effacées à l'accusé du central.
--   * relais_sortant : colonne demande_id et types « demande_tracodex » (demande complète, à relever) et « lien_bloque ».
-- Idempotent (rejouable). Aucune donnée existante n'est modifiée. Retour arrière :
-- database/migration/qarib/retour/007_demandes_tracodex_retour.sql. Prérequis : 001 et 003.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'qarib_patient_app') OR to_regclass('public.relais_sortant') IS NULL THEN
        RAISE EXCEPTION 'Scripts 001 et 003 exigés avant 007. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS lien_demande (
    id                uuid        PRIMARY KEY,
    jeton_sha256      bytea       NOT NULL UNIQUE CHECK (octet_length(jeton_sha256) = 32),
    code_empreinte    text        NOT NULL CHECK (code_empreinte ~ '^[0-9a-f]{64}$'),
    indice            text        NOT NULL CHECK (char_length(indice) BETWEEN 1 AND 80),
    cle_id            text        NOT NULL CHECK (cle_id ~ '^[0-9a-f]{16}$'),
    cle_publique      text        NOT NULL CHECK (cle_publique ~ '^[A-Za-z0-9_-]{87}$'),
    expire_le         timestamptz NOT NULL,
    etat              text        NOT NULL DEFAULT 'actif' CHECK (etat IN ('actif', 'en_depot', 'utilise', 'annule', 'bloque')),
    essais            smallint    NOT NULL DEFAULT 0 CHECK (essais BETWEEN 0 AND 5),
    dernier_essai_le  timestamptz,
    recu_le           timestamptz NOT NULL DEFAULT now(),
    change_le         timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE lien_demande IS 'Script 007 : lien de première demande (version légère) reçu du central ; empreintes du jeton et du code seulement ; usage unique, 7 jours, 5 essais';

CREATE TABLE IF NOT EXISTS demande_depot (
    id                    uuid        PRIMARY KEY,
    lien_id               uuid        NOT NULL UNIQUE REFERENCES lien_demande (id) ON DELETE CASCADE,
    secret_sha256         bytea       NOT NULL CHECK (octet_length(secret_sha256) = 32),
    formule               text        NOT NULL CHECK (formule IN ('legere', 'complete')),
    champs                jsonb       NOT NULL CHECK (jsonb_typeof(champs) = 'object'),
    version_consentement  text        NOT NULL CHECK (version_consentement ~ '^[A-Za-z0-9._-]{1,20}$'),
    taille                integer     NOT NULL CHECK (taille BETWEEN 119 AND 5243004),
    morceaux              smallint    NOT NULL CHECK (morceaux BETWEEN 1 AND 16),
    empreinte             text        CHECK (empreinte IS NULL OR empreinte ~ '^[0-9a-f]{64}$'),
    statut                text        NOT NULL DEFAULT 'en_envoi' CHECK (statut IN ('en_envoi', 'complete')),
    cree_le               timestamptz NOT NULL DEFAULT now(),
    complete_le           timestamptz
);
COMMENT ON TABLE demande_depot IS 'Script 007 : première demande déposée par un lien (une par lien) ; effacée à l''accusé du central, à l''annulation du lien, ou par la purge';

CREATE TABLE IF NOT EXISTS demande_morceau (
    depot_id  uuid     NOT NULL REFERENCES demande_depot (id) ON DELETE CASCADE,
    n         smallint NOT NULL CHECK (n BETWEEN 0 AND 15),
    contenu   bytea    NOT NULL CHECK (octet_length(contenu) BETWEEN 1 AND 1048576),
    PRIMARY KEY (depot_id, n)
);
COMMENT ON TABLE demande_morceau IS 'Script 007 : morceaux de l''enveloppe CHIFFRÉE de la pièce (clé de l''éditeur ; jamais en clair ici)';

ALTER TABLE relais_sortant ADD COLUMN IF NOT EXISTS demande_id uuid REFERENCES demande_depot (id) ON DELETE CASCADE;
CREATE INDEX IF NOT EXISTS relais_sortant_demande_idx ON relais_sortant (demande_id) WHERE demande_id IS NOT NULL;
ALTER TABLE relais_sortant DROP CONSTRAINT IF EXISTS relais_sortant_type_check;
ALTER TABLE relais_sortant ADD CONSTRAINT relais_sortant_type_check
    CHECK (type IN ('ordonnance', 'annulation', 'reponse_proposition', 'ajout_officine', 'recours', 'compte_supprime', 'demande_tracodex', 'lien_bloque'));

REVOKE ALL ON lien_demande, demande_depot, demande_morceau FROM PUBLIC;
GRANT SELECT, INSERT, UPDATE, DELETE ON lien_demande, demande_depot, demande_morceau TO qarib_patient_app;
