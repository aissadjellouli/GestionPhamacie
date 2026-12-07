-- =====================================================================
-- Retour arrière du script central 103 (service matériel, lot 2 : commandes des officines)
--   Ramène la base à l'état qu'elle avait AVANT le script 103. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord) ; ce dossier n'est jamais lu par les outils de mise à jour ni par 00_creer_base_centrale.ps1.
--   Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : devis et commandes de matériel, leurs lignes et leurs pièces suivies. Les lignes déjà écrites aux journaux des accès
--   et de sécurité sont gardées. Aucun script ancien n'est redéfini par le 103 : fournisseurs, catalogue et formules (102) restent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matcommande\_%' LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;

DROP FUNCTION IF EXISTS cloud_materiel_commande_date_etape(bigint);
DROP TABLE IF EXISTS materiel_commande_piece;
DROP TABLE IF EXISTS materiel_commande_ligne;
DROP TABLE IF EXISTS materiel_commande;
