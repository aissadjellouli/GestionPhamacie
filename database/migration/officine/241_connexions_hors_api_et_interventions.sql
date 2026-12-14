-- =====================================================================
-- 241 -- Lot « export » (décisions du titulaire du 2026-12-13 ; docs/securite-et-droits.md, docs/mise-en-production.md)
--   * connexion_base_externe : chaque session PostgreSQL ouverte sur la base par autre chose que l'API (outil tiers, psql, pg_dump,
--     logiciel d'administration…), relevée par l'API (sondage de pg_stat_activity) ; alerte urgente au titulaire, vue notée par lui.
--   * intervention_technique : compte Windows « intervention » temporaire ouvert pour un réparateur ou un tiers (commande de l'outil
--     lancée en administrateur), sa fermeture et le rapport remis au titulaire.
--   Deux journaux : jamais effacés ni vidés (déclencheurs) ; seules les colonnes de suivi se renseignent, une seule fois.
--   Tables locales, jamais envoyées au central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/241_connexions_hors_api_et_interventions_retour.sql. Idempotent. A exécuter après 240.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.offre_essai') IS NULL OR to_regclass('public.sync_table') IS NULL OR to_regclass('public.utilisateur') IS NULL THEN
        RAISE EXCEPTION 'Passer 240_offre_debut_essai.sql avant 241. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Interventions d'un tiers sur le PC serveur ----
CREATE TABLE IF NOT EXISTS intervention_technique (
    id                  bigserial   PRIMARY KEY,
    ouverte_le          timestamptz NOT NULL DEFAULT now(),
    fin_prevue_le       timestamptz NOT NULL,
    fermee_le           timestamptz NULL,
    compte_windows      text        NOT NULL,
    intervenant         text        NOT NULL,
    societe             text        NULL,
    motif               text        NOT NULL,
    ouverte_par         text        NOT NULL,
    reference_centrale  bigint      NULL,
    rapport             text        NULL,
    rapport_envoye_le   timestamptz NULL,
    CONSTRAINT ck_intervention_technique_fin CHECK (fin_prevue_le > ouverte_le),
    CONSTRAINT ck_intervention_technique_fermeture CHECK (fermee_le IS NULL OR fermee_le >= ouverte_le),
    CONSTRAINT ck_intervention_technique_textes CHECK (btrim(compte_windows) <> '' AND btrim(intervenant) <> '' AND btrim(motif) <> ''
                                                       AND btrim(ouverte_par) <> '')
);
COMMENT ON TABLE intervention_technique IS 'Script 241 : compte Windows « intervention » temporaire ouvert pour un tiers (réparateur), fermeture et rapport remis au titulaire ; jamais effacé';
COMMENT ON COLUMN intervention_technique.ouverte_par IS 'Compte Windows (administrateur) qui a ouvert le compte d''intervention';
COMMENT ON COLUMN intervention_technique.reference_centrale IS 'N° de l''intervention du serveur central (script central 106), facultatif';
CREATE INDEX IF NOT EXISTS ix_intervention_technique_ouverte ON intervention_technique (ouverte_le DESC);

-- ---- 2. Connexions à la base qui ne viennent pas de l'API ----
CREATE TABLE IF NOT EXISTS connexion_base_externe (
    id               bigserial   PRIMARY KEY,
    detectee_le      timestamptz NOT NULL DEFAULT now(),
    pid              integer     NOT NULL,
    debut_session    timestamptz NOT NULL,
    compte           text        NULL,
    application      text        NULL,
    adresse          inet        NULL,
    outil_tracodex   boolean     NOT NULL DEFAULT false,
    intervention_id  bigint      NULL REFERENCES intervention_technique (id),
    alerte_envoyee   boolean     NOT NULL DEFAULT false,
    vue_le           timestamptz NULL,
    vue_par          bigint      NULL REFERENCES utilisateur (id),
    CONSTRAINT uq_connexion_base_externe_session UNIQUE (pid, debut_session),
    CONSTRAINT ck_connexion_base_externe_vue CHECK ((vue_le IS NULL) = (vue_par IS NULL))
);
COMMENT ON TABLE connexion_base_externe IS 'Script 241 : session PostgreSQL ouverte sur la base par autre chose que l''API, relevée par l''API ; alerte au titulaire ; jamais effacée';
COMMENT ON COLUMN connexion_base_externe.compte IS 'Rôle PostgreSQL de la session (pg_stat_activity.usename)';
COMMENT ON COLUMN connexion_base_externe.adresse IS 'Adresse du client ; PostgreSQL ne la montre au compte de l''API que pour ses propres sessions';
COMMENT ON COLUMN connexion_base_externe.outil_tracodex IS 'Session annoncée par un outil Tracodex (nom d''application) : journalisée sans alerte urgente';
CREATE INDEX IF NOT EXISTS ix_connexion_base_externe_detectee ON connexion_base_externe (detectee_le DESC);
-- Sonde (toutes les 5 s) : lignes à alerter et non vues lues par index partiel, la table gardant aussi les sessions des outils Tracodex
CREATE INDEX IF NOT EXISTS ix_connexion_base_externe_a_alerter ON connexion_base_externe (id) WHERE NOT alerte_envoyee AND NOT outil_tracodex;
CREATE INDEX IF NOT EXISTS ix_connexion_base_externe_non_vue ON connexion_base_externe (id) WHERE vue_le IS NULL AND NOT outil_tracodex;

