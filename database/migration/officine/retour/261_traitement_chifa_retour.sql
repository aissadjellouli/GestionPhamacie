-- =====================================================================
-- Retour du script 261 : la durée générale, les durées et posologies réglées par produit et celles retenues pour les ventes Chifa
-- sont retirées avec leurs valeurs (la durée du traitement d'un psychotrope reste au registre). Confirmer avec le titulaire avant de
-- le passer. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DELETE FROM sync_table WHERE nom_table IN ('parametre_traitement_chifa', 'traitement_defaut_produit', 'vente_traitement_chifa');
DROP TABLE IF EXISTS vente_traitement_chifa;
DROP TABLE IF EXISTS traitement_defaut_produit;
DROP TABLE IF EXISTS parametre_traitement_chifa;
