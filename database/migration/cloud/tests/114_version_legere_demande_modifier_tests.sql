-- =====================================================================
-- Tests du script 114 (correction d'une première demande par l'éditeur) et de son retour, en transaction ANNULÉE, sur une base où les scripts
-- centraux jusqu'au 114 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/114_version_legere_demande_modifier_tests.sql
-- Droits ; refus (titulaire, contrôles des champs, code, demande traitée) ; correction (valeurs normalisées, e-mail jamais touché, origine gardée
-- à la première correction et jamais réécrite, journal sans valeurs) ; origine lisible ; création depuis la demande corrigée ; retour.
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
CREATE FUNCTION pg_temp.enveloppe(p_cle text, p_taille int) RETURNS bytea LANGUAGE sql AS $$
    SELECT '\x01'::bytea || decode(p_cle, 'hex') || decode(repeat('ab', p_taille - 9), 'hex');
$$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e114', 'Éditeur 114', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e114@exemple.invalid', 'tests 114');
    PERFORM cloud_compte_distant_creer('titulaire.a114', 'Titulaire 114', 'titulaire', '$2a$12$' || repeat('b', 53), NULL, 'a114@exemple.invalid', 'tests 114');
END $$;
SELECT pg_temp.session('editeur.e114', repeat('e4', 32));
SELECT pg_temp.session('titulaire.a114', repeat('a4', 32));

DO $$
DECLARE ee text := repeat('e4', 32); ea text := repeat('a4', 32); x record; w1 text; c1 int; w2 text; c2 int; c2b int; cle text; l1 uuid; l2 uuid;
        d1 uuid := gen_random_uuid(); d2 uuid := gen_random_uuid(); env bytea; champs jsonb; o jsonb; fn text;
