-- =====================================================================
-- Retour arrière du script 182 (position du centre de chaque commune)
--   Retire commune.latitude, commune.longitude, commune.position_source et leur contrainte. À lancer avec une version de l'API
--   d'avant 182. Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

ALTER TABLE commune DROP CONSTRAINT IF EXISTS ck_commune_position;
ALTER TABLE commune DROP COLUMN IF EXISTS position_source;
ALTER TABLE commune DROP COLUMN IF EXISTS longitude;
ALTER TABLE commune DROP COLUMN IF EXISTS latitude;
