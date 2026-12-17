-- =====================================================================
-- Retour du script 263 : les paiements de services ponctuels sont retirés avec leurs valeurs. Les sorties du tiroir et de la trésorerie
-- déjà écrites restent (argent réellement sorti, dépense « services ») ; la catégorie « services » reste donc aussi, redevenue
-- modifiable (non système). Confirmer avec le titulaire avant de le passer. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DELETE FROM sync_table WHERE nom_table = 'paiement_service';
DROP TABLE IF EXISTS paiement_service;
UPDATE motif_reglable SET systeme = false, modifie_le = now()
WHERE liste = 'charge' AND code = 'services' AND systeme
  AND EXISTS (SELECT 1 FROM mouvement_tiroir WHERE categorie = 'services' UNION ALL SELECT 1 FROM mouvement_tresorerie WHERE categorie = 'services');
DELETE FROM motif_reglable m WHERE m.liste = 'charge' AND m.code = 'services'
  AND NOT EXISTS (SELECT 1 FROM mouvement_tiroir WHERE categorie = 'services')
  AND NOT EXISTS (SELECT 1 FROM mouvement_tresorerie WHERE categorie = 'services');
