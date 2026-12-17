-- =====================================================================
-- Retour du script 262 : les membres du personnel, leurs salaires, avances et versements et le plafond des avances sont retirés avec
-- leurs valeurs. Les sorties du tiroir et de la trésorerie déjà écrites restent (argent réellement sorti, dépense « salaires »).
-- Confirmer avec le titulaire avant de le passer. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DELETE FROM sync_table WHERE nom_table IN ('parametre_personnel', 'personnel_membre', 'personnel_avance', 'personnel_versement');
DROP TABLE IF EXISTS personnel_versement;
DROP TABLE IF EXISTS personnel_avance;
DROP TABLE IF EXISTS personnel_membre;
DROP TABLE IF EXISTS parametre_personnel;