BEGIN
    -- Deux wilayas différentes, avec deux communes dans la seconde
    SELECT r.wilaya_code, r.id INTO w1, c1 FROM ref_commune r ORDER BY r.id LIMIT 1;
    SELECT r.wilaya_code, min(r.id), max(r.id) INTO w2, c2, c2b FROM ref_commune r WHERE r.wilaya_code <> w1 GROUP BY r.wilaya_code HAVING count(*) > 1
        ORDER BY r.wilaya_code LIMIT 1;

    -- ---- Droits ----
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_legere_demande_modifier(text,text,uuid,text,text,text,text,text,integer,text,text,text,text)',
                              'cloud_ecran_legere_demande_origine(text,uuid)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;

    -- ---- Deux demandes reçues (clé active de la base, sinon une clé d'essai) ----
    SELECT k.cle_id INTO cle FROM cloud_admin_demande_cle_active() k;
    IF cle IS NULL THEN
        cle := '0123456789abcdef';
        ASSERT cloud_admin_demande_cle_enregistrer(cle, repeat('A', 87)) = 'ok', 'clé d''essai';
    END IF;
    SELECT y.lien INTO l1 FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'tests 114', 'p114@exemple.dz', gen_random_uuid(), repeat('1', 64), repeat('2', 64), 'p***@exemple.dz') y;
    SELECT y.lien INTO l2 FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'tests 114', 'q114@exemple.dz', gen_random_uuid(), repeat('3', 64), repeat('4', 64), 'q***@exemple.dz') y;
    env := pg_temp.enveloppe(cle, 2000);
    champs := jsonb_build_object('officineNom', 'Pharmacie Origine 114', 'adresse', '1 rue d''origine', 'wilayaCode', w1, 'communeId', c1, 'telephone', '0550000114',
        'titulaireNom', 'Titulaire Origine', 'titulaireTelephone', '0660000114', 'pieceNature', 'agrement', 'pieceNumero', 'AG-O-114');
    ASSERT cloud_patient_demande_recevoir(d1, l1, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex')) = 'ok', 'demande 1 reçue';
    ASSERT cloud_patient_demande_recevoir(d2, l2, 'complete', champs, 'v1', cle, env, encode(sha256(env), 'hex')) = 'ok', 'demande 2 reçue';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_legere_demande_origine(ee, d1)), 'jamais corrigée : aucune origine';

    -- ---- Refus ----
    ASSERT pg_temp.refuse(format('SELECT cloud_ecran_legere_demande_modifier(%L, %L, %L, ''correction'', ''legere'', ''Nom'', ''1 rue x'', %L, %s, ''0550000000'', ''T T'', NULL, ''AG-1'')',
        ea, repeat('c', 64), d1, w1, c1)), 'titulaire : refusé';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), gen_random_uuid(), 'correction', 'legere', 'Nom', '1 rue x', w1, c1, '0550000000', 'T T', NULL, 'AG-1') = 'inconnue', 'inconnue';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'x', 'legere', 'Nom', '1 rue x', w1, c1, '0550000000', 'T T', NULL, 'AG-1') = 'motif', 'motif';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'correction', 'autre', 'Nom', '1 rue x', w1, c1, '0550000000', 'T T', NULL, 'AG-1') = 'formule', 'formule';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'correction', 'legere', 'N', '1 rue x', w1, c1, '0550000000', 'T T', NULL, 'AG-1') = 'nom', 'nom trop court';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'correction', 'legere', 'Nom', 'rue', w1, c1, '0550000000', 'T T', NULL, 'AG-1') = 'adresse', 'adresse';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'correction', 'legere', 'Nom', '1 rue x', '99', c1, '0550000000', 'T T', NULL, 'AG-1') = 'wilaya', 'wilaya';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'correction', 'legere', 'Nom', '1 rue x', w2, c1, '0550000000', 'T T', NULL, 'AG-1') = 'commune', 'commune d''une autre wilaya';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'correction', 'legere', 'Nom', '1 rue x', w1, NULL, '0550000000', 'T T', NULL, 'AG-1') = 'commune', 'commune exigée';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'correction', 'legere', 'Nom', '1 rue x', w1, c1, '05 50', 'T T', NULL, 'AG-1') = 'telephone', 'téléphone';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'correction', 'legere', 'Nom', '1 rue x', w1, c1, '0550000000', 'T', NULL, 'AG-1') = 'titulaire', 'titulaire';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'correction', 'legere', 'Nom', '1 rue x', w1, c1, '0550000000', 'T T', 'abc', 'AG-1') = 'titulaire_telephone', 'téléphone du titulaire';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'correction', 'legere', 'Nom', '1 rue x', w1, c1, '0550000000', 'T T', NULL, 'A' || chr(10) || 'G') = 'agrement', 'agrément';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'correction', 'legere', 'Pharmacie Origine 114', '1 rue d''origine', w1, c1,
        '0550000114', 'Titulaire Origine', '0660000114', 'AG-O-114') = 'inchange', 'rien de changé';
    ASSERT cloud_ecran_legere_demande_modifier(ee, repeat('f', 64), d1, 'correction', 'legere', 'Nom corrigé', '1 rue x', w1, c1, '0550000000', 'T T', NULL, 'AG-1') <> 'ok', 'code faux';
    ASSERT (SELECT origine IS NULL AND officine_nom = 'Pharmacie Origine 114' FROM demande_premiere WHERE id = d1), 'rien de changé après les refus';

    -- ---- Correction ----
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'rappel du pharmacien', 'legere', '  Pharmacie Corrigée  ', '2 rue corrigée', w2, c2,
        '05 50.00-01 14', 'Titulaire Corrigé', ' ', 'AG-C-114') = 'ok', 'correction faite';
    SELECT * INTO x FROM demande_premiere WHERE id = d1;
    ASSERT x.officine_nom = 'Pharmacie Corrigée' AND x.adresse = '2 rue corrigée' AND x.wilaya_code = w2 AND x.commune_id = c2 AND x.telephone = '0550000114'
           AND x.titulaire_nom = 'Titulaire Corrigé' AND x.titulaire_telephone IS NULL AND x.agrement = 'AG-C-114', 'valeurs corrigées et normalisées';
    ASSERT x.email = 'p114@exemple.dz', 'e-mail jamais modifié';
    ASSERT x.modifie_le IS NOT NULL AND x.modifie_par = (SELECT id FROM compte_distant WHERE identifiant = 'editeur.e114') AND x.etat = 'recue', 'trace de la correction, demande toujours reçue';
    o := x.origine;
    ASSERT o ->> 'officine_nom' = 'Pharmacie Origine 114' AND o ->> 'wilaya_code' = w1 AND (o ->> 'commune_id')::int = c1 AND o ->> 'titulaire_telephone' = '0660000114'
           AND o ->> 'agrement' = 'AG-O-114' AND NOT (o ? 'email'), 'saisie d''origine gardée (sans l''e-mail)';
    SELECT * INTO x FROM journal_securite j WHERE j.evenement = 'legere_demande_modifiee' AND j.detail::text LIKE '%rappel du pharmacien%' ORDER BY j.id DESC LIMIT 1;
    ASSERT FOUND, 'journal de sécurité : correction notée';
    ASSERT x.detail::text LIKE '%nom, adresse, wilaya, commune%' AND x.detail::text LIKE '%rappel du pharmacien%', 'journal : champs et motif';
    ASSERT x.detail::text NOT LIKE '%Corrigée%' AND x.detail::text NOT LIKE '%Origine 114%' AND x.detail::text NOT LIKE '%AG-C-114%', 'journal : jamais les valeurs';
    -- Seconde correction : l'origine n'est jamais réécrite ; un champ revenu à sa valeur d'origine n'est plus montré comme corrigé
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d1, 'seconde correction', 'legere', 'Pharmacie Corrigée', '2 rue corrigée', w2, c2b,
        '0550000114', 'Titulaire Corrigé', NULL, 'AG-O-114') = 'ok', 'seconde correction';
    ASSERT (SELECT origine FROM demande_premiere WHERE id = d1) = o, 'origine inchangée à la seconde correction';
    ASSERT (SELECT array_agg(champ ORDER BY champ) FROM cloud_ecran_legere_demande_origine(ee, d1))
           = ARRAY['adresse', 'commune', 'officine', 'titulaire_nom', 'titulaire_telephone', 'wilaya'], 'origine : champs encore différents seulement';
    ASSERT (SELECT envoye FROM cloud_ecran_legere_demande_origine(ee, d1) WHERE champ = 'wilaya') = w1 || ' · ' || (SELECT nom FROM ref_wilaya WHERE code = w1),
        'wilaya d''origine : code et nom';
    ASSERT (SELECT modifie_par FROM cloud_ecran_legere_demande_origine(ee, d1) LIMIT 1) = 'editeur.e114', 'auteur de la correction';
    ASSERT (SELECT y.officine FROM cloud_ecran_legere_demande_fiche(ee, d1) y) = 'Pharmacie Corrigée', 'la fiche montre les valeurs corrigées';

    -- Formule : une demande complète corrigée en légère se crée ensuite comme une légère
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d2, 'erreur de formule', 'legere', 'Pharmacie Origine 114', '1 rue d''origine', w1, c1,
        '0550000114', 'Titulaire Origine', '0660000114', 'AG-O-114') = 'ok', 'formule corrigée';
    ASSERT (SELECT array_agg(champ) FROM cloud_ecran_legere_demande_origine(ee, d2)) = ARRAY['formule'], 'seule la formule corrigée';

    -- ---- Demande traitée : plus de correction ----
    ASSERT cloud_ecran_legere_demande_decider(ee, pg_temp.code_action(ee), d2, 'refusee', 'refus d''essai') = 'ok', 'demande 2 refusée';
    ASSERT cloud_ecran_legere_demande_modifier(ee, pg_temp.code_action(ee), d2, 'trop tard', 'legere', 'Nom', '1 rue x', w1, c1, '0550000000', 'T T', NULL, 'AG-1') = 'deja_traitee',
        'demande traitée : refus';
