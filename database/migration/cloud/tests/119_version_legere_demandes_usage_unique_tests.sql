-- =====================================================================
-- Tests du script 119 (premières demandes : usage unique tenu par l'état du lien, caractères de contrôle indépendants de la locale) et de
-- son retour, en transaction ANNULÉE, sur une base où les scripts centraux jusqu'au 119 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/119_version_legere_demandes_usage_unique_tests.sql
-- Droits ; U+0080 à U+009F refusés, U+2028 et U+2029 admis (même règle que .NET), quelle que soit la locale ; lien « utilise » refusé après
-- l'effacement de la demande (nouvelle demande et élément relivré) ; retour.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.session(p_identifiant text, p_jeton text) RETURNS void LANGUAGE sql AS $$
    UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant = p_identifiant;
    INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
    SELECT p_jeton, c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = p_identifiant;
$$;
CREATE FUNCTION pg_temp.enveloppe(p_cle text, p_taille int) RETURNS bytea LANGUAGE sql AS $$
    SELECT '\x01'::bytea || decode(p_cle, 'hex') || decode(repeat('ab', p_taille - 9), 'hex');
$$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e119', 'Éditeur 119', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e119@exemple.invalid', 'tests 119');
END $$;
SELECT pg_temp.session('editeur.e119', repeat('e9', 32));

DO $$
DECLARE ee text := repeat('e9', 32); w text; c int; cle text; l1 uuid; env bytea; champs jsonb; d uuid;
        fn text := 'cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz)';
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;
    ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
           AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'relais seulement (9 arguments)';

    -- ---- Caractères de contrôle : plages exactes de Cc ----
    ASSERT NOT cloud_texte_sans_invisibles('a' || chr(9) || 'b') AND NOT cloud_texte_sans_invisibles('a' || chr(127))
           AND NOT cloud_texte_sans_invisibles('a' || chr(133) || 'b') AND NOT cloud_texte_sans_invisibles('a' || chr(159)), 'tabulation, U+007F, U+0085, U+009F refusés';
    ASSERT cloud_texte_sans_invisibles('a' || chr(8232) || 'b') AND cloud_texte_sans_invisibles('a' || chr(8233) || 'b')
           AND cloud_texte_sans_invisibles('a' || chr(160) || 'b'), 'U+2028, U+2029 (Zl, Zp) et U+00A0 admis, comme en .NET';
    ASSERT NOT cloud_texte_sans_invisibles('Pharmacie ' || chr(8238) || 'lemA') AND NOT cloud_texte_sans_invisibles('a' || chr(173)), 'Cf toujours refusés';
    ASSERT cloud_texte_sans_invisibles('صيدلية الأمل'), 'arabe admis';

    -- ---- Usage unique après effacement ----
    SELECT k.cle_id INTO cle FROM cloud_admin_demande_cle_active() k;
    IF cle IS NULL THEN cle := 'abcdef0123456789'; PERFORM cloud_admin_demande_cle_enregistrer(cle, repeat('A', 87)); END IF;
    SELECT y.lien INTO l1 FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'a119@exemple.dz', gen_random_uuid(), repeat('1', 63) || '9', repeat('2', 64), 'a***@exemple.dz') y;
    ASSERT l1 IS NOT NULL, 'lien créé';
    env := pg_temp.enveloppe(cle, 2000);
    champs := jsonb_build_object('officineNom', 'Pharmacie Essai', 'adresse', '1 rue des Essais', 'wilayaCode', w, 'communeId', c, 'telephone', '0550000119',
        'titulaireNom', 'Titulaire Demande', 'pieceNature', 'agrement', 'pieceNumero', 'AG-D-119');
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l1, 'legere', champs || jsonb_build_object('adresse', '1 rue' || chr(133) || ' des Essais'), 'v1', cle, env,
        encode(sha256(env), 'hex'), now()) = 'format', 'adresse avec U+0085 refusée';
    d := gen_random_uuid();
    ASSERT cloud_patient_demande_recevoir(d, l1, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex'), now()) = 'ok', 'demande reçue';
    ASSERT cloud_patient_demande_recevoir(d, l1, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex'), now()) = 'deja_recu', 'élément relivré avant effacement';
    ASSERT cloud_ecran_legere_demande_effacer(ee, pg_temp.code_action(ee), d, 'demande', 'demande frauduleuse') = 'ok', 'demande effacée';
    ASSERT (SELECT etat FROM demande_lien WHERE id = l1) = 'utilise', 'le lien reste utilisé';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l1, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex'), now()) = 'lien_utilise',
           'nouvelle demande sur un lien déjà utilisé refusée après effacement';
    ASSERT cloud_patient_demande_recevoir(d, l1, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex'), now()) = 'lien_utilise',
           'élément relivré après effacement : rien n''est réinséré';
    ASSERT NOT EXISTS (SELECT 1 FROM demande_premiere WHERE lien_id = l1), 'aucune demande réapparue';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l1, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex')) = 'lien_utilise', 'signature du 113 aussi';
END $$;

-- ---- Retour arrière, puis aller rejoué deux fois ----
\ir ../retour/119_version_legere_demandes_usage_unique_retour.sql
\ir ../retour/119_version_legere_demandes_usage_unique_retour.sql
DO $$ BEGIN
    ASSERT position('[[:cntrl:]]' IN pg_get_functiondef('public.cloud_texte_sans_invisibles(text)'::regprocedure)) > 0, 'retour : règle du 117 remise';
    ASSERT position('l.etat = ''utilise''' IN pg_get_functiondef('public.cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz)'::regprocedure)) = 0,
           'retour : réception du 117 remise';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz)', 'EXECUTE'), 'retour : droits gardés';
END $$;
\ir ../119_version_legere_demandes_usage_unique.sql
\ir ../119_version_legere_demandes_usage_unique.sql
DO $$ BEGIN
    ASSERT position('[[:cntrl:]]' IN pg_get_functiondef('public.cloud_texte_sans_invisibles(text)'::regprocedure)) = 0
           AND position('l.etat = ''utilise''' IN pg_get_functiondef('public.cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz)'::regprocedure)) > 0,
           'aller rejoué deux fois';
END $$;

\echo 'Tests 119 : tous réussis'
ROLLBACK;
