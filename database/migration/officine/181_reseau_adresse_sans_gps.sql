-- =====================================================================
-- 181 -- Réseau d'officines : coordonnées GPS retirées, adresse complète (décisions du titulaire du 2026-11-29 : « supprime les
--   coordonnées GPS du logiciel, offre la possibilité de renseigner l'adresse complète »)
--   * pharmacie.latitude et pharmacie.longitude (script 178) supprimées, avec leur contrainte ck_pharmacie_coordonnees. Constaté le
--     2026-11-29 : aucune coordonnée saisie (dev, test, central). La position d'une officine sera déduite du centre de sa commune
--     (référentiel, sans service externe).
--   * Adresse complète : pharmacie.adresse (rue, numéro, quartier), la même que sur les factures, saisie aussi dans
--     Administration › Réseau d'officines avec la wilaya, la daïra et la commune du référentiel.
--   Retour arrière : database/migration/officine/retour/181_reseau_adresse_sans_gps_retour.sql (colonnes recréées vides).
-- Idempotent et rejouable sur une base plus récente.
-- A exécuter après 180_referentiel_dairas_communes.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

ALTER TABLE pharmacie DROP CONSTRAINT IF EXISTS ck_pharmacie_coordonnees;
ALTER TABLE pharmacie DROP COLUMN IF EXISTS latitude;
ALTER TABLE pharmacie DROP COLUMN IF EXISTS longitude;
COMMENT ON COLUMN pharmacie.adresse IS 'Adresse de la pharmacie (rue, numéro, quartier), imprimée sur les factures ; saisie aussi dans Réseau d''officines (script 181), avec wilaya, daïra et commune du référentiel.';
