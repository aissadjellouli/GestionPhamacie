-- =====================================================================
-- 206 -- Factures signées de CHIFA-Officine lues dans une copie de STOCK.mdb (lot B Chifa, « go » du titulaire du 2026-12-01)
--   * chifa_officine_lecture : chaque lecture d'une copie de STOCK.mdb (qui, quand, nom du fichier, taille, date de la copie, empreinte
--     SHA-256, nombres lus). La copie est ouverte en lecture seule par l'API (fournisseur ACE.OLEDB.16.0, Mode=Read) : rien n'est jamais
--     écrit dans la base de CHIFA-Officine.
--   * chifa_officine_facture : en-tête des factures signées (n° de facture à 8 chiffres, dates de facture et des soins, bordereau et son
--     état E/O, caisse, montants de la CNAS : ordonnance, part assuré, part organisme, majoration, FAE, total dû par la caisse) ; une
--     facture relue identique ne change pas, une facture changée (bordereau clos, état) est mise à jour ; jamais supprimée.
--     « Exclure du traitement » : exclue_le, exclue_par, motif de la liste « chifa_exclusion » (« Autre » avec un texte), réversible.
--   * chifa_officine_ligne : lignes de chaque facture (code CNAS, prix, quantité, durée de traitement, montant, parts), numérotées à la
--     lecture (une facture peut porter deux fois un même produit à des prix différents).
--   * « CHIFA non traitées » : facture sans vente validée chez nous portant le même n° (vente.chifa_facture) et non exclue (calculé à la
--     lecture de la liste, aucune colonne).
--   Synchronisation : les trois tables restent dans l'officine (sync_table « jamais »).
--   Aucune donnée existante modifiée. Retour arrière : database/migration/officine/retour/206_chifa_officine_factures_signees_lues_retour.sql.
-- Idempotent et rejouable sur une base plus récente. A exécuter après 205_cnas_algerie_absents_factures_a_valider.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

-- ---- 1. Lectures d'une copie de STOCK.mdb ----------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS chifa_officine_lecture (
    id          bigint      GENERATED ALWAYS AS IDENTITY,
    lu_le       timestamptz NOT NULL DEFAULT now(),
    lu_par      bigint      NOT NULL,
    fichier     text        NOT NULL,
    octets      bigint      NOT NULL,
    copie_du    timestamptz NOT NULL,
    sha256      text        NOT NULL,
    factures    integer     NOT NULL DEFAULT 0,
    lignes      integer     NOT NULL DEFAULT 0,
    nouvelles   integer     NOT NULL DEFAULT 0,
    modifiees   integer     NOT NULL DEFAULT 0,
    ignorees    integer     NOT NULL DEFAULT 0,
    CONSTRAINT chifa_officine_lecture_pkey PRIMARY KEY (id),
    CONSTRAINT ck_chifa_officine_lecture_fichier CHECK (char_length(btrim(fichier)) BETWEEN 1 AND 260),
    CONSTRAINT ck_chifa_officine_lecture_sha256 CHECK (sha256 ~ '^[0-9a-f]{64}$'),
    CONSTRAINT ck_chifa_officine_lecture_nombres CHECK (octets >= 0 AND factures >= 0 AND lignes >= 0 AND nouvelles >= 0 AND modifiees >= 0
                                                        AND ignorees >= 0),
    CONSTRAINT fk_chifa_officine_lecture_lu_par FOREIGN KEY (lu_par) REFERENCES utilisateur (id)
);
CREATE INDEX IF NOT EXISTS ix_chifa_officine_lecture_lu_par ON chifa_officine_lecture (lu_par);
COMMENT ON TABLE chifa_officine_lecture IS 'Lectures d''une copie de STOCK.mdb de CHIFA-Officine, en lecture seule (script 206) : qui, quand, fichier, empreinte, nombres lus';
COMMENT ON COLUMN chifa_officine_lecture.copie_du IS 'Date de dernière modification de la copie lue (heure de la copie faite dans l''officine)';
COMMENT ON COLUMN chifa_officine_lecture.ignorees IS 'Factures de la copie non reprises (n° qui n''a pas 8 chiffres, date de facture absente)';

