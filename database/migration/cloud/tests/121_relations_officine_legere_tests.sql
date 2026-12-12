-- =====================================================================
-- Tests du script 121 (lot 6 H2-1 : mise en relation d'une officine équipée avec une officine légère) et de son retour, en transaction
-- ANNULÉE, sur une base où les scripts centraux jusqu'au 121 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/121_relations_officine_legere_tests.sql
-- Droits ; demande par n° d'agrément (non trouvée : inconnue, équipée, service fermé ; espaces et casse ignorés ; idempotente ; déjà
-- reliée) ; aucune énumération ; 10 essais par jour ; acceptation (code) et refus (sans code) par le titulaire léger ; officine d'un
-- autre refusée ; service fermé ; demandes vers la légère (relation exigée, service fermé), file avec la fiche de la légère ; retrait des
-- deux côtés (demandes ouvertes annulées) ; journal sans nom d'officine ; retour refusé puis forcé, aller rejoué deux fois.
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
CREATE FUNCTION pg_temp.poste(p_officine uuid) RETURNS void LANGUAGE sql AS $$ SELECT set_config('app.officine_id', p_officine::text, true) $$;

-- Deux officines équipées (A, B) avec certificat ; A visible dans reseau_officine (nom, téléphone, wilaya, commune)
INSERT INTO officine (id, libelle, agrement_numero) VALUES ('aaaaaaaa-0000-0000-0000-000000000121', 'Essai 121 A', 'AG-EQ-121'),
                                                           ('bbbbbbbb-0000-0000-0000-000000000121', 'Essai 121 B', NULL);
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 61) || '121', 'aaaaaaaa-0000-0000-0000-000000000121', 'principal', '1211', now() + interval '1 year'),
       (repeat('b', 61) || '121', 'bbbbbbbb-0000-0000-0000-000000000121', 'principal', '1212', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000121', 'Pharmacie Équipée 121', '021000121', '16', 'Alger-Centre')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code, commune = EXCLUDED.commune;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e121', 'Éditeur 121', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e121@exemple.invalid', 'tests 121');
END $$;
SELECT pg_temp.session('editeur.e121', repeat('e1', 32));

DO $$
DECLARE ee text := repeat('e1', 32); el text := repeat('21', 32); em text := repeat('22', 32);
        ca text := repeat('a', 61) || '121'; cb text := repeat('b', 61) || '121';
        oa uuid := 'aaaaaaaa-0000-0000-0000-000000000121'; ob uuid := 'bbbbbbbb-0000-0000-0000-000000000121';
        l jsonb := '[{"produit": "DOLIPRANE 1000 MG CPR B/8", "quantite": 2}]';
        w text; c int; l1 uuid; l2 uuid; x record; n int; rel uuid; rel2 uuid; d1 uuid; fn text; s text;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'relation_legere', 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', 'relation_legere', 'SELECT')
       AND NOT has_table_privilege('pharma_cloud_api', 'relation_legere', 'INSERT'), 'aucun droit direct sur la table';
    FOREACH fn IN ARRAY ARRAY['cloud_poste_relation_demander(text,text)', 'cloud_poste_relation_retirer(text,uuid)', 'cloud_poste_relations(text)',
                              'cloud_poste_confrere_officines(text)', 'cloud_poste_confrere_demander(text,uuid,text,text,boolean,jsonb)',
                              'cloud_poste_confrere_file(text,timestamptz)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'API des postes seulement : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_titulaire_legere_relations(text,uuid,text,integer,integer)',
                              'cloud_ecran_titulaire_legere_relation_repondre(text,text,uuid,uuid,boolean)',
                              'cloud_ecran_titulaire_legere_relation_retirer(text,text,uuid,uuid)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['cloud_relation_legere_acceptee(uuid,uuid)', 'cloud_relation_legere_retirer(uuid,text,uuid,text)'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'interne à personne : ' || fn;
    END LOOP;

    -- Deux officines légères : L1 (service « echanges » ouvert), L2 (service fermé pour elle)
    SELECT y.officine INTO l1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-121-1', true, 'Pharmacie Légère 121',
        '1 rue des Essais', '0550000121', w, c, 'titulaire.l121', 'Titulaire Légère', NULL, 'legere121@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    SELECT y.officine INTO l2 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-121-2', true, 'Pharmacie Légère 121 bis',
        '2 rue des Essais', '0550000122', w, c, 'titulaire.m121', 'Titulaire Légère bis', NULL, 'legere121b@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    ASSERT l1 IS NOT NULL AND l2 IS NOT NULL, 'officines légères créées';
    UPDATE legere_service SET ouvert = true WHERE service = 'echanges';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;
    PERFORM pg_temp.session('titulaire.l121', el);
    PERFORM pg_temp.session('titulaire.m121', em);

    -- ---- Certificat exigé ----
    PERFORM pg_temp.poste(oa);
    BEGIN PERFORM * FROM cloud_poste_relation_demander(cb, 'AG-L-121-1'); ASSERT false, 'certificat d''une autre officine refusé'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN PERFORM * FROM cloud_poste_relations(NULL); ASSERT false, 'certificat absent refusé'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;

    -- ---- Recherche : même réponse pour tout échec (aucune énumération) ----
    ASSERT (SELECT statut FROM cloud_poste_relation_demander(ca, 'AG-INCONNU-121')) = 'non_trouvee', 'agrément inconnu';
    PERFORM pg_temp.poste(ob);
    ASSERT (SELECT statut FROM cloud_poste_relation_demander(cb, 'AG-EQ-121')) = 'non_trouvee', 'officine équipée : non trouvée';
    PERFORM pg_temp.poste(oa);
    ASSERT (SELECT statut FROM cloud_poste_relation_demander(ca, 'AG-L-121-2')) = 'non_trouvee', 'service fermé : non trouvée';
    ASSERT (SELECT statut FROM cloud_poste_relation_demander(ca, '')) = 'non_trouvee', 'agrément vide : non trouvée';
    ASSERT (SELECT relation_id FROM cloud_poste_relation_demander(ca, 'AG-INCONNU-121')) IS NULL, 'aucun identifiant rendu';
    ASSERT NOT EXISTS (SELECT 1 FROM relation_legere WHERE equipee = oa), 'aucune relation créée par les échecs';

    -- ---- Demande (espaces et casse ignorés), idempotente ----
    SELECT * INTO x FROM cloud_poste_relation_demander(ca, '  ag-l-121-1 ');
    ASSERT x.statut = 'envoyee' AND x.relation_id IS NOT NULL, 'demande envoyée'; rel := x.relation_id;
    ASSERT (SELECT relation_id FROM cloud_poste_relation_demander(ca, 'AG-L-121- 1')) = rel, 'même relation rendue';
    ASSERT (SELECT count(*) FROM relation_legere WHERE equipee = oa) = 1, 'une seule relation';
    SELECT * INTO x FROM cloud_poste_relations(ca);
    ASSERT x.relation_id = rel AND x.etat = 'demandee' AND x.legere IS NULL AND x.nom IS NULL AND x.telephone IS NULL, 'en attente : identité de la légère cachée';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_confrere_officines(ca) WHERE relation = 'legere'), 'pas encore parmi les officines à qui demander';
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12101', 'Amina H.', true, l)) = 'relation', 'demande vers la légère : relation exigée';

    -- ---- Écran du titulaire léger : liste ----
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_legere_relations(el, l1, NULL, 1, 20);
    ASSERT n = 1, 'une relation à accepter : ' || n;
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_relations(el, l1, 'demandee', 1, 20);
    ASSERT x.id = rel AND x.officine = 'Pharmacie Équipée 121' AND x.wilaya_code = '16' AND x.wilaya IS NOT NULL AND x.commune = 'Alger-Centre'
       AND x.telephone = '021000121' AND x.total = 1, 'équipée : nom, wilaya (code et nom), commune, téléphone';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_relations(el, l2, NULL, 1, 20)), 'officine d''un autre : rien';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_relations(em, l2, NULL, 1, 20)), 'service fermé : rien';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_relations(el, l1, 'acceptee', 1, 20)), 'filtre par état';

    -- ---- Réponse : refus de forme, code exigé pour accepter ----
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(em, pg_temp.code_action(em), l1, rel, true) = 'refuse', 'officine d''un autre';
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, gen_random_uuid(), true) = 'inconnue', 'relation inconnue';
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel, NULL) = 'choix', 'ni accepter ni refuser';
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, repeat('f', 64), l1, rel, true) <> 'ok', 'code faux';
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, NULL, l1, rel, true) <> 'ok', 'code absent';
    ASSERT (SELECT etat FROM relation_legere WHERE id = rel) = 'demandee', 'toujours en attente';
    BEGIN
        PERFORM cloud_ecran_titulaire_legere_relation_repondre(ee, pg_temp.code_action(ee), l1, rel, true);
        RAISE EXCEPTION 'éditeur accepté comme titulaire';
    EXCEPTION WHEN insufficient_privilege OR invalid_authorization_specification THEN NULL;
    END;
    UPDATE legere_service_officine SET ouvert = false WHERE service = 'echanges' AND officine_id = l1;
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel, true) = 'service', 'service fermé : refus';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;

    -- ---- Acceptation ----
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel, true) = 'ok', 'acceptée';
    ASSERT (SELECT etat = 'acceptee' AND repondue_par IS NOT NULL AND repondue_le IS NOT NULL FROM relation_legere WHERE id = rel), 'état et auteur';
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel, false) = 'fige', 'déjà répondue';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'legere_relation_acceptee'), 'journal de sécurité';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_relations(ca);
    ASSERT x.etat = 'acceptee' AND x.legere = l1 AND x.nom = 'Pharmacie Légère 121' AND x.telephone = '0550000121' AND x.wilaya_code = w AND x.commune IS NOT NULL,
        'acceptée : identité de la légère rendue';
    ASSERT (SELECT relation FROM cloud_poste_confrere_officines(ca) WHERE officine_id = l1) = 'legere', 'légère reliée parmi les officines à qui demander';
    ASSERT (SELECT statut FROM cloud_poste_relation_demander(ca, 'AG-L-121-1')) = 'deja_reliee', 'déjà reliée';

    -- ---- Demande vers la légère reliée ; file : fiche de la légère ----
    SELECT * INTO x FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12101', 'Amina H.', true, l);
    ASSERT x.statut = 'ok' AND x.demande_id IS NOT NULL, 'demande déposée'; d1 := x.demande_id;
    SELECT * INTO x FROM cloud_poste_confrere_file(ca) WHERE demande_id = d1;
    ASSERT x.officine_nom = 'Pharmacie Légère 121' AND x.officine_telephone = '0550000121' AND x.officine_wilaya = w, 'file : nom, téléphone, wilaya de la légère';
    UPDATE legere_service_officine SET ouvert = false WHERE service = 'echanges' AND officine_id = l1;
    PERFORM pg_temp.poste(oa);
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12102', 'Amina H.', true, l)) = 'service_ferme', 'service de la légère fermé';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;
    -- B (non reliée) ne peut pas demander à la légère
    PERFORM pg_temp.poste(ob);
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(cb, l1, 'DEM-2026-12103', 'Karim B.', true, l)) = 'relation', 'autre équipée : relation exigée';
    ASSERT (SELECT statut FROM cloud_poste_relation_retirer(cb, rel)) = 'inconnu', 'retrait par une autre équipée : inconnu';

    -- ---- Retrait par le titulaire léger : code exigé, demandes ouvertes annulées ----
    ASSERT cloud_ecran_titulaire_legere_relation_retirer(el, repeat('f', 64), l1, rel) <> 'ok', 'retrait : code faux';
    ASSERT cloud_ecran_titulaire_legere_relation_retirer(em, pg_temp.code_action(em), l1, rel) = 'refuse', 'retrait : officine d''un autre';
    ASSERT cloud_ecran_titulaire_legere_relation_retirer(el, pg_temp.code_action(el), l1, rel) = 'ok', 'retirée par la légère';
    ASSERT (SELECT etat = 'retiree' AND retiree_par = 'legere' AND retiree_compte IS NOT NULL FROM relation_legere WHERE id = rel), 'retrait noté';
    ASSERT (SELECT etat = 'annulee' AND raison = 'Relation retirée' FROM demande_officine WHERE id = d1), 'demande ouverte annulée';
    ASSERT cloud_ecran_titulaire_legere_relation_retirer(el, pg_temp.code_action(el), l1, rel) = 'fige', 'déjà retirée';
    PERFORM pg_temp.poste(oa);
    ASSERT (SELECT etat || ':' || retiree_par FROM cloud_poste_relations(ca) WHERE relation_id = rel) = 'retiree:legere', 'le poste voit le retrait';
    ASSERT (SELECT legere FROM cloud_poste_relations(ca) WHERE relation_id = rel) IS NULL, 'identité de nouveau cachée';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_confrere_officines(ca) WHERE relation = 'legere'), 'plus parmi les officines à qui demander';
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12104', 'Amina H.', true, l)) = 'relation', 'plus de demande après retrait';

    -- ---- Nouvelle demande, refusée sans code ----
    SELECT relation_id INTO rel2 FROM cloud_poste_relation_demander(ca, 'AG-L-121-1');
    ASSERT rel2 IS NOT NULL AND rel2 <> rel, 'nouvelle relation après un retrait';
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, NULL, l1, rel2, false) = 'ok', 'refus sans code';
    ASSERT (SELECT etat FROM relation_legere WHERE id = rel2) = 'refusee', 'refusée';
    PERFORM pg_temp.poste(oa);
    ASSERT (SELECT etat FROM cloud_poste_relations(ca) WHERE relation_id = rel2) = 'refusee', 'le poste voit le refus';

    -- ---- Retrait par l'équipée (demande en attente, puis relation acceptée) ----
    SELECT relation_id INTO rel2 FROM cloud_poste_relation_demander(ca, 'AG-L-121-1');
    ASSERT (SELECT statut FROM cloud_poste_relation_retirer(ca, rel2)) = 'ok', 'demande en attente retirée par l''équipée';
    ASSERT (SELECT etat || ':' || retiree_par FROM relation_legere WHERE id = rel2) = 'retiree:equipee', 'retrait par l''équipée noté';
    ASSERT (SELECT statut FROM cloud_poste_relation_retirer(ca, rel2)) = 'ok', 'retrait répété : même résultat';
    ASSERT (SELECT statut FROM cloud_poste_relation_retirer(ca, gen_random_uuid())) = 'inconnu', 'relation inconnue';
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel2, true) = 'fige', 'demande retirée : plus d''acceptation';
    PERFORM pg_temp.poste(oa);
    SELECT relation_id INTO rel2 FROM cloud_poste_relation_demander(ca, 'AG-L-121-1');
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel2, true) = 'ok', 'acceptée de nouveau';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12105', 'Amina H.', false, l);
    ASSERT x.statut = 'ok', 'demande vers la légère'; d1 := x.demande_id;
    ASSERT (SELECT statut FROM cloud_poste_relation_retirer(ca, rel2)) = 'ok', 'relation acceptée retirée par l''équipée';
    ASSERT (SELECT etat = 'annulee' AND raison = 'Relation retirée' FROM demande_officine WHERE id = d1), 'demande ouverte annulée (retrait de l''équipée)';

    -- ---- Journal : aucun nom d'officine ni agrément ----
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.evenement LIKE '%relation%'
                       AND (j.detail ILIKE '%Légère 121%' OR j.detail ILIKE '%Équipée 121%' OR j.detail ILIKE '%AG-L-121%')), 'journal sans nom ni agrément';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'relation_legere_recue'), 'journal de la légère';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = oa AND j.evenement = 'relation_legere_retiree'), 'journal de l''équipée';

    -- ---- 10 essais par jour (officine B) ----
    PERFORM pg_temp.poste(ob);
    SELECT count(*) INTO n FROM journal_securite j WHERE j.officine_id = ob AND j.evenement LIKE 'relation_legere_%';
    FOR i IN 1 .. 10 - n LOOP
        s := (SELECT statut FROM cloud_poste_relation_demander(cb, 'AG-INCONNU-' || i));
        ASSERT s = 'non_trouvee', 'essai ' || i || ' : ' || s;
    END LOOP;
    ASSERT (SELECT statut FROM cloud_poste_relation_demander(cb, 'AG-L-121-1')) = 'limite', '11e essai du jour : limite';
    ASSERT NOT EXISTS (SELECT 1 FROM relation_legere WHERE equipee = ob), 'limite : aucune relation';
