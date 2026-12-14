-- =====================================================================
-- 251 -- Chiffrement des sauvegardes (« go chiffrement sauvegardes » du titulaire, 2026-12-12 ; SEULEMENT les sauvegardes).
--   * cle_sauvegarde : CLÉ PUBLIQUE de restauration créée par le titulaire (RSA-3072, SubjectPublicKeyInfo DER) et son empreinte
--     SHA-256 ; le serveur ne garde JAMAIS la clé privée (elle n'existe que dans le fichier de clé du titulaire, chiffrée par son mot
--     de passe et par son code de secours). Une seule clé en service (retiree_le NULL) ; une nouvelle clé retire l'ancienne (gardée :
--     les anciennes sauvegardes restent lisibles avec l'ancien fichier de clé). Ni suppression ni vidage ; seules les dates de la copie
--     au central, de la confirmation des copies et du retrait se posent, une fois.
--   * essai_restauration : chaque essai de restauration (qui, quand, fichier, chiffré ou non, secret utilisé, résultat) ; ajout seul.
--     Rappel TRIMESTRIEL au titulaire si aucun essai réussi depuis 90 jours (application).
--   * parametre_sauvegarde : dates de la dernière alerte « sauvegardes non chiffrées » et « essai de restauration en retard ».
--   Tables locales, jamais envoyées au central (sync_table « jamais »). Aucune donnée existante modifiée : tant que le titulaire n'a pas
--   créé sa clé, les sauvegardes continuent NON chiffrées (alerte visible). Retour : retour/251_chiffrement_sauvegardes_retour.sql
--   (refusé dès qu'une clé a été créée ou qu'un essai a été noté). Idempotent. A exécuter après 250.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.parametre_registre_legal') IS NULL OR to_regclass('public.parametre_sauvegarde') IS NULL THEN
        RAISE EXCEPTION 'Passer 250_registre_psychotropes_conformite_decret_19_379.sql avant 251. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE parametre_sauvegarde ADD COLUMN IF NOT EXISTS derniere_alerte_non_chiffree timestamptz NULL;
ALTER TABLE parametre_sauvegarde ADD COLUMN IF NOT EXISTS derniere_alerte_essai_restauration timestamptz NULL;
COMMENT ON COLUMN parametre_sauvegarde.derniere_alerte_non_chiffree IS 'Script 251 : dernière alerte « sauvegardes non chiffrées » (clé de restauration pas encore créée), une par semaine au plus';
COMMENT ON COLUMN parametre_sauvegarde.derniere_alerte_essai_restauration IS 'Script 251 : dernière alerte « essai de restauration en retard » (aucun essai réussi depuis 90 jours), une par semaine au plus';

CREATE TABLE IF NOT EXISTS cle_sauvegarde (
    id                   bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    empreinte            text        NOT NULL CONSTRAINT uq_cle_sauvegarde_empreinte UNIQUE CONSTRAINT ck_cle_sauvegarde_empreinte CHECK (empreinte ~ '^[0-9a-f]{64}$'),
    cle_publique         bytea       NOT NULL CONSTRAINT ck_cle_sauvegarde_cle CHECK (octet_length(cle_publique) BETWEEN 256 AND 2048),
    algorithme           text        NOT NULL DEFAULT 'rsa3072-oaep-sha256+aes256gcm',
    creee_le             timestamptz NOT NULL DEFAULT now(),
    creee_par            bigint      NOT NULL REFERENCES utilisateur (id),
    copie_centrale_le    timestamptz NULL,
    copies_confirmees_le timestamptz NULL,
    retiree_le           timestamptz NULL,
    retiree_par          bigint      NULL REFERENCES utilisateur (id)
);
COMMENT ON TABLE cle_sauvegarde IS 'Script 251 : clé PUBLIQUE de restauration des sauvegardes (la clé privée reste au titulaire, jamais sur le serveur) ; une seule en service ; ni suppression ni vidage';
CREATE UNIQUE INDEX IF NOT EXISTS ux_cle_sauvegarde_en_service ON cle_sauvegarde ((true)) WHERE retiree_le IS NULL;
CREATE INDEX IF NOT EXISTS ix_cle_sauvegarde_creee_par ON cle_sauvegarde (creee_par);
CREATE INDEX IF NOT EXISTS ix_cle_sauvegarde_retiree_par ON cle_sauvegarde (retiree_par);

