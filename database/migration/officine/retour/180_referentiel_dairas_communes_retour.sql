-- =====================================================================
-- Retour arrière du script 180 (référentiel des daïras et des communes, régions)
--   Retire pharmacie.commune_id, les tables commune, daira et region, wilaya.region_code et leur classement de synchronisation.
--   pharmacie.commune (nom) est gardé. À lancer avec une version de l'API d'avant 180.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

ALTER TABLE pharmacie DROP CONSTRAINT IF EXISTS fk_pharmacie_commune;
ALTER TABLE pharmacie DROP COLUMN IF EXISTS commune_id;
DROP TABLE IF EXISTS commune;
DROP TABLE IF EXISTS daira;
ALTER TABLE wilaya DROP CONSTRAINT IF EXISTS fk_wilaya_region;
ALTER TABLE wilaya DROP COLUMN IF EXISTS region_code;
DROP TABLE IF EXISTS region;
DELETE FROM sync_table WHERE nom_table IN ('region', 'daira', 'commune');
