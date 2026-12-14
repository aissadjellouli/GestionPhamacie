-- =====================================================================
-- 008 — Consentements liés au TEXTE accepté (Tracodex Qarib conforme, décision du titulaire du 2026-12-13)
--
-- Base PROPRE au service patient (jamais passée sur une base d'officine ni sur la base centrale).
--   * texte_consentement (AJOUT SEUL) : texte exact montré au patient, par type, version et langue (fr, ar, en), avec son empreinte SHA-256
--     (hexadécimal) calculée par la base à l'enregistrement. Le service enregistre ses textes au démarrage et refuse de démarrer si un texte
--     déjà enregistré pour la même version a changé. Aucune mise à jour ni suppression (déclencheur + droits).
--   * consentement : colonnes langue et texte_empreinte. À chaque NOUVEAU consentement, la base relit l'empreinte du texte de ce type, de cette
--     version et de cette langue (comme l'acceptation des chartes du script central 135) ; un texte inconnu est refusé. Les consentements
--     antérieurs restent tels quels (langue et empreinte vides : aucune donnée inventée).
--   * reglage_interrupteur : commentaire à jour : sans ligne, les envois sont FERMÉS (Qarib fermé par défaut, 2026-12-13).
-- Idempotent (rejouable). Aucune donnée existante n'est modifiée ni supprimée. Retour arrière :
-- database/migration/qarib/retour/008_consentements_empreinte_texte_retour.sql. Prérequis : 001 et 006.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'qarib_patient_app') OR to_regclass('public.consentement') IS NULL
       OR to_regclass('public.reglage_interrupteur') IS NULL THEN
        RAISE EXCEPTION 'Scripts 001 et 006 exigés avant 008. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS texte_consentement (
    type          text        NOT NULL,
    version       text        NOT NULL CHECK (char_length(version) BETWEEN 1 AND 40),
    langue        text        NOT NULL,
    texte         text        NOT NULL CHECK (char_length(texte) BETWEEN 1 AND 4000),
    empreinte     text        NOT NULL CHECK (empreinte ~ '^[0-9a-f]{64}$'),
    enregistre_le timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (type, version, langue)
);
COMMENT ON TABLE texte_consentement IS 'Script 008 : texte exact de chaque consentement (type, version, langue) et son empreinte SHA-256 calculée par la base ; ajout seul';

-- Listes de valeurs posées une seule fois (garde : jamais de contrainte en double au rejeu)
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'texte_consentement_type_ck') THEN
        ALTER TABLE texte_consentement ADD CONSTRAINT texte_consentement_type_ck CHECK (type IN ('compte', 'ordonnance', 'avertissement_psychotrope'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'texte_consentement_langue_ck') THEN
        ALTER TABLE texte_consentement ADD CONSTRAINT texte_consentement_langue_ck CHECK (langue IN ('fr', 'ar', 'en'));
    END IF;
END $garde$;

-- Empreinte calculée par la base (jamais fournie par le service) ; un texte enregistré ne change plus jamais
CREATE OR REPLACE FUNCTION qarib_texte_consentement_garde() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP <> 'INSERT' THEN
        RAISE EXCEPTION 'Script 008 : un texte de consentement enregistré ne se modifie ni ne se supprime (nouvelle version à la place).';
    END IF;
    NEW.empreinte := encode(sha256(convert_to(NEW.texte, 'UTF8')), 'hex');
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION qarib_texte_consentement_garde() FROM PUBLIC;
CREATE OR REPLACE TRIGGER texte_consentement_garde_trg BEFORE INSERT OR UPDATE OR DELETE ON texte_consentement
    FOR EACH ROW EXECUTE FUNCTION qarib_texte_consentement_garde();

ALTER TABLE consentement ADD COLUMN IF NOT EXISTS langue text;
ALTER TABLE consentement ADD COLUMN IF NOT EXISTS texte_empreinte text;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'consentement_langue_ck') THEN
        ALTER TABLE consentement ADD CONSTRAINT consentement_langue_ck CHECK (langue IS NULL OR langue IN ('fr', 'ar', 'en'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'consentement_texte_empreinte_ck') THEN
        ALTER TABLE consentement ADD CONSTRAINT consentement_texte_empreinte_ck CHECK (texte_empreinte IS NULL OR texte_empreinte ~ '^[0-9a-f]{64}$');
    END IF;
END $garde$;
COMMENT ON COLUMN consentement.texte_empreinte IS 'Script 008 : empreinte SHA-256 du texte accepté (texte_consentement), relue par la base ; vide pour les consentements antérieurs au 008';

-- Nouveau consentement : la langue est obligatoire et l'empreinte vient du texte enregistré (jamais du service) ; l'empreinte ne change plus ensuite
CREATE OR REPLACE FUNCTION qarib_consentement_empreinte() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP = 'UPDATE' THEN
        NEW.langue := OLD.langue;
        NEW.texte_empreinte := OLD.texte_empreinte;
        RETURN NEW;
    END IF;
    IF NEW.langue IS NULL THEN
        RAISE EXCEPTION 'Script 008 : la langue du texte accepté est obligatoire.' USING ERRCODE = 'check_violation';
    END IF;
    SELECT t.empreinte INTO NEW.texte_empreinte FROM texte_consentement t WHERE t.type = NEW.type AND t.version = NEW.version AND t.langue = NEW.langue;
    IF NEW.texte_empreinte IS NULL THEN
        RAISE EXCEPTION 'Script 008 : texte de consentement inconnu (type, version, langue).' USING ERRCODE = 'foreign_key_violation';
    END IF;
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION qarib_consentement_empreinte() FROM PUBLIC;
CREATE OR REPLACE TRIGGER consentement_empreinte_trg BEFORE INSERT OR UPDATE ON consentement
    FOR EACH ROW EXECUTE FUNCTION qarib_consentement_empreinte();

COMMENT ON TABLE reglage_interrupteur IS 'Interrupteur « ordonnance et réservation » de l''éditeur, reçu du central par le relais ; fermé : nouveaux comptes et nouveaux envois refusés ; sans ligne : FERMÉS (script 008, Qarib fermé par défaut)';

REVOKE ALL ON texte_consentement FROM PUBLIC;
REVOKE UPDATE, DELETE, TRUNCATE ON texte_consentement FROM qarib_patient_app;
GRANT SELECT, INSERT ON texte_consentement TO qarib_patient_app;
