-- =====================================================================
-- Retour du script 240 : retire le début de la période d'essai gardé dans la base (offre_essai) et ses déclencheurs. L'API retient alors le
-- début gardé hors base (fichier de la date plancher du serveur) ; sans lui, l'essai repartirait du jour du nouveau passage du 240.
-- Restaurer plutôt la sauvegarde prise avant le 240 si le début doit être gardé. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP TABLE IF EXISTS offre_essai;
DROP FUNCTION IF EXISTS offre_essai_refuser_modification();
DELETE FROM sync_table WHERE nom_table = 'offre_essai';
