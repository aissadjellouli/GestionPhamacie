-- =====================================================================
-- Tests du script 123 (lot 6 H2-3 : remise par une officine légère et registre de ses échanges) et de son retour, en transaction
-- ANNULÉE, sur une base où les scripts centraux jusqu'au 123 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/123_remise_registre_officine_legere_tests.sql
-- Droits ; prix par boîte (lignes accordées, bornes, 2 décimales) ; remise (officine d'un autre, inconnue, pas acceptée, échue, service
-- fermé, relation retirée, lots, prix, code exigé ; réussite : demande « remise » vue par le poste, ligne « donné » au registre, journal
-- de sécurité ; répétée : figée) ; registre (solde après chaque ligne, filtres, ligne contestée à part, lisible service fermé) ; un
-- échange pour l'impression (les deux officines) ; balance ; courriels de remise (adresse, 3 essais, journal sans adresse ni produit) ;
-- retour, puis aller rejoué deux fois.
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

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000123', 'Essai 123 A');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 61) || '123', 'aaaaaaaa-0000-0000-0000-000000000123', 'principal', '1231', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000123', 'Pharmacie Équipée 123', '021000123', '16', 'Alger-Centre')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code, commune = EXCLUDED.commune;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e123', 'Éditeur 123', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e123@exemple.invalid', 'tests 123');
END $$;
SELECT pg_temp.session('editeur.e123', repeat('e3', 32));

