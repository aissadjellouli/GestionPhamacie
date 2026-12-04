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