END $$;

-- ---- Retour refusé tant qu'une demande a été corrigée (erreur attendue ci-dessous) ----
\set ON_ERROR_STOP 0
SAVEPOINT avant_retour_refuse;
\ir ../retour/114_version_legere_demande_modifier_retour.sql
ROLLBACK TO SAVEPOINT avant_retour_refuse;
\set ON_ERROR_STOP 1
DO $$ BEGIN
    ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'demande_premiere' AND column_name = 'origine'), 'retour refusé : rien de retiré';
END $$;
SET LOCAL tracodex.retour_114_force = 'oui';
\ir ../retour/114_version_legere_demande_modifier_retour.sql
\ir ../retour/114_version_legere_demande_modifier_retour.sql
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'demande_premiere' AND column_name IN ('origine', 'modifie_le', 'modifie_par'))
           AND to_regprocedure('public.cloud_ecran_legere_demande_origine(text,uuid)') IS NULL, 'retour : tout retiré';
END $$;
\ir ../114_version_legere_demande_modifier.sql
\ir ../114_version_legere_demande_modifier.sql
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_legere_demande_modifier(text,text,uuid,text,text,text,text,text,integer,text,text,text,text)', 'EXECUTE'),
        'aller rejoué deux fois, droits remis';
END $$;

\echo 'Tests 114 : tous réussis'
ROLLBACK;
