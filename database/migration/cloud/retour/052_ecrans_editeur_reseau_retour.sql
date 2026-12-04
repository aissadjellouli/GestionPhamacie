-- =====================================================================
-- Retour arrière du script central 052 (écrans de l'éditeur : noms refusés et versions de la référence)
--   Ramène la base à l'état qu'elle avait AVANT le script 052. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : historique des versions de la référence, libellé, catégorie et auteur des noms refusés (les noms eux-mêmes sont gardés).
-- Les scripts anciens redéfinis par ce script sont rejoués pour retrouver leurs définitions (commande psql « ir », chemins relatifs à ce dossier).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (ARRAY[
        'cloud_ecran_nomrefuse_liste',
        'cloud_ecran_nomrefuse_ajouter',
        'cloud_ecran_nomrefuse_retirer',
        'cloud_ecran_reference_versions',
        'cloud_ecran_reference_publier',
        'cloud_referentiel_nouvelle_version']) LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;

DROP TABLE IF EXISTS referentiel_version_historique;
ALTER TABLE reseau_nom_refuse DROP COLUMN IF EXISTS libelle;
ALTER TABLE reseau_nom_refuse DROP COLUMN IF EXISTS categorie;
ALTER TABLE reseau_nom_refuse DROP COLUMN IF EXISTS compte_id;
-- cloud_referentiel_publier d'avant le 052 (script 051)
\ir ../051_referentiels_ecarts.sql
