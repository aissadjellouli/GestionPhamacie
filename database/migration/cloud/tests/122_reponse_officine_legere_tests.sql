-- =====================================================================
-- Tests du script 122 (lot 6 H2-2 : réception et réponse des demandes par une officine légère sur le portail) et de son retour, en
-- transaction ANNULÉE, sur une base où les scripts centraux jusqu'au 122 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/122_reponse_officine_legere_tests.sql
-- Droits ; raisons de refus (liste fixe, « autre » contrôlé) ; liste des demandes reçues (officine qui demande, employé, aucune donnée du
-- patient, officine d'un autre, service fermé, filtre) ; compteur (session d'un autre, session échue, session non prolongée, service
-- fermé) ; réponse sans code (acceptation partielle, refus avec raison, quantités et raison invalides, déjà répondue, échue, relation
-- retirée, service fermé), vue par le poste ; courriels d'arrivée et de rappel (adresse du titulaire, envoi noté une fois, 3 essais au
-- plus, sans adresse au journal) ; retour, puis aller rejoué deux fois.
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

-- Une officine équipée (A) avec certificat, visible dans reseau_officine
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000122', 'Essai 122 A');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 61) || '122', 'aaaaaaaa-0000-0000-0000-000000000122', 'principal', '1221', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000122', 'Pharmacie Équipée 122', '021000122', '16', 'Alger-Centre')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code, commune = EXCLUDED.commune;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e122', 'Éditeur 122', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e122@exemple.invalid', 'tests 122');
END $$;
SELECT pg_temp.session('editeur.e122', repeat('e2', 32));

