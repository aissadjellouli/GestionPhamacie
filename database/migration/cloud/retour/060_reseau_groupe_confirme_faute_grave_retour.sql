-- =====================================================================
-- Retour arrière du script central 060 (groupe confirmé, rappel avant expulsion, faute grave)
--   Ramène la base à l'état qu'elle avait AVANT le script 060. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : confirmations du groupe (à refaire depuis les postes au repassage) et demandes pour faute grave déjà décidées.
-- Les scripts anciens redéfinis par ce script sont rejoués pour retrouver leurs définitions (commande psql « ir », chemins relatifs à ce dossier).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF EXISTS (SELECT 1 FROM reseau_faute_grave WHERE statut = 'ouverte') THEN
        RAISE EXCEPTION 'Retour 060 refusé : des demandes pour faute grave sont ouvertes (à décider par l''éditeur). Rien n''a été modifié.';
    END IF;
END $retour$;
-- Les votes ouverts par une décision « prouvée » gardent leur motif sous la catégorie « autre »
UPDATE reseau_vote SET raison_categorie = 'autre' WHERE raison_categorie = 'faute_grave';
ALTER TABLE reseau_vote DROP CONSTRAINT IF EXISTS ck_reseau_vote_raison_categorie;
DO $retour$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'reseau_vote'::regclass AND contype = 'c' AND pg_get_constraintdef(oid) LIKE '%comportement_signale%') THEN
        ALTER TABLE reseau_vote ADD CONSTRAINT reseau_vote_raison_categorie_check
            CHECK (raison_categorie IN ('comportement_signale', 'accord_non_respecte', 'autre'));
    END IF;
END $retour$;
DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (ARRAY[
        'cloud_ecran_editeur_reseau_faute_decider',
        'cloud_ecran_editeur_reseau_fautes',
        'cloud_ecran_titulaire_reseau_fautes',
        'cloud_ecran_titulaire_reseau_faute_grave',
        'cloud_reseau_faute_motif_libelle',
        'cloud_poste_reseau_groupe_etat',
        'cloud_poste_reseau_groupe_confirmer', 'cloud_ecran_titulaire_reseau_proposer_vote']) LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;

DROP TABLE IF EXISTS reseau_faute_grave;
DROP TABLE IF EXISTS reseau_groupe_confirmation;
-- Définitions d'avant le 060 : cloud_reseau_groupe_officines (046, garde levée), cloud_ecran_titulaire_reseau_proposer_vote (053), puis 059 et 055
\ir ../046_reseau_groupe.sql
\ir ../053_reseau_votes_plaintes_sanctions.sql
\ir ../059_reseau_corrections_votes_plaintes.sql
\ir ../055_droit_reseaux.sql
