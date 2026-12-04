-- =====================================================================
-- Retour arrière du script central 068 (recherche tenue en charge : seules les officines qui détiennent le produit sont évaluées)
--   Ramène la base à l'état qu'elle avait AVANT le script 068. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 068, 067 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Aucune table ni donnée n'est touchée. Les deux fonctions redéfinies par le 068 sont supprimées puis recréées par les scripts 066 et 067
--   (leurs gardes de rejeu ne s'appliquent plus une fois la fonction du 068 retirée) ; les droits de la recherche réseau par réseau, posés
--   par le 062, sont rétablis ici.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid);
DROP FUNCTION IF EXISTS cloud_poste_reseau_zone(text, text, text, text, integer);
\ir ../066_reseau_exceptions_poste.sql
\ir ../067_reseau_recherche_cascade.sql
REVOKE ALL ON FUNCTION cloud_poste_reseau_zone(text, text, text, text, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_reseau_zone(text, text, text, text, integer) TO pharma_cloud_api;
