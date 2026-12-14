-- =====================================================================
-- Tests du script central 133 (purge des pages vues du stock du groupe à 92 jours ; rappel mensuel de la nomenclature nationale à l'éditeur) et
-- de son retour, en transaction ANNULÉE, sur une base où les scripts centraux jusqu'au 133 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/133_purge_pages_vues_stock_groupe_et_rappel_nomenclature_tests.sql
-- Retour ×2, aller ×2 ; droits ; pages vues : ajout seul gardé (modification et suppression directes refusées), purge des lignes de plus de 92 jours
-- seulement, journal de sécurité ; nomenclature du mois (mois d'Alger, dépôt dans le mois), courriel une fois par mois, à partir de 8 h, nouvel
-- essai après une heure, aucun envoi une fois déposée ou sans adresse d'éditeur ; écran de l'éditeur (le titulaire est refusé).
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

SET client_min_messages = warning;
\ir ../retour/133_purge_pages_vues_stock_groupe_et_rappel_nomenclature_retour.sql
\ir ../retour/133_purge_pages_vues_stock_groupe_et_rappel_nomenclature_retour.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT to_regclass('public.nomenclature_rappel') IS NULL AND to_regprocedure('public.cloud_reseau_groupe_stock_vue_purger()') IS NULL
       AND to_regprocedure('public.cloud_nomenclature_rappel_a_envoyer()') IS NULL AND to_regprocedure('public.cloud_ecran_nomenclature_rappel(text)') IS NULL, 'retour : tout retiré';
    ASSERT (SELECT p.proname FROM pg_trigger t JOIN pg_proc p ON p.oid = t.tgfoid WHERE t.tgname = 'trg_reseau_groupe_stock_vue_ajout_seul') = 'cloud_reseau_journal_ajout_seul',
           'retour : ajout seul sans purge (déclencheur du 130)';
END $$;
\ir ../133_purge_pages_vues_stock_groupe_et_rappel_nomenclature.sql
\ir ../133_purge_pages_vues_stock_groupe_et_rappel_nomenclature.sql
RESET client_min_messages;
-- Rejeu du 130 après le 133 (garde de rejeu, revue du 2026-12-13) : le déclencheur de purge est gardé
SET client_min_messages = warning;
\ir ../130_stock_reseau_groupe_et_majorite.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT (SELECT p.proname FROM pg_trigger t JOIN pg_proc p ON p.oid = t.tgfoid WHERE t.tgname = 'trg_reseau_groupe_stock_vue_ajout_seul') = 'cloud_reseau_groupe_stock_vue_garde',
           'rejeu du 130 : déclencheur de purge du 133 gardé';
END $$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e133', 'Éditeur 133', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e133@exemple.invalid', 'tests 133');
    PERFORM cloud_compte_distant_creer('titulaire.t133', 'Titulaire 133', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't133@exemple.invalid', 'tests 133');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.e133', 'titulaire.t133');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT j, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES (repeat('a8', 32), 'editeur.e133'), (repeat('b8', 32), 'titulaire.t133')) v(j, i) JOIN compte_distant c ON c.identifiant = v.i;
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000133', 'Essai 133 A'), ('bbbbbbbb-0000-0000-0000-000000000133', 'Essai 133 B');

DO $$
DECLARE e text := repeat('a8', 32); ti text := repeat('b8', 32); oa uuid := 'aaaaaaaa-0000-0000-0000-000000000133'; ob uuid := 'bbbbbbbb-0000-0000-0000-000000000133';
        n bigint; avant bigint; fn text; x record; n_journal bigint;
BEGIN
    -- ---- Droits ----
    FOREACH fn IN ARRAY ARRAY['cloud_reseau_groupe_stock_vue_purger()', 'cloud_nomenclature_rappel_a_envoyer()', 'cloud_nomenclature_rappel_noter(boolean)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'API du central seulement : ' || fn;
    END LOOP;
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_nomenclature_rappel(text)', 'EXECUTE'
           ) AND NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_nomenclature_rappel(text)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_ecran_nomenclature_rappel(text)', 'EXECUTE'), 'écran : éditeur par les écrans seulement';
    FOREACH fn IN ARRAY ARRAY['cloud_reseau_groupe_stock_vue_garde()', 'cloud_nomenclature_mois(timestamptz)', 'cloud_nomenclature_rappel_a_envoyer_a(timestamptz)',
                              'cloud_nomenclature_rappel_noter_a(boolean,timestamptz)'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'interne : ' || fn;
    END LOOP;
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'nomenclature_rappel', 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', 'nomenclature_rappel', 'SELECT')
       AND NOT has_table_privilege('public', 'nomenclature_rappel', 'SELECT'), 'table du rappel fermée';
    ASSERT (SELECT count(*) FROM nomenclature_rappel) = 1, 'une seule ligne après deux rejeux';

    -- ---- Pages vues : ajout seul gardé, purge à 92 jours ----
    SELECT count(*) INTO avant FROM reseau_groupe_stock_vue;
    INSERT INTO reseau_groupe_stock_vue (le, officine_cherche, officine_consultee, page, filtre) VALUES
        (now() - interval '100 days', oa, ob, 1, false), (now() - interval '93 days', oa, ob, 2, true),
        (now() - interval '91 days', oa, ob, 3, false), (now() - interval '1 day', ob, oa, 1, false);
    BEGIN DELETE FROM reseau_groupe_stock_vue WHERE page = 1 AND le > now() - interval '2 days'; ASSERT false, 'suppression directe refusée'; EXCEPTION WHEN raise_exception THEN NULL; END;
    BEGIN DELETE FROM reseau_groupe_stock_vue WHERE le < now() - interval '99 days'; ASSERT false, 'suppression directe d''une vieille ligne refusée aussi'; EXCEPTION WHEN raise_exception THEN NULL; END;
    BEGIN UPDATE reseau_groupe_stock_vue SET page = 9 WHERE le < now() - interval '99 days'; ASSERT false, 'modification refusée'; EXCEPTION WHEN raise_exception THEN NULL; END;
    SELECT count(*) INTO n_journal FROM journal_securite WHERE evenement = 'reseau_groupe_stock_vue_purge';
    n := cloud_reseau_groupe_stock_vue_purger();
    ASSERT n >= 2, 'au moins les deux lignes de plus de 92 jours sont purgées';
    ASSERT (SELECT count(*) FROM reseau_groupe_stock_vue WHERE officine_cherche IN (oa, ob)) = 2, 'restent : 91 jours et 1 jour';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_groupe_stock_vue WHERE le < now() - interval '92 days'), 'plus aucune ligne de plus de 92 jours';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'reseau_groupe_stock_vue_purge') = n_journal + 1, 'purge notée au journal de sécurité';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reseau_groupe_stock_vue_purge' AND detail ~ '[0-9a-f]{8}-[0-9a-f]{4}'), 'journal : aucun identifiant';
    ASSERT cloud_reseau_groupe_stock_vue_purger() = 0, 'seconde purge : rien';
    ASSERT coalesce(current_setting('pharma.stock_vue_purge', true), '') <> 'oui', 'variable de purge remise à zéro';
    BEGIN DELETE FROM reseau_groupe_stock_vue WHERE le > now() - interval '2 days'; ASSERT false, 'hors purge : toujours refusé'; EXCEPTION WHEN raise_exception THEN NULL; END;

    -- ---- Mois de la nomenclature (fuseau d'Alger) ----
    ASSERT (SELECT mois FROM cloud_nomenclature_mois('2099-03-31 22:30:00+00')) = '2099-03-01', 'avant minuit d''Alger : mars';
    ASSERT (SELECT mois FROM cloud_nomenclature_mois('2099-03-31 23:30:00+00')) = '2099-04-01', 'après minuit d''Alger : avril';
    ASSERT NOT (SELECT deposee FROM cloud_nomenclature_mois('2099-03-15 10:00:00+01')), 'rien déposé en mars 2099';

    -- ---- Courriel de rappel : une fois par mois, à partir de 8 h, un essai par heure, jamais une fois déposée ----
    ASSERT (SELECT count(*) FROM cloud_nomenclature_rappel_a_envoyer_a('2099-03-01 06:30:00+01') WHERE a_envoyer) = 0, 'avant 8 h : rien';
    SELECT * INTO x FROM cloud_nomenclature_rappel_a_envoyer_a('2099-03-01 08:30:00+01');
    ASSERT x.a_envoyer AND x.mois = '2099-03-01' AND 'e133@exemple.invalid' = ANY (x.destinataires), 'le 1er à 8 h 30 : à envoyer à l''éditeur';
    PERFORM cloud_nomenclature_rappel_noter_a(false, '2099-03-01 08:30:00+01');
    ASSERT NOT (SELECT a_envoyer FROM cloud_nomenclature_rappel_a_envoyer_a('2099-03-01 08:45:00+01')), 'après un échec : pas avant une heure';
    ASSERT (SELECT a_envoyer FROM cloud_nomenclature_rappel_a_envoyer_a('2099-03-01 09:31:00+01')), 'une heure après un échec : nouvel essai';
    PERFORM cloud_nomenclature_rappel_noter_a(true, '2099-03-01 09:31:00+01');
    ASSERT NOT (SELECT a_envoyer FROM cloud_nomenclature_rappel_a_envoyer_a('2099-03-01 15:00:00+01')), 'parti : plus rien le même mois';
    ASSERT NOT (SELECT a_envoyer FROM cloud_nomenclature_rappel_a_envoyer_a('2099-03-31 21:00:00+00')), 'parti : plus rien jusqu''à la fin du mois';
    ASSERT (SELECT a_envoyer FROM cloud_nomenclature_rappel_a_envoyer_a('2099-04-01 08:05:00+01')), 'le mois suivant : un nouveau rappel';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'nomenclature_rappel_courriel' AND detail LIKE '%NON envoyé%') >= 1
       AND (SELECT count(*) FROM journal_securite WHERE evenement = 'nomenclature_rappel_courriel' AND detail NOT LIKE '%NON envoyé%') >= 1, 'journal : envoi et échec';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'nomenclature_rappel_courriel' AND detail LIKE '%@%'), 'journal : aucune adresse';

    -- Déposée dans le mois : plus de rappel
    INSERT INTO referentiel_fichier (nature, libelle, fichier, contenu, empreinte, octets, auteur, importe_le)
    VALUES ('nomenclature', 'Nomenclature Avril 2099', 'avril.xlsx', '\x504b0304'::bytea, repeat('d', 64), 4, 'tests 133', '2099-04-01 10:00:00+01');
    SELECT * INTO x FROM cloud_nomenclature_mois('2099-04-02 09:00:00+01');
    ASSERT x.deposee AND x.derniere_le = '2099-04-01 10:00:00+01', 'déposée en avril 2099';
    ASSERT NOT (SELECT a_envoyer FROM cloud_nomenclature_rappel_a_envoyer_a('2099-04-02 09:00:00+01')), 'déposée : aucun courriel';
    ASSERT NOT (SELECT deposee FROM cloud_nomenclature_mois('2099-05-01 09:00:00+01')), 'mai 2099 : de nouveau à déposer (le dépôt d''avril ne compte pas)';
    ASSERT (SELECT a_envoyer FROM cloud_nomenclature_rappel_a_envoyer_a('2099-05-02 09:00:00+01')), 'mai : nouveau rappel';

    -- Aucun éditeur actif avec une adresse : rien à envoyer
    UPDATE compte_distant SET actif = false WHERE role = 'editeur';
    SELECT * INTO x FROM cloud_nomenclature_rappel_a_envoyer_a('2099-05-03 09:00:00+01');
    ASSERT NOT x.a_envoyer AND cardinality(x.destinataires) = 0, 'sans destinataire : rien';
    UPDATE compte_distant SET actif = true WHERE identifiant = 'editeur.e133';

    -- ---- Écran de l'éditeur (bandeau) ----
    SELECT * INTO x FROM cloud_ecran_nomenclature_rappel(e);
    ASSERT x.mois = date_trunc('month', now() AT TIME ZONE 'Africa/Algiers')::date, 'écran : mois courant';
    ASSERT x.deposee = EXISTS (SELECT 1 FROM referentiel_fichier f WHERE f.nature = 'nomenclature'
                               AND f.importe_le >= date_trunc('month', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers'), 'écran : déposée ou non, selon les fichiers gardés';
    INSERT INTO referentiel_fichier (nature, libelle, fichier, contenu, empreinte, octets, auteur)
    VALUES ('nomenclature', 'Nomenclature du mois courant', 'courant.xlsx', '\x504b0304'::bytea, repeat('e', 64), 4, 'tests 133');
    SELECT * INTO x FROM cloud_ecran_nomenclature_rappel(e);
    ASSERT x.deposee AND x.derniere_le IS NOT NULL, 'écran : après un dépôt dans le mois, plus de bandeau';
    BEGIN PERFORM * FROM cloud_ecran_nomenclature_rappel(ti); ASSERT false, 'le titulaire est refusé'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN PERFORM * FROM cloud_ecran_nomenclature_rappel(repeat('0', 64)); ASSERT false, 'sans session : refusé'; EXCEPTION WHEN invalid_authorization_specification THEN NULL; END;
END $$;

ROLLBACK;
\echo 'Tests du script central 133 : tous réussis (transaction annulée)'
