-- =====================================================================
-- Tests du script 088 (Tracodex Qarib : alerte de publication, bascule sur la clé de secours) et de son retour,
-- en transaction ANNULÉE, sur une base où les scripts centraux jusqu'au 088 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/088_vitrine_alerte_cle_secours_tests.sql
-- Défauts (aucune alerte) ; droits (API : pouls et e-mail ; écrans : tuile ; console : promotion ; ni PUBLIC) ; alerte : interrupteur coupé =
-- jamais, succès récent = jamais, 30 minutes sans succès avec dernier essai en échec = « echec », API muette = « arret », battement normal
-- (succès vieux de 45 minutes, dernier essai réussi) = pas d'alerte ; e-mail : une fois, pas de répétition, rappel après 6 heures, nouvelle alerte
-- immédiate (sauf e-mail de moins de 30 minutes), échec d'envoi retenté après 15 minutes, adresses des éditeurs actifs seulement ; tuile de l'éditeur ;
-- promotion de la clé de secours (confirmation exigée, ancienne principale retirée, secours libre) ; retour puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e881', 'Éditeur 0881', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e881@exemple.invalid', 'tests 088');
    PERFORM cloud_compte_distant_creer('editeur.e882', 'Éditeur 0882', 'editeur', '$2a$12$' || repeat('f', 53), NULL, 'e882@exemple.invalid', 'tests 088');
    PERFORM cloud_compte_distant_creer('titulaire.t881', 'Titulaire 0881', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't881@exemple.invalid', 'tests 088');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT x.jeton, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES ('editeur.e881', repeat('8e', 32)), ('titulaire.t881', repeat('8b', 32))) x(identifiant, jeton) JOIN compte_distant c ON c.identifiant = x.identifiant;

DO $$
DECLARE t0 timestamptz := now(); r record; refuse boolean := false; n bigint; h text := repeat('8', 64); fin timestamptz;
BEGIN
    -- Défauts
    ASSERT (SELECT publication_active = false AND pouls_le IS NULL AND alerte_depuis IS NULL AND courriel_le IS NULL FROM vitrine_alerte WHERE id = 1), 'défauts';
    ASSERT (SELECT count(*) FROM vitrine_alerte) = 1, 'une seule ligne';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'vitrine_alerte', 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', 'vitrine_alerte', 'SELECT')
           AND NOT has_table_privilege('public', 'vitrine_alerte', 'SELECT'), 'aucun droit direct sur la table';

    -- Droits des fonctions
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_alerte_pouls(boolean)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_api', 'cloud_vitrine_alerte_courriel_noter(boolean)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_alerte(text)', 'EXECUTE'), 'API : pouls et e-mail ; écrans : tuile';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_vitrine_alerte_pouls(boolean)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_vitrine_alerte(text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_alerte_pouls_a(boolean, timestamptz)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_alerte_calculer(timestamptz)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_cle_promouvoir(text, text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_vitrine_cle_promouvoir(text, text)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_vitrine_alerte_pouls(boolean)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_vitrine_cle_promouvoir(text, text)', 'EXECUTE'), 'ni l''autre rôle ni PUBLIC ; promotion pour le propriétaire seulement';

    -- Interrupteur coupé : jamais d'alerte, même sans envoi depuis longtemps
    n := cloud_vitrine_numero_suivant();
    PERFORM cloud_vitrine_envoi_noter(n, t0, h, 'ouverte', 1, 1, 100, 'echec', NULL, 10);
    SELECT * INTO r FROM cloud_vitrine_alerte_calculer(t0 + interval '5 hours');
    ASSERT NOT r.alerte AND r.cause IS NULL, 'interrupteur coupé : aucune alerte';

    -- Interrupteur ouvert à t0, dernier essai en échec, aucun succès : pas d'alerte avant 30 minutes, alerte « echec » après
    UPDATE vitrine_reglage SET active = true, conditions_levees = true, active_le = t0 WHERE id = 1;
    SELECT * INTO r FROM cloud_vitrine_alerte_calculer(t0 + interval '29 minutes');
    ASSERT NOT r.alerte, 'ouvert depuis 29 minutes : pas encore d''alerte';
    SELECT * INTO r FROM cloud_vitrine_alerte_calculer(t0 + interval '31 minutes');
    ASSERT r.alerte AND r.cause = 'echec' AND r.dernier_succes_le IS NULL, 'ouvert depuis 31 minutes, essai en échec, aucun succès : alerte « echec »';

    -- Un succès à t0 + 20 min repousse l'alerte ; battement normal : succès vieux de 45 minutes et dernier essai réussi = pas d'alerte
    PERFORM cloud_vitrine_envoi_noter(n, t0, h, 'ouverte', 1, 1, 100, 'applique', 200, 10);
    SELECT * INTO r FROM cloud_vitrine_alerte_calculer(t0 + interval '31 minutes');
    ASSERT NOT r.alerte AND r.dernier_succes_le IS NOT NULL, 'dernier essai réussi : pas d''alerte (le battement est horaire)';
    fin := (SELECT max(le) FROM vitrine_envoi_essai WHERE resultat = 'applique');
    SELECT * INTO r FROM cloud_vitrine_alerte_calculer(fin + interval '45 minutes');
    ASSERT NOT r.alerte, '45 minutes sans succès avec un dernier essai réussi et une API vivante : pas d''alerte';
    PERFORM cloud_vitrine_envoi_noter(n, now(), h, 'ouverte', 1, 1, 100, 'refuse', 403, 10);
    SELECT * INTO r FROM cloud_vitrine_alerte_calculer(now() + interval '31 minutes');
    ASSERT r.alerte AND r.cause = 'echec' AND r.dernier_succes_le IS NOT NULL, 'dernier essai refusé et dernier succès vieux de plus de 30 minutes : alerte';
    SELECT * INTO r FROM cloud_vitrine_alerte_calculer(now() + interval '10 minutes');
    ASSERT NOT r.alerte, 'dernier succès récent : pas d''alerte même avec un essai refusé';