DO $$
DECLARE ee text := repeat('e3', 32); el text := repeat('41', 32); em text := repeat('42', 32);
        ca text := repeat('a', 61) || '123'; oa uuid := 'aaaaaaaa-0000-0000-0000-000000000123';
        l jsonb := '[{"produit": "DOLIPRANE 1000 MG CPR B/8", "num_enregistrement": "N-123", "quantite": 3}, {"produit": "SPASFON CPR B/30", "quantite": 2}]';
        acc jsonb := '[{"rang":1,"quantite":2},{"rang":2,"quantite":0}]';
        lots jsonb := '[{"rang":1,"lot":"LOT-A","peremption":"2031-01-31","quantite":1},{"rang":1,"lot":"LOT-B","peremption":"2031-06-30","quantite":1}]';
        prix jsonb := '[{"rang":1,"prix":150.5}]';
        w text; c int; l1 uuid; l2 uuid; x record; n int; rel uuid; d1 uuid; d2 uuid; d3 uuid; e1 uuid; fn text; v text;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'echange_legere', 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', 'echange_legere', 'SELECT'),
        'aucun droit direct sur le registre';
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_titulaire_legere_demande_remettre(text,text,uuid,uuid,jsonb,jsonb)',
                              'cloud_ecran_titulaire_legere_echanges(text,uuid,uuid,text,date,date,integer,integer)',
                              'cloud_ecran_titulaire_legere_echange(text,uuid,uuid)',
                              'cloud_ecran_titulaire_legere_balance(text,uuid,date,date,integer,integer)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['cloud_legere_echanges_avis_a_envoyer(integer)', 'cloud_legere_echanges_avis_noter(uuid,boolean)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'API du central seulement : ' || fn;
    END LOOP;
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_legere_prix_remise(jsonb,jsonb)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_legere_prix_remise(jsonb,jsonb)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_legere_prix_remise(jsonb,jsonb)', 'EXECUTE'), 'interne : prix';

    -- ---- Prix par boîte ----
    ASSERT cloud_legere_prix_remise(acc, prix) = '[{"rang":1,"prix":150.5}]'::jsonb, 'prix de la ligne accordée';
    ASSERT cloud_legere_prix_remise(acc, '[{"rang":1,"prix":0}]') IS NULL, 'prix nul refusé';
    ASSERT cloud_legere_prix_remise(acc, '[{"rang":1,"prix":1000000}]') IS NULL, 'prix trop grand';
    ASSERT cloud_legere_prix_remise(acc, '[{"rang":1,"prix":1.005}]') IS NULL, '3 décimales refusées';
    ASSERT cloud_legere_prix_remise(acc, '[{"rang":1,"prix":"150"}]') IS NULL, 'prix en texte refusé';
    ASSERT cloud_legere_prix_remise(acc, '[]') IS NULL, 'prix manquant';
    ASSERT cloud_legere_prix_remise(acc, '[{"rang":1,"prix":10},{"rang":2,"prix":10}]') IS NULL, 'prix d''une ligne non accordée';
    ASSERT cloud_legere_prix_remise(acc, NULL) IS NULL, 'aucun prix';

    -- Deux officines légères : L1 (service ouvert, reliée à A), L2 (service fermé)
    SELECT y.officine INTO l1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-123-1', true, 'Pharmacie Légère 123',
        '1 rue des Essais', '0550000124', w, c, 'titulaire.l123', 'Titulaire Légère', NULL, 'legere123@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    SELECT y.officine INTO l2 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-123-2', true, 'Pharmacie Légère 123 bis',
        '2 rue des Essais', '0550000125', w, c, 'titulaire.m123', 'Titulaire Légère bis', NULL, 'legere123b@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    UPDATE legere_service SET ouvert = true WHERE service = 'echanges';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;
    PERFORM pg_temp.session('titulaire.l123', el);
    PERFORM pg_temp.session('titulaire.m123', em);
    PERFORM pg_temp.poste(oa);
    SELECT relation_id INTO rel FROM cloud_poste_relation_demander(ca, 'AG-L-123-1');
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel, true) = 'ok', 'relation acceptée';

    -- Demande d1 de A, acceptée en partie (2 boîtes du produit 1)
    PERFORM pg_temp.poste(oa);
    SELECT demande_id INTO d1 FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12301', 'Amina H.', true, l);
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d1, lots, prix) = 'fige', 'pas encore acceptée : figée';
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d1, true, NULL, NULL, acc) = 'ok', 'acceptée';

    -- ---- Remise : refus ----
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(em, pg_temp.code_action(em), l1, d1, lots, prix) = 'refuse', 'officine d''un autre';
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, gen_random_uuid(), lots, prix) = 'inconnue', 'inconnue';
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d1,
        '[{"rang":1,"lot":"LOT-A","peremption":"2031-01-31","quantite":1}]', prix) = 'lots', 'boîtes accordées pas toutes remises';
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d1,
        '[{"rang":1,"lot":"LOT-A","peremption":"2020-01-31","quantite":2}]', prix) = 'lots', 'péremption passée';
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d1,
        '[{"rang":2,"lot":"LOT-A","peremption":"2031-01-31","quantite":2}]', prix) = 'lots', 'ligne non accordée';
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d1, lots, '[{"rang":1,"prix":0}]') = 'prix', 'prix invalide';
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d1, lots, NULL) = 'prix', 'prix absent';
    UPDATE legere_service_officine SET ouvert = false WHERE service = 'echanges' AND officine_id = l1;
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d1, lots, prix) = 'service', 'service fermé';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;
    UPDATE relation_legere SET etat = 'retiree', retiree_le = now(), retiree_par = 'equipee' WHERE id = rel;   -- sans annuler la demande (cas limite)
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d1, lots, prix) = 'relation', 'relation retirée';
    UPDATE relation_legere SET etat = 'acceptee', retiree_le = NULL, retiree_par = NULL WHERE id = rel;
    DELETE FROM code_second_facteur WHERE session_id = (SELECT id FROM session_distante WHERE empreinte_jeton = el);
    v := cloud_ecran_titulaire_legere_demande_remettre(el, repeat('c', 64), l1, d1, lots, prix);
    ASSERT v <> 'ok', 'code exigé (aucun code demandé) : ' || v;
    v := cloud_ecran_titulaire_legere_demande_remettre(el, NULL, l1, d1, lots, prix);
    ASSERT v <> 'ok', 'code absent : ' || v;
    ASSERT (SELECT etat FROM demande_officine WHERE id = d1) = 'acceptee' AND NOT EXISTS (SELECT 1 FROM echange_legere WHERE legere = l1),
        'rien de remis ni d''inscrit après un refus';
    BEGIN
        PERFORM cloud_ecran_titulaire_legere_demande_remettre(ee, pg_temp.code_action(ee), l1, d1, lots, prix);
        RAISE EXCEPTION 'éditeur accepté comme titulaire';
    EXCEPTION WHEN insufficient_privilege OR invalid_authorization_specification THEN NULL;
    END;

    -- ---- Remise réussie ----
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d1, lots, prix) = 'ok', 'remise';
    ASSERT (SELECT etat = 'remise' AND jsonb_array_length(remise) = 2 FROM demande_officine WHERE id = d1), 'demande remise (deux lots)';
    SELECT * INTO x FROM echange_legere WHERE demande_id = d1;
    ASSERT x.legere = l1 AND x.confrere = oa AND x.sens = 'donne' AND x.demande_numero = 'DEM-2026-12301' AND x.valeur = 301.00 AND x.etat = 'valide'
       AND jsonb_array_length(x.lignes) = 2 AND x.lignes -> 0 ->> 'produit' = 'DOLIPRANE 1000 MG CPR B/8' AND x.lignes -> 0 ->> 'lot' = 'LOT-A'
       AND (x.lignes -> 0 ->> 'prix')::numeric = 150.5 AND x.lignes -> 0 ->> 'num_enregistrement' = 'N-123', 'ligne « donné » au registre, valeur 2 × 150,50';
    e1 := x.id;
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_confrere_file(ca) WHERE demande_id = d1;
    ASSERT x.etat = 'remise' AND jsonb_array_length(x.remise) = 2 AND x.remise -> 0 ->> 'lot' = 'LOT-A', 'le poste voit la remise et les lots';
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d1, lots, prix) = 'fige', 'remise répétée : figée';
    ASSERT (SELECT count(*) FROM echange_legere WHERE demande_id = d1) = 1, 'une seule ligne au registre';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'legere_demande_remise' AND j.detail LIKE '%DEM-2026-12301%301.00 DA%'),
        'journal de sécurité de la remise';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = oa AND j.evenement = 'confrere_demande_remise'), 'journal de l''équipée';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.evenement LIKE '%remise%' AND (j.detail ILIKE '%DOLIPRANE%' OR j.detail ILIKE '%Amina%')),
        'journal sans produit ni employé';

    -- Demande échue : refusée
    PERFORM pg_temp.poste(oa);
    SELECT demande_id INTO d2 FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12302', 'Amina H.', true, l);
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d2, true, NULL, NULL, acc) = 'ok', 'acceptée (2)';
    UPDATE demande_officine SET echeance = now() - interval '1 second' WHERE id = d2;
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d2, lots, prix) = 'expiree', 'échue';

    -- Deuxième remise (1 boîte à 100 DA), puis un échange reçu (50 DA) et une ligne contestée (ajoutés directement : H2-4 et H2-5)
    PERFORM pg_temp.poste(oa);
    SELECT demande_id INTO d3 FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12303', 'Amina H.', false, l);
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d3, true, NULL, NULL, '[{"rang":1,"quantite":0},{"rang":2,"quantite":1}]') = 'ok', 'acceptée (3)';
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d3,
        '[{"rang":2,"lot":"LOT-S","peremption":"2032-02-29","quantite":1}]', '[{"rang":2,"prix":100}]') = 'ok', 'remise (3)';
    UPDATE echange_legere SET echange_le = now() - interval '2 days' WHERE id = e1;
    INSERT INTO echange_legere (legere, confrere, sens, lignes, valeur, echange_le)
    VALUES (l1, oa, 'recu', '[{"rang":1,"produit":"X","lot":"L","peremption":"2031-01-01","quantite":1,"prix":50}]', 50, now() + interval '1 second');
    INSERT INTO echange_legere (legere, confrere, sens, lignes, valeur, etat, conteste_raison, conteste_le, echange_le)
    VALUES (l1, oa, 'donne', '[{"rang":1,"produit":"Y","lot":"L","peremption":"2031-01-01","quantite":1,"prix":999}]', 999, 'contestee', 'Valeur trop haute', now(),
            now() + interval '2 seconds');
    BEGIN
        INSERT INTO echange_legere (legere, confrere, sens, lignes, valeur, etat) VALUES (l1, oa, 'donne', '[{"rang":1}]', 1, 'contestee');
        RAISE EXCEPTION 'contestation sans raison acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO echange_legere (legere, confrere, sens, lignes, valeur) VALUES (l1, oa, 'prete', '[{"rang":1}]', 1);
        RAISE EXCEPTION 'sens inconnu accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;

    -- ---- Historique : solde après chaque ligne (valides : donné +, reçu −), du plus récent au plus ancien ----
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_legere_echanges(el, l1, NULL, NULL, NULL, NULL, 1, 20)) = 4, 'quatre lignes';
    ASSERT (SELECT string_agg(e.sens || ':' || e.valeur || ':' || e.solde_apres || ':' || e.etat, ' | ')
            FROM cloud_ecran_titulaire_legere_echanges(el, l1, NULL, NULL, NULL, NULL, 1, 20) e)
         = 'donne:999.00:351.00:contestee | recu:50.00:351.00:valide | donne:100.00:401.00:valide | donne:301.00:301.00:valide', 'soldes successifs';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_echanges(el, l1, NULL, NULL, NULL, NULL, 1, 20) e WHERE e.id = e1;
    ASSERT x.total = 4 AND x.officine = 'Pharmacie Équipée 123' AND x.wilaya_code = '16' AND x.wilaya IS NOT NULL AND x.boites = 2
       AND x.demande_numero = 'DEM-2026-12301', 'ligne : confrère, wilaya avec son nom, boîtes';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_legere_echanges(el, l1, NULL, 'recu', NULL, NULL, 1, 20)) = 1, 'filtre sens';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_legere_echanges(el, l1, gen_random_uuid(), NULL, NULL, NULL, 1, 20)) = 0, 'filtre confrère';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_legere_echanges(el, l1, oa, NULL, (now() AT TIME ZONE 'Africa/Algiers')::date, NULL, 1, 20)) = 3,
        'filtre période (depuis aujourd''hui)';
    ASSERT (SELECT max(total) FROM cloud_ecran_titulaire_legere_echanges(el, l1, NULL, NULL, NULL, NULL, 2, 10)) IS NULL, 'page au-delà : vide';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_echanges(em, l1, NULL, NULL, NULL, NULL, 1, 20)), 'autre titulaire : rien';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_echanges(el, l2, NULL, NULL, NULL, NULL, 1, 20)), 'officine d''un autre : rien';
    UPDATE legere_service_officine SET ouvert = false WHERE service = 'echanges' AND officine_id = l1;
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_legere_echanges(el, l1, NULL, NULL, NULL, NULL, 1, 20)) = 4, 'service fermé : registre lisible';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;

    -- ---- Un échange (page imprimable) ----
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_echange(el, l1, e1);
    ASSERT x.id = e1 AND x.legere_nom = 'Pharmacie Légère 123' AND x.legere_agrement = 'AG-L-123-1' AND x.legere_adresse = '1 rue des Essais'
       AND x.legere_commune IS NOT NULL AND x.legere_wilaya IS NOT NULL AND x.officine = 'Pharmacie Équipée 123' AND x.commune = 'Alger-Centre'
       AND x.wilaya IS NOT NULL AND jsonb_array_length(x.lignes) = 2 AND x.valeur = 301.00, 'échange : les deux officines, lignes, valeur';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_echange(em, l2, e1)), 'échange d''une autre officine : rien';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_echange(em, l1, e1)), 'autre titulaire : rien';

    -- ---- Balance ----
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_balance(el, l1, NULL, NULL, 1, 20);
    ASSERT x.total = 1 AND x.confrere = oa AND x.officine = 'Pharmacie Équipée 123' AND x.donne = 401.00 AND x.recu = 50.00 AND x.contestee = 999.00
       AND x.echanges = 4 AND x.solde = 351.00, 'balance : donné, reçu, contesté, solde';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_balance(el, l1, (now() AT TIME ZONE 'Africa/Algiers')::date, NULL, 1, 20);
    ASSERT x.donne = 100.00 AND x.echanges = 3 AND x.solde = 351.00, 'période : mouvements du jour, solde à la fin de la période';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_balance(el, l1, NULL, (now() AT TIME ZONE 'Africa/Algiers')::date - 1, 1, 20);
    ASSERT x.solde = 301.00 AND x.echanges = 1, 'solde au jour (avant hier inclus)';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_balance(em, l1, NULL, NULL, 1, 20)), 'balance : autre titulaire : rien';

    -- ---- Courriels de remise ----
    ASSERT (SELECT count(*) FROM cloud_legere_echanges_avis_a_envoyer(50) a WHERE a.email = 'legere123@exemple.invalid') = 3,
        'remises (et ligne donnée) à annoncer au titulaire';
    SELECT * INTO x FROM cloud_legere_echanges_avis_a_envoyer(50) a WHERE a.echange_id = e1;
    ASSERT x.officine = 'Pharmacie Équipée 123' AND x.demande_numero = 'DEM-2026-12301' AND x.valeur = 301.00, 'courriel : confrère, n° DEM, valeur';
    PERFORM cloud_legere_echanges_avis_noter(e1, true);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_echanges_avis_a_envoyer(50) a WHERE a.echange_id = e1), 'envoyé une fois';
    PERFORM cloud_legere_echanges_avis_noter(e1, false);
    ASSERT (SELECT avis_envoye_le IS NOT NULL FROM echange_legere WHERE id = e1), 'envoi gardé';
    SELECT id INTO e1 FROM echange_legere WHERE demande_id = d3;
    PERFORM cloud_legere_echanges_avis_noter(e1, false);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_echanges_avis_a_envoyer(50) a WHERE a.echange_id = e1), 'échec : nouvel essai dans 15 minutes';
    UPDATE echange_legere SET avis_prochain = now() - interval '1 second' WHERE id = e1;
    PERFORM cloud_legere_echanges_avis_noter(e1, false);
    UPDATE echange_legere SET avis_prochain = now() - interval '1 second' WHERE id = e1;
    PERFORM cloud_legere_echanges_avis_noter(e1, false);
    UPDATE echange_legere SET avis_prochain = now() - interval '1 second' WHERE id = e1;
    ASSERT (SELECT avis_essais FROM echange_legere WHERE id = e1) = 3 AND NOT EXISTS (SELECT 1 FROM cloud_legere_echanges_avis_a_envoyer(50) a WHERE a.echange_id = e1),
        '3 essais : abandon';
    PERFORM cloud_legere_echanges_avis_noter(gen_random_uuid(), true);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_echanges_avis_a_envoyer(50) a WHERE a.officine = 'Pharmacie Équipée 123' AND a.valeur = 50), 'reçu : aucun courriel de remise';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'confrere_avis_courriel' AND j.detail LIKE '%remise%')
       AND EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'confrere_avis_courriel_echec' AND j.detail LIKE '%remise%'),
        'envois et échecs au journal';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.detail ILIKE '%legere123%' OR j.detail ILIKE '%@exemple%'), 'journal sans adresse';
