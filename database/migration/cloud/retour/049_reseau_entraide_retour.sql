-- =====================================================================
-- Retour arrière du script central 049 (réseaux d'entraide)
--   Ramène la base à l'état qu'elle avait AVANT le script 049. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : tous les réseaux d'entraide, leurs membres, demandes, réponses, codes d'invitation et la liste des noms refusés.
-- Aucune définition ancienne à restaurer.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (ARRAY[
        'cloud_ecran_titulaire_entraide_reseaux',
        'cloud_ecran_titulaire_entraide_demandes',
        'cloud_ecran_titulaire_entraide_liste',
        'cloud_ecran_titulaire_entraide_creer',
        'cloud_ecran_titulaire_entraide_demander',
        'cloud_ecran_titulaire_entraide_rejoindre',
        'cloud_ecran_titulaire_entraide_repondre',
        'cloud_ecran_titulaire_entraide_inviter',
        'cloud_ecran_titulaire_entraide_quitter',
        'cloud_entraide_peut_demander',
        'cloud_entraide_conclure',
        'cloud_entraide_expirer',
        'cloud_entraide_charte_signee',
        'cloud_entraide_libelle',
        'cloud_entraide_cle']) LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;

DROP TABLE IF EXISTS reseau_entraide_invitation;
DROP TABLE IF EXISTS reseau_entraide_reponse;
DROP TABLE IF EXISTS reseau_entraide_demande;
DROP TABLE IF EXISTS reseau_entraide_membre;
DROP TABLE IF EXISTS reseau_entraide;
DROP TABLE IF EXISTS reseau_nom_refuse;
