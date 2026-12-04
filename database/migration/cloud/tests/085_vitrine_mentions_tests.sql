-- =====================================================================
-- Tests du script 085 (Tracodex Qarib, chantier « Mentions légales ») et de son retour, en transaction ANNULÉE, sur une base où les scripts
-- centraux jusqu'au 085 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/085_vitrine_mentions_tests.sql
-- Aucune valeur posée par le script (tout vide) ; éditeur seulement (titulaire et jeton inconnu refusés) ; droits (écrans, jamais l'API ni PUBLIC) ;
-- contrôles de forme AVANT le code (clé inconnue, texte trop long, balise, saut de ligne, courriel sans @, journal hors bornes, inchangé) ; code exigé ;
-- réglage enregistré (espaces réduits, vide = NULL) et journalisé sans les valeurs ; instantané : LISTE FERMÉE des clés de « mentions », null si vide ;
-- retour arrière (fonction du 080 rétablie : plus de « mentions ») puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE FUNCTION pg_temp.cles(j jsonb) RETURNS text LANGUAGE sql AS $$ SELECT string_agg(k, ',' ORDER BY k COLLATE "C") FROM jsonb_object_keys(j) k $$;
CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.sans_code(p_jeton text) RETURNS void LANGUAGE sql AS $$
    UPDATE code_second_facteur k SET annule_le = now() FROM session_distante s
    WHERE s.id = k.session_id AND s.empreinte_jeton = p_jeton AND k.utilise_le IS NULL AND k.annule_le IS NULL;
$$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e851', 'Éditeur 0851', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e851@exemple.invalid', 'tests 085');
    PERFORM cloud_compte_distant_creer('titulaire.t851', 'Titulaire 0851', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't851@exemple.invalid', 'tests 085');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT x.jeton, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES ('editeur.e851', repeat('5e', 32)), ('titulaire.t851', repeat('5b', 32))) x(identifiant, jeton) JOIN compte_distant c ON c.identifiant = x.identifiant;

DO $$
DECLARE e text := repeat('5e', 32); t text := repeat('5b', 32); refuse boolean := false; d vitrine_mentions; j jsonb; c64 text := repeat('c', 64);
        ok jsonb := jsonb_build_object('ed_raison_sociale', 'Éditeur d''essai (fictif)', 'ed_courriel', 'contact@exemple.dz (fictif)', 'heb_nom', 'Hébergeur d''essai (fictif)', 'journal_jours', '30');
