-- =====================================================================
-- Retour arrière du script central 050 (position du centre des communes)
--   Ramène la base à l'état qu'elle avait AVANT le script 050. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : positions des communes (se rechargent en repassant 050).
-- Aucune définition à restaurer.
-- =====================================================================
SET client_encoding = 'UTF8';

ALTER TABLE ref_commune DROP CONSTRAINT IF EXISTS ck_ref_commune_position;
ALTER TABLE ref_commune DROP COLUMN IF EXISTS latitude;
ALTER TABLE ref_commune DROP COLUMN IF EXISTS longitude;
ALTER TABLE ref_commune DROP COLUMN IF EXISTS position_source;