END $$;

-- ---- Pouls et e-mail : une fois, rappel après 6 heures, nouvelle alerte, échec d'envoi ----
DO $$
DECLARE r record; t0 timestamptz := now() + interval '2 hours'; n bigint; h text := repeat('9', 64); le_succes timestamptz;
BEGIN
    -- Nettoyage de l'état du test précédent : un seul essai en échec, ancien
    n := cloud_vitrine_numero_suivant();
    PERFORM cloud_vitrine_envoi_noter(n, now(), h, 'ouverte', 1, 1, 100, 'echec', 503, 10);
    le_succes := (SELECT max(le) FROM vitrine_envoi_essai WHERE resultat = 'applique');
    -- Le pouls dans 1 heure : succès vieux de plus de 30 minutes, dernier essai en échec : alerte, e-mail à envoyer aux deux éditeurs seulement
    SELECT * INTO r FROM cloud_vitrine_alerte_pouls_a(true, t0);
    ASSERT r.alerte AND r.cause = 'echec' AND r.a_notifier AND r.destinataires @> ARRAY['e881@exemple.invalid', 'e882@exemple.invalid'] AND NOT 't881@exemple.invalid' = ANY (r.destinataires),
           'alerte : e-mail à envoyer aux éditeurs actifs (pas au titulaire)';
    ASSERT (SELECT alerte_depuis = t0 AND publication_active FROM vitrine_alerte), 'début de l''alerte noté';
    -- Pas de nouvel e-mail tant que l'envoi n'est pas noté… mais un essai raté est retenté seulement après 15 minutes
    PERFORM cloud_vitrine_alerte_courriel_noter_a(false, t0);
    SELECT * INTO r FROM cloud_vitrine_alerte_pouls_a(true, t0 + interval '10 minutes');
    ASSERT r.alerte AND NOT r.a_notifier AND cardinality(r.destinataires) = 0, 'e-mail en échec : pas de nouvel essai avant 15 minutes';
    SELECT * INTO r FROM cloud_vitrine_alerte_pouls_a(true, t0 + interval '16 minutes');
    ASSERT r.alerte AND r.a_notifier, 'e-mail en échec : nouvel essai après 15 minutes';
    PERFORM cloud_vitrine_alerte_courriel_noter_a(true, t0 + interval '16 minutes');
    ASSERT (SELECT courriel_le = t0 + interval '16 minutes' FROM vitrine_alerte), 'e-mail envoyé noté';
    -- Une fois : aucun rappel pendant 6 heures
    SELECT * INTO r FROM cloud_vitrine_alerte_pouls_a(true, t0 + interval '3 hours');
    ASSERT r.alerte AND NOT r.a_notifier, 'pas de rappel avant 6 heures';
    SELECT * INTO r FROM cloud_vitrine_alerte_pouls_a(true, t0 + interval '16 minutes' + interval '5 hours 59 minutes');
    ASSERT r.alerte AND NOT r.a_notifier, 'pas de rappel à 5 h 59';
    SELECT * INTO r FROM cloud_vitrine_alerte_pouls_a(true, t0 + interval '16 minutes' + interval '6 hours 1 minute');
    ASSERT r.alerte AND r.a_notifier AND cardinality(r.destinataires) >= 2, 'rappel après 6 heures';
    PERFORM cloud_vitrine_alerte_courriel_noter_a(true, t0 + interval '16 minutes' + interval '6 hours 1 minute');
    -- Un succès met fin à l'alerte (fin de l'épisode)
    PERFORM cloud_vitrine_envoi_noter(n, now() + interval '8 hours', h, 'ouverte', 1, 1, 100, 'applique', 200, 10);
    SELECT * INTO r FROM cloud_vitrine_alerte_pouls_a(true, now() + interval '8 hours 1 minute');
    ASSERT NOT r.alerte AND NOT r.a_notifier AND (SELECT alerte_depuis IS NULL FROM vitrine_alerte), 'succès : alerte terminée';
    -- Nouvelle alerte peu après un e-mail (moins de 30 minutes) : retenue ; après 30 minutes : e-mail tout de suite
    UPDATE vitrine_alerte SET courriel_le = now() + interval '9 hours', courriel_essai_le = now() + interval '9 hours' WHERE id = 1;
    PERFORM cloud_vitrine_envoi_noter(n, now() + interval '9 hours', h, 'ouverte', 1, 1, 100, 'echec', NULL, 10);
    SELECT * INTO r FROM cloud_vitrine_alerte_pouls_a(true, now() + interval '9 hours 20 minutes');
    ASSERT r.alerte AND (SELECT alerte_depuis IS NOT NULL FROM vitrine_alerte), 'nouvelle alerte détectée';
    ASSERT NOT r.a_notifier, 'nouvelle alerte 20 minutes après le dernier e-mail : retenue (moins de 30 minutes)';
    SELECT * INTO r FROM cloud_vitrine_alerte_pouls_a(true, now() + interval '9 hours 31 minutes');
    ASSERT r.alerte AND r.a_notifier, 'même nouvelle alerte 31 minutes après le dernier e-mail : e-mail tout de suite, sans attendre 6 heures';
