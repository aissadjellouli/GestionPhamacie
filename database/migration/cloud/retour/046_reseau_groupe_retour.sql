-- =====================================================================
-- Retour arrière du script central 046 (réseau, stock du groupe du titulaire)
--   Ramène la base à l'état qu'elle avait AVANT le script 046. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : journal des consultations du stock (reseau_consultation) ; reseau_cercle et reseau_officine se remplissent de nouveau en repassant 046.
-- Aucune définition ancienne à restaurer.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP TRIGGER IF EXISTS trg_reseau_adhesion ON reseau_adhesion;
DROP TRIGGER IF EXISTS trg_reseau_pharmacie ON pharmacie;
DROP TRIGGER IF EXISTS trg_reseau_consultation_ajout_seul ON reseau_consultation;
DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (ARRAY[
        'cloud_poste_reseau_groupe',
        'cloud_poste_reseau_consultations',
        'cloud_reseau_groupe_officines',
        'cloud_reseau_exiger_certificat',
        'cloud_reseau_adhesion_change',
        'cloud_reseau_pharmacie_change',
        'cloud_reseau_consultation_ajout_seul']) LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;

DROP TABLE IF EXISTS reseau_consultation;
DROP TABLE IF EXISTS reseau_officine;
DROP TABLE IF EXISTS reseau_cercle;