DO $$
DECLARE ee text := repeat('e2', 32); el text := repeat('31', 32); em text := repeat('32', 32);
        ca text := repeat('a', 61) || '122'; oa uuid := 'aaaaaaaa-0000-0000-0000-000000000122';
        l jsonb := '[{"produit": "DOLIPRANE 1000 MG CPR B/8", "num_enregistrement": "N-122", "quantite": 3}, {"produit": "SPASFON CPR B/30", "quantite": 2}]';
        w text; c int; l1 uuid; l2 uuid; x record; n int; rel uuid; d1 uuid; d2 uuid; d3 uuid; fn text; act timestamptz;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'demande_legere_avis', 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', 'demande_legere_avis', 'SELECT'),
        'aucun droit direct sur la table';
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_titulaire_legere_demandes(text,uuid,text,integer,integer)',
                              'cloud_ecran_titulaire_legere_demande_repondre(text,uuid,uuid,boolean,text,text,jsonb)',
                              'cloud_ecran_titulaire_legere_demandes_compteur(text,uuid)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['cloud_legere_raisons_refus()', 'cloud_legere_raison_refus(text,text)'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'interne : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['cloud_legere_avis_a_envoyer(integer)', 'cloud_legere_avis_noter(uuid,text,boolean)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'API du central seulement : ' || fn;
    END LOOP;
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_legere_raison_refus(text,text)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_legere_raison_refus(text,text)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_legere_raison_refus(text,text)', 'EXECUTE'), 'interne à personne : raison';

    -- ---- Raisons de refus ----
    ASSERT (SELECT string_agg(cle, ',' ORDER BY cle) FROM cloud_legere_raisons_refus()) = 'autre,horaires,indisponible,peremption,quantite', 'liste fixe';
    ASSERT cloud_legere_raison_refus('peremption', NULL) = 'Péremption trop courte', 'libellé de la liste';
    ASSERT cloud_legere_raison_refus('peremption', 'texte ignoré') = 'Péremption trop courte', 'texte ignoré hors « autre »';
    ASSERT cloud_legere_raison_refus('autre', '  Plus en stock ce soir  ') = 'Plus en stock ce soir', 'autre : texte nettoyé';
    ASSERT cloud_legere_raison_refus('autre', 'ab') IS NULL AND cloud_legere_raison_refus('autre', NULL) IS NULL
       AND cloud_legere_raison_refus('autre', repeat('x', 201)) IS NULL AND cloud_legere_raison_refus('autre', 'texte <b>balisé</b>') IS NULL
       AND cloud_legere_raison_refus('autre', 'deux' || chr(10) || 'lignes') IS NULL, 'autre : 3 à 200 caractères, une ligne, sans balise';
    ASSERT cloud_legere_raison_refus('inconnue', 'Texte') IS NULL AND cloud_legere_raison_refus(NULL, NULL) IS NULL, 'code inconnu';

    -- Deux officines légères : L1 (service « echanges » ouvert, reliée à A), L2 (service fermé)
    SELECT y.officine INTO l1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-122-1', true, 'Pharmacie Légère 122',
        '1 rue des Essais', '0550000122', w, c, 'titulaire.l122', 'Titulaire Légère', NULL, 'legere122@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    SELECT y.officine INTO l2 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-122-2', true, 'Pharmacie Légère 122 bis',
        '2 rue des Essais', '0550000123', w, c, 'titulaire.m122', 'Titulaire Légère bis', NULL, 'legere122b@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    ASSERT l1 IS NOT NULL AND l2 IS NOT NULL, 'officines légères créées';
    UPDATE legere_service SET ouvert = true WHERE service = 'echanges';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;
    PERFORM pg_temp.session('titulaire.l122', el);
    PERFORM pg_temp.session('titulaire.m122', em);
    PERFORM pg_temp.poste(oa);
    SELECT relation_id INTO rel FROM cloud_poste_relation_demander(ca, 'AG-L-122-1');
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel, true) = 'ok', 'relation acceptée';

    -- Rien avant la première demande
    ASSERT cloud_ecran_titulaire_legere_demandes_compteur(el, l1) = 0, 'compteur à 0';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_avis_a_envoyer(50) a WHERE a.email LIKE 'legere122%'), 'aucun courriel';

    -- ---- Demande de A vers L1 ----
    PERFORM pg_temp.poste(oa);
    SELECT demande_id INTO d1 FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12201', 'Amina H.', true, l);
    ASSERT d1 IS NOT NULL, 'demande déposée';

    -- ---- Liste ----
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_demandes(el, l1, NULL, 1, 20);
    ASSERT x.id = d1 AND x.total = 1 AND x.numero = 'DEM-2026-12201' AND x.officine = 'Pharmacie Équipée 122' AND x.wilaya_code = '16'
       AND x.wilaya IS NOT NULL AND x.commune = 'Alger-Centre' AND x.telephone = '021000122' AND x.employe = 'Amina H.' AND x.patient_attend
       AND jsonb_array_length(x.lignes) = 2 AND x.etat = 'envoyee' AND x.echeance > now(), 'demande reçue : confrère, employé, produits, échéance';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_demandes(el, l2, NULL, 1, 20)), 'officine d''un autre : rien';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_demandes(em, l1, NULL, 1, 20)), 'autre titulaire : rien';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_demandes(el, l1, 'acceptee', 1, 20)), 'filtre par état';
    UPDATE legere_service_officine SET ouvert = false WHERE service = 'echanges' AND officine_id = l1;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_demandes(el, l1, NULL, 1, 20)), 'service fermé : rien';
    ASSERT cloud_ecran_titulaire_legere_demandes_compteur(el, l1) = 0, 'service fermé : compteur à 0';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;

    -- ---- Compteur : lecture seule, session non prolongée ----
    UPDATE session_distante SET derniere_activite_le = now() - interval '1 minute' WHERE empreinte_jeton = el;
    SELECT derniere_activite_le INTO act FROM session_distante WHERE empreinte_jeton = el;
    SELECT count(*) INTO n FROM journal_acces_distant;
    ASSERT cloud_ecran_titulaire_legere_demandes_compteur(el, l1) = 1, 'compteur : une demande à traiter';
    ASSERT (SELECT derniere_activite_le FROM session_distante WHERE empreinte_jeton = el) = act, 'session non prolongée';
    ASSERT (SELECT count(*) FROM journal_acces_distant) = n, 'rien d''écrit au journal des accès';
    ASSERT cloud_ecran_titulaire_legere_demandes_compteur(em, l1) IS NULL, 'session d''un autre titulaire : NULL';
    ASSERT cloud_ecran_titulaire_legere_demandes_compteur(ee, l1) IS NULL, 'session de l''éditeur : NULL';
    ASSERT cloud_ecran_titulaire_legere_demandes_compteur(repeat('0', 64), l1) IS NULL AND cloud_ecran_titulaire_legere_demandes_compteur('x', l1) IS NULL,
        'jeton inconnu ou mal formé : NULL';
    UPDATE session_distante SET derniere_activite_le = now() - interval '3 days' WHERE empreinte_jeton = el;
    ASSERT cloud_ecran_titulaire_legere_demandes_compteur(el, l1) IS NULL, 'session échue par inactivité : NULL';
    UPDATE session_distante SET derniere_activite_le = now() WHERE empreinte_jeton = el;

    -- ---- Réponse : refus de forme (sans code) ----
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(em, l1, d1, true, NULL, NULL, '[{"rang":1,"quantite":1},{"rang":2,"quantite":0}]') = 'refuse', 'officine d''un autre';
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, gen_random_uuid(), true, NULL, NULL, NULL) = 'inconnue', 'demande inconnue';
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d1, NULL, NULL, NULL, NULL) = 'choix', 'ni accepter ni refuser';
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d1, false, 'autre', 'ab', NULL) = 'raison', 'raison « autre » trop courte';
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d1, false, NULL, NULL, NULL) = 'raison', 'raison absente';
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d1, true, NULL, NULL, '[{"rang":1,"quantite":4},{"rang":2,"quantite":0}]') = 'quantites', 'plus que demandé';
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d1, true, NULL, NULL, '[{"rang":1,"quantite":0},{"rang":2,"quantite":0}]') = 'quantites', 'aucune boîte';
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d1, true, NULL, NULL, '[{"rang":1,"quantite":1}]') = 'quantites', 'ligne manquante';
    UPDATE legere_service_officine SET ouvert = false WHERE service = 'echanges' AND officine_id = l1;
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d1, true, NULL, NULL, '[{"rang":1,"quantite":1},{"rang":2,"quantite":0}]') = 'service', 'service fermé';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;
    ASSERT (SELECT etat FROM demande_officine WHERE id = d1) = 'envoyee', 'toujours à traiter';
    BEGIN
        PERFORM cloud_ecran_titulaire_legere_demande_repondre(ee, l1, d1, true, NULL, NULL, '[{"rang":1,"quantite":1},{"rang":2,"quantite":0}]');
        RAISE EXCEPTION 'éditeur accepté comme titulaire';
    EXCEPTION WHEN insufficient_privilege OR invalid_authorization_specification THEN NULL;
    END;

    -- ---- Acceptation partielle ----
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d1, true, NULL, NULL, '[{"rang":1,"quantite":2},{"rang":2,"quantite":0}]') = 'ok', 'acceptée';
    ASSERT (SELECT etat = 'acceptee' AND reponse = '[{"rang":1,"quantite":2},{"rang":2,"quantite":0}]'::jsonb FROM demande_officine WHERE id = d1), 'quantités accordées';
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d1, false, 'horaires', NULL, NULL) = 'fige', 'déjà répondue';
    ASSERT cloud_ecran_titulaire_legere_demandes_compteur(el, l1) = 0, 'compteur : plus rien à traiter';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_confrere_file(ca) WHERE demande_id = d1;
    ASSERT x.etat = 'acceptee' AND x.reponse IS NOT NULL AND x.sens = 'envoyee', 'le poste voit l''acceptation';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = oa AND j.evenement = 'confrere_demande_acceptee'), 'journal de l''équipée';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'confrere_demande_acceptee'), 'journal de la légère';

    -- ---- Refus avec une raison de la liste, puis avec « autre » ----
    PERFORM pg_temp.poste(oa);
    SELECT demande_id INTO d2 FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12202', 'Amina H.', false, l);
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d2, false, 'peremption', NULL, NULL) = 'ok', 'refusée';
    ASSERT (SELECT etat = 'refusee' AND raison = 'Péremption trop courte' FROM demande_officine WHERE id = d2), 'raison de la liste enregistrée';
    PERFORM pg_temp.poste(oa);
    ASSERT (SELECT raison FROM cloud_poste_confrere_file(ca) WHERE demande_id = d2) = 'Péremption trop courte', 'le poste voit la raison';
    SELECT demande_id INTO d3 FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12203', 'Amina H.', false, l);
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d3, false, 'autre', 'Fermeture exceptionnelle', NULL) = 'ok', 'refus « autre »';
    ASSERT (SELECT raison FROM demande_officine WHERE id = d3) = 'Fermeture exceptionnelle', 'texte « autre » enregistré';

    -- ---- Échue, relation retirée ----
    PERFORM pg_temp.poste(oa);
    SELECT demande_id INTO d2 FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12204', 'Amina H.', true, l);
    UPDATE demande_officine SET echeance = now() - interval '1 second' WHERE id = d2;
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d2, false, 'horaires', NULL, NULL) = 'expiree', 'échue';
    PERFORM pg_temp.poste(oa);
    SELECT demande_id INTO d3 FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12205', 'Amina H.', true, l);
    UPDATE relation_legere SET etat = 'retiree', retiree_le = now(), retiree_par = 'equipee' WHERE id = rel;   -- sans annuler la demande (cas limite)
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d3, true, NULL, NULL, '[{"rang":1,"quantite":1},{"rang":2,"quantite":1}]') = 'relation',
        'relation plus acceptée : refus';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_avis_a_envoyer(50) a WHERE a.demande_id = d3), 'relation retirée : aucun courriel';
    UPDATE relation_legere SET etat = 'acceptee', retiree_le = NULL, retiree_par = NULL WHERE id = rel;

    -- ---- Courriels ----
    ASSERT EXISTS (SELECT 1 FROM cloud_legere_avis_a_envoyer(50) a WHERE a.demande_id = d3 AND a.nature = 'arrivee' AND a.email = 'legere122@exemple.invalid'
                   AND a.officine = 'Pharmacie Équipée 122'), 'arrivée : adresse du titulaire et nom de l''officine qui demande';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_avis_a_envoyer(50) a WHERE a.demande_id = d3 AND a.nature = 'rappel'), 'pas encore de rappel';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_avis_a_envoyer(50) a WHERE a.demande_id IN (d1, d2)), 'demandes répondues ou échues : aucun courriel';
    PERFORM cloud_legere_avis_noter(d3, 'arrivee', true);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_avis_a_envoyer(50) a WHERE a.demande_id = d3), 'arrivée envoyée une fois';
    UPDATE demande_officine SET echeance = now() + interval '90 minutes' WHERE id = d3;
    ASSERT EXISTS (SELECT 1 FROM cloud_legere_avis_a_envoyer(50) a WHERE a.demande_id = d3 AND a.nature = 'rappel'), 'rappel 2 heures avant l''échéance';
    PERFORM cloud_legere_avis_noter(d3, 'rappel', false);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_avis_a_envoyer(50) a WHERE a.demande_id = d3), 'échec : nouvel essai dans 15 minutes';
    UPDATE demande_legere_avis SET prochain_essai = now() - interval '1 second' WHERE demande_id = d3 AND nature = 'rappel';
    ASSERT EXISTS (SELECT 1 FROM cloud_legere_avis_a_envoyer(50) a WHERE a.demande_id = d3 AND a.nature = 'rappel'), 'nouvel essai';
    PERFORM cloud_legere_avis_noter(d3, 'rappel', false);
    PERFORM cloud_legere_avis_noter(d3, 'rappel', false);
    UPDATE demande_legere_avis SET prochain_essai = now() - interval '1 second' WHERE demande_id = d3 AND nature = 'rappel';
    ASSERT (SELECT essais FROM demande_legere_avis WHERE demande_id = d3 AND nature = 'rappel') = 3, '3 essais comptés';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_avis_a_envoyer(50) a WHERE a.demande_id = d3), '3 essais : abandon';
    PERFORM cloud_legere_avis_noter(gen_random_uuid(), 'arrivee', true);
    PERFORM cloud_legere_avis_noter(d3, 'autre', true);
    ASSERT (SELECT count(*) FROM demande_legere_avis WHERE demande_id = d3) = 2, 'demande ou nature inconnue : rien';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'confrere_avis_courriel')
       AND EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'confrere_avis_courriel_echec'), 'envois et échecs au journal';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.detail ILIKE '%legere122%' OR j.detail ILIKE '%@exemple%'), 'journal sans adresse';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.evenement LIKE 'confrere_%' AND (j.detail ILIKE '%DOLIPRANE%' OR j.detail ILIKE '%Amina%')),
        'journal sans produit ni employé';
    -- Titulaire sans adresse : aucun courriel
    PERFORM pg_temp.poste(oa);
    SELECT demande_id INTO d2 FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12206', 'Amina H.', true, l);
    UPDATE compte_distant SET telephone = '0550999122', email = NULL WHERE identifiant = 'titulaire.l122';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_avis_a_envoyer(50) a WHERE a.demande_id = d2), 'sans adresse : aucun courriel';
    UPDATE compte_distant SET email = 'legere122@exemple.invalid' WHERE identifiant = 'titulaire.l122';