END $$;

-- ---- API muette (« arret ») ----
DO $$
DECLARE r record; t timestamptz := now() + interval '20 hours';
BEGIN
    UPDATE vitrine_alerte SET publication_active = true, pouls_le = t - interval '40 minutes', alerte_depuis = NULL, courriel_le = NULL, courriel_essai_le = NULL WHERE id = 1;
    -- Dernier essai réussi (fait ci-dessus : succès à +8 h), succès ancien, pouls vieux de 40 minutes, adresse réglée : alerte « arret »
    PERFORM cloud_vitrine_envoi_noter(cloud_vitrine_numero_suivant(), t - interval '2 hours', repeat('7', 64), 'ouverte', 1, 1, 100, 'applique', 200, 10);
    SELECT * INTO r FROM cloud_vitrine_alerte_calculer(t);
    ASSERT r.alerte AND r.cause = 'arret', 'API muette depuis 40 minutes avec une publication active : alerte « arret »';
    UPDATE vitrine_alerte SET publication_active = false WHERE id = 1;
    SELECT * INTO r FROM cloud_vitrine_alerte_calculer(t);
    ASSERT NOT r.alerte, 'publication inactive (adresse non réglée) : pas d''alerte « arret »';
    UPDATE vitrine_alerte SET publication_active = true, pouls_le = t - interval '5 minutes' WHERE id = 1;
    SELECT * INTO r FROM cloud_vitrine_alerte_calculer(t);
    ASSERT NOT r.alerte, 'pouls récent : pas d''alerte « arret »';
END $$;

-- ---- Tuile de l'éditeur ----
DO $$
DECLARE r record; refuse boolean := false;
BEGIN
    BEGIN PERFORM cloud_ecran_vitrine_alerte(repeat('8b', 32)); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'tuile : le titulaire est refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_alerte(repeat('0', 64)); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'tuile : jeton inconnu refusé';
    SELECT * INTO r FROM cloud_ecran_vitrine_alerte(repeat('8e', 32));
    ASSERT r.alerte IS NOT NULL AND r.dernier_succes_le IS NOT NULL, 'tuile : lecture de l''éditeur avec la date du dernier envoi réussi';
    UPDATE vitrine_reglage SET active = false, conditions_levees = false WHERE id = 1;
    SELECT * INTO r FROM cloud_ecran_vitrine_alerte(repeat('8e', 32));
    ASSERT NOT r.alerte AND r.depuis IS NULL, 'tuile : interrupteur coupé, aucune alerte';
END $$;

-- ---- Bascule sur la clé de secours ----
DO $$
DECLARE k1 text := 'MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEjHNSRMr1QLHDOGZMY3EWcCgEkyghMP1YiaLdgCK5OVgZLnCo0CGBdHBU7MTd20DcGRHGc4lx78kkuYB4qPjNxQ==';
        k2 text := 'MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEMNB8R3Qwxem1mp8KPerv2mVZj5duzlSKn6aI5GbRCTNBWEQ8UHBkb6FNyxSsefjp+NzzIZpJ1oceZaTg+oywjw==';
        k3 text := 'MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE0eOFPCW5KO3Hic2n9bhD5KHh5NjnEe2xVu0yJH36N4e8hJrBJEFAWVaxWFlG5jeLqBZXGNRkeEbIjQBHNg5G3g==';
        refuse boolean := false; v_id text; v_ancienne text;
