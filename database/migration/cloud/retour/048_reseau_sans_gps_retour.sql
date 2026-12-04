-- =====================================================================
-- Retour arrière du script central 048 (coordonnées GPS retirées du central)
--   Ramène la base à l'état qu'elle avait AVANT le script 048. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : aucune (colonnes recréées vides ; la fonction cloud_reseau_pharmacie_change du 048 fonctionne avec ou sans ces colonnes).
-- Aucune définition à restaurer.
-- =====================================================================
SET client_encoding = 'UTF8';

-- Colonnes recréées VIDES (aucune coordonnée n'avait été reçue au moment du retrait)
ALTER TABLE reseau_officine ADD COLUMN IF NOT EXISTS latitude numeric(8,6);
ALTER TABLE reseau_officine ADD COLUMN IF NOT EXISTS longitude numeric(9,6);
ALTER TABLE pharmacie ADD COLUMN IF NOT EXISTS latitude numeric(8,6);
ALTER TABLE pharmacie ADD COLUMN IF NOT EXISTS longitude numeric(9,6);
