-- =====================================================================
-- 230 -- Inventaire à plusieurs employés et répartition des rayons (lot 5 « inventaire au téléphone », décisions du titulaire du
--   2026-12-11, « go lot 5 »)
--   * parametre_inventaire_equipe : deux réglages du titulaire (une ligne) :
--       comptage    : « plusieurs » (défaut) : plusieurs employés peuvent compter le même produit, chacun saisit ce qu'il a compté
--                     lui-même, le total d'une ligne est la somme des comptes ; « un_seul » : un seul employé par produit, le premier
--                     qui l'ouvre le garde jusqu'à la fin (les collègues voient qui le compte et passent au suivant).
--       repartition : « conseilles » (défaut) : chaque employé voit d'abord ses rayons et peut aider sur un autre après un avertissement
--                     (noté au journal) ; « imposes » : chacun ne compte que les rayons qui lui sont attribués. Ne joue que pendant un
--                     inventaire complet (campagne en cours).
--     Table à part de parametre_inventaire (seuils, mutualisable par le serveur central) : ces deux réglages restent locaux, jamais
--     imposés par le central, et la garde des réglages mutualisés ne les bloque pas.
--   * ligne_inventaire_compte  : compte de chaque employé sur une ligne (lot) d'inventaire ; ligne_inventaire.compte reste le total
--                                (somme), seul lu par la clôture : rien ne change pour les écarts et les ajustements.
--   * inventaire_reservation   : produit tenu par un employé dans un inventaire en cours (mode « un_seul »), libérable par le titulaire.
--   * campagne_rayon_employe   : rayons d'un inventaire complet attribués à un employé (nature « attribue ») ou aidés par lui après
--                                l'avertissement (nature « aide »).
--   Reprise : les lignes déjà comptées des inventaires EN COURS reçoivent un compte au nom du dernier employé qui les a comptées
--   (compte_par), pour que la somme reste égale au compte actuel. Rien d'autre n'est modifié.
--   Tables locales, jamais envoyées au serveur central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/230_inventaire_plusieurs_employes_retour.sql (perd le détail par employé, les réservations, les rayons attribués
--   et les deux réglages ; le total de chaque ligne reste dans ligne_inventaire). Idempotent et rejouable sur une base plus récente.
--   A exécuter après 229.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.vente_instance') IS NULL OR to_regclass('public.ligne_inventaire') IS NULL
       OR to_regclass('public.campagne_inventaire') IS NULL OR to_regclass('public.sync_table') IS NULL THEN
        RAISE EXCEPTION 'Passer 229_vente_en_instance.sql avant 230. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Réglages du titulaire (une ligne)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS parametre_inventaire_equipe (
    id              integer     PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    comptage        text        NOT NULL DEFAULT 'plusieurs',
    repartition     text        NOT NULL DEFAULT 'conseilles',
    modifie_le      timestamptz,
    modifie_par     bigint      REFERENCES utilisateur (id)
);
COMMENT ON TABLE parametre_inventaire_equipe IS 'Inventaire à plusieurs employés (script 230) : comptage plusieurs / un_seul par produit, répartition des rayons conseilles / imposes (inventaire complet)';
CREATE INDEX IF NOT EXISTS idx_parametre_inventaire_equipe_modifie_par ON parametre_inventaire_equipe (modifie_par);

