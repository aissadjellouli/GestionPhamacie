-- =====================================================================
-- Tests du script 065 (statut « autre_action » des codes de second facteur), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/065_code_autre_action_tests.sql
-- Droits (écrans seulement), action notée à la demande du code, code d'une autre action refusé avec le statut « autre_action » et
-- essai compté (5 au plus), bon code de la bonne action accepté, étiquette mensongère sans effet, forme sans étiquette inchangée,
-- connexion inchangée, journal des accès sans le code ni son empreinte.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_code_avec_action(text, text, text, text, text)', 'EXECUTE'), 'écrans : nouvelle fonction';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_code_avec_action(text, text, text, text, text)', 'EXECUTE'), 'rien pour PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_code_avec_action(text, text, text, text, text)', 'EXECUTE'), 'API : rien';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_controler_code(bigint, text, text)', 'EXECUTE'), 'contrôle toujours réservé';
    ASSERT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_code_second_facteur_action'), 'contrainte de forme de l''action';
    ASSERT (SELECT p.prosecdef FROM pg_proc p WHERE p.proname = 'cloud_ecran_code_avec_action'), 'SECURITY DEFINER';
    ASSERT (SELECT p.proconfig::text FROM pg_proc p WHERE p.proname = 'cloud_ecran_code_avec_action') LIKE '%search_path=public, pg_temp%', 'search_path fixé';
END $$;

SELECT cloud_compte_distant_creer('titulaire.660', 'Titulaire 0660', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't660@exemple.invalid', 'tests 065') \g /dev/null
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant = 'titulaire.660';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('a', 64), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'titulaire.660';

-- Demande de code : l'action est notée (jamais le code) ; paramètres invalides refusés
DO $$ DECLARE r record; BEGIN
    SELECT * INTO r FROM cloud_ecran_code_avec_action(repeat('a', 64), 'action', repeat('1', 64), 'email', 'vote');
    ASSERT r.statut = 'envoye' AND r.email = 't660@exemple.invalid', 'code envoyé';
    ASSERT (SELECT action_code FROM code_second_facteur WHERE empreinte_code = repeat('1', 64)) = 'vote', 'action notée en clair';
    ASSERT (SELECT statut FROM cloud_ecran_code_avec_action(repeat('0', 64), 'action', repeat('2', 64), 'email', 'vote')) = 'session', 'sans session : statut du 037';
    ASSERT NOT EXISTS (SELECT 1 FROM code_second_facteur WHERE empreinte_code = repeat('2', 64)), 'sans session : aucun code';
    BEGIN PERFORM cloud_ecran_code_avec_action(repeat('a', 64), 'action', repeat('2', 64), 'email', NULL); RAISE EXCEPTION 'action absente acceptée';
    EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
    BEGIN PERFORM cloud_ecran_code_avec_action(repeat('a', 64), 'action', repeat('2', 64), 'email', 'Vote; DROP'); RAISE EXCEPTION 'action de forme libre acceptée';
    EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
    BEGIN PERFORM cloud_ecran_code_avec_action(repeat('a', 64), 'connexion', repeat('2', 64), 'email', 'vote'); RAISE EXCEPTION 'connexion avec action acceptée';
    EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
    BEGIN
        UPDATE code_second_facteur SET action_code = 'AUTRE ACTION' WHERE empreinte_code = repeat('1', 64);
        RAISE EXCEPTION 'contrainte de forme non appliquée';
    EXCEPTION WHEN check_violation THEN NULL; END;
END $$;

-- Code d'une autre action : refusé, essai compté, 5 essais au plus (au 5e : épuisé), le bon code n'est plus accepté
DO $$ DECLARE s bigint := (SELECT id FROM session_distante WHERE empreinte_jeton = repeat('a', 64)); BEGIN
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('1', 64) || ':plainte') = 'autre_action', 'même bonne empreinte, autre action : autre_action';
    ASSERT (SELECT essais FROM code_second_facteur WHERE empreinte_code = repeat('1', 64)) = 1, 'essai compté';
    ASSERT (SELECT utilise_le FROM code_second_facteur WHERE empreinte_code = repeat('1', 64)) IS NULL, 'code non consommé';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('9', 64) || ':plainte') = 'autre_action', 'autre action avec une autre empreinte : autre_action';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('1', 64) || ':reseau') = 'autre_action', '3e essai';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('1', 64) || ':reseau') = 'autre_action', '4e essai';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('1', 64) || ':reseau') = 'epuise', '5e essai : épuisé';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('1', 64) || ':vote') = 'epuise', 'épuisé : même le bon code est refusé';
    ASSERT (SELECT essais FROM code_second_facteur WHERE empreinte_code = repeat('1', 64)) = 5, 'jamais plus de 5 essais';
