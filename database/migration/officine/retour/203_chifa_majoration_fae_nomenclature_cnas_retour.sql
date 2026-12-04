-- =====================================================================
-- Retour arrière du script 203 (majoration Chifa calculée, FAE et nomenclature CNAS)
--   Remet la vue v_vente_part_organisme du script 157 (créance sans FAE, majoration retirée seulement quand plus aucune boîte remboursée
--   ne reste), retire les vues v_produit_code_cnas et v_cnas_produit, les fonctions majoration_chifa_restante et arrondi_centime_pair,
--   les colonnes vente.chifa_fae, chifa_majoration_taux, chifa_majoration_par_ligne, ligne_vente.chifa_dans_majoration et
--   parametre_caisse.chifa_fae, la table nomenclature_cnas (indicateurs validés par le titulaire PERDUS) et son classement sync_table.
--   Types de majoration local_20, dix et aucune : retirés s'ils ne sont portés par aucune vente (sinon gardés, rendus désactivables) ;
--   « Garde » réactivée. Le montant de majoration déjà enregistré sur les ventes reste (colonne du script 100).
--   À lancer après le retour du script 204. Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu
--   par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

CREATE OR REPLACE VIEW v_vente_part_organisme AS
SELECT v.id AS vente_id, v.organisme_id, v.part_organisme AS part_organisme_caisse,
       (COALESCE(r.part_organisme_chifa + r.part_organisme_rendue_avant, v.part_organisme) - COALESCE(rt.organisme, 0)
        + CASE WHEN rt.plus_rien_rembourse THEN 0 ELSE v.chifa_majoration_montant END)::numeric(12,2) AS part_organisme_retenue,
       (CASE WHEN rt.plus_rien_rembourse THEN 0 ELSE v.chifa_majoration_montant END)::numeric(12,2) AS majoration_chifa
FROM vente v
LEFT JOIN regularisation_part_organisme r ON r.vente_id = v.id AND r.statut = 'active'
LEFT JOIN LATERAL (
    SELECT sum(rl.montant_organisme) AS organisme,
           -- Majoration retirée seulement quand toutes les lignes à part organisme sont entièrement rendues
           sum(rl.montant_organisme) > 0 AND NOT EXISTS (
               SELECT 1 FROM ligne_vente l2
               WHERE l2.vente_id = v.id AND l2.montant_organisme > 0
                 AND l2.quantite > COALESCE((SELECT sum(x.quantite) FROM retour_client_ligne x WHERE x.ligne_vente_id = l2.id), 0)) AS plus_rien_rembourse
    FROM retour_client_ligne rl JOIN ligne_vente l ON l.id = rl.ligne_vente_id
    WHERE l.vente_id = v.id) rt ON true;
COMMENT ON VIEW v_vente_part_organisme IS 'Créance de l''organisme par vente : part Chifa (+ part déjà rendue avant le rattachement, script 157) si l''écart a été régularisé (script 097), sinon part enregistrée à la caisse ; moins la part des boîtes rendues, majoration retirée quand plus aucune boîte remboursée ne reste (script 155)';

DROP FUNCTION IF EXISTS majoration_chifa_restante(bigint);
DROP FUNCTION IF EXISTS arrondi_centime_pair(numeric);
DROP VIEW IF EXISTS v_produit_code_cnas;
DROP VIEW IF EXISTS v_cnas_produit;

ALTER TABLE vente DROP CONSTRAINT IF EXISTS ck_vente_chifa_fae;
ALTER TABLE vente DROP CONSTRAINT IF EXISTS ck_vente_chifa_majoration_taux;
ALTER TABLE vente DROP COLUMN IF EXISTS chifa_fae;
ALTER TABLE vente DROP COLUMN IF EXISTS chifa_majoration_taux;
ALTER TABLE vente DROP COLUMN IF EXISTS chifa_majoration_par_ligne;
ALTER TABLE ligne_vente DROP COLUMN IF EXISTS chifa_dans_majoration;
ALTER TABLE parametre_caisse DROP CONSTRAINT IF EXISTS ck_parametre_caisse_chifa_fae;
ALTER TABLE parametre_caisse DROP COLUMN IF EXISTS chifa_fae;

DELETE FROM motif_reglable m
WHERE m.liste = 'majoration_chifa' AND m.code IN ('local_20', 'dix', 'aucune')
  AND NOT EXISTS (SELECT 1 FROM vente v WHERE v.chifa_majoration_code = m.code);
UPDATE motif_reglable SET systeme = false, modifie_le = now() WHERE liste = 'majoration_chifa' AND code IN ('local_20', 'dix', 'aucune') AND systeme;
UPDATE motif_reglable SET actif = true, modifie_le = now() WHERE liste = 'majoration_chifa' AND code = 'garde' AND NOT actif;

DELETE FROM sync_table WHERE nom_table = 'nomenclature_cnas';
DROP TABLE IF EXISTS nomenclature_cnas;