-- Listes de valeurs posées une seule fois (gardées : une version plus récente de la liste n'est jamais remplacée par celle-ci)
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_parametre_inventaire_equipe_comptage') THEN
        ALTER TABLE parametre_inventaire_equipe ADD CONSTRAINT ck_parametre_inventaire_equipe_comptage
            CHECK (comptage = ANY (ARRAY['plusieurs', 'un_seul']));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_parametre_inventaire_equipe_repartition') THEN
        ALTER TABLE parametre_inventaire_equipe ADD CONSTRAINT ck_parametre_inventaire_equipe_repartition
            CHECK (repartition = ANY (ARRAY['conseilles', 'imposes']));
    END IF;
END $garde$;

INSERT INTO parametre_inventaire_equipe (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

-- ---------------------------------------------------------------------
-- 2. Compte de chaque employé sur une ligne d'inventaire
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS ligne_inventaire_compte (
    ligne_id        bigint      NOT NULL REFERENCES ligne_inventaire (id) ON DELETE CASCADE,
    utilisateur_id  bigint      NOT NULL REFERENCES utilisateur (id),
    compte          integer     NOT NULL CHECK (compte BETWEEN 0 AND 100000),
    compte_le       timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (ligne_id, utilisateur_id)
);
COMMENT ON TABLE ligne_inventaire_compte IS 'Compte de chaque employé sur une ligne d''inventaire (script 230) ; ligne_inventaire.compte = somme des comptes';
CREATE INDEX IF NOT EXISTS idx_ligne_inventaire_compte_utilisateur ON ligne_inventaire_compte (utilisateur_id);

-- Reprise des lignes déjà comptées des inventaires en cours (une seule fois par ligne : jamais si la ligne a déjà un compte d'employé)
INSERT INTO ligne_inventaire_compte (ligne_id, utilisateur_id, compte, compte_le)
SELECT li.id, li.compte_par, li.compte, COALESCE(li.compte_le, now())
FROM ligne_inventaire li
JOIN inventaire i ON i.id = li.inventaire_id
WHERE i.statut = 'en_cours' AND li.compte IS NOT NULL AND li.compte_par IS NOT NULL AND li.compte <= 100000
  AND NOT EXISTS (SELECT 1 FROM ligne_inventaire_compte c WHERE c.ligne_id = li.id);

-- ---------------------------------------------------------------------
-- 3. Produit tenu par un employé (mode « un seul employé par produit »)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inventaire_reservation (
    inventaire_id   bigint      NOT NULL REFERENCES inventaire (id) ON DELETE CASCADE,
    produit_id      bigint      NOT NULL REFERENCES produit (id),
    utilisateur_id  bigint      NOT NULL REFERENCES utilisateur (id),
    reserve_le      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (inventaire_id, produit_id)
);
COMMENT ON TABLE inventaire_reservation IS 'Produit tenu par un employé pendant un inventaire en cours, mode « un seul employé par produit » (script 230)';
CREATE INDEX IF NOT EXISTS idx_inventaire_reservation_produit ON inventaire_reservation (produit_id);
CREATE INDEX IF NOT EXISTS idx_inventaire_reservation_utilisateur ON inventaire_reservation (utilisateur_id);

-- ---------------------------------------------------------------------
-- 4. Rayons d'un inventaire complet attribués aux employés (ou aidés après l'avertissement)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS campagne_rayon_employe (
    campagne_id     bigint      NOT NULL REFERENCES campagne_inventaire (id) ON DELETE CASCADE,
    rayon           text        NOT NULL CHECK (length(rayon) BETWEEN 1 AND 200),
    utilisateur_id  bigint      NOT NULL REFERENCES utilisateur (id),
    nature          text        NOT NULL,
    par             bigint      NOT NULL REFERENCES utilisateur (id),
    le              timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (campagne_id, rayon, utilisateur_id)
);
COMMENT ON TABLE campagne_rayon_employe IS 'Inventaire complet (script 230) : rayon attribué à un employé (attribue) ou aidé par lui après l''avertissement (aide)';
CREATE INDEX IF NOT EXISTS idx_campagne_rayon_employe_utilisateur ON campagne_rayon_employe (utilisateur_id);
CREATE INDEX IF NOT EXISTS idx_campagne_rayon_employe_par ON campagne_rayon_employe (par);

DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_campagne_rayon_employe_nature') THEN
        ALTER TABLE campagne_rayon_employe ADD CONSTRAINT ck_campagne_rayon_employe_nature
            CHECK (nature = ANY (ARRAY['attribue', 'aide']));
    END IF;
END $garde$;

-- ---------------------------------------------------------------------
-- 5. Synchronisation : tables locales, jamais envoyées au central
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('parametre_inventaire_equipe', 'jamais', '{id}', '{}', '{}', false, 'Inventaire à plusieurs employés : réglages du titulaire, script 230'),
    ('ligne_inventaire_compte', 'jamais', '{ligne_id,utilisateur_id}', '{}', '{}', false, 'Inventaire à plusieurs employés : compte de chaque employé (le total part avec ligne_inventaire), script 230'),
    ('inventaire_reservation', 'jamais', '{inventaire_id,produit_id}', '{}', '{}', false, 'Inventaire à plusieurs employés : produit tenu par un employé, script 230'),
    ('campagne_rayon_employe', 'jamais', '{campagne_id,rayon,utilisateur_id}', '{}', '{}', false, 'Inventaire complet : rayons attribués aux employés, script 230')
ON CONFLICT (nom_table) DO NOTHING;