-- Seules les dates de la copie au central, de la confirmation des copies et du retrait se posent, une fois (jamais remises à vide)
CREATE OR REPLACE FUNCTION cle_sauvegarde_protegee() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP = 'UPDATE'
       AND NEW.id = OLD.id AND NEW.empreinte = OLD.empreinte AND NEW.cle_publique = OLD.cle_publique AND NEW.algorithme = OLD.algorithme
       AND NEW.creee_le = OLD.creee_le AND NEW.creee_par = OLD.creee_par
       AND (OLD.copie_centrale_le IS NULL OR NEW.copie_centrale_le IS NOT DISTINCT FROM OLD.copie_centrale_le)
       AND (OLD.copies_confirmees_le IS NULL OR NEW.copies_confirmees_le IS NOT DISTINCT FROM OLD.copies_confirmees_le)
       AND (OLD.retiree_le IS NULL OR (NEW.retiree_le IS NOT DISTINCT FROM OLD.retiree_le AND NEW.retiree_par IS NOT DISTINCT FROM OLD.retiree_par)) THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'Clé de restauration des sauvegardes : ni suppression ni modification (seules les dates de copie, de confirmation et de retrait se posent, une fois)';
END $$;
DROP TRIGGER IF EXISTS trg_cle_sauvegarde_protegee ON cle_sauvegarde;
CREATE TRIGGER trg_cle_sauvegarde_protegee BEFORE UPDATE OR DELETE ON cle_sauvegarde FOR EACH ROW EXECUTE FUNCTION cle_sauvegarde_protegee();
DROP TRIGGER IF EXISTS trg_cle_sauvegarde_non_vidable ON cle_sauvegarde;
CREATE TRIGGER trg_cle_sauvegarde_non_vidable BEFORE TRUNCATE ON cle_sauvegarde FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();

CREATE TABLE IF NOT EXISTS essai_restauration (
    id             bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    fait_le        timestamptz NOT NULL DEFAULT now(),
    fait_par       bigint      NOT NULL REFERENCES utilisateur (id),
    emplacement    text        NOT NULL CONSTRAINT ck_essai_restauration_emplacement CHECK (emplacement IN ('disque', 'secours')),
    fichier        text        NOT NULL CONSTRAINT ck_essai_restauration_fichier CHECK (char_length(fichier) BETWEEN 1 AND 260),
    chiffree       boolean     NOT NULL,
    empreinte_cle  text        NULL CONSTRAINT ck_essai_restauration_empreinte CHECK (empreinte_cle IS NULL OR empreinte_cle ~ '^[0-9a-f]{64}$'),
    secret_utilise text        NULL CONSTRAINT ck_essai_restauration_secret CHECK (secret_utilise IS NULL OR secret_utilise IN ('mot_de_passe', 'code_secours')),
    reussi         boolean     NOT NULL,
    message        text        NOT NULL CONSTRAINT ck_essai_restauration_message CHECK (char_length(message) BETWEEN 1 AND 2000)
);
COMMENT ON TABLE essai_restauration IS 'Script 251 : essais de restauration des sauvegardes (qui, quand, fichier, chiffré, secret utilisé, résultat) ; rappel trimestriel ; ajout seul';
CREATE INDEX IF NOT EXISTS ix_essai_restauration_fait_le ON essai_restauration (fait_le DESC);
CREATE INDEX IF NOT EXISTS ix_essai_restauration_fait_par ON essai_restauration (fait_par);
DROP TRIGGER IF EXISTS trg_essai_restauration_ajout_seul ON essai_restauration;
CREATE TRIGGER trg_essai_restauration_ajout_seul BEFORE UPDATE OR DELETE ON essai_restauration FOR EACH ROW EXECUTE FUNCTION ajout_seul_refuser();
DROP TRIGGER IF EXISTS trg_essai_restauration_non_vidable ON essai_restauration;
CREATE TRIGGER trg_essai_restauration_non_vidable BEFORE TRUNCATE ON essai_restauration FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();

INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('cle_sauvegarde', 'jamais', '{id}', '{}', '{}', false, 'Clé publique de restauration des sauvegardes (locale), script 251'),
    ('essai_restauration', 'jamais', '{id}', '{}', '{}', false, 'Essais de restauration des sauvegardes (locaux), script 251')
ON CONFLICT (nom_table) DO NOTHING;
