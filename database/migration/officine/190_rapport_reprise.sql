-- =====================================================================
-- 190 -- Rapport de reprise des données de l'ancien logiciel (demande du titulaire, « go rapport de reprise »)
--   Produit à la fin de chaque reprise (chargée ou abandonnée) : ancien logiciel (nom, version), date et compte qui l'a lancée, fichiers
--   lus avec leur empreinte SHA-256, par catégorie les lignes lues, importées, rejetées et fusionnées (les rejetées avec leur n° de ligne
--   et leur raison), totaux de contrôle (valeur du stock, dettes) et avertissements. Aucun nom de patient : des comptes, des numéros de
--   ligne et des identifiants techniques seulement.
--   * import.session_fichier, import.session_lecture, import.ligne_rejetee : relevé de la lecture, écrit pendant l'extraction (brouillon,
--     dans le schéma import comme les tables de transit) ;
--   * rapport_reprise : le rapport lui-même, journal chaîné en ajout seul (brique d'intégrité du script 111 : ni modification, ni
--     suppression, ni vidage ; empreinte de chaque ligne, scellée par l'application avec les autres journaux). Un rapport par reprise.
--   Les reprises faites avant ce script n'ont pas de relevé de lecture : leur rapport (généré à la demande) le dit dans ses avertissements.
--   Retour arrière : database/migration/officine/retour/190_rapport_reprise_retour.sql (retire le relevé de lecture ; garde le journal chaîné des rapports,
--   dont le registre ne se supprime pas : aucune perte de données).
-- Idempotent et rejouable sur une base plus récente.
-- A exécuter après 190 (ou après 185 si les scripts 186 à 190 ne sont pas encore livrés).
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

-- ---- 1. Relevé de la lecture (brouillon de l'extraction) -------------------------------------------------------------
CREATE TABLE IF NOT EXISTS import.session_fichier (
    id            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    session_id    bigint NOT NULL REFERENCES import.session (id),
    cible         text   NOT NULL,
    table_source  text   NOT NULL,
    nom_fichier   text,
    octets        bigint,
    sha256        text,
    CONSTRAINT ck_session_fichier_sha256 CHECK (sha256 IS NULL OR sha256 ~ '^[0-9a-f]{64}$'),
    CONSTRAINT uq_session_fichier UNIQUE (session_id, cible)
);
COMMENT ON TABLE import.session_fichier IS 'Fichiers lus pendant l''extraction d''une reprise : nom (sans dossier), taille et empreinte SHA-256 (script 190) ; vide de fichier pour une base ODBC sans fichier';

CREATE TABLE IF NOT EXISTS import.session_lecture (
    session_id  bigint NOT NULL REFERENCES import.session (id),
    cible       text   NOT NULL,
    lues        int    NOT NULL CHECK (lues >= 0),
    importees   int    NOT NULL CHECK (importees >= 0),
    rejetees    int    NOT NULL CHECK (rejetees >= 0),
    PRIMARY KEY (session_id, cible)
);
COMMENT ON TABLE import.session_lecture IS 'Par catégorie, lignes lues, retenues (importées dans la zone de transit) et rejetées à la lecture (script 190)';

CREATE TABLE IF NOT EXISTS import.ligne_rejetee (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    session_id  bigint NOT NULL REFERENCES import.session (id),
    cible       text   NOT NULL,
    ligne       int,
    raison      text   NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_ligne_rejetee_session ON import.ligne_rejetee (session_id, cible, ligne);
COMMENT ON TABLE import.ligne_rejetee IS 'Lignes refusées à la lecture : n° de la ligne de données (la première sous l''en-tête est la 1) et raison ; jamais la valeur de la ligne (script 190)';

-- ---- 2. Rapport de reprise (journal chaîné, ajout seul) ----------------------------------------------------------------
CREATE TABLE IF NOT EXISTS rapport_reprise (
    id             bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    session_id     bigint      NOT NULL REFERENCES import.session (id),
    issue          text        NOT NULL,
    logiciel       text        NOT NULL,
    lance_par      text,
    debut          timestamptz NOT NULL,
    termine_le     timestamptz NOT NULL,
    termine_par    text,
    lues           int         NOT NULL DEFAULT 0,
    importees      int         NOT NULL DEFAULT 0,
    rejetees       int         NOT NULL DEFAULT 0,
    fusionnees     int         NOT NULL DEFAULT 0,
    avertissements int         NOT NULL DEFAULT 0,
    contenu        text        NOT NULL,
    rejets_total   int         NOT NULL DEFAULT 0,
    rejets_csv     text,
    cree_le        timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_rapport_reprise_issue CHECK (issue IN ('charge', 'annule')),
    CONSTRAINT ck_rapport_reprise_nombres CHECK (lues >= 0 AND importees >= 0 AND rejetees >= 0 AND fusionnees >= 0 AND avertissements >= 0 AND rejets_total >= 0)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_rapport_reprise_session ON rapport_reprise (session_id);
COMMENT ON TABLE rapport_reprise IS 'Rapport de reprise des données (script 190), journal chaîné en ajout seul : contenu = rapport complet en JSON, rejets_csv = toutes les lignes rejetées (n° de ligne et raison)';
COMMENT ON COLUMN rapport_reprise.contenu IS 'Rapport en JSON (fichiers, catégories, totaux de contrôle, avertissements, premières lignes rejetées) ; aucun nom de patient';

SELECT integrite_activer('rapport_reprise', 'Rapports de reprise des données', ARRAY[
    'id', 'session_id', 'issue', 'logiciel', 'lance_par', 'debut', 'termine_le', 'termine_par',
    'lues', 'importees', 'rejetees', 'fusionnees', 'avertissements', 'contenu', 'rejets_total', 'rejets_csv', 'cree_le']);

-- ---- 3. Synchronisation : rapport local, jamais envoyé au serveur central -----------------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('rapport_reprise', 'jamais', '{}', '{}', false, 'Rapport de reprise des données : propre à la machine qui a fait la reprise, script 190')
ON CONFLICT (nom_table) DO NOTHING;
