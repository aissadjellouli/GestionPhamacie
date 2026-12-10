-- =====================================================================
-- Tests du script 112 (version légère, écrans du titulaire et courriels de changement) et de son retour, en transaction ANNULÉE, sur
-- une base où les scripts centraux jusqu'au 112 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/112_version_legere_titulaire_tests.sql
-- Droits ; états des officines légères du titulaire (les siennes seulement, rattachement non retiré, titulaire seul) ; sort des courriels
-- au journal (éditeur seul, listes fermées) ; retour puis aller.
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
    PERFORM cloud_compte_distant_creer('editeur.e112', 'Éditeur 112', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e112@exemple.invalid', 'tests 112');
    PERFORM cloud_compte_distant_creer('titulaire.a112', 'Autre titulaire 112', 'titulaire', '$2a$12$' || repeat('b', 53), NULL, 'a112@exemple.invalid', 'tests 112');
END $$;
SELECT pg_temp.session('editeur.e112', repeat('e2', 32));
SELECT pg_temp.session('titulaire.a112', repeat('a2', 32));

DO $$
DECLARE ee text := repeat('e2', 32); ea text := repeat('a2', 32); el text := repeat('b2', 32); x record; w text; c int; n int;
        off1 uuid; off2 uuid; fn text; avant bigint;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_titulaire_legere_etats(text)', 'cloud_ecran_legere_noter_avis(text,uuid,text,text)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;

    -- Deux officines légères : la première au titulaire « l112 », la seconde à un autre
    SELECT y.officine INTO off1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-112-1', true, 'Pharmacie Légère 112',
        '1 rue des Essais', '0550000112', w, c, 'titulaire.l112', 'Titulaire Légère', NULL, 'legere112@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    SELECT y.officine INTO off2 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-112-2', true, 'Pharmacie Légère 112 bis',
        '2 rue des Essais', '0550000113', w, c, 'titulaire.m112', 'Titulaire Légère bis', NULL, 'legere112b@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    ASSERT off1 IS NOT NULL AND off2 IS NOT NULL, 'officines légères créées';
    PERFORM pg_temp.session('titulaire.l112', el);

    -- ---- États des officines légères du titulaire ----
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_legere_etats(el);
    ASSERT n = 1, 'une seule officine légère pour ce titulaire : ' || n;
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_etats(el);
    ASSERT x.id = off1 AND x.etat = 'active', 'la sienne, active';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_etats(ea)), 'autre titulaire sans officine légère : rien';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_titulaire_legere_etats(%L)', ee)), 'états : titulaire seulement';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_titulaire_legere_etats(%L)', repeat('0', 64))), 'états : session exigée';
    ASSERT (SELECT statut FROM cloud_ecran_legere_etat(ee, pg_temp.code_action(ee), off1, 'suspendue', 'impayé, essai')) = 'ok', 'suspendue';
    ASSERT (SELECT etat FROM cloud_ecran_titulaire_legere_etats(el)) = 'suspendue', 'état suivi';
    UPDATE compte_officine SET retire_le = now() WHERE officine_id = off1;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_etats(el)), 'rattachement retiré : plus rien';

    -- ---- Sort des courriels au journal ----
    SELECT count(*) INTO avant FROM journal_acces_distant WHERE evenement = 'legere_avis';
    PERFORM cloud_ecran_legere_noter_avis(ee, off2, 'etat', 'ok');
    PERFORM cloud_ecran_legere_noter_avis(ee, off2, 'service', 'echec');
    PERFORM cloud_ecran_legere_noter_avis(ee, NULL, 'general', 'sans_reglage');
    PERFORM cloud_ecran_legere_noter_avis(ee, off2, 'autre', 'ok');            -- hors liste : ignoré
    PERFORM cloud_ecran_legere_noter_avis(ee, off2, 'fiche', 'texte libre');   -- hors liste : ignoré
    PERFORM cloud_ecran_legere_noter_avis(ee, gen_random_uuid(), 'fiche', 'ok'); -- officine inconnue : ignoré
    ASSERT (SELECT count(*) FROM journal_acces_distant WHERE evenement = 'legere_avis') = avant + 3, 'trois sorts notés';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'legere_avis' AND officine_id = off2 AND resultat = 'refus' AND objet = 'service:echec'),
        'échec noté en refus';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'legere_avis' AND officine_id IS NULL AND objet = 'general:sans_reglage'),
        'interrupteur général sans réglage';
    ASSERT pg_temp.refuse(format('SELECT cloud_ecran_legere_noter_avis(%L, %L, ''etat'', ''ok'')', el, off2)), 'avis : éditeur seulement';
END $$;

-- ---- Retour puis aller ----
\ir ../retour/112_version_legere_titulaire_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_ecran_titulaire_legere_etats(text)') IS NULL
       AND to_regprocedure('public.cloud_ecran_legere_noter_avis(text,uuid,text,text)') IS NULL, 'retour : fonctions retirées';
END $$;
\ir ../112_version_legere_titulaire.sql
\ir ../112_version_legere_titulaire.sql
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_legere_etats(text)', 'EXECUTE')
       AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_legere_noter_avis(text,uuid,text,text)', 'EXECUTE'), 'aller rejoué deux fois, droits remis';
END $$;

\echo 'Tests 112 : tous réussis'
ROLLBACK;