-- ---- 3. Journaux : jamais effacés ni vidés ; colonnes de suivi renseignées une seule fois ----
CREATE OR REPLACE FUNCTION journal_securite_refuser_effacement() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    RAISE EXCEPTION '% : journal de sécurité, ni effacé ni vidé (script 241)', TG_TABLE_NAME;
END $$;

CREATE OR REPLACE FUNCTION intervention_technique_controler_modification() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF (NEW.id, NEW.ouverte_le, NEW.fin_prevue_le, NEW.compte_windows, NEW.intervenant, NEW.societe, NEW.motif, NEW.ouverte_par,
        NEW.reference_centrale)
       IS DISTINCT FROM (OLD.id, OLD.ouverte_le, OLD.fin_prevue_le, OLD.compte_windows, OLD.intervenant, OLD.societe, OLD.motif,
        OLD.ouverte_par, OLD.reference_centrale)
       OR (OLD.fermee_le IS NOT NULL AND NEW.fermee_le IS DISTINCT FROM OLD.fermee_le)
       OR (OLD.rapport IS NOT NULL AND NEW.rapport IS DISTINCT FROM OLD.rapport)
       OR (OLD.rapport_envoye_le IS NOT NULL AND NEW.rapport_envoye_le IS DISTINCT FROM OLD.rapport_envoye_le) THEN
        RAISE EXCEPTION 'intervention_technique : seules la fermeture, le rapport et son envoi se renseignent, une seule fois (script 241)';
    END IF;
    RETURN NEW;
END $$;

CREATE OR REPLACE FUNCTION connexion_base_externe_controler_modification() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF (NEW.id, NEW.detectee_le, NEW.pid, NEW.debut_session, NEW.compte, NEW.application, NEW.adresse, NEW.outil_tracodex, NEW.intervention_id)
       IS DISTINCT FROM (OLD.id, OLD.detectee_le, OLD.pid, OLD.debut_session, OLD.compte, OLD.application, OLD.adresse, OLD.outil_tracodex,
        OLD.intervention_id)
       OR (OLD.alerte_envoyee AND NOT NEW.alerte_envoyee)
       OR (OLD.vue_le IS NOT NULL AND (NEW.vue_le, NEW.vue_par) IS DISTINCT FROM (OLD.vue_le, OLD.vue_par)) THEN
        RAISE EXCEPTION 'connexion_base_externe : seuls l''envoi de l''alerte et la vue du titulaire se renseignent, une seule fois (script 241)';
    END IF;
    RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS trg_intervention_technique_modification ON intervention_technique;
CREATE TRIGGER trg_intervention_technique_modification BEFORE UPDATE ON intervention_technique
    FOR EACH ROW EXECUTE FUNCTION intervention_technique_controler_modification();
DROP TRIGGER IF EXISTS trg_intervention_technique_effacement ON intervention_technique;
CREATE TRIGGER trg_intervention_technique_effacement BEFORE DELETE ON intervention_technique
    FOR EACH ROW EXECUTE FUNCTION journal_securite_refuser_effacement();
DROP TRIGGER IF EXISTS trg_intervention_technique_vidage ON intervention_technique;
CREATE TRIGGER trg_intervention_technique_vidage BEFORE TRUNCATE ON intervention_technique
    FOR EACH STATEMENT EXECUTE FUNCTION journal_securite_refuser_effacement();

DROP TRIGGER IF EXISTS trg_connexion_base_externe_modification ON connexion_base_externe;
CREATE TRIGGER trg_connexion_base_externe_modification BEFORE UPDATE ON connexion_base_externe
    FOR EACH ROW EXECUTE FUNCTION connexion_base_externe_controler_modification();
DROP TRIGGER IF EXISTS trg_connexion_base_externe_effacement ON connexion_base_externe;
CREATE TRIGGER trg_connexion_base_externe_effacement BEFORE DELETE ON connexion_base_externe
    FOR EACH ROW EXECUTE FUNCTION journal_securite_refuser_effacement();
DROP TRIGGER IF EXISTS trg_connexion_base_externe_vidage ON connexion_base_externe;
CREATE TRIGGER trg_connexion_base_externe_vidage BEFORE TRUNCATE ON connexion_base_externe
    FOR EACH STATEMENT EXECUTE FUNCTION journal_securite_refuser_effacement();

-- ---- 4. Synchronisation : tables locales, jamais envoyées au central ----
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('intervention_technique', 'jamais', '{id}', '{}', '{}', false, 'Sécurité : compte Windows d''intervention d''un tiers et rapport, script 241'),
    ('connexion_base_externe', 'jamais', '{id}', '{}', '{}', false, 'Sécurité : connexions à la base hors API, script 241')
ON CONFLICT (nom_table) DO NOTHING;
