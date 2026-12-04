-- =====================================================================
-- Retour arrière du script central 059 (signalements, votes secrets, plaintes)
--   Ramène la base à l'état qu'elle avait AVANT le script 059. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : qui a voté dans les votes déjà clos (reseau_vote_votant), compteurs des votes, périodes de faits retenues (reseau_fait_retenu), indicateur « comptée » des plaintes. Les résultats des votes clos (pour, contre, abstentions) restent dans reseau_vote.
-- Les scripts anciens redéfinis par ce script sont rejoués pour retrouver leurs définitions (commande psql « ir », chemins relatifs à ce dossier).
-- =====================================================================
SET client_encoding = 'UTF8';

-- Refus tant qu'un vote est ouvert avec des voix déjà déposées : les bulletins individuels ne peuvent pas être reconstitués (vote secret).
-- Attendre la clôture des votes (72 heures au plus), puis relancer ce retour.
DO $retour$
BEGIN
    IF EXISTS (SELECT 1 FROM reseau_vote v WHERE v.statut = 'ouvert' AND EXISTS (SELECT 1 FROM reseau_vote_votant b WHERE b.vote_id = v.id)) THEN
        RAISE EXCEPTION 'Retour 059 refusé : un vote est encore ouvert avec des voix déposées. Attendre sa clôture. Rien n''a été modifié.';
    END IF;
END $retour$;
DROP TRIGGER IF EXISTS trg_reseau_vote_votant_ajout_seul ON reseau_vote_votant;
DROP TABLE IF EXISTS reseau_vote_votant;
DROP TABLE IF EXISTS reseau_vote_decompte;
DROP TABLE IF EXISTS reseau_fait_retenu;
ALTER TABLE reseau_plainte DROP COLUMN IF EXISTS comptee;
ALTER TABLE reseau_suspension DROP CONSTRAINT IF EXISTS ck_reseau_suspension_reseau;
ALTER TABLE reseau_exclusion DROP CONSTRAINT IF EXISTS ck_reseau_exclusion_reseau;
COMMENT ON TABLE reseau_vote_bulletin IS 'Réseau RS3c (script 053) : bulletins, secrets (jamais rendus un par un : seuls les totaux sont publiés à la clôture).';
DO $retour$
DECLARE r regprocedure;
BEGIN
    FOR r IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (ARRAY[
        'cloud_reseau_votes_migrer_bulletins',
        'cloud_reseau_faits_plainte']) LOOP
        EXECUTE format('DROP FUNCTION %s', r);
    END LOOP;
END $retour$;

-- Définitions d'avant le 059 (script 053), puis droit « reseaux » (script 055) et définitions du 058 qui en dépendent
\ir ../053_reseau_votes_plaintes_sanctions.sql
\ir ../055_droit_reseaux.sql