BEGIN
    -- Aucune valeur posée par le script (jamais de donnée fictive en mise en production)
    SELECT * INTO d FROM vitrine_mentions WHERE id = 1;
    ASSERT d.id = 1 AND d.ed_raison_sociale IS NULL AND d.ed_forme_juridique IS NULL AND d.ed_adresse IS NULL AND d.ed_rc IS NULL AND d.ed_nif IS NULL
           AND d.ed_directeur IS NULL AND d.ed_telephone IS NULL AND d.ed_courriel IS NULL AND d.heb_nom IS NULL AND d.heb_adresse IS NULL AND d.heb_telephone IS NULL
           AND d.droits_adresse IS NULL AND d.droits_courriel IS NULL AND d.journal_proxy_jours IS NULL AND d.modifie_par IS NULL, 'script : aucune valeur posée';
    ASSERT (SELECT count(*) FROM vitrine_mentions) = 1, 'une seule ligne';

    -- Éditeur seulement
    BEGIN PERFORM cloud_ecran_vitrine_mentions(t); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'lecture : le titulaire est refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_mentions_regler(t, ok, c64); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'réglage : le titulaire est refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_mentions(repeat('0', 64)); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'lecture : jeton inconnu refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_mentions_regler(repeat('0', 64), ok, c64); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'réglage : jeton inconnu refusé';

    -- Droits
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_mentions(text)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_mentions_regler(text, jsonb, text)', 'EXECUTE'), 'écrans pour l''éditeur';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_vitrine_mentions(text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_vitrine_mentions_regler(text, jsonb, text)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_ecran_vitrine_mentions(text)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_ecran_vitrine_mentions_regler(text, jsonb, text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_vitrine_mention_normaliser(text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_mention_normaliser(text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_vitrine_mention_valide(text, int, boolean)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_vitrine_mention_valide(text, int, boolean)', 'EXECUTE'), 'ni l''API ni PUBLIC';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'vitrine_mentions', 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', 'vitrine_mentions', 'SELECT')
           AND NOT has_table_privilege('public', 'vitrine_mentions', 'SELECT'), 'aucun droit direct sur la table';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_instantane()', 'EXECUTE'), 'instantané : droit de l''API conservé';

    -- Contrôles de forme AVANT le code
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, NULL, c64)) = 'format', 'valeurs absentes';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, '[]'::jsonb, c64)) = 'format', 'valeurs : objet attendu';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, ok || '{"autre": "x"}', c64)) = 'format', 'clé inconnue refusée (liste fermée)';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('ed_raison_sociale', repeat('x', 121)), c64)) = 'editeur', 'raison sociale trop longue';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('ed_adresse', repeat('x', 301)), c64)) = 'editeur', 'adresse trop longue';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('ed_rc', '<b>16/00</b>'), c64)) = 'editeur', 'balise refusée';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('ed_directeur', 'a' || chr(8238) || 'b'), c64)) = 'editeur', 'inversion de sens refusée';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('ed_telephone', 'a' || chr(1)), c64)) = 'editeur', 'caractère de contrôle refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('heb_nom', repeat('x', 121)), c64)) = 'hebergeur', 'hébergeur : nom trop long';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('heb_telephone', '<0>'), c64)) = 'hebergeur', 'hébergeur : balise';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('droits_adresse', repeat('x', 301)), c64)) = 'droits', 'droits : adresse trop longue';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('ed_courriel', 'sans-arobase'), c64)) = 'courriel', 'courriel sans @';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('droits_courriel', '@exemple.dz'), c64)) = 'courriel', 'courriel commençant par @';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('droits_courriel', 'droits@'), c64)) = 'courriel', 'courriel finissant par @';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('journal_jours', '0'), c64)) = 'journal', 'journal : 0 refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('journal_jours', '3651'), c64)) = 'journal', 'journal : 3651 refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('journal_jours', 'abc'), c64)) = 'journal', 'journal : texte refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, jsonb_build_object('journal_jours', '-5'), c64)) = 'journal', 'journal : négatif refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, '{}'::jsonb, c64)) = 'inchange', 'tout vide et rien d''enregistré : inchangé (aucun code consommé)';
    ASSERT (SELECT ed_raison_sociale IS NULL AND journal_proxy_jours IS NULL FROM vitrine_mentions), 'rien d''enregistré après les refus de forme';

    -- Code de confirmation
    PERFORM pg_temp.sans_code(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, ok, repeat('d', 64))) = 'aucun', 'code exigé (aucun code demandé)';
    PERFORM pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, ok, repeat('f', 64))) = 'faux', 'code faux refusé';
    ASSERT (SELECT ed_raison_sociale IS NULL FROM vitrine_mentions), 'rien d''enregistré après les refus du code';
    ASSERT (SELECT count(*) FROM journal_acces_distant WHERE evenement = 'vitrine_mentions' AND resultat = 'refus') >= 18, 'refus notés au journal des accès';

    -- Réglage : espaces réduits, vide = NULL, journal en nombre
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, ok || '{"ed_rc": "  16/00-0000000   B 26 (fictif) ", "ed_nif": "   "}', pg_temp.code_action(e))) = 'ok', 'réglage accepté';
    SELECT * INTO d FROM vitrine_mentions WHERE id = 1;
    ASSERT d.ed_raison_sociale = 'Éditeur d''essai (fictif)' AND d.ed_rc = '16/00-0000000 B 26 (fictif)' AND d.ed_nif IS NULL AND d.ed_courriel = 'contact@exemple.dz (fictif)'
           AND d.heb_nom = 'Hébergeur d''essai (fictif)' AND d.heb_adresse IS NULL AND d.journal_proxy_jours = 30 AND d.modifie_par IS NOT NULL, 'valeurs enregistrées normalisées';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'vitrine_mentions' AND resultat = 'ok'), 'réglage au journal des accès';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'vitrine_mentions' AND detail LIKE '%5 champs renseignés sur 14%'), 'réglage au journal de sécurité (nombre de champs)';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'vitrine_mentions' AND (detail LIKE '%exemple.dz%' OR detail LIKE '%Éditeur%')), 'aucune valeur saisie au journal';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, ok || '{"ed_rc": "16/00-0000000 B 26 (fictif)"}', c64)) = 'inchange', 'même réglage : inchangé';
    ASSERT (SELECT r.ed_rc = '16/00-0000000 B 26 (fictif)' AND r.journal_proxy_jours = 30 AND r.modifie_par IS NOT NULL FROM cloud_ecran_vitrine_mentions(e) r), 'lecture de l''éditeur';
    -- Vider un champ : accepté
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_mentions_regler(e, ok, pg_temp.code_action(e))) = 'ok', 'champ vidé : accepté';
    ASSERT (SELECT ed_rc IS NULL FROM vitrine_mentions), 'champ vidé';
    PERFORM cloud_ecran_vitrine_mentions_regler(e, ok || '{"droits_adresse": "00, rue de l''Exemple, Hydra 16035, Alger (fictif)", "droits_courriel": "droits@exemple.dz (fictif)"}', pg_temp.code_action(e));

    -- Instantané : LISTE FERMÉE des clés de « mentions »
    j := cloud_vitrine_instantane();
    ASSERT pg_temp.cles(j) = 'etat,feries,format,fuseau,gardes,genereLe,mentions,numero,officines,referentiel', 'clés du niveau supérieur : liste fermée avec mentions';
    ASSERT pg_temp.cles(j -> 'mentions') = 'droits,editeur,hebergeur,journalProxyJours', 'clés des mentions';
    ASSERT pg_temp.cles(j -> 'mentions' -> 'editeur') = 'adresse,courriel,directeur,formeJuridique,nif,raisonSociale,rc,telephone', 'clés de l''éditeur';
    ASSERT pg_temp.cles(j -> 'mentions' -> 'hebergeur') = 'adresse,nom,telephone', 'clés de l''hébergeur';
    ASSERT pg_temp.cles(j -> 'mentions' -> 'droits') = 'adresse,courriel', 'clés des droits';
    ASSERT j -> 'mentions' -> 'editeur' ->> 'raisonSociale' = 'Éditeur d''essai (fictif)' AND (j -> 'mentions' -> 'journalProxyJours')::int = 30
           AND jsonb_typeof(j -> 'mentions' -> 'editeur' -> 'nif') = 'null' AND jsonb_typeof(j -> 'mentions' -> 'journalProxyJours') = 'number'
           AND j -> 'mentions' -> 'droits' ->> 'courriel' = 'droits@exemple.dz (fictif)', 'valeurs de l''instantané, null si vide';
