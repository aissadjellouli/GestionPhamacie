-- =====================================================================
-- Retour arrière du script central 057 (lecture obligatoire de la charte des réseaux avant la signature)
--   Ramène la base à l'état qu'elle avait AVANT le script 057. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 057, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : les lectures de la charte (reseau_charte_lecture), le réglage du temps de lecture (reseau_charte_reglage) et
--   l'indicateur « lecture vérifiée » des signatures. Les signatures elles-mêmes sont GARDÉES (aucune officine ne perd sa signature).
-- Les définitions anciennes (047, 049, 053) sont retrouvées en rejouant ces scripts (commande psql « ir », chemins relatifs à ce dossier).
-- =====================================================================
SET client_encoding = 'UTF8';

DROP TRIGGER IF EXISTS trg_reseau_charte_lecture_ajout_seul ON reseau_charte_lecture;
DROP TABLE IF EXISTS reseau_charte_lecture;
DROP TABLE IF EXISTS reseau_charte_reglage;
ALTER TABLE reseau_signature DROP COLUMN IF EXISTS lecture_verifiee;
DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (ARRAY[
        'cloud_ecran_titulaire_charte_lire', 'cloud_charte_signature_conforme', 'cloud_charte_parties', 'cloud_reseau_charte_lecture_ajout_seul',
        'cloud_entraide_charte_signee', 'cloud_ecran_titulaire_signer_charte', 'cloud_ecran_titulaire_adherer_reseau']) LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;
-- Définitions d'avant le 057 : charte signée (049), signature de la charte (047), adhésion à un réseau par défaut (047 puis 053), droit « reseaux » (055)
\ir ../047_reseau_charte_reseaux_defaut.sql
\ir ../049_reseau_entraide.sql
\ir ../053_reseau_votes_plaintes_sanctions.sql
\ir ../055_droit_reseaux.sql
