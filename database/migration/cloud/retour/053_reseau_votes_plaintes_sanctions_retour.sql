-- =====================================================================
-- Retour arrière du script central 053 (signalements, votes, plaintes et sanctions)
--   Ramène la base à l'état qu'elle avait AVANT le script 053. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : signalements, suspensions, votes et bulletins, dossiers, exclusions, plaintes ; refus si des ordres « reseau_message » existent encore.
-- Les scripts anciens redéfinis par ce script sont rejoués pour retrouver leurs définitions (commande psql « ir », chemins relatifs à ce dossier).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF EXISTS (SELECT 1 FROM ordre_central WHERE type = 'reseau_message') THEN
        RAISE EXCEPTION 'Retour 053 refusé : des ordres « reseau_message » existent encore (ordre_central). Rien n''a été modifié.';
    END IF;
END $retour$;
DROP TRIGGER IF EXISTS trg_reseau_consultation_detecter ON reseau_consultation;
DROP TRIGGER IF EXISTS trg_reseau_vote_bulletin_ajout_seul ON reseau_vote_bulletin;
DROP TRIGGER IF EXISTS trg_reseau_plainte_ajout_seul ON reseau_plainte;
DROP TRIGGER IF EXISTS trg_reseau_exclusion_ajout_seul ON reseau_exclusion;
DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (ARRAY[
        'cloud_ecran_titulaire_reseau_membres',
        'cloud_ecran_titulaire_reseau_votes',
        'cloud_ecran_titulaire_reseau_proposer_vote',
        'cloud_ecran_titulaire_reseau_voter',
        'cloud_ecran_titulaire_reseau_repondre_vote',
        'cloud_ecran_titulaire_reseau_signalements',
        'cloud_ecran_titulaire_reseau_plaintes',
        'cloud_ecran_titulaire_reseau_porter_plainte',
        'cloud_ecran_editeur_reseau_dossiers',
        'cloud_ecran_editeur_reseau_decider',
        'cloud_reseau_detecter',
        'cloud_reseau_clore_votes',
        'cloud_reseau_membre',
        'cloud_reseau_palier',
        'cloud_reseau_signaler',
        'cloud_reseau_faits',
        'cloud_reseau_ouvrir_vote',
        'cloud_reseau_exclure',
        'cloud_entraide_dissoudre_si_seul',
        'cloud_reseau_exclu',
        'cloud_reseau_suspendu',
        'cloud_reseau_notifier',
        'cloud_reseau_regle_libelle',
        'cloud_reseau_libelle',
        'cloud_reseau_message_controle',
        'cloud_reseau_ajout_seul']) LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;

DROP TABLE IF EXISTS reseau_plaignant_suspendu;
DROP TABLE IF EXISTS reseau_plainte;
DROP TABLE IF EXISTS reseau_exclusion;
DROP TABLE IF EXISTS reseau_dossier;
DROP TABLE IF EXISTS reseau_vote_bulletin;
DROP TABLE IF EXISTS reseau_vote;
DROP TABLE IF EXISTS reseau_suspension;
DROP TABLE IF EXISTS reseau_signalement;
DROP INDEX IF EXISTS ix_reseau_consultation_reseau;
ALTER TABLE reseau_consultation DROP CONSTRAINT IF EXISTS ck_reseau_consultation_reseau;
ALTER TABLE reseau_consultation DROP COLUMN IF EXISTS reseau;
DO $retour$
DECLARE v_def text; v_types text[];
BEGIN
    SELECT pg_get_constraintdef(oid) INTO v_def FROM pg_constraint WHERE conname = 'ck_ordre_central_type' AND conrelid = 'ordre_central'::regclass;
    IF v_def LIKE '%''reseau_message''%' THEN
        SELECT array_agg(m[1] ORDER BY n) INTO v_types FROM regexp_matches(v_def, '''([a-z_]+)''', 'g') WITH ORDINALITY x(m, n);
        ALTER TABLE ordre_central DROP CONSTRAINT ck_ordre_central_type;
        EXECUTE format('ALTER TABLE ordre_central ADD CONSTRAINT ck_ordre_central_type CHECK (type IN (%s))',
                       (SELECT string_agg(quote_literal(t), ', ') FROM unnest(array_remove(v_types, 'reseau_message')) t));
    END IF;
END $retour$;
-- Définitions d'avant le 053 : cloud_entraide_peut_demander (049) et cloud_ecran_titulaire_adherer_reseau (047), gardes de rejeu levées
\ir ../049_reseau_entraide.sql
\ir ../047_reseau_charte_reseaux_defaut.sql
