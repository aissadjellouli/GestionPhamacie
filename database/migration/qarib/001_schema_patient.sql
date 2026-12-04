-- =====================================================================
-- 001 — Base du service patient « qarib_patient » (Tracodex Qarib, plan ordonnance et réservation, lot Q1, 2026-12-04)
--
-- Base PROPRE au service patient (3e machine, exposée) : jamais passée sur une base d'officine ni sur la base centrale.
--   * Comptes : le téléphone n'est stocké que CHIFFRÉ (AES-256-GCM, clé hors base) et sous forme d'empreinte HMAC-SHA-256 unique (clé hors
--     base) ; le central ne connaît qu'un pseudonyme.
--   * Sessions, codes d'activation : seules des empreintes SHA-256 de jetons aléatoires sont gardées, jamais le jeton.
--   * Blocages de numéros (signalement 2 ans, clôture 1 an) : par empreinte HMAC, avec date de fin.
--   * Consentements (compte, ordonnance, avertissement « psychotrope » avec sa version), refus comptés (date + motif seulement),
--     messages au patient.
--   * Rôle applicatif qarib_patient_app : créé SANS connexion (mot de passe et LOGIN posés à l'installation, jamais ici), NON
--     propriétaire, aucun droit de définition (pas de CREATE, ni DROP, ni ALTER) : seulement SELECT, INSERT, UPDATE, DELETE.
--
-- Idempotent (rejouable). Aucune donnée n'est modifiée ni supprimée. Retour arrière (DESTRUCTIF) :
-- database/migration/qarib/retour/001_schema_patient_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'qarib_patient_app') THEN
        CREATE ROLE qarib_patient_app NOLOGIN NOINHERIT;
    END IF;
END $$;

-- ---------------------------------------------------------------------
-- compte : identité du patient (prénom et téléphone chiffré)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS compte (
    id                    uuid        PRIMARY KEY,
    pseudonyme            text        NOT NULL UNIQUE CHECK (pseudonyme ~ '^[0-9a-f]{32}$'),
    telephone_chiffre     bytea       NOT NULL CHECK (octet_length(telephone_chiffre) BETWEEN 30 AND 200),
    telephone_hmac        bytea       NOT NULL UNIQUE CHECK (octet_length(telephone_hmac) = 32),
    prenom                text        NOT NULL CHECK (char_length(btrim(prenom)) BETWEEN 1 AND 40),
    langue                text        NOT NULL DEFAULT 'fr' CHECK (langue IN ('fr', 'ar', 'en')),
    etat                  text        NOT NULL DEFAULT 'a_activer' CHECK (etat IN ('a_activer', 'actif', 'suspendu', 'clos', 'supprime')),
    cree_le               timestamptz NOT NULL DEFAULT now(),
    active_le             timestamptz,
    suspendu_le           timestamptz,
    clos_le               timestamptz,
    derniere_activite_le  timestamptz NOT NULL DEFAULT now(),
    inactivite_avertie_le timestamptz
);
COMMENT ON TABLE compte IS 'Comptes patients. Téléphone chiffré (clé hors base) + empreinte HMAC ; jamais en clair. État « supprime » réservé : une suppression efface la ligne.';
CREATE INDEX IF NOT EXISTS compte_etat_cree_idx ON compte (etat, cree_le);
CREATE INDEX IF NOT EXISTS compte_activite_idx ON compte (derniere_activite_le);

-- ---------------------------------------------------------------------
-- blocage_numero : numéro bloqué (par empreinte) jusqu'à une date
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS blocage_numero (
    id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    telephone_hmac  bytea       NOT NULL CHECK (octet_length(telephone_hmac) = 32),
    motif           text        NOT NULL CHECK (motif IN ('signalement', 'cloture')),
    debut_le        timestamptz NOT NULL DEFAULT now(),
    fin_le          timestamptz NOT NULL,
    levee_le        timestamptz,
    CHECK (fin_le > debut_le)
);
COMMENT ON TABLE blocage_numero IS 'Numéros bloqués (signalement : 2 ans ; clôture : 1 an), par empreinte HMAC. Actif : levee_le NULL et fin_le dans le futur.';
CREATE INDEX IF NOT EXISTS blocage_numero_hmac_idx ON blocage_numero (telephone_hmac, fin_le);

-- ---------------------------------------------------------------------
-- appareil : un seul appareil actif par compte (nouveau téléphone : repasser au comptoir)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS appareil (
    id          uuid        PRIMARY KEY,
    compte_id   uuid        NOT NULL REFERENCES compte (id) ON DELETE CASCADE,
    cree_le     timestamptz NOT NULL DEFAULT now(),
    revoque_le  timestamptz
);
CREATE UNIQUE INDEX IF NOT EXISTS appareil_actif_uk ON appareil (compte_id) WHERE revoque_le IS NULL;

