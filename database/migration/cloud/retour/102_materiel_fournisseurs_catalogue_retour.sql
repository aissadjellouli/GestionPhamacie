-- =====================================================================
-- Retour arrière du script central 102 (service matériel, lot 1 : fournisseurs, catalogue et formules)
--   Ramène la base à l'état qu'elle avait AVANT le script 102. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord) ; ce dossier n'est jamais lu par les outils de mise à jour ni par 00_creer_base_centrale.ps1.
--   Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : fournisseurs, wilayas couvertes, notes de suivi, catalogue et formules. Les lignes déjà écrites aux journaux des accès
--   et de sécurité sont gardées. Aucun script ancien n'est redéfini par le 102.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_materiel\_%' LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;

DROP TABLE IF EXISTS materiel_formule_ligne;
DROP TABLE IF EXISTS materiel_formule;
DROP TABLE IF EXISTS materiel_article;
DROP TABLE IF EXISTS materiel_fournisseur_note;
DROP TABLE IF EXISTS materiel_fournisseur_wilaya;
DROP TABLE IF EXISTS materiel_fournisseur;
DROP FUNCTION IF EXISTS cloud_materiel_note_ajout_seul();
DROP FUNCTION IF EXISTS cloud_materiel_prix_vente(numeric, text, numeric);
DROP FUNCTION IF EXISTS cloud_materiel_texte(text);