BEGIN
    DELETE FROM vitrine_cle_publique;
    ASSERT cloud_vitrine_cle_enregistrer(k1, 'principale') = 'd1707077f8c245a7' AND cloud_vitrine_cle_enregistrer(k2, 'secours') = '4d1b52c5e0861140', 'clés posées';
    -- Refus : clé qui n'est pas la secours active ; mauvaise confirmation
    BEGIN PERFORM cloud_vitrine_cle_promouvoir('d1707077f8c245a7', 'd1707077f8c245a7'); EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'promotion : la principale n''est pas une clé de secours'; refuse := false;
    BEGIN PERFORM cloud_vitrine_cle_promouvoir('4d1b52c5e0861140', 'mauvaise'); EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'promotion : confirmation fausse refusée'; refuse := false;
    BEGIN PERFORM cloud_vitrine_cle_promouvoir('4d1b52c5e0861140', NULL); EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'promotion : confirmation absente refusée'; refuse := false;
    ASSERT (SELECT count(*) FROM vitrine_cle_publique WHERE retiree_le IS NULL AND role = 'principale' AND cle_id = 'd1707077f8c245a7') = 1, 'rien changé après les refus';
    -- Promotion
    v_ancienne := cloud_vitrine_cle_promouvoir('4d1b52c5e0861140', 'd1707077f8c245a7');
    ASSERT v_ancienne = 'd1707077f8c245a7', 'ancienne principale rendue';
    ASSERT (SELECT role = 'principale' AND retiree_le IS NULL FROM vitrine_cle_publique WHERE cle_id = '4d1b52c5e0861140'), 'la secours est devenue principale';
    ASSERT (SELECT retiree_le IS NOT NULL FROM vitrine_cle_publique WHERE cle_id = 'd1707077f8c245a7'), 'l''ancienne principale est retirée';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'vitrine_cle_promue' AND detail LIKE '%4d1b52c5e0861140%' AND detail LIKE '%d1707077f8c245a7%'), 'promotion au journal de sécurité';
    -- L'ancienne clé ne se réutilise jamais ; l'emplacement « secours » est libre pour une nouvelle clé
    BEGIN PERFORM cloud_vitrine_cle_enregistrer(k1, 'secours'); EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'une clé retirée ne se réutilise pas'; refuse := false;
    v_id := cloud_vitrine_cle_enregistrer(k3, 'secours');
    ASSERT v_id = left(encode(sha256(decode(k3, 'base64')), 'hex'), 16) AND (SELECT role FROM vitrine_cle_publique WHERE cle_id = v_id) = 'secours', 'nouvelle clé de secours enregistrée';
    -- Sans principale active (déjà retirée) : confirmation « aucune »
    PERFORM cloud_vitrine_cle_retirer('4d1b52c5e0861140');
    ASSERT cloud_vitrine_cle_promouvoir(v_id, 'aucune') = 'aucune', 'sans principale active : confirmation « aucune »';
    ASSERT (SELECT role FROM vitrine_cle_publique WHERE cle_id = v_id) = 'principale', 'la nouvelle secours est devenue principale';
END $$;

-- ---- Rejeu et retour arrière ----
\ir ../088_vitrine_alerte_cle_secours.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM vitrine_alerte) = 1, 'rejeu : une seule ligne, état gardé';
END $$;
\ir ../retour/088_vitrine_alerte_cle_secours_retour.sql
\ir ../retour/088_vitrine_alerte_cle_secours_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.vitrine_alerte') IS NULL AND to_regprocedure('public.cloud_vitrine_alerte_pouls(boolean)') IS NULL
           AND to_regprocedure('public.cloud_ecran_vitrine_alerte(text)') IS NULL AND to_regprocedure('public.cloud_vitrine_cle_promouvoir(text,text)') IS NULL
           AND to_regprocedure('public.cloud_vitrine_alerte_calculer(timestamptz)') IS NULL, 'retour : table et fonctions retirées';
    ASSERT to_regprocedure('public.cloud_vitrine_cle_enregistrer(text,text)') IS NOT NULL AND to_regprocedure('public.cloud_ecran_vitrine_etat(text)') IS NOT NULL, 'retour : fonctions du 080 intactes';
END $$;
\ir ../088_vitrine_alerte_cle_secours.sql
DO $$ BEGIN
    ASSERT (SELECT publication_active = false AND courriel_le IS NULL FROM vitrine_alerte) AND has_function_privilege('pharma_cloud_api', 'cloud_vitrine_alerte_pouls(boolean)', 'EXECUTE'),
           'aller après retour : ligne par défaut et droits rendus';
END $$;

\echo 'Tests 088 : tous réussis (transaction annulée)'
ROLLBACK;