END $$;

-- ---- Retour, puis aller rejoué deux fois ----
\ir ../retour/123_remise_registre_officine_legere_retour.sql
\ir ../retour/123_remise_registre_officine_legere_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.echange_legere') IS NULL
       AND to_regprocedure('public.cloud_ecran_titulaire_legere_demande_remettre(text,text,uuid,uuid,jsonb,jsonb)') IS NULL
       AND to_regprocedure('public.cloud_legere_echanges_avis_a_envoyer(integer)') IS NULL, 'retour : tout retiré';
    ASSERT to_regclass('public.demande_legere_avis') IS NOT NULL AND to_regclass('public.demande_officine') IS NOT NULL, 'retour : scripts 109 et 122 intacts';
END $$;
\ir ../123_remise_registre_officine_legere.sql
\ir ../123_remise_registre_officine_legere.sql
DO $$ BEGIN
    ASSERT to_regclass('public.echange_legere') IS NOT NULL
       AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_legere_demande_remettre(text,text,uuid,uuid,jsonb,jsonb)', 'EXECUTE')
       AND has_function_privilege('pharma_cloud_api', 'cloud_legere_echanges_avis_a_envoyer(integer)', 'EXECUTE'), 'aller rejoué deux fois, droits remis';
END $$;

\echo 'Tests 123 : tous réussis'
ROLLBACK;
