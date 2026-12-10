-- =====================================================================
-- Tests du script 111 (version légère, lectures des écrans) et de son retour, en transaction ANNULÉE, sur une base où les scripts
-- centraux jusqu'au 111 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/111_version_legere_ecrans_tests.sql
-- Droits ; communes d'une wilaya (session exigée) ; type et agrément (éditeur seul) ; contact du titulaire masqué dans la fiche ;
-- retour puis aller.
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

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e111', 'Éditeur 111', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e111@exemple.invalid', 'tests 111');
    PERFORM cloud_compte_distant_creer('titulaire.a111', 'Titulaire 111', 'titulaire', '$2a$12$' || repeat('b', 53), NULL, 'a111@exemple.invalid', 'tests 111');
END $$;
SELECT pg_temp.session('editeur.e111', repeat('e1', 32));
SELECT pg_temp.session('titulaire.a111', repeat('a1', 32));
INSERT INTO officine (id, libelle, agrement_numero) VALUES ('aaaaaaaa-0000-0000-0000-000000000111', 'Officine équipée 111', 'AG-EQ-111');

DO $$
DECLARE ee text := repeat('e1', 32); ea text := repeat('a1', 32); x record; w text; c int; n int; off uuid; fn text;
        eq uuid := 'aaaaaaaa-0000-0000-0000-000000000111';
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_communes(text,text)', 'cloud_ecran_officine_identite(text,uuid)', 'cloud_ecran_legere_fiche(text,uuid)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;

    -- ---- Communes ----
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_communes(%L, %L)', repeat('0', 64), w)), 'communes : session exigée';
    SELECT count(*) INTO n FROM cloud_ecran_communes(ea, w);
    ASSERT n = (SELECT count(*) FROM ref_commune WHERE wilaya_code = w) AND n > 0, 'communes de la wilaya, aussi pour un titulaire';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_communes(ee, w) lc JOIN ref_commune r ON r.id = lc.commune_id WHERE r.wilaya_code <> w), 'aucune autre wilaya';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_communes(ee, 'ZZ')), 'wilaya inconnue : rien';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_communes(ee, NULL)), 'sans wilaya : rien';

    -- ---- Identité d'une officine ----
    SELECT * INTO x FROM cloud_ecran_officine_identite(ee, eq);
    ASSERT x.type = 'equipee' AND x.agrement = 'AG-EQ-111', 'type et agrément de l''officine équipée';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_officine_identite(ee, gen_random_uuid())), 'officine inconnue : rien';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_officine_identite(%L, %L)', ea, eq)), 'identité : éditeur seulement';

    -- ---- Fiche : contact du titulaire masqué ----
    SELECT x2.officine INTO off FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-111', true, 'Pharmacie Légère 111',
        '1 rue des Essais', '0550000111', w, c, 'titulaire.l111', 'Titulaire Légère', '0550111122', 'legere111@exemple.invalid',
        '$2a$12$' || repeat('m', 53)) x2;
    ASSERT off IS NOT NULL, 'officine légère créée';
    SELECT * INTO x FROM cloud_ecran_legere_fiche(ee, off);
    ASSERT x.titulaire_email = 'l***@exemple.invalid', 'courriel masqué : ' || coalesce(x.titulaire_email, 'NULL');
    ASSERT x.titulaire_telephone = '***22', 'téléphone masqué : ' || coalesce(x.titulaire_telephone, 'NULL');
    ASSERT x.nom = 'Pharmacie Légère 111' AND x.titulaire_identifiant = 'titulaire.l111', 'reste de la fiche inchangé';
    SELECT * INTO x FROM cloud_ecran_officine_identite(ee, off);
    ASSERT x.type = 'legere' AND x.agrement = 'AG-L-111', 'type légère';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_legere_fiche(%L, %L)', ea, off)), 'fiche : éditeur seulement';
END $$;

-- ---- Retour puis aller ----
\ir ../retour/111_version_legere_ecrans_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_ecran_communes(text,text)') IS NULL AND to_regprocedure('public.cloud_ecran_officine_identite(text,uuid)') IS NULL,
        'retour : fonctions retirées';
    ASSERT (SELECT titulaire_email FROM cloud_ecran_legere_fiche(repeat('e1', 32), (SELECT officine_id FROM officine_legere l WHERE l.nom = 'Pharmacie Légère 111')))
        = 'legere111@exemple.invalid', 'retour : fiche du script 110';
END $$;
\ir ../111_version_legere_ecrans.sql
\ir ../111_version_legere_ecrans.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_ecran_communes(text,text)') IS NOT NULL, 'aller rejoué deux fois';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_officine_identite(text,uuid)', 'EXECUTE'), 'droits remis';
    ASSERT (SELECT titulaire_email FROM cloud_ecran_legere_fiche(repeat('e1', 32), (SELECT officine_id FROM officine_legere l WHERE l.nom = 'Pharmacie Légère 111')))
        = 'l***@exemple.invalid', 'aller : contact masqué';
END $$;

\echo 'Tests 111 : tous réussis'
ROLLBACK;
