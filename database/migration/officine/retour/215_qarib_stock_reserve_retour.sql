-- =====================================================================
-- Retour du 215 -- Tracodex Qarib : stock réservé pour une ordonnance.
--   Supprime les fonctions, la table patient_stock_reserve et sa ligne de sync_table. Les réservations du serveur central ne sont pas
--   touchées : seule la mise de côté locale disparaît (le stock redevient vendable en entier). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS qarib_stock_libre(bigint);
DROP FUNCTION IF EXISTS qarib_quantite_reservee(bigint);
DROP TABLE IF EXISTS patient_stock_reserve;
DELETE FROM sync_table WHERE nom_table = 'patient_stock_reserve';
