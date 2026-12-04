-- =====================================================================
-- 203 -- Majoration Chifa calculée, FAE et nomenclature CNAS (« go recommandations » du titulaire, 2026-12-01, étude Chifa)
--   * nomenclature_cnas : liste des médicaments de la CNAS (code CNAS à 5 chiffres = code produit du QR des volets), correspondance avec
--     la nomenclature nationale (n° d'enregistrement et niveau), indicateurs « majorable 20 % (produit local) », « exclu de la majoration
--     10 % » et « à valider » (cochés par le titulaire : Administration › Nomenclature CNAS et majoration). La liste elle-même est posée
--     par le script 204. Indicateurs séparés de produit.fabrication_locale (fabriqué en Algérie) : 137 produits fabriqués en Algérie ne
--     sont pas majorés par la CNAS, le pays seul ne suffit pas.
--   * v_cnas_produit : code CNAS -> produit actif du catalogue, seulement quand la correspondance est sûre (DCI, marque et dosage ; un
--     seul code CNAS pour ce n° d'enregistrement et un seul produit actif) ; v_produit_code_cnas : code CNAS d'un produit (association
--     manuelle chifa_code_produit d'abord, sinon v_cnas_produit).
--   * parametre_caisse.chifa_fae : FAE par facture Chifa, 5 DA par défaut (0 à 1 000).
--   * vente.chifa_fae (FAE de la facture), vente.chifa_majoration_taux et chifa_majoration_par_ligne (règle de la majoration calculée,
--     null : saisie à la main) ; ligne_vente.chifa_dans_majoration (ligne comptée dans la base de la majoration).
--   * Types de majoration : « 20 % produit local » (local_20), « 10 % » (dix), « Aucune » (aucune), indispensables ; « Garde » gardée
--     mais désactivée une seule fois, à la première exécution (une réactivation par le titulaire n'est jamais annulée).
--   * v_vente_part_organisme (mêmes colonnes) : créance = part + majoration + FAE ; après un retour, majoration calculée rejouée sur les
--     boîtes restantes (majoration_chifa_restante), majoration saisie et FAE retirés quand plus aucune boîte remboursée ne reste.
--   * Arrondi au centime « au pair » (arrondi_centime_pair) : constaté sur les factures à 10 % tombant sur un demi-centime.
--   Aucune donnée existante modifiée hormis la désactivation de « Garde » (colonnes ajoutées avec leur valeur par défaut).
--   Retour arrière : database/migration/officine/retour/203_chifa_majoration_fae_nomenclature_cnas_retour.sql.
-- Idempotent et rejouable sur une base plus récente. A exécuter après 202_ailleurs_malgre_equivalent.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

-- ---- 1. Nomenclature CNAS -----------------------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS nomenclature_cnas (
    code                   text        NOT NULL,
    nom_commercial         text        NOT NULL,
    dosage                 text,
    conditionnement        text,
    unite                  text,
    code_forme             text,
    forme_courte           text,
    forme_longue           text,
    code_dci               text,
    nom_dci                text,
    num_enregistrement     text,
    niveau_correspondance  text        NOT NULL DEFAULT 'aucun',
    statut_deduit          text,
    majorable_20           boolean     NOT NULL DEFAULT false,
    exclu_majoration_10    boolean     NOT NULL DEFAULT false,
    a_valider              boolean     NOT NULL DEFAULT false,
    valide_par             bigint,
    valide_le              timestamptz,
    present_liste          boolean     NOT NULL DEFAULT true,
    importe_le             timestamptz NOT NULL DEFAULT now(),
    modifie_le             timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT nomenclature_cnas_pkey PRIMARY KEY (code),
    CONSTRAINT ck_nomenclature_cnas_code CHECK (code ~ '^[0-9]{1,10}$'),
    CONSTRAINT ck_nomenclature_cnas_niveau CHECK (niveau_correspondance IN ('dci_marque_dosage_cond', 'dci_marque_dosage', 'dci_marque', 'marque', 'dci', 'aucun')),
    CONSTRAINT ck_nomenclature_cnas_statut CHECK (statut_deduit IS NULL OR statut_deduit IN ('local', 'non_local', 'conflit')),
    CONSTRAINT ck_nomenclature_cnas_validation CHECK ((valide_le IS NULL) = (valide_par IS NULL)),
    CONSTRAINT fk_nomenclature_cnas_valide_par FOREIGN KEY (valide_par) REFERENCES utilisateur (id)
);
CREATE INDEX IF NOT EXISTS ix_nomenclature_cnas_num_enregistrement ON nomenclature_cnas (num_enregistrement) WHERE num_enregistrement IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_nomenclature_cnas_valide_par ON nomenclature_cnas (valide_par) WHERE valide_par IS NOT NULL;
COMMENT ON TABLE nomenclature_cnas IS 'Liste des médicaments de la CNAS (script 203, liste posée par 204) : code CNAS = code produit du QR des volets ; correspondance avec la nomenclature nationale et indicateurs de majoration validés par le titulaire';
COMMENT ON COLUMN nomenclature_cnas.num_enregistrement IS 'N° d''enregistrement de la nomenclature nationale rapproché (code DCI, marque, dosage, conditionnement normalisés), null si aucun';
COMMENT ON COLUMN nomenclature_cnas.niveau_correspondance IS 'Niveau du rapprochement : dci_marque_dosage_cond, dci_marque_dosage (sûrs), dci_marque, marque, dci, aucun';
COMMENT ON COLUMN nomenclature_cnas.statut_deduit IS 'Statut « produit local » déduit des factures Chifa de l''étude (local, non_local, conflit), null si le produit n''y figure pas';
COMMENT ON COLUMN nomenclature_cnas.majorable_20 IS 'Produit local au sens de la CNAS : sa part organisme reçoit la majoration de 20 % (pré-rempli depuis l''étude, validé par le titulaire)';
COMMENT ON COLUMN nomenclature_cnas.exclu_majoration_10 IS 'Produit exclu de la base de la majoration de 10 % (bandelettes de glycémie, constaté)';
COMMENT ON COLUMN nomenclature_cnas.a_valider IS 'Indicateur douteux à confirmer par le titulaire (fabriqué en Algérie mais jamais majoré, ou statut changeant)';
COMMENT ON COLUMN nomenclature_cnas.present_liste IS 'Code présent dans la dernière liste importée (un code disparu est marqué, jamais supprimé)';

-- ---- 2. Code CNAS d'un produit du catalogue ---------------------------------------------------------------------------------------
CREATE OR REPLACE VIEW v_cnas_produit AS
SELECT n.code, p.id AS produit_id
FROM nomenclature_cnas n
JOIN produit p ON p.num_enregistrement = n.num_enregistrement AND p.actif
WHERE n.niveau_correspondance IN ('dci_marque_dosage_cond', 'dci_marque_dosage') AND n.present_liste
  AND NOT EXISTS (SELECT 1 FROM nomenclature_cnas n2
                  WHERE n2.num_enregistrement = n.num_enregistrement AND n2.code <> n.code AND n2.present_liste
                    AND n2.niveau_correspondance IN ('dci_marque_dosage_cond', 'dci_marque_dosage'))
  AND NOT EXISTS (SELECT 1 FROM produit p2 WHERE p2.num_enregistrement = n.num_enregistrement AND p2.actif AND p2.id <> p.id);
COMMENT ON VIEW v_cnas_produit IS 'Code CNAS -> produit actif, seulement pour une correspondance sûre et sans ambiguïté (script 203) ; sinon association manuelle (chifa_code_produit)';

CREATE OR REPLACE VIEW v_produit_code_cnas AS
SELECT DISTINCT ON (x.produit_id) x.produit_id, x.code, x.source
FROM (SELECT a.produit_id, a.code, 'association'::text AS source, 0 AS rang, a.associe_le FROM chifa_code_produit a
      UNION ALL
      SELECT c.produit_id, c.code, 'nomenclature'::text, 1, NULL::timestamptz FROM v_cnas_produit c) x
ORDER BY x.produit_id, x.rang, x.associe_le DESC NULLS LAST, x.code;
COMMENT ON VIEW v_produit_code_cnas IS 'Code CNAS d''un produit (script 203) : association manuelle du volet d''abord (la plus récente), sinon correspondance sûre de la nomenclature CNAS';

-- ---- 3. FAE par facture Chifa -----------------------------------------------------------------------------------------------------
ALTER TABLE parametre_caisse ADD COLUMN IF NOT EXISTS chifa_fae numeric(12,2) NOT NULL DEFAULT 5;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_parametre_caisse_chifa_fae') THEN
        ALTER TABLE parametre_caisse ADD CONSTRAINT ck_parametre_caisse_chifa_fae CHECK (chifa_fae >= 0 AND chifa_fae <= 1000);
    END IF;
END $$;
COMMENT ON COLUMN parametre_caisse.chifa_fae IS 'FAE (sens du sigle non connu) par facture Chifa CNAS ou CASNOS, payé par l''organisme ; 5 DA par défaut (script 203)';

-- ---- 4. Majoration et FAE de la vente ---------------------------------------------------------------------------------------------
ALTER TABLE vente ADD COLUMN IF NOT EXISTS chifa_fae numeric(12,2) NOT NULL DEFAULT 0;
ALTER TABLE vente ADD COLUMN IF NOT EXISTS chifa_majoration_taux numeric(5,2);
ALTER TABLE vente ADD COLUMN IF NOT EXISTS chifa_majoration_par_ligne boolean NOT NULL DEFAULT false;
ALTER TABLE ligne_vente ADD COLUMN IF NOT EXISTS chifa_dans_majoration boolean NOT NULL DEFAULT false;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_vente_chifa_fae') THEN
        ALTER TABLE vente ADD CONSTRAINT ck_vente_chifa_fae CHECK (chifa_fae >= 0);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_vente_chifa_majoration_taux') THEN
        ALTER TABLE vente ADD CONSTRAINT ck_vente_chifa_majoration_taux CHECK (chifa_majoration_taux IS NULL OR (chifa_majoration_taux > 0 AND chifa_majoration_taux <= 100));
    END IF;
END $$;
COMMENT ON COLUMN vente.chifa_fae IS 'FAE de la facture Chifa (script 203), ajouté à la créance de l''organisme (v_vente_part_organisme), jamais payé par le patient';
COMMENT ON COLUMN vente.chifa_majoration_taux IS 'Majoration calculée à l''encaissement (script 203) : taux (20 ou 10) rejoué après un retour ; null : majoration saisie à la main ou aucune';
COMMENT ON COLUMN vente.chifa_majoration_par_ligne IS 'Majoration calculée arrondie ligne par ligne (20 % produit local) ; faux : arrondie sur le total (10 %)';
COMMENT ON COLUMN ligne_vente.chifa_dans_majoration IS 'Ligne comptée dans la base de la majoration Chifa calculée (script 203)';

-- ---- 5. Types de majoration -------------------------------------------------------------------------------------------------------
-- « Garde » : désactivée une seule fois, avant l'ajout des types calculés (jamais au rejeu)
UPDATE motif_reglable SET actif = false, modifie_le = now()
WHERE liste = 'majoration_chifa' AND code = 'garde' AND NOT systeme
  AND NOT EXISTS (SELECT 1 FROM motif_reglable m WHERE m.liste = 'majoration_chifa' AND m.code = 'local_20');
INSERT INTO motif_reglable (liste, code, libelle, systeme, ordre) VALUES
    ('majoration_chifa', 'local_20', '20 % produit local', true, 1),
    ('majoration_chifa', 'dix',      '10 %',               true, 2),
    ('majoration_chifa', 'aucune',   'Aucune',             true, 3)
ON CONFLICT (liste, code) DO NOTHING;

-- ---- 6. Arrondi et majoration encore due après un retour --------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION arrondi_centime_pair(x numeric) RETURNS numeric
LANGUAGE sql IMMUTABLE AS $$
    SELECT (CASE WHEN abs(x * 100 - trunc(x * 100)) = 0.5
                 THEN CASE WHEN mod(trunc(x * 100), 2) = 0 THEN trunc(x * 100) ELSE trunc(x * 100) + sign(x) END / 100
                 ELSE round(x, 2) END)::numeric(14,2)
$$;
COMMENT ON FUNCTION arrondi_centime_pair(numeric) IS 'Arrondi au centime, demi-centime vers le centime pair (majoration Chifa, script 203)';

CREATE OR REPLACE FUNCTION majoration_chifa_restante(p_vente bigint) RETURNS numeric
LANGUAGE sql STABLE AS $$
    WITH v AS (SELECT chifa_majoration_taux AS taux, chifa_majoration_par_ligne AS par_ligne FROM vente WHERE id = p_vente),
    l AS (SELECT arrondi_centime_pair(l.montant_organisme
                 * greatest(l.quantite - COALESCE((SELECT sum(x.quantite) FROM retour_client_ligne x WHERE x.ligne_vente_id = l.id), 0), 0)
                 / l.quantite) AS part
          FROM ligne_vente l WHERE l.vente_id = p_vente AND l.chifa_dans_majoration AND l.quantite > 0)
    SELECT (CASE WHEN v.taux IS NULL THEN 0
                 WHEN v.par_ligne THEN COALESCE((SELECT sum(arrondi_centime_pair(l.part * v.taux / 100)) FROM l), 0)
                 ELSE arrondi_centime_pair(COALESCE((SELECT sum(l.part) FROM l), 0) * v.taux / 100) END)::numeric(12,2)
    FROM v
$$;
COMMENT ON FUNCTION majoration_chifa_restante(bigint) IS 'Majoration Chifa calculée rejouée sur les boîtes restantes après des retours (script 203, même calcul que RegleMajorationChifa.Restante)';

-- ---- 7. Créance de l'organisme : majoration et FAE -------------------------------------------------------------------------------
-- Mêmes colonnes qu'avant (les scripts 097 à 157 se rejouent sans erreur)
CREATE OR REPLACE VIEW v_vente_part_organisme AS
SELECT v.id AS vente_id, v.organisme_id, v.part_organisme AS part_organisme_caisse,
       (COALESCE(r.part_organisme_chifa + r.part_organisme_rendue_avant, v.part_organisme) - COALESCE(rt.organisme, 0)
        + m.majoration
        + CASE WHEN rt.plus_rien_rembourse THEN 0 ELSE v.chifa_fae END)::numeric(12,2) AS part_organisme_retenue,
       m.majoration::numeric(12,2) AS majoration_chifa
FROM vente v
LEFT JOIN regularisation_part_organisme r ON r.vente_id = v.id AND r.statut = 'active'
LEFT JOIN LATERAL (
    SELECT sum(rl.montant_organisme) AS organisme, count(*) AS lignes,
           -- Plus aucune boîte remboursée chez le patient : toutes les lignes à part organisme entièrement rendues
           sum(rl.montant_organisme) > 0 AND NOT EXISTS (
               SELECT 1 FROM ligne_vente l2
               WHERE l2.vente_id = v.id AND l2.montant_organisme > 0
                 AND l2.quantite > COALESCE((SELECT sum(x.quantite) FROM retour_client_ligne x WHERE x.ligne_vente_id = l2.id), 0)) AS plus_rien_rembourse
    FROM retour_client_ligne rl JOIN ligne_vente l ON l.id = rl.ligne_vente_id
    WHERE l.vente_id = v.id) rt ON true
CROSS JOIN LATERAL (
    SELECT CASE WHEN COALESCE(rt.lignes, 0) = 0 THEN v.chifa_majoration_montant                -- aucun retour : celle de la vente
                WHEN v.chifa_majoration_taux IS NOT NULL THEN majoration_chifa_restante(v.id) -- calculée : rejouée sur ce qui reste
                WHEN rt.plus_rien_rembourse THEN 0                                            -- saisie : retirée quand plus rien n'est remboursé
                ELSE v.chifa_majoration_montant END AS majoration) m;
COMMENT ON VIEW v_vente_part_organisme IS 'Créance de l''organisme par vente : part Chifa (+ part déjà rendue avant le rattachement, script 157) si l''écart a été régularisé (script 097), sinon part enregistrée à la caisse ; moins la part des boîtes rendues ; plus la majoration (calculée : rejouée sur les boîtes restantes ; saisie : retirée quand plus aucune boîte remboursée ne reste) et le FAE (retiré dans ce cas), script 203';

-- ---- 8. Synchronisation : la liste CNAS reste dans l'officine (référentiel posé par script) -----------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('nomenclature_cnas', 'jamais', '{}', '{}', false, 'Liste des médicaments de la CNAS et indicateurs de majoration validés dans l''officine, script 203')
ON CONFLICT (nom_table) DO NOTHING;
UPDATE sync_table SET cle_colonnes = '{code}' WHERE nom_table = 'nomenclature_cnas' AND cle_colonnes IS DISTINCT FROM '{code}';