END $$;

-- ---- Instantané sans aucune valeur : tout à null ----
DO $$
DECLARE j jsonb;
BEGIN
    UPDATE vitrine_mentions SET ed_raison_sociale = NULL, ed_courriel = NULL, heb_nom = NULL, droits_adresse = NULL, droits_courriel = NULL, journal_proxy_jours = NULL;
    j := cloud_vitrine_instantane() -> 'mentions';
    ASSERT (SELECT count(*) FROM jsonb_path_query(j, '$.**') x WHERE jsonb_typeof(x) NOT IN ('null', 'object')) = 0, 'mentions vides : toutes les valeurs à null';
    DELETE FROM vitrine_mentions;
    j := cloud_vitrine_instantane() -> 'mentions';
    ASSERT jsonb_typeof(j -> 'editeur' -> 'rc') = 'null' AND jsonb_typeof(j -> 'journalProxyJours') = 'null', 'ligne absente : mentions à null, instantané jamais en échec';
    INSERT INTO vitrine_mentions (id) VALUES (1);
END $$;

-- ---- Rejeu et retour arrière ----
\ir ../085_vitrine_mentions.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM vitrine_mentions) = 1, 'rejeu : une ligne';
END $$;
\ir ../retour/085_vitrine_mentions_retour.sql
\ir ../retour/085_vitrine_mentions_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.vitrine_mentions') IS NULL AND to_regprocedure('public.cloud_ecran_vitrine_mentions(text)') IS NULL
           AND to_regprocedure('public.cloud_ecran_vitrine_mentions_regler(text,jsonb,text)') IS NULL
           AND to_regprocedure('public.cloud_vitrine_mention_normaliser(text)') IS NULL AND to_regprocedure('public.cloud_vitrine_mention_valide(text,integer,boolean)') IS NULL, 'retour : table et fonctions retirées';
    ASSERT NOT (cloud_vitrine_instantane() ? 'mentions'), 'retour : instantané du 080 (sans mentions)';
    ASSERT to_regclass('public.vitrine_diffusion') IS NOT NULL AND has_function_privilege('pharma_cloud_api', 'cloud_vitrine_instantane()', 'EXECUTE'), 'retour : 084 et droits de l''API intacts';
END $$;
\ir ../085_vitrine_mentions.sql
DO $$ BEGIN
    ASSERT (SELECT ed_raison_sociale IS NULL AND journal_proxy_jours IS NULL FROM vitrine_mentions) AND (cloud_vitrine_instantane() ? 'mentions')
           AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_mentions(text)', 'EXECUTE'), 'aller après retour : ligne vide, mentions rendues, droits rendus';
END $$;

\echo 'Tests 085 : tous réussis (transaction annulée)'
ROLLBACK;
