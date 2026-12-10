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

-- =====================================================================
-- 003 — Ordonnances en morceaux, relais du central, vue du dossier, recours (Tracodex Qarib, lot Q2, 2026-12-04)
--
-- Base PROPRE au service patient (jamais passée sur une base d'officine ni sur la base centrale). Le numéro 002 reste réservé au lot Z
-- (promotions de parapharmacie) : ce script porte le numéro libre suivant.
--   * officine_adherente : officines qui reçoivent des ordonnances (annuaire poussé par le central) avec leur clé publique Qarib.
--   * ordonnance, ordonnance_choix, ordonnance_morceau : l'enveloppe chiffrée de chaque officine choisie, reçue en morceaux ; le service
--     ne la déchiffre JAMAIS (il n'a aucune clé). Les morceaux sont effacés dès que le central a accusé la relève, au plus tard 7 jours
--     après la réception (efface_avant), et tout de suite sur ordre d'effacement ou annulation.
--   * dossier_vue : copie d'affichage de l'état du dossier, tenue par le central (maître de l'état).
--   * relais_sortant : file des éléments que le central relève (nouvelle ordonnance, annulation, réponse à une proposition, recours...).
--   * relais_numero, relais_evenement : numéros croissants (rejeu refusé) et idempotence des événements reçus du central.
--   * recours : recours du patient après une suspension ou une clôture (un seul par décision).
-- Idempotent (rejouable). Aucune donnée n'est modifiée ni supprimée. Retour arrière (DESTRUCTIF) :
-- database/migration/qarib/retour/003_ordonnances_relais_retour.sql (à passer AVANT le retour du 001).
-- =====================================================================
SET client_encoding = 'UTF8';

-- ---------------------------------------------------------------------
-- officine_adherente : annuaire des officines adhérentes à « Ordonnance et réservation » (charte signée), lu par la PWA
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS officine_adherente (
    id              text        PRIMARY KEY CHECK (id ~ '^[A-Za-z0-9_-]{1,64}$'),
    nom             text        NOT NULL CHECK (char_length(nom) BETWEEN 1 AND 120),
    adresse         text        NOT NULL CHECK (char_length(adresse) BETWEEN 1 AND 200),
    commune_id      integer     NOT NULL,
    commune_nom     text        NOT NULL CHECK (char_length(commune_nom) BETWEEN 1 AND 80),
    commune_nom_ar  text        CHECK (commune_nom_ar IS NULL OR char_length(commune_nom_ar) BETWEEN 1 AND 80),
    wilaya_code     text        NOT NULL CHECK (wilaya_code ~ '^[0-9]{2}$'),
    wilaya_nom      text        NOT NULL CHECK (char_length(wilaya_nom) BETWEEN 1 AND 60),
    wilaya_nom_ar   text        CHECK (wilaya_nom_ar IS NULL OR char_length(wilaya_nom_ar) BETWEEN 1 AND 60),
    cle_publique    text        NOT NULL CHECK (cle_publique ~ '^[A-Za-z0-9_-]{87}$'),
    cle_id          text        NOT NULL CHECK (cle_id ~ '^[0-9a-f]{16}$'),
    actif           boolean     NOT NULL DEFAULT true,
    maj_le          timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE officine_adherente IS 'Officines adhérentes (poussées par le central). cle_publique : point P-256 non compressé en base64url ; cle_id : 16 premiers hexadécimaux du SHA-256 de ce point.';
CREATE INDEX IF NOT EXISTS officine_adherente_commune_idx ON officine_adherente (commune_id) WHERE actif;

-- ---------------------------------------------------------------------
-- ordonnance : envoi d'une photo (1 à 3 enveloppes, une par officine choisie, par ordre de choix)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS ordonnance (
    id                    uuid        PRIMARY KEY,
    compte_id             uuid        NOT NULL REFERENCES compte (id) ON DELETE CASCADE,
    statut                text        NOT NULL DEFAULT 'en_envoi' CHECK (statut IN ('en_envoi', 'complete', 'relevee', 'effacee')),
    nb_pages              smallint    CHECK (nb_pages IS NULL OR nb_pages BETWEEN 1 AND 4),
    version_ordonnance    text        NOT NULL CHECK (char_length(version_ordonnance) BETWEEN 1 AND 40),
    version_avertissement text        NOT NULL CHECK (char_length(version_avertissement) BETWEEN 1 AND 40),
    renvoi_de             uuid        REFERENCES ordonnance (id) ON DELETE SET NULL,
    renvoi_rang           smallint    NOT NULL DEFAULT 0 CHECK (renvoi_rang BETWEEN 0 AND 2),
    cree_le               timestamptz NOT NULL,
    complete_le           timestamptz,
    releve_le             timestamptz,
    efface_le             timestamptz,
    efface_avant          timestamptz NOT NULL
);
COMMENT ON TABLE ordonnance IS 'Envois de photos. Aucune image ici : seulement l''état de l''envoi. Les enveloppes chiffrées sont dans ordonnance_morceau, effacées à l''accusé du central (7 jours au plus).';
CREATE INDEX IF NOT EXISTS ordonnance_compte_idx ON ordonnance (compte_id, cree_le DESC);
CREATE INDEX IF NOT EXISTS ordonnance_efface_avant_idx ON ordonnance (efface_avant) WHERE statut IN ('en_envoi', 'complete');
-- Un seul renvoi par ordonnance refusée comme illisible
CREATE UNIQUE INDEX IF NOT EXISTS ordonnance_renvoi_uk ON ordonnance (renvoi_de) WHERE renvoi_de IS NOT NULL;

CREATE TABLE IF NOT EXISTS ordonnance_choix (
    ordonnance_id uuid     NOT NULL REFERENCES ordonnance (id) ON DELETE CASCADE,
    ordre         smallint NOT NULL CHECK (ordre BETWEEN 1 AND 3),
    officine_id   text     NOT NULL CHECK (officine_id ~ '^[A-Za-z0-9_-]{1,64}$'),
    taille        integer  NOT NULL CHECK (taille BETWEEN 119 AND 40000000),
    morceaux      smallint NOT NULL CHECK (morceaux BETWEEN 1 AND 400),
    empreinte     bytea    CHECK (empreinte IS NULL OR octet_length(empreinte) = 32),
    PRIMARY KEY (ordonnance_id, ordre),
    UNIQUE (ordonnance_id, officine_id)
);

CREATE TABLE IF NOT EXISTS ordonnance_morceau (
    ordonnance_id uuid        NOT NULL,
    ordre         smallint    NOT NULL,
    n             smallint    NOT NULL CHECK (n BETWEEN 0 AND 399),
    contenu       bytea       NOT NULL CHECK (octet_length(contenu) BETWEEN 1 AND 4194304),
    recu_le       timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (ordonnance_id, ordre, n),
    FOREIGN KEY (ordonnance_id, ordre) REFERENCES ordonnance_choix (ordonnance_id, ordre) ON DELETE CASCADE
);
COMMENT ON TABLE ordonnance_morceau IS 'Morceaux d''enveloppes CHIFFRÉES (jamais lisibles ici). Effacés à l''accusé du central, à l''annulation, sur ordre d''effacement et au plus tard 7 jours après la réception.';

-- ---------------------------------------------------------------------
-- dossier_vue : copie d'affichage de l'état du dossier (le central est maître ; version croissante, une mise à jour plus ancienne est ignorée)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS dossier_vue (
    ordonnance_id             uuid        PRIMARY KEY REFERENCES ordonnance (id) ON DELETE CASCADE,
    etat                      text        NOT NULL CHECK (char_length(etat) BETWEEN 1 AND 40),
    choix_courant             smallint    CHECK (choix_courant IS NULL OR choix_courant BETWEEN 1 AND 3),
    motif                     text        CHECK (motif IS NULL OR motif IN ('illisible', 'psychotrope_sensible', 'expiree', 'incomplete', 'falsification')),
    version                   bigint      NOT NULL DEFAULT 0,
    contenu                   jsonb       NOT NULL DEFAULT '{}'::jsonb,
    proposition_repondue_le   timestamptz,
    ajouts                    text[]      NOT NULL DEFAULT '{}',
    mis_a_jour_le             timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE dossier_vue IS 'Vue du dossier pour la PWA (états, réservations, codes, mentions). Copie du central ; effacée avec l''ordonnance.';

-- ---------------------------------------------------------------------
-- relais_sortant : ce que le central relève (relève toutes les 2 s) ; un élément reste jusqu'à son accusé
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS relais_sortant (
    id             bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    type           text        NOT NULL CHECK (type IN ('ordonnance', 'annulation', 'reponse_proposition', 'ajout_officine', 'recours', 'compte_supprime')),
    ordonnance_id  uuid        REFERENCES ordonnance (id) ON DELETE CASCADE,
    contenu        jsonb       NOT NULL,
    cree_le        timestamptz NOT NULL DEFAULT now(),
    remis_le       timestamptz
);
CREATE INDEX IF NOT EXISTS relais_sortant_ordonnance_idx ON relais_sortant (ordonnance_id) WHERE ordonnance_id IS NOT NULL;

-- ---------------------------------------------------------------------
-- relais_numero : dernier numéro accepté par canal (rejeu refusé) avec l'empreinte du contenu et la réponse (idempotence ; en texte, pas en jsonb,
-- pour rendre au central EXACTEMENT les mêmes octets : jsonb réordonne les propriétés)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS relais_numero (
    canal       text        PRIMARY KEY CHECK (canal IN ('releve', 'evenements')),
    dernier     bigint      NOT NULL CHECK (dernier >= 0),
    empreinte   text        NOT NULL,
    reponse     text,
    maj_le      timestamptz NOT NULL DEFAULT now()
);

-- ---------------------------------------------------------------------
-- relais_evenement : événements du central déjà traités (un événement renvoyé sous un autre numéro n'est pas rejoué)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS relais_evenement (
    id         uuid        PRIMARY KEY,
    statut     text        NOT NULL CHECK (statut IN ('ok', 'refuse')),
    code       text        CHECK (code IS NULL OR char_length(code) <= 60),
    traite_le  timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS relais_evenement_traite_idx ON relais_evenement (traite_le);

-- ---------------------------------------------------------------------
-- recours : recours après une suspension ou une clôture (un seul par décision ; l'éditeur répond en 7 jours)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS recours (
    id            uuid        PRIMARY KEY,
    compte_id     uuid        NOT NULL REFERENCES compte (id) ON DELETE CASCADE,
    decision      text        NOT NULL CHECK (decision IN ('suspension', 'cloture')),
    decision_le   timestamptz NOT NULL,
    texte         text        CHECK (texte IS NULL OR char_length(texte) <= 500),
    etat          text        NOT NULL DEFAULT 'ouvert' CHECK (etat IN ('ouvert', 'accepte', 'refuse')),
    reponse       text        CHECK (reponse IS NULL OR char_length(reponse) <= 1000),
    cree_le       timestamptz NOT NULL,
    repondu_le    timestamptz,
    UNIQUE (compte_id, decision, decision_le)
);
CREATE INDEX IF NOT EXISTS recours_compte_idx ON recours (compte_id, cree_le DESC);

-- ---------------------------------------------------------------------
-- Droits : aucun accès public ; le rôle applicatif ne fait que lire et écrire des lignes
-- ---------------------------------------------------------------------
REVOKE ALL ON officine_adherente, ordonnance, ordonnance_choix, ordonnance_morceau, dossier_vue, relais_sortant, relais_numero, relais_evenement, recours FROM PUBLIC;
GRANT SELECT, INSERT, UPDATE, DELETE ON officine_adherente, ordonnance, ordonnance_choix, ordonnance_morceau, dossier_vue, relais_sortant, relais_numero, relais_evenement, recours TO qarib_patient_app;

-- =====================================================================
-- 004 — Réservations non retirées (Tracodex Qarib, ticket de préparation, 2026-12-05)
--
-- Base PROPRE au service patient (jamais passée sur une base d'officine ni sur la base centrale). Le numéro 002 reste réservé au lot Z (promotions).
--   * suspension_reservation : suspension des RÉSERVATIONS d'un patient (5 réservations non retirées en 30 jours : valeurs réglées au serveur central, qui décide
--     et prévient le service). Gardée sous l'empreinte HMAC du numéro (comme les blocages) : effacer son compte et en rouvrir un ne la lève pas. Le compte reste
--     ouvert ; seules les nouvelles ordonnances pour réservation sont refusées jusqu'à la fin de la suspension.
--   * message_patient : trois types de plus : non_retiree (réservation annulée : vous n'êtes pas venu la retirer), rappel_non_retiree (rappel à l'ordre) et
--     reservations_suspendues (réservations suspendues jusqu'à une date).
--   * dossier_vue : motif « non_retiree » de plus (dossier annulé ou échu parce que la réservation n'a pas été retirée ; jamais un motif de refus).
--   Le compteur lui-même est tenu au central (pseudonyme et date seulement) : rien à compter ici.
-- Idempotent (rejouable). Aucune donnée n'est modifiée ni supprimée. Retour arrière :
-- database/migration/qarib/retour/004_reservations_non_retirees_retour.sql. Prérequis : 001 et 003.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.message_patient') IS NULL OR to_regclass('public.dossier_vue') IS NULL THEN
        RAISE EXCEPTION 'Scripts 001 et 003 exigés avant 004. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- suspension_reservation : par empreinte du numéro, avec date de fin (jamais le numéro lui-même)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS suspension_reservation (
    id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    telephone_hmac  bytea       NOT NULL CHECK (octet_length(telephone_hmac) = 32),
    debut_le        timestamptz NOT NULL,
    fin_le          timestamptz NOT NULL,
    CHECK (fin_le > debut_le)
);
COMMENT ON TABLE suspension_reservation IS 'Suspension des réservations après trop de réservations non retirées (décision du central) : empreinte du numéro et dates seulement ; effacée à sa fin par l''entretien.';
CREATE INDEX IF NOT EXISTS suspension_reservation_hmac_idx ON suspension_reservation (telephone_hmac, fin_le);

-- ---------------------------------------------------------------------
-- message_patient : types supplémentaires
-- ---------------------------------------------------------------------
ALTER TABLE message_patient DROP CONSTRAINT IF EXISTS message_patient_type_check;
ALTER TABLE message_patient ADD CONSTRAINT message_patient_type_check CHECK (type IN
    ('refus', 'rappel', 'dernier_avertissement', 'cloture', 'suspension', 'retablissement', 'inactivite', 'non_retiree', 'rappel_non_retiree', 'reservations_suspendues'));

-- ---------------------------------------------------------------------
-- dossier_vue : motif de fin « non_retiree » en plus (réservation annulée par le pharmacien ou échue sans retrait)
-- ---------------------------------------------------------------------
ALTER TABLE dossier_vue DROP CONSTRAINT IF EXISTS dossier_vue_motif_check;
ALTER TABLE dossier_vue ADD CONSTRAINT dossier_vue_motif_check CHECK (motif IS NULL OR motif IN
    ('illisible', 'psychotrope_sensible', 'expiree', 'incomplete', 'falsification', 'non_retiree'));

-- ---------------------------------------------------------------------
-- Droits : aucun accès public ; le rôle applicatif ne fait que lire et écrire des lignes
-- ---------------------------------------------------------------------
REVOKE ALL ON suspension_reservation FROM PUBLIC;
GRANT SELECT, INSERT, UPDATE, DELETE ON suspension_reservation TO qarib_patient_app;

-- =====================================================================
-- 005 — Limites d'envoi réglées par l'éditeur (Tracodex Qarib, « go A B » du titulaire, 2026-12-05, lot B4)
--
-- Base PROPRE au service patient (jamais passée sur une base d'officine ni sur la base centrale). Le numéro 002 reste réservé au lot Z (promotions).
--   * reglage_limites (une ligne, id = 1) : ordonnances en cours au plus par patient (1 à 20) et envois au plus sur 24 heures glissantes (1 à 50),
--     reçus du serveur central par le relais (script central 098). Sans ligne, le service applique les limites de son fichier de configuration.
--     Appliquées aux NOUVEAUX envois seulement : aucune ordonnance déjà envoyée n'est refusée après coup.
-- Idempotent (rejouable). Aucune donnée n'est modifiée ni supprimée. Retour arrière :
-- database/migration/qarib/retour/005_limites_envoi_retour.sql. Prérequis : 001.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'qarib_patient_app') THEN
        RAISE EXCEPTION 'Script 001 exigé avant 005. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS reglage_limites (
    id                       smallint    PRIMARY KEY CHECK (id = 1),
    ordonnances_actives_max  smallint    NOT NULL CHECK (ordonnances_actives_max BETWEEN 1 AND 20),
    ordonnances_jour_max     smallint    NOT NULL CHECK (ordonnances_jour_max BETWEEN 1 AND 50),
    recu_le                  timestamptz NOT NULL
);
COMMENT ON TABLE reglage_limites IS 'Limites d''envoi réglées par l''éditeur au serveur central (script central 098), reçues par le relais ; sans ligne : limites du fichier de configuration';

REVOKE ALL ON reglage_limites FROM PUBLIC;
GRANT SELECT, INSERT, UPDATE ON reglage_limites TO qarib_patient_app;
-- =====================================================================
-- 006 — Interrupteur de l'éditeur reçu du central (Tracodex Qarib, « go fermeture qarib » du titulaire, 2026-12-08)
--
-- Base PROPRE au service patient (jamais passée sur une base d'officine ni sur la base centrale).
--   * reglage_interrupteur (une ligne, id = 1) : envois des patients ouverts ou non, reçu du serveur central par le relais (interrupteur
--     « ordonnance et réservation » de l'éditeur, scripts central 091 et 092). Fermé : le service refuse les NOUVEAUX comptes et les
--     NOUVEAUX envois d'ordonnance (503 « envois_suspendus ») ; le suivi, l'annulation, les recours et la suppression du compte restent
--     permis. Sans ligne (aucun état encore reçu) : envois ouverts, comme avant ce script ; le central remet l'état à chaque changement et
--     au battement de l'annuaire.
-- Idempotent (rejouable). Aucune donnée n'est modifiée ni supprimée. Retour arrière :
-- database/migration/qarib/retour/006_interrupteur_envois_retour.sql. Prérequis : 001.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'qarib_patient_app') THEN
        RAISE EXCEPTION 'Script 001 exigé avant 006. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS reglage_interrupteur (
    id              smallint    PRIMARY KEY CHECK (id = 1),
    envois_ouverts  boolean     NOT NULL,
    recu_le         timestamptz NOT NULL
);
COMMENT ON TABLE reglage_interrupteur IS 'Interrupteur « ordonnance et réservation » de l''éditeur, reçu du central par le relais ; fermé : nouveaux comptes et nouveaux envois refusés ; sans ligne : ouverts';

REVOKE ALL ON reglage_interrupteur FROM PUBLIC;
GRANT SELECT, INSERT, UPDATE ON reglage_interrupteur TO qarib_patient_app;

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
