-- =====================================================================
-- Retour du script 230 : retire l'inventaire à plusieurs employés (réglages du titulaire, compte de chaque employé, produits tenus,
-- rayons attribués d'un inventaire complet) et leur classement de synchronisation.
-- Perte : le détail des comptes par employé, les réservations, les rayons attribués et les deux réglages. Le total de chaque ligne
-- d'inventaire reste dans ligne_inventaire.compte (inchangé), avec le dernier employé qui l'a modifié (compte_par) : un inventaire en
-- cours se termine normalement après le retour. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DELETE FROM sync_table WHERE nom_table IN ('parametre_inventaire_equipe', 'ligne_inventaire_compte', 'inventaire_reservation', 'campagne_rayon_employe');

DROP TABLE IF EXISTS campagne_rayon_employe;
DROP TABLE IF EXISTS inventaire_reservation;
DROP TABLE IF EXISTS ligne_inventaire_compte;
DROP TABLE IF EXISTS parametre_inventaire_equipe;
