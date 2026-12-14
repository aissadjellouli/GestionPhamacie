-- =====================================================================
-- Retour du script 239 : retire le réglage « Les officines du groupe peuvent voir tout mon stock » (reseau_adhesion.voir_tout_stock).
-- Le réglage est perdu (le stock n'est plus ouvert au groupe) ; le journal des actions garde sa trace. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

ALTER TABLE reseau_adhesion DROP CONSTRAINT IF EXISTS ck_reseau_adhesion_voir_tout_stock;
ALTER TABLE reseau_adhesion DROP COLUMN IF EXISTS voir_tout_stock;
