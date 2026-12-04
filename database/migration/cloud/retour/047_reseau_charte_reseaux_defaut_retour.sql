-- =====================================================================
-- Retour arrière du script central 047 (réseau, charte, réseaux par défaut, référentiel géographique)
--   Ramène la base à l'état qu'elle avait AVANT le script 047. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : signatures de la charte, adhésions aux réseaux par défaut, référentiel géographique de référence (se recharge en repassant 047).
-- Les scripts anciens redéfinis par ce script sont rejoués pour retrouver leurs définitions (commande psql « ir », chemins relatifs à ce dossier).
-- =====================================================================
SET client_encoding = 'UTF8';

DROP TRIGGER IF EXISTS trg_reseau_signature_ajout_seul ON reseau_signature;
DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (ARRAY[
        'cloud_ecran_titulaire_reseaux',
        'cloud_ecran_titulaire_charte',
        'cloud_ecran_titulaire_signer_charte',
        'cloud_ecran_titulaire_adherer_reseau',
        'cloud_ecran_titulaire_quitter_reseau',
        'cloud_reseau_defaut_proposes',
        'cloud_reseau_defaut_recalculer',
        'cloud_reseau_signature_ajout_seul']) LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;

DROP TABLE IF EXISTS reseau_defaut_adhesion;
DROP TABLE IF EXISTS reseau_signature;
DROP TABLE IF EXISTS reseau_charte;
ALTER TABLE reseau_officine DROP COLUMN IF EXISTS commune_id;
DROP TABLE IF EXISTS ref_commune;
DROP TABLE IF EXISTS ref_daira;
DROP TABLE IF EXISTS ref_wilaya;
DROP TABLE IF EXISTS ref_region;
-- Définition du résumé de la pharmacie d'avant le 047 (script 046, gardes de rejeu levées : le marqueur du 047 est supprimé)
\ir ../046_reseau_groupe.sql
