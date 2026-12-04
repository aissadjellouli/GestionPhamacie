-- =====================================================================
-- Retour arrière du script central 066 (exceptions de réglage par réseau, liste de tous les réseaux, départ depuis le poste)
--   Ramène la base à l'état qu'elle avait AVANT le script 066. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 066, 065, 064 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues (annoncées) : le résumé des exceptions (table reseau_exception_cercle), qui se reconstruit depuis le miroir
--   reseau_exception en repassant le script 066. Le miroir reseau_exception lui-même reste (il appartient au script 002) ; sans le 066,
--   les exceptions ne sont plus appliquées : chaque réseau suit le réglage de sa catégorie. Un départ fait depuis le poste n'est pas
--   annulé (adhésions et membres ne sont pas rétablis) ; son journal (événements reseau_defaut_depart_poste et entraide_depart_poste) reste.
-- Les scripts anciens redéfinis par le 066 sont rejoués pour retrouver leurs définitions (commande psql « ir », chemins relatifs à ce
-- dossier) : cloud_poste_reseau_zone, cloud_poste_reseau_rs4_etat et cloud_reseau_faits (062), cloud_reseau_faits_plainte (059).
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_poste_reseau_quitter(text, text, bigint);
DROP FUNCTION IF EXISTS cloud_poste_reseau_liste(text);
DO $retour$
BEGIN
    IF to_regclass('public.reseau_exception') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS trg_reseau_exception ON reseau_exception;
    END IF;
END $retour$;
DROP FUNCTION IF EXISTS cloud_reseau_exception_change();
DROP TABLE IF EXISTS reseau_exception_cercle;
-- Les gardes de rejeu des scripts 059 et 062 sont levées quand cloud_reseau_actif n'existe plus
DROP FUNCTION IF EXISTS cloud_reseau_actif(uuid, text);
DROP FUNCTION IF EXISTS cloud_reseau_reglage(uuid, text);
\ir ../059_reseau_corrections_votes_plaintes.sql
\ir ../062_reseau_rs4_zone_entraide.sql
