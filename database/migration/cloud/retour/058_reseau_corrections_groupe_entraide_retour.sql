-- =====================================================================
-- Retour arrière du script central 058 (corrections des revues, groupe, entraide, référentiels, pages)
--   Ramène la base à l'état qu'elle avait AVANT le script 058. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : aucune (définitions de fonctions seulement).
-- Les scripts anciens redéfinis par ce script sont rejoués pour retrouver leurs définitions (commande psql « ir », chemins relatifs à ce dossier).
-- =====================================================================
SET client_encoding = 'UTF8';

-- Le marqueur du 058 est retiré : les gardes de rejeu des scripts 046, 049 et 051 laissent alors revenir leurs définitions d'avant
DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (ARRAY[
        'cloud_entraide_membres_actifs']) LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;

-- Les fonctions réécrites par le 055 (droit « reseaux ») sont recréées d'abord, sans quoi la garde du 049 garderait celles du 058
DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (ARRAY[
        'cloud_ecran_titulaire_entraide_reseaux', 'cloud_ecran_titulaire_entraide_demandes', 'cloud_ecran_titulaire_entraide_liste',
        'cloud_ecran_titulaire_entraide_quitter', 'cloud_entraide_conclure', 'cloud_ecran_titulaire_entraide_creer']) LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;
\ir ../031_ecrans_editeur.sql
\ir ../046_reseau_groupe.sql
\ir ../049_reseau_entraide.sql
\ir ../051_referentiels_ecarts.sql
\ir ../052_ecrans_editeur_reseau.sql
-- 046 et 049 remettent « ordres » : le script 055 repose « reseaux » sur les écrans des réseaux (état d'avant le 058)
\ir ../055_droit_reseaux.sql