END $$;

-- Nouveau code : bonne action (empreinte étiquetée) acceptée et consommée ; étiquette mensongère ; faux
DO $$ DECLARE s bigint := (SELECT id FROM session_distante WHERE empreinte_jeton = repeat('a', 64)); BEGIN
    PERFORM cloud_ecran_code_avec_action(repeat('a', 64), 'action', repeat('3', 64), 'email', 'vote');
    ASSERT (SELECT count(*) FROM code_second_facteur WHERE session_id = s AND annule_le IS NULL AND utilise_le IS NULL AND essais = 0) = 1, 'un code en cours';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('4', 64) || ':vote') = 'faux', 'bonne action, mauvais code : faux';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('3', 64) || ':plainte') = 'autre_action', 'étiquette d''une autre action : autre_action';
    ASSERT cloud_ecran_controler_code(s, 'action', NULL) = 'faux', 'code absent ou mal formé : faux';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('3', 64) || ':vote') = 'ok', 'bonne action, bon code : ok';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('3', 64) || ':vote') = 'aucun', 'usage unique';
    ASSERT (SELECT essais FROM code_second_facteur WHERE empreinte_code = repeat('3', 64)) = 3, 'faux, autre_action et absent comptés';
END $$;

-- Forme sans étiquette (appelants d'avant) et code sans action (antérieur au script) : comportement d'avant
INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
SELECT s.compte_id, s.id, 'action', repeat('5', 64), 'email', now() + interval '5 minutes' FROM session_distante s WHERE s.empreinte_jeton = repeat('a', 64);
DO $$ DECLARE s bigint := (SELECT id FROM session_distante WHERE empreinte_jeton = repeat('a', 64)); BEGIN
    ASSERT (SELECT action_code FROM code_second_facteur WHERE empreinte_code = repeat('5', 64)) IS NULL, 'code antérieur : action inconnue';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('6', 64)) = 'faux', 'sans étiquette, faux';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('6', 64) || ':vote') = 'faux', 'action du code inconnue : jamais autre_action';
    ASSERT cloud_ecran_controler_code(s, 'action', repeat('5', 64)) = 'ok', 'sans étiquette, bon code : ok';
END $$;

-- Le journal des accès garde les refus sans le code ni l'empreinte ; chaîne intacte
DO $$ BEGIN
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'code_faux' AND objet = 'action:autre_action'), 'autre_action journalisé';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'code_faux' AND objet = 'action'), 'faux journalisé comme avant';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_acces_distant WHERE objet ~ '[0-9a-f]{20}'), 'jamais d''empreinte dans le journal';
    ASSERT (SELECT premiere_rupture FROM cloud_ecran_verifier_journal_acces()) IS NULL, 'chaîne du journal intacte';
END $$;

-- Connexion : empreinte sans étiquette, comportement inchangé (code faux compté, bon code accepté)
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('b', 64), c.id, 'code', now() + interval '10 minutes' FROM compte_distant c WHERE c.identifiant = 'titulaire.660';
DO $$ DECLARE r record; s bigint := (SELECT id FROM session_distante WHERE empreinte_jeton = repeat('b', 64)); BEGIN
    SELECT * INTO r FROM cloud_ecran_code_avec_action(repeat('b', 64), 'connexion', repeat('7', 64), 'email', NULL);
    ASSERT r.statut = 'envoye', 'code de connexion envoyé';
    ASSERT (SELECT action_code FROM code_second_facteur WHERE empreinte_code = repeat('7', 64)) IS NULL, 'connexion : aucune action notée';
    ASSERT cloud_ecran_controler_code(s, 'connexion', repeat('8', 64)) = 'faux', 'connexion : faux';
    ASSERT cloud_ecran_controler_code(s, 'connexion', repeat('7', 64)) = 'ok', 'connexion : ok';
END $$;

ROLLBACK;
\echo '065 : tous réussis'
