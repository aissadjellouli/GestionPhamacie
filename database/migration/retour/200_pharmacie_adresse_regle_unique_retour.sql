-- =====================================================================
-- Retour arrière du script 200 (adresse de la pharmacie : règle unique en base)
--   Retire la contrainte ck_pharmacie_adresse et remet le commentaire de la colonne du script 181. Les adresses mises en forme par le script 200 le restent
--   (l'ancienne forme, avec ses espaces en trop, n'est pas gardée). Aucune autre donnée touchée.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

ALTER TABLE pharmacie DROP CONSTRAINT IF EXISTS ck_pharmacie_adresse;
COMMENT ON COLUMN pharmacie.adresse IS 'Adresse de la pharmacie (rue, numéro, quartier), imprimée sur les factures ; saisie aussi dans Réseau d''officines (script 181), avec wilaya, daïra et commune du référentiel.';
