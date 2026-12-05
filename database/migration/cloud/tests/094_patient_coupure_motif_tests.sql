-- =====================================================================
-- Tests du script 094 (coupure de l'interrupteur de Tracodex Qarib avec son motif) et de son retour, en transaction ANNULÉE, sur une base où les
-- scripts centraux jusqu'au 094 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/094_patient_coupure_motif_tests.sql
-- Motif obligatoire et fermé (avant le code), maintenance (les 5 cases restent, réouverture avec le code seulement), conformité (les 5 cases effacées,
-- tout à revérifier), inchangé sans code consommé, journal, session de l'éditeur seulement, droits, retour puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e941', 'Éditeur Coupure', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e941@exemple.invalid', 'tests 094');
    PERFORM cloud_compte_distant_creer('titulaire.t941', 'Titulaire Coupure', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't941@exemple.invalid', 'tests 094');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.e941', 'titulaire.t941');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('94', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'editeur.e941';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('95', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'titulaire.t941';

DO $$
DECLARE e text := repeat('94', 32); t text := repeat('95', 32); c64 text := repeat('c', 64); s text; refuse boolean := false; n bigint;
BEGIN
    -- Droits : écrans seulement, jamais PUBLIC ; éditeur seulement ; jeton inconnu refusé
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_patient_couper(text, text, text)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_ecran_patient_couper(text, text, text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_patient_couper(text, text, text)', 'EXECUTE'), 'droits';
    BEGIN PERFORM cloud_ecran_patient_couper(t, 'maintenance', c64); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'le titulaire est refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_patient_couper(repeat('0', 64), 'maintenance', c64); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'jeton inconnu refusé';

    -- Ouverture préalable : charte version 1, puis les cinq cases et le code
    s := pg_temp.code_action(e);
    ASSERT (SELECT version FROM cloud_ecran_patient_charte_publier(e, repeat('a', 30), repeat('b', 30), repeat('c', 30), false, s)) = 1, 'charte 1';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, s)) = 'ok', 'ouverture';
    ASSERT (SELECT active AND case_r1 AND case_r4 AND case_r7 AND case_juriste AND case_anpdp FROM patient_reglage_editeur), 'ouvert, cinq cases';

    -- Code exigé (aucun code en cours)
    ASSERT (SELECT statut FROM cloud_ecran_patient_couper(e, 'maintenance', NULL)) = 'aucun', 'code exigé';
    -- Motif obligatoire et fermé : refusé AVANT le code (aucun code consommé)
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_couper(e, NULL, s)) = 'format', 'motif absent';
    ASSERT (SELECT statut FROM cloud_ecran_patient_couper(e, '', s)) = 'format', 'motif vide';
    ASSERT (SELECT statut FROM cloud_ecran_patient_couper(e, 'autre', s)) = 'format', 'motif inconnu';
    ASSERT (SELECT active FROM patient_reglage_editeur), 'rien n''a changé';
    ASSERT (SELECT utilise_le IS NULL FROM code_second_facteur WHERE empreinte_code = s ORDER BY id DESC LIMIT 1), 'code non consommé par un refus de forme';

    -- Maintenance : coupée, les cinq cases restent
    ASSERT (SELECT statut FROM cloud_ecran_patient_couper(e, 'maintenance', s)) = 'ok', 'coupure pour maintenance';
    ASSERT (SELECT NOT active AND case_r1 AND case_r4 AND case_r7 AND case_juriste AND case_anpdp AND charte_version_exigee = 1 FROM patient_reglage_editeur), 'maintenance : cinq cases et charte gardées';
    ASSERT NOT cloud_patient_ouvert(), 'service fermé';
    -- Déjà coupée pour maintenance : inchangé, sans consommer de code
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_couper(e, 'maintenance', s)) = 'inchange', 'maintenance déjà coupée';
    ASSERT (SELECT utilise_le IS NULL FROM code_second_facteur WHERE empreinte_code = s ORDER BY id DESC LIMIT 1), 'inchangé : code non consommé';
    -- Réouverture avec le code seulement (les cinq cases déjà levées), sans recocher
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, s)) = 'ok', 'réouverture après maintenance';
    ASSERT cloud_patient_ouvert(), 'service rouvert';

    -- Conformité : coupée, les cinq cases effacées, tout à revérifier
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_couper(e, 'conformite', s)) = 'ok', 'coupure pour conformité';
    ASSERT (SELECT NOT active AND NOT case_r1 AND NOT case_r4 AND NOT case_r7 AND NOT case_juriste AND NOT case_anpdp AND charte_version_exigee = 1 FROM patient_reglage_editeur), 'conformité : cinq cases effacées, charte gardée';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, false, s)) = 'conditions', 'réouverture : cases à relever';
    ASSERT (SELECT statut FROM cloud_ecran_patient_couper(e, 'conformite', s)) = 'inchange', 'conformité déjà coupée et cases déjà effacées';
    -- Coupée pour maintenance puis passée en conformité : les cases s'effacent (ce n'est pas « inchangé »)
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, s)) = 'ok', 'réouverture complète';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_couper(e, 'maintenance', s)) = 'ok', 'maintenance';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_couper(e, 'conformite', s)) = 'ok', 'maintenance puis conformité';
    ASSERT (SELECT NOT (case_r1 OR case_r4 OR case_r7 OR case_juriste OR case_anpdp) FROM patient_reglage_editeur), 'conformité après maintenance : cases effacées';

    -- Journal : le motif est noté (écrans et sécurité), jamais d'autre donnée
    SELECT count(*) INTO n FROM journal_acces_distant WHERE evenement = 'patient_interrupteur' AND objet = 'desactive:maintenance';
    ASSERT n >= 2, 'journal des écrans : coupure pour maintenance';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'patient_interrupteur' AND objet = 'desactive:conformite'), 'journal des écrans : coupure pour conformité';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'patient_interrupteur' AND resultat = 'refus' AND objet = 'coupure:format'), 'journal : refus de forme';
END $$;

-- ---- Retour arrière du 094 puis aller de nouveau ----
\ir ../retour/094_patient_coupure_motif_retour.sql
\ir ../retour/094_patient_coupure_motif_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_ecran_patient_couper(text,text,text)') IS NULL, 'retour : fonction retirée';
    ASSERT to_regprocedure('public.cloud_ecran_patient_regler(text,boolean,boolean,boolean,boolean,boolean,boolean,text)') IS NOT NULL, 'retour : le 091 reste';
END $$;
\ir ../094_patient_coupure_motif.sql
\ir ../094_patient_coupure_motif.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_ecran_patient_couper(text,text,text)') IS NOT NULL
           AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_patient_couper(text, text, text)', 'EXECUTE'), 'aller de nouveau : fonction et droit';
END $$;

\echo 'Tests 094 : tous réussis (transaction annulée)'
ROLLBACK;