-- ---- 2. Factures signées ---------------------------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS chifa_officine_facture (
    num_facture          text          NOT NULL,
    date_facture         date          NOT NULL,
    date_soins           date,
    num_bordereau        text,
    bordereau_etat       text,
    caisse               text,
    montant_ordonnance   numeric(12,2) NOT NULL DEFAULT 0,
    part_assure          numeric(12,2) NOT NULL DEFAULT 0,
    part_organisme       numeric(12,2) NOT NULL DEFAULT 0,
    majoration_type      text,
    majoration_montant   numeric(12,2) NOT NULL DEFAULT 0,
    fae                  numeric(12,2) NOT NULL DEFAULT 0,
    total_organisme      numeric(12,2) NOT NULL DEFAULT 0,
    empreinte            text          NOT NULL,
    premiere_lecture_id  bigint        NOT NULL,
    derniere_lecture_id  bigint        NOT NULL,
    modifiee_lecture_id  bigint,
    exclue_le            timestamptz,
    exclue_par           bigint,
    exclusion_motif_code text,
    exclusion_texte      text,
    CONSTRAINT chifa_officine_facture_pkey PRIMARY KEY (num_facture),
    CONSTRAINT ck_chifa_officine_facture_numero CHECK (num_facture ~ '^[0-9]{8}$'),
    CONSTRAINT ck_chifa_officine_facture_empreinte CHECK (empreinte ~ '^[0-9a-f]{64}$'),
    CONSTRAINT ck_chifa_officine_facture_exclusion CHECK ((exclue_le IS NULL AND exclue_par IS NULL AND exclusion_motif_code IS NULL AND exclusion_texte IS NULL)
                                                         OR (exclue_le IS NOT NULL AND exclue_par IS NOT NULL AND exclusion_motif_code IS NOT NULL)),
    CONSTRAINT ck_chifa_officine_facture_exclusion_texte CHECK (exclusion_texte IS NULL OR char_length(btrim(exclusion_texte)) BETWEEN 1 AND 200),
    CONSTRAINT fk_chifa_officine_facture_premiere FOREIGN KEY (premiere_lecture_id) REFERENCES chifa_officine_lecture (id),
    CONSTRAINT fk_chifa_officine_facture_derniere FOREIGN KEY (derniere_lecture_id) REFERENCES chifa_officine_lecture (id),
    CONSTRAINT fk_chifa_officine_facture_modifiee FOREIGN KEY (modifiee_lecture_id) REFERENCES chifa_officine_lecture (id),
    CONSTRAINT fk_chifa_officine_facture_exclue_par FOREIGN KEY (exclue_par) REFERENCES utilisateur (id)
);
CREATE INDEX IF NOT EXISTS ix_chifa_officine_facture_date ON chifa_officine_facture (date_facture DESC, num_facture);
CREATE INDEX IF NOT EXISTS ix_chifa_officine_facture_premiere ON chifa_officine_facture (premiere_lecture_id);
CREATE INDEX IF NOT EXISTS ix_chifa_officine_facture_derniere ON chifa_officine_facture (derniere_lecture_id);
CREATE INDEX IF NOT EXISTS ix_chifa_officine_facture_modifiee ON chifa_officine_facture (modifiee_lecture_id) WHERE modifiee_lecture_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_chifa_officine_facture_exclue_par ON chifa_officine_facture (exclue_par) WHERE exclue_par IS NOT NULL;
COMMENT ON TABLE chifa_officine_facture IS 'Factures signées de CHIFA-Officine lues dans une copie de STOCK.mdb (script 206) ; non traitée = aucune vente validée de même n° (vente.chifa_facture) et non exclue';
COMMENT ON COLUMN chifa_officine_facture.bordereau_etat IS 'État du bordereau dans STOCK.mdb (E ou O, sens à confirmer), null tant que le bordereau n''est pas clos';
COMMENT ON COLUMN chifa_officine_facture.total_organisme IS 'Dû par la caisse selon CHIFA-Officine : part organisme + majoration + FAE (total_mont_ps)';
COMMENT ON COLUMN chifa_officine_facture.empreinte IS 'SHA-256 du contenu lu (en-tête et lignes) : une facture relue identique ne change pas';
COMMENT ON COLUMN chifa_officine_facture.derniere_lecture_id IS 'Dernière lecture où la facture figurait dans la copie (absente d''une lecture plus récente : signalée, jamais supprimée)';
COMMENT ON COLUMN chifa_officine_facture.exclue_le IS '« Exclure du traitement » (motif de la liste chifa_exclusion, réversible, journalisé) : la facture sort des « CHIFA non traitées »';

-- ---- 3. Lignes des factures ------------------------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS chifa_officine_ligne (
    num_facture     text          NOT NULL,
    rang            integer       NOT NULL,
    code_cnas       text          NOT NULL,
    prix            numeric(12,2) NOT NULL DEFAULT 0,
    quantite        integer       NOT NULL DEFAULT 0,
    duree_jours     integer,
    montant         numeric(12,2) NOT NULL DEFAULT 0,
    part_assure     numeric(12,2) NOT NULL DEFAULT 0,
    part_organisme  numeric(12,2) NOT NULL DEFAULT 0,
    CONSTRAINT chifa_officine_ligne_pkey PRIMARY KEY (num_facture, rang),
    CONSTRAINT ck_chifa_officine_ligne_rang CHECK (rang >= 1),
    CONSTRAINT ck_chifa_officine_ligne_code CHECK (code_cnas ~ '^[0-9]{1,10}$'),
    CONSTRAINT ck_chifa_officine_ligne_quantite CHECK (quantite >= 0),
    CONSTRAINT fk_chifa_officine_ligne_facture FOREIGN KEY (num_facture) REFERENCES chifa_officine_facture (num_facture)
);
CREATE INDEX IF NOT EXISTS ix_chifa_officine_ligne_code ON chifa_officine_ligne (code_cnas);
COMMENT ON TABLE chifa_officine_ligne IS 'Lignes des factures signées de CHIFA-Officine (script 206) : code CNAS, prix, quantité, durée de traitement, parts ; rang donné à la lecture';

-- ---- 4. Synchronisation : propre à l'officine ------------------------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('chifa_officine_lecture', 'jamais', '{}', '{}', false, 'Lectures d''une copie de STOCK.mdb de CHIFA-Officine, script 206'),
    ('chifa_officine_facture', 'jamais', '{}', '{}', false, 'Factures signées de CHIFA-Officine lues dans l''officine, script 206'),
    ('chifa_officine_ligne', 'jamais', '{}', '{}', false, 'Lignes des factures signées de CHIFA-Officine, script 206')
ON CONFLICT (nom_table) DO NOTHING;
UPDATE sync_table SET cle_colonnes = '{num_facture}' WHERE nom_table = 'chifa_officine_facture' AND cle_colonnes IS DISTINCT FROM '{num_facture}';
UPDATE sync_table SET cle_colonnes = '{num_facture,rang}' WHERE nom_table = 'chifa_officine_ligne' AND cle_colonnes IS DISTINCT FROM '{num_facture,rang}';