-- ---------------------------------------------------------------------
-- session : cookie de session ; seule l'empreinte SHA-256 du jeton est gardée
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS session (
    id          uuid        PRIMARY KEY,
    jeton_hash  bytea       NOT NULL UNIQUE CHECK (octet_length(jeton_hash) = 32),
    compte_id   uuid        NOT NULL REFERENCES compte (id) ON DELETE CASCADE,
    appareil_id uuid        NOT NULL REFERENCES appareil (id) ON DELETE CASCADE,
    cree_le     timestamptz NOT NULL DEFAULT now(),
    vu_le       timestamptz NOT NULL DEFAULT now(),
    expire_le   timestamptz NOT NULL,
    revoque_le  timestamptz
);
CREATE INDEX IF NOT EXISTS session_compte_idx ON session (compte_id);
CREATE INDEX IF NOT EXISTS session_expire_idx ON session (expire_le);

-- ---------------------------------------------------------------------
-- consentement : un consentement donné par type (le retrait garde la ligne, avec sa date)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS consentement (
    id         uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    compte_id  uuid        NOT NULL REFERENCES compte (id) ON DELETE CASCADE,
    type       text        NOT NULL CHECK (type IN ('compte', 'ordonnance', 'avertissement_psychotrope')),
    version    text        NOT NULL CHECK (char_length(version) BETWEEN 1 AND 40),
    donne_le   timestamptz NOT NULL DEFAULT now(),
    retire_le  timestamptz
);
CREATE UNIQUE INDEX IF NOT EXISTS consentement_actif_uk ON consentement (compte_id, type) WHERE retire_le IS NULL;

-- ---------------------------------------------------------------------
-- activation : code d'activation au comptoir (QR) ; seule l'empreinte du code est gardée
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS activation (
    id           uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    compte_id    uuid        NOT NULL REFERENCES compte (id) ON DELETE CASCADE,
    code_hash    bytea       NOT NULL UNIQUE CHECK (octet_length(code_hash) = 32),
    cree_le      timestamptz NOT NULL DEFAULT now(),
    expire_le    timestamptz NOT NULL,
    utilisee_le  timestamptz,
    officine_ref text        CHECK (officine_ref IS NULL OR char_length(officine_ref) BETWEEN 1 AND 64)
);
CREATE INDEX IF NOT EXISTS activation_compte_idx ON activation (compte_id);

-- ---------------------------------------------------------------------
-- refus_compte : refus comptés (date + motif seulement), par empreinte du numéro pour survivre à une suppression de compte
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS refus_compte (
    id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    telephone_hmac  bytea       NOT NULL CHECK (octet_length(telephone_hmac) = 32),
    motif           text        NOT NULL CHECK (motif IN ('psychotrope_sensible', 'expiree', 'incomplete', 'falsification')),
    survenu_le      timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE refus_compte IS 'Refus comptés (« illisible » n''est jamais compté). Aucune donnée de santé : date et motif seulement. Effacée à la fin de la clôture.';
CREATE INDEX IF NOT EXISTS refus_compte_hmac_idx ON refus_compte (telephone_hmac, survenu_le);

-- ---------------------------------------------------------------------
-- message_patient : rappels, avertissements, refus, suspension, clôture (texte rendu à la lecture, dans la langue du compte)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS message_patient (
    id         uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    compte_id  uuid        NOT NULL REFERENCES compte (id) ON DELETE CASCADE,
    type       text        NOT NULL CHECK (type IN ('refus', 'rappel', 'dernier_avertissement', 'cloture', 'suspension', 'retablissement', 'inactivite')),
    motif      text        CHECK (motif IS NULL OR motif IN ('illisible', 'psychotrope_sensible', 'expiree', 'incomplete', 'falsification', 'signalement')),
    restant    integer     CHECK (restant IS NULL OR restant BETWEEN 0 AND 100),
    fin_le     timestamptz,
    cree_le    timestamptz NOT NULL DEFAULT now(),
    lu_le      timestamptz
);
CREATE INDEX IF NOT EXISTS message_patient_compte_idx ON message_patient (compte_id, cree_le DESC);

-- ---------------------------------------------------------------------
-- Droits : aucun accès public ; le rôle applicatif ne fait que lire et écrire des lignes
-- ---------------------------------------------------------------------
REVOKE ALL ON compte, blocage_numero, appareil, session, consentement, activation, refus_compte, message_patient FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO qarib_patient_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON compte, blocage_numero, appareil, session, consentement, activation, refus_compte, message_patient TO qarib_patient_app;
-- Le propriétaire des objets peut prendre le rôle applicatif (essais en transaction annulée)
DO $$ BEGIN
    EXECUTE format('GRANT qarib_patient_app TO %I WITH SET TRUE', current_user);
EXCEPTION WHEN others THEN
    RAISE NOTICE 'Droit SET sur qarib_patient_app non accordé à % : %', current_user, SQLERRM;
END $$;