END $$;

-- ---- Retour, puis aller rejoué deux fois ----
\ir ../retour/122_reponse_officine_legere_retour.sql
\ir ../retour/122_reponse_officine_legere_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.demande_legere_avis') IS NULL
       AND to_regprocedure('public.cloud_ecran_titulaire_legere_demandes(text,uuid,text,integer,integer)') IS NULL
       AND to_regprocedure('public.cloud_legere_avis_a_envoyer(integer)') IS NULL, 'retour : tout retiré';
    ASSERT to_regclass('public.relation_legere') IS NOT NULL AND to_regclass('public.demande_officine') IS NOT NULL, 'retour : scripts 109 et 121 intacts';
END $$;
\ir ../122_reponse_officine_legere.sql
\ir ../122_reponse_officine_legere.sql
DO $$ BEGIN
    ASSERT to_regclass('public.demande_legere_avis') IS NOT NULL
       AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_legere_demande_repondre(text,uuid,uuid,boolean,text,text,jsonb)', 'EXECUTE')
       AND has_function_privilege('pharma_cloud_api', 'cloud_legere_avis_a_envoyer(integer)', 'EXECUTE'), 'aller rejoué deux fois, droits remis';
END $$;

\echo 'Tests 122 : tous réussis'
ROLLBACK;
