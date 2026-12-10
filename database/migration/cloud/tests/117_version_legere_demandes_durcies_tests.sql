-- =====================================================================
-- Tests du script 117 (premières demandes : points mineurs de l'audit 1e) et de son retour, en transaction ANNULÉE, sur une base où les scripts
-- centraux jusqu'au 117 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/117_version_legere_demandes_durcies_tests.sql
-- Droits ; caractères invisibles (Cc, Cf) refusés à la réception et par le CHECK, arabe admis ; lien bloqué ou échu refusé (relève en retard
-- d'une demande reçue avant l'échéance admise, date future refusée) ; signature à 8 arguments ; retour.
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
CREATE FUNCTION pg_temp.refuse(p_sql text) RETURNS boolean LANGUAGE plpgsql AS $$
BEGIN
    EXECUTE p_sql;
    RETURN false;
EXCEPTION WHEN insufficient_privilege OR invalid_authorization_specification THEN
    RETURN true;
END $$;
-- Enveloppe d'essai : version 1, identifiant de la clé, puis des octets (le central ne déchiffre jamais ici)
CREATE FUNCTION pg_temp.enveloppe(p_cle text, p_taille int) RETURNS bytea LANGUAGE sql AS $$
    SELECT '\x01'::bytea || decode(p_cle, 'hex') || decode(repeat('ab', p_taille - 9), 'hex');
$$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e117', 'Éditeur 117', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e117@exemple.invalid', 'tests 117');
    PERFORM cloud_compte_distant_creer('titulaire.a117', 'Titulaire 117', 'titulaire', '$2a$12$' || repeat('b', 53), NULL, 'a117@exemple.invalid', 'tests 117');
END $$;
SELECT pg_temp.session('editeur.e117', repeat('e7', 32));
SELECT pg_temp.session('titulaire.a117', repeat('a7', 32));

DO $$
DECLARE ee text := repeat('e7', 32); x record; w text; c int; cle text; l1 uuid; l2 uuid; l3 uuid; l4 uuid; env bytea; champs jsonb; d uuid;
        fn text := 'cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz)';
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;
    ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
           AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'relais seulement (9 arguments)';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text)', 'EXECUTE'), 'signature du 113 gardée';

    SELECT k.cle_id INTO cle FROM cloud_admin_demande_cle_active() k;
    IF cle IS NULL THEN cle := 'abcdef0123456789'; PERFORM cloud_admin_demande_cle_enregistrer(cle, repeat('A', 87)); END IF;
    SELECT y.lien INTO l1 FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'a117@exemple.dz', gen_random_uuid(), repeat('1', 63) || '7', repeat('2', 64), 'a***@exemple.dz') y;
    SELECT y.lien INTO l2 FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'b117@exemple.dz', gen_random_uuid(), repeat('3', 63) || '7', repeat('4', 64), 'b***@exemple.dz') y;
    SELECT y.lien INTO l3 FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'c117@exemple.dz', gen_random_uuid(), repeat('5', 63) || '7', repeat('6', 64), 'c***@exemple.dz') y;
    SELECT y.lien INTO l4 FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'd117@exemple.dz', gen_random_uuid(), repeat('7', 63) || '7', repeat('8', 64), 'd***@exemple.dz') y;
    ASSERT l1 IS NOT NULL AND l4 IS NOT NULL, 'liens créés';
    env := pg_temp.enveloppe(cle, 2000);
    champs := jsonb_build_object('officineNom', 'صيدلية الأمل', 'adresse', '1 rue des Essais', 'wilayaCode', w, 'communeId', c, 'telephone', '0550000117',
        'titulaireNom', 'Titulaire Demande', 'pieceNature', 'agrement', 'pieceNumero', 'AG-D-117');

    -- ---- Point 5 : caractères invisibles ----
    ASSERT cloud_texte_sans_invisibles('Pharmacie El Amel') AND cloud_texte_sans_invisibles('صيدلية الأمل') AND cloud_texte_sans_invisibles(NULL), 'textes ordinaires (arabe compris)';
    ASSERT NOT cloud_texte_sans_invisibles('Pharmacie ' || chr(8238) || 'lemA') AND NOT cloud_texte_sans_invisibles('a' || chr(8203) || 'b')
           AND NOT cloud_texte_sans_invisibles('a' || chr(917569)) AND NOT cloud_texte_sans_invisibles('a' || chr(9) || 'b'), 'U+202E, U+200B, U+E0041, tabulation';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l1, 'legere', champs || jsonb_build_object('officineNom', 'Pharmacie ' || chr(8238) || 'lemA'), 'v1', cle, env,
        encode(sha256(env), 'hex'), now()) = 'format', 'nom avec U+202E refusé';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l1, 'legere', champs || jsonb_build_object('adresse', '1 rue' || chr(8203) || ' des Essais'), 'v1', cle, env,
        encode(sha256(env), 'hex'), now()) = 'format', 'adresse avec U+200B refusée';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l1, 'legere', champs || jsonb_build_object('titulaireNom', 'Titulaire' || chr(65279)), 'v1', cle, env,
        encode(sha256(env), 'hex'), now()) = 'format', 'titulaire avec U+FEFF refusé';
    d := gen_random_uuid();
    ASSERT cloud_patient_demande_recevoir(d, l1, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex'), now()) = 'ok', 'nom arabe reçu';
    BEGIN
        UPDATE demande_premiere SET officine_nom = 'X' || chr(8238) || 'Y' WHERE id = d;
        RAISE EXCEPTION 'CHECK attendu';
    EXCEPTION WHEN check_violation THEN NULL;
    END;

    -- ---- Point 7 : lien bloqué ou échu ----
    ASSERT cloud_patient_demande_lien_bloque(l2) = 'ok', 'l2 bloqué';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l2, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex'), now() - interval '1 hour') = 'lien_bloque', 'lien bloqué refusé';
    UPDATE demande_lien SET expire_le = now() - interval '1 hour', etat = 'expire' WHERE id = l3;
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l3, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex'), now()) = 'lien_expire', 'reçue après l''échéance';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l3, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex'), NULL) = 'lien_expire', 'date inconnue : date du central';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l3, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex')) = 'lien_expire', 'signature du 113 : date du central';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l3, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex'), now() - interval '2 hours') = 'ok', 'reçue avant l''échéance : relève en retard admise';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l4, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex'), now() + interval '1 hour') = 'lien_expire', 'date future refusée';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l4, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex')) = 'ok', 'signature du 113 : lien valable';
END $$;

-- ---- Retour arrière, puis aller rejoué deux fois ----
\ir ../retour/117_version_legere_demandes_durcies_retour.sql
\ir ../retour/117_version_legere_demandes_durcies_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz)') IS NULL
           AND to_regprocedure('public.cloud_texte_sans_invisibles(text)') IS NULL
           AND NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_demande_sans_invisibles')
           AND has_function_privilege('pharma_cloud_api', 'cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text)', 'EXECUTE'), 'retour : 113 remis';
END $$;
\ir ../117_version_legere_demandes_durcies.sql
\ir ../117_version_legere_demandes_durcies.sql
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz)', 'EXECUTE')
           AND EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_demande_sans_invisibles'), 'aller rejoué deux fois';
END $$;

\echo 'Tests 117 : tous réussis'
ROLLBACK;
