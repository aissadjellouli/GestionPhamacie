-- =====================================================================
-- Retour arrière du script 181 (coordonnées GPS retirées)
--   Recrée pharmacie.latitude et pharmacie.longitude VIDES et leur contrainte (état du script 178). À lancer avec une version de l'API
--   d'avant 181. Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

ALTER TABLE pharmacie ADD COLUMN IF NOT EXISTS latitude numeric(8,6);
ALTER TABLE pharmacie ADD COLUMN IF NOT EXISTS longitude numeric(9,6);
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_pharmacie_coordonnees') THEN
        ALTER TABLE pharmacie ADD CONSTRAINT ck_pharmacie_coordonnees CHECK (
            (latitude IS NULL) = (longitude IS NULL)
            AND (latitude IS NULL OR latitude BETWEEN -90 AND 90)
            AND (longitude IS NULL OR longitude BETWEEN -180 AND 180));
    END IF;
END $$;
COMMENT ON COLUMN pharmacie.latitude IS 'Latitude de la pharmacie en degrés (script 178) : recherche par rayon en km ; avec longitude, ou les deux vides.';
COMMENT ON COLUMN pharmacie.longitude IS 'Longitude de la pharmacie en degrés (script 178) : recherche par rayon en km ; avec latitude, ou les deux vides.';
