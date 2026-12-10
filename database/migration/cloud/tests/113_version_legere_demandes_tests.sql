-- =====================================================================
-- Tests du script 113 (version légère, lien sécurisé de première demande et pièce chiffrée) et de son retour, en transaction ANNULÉE, sur
-- une base où les scripts centraux jusqu'au 113 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/113_version_legere_demandes_tests.sql
-- Droits (écrans, relais, console) ; clé de l'éditeur ; création de lien (refus, code, file du relais sans code en clair) ; réception
-- (usage unique, idempotence, annulation qui l'emporte, enveloppe contrôlée) ; lecture de la pièce (code, journal) ; décisions ;
-- création de l'officine légère depuis la demande ; effacements ; retour refusé puis retour et aller.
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
    PERFORM cloud_compte_distant_creer('editeur.e113', 'Éditeur 113', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e113@exemple.invalid', 'tests 113');
    PERFORM cloud_compte_distant_creer('titulaire.a113', 'Titulaire 113', 'titulaire', '$2a$12$' || repeat('b', 53), NULL, 'a113@exemple.invalid', 'tests 113');
END $$;
SELECT pg_temp.session('editeur.e113', repeat('e3', 32));
SELECT pg_temp.session('titulaire.a113', repeat('a3', 32));

DO $$
DECLARE ee text := repeat('e3', 32); ea text := repeat('a3', 32); x record; w text; c int; fn text; cle text := '0123456789abcdef';
        l1 uuid; l2 uuid; l3 uuid; l4 uuid; d1 uuid := gen_random_uuid(); d2 uuid := gen_random_uuid(); d3 uuid := gen_random_uuid(); env bytea; champs jsonb; n bigint;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_legere_demande_lien_creer(text,text,text,text,uuid,text,text,text)', 'cloud_ecran_legere_demande_fiche(text,uuid)',
                              'cloud_ecran_legere_demande_piece_lire(text,text,uuid)', 'cloud_ecran_legere_demande_effacer(text,text,uuid,text,text)',
                              'cloud_ecran_legere_demande_creer(text,text,uuid,text,text,boolean,text,text,text,text,integer,text,text,text,text,text)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text)', 'cloud_patient_demande_lien_bloque(uuid)', 'cloud_demande_purger()'] LOOP
        ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'relais seulement : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['cloud_admin_demande_cle_enregistrer(text,text)', 'cloud_admin_demande_cle_retirer(text)', 'cloud_admin_demande_cle_active()'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'console seulement : ' || fn;
    END LOOP;
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'demande_piece', 'SELECT') AND NOT has_table_privilege('pharma_cloud_api', 'demande_premiere', 'SELECT'),
        'aucun droit direct sur les tables';

    -- ---- Clé de l'éditeur ----
    DELETE FROM demande_cle_editeur;
    SELECT * INTO x FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'pharmacien@exemple.dz', gen_random_uuid(),
        repeat('1', 64), repeat('2', 64), 'p***@exemple.dz');
    ASSERT x.statut = 'sans_cle', 'sans clé de l''éditeur : refus ' || x.statut;
    ASSERT cloud_admin_demande_cle_enregistrer('mauvaise', repeat('A', 87)) = 'format', 'clé mal formée';
    ASSERT cloud_admin_demande_cle_enregistrer(cle, repeat('A', 87)) = 'ok', 'clé enregistrée';
    ASSERT cloud_admin_demande_cle_enregistrer(cle, repeat('A', 87)) = 'deja_active', 'déjà active';
    ASSERT (SELECT cle_id FROM cloud_admin_demande_cle_active()) = cle, 'clé active';

    -- ---- Création de liens ----
    SELECT * INTO x FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'pas une adresse', gen_random_uuid(), repeat('1', 64), repeat('2', 64), 'x');
    ASSERT x.statut = 'email', 'adresse refusée';
    SELECT * INTO x FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'a@b.dz', gen_random_uuid(), '123456', repeat('2', 64), 'x');
    ASSERT x.statut = 'format', 'empreinte du jeton exigée (jamais le jeton)';
    SELECT * INTO x FROM cloud_ecran_legere_demande_lien_creer(ee, repeat('f', 64), 'demande par téléphone', 'a@b.dz', gen_random_uuid(), repeat('1', 64), repeat('2', 64), 'x');
    ASSERT x.statut <> 'ok', 'code faux : refus';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_legere_demande_lien_creer(%L, %L, ''m'', ''a@b.dz'', gen_random_uuid(), %L, %L, ''x'')', ea, repeat('c', 64), repeat('1', 64), repeat('2', 64))),
        'titulaire : refusé';
    SELECT * INTO x FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'Pharmacien@Exemple.dz', gen_random_uuid(), repeat('1', 64), repeat('2', 64), 'p***@exemple.dz');
    ASSERT x.statut = 'ok' AND x.cle_id = cle, 'lien créé : identifiant de la clé rendu (courriel du code)';
    l1 := x.lien;
    SELECT y.lien INTO l2 FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'b@exemple.dz', gen_random_uuid(), repeat('3', 64), repeat('4', 64), 'b***@exemple.dz') y;
    SELECT y.lien INTO l3 FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'c@exemple.dz', gen_random_uuid(), repeat('5', 64), repeat('6', 64), 'c***@exemple.dz') y;
    SELECT y.lien INTO l4 FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'd@exemple.dz', gen_random_uuid(), repeat('7', 64), repeat('8', 64), 'd***@exemple.dz') y;
    ASSERT (SELECT email FROM demande_lien WHERE id = l1) = 'pharmacien@exemple.dz', 'adresse en minuscules';
    ASSERT (SELECT expire_le FROM demande_lien WHERE id = l1) BETWEEN now() + interval '6 days 23 hours' AND now() + interval '7 days 1 minute', '7 jours';
    SELECT * INTO x FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'e@exemple.dz', l1, repeat('9', 64), repeat('a', 64), 'e***@exemple.dz');
    ASSERT x.statut = 'format', 'n° de lien déjà pris : refus';
    SELECT * INTO x FROM cloud_ecran_legere_demande_lien_creer(ee, pg_temp.code_action(ee), 'demande par téléphone', 'e@exemple.dz', NULL, repeat('9', 64), repeat('a', 64), 'e***@exemple.dz');
    ASSERT x.statut = 'format', 'n° de lien exigé';
    SELECT * INTO x FROM patient_relais_file WHERE type = 'demande_lien' AND charge ->> 'lien' = l1::text;
    ASSERT x.charge ->> 'codeEmpreinte' = repeat('2', 64) AND x.charge ->> 'cleId' = cle AND x.charge ->> 'clePublique' = repeat('A', 87), 'file du relais : empreintes et clé';
    ASSERT NOT (x.charge ? 'code') AND NOT (x.charge ? 'email'), 'ni code en clair ni adresse dans la file';

    -- Sort des courriels du lien
    PERFORM cloud_ecran_legere_demande_lien_noter_envoi(ee, l1, 'lien', 'ok');
    PERFORM cloud_ecran_legere_demande_lien_noter_envoi(ee, l1, 'code', 'echec');
    PERFORM cloud_ecran_legere_demande_lien_noter_envoi(ee, l1, 'autre', 'ok');       -- hors liste : ignoré
    ASSERT (SELECT (envoi_lien, envoi_code) = ('ok', 'echec') FROM demande_lien WHERE id = l1), 'sorts notés';
    ASSERT (SELECT count(*) FROM cloud_ecran_legere_demande_liens(ee, 'actif', 1, 100) y WHERE y.id IN (l1, l2, l3, l4)) = 4, 'liste des liens';

    -- ---- Réception par la relève ----
    env := pg_temp.enveloppe(cle, 2000);
    champs := jsonb_build_object('officineNom', 'Pharmacie Demande 113', 'adresse', '1 rue des Essais', 'wilayaCode', w, 'communeId', c, 'telephone', '0550000113',
        'titulaireNom', 'Titulaire Demande', 'pieceNature', 'agrement', 'pieceNumero', 'AG-D-113');
    ASSERT cloud_patient_demande_recevoir(d1, gen_random_uuid(), 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex')) = 'lien_inconnu', 'lien inconnu';
    ASSERT cloud_patient_demande_recevoir(d1, l1, 'legere', champs, 'v1', 'fedcba9876543210', env, encode(sha256(env), 'hex')) = 'cle_inconnue', 'autre clé';
    ASSERT cloud_patient_demande_recevoir(d1, l1, 'legere', champs, 'v1', cle, env, repeat('0', 64)) = 'format', 'empreinte fausse';
    ASSERT cloud_patient_demande_recevoir(d1, l1, 'legere', champs, 'v1', cle, '\x02'::bytea || substring(env FROM 2), encode(sha256('\x02'::bytea || substring(env FROM 2)), 'hex')) = 'format', 'version d''enveloppe';
    ASSERT cloud_patient_demande_recevoir(d1, l1, 'legere', champs || '{"telephone":"abc"}', 'v1', cle, env, encode(sha256(env), 'hex')) = 'format', 'téléphone refusé';
    ASSERT cloud_patient_demande_recevoir(d1, l1, 'legere', champs || '{"pieceNature":"registre"}', 'v1', cle, env, encode(sha256(env), 'hex')) = 'format', 'nature refusée';
    ASSERT NOT EXISTS (SELECT 1 FROM demande_premiere WHERE id = d1), 'rien gardé après un refus';
    ASSERT cloud_patient_demande_recevoir(d1, l1, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex')) = 'ok', 'demande reçue';
    ASSERT cloud_patient_demande_recevoir(d1, l1, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex')) = 'deja_recu', 'idempotente';
    ASSERT cloud_patient_demande_recevoir(gen_random_uuid(), l1, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex')) = 'lien_utilise', 'usage unique';
    ASSERT (SELECT (l.etat, d.email, d.commune_id) = ('utilise', 'pharmacien@exemple.dz', c) FROM demande_lien l JOIN demande_premiere d ON d.lien_id = l.id WHERE d.id = d1),
        'lien utilisé, adresse du lien, commune gardée';
    ASSERT cloud_patient_demande_recevoir(d2, l2, 'complete', champs || jsonb_build_object('communeId', 999999), 'v1', cle, env, encode(sha256(env), 'hex')) = 'ok', 'version complète';
    ASSERT (SELECT commune_id FROM demande_premiere WHERE id = d2) IS NULL, 'commune inconnue : non gardée';

    -- Annulation : l'emporte ; un lien utilisé ne s'annule plus
    ASSERT cloud_ecran_legere_demande_lien_annuler(ee, pg_temp.code_action(ee), l1, 'erreur') = 'deja_utilise', 'lien utilisé';
    ASSERT cloud_ecran_legere_demande_lien_annuler(ee, pg_temp.code_action(ee), l3, 'adresse erronée') = 'ok', 'lien annulé';
    ASSERT EXISTS (SELECT 1 FROM patient_relais_file WHERE type = 'demande_lien_annule' AND charge ->> 'lien' = l3::text), 'annulation dans la file';
    ASSERT cloud_patient_demande_recevoir(d3, l3, 'legere', champs, 'v1', cle, env, encode(sha256(env), 'hex')) = 'lien_annule', 'demande d''un lien annulé refusée';
    ASSERT cloud_ecran_legere_demande_lien_annuler(ee, pg_temp.code_action(ee), l3, 'encore') = 'deja_annule', 'déjà annulé';

    -- Lien bloqué (5 codes faux au service patient), échu
    -- (deux instructions : une même instruction voit la table telle qu'avant l'appel de la fonction)
    ASSERT cloud_patient_demande_lien_bloque(l4) = 'ok', 'bloqué';
    ASSERT (SELECT etat FROM demande_lien WHERE id = l4) = 'bloque', 'état bloqué';
    UPDATE demande_lien SET etat = 'actif', expire_le = now() - interval '1 minute' WHERE id = l4;
    ASSERT cloud_demande_purger() >= 1, 'purge';
    ASSERT (SELECT etat FROM demande_lien WHERE id = l4) = 'expire', 'échu : expire';

    -- ---- Liste, fiche, pièce ----
    ASSERT (SELECT count(*) FROM cloud_ecran_legere_demande_liste(ee, 'Demande 113', NULL, NULL, NULL, 1, 20)) = 2, 'liste filtrée';
    ASSERT (SELECT count(*) FROM cloud_ecran_legere_demande_liste(ee, NULL, NULL, 'complete', NULL, 1, 20) y WHERE y.id = d2) = 1, 'filtre formule';
    SELECT * INTO x FROM cloud_ecran_legere_demande_fiche(ee, d1);
    ASSERT x.officine = 'Pharmacie Demande 113' AND x.piece AND x.piece_octets = 2000 AND x.email = 'pharmacien@exemple.dz', 'fiche';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_legere_demande_fiche(%L, %L)', ea, d1)), 'fiche : éditeur seulement';
    SELECT * INTO x FROM cloud_ecran_legere_demande_piece_lire(ee, repeat('f', 64), d1);
    ASSERT x.statut <> 'ok' AND x.enveloppe IS NULL, 'pièce : code exigé';
    SELECT count(*) INTO n FROM journal_acces_distant WHERE evenement = 'legere_demande_piece_lue' AND resultat = 'ok';
    SELECT * INTO x FROM cloud_ecran_legere_demande_piece_lire(ee, pg_temp.code_action(ee), d1);
    ASSERT x.statut = 'ok' AND x.enveloppe = env AND x.cle_id = cle, 'pièce chiffrée rendue';
    ASSERT (SELECT count(*) FROM journal_acces_distant WHERE evenement = 'legere_demande_piece_lue' AND resultat = 'ok') = n + 1, 'lecture notée';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement LIKE 'legere\_demande%' AND (objet LIKE '%@%' OR objet LIKE '%Pharmacie Demande%')),
        'journal sans adresse ni nom';

    -- ---- Décisions ----
    ASSERT cloud_ecran_legere_demande_decider(ee, pg_temp.code_action(ee), d1, 'suite_commerciale', 'essai') = 'decision', 'suite commerciale : version complète seulement';
    ASSERT cloud_ecran_legere_demande_decider(ee, pg_temp.code_action(ee), d2, 'suite_commerciale', 'devis envoyé') = 'ok', 'suite commerciale';
    ASSERT cloud_ecran_legere_demande_decider(ee, pg_temp.code_action(ee), d2, 'refusee', 'encore') = 'deja_traitee', 'une seule décision';
    SELECT * INTO x FROM cloud_ecran_legere_demande_creer(ee, pg_temp.code_action(ee), d2, 'vérifié par appel', 'AG-D-113-2', true, 'Pharmacie Demande 113 bis',
        '1 rue des Essais', '0550000114', w, c, 'titulaire.d113b', 'Titulaire Demande', NULL, 'b@exemple.dz', '$2a$12$' || repeat('m', 53));
    ASSERT x.statut = 'demande_traitee', 'demande déjà traitée : pas de création';
    SELECT * INTO x FROM cloud_ecran_legere_demande_creer(ee, pg_temp.code_action(ee), d1, 'vérifié par appel', 'AG-D-113', true, 'Pharmacie Demande 113',
        '1 rue des Essais', '0550000113', w, c, 'titulaire.d113', 'Titulaire Demande', NULL, 'pharmacien@exemple.dz', '$2a$12$' || repeat('m', 53));
    ASSERT x.statut = 'ok' AND x.officine IS NOT NULL, 'officine légère créée depuis la demande : ' || x.statut;
    ASSERT (SELECT (etat, officine_id) = ('legere_creee', x.officine) FROM demande_premiere WHERE id = d1), 'demande liée à l''officine';

    -- ---- Effacements ----
    ASSERT cloud_ecran_legere_demande_effacer(ee, pg_temp.code_action(ee), d1, 'tout', 'x') = 'quoi', 'quoi hors liste';
    ASSERT cloud_ecran_legere_demande_effacer(ee, pg_temp.code_action(ee), d1, 'piece', 'officine créée, pièce inutile') = 'ok', 'pièce effacée';
    ASSERT NOT EXISTS (SELECT 1 FROM demande_piece WHERE demande_id = d1) AND EXISTS (SELECT 1 FROM demande_premiere WHERE id = d1), 'la demande reste';
    ASSERT cloud_ecran_legere_demande_effacer(ee, pg_temp.code_action(ee), d1, 'piece', 'encore') = 'sans_piece', 'plus de pièce';
    ASSERT cloud_ecran_legere_demande_effacer(ee, pg_temp.code_action(ee), d2, 'demande', 'suite donnée') = 'ok', 'demande effacée';
    ASSERT NOT EXISTS (SELECT 1 FROM demande_premiere WHERE id = d2) AND NOT EXISTS (SELECT 1 FROM demande_piece WHERE demande_id = d2), 'pièce comprise';
    ASSERT (SELECT etat FROM demande_lien WHERE id = l2) = 'utilise', 'le lien reste utilisé';
END $$;

-- ---- Retour refusé tant qu'il reste une demande (erreur attendue ci-dessous) ----
\set ON_ERROR_STOP 0
SAVEPOINT avant_retour_refuse;
\ir ../retour/113_version_legere_demandes_retour.sql
ROLLBACK TO SAVEPOINT avant_retour_refuse;
\set ON_ERROR_STOP 1
DO $$ BEGIN ASSERT to_regclass('public.demande_premiere') IS NOT NULL, 'retour refusé : rien de retiré'; END $$;
DELETE FROM demande_premiere;

\ir ../retour/113_version_legere_demandes_retour.sql
\ir ../retour/113_version_legere_demandes_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.demande_lien') IS NULL AND to_regprocedure('public.cloud_patient_demande_lien_bloque(uuid)') IS NULL, 'retour : tout retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM patient_relais_file WHERE type LIKE 'demande\_%'), 'file nettoyée';
END $$;
\ir ../113_version_legere_demandes.sql
\ir ../113_version_legere_demandes.sql
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text)', 'EXECUTE'), 'aller rejoué deux fois, droits remis';
END $$;

\echo 'Tests 113 : tous réussis'
ROLLBACK;