END $$;

-- ---- Retour refusé tant qu'il existe des relations (erreur attendue ci-dessous) ----
\set ON_ERROR_STOP 0
SAVEPOINT avant_retour_refuse;
\ir ../retour/121_relations_officine_legere_retour.sql
ROLLBACK TO SAVEPOINT avant_retour_refuse;
\set ON_ERROR_STOP 1
DO $$ BEGIN
    ASSERT to_regclass('public.relation_legere') IS NOT NULL, 'retour refusé : rien de retiré';
END $$;
SET LOCAL tracodex.retour_121_force = 'oui';
\ir ../retour/121_relations_officine_legere_retour.sql
\ir ../retour/121_relations_officine_legere_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.relation_legere') IS NULL AND to_regprocedure('public.cloud_poste_relation_demander(text,text)') IS NULL
       AND to_regprocedure('public.cloud_ecran_titulaire_legere_relations(text,uuid,text,integer,integer)') IS NULL, 'retour : tout retiré';
    ASSERT pg_get_function_result('public.cloud_poste_confrere_officines(text)'::regprocedure) NOT LIKE '%relation%'
       AND has_function_privilege('pharma_cloud_api', 'cloud_poste_confrere_officines(text)', 'EXECUTE'), 'retour : fonction du 109 remise avec ses droits';
END $$;
\ir ../121_relations_officine_legere.sql
\ir ../121_relations_officine_legere.sql
DO $$ BEGIN
    ASSERT to_regclass('public.relation_legere') IS NOT NULL
       AND pg_get_function_result('public.cloud_poste_confrere_officines(text)'::regprocedure) LIKE '%relation text%'
       AND has_function_privilege('pharma_cloud_api', 'cloud_poste_confrere_officines(text)', 'EXECUTE')
       AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_legere_relation_repondre(text,text,uuid,uuid,boolean)', 'EXECUTE'),
       'aller rejoué deux fois, droits remis';
END $$;

\echo 'Tests 121 : tous réussis'
ROLLBACK;
