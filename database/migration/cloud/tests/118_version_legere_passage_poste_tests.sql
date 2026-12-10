-- =====================================================================
-- Tests du script 118 (version légère, lot MN2 : passage au logiciel complet côté poste) et de son retour, en transaction ANNULÉE, sur une
-- base où les scripts centraux jusqu'au 118 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/118_version_legere_passage_poste_tests.sql
-- Droits ; code de passage reconnu (avant, pendant, après l'activation) ; fiche rendue seulement après l'activation et moins d'un jour ; retour.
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
EXCEPTION WHEN insufficient_privilege THEN
    RETURN true;
END $$;
CREATE FUNCTION pg_temp.h(p text) RETURNS text LANGUAGE sql AS $$ SELECT encode(sha256(convert_to(p, 'UTF8')), 'hex') $$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e118', 'Éditeur 118', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e118@exemple.invalid', 'tests 118');
END $$;
SELECT pg_temp.session('editeur.e118', repeat('e8', 32));

DO $$
DECLARE ee text := repeat('e8', 32); w text; c int; off1 uuid; fn text; x record;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;
    FOREACH fn IN ARRAY ARRAY['cloud_code_passage_legere(text)', 'cloud_passage_legere_fiche(uuid)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'API centrale seulement : ' || fn;
    END LOOP;

    SELECT y.officine INTO off1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-118-1', true, 'Pharmacie Légère 118',
        '18 rue des Essais', '+213550000118', w, c, 'titulaire.l118', 'Titulaire Légère', NULL, 'legere118@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    ASSERT off1 IS NOT NULL, 'officine légère créée';
    ASSERT NOT cloud_code_passage_legere(pg_temp.h('p118')), 'code inconnu : faux';
    ASSERT (SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), off1, 'installation prévue', pg_temp.h('p118'))) = 'ok', 'préparé';
    ASSERT cloud_code_passage_legere(pg_temp.h('p118')), 'code de passage d''une officine légère : vrai';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_passage_legere_fiche(off1)), 'avant l''activation : aucune fiche rendue';

    ASSERT cloud_activer(pg_temp.h('p118'), off1, pg_temp.h('cert-118'), 'S118', now() + interval '1 year'), 'activation de mise à niveau';
    ASSERT NOT cloud_code_passage_legere(pg_temp.h('p118')), 'code utilisé : faux';
    SELECT * INTO x FROM cloud_passage_legere_fiche(off1);
    ASSERT (x.nom, x.adresse, x.telephone) = ('Pharmacie Légère 118', '18 rue des Essais', '+213550000118'), 'fiche rendue après l''activation';
    UPDATE officine_legere SET passee_equipee_le = now() - interval '2 days' WHERE officine_id = off1;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_passage_legere_fiche(off1)), 'plus d''un jour après : rien';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_passage_legere_fiche(gen_random_uuid())), 'officine inconnue : rien';
END $$;

-- ---- Retour arrière, puis aller rejoué deux fois ----
\ir ../retour/118_version_legere_passage_poste_retour.sql
\ir ../retour/118_version_legere_passage_poste_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_code_passage_legere(text)') IS NULL AND to_regprocedure('public.cloud_passage_legere_fiche(uuid)') IS NULL, 'retour';
END $$;
\ir ../118_version_legere_passage_poste.sql
\ir ../118_version_legere_passage_poste.sql
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_passage_legere_fiche(uuid)', 'EXECUTE'), 'aller rejoué deux fois';
END $$;

\echo 'Tests 118 : tous réussis'
ROLLBACK;
