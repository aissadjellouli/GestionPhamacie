-- =====================================================================
-- Retour arrière du script 206 (factures signées de CHIFA-Officine lues dans une copie de STOCK.mdb)
--   Retire les tables chifa_officine_ligne, chifa_officine_facture et chifa_officine_lecture et leur classement sync_table.
--   PERDUS : les factures lues (elles se relisent depuis la copie de STOCK.mdb) et les exclusions du traitement posées sur ces factures
--   (leur trace reste au journal des actions). Les ventes ne sont pas touchées.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DELETE FROM sync_table WHERE nom_table IN ('chifa_officine_ligne', 'chifa_officine_facture', 'chifa_officine_lecture');
DROP TABLE IF EXISTS chifa_officine_ligne;
DROP TABLE IF EXISTS chifa_officine_facture;
DROP TABLE IF EXISTS chifa_officine_lecture;
