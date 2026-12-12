-- =====================================================================
-- Retour du script 125 (lot 6 H2-0) : retire le référentiel des produits au central (tables, fonctions). Le référentiel est PERDU ; il se
-- recharge depuis le fichier de nomenclature gardé (referentiel_fichier, jamais touché) par l'écran de l'éditeur « Référentiel des
-- produits » une fois le script 125 repassé. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_editeur_referentiel_produits(text, text, text, text, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_editeur_referentiel_produits_etat(text);
DROP FUNCTION IF EXISTS cloud_ecran_editeur_referentiel_produits_charger(text, text, bigint, jsonb);
DROP FUNCTION IF EXISTS cloud_ecran_editeur_referentiel_fichier_contenu(text, bigint);
DROP FUNCTION IF EXISTS cloud_ecran_editeur_referentiel_fichiers(text, integer, integer);
DROP TABLE IF EXISTS referentiel_produit;
DROP TABLE IF EXISTS referentiel_produit_version;
DROP FUNCTION IF EXISTS cloud_referentiel_classe(text, text);
DROP FUNCTION IF EXISTS cloud_majuscule_sans_accent(text);
DROP TABLE IF EXISTS referentiel_substance_surveillee;
