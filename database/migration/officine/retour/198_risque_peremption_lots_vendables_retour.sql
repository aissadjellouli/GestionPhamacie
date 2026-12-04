-- =====================================================================
-- Retour arrière du script 198 (alertes de péremption : seuls les lots vendables comptent dans l'écoulement)
--   Remet v_risque_peremption telle qu'au script 062 (cumul de tous les lots, lots bloqués compris). Aucune donnée touchée.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';
CREATE OR REPLACE VIEW v_risque_peremption AS
WITH prm AS (
    SELECT jours_orange, jours_rouge, horizon_risque_jours
    FROM parametre_alerte WHERE id = 1
),
lots AS (
    SELECT l.id AS lot_id, l.produit_id, p.nom_commercial, l.numero_lot,
           l.date_peremption, l.quantite_disponible, COALESCE(vl.prix_unitaire, l.prix_achat_ht) AS prix_achat_ht, c.conso_jour,
           (l.date_peremption - current_date) AS jours_restants,
           SUM(l.quantite_disponible) OVER (
               PARTITION BY l.produit_id ORDER BY l.date_peremption, l.id
           ) - l.quantite_disponible AS qte_avant,
           l.fournisseur_id, f.raison_sociale AS fournisseur,
           COALESCE(p.jours_orange, f.jours_orange, prm.jours_orange) AS seuil_orange,
           COALESCE(p.jours_rouge,  f.jours_rouge,  prm.jours_rouge)  AS seuil_rouge,
           prm.horizon_risque_jours
    FROM lot l
    CROSS JOIN prm
    JOIN produit p        ON p.id = l.produit_id
    JOIN fournisseur f    ON f.id = l.fournisseur_id
    JOIN v_consommation c ON c.produit_id = l.produit_id
    LEFT JOIN v_valeur_lot vl ON vl.lot_id = l.id
    WHERE l.quantite_disponible > 0
),
calc AS (
    SELECT lots.*,
           GREATEST(0, LEAST(
               quantite_disponible,
               FLOOR(conso_jour * GREATEST(jours_restants, 0)) - qte_avant
           ))::int AS qte_vendable
    FROM lots
)
SELECT calc.lot_id, calc.produit_id, calc.nom_commercial, calc.numero_lot,
       calc.date_peremption, calc.jours_restants, calc.quantite_disponible,
       calc.qte_vendable,
       calc.quantite_disponible - calc.qte_vendable                          AS qte_a_risque,
       ROUND((calc.quantite_disponible - calc.qte_vendable) * calc.prix_achat_ht, 2) AS valeur_a_risque,
       CASE
           WHEN calc.jours_restants <= 0                  THEN 'perime'
           WHEN calc.jours_restants <= calc.seuil_rouge   THEN 'rouge'
           WHEN calc.jours_restants <= calc.seuil_orange  THEN 'orange'
           WHEN calc.jours_restants <= calc.horizon_risque_jours
                AND calc.quantite_disponible - calc.qte_vendable > 0 THEN 'risque_ecoulement'
           ELSE 'ok'
       END AS niveau,
       calc.fournisseur_id,
       calc.fournisseur,
       calc.seuil_orange,
       calc.seuil_rouge
FROM calc;
COMMENT ON VIEW v_risque_peremption IS NULL;
