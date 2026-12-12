-- =====================================================================
-- Tests du script 124 (lot 6 H2-4 : règlements et échanges hors demande entre une officine légère et ses confrères équipés reliés) et de
-- son retour, en transaction ANNULÉE, sur une base où les scripts centraux jusqu'au 124 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/124_reglements_officine_legere_tests.sql
-- Droits ; déclaration par la légère (refus de forme, relation, service, code exigé, double déclaration) ; annonce par le poste
-- (idempotente, sens inversé, double déclaration rapprochée, annulation avant réponse, annulation sans objet) ; réponses de la légère
-- (confirmer avec code, contester avec raison, annuler le sien, pas celui de l'autre, figé) ; réponses du poste (confirmer, contester,
-- contester la valeur d'une remise de moins de 30 jours) ; échanges hors demande (lignes, valeur calculée, confirmation) ; solde : seuls
-- les mouvements confirmés ; historique avec règlements ; balance ; file du poste (sens vu du poste, curseur) ; courriels ; retour, puis
-- aller rejoué deux fois.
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

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000124', 'Essai 124 A');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 61) || '124', 'aaaaaaaa-0000-0000-0000-000000000124', 'principal', '1241', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000124', 'Pharmacie Équipée 124', '021000124', '16', 'Alger-Centre')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code, commune = EXCLUDED.commune;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e124', 'Éditeur 124', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e124@exemple.invalid', 'tests 124');
END $$;
SELECT pg_temp.session('editeur.e124', repeat('e4', 32));

DO $$
DECLARE ee text := repeat('e4', 32); el text := repeat('51', 32); em text := repeat('52', 32);
        ca text := repeat('a', 61) || '124'; oa uuid := 'aaaaaaaa-0000-0000-0000-000000000124';
        l jsonb := '[{"produit": "DOLIPRANE 1000 MG CPR B/8", "num_enregistrement": "N-124", "quantite": 2}]';
        lignes jsonb := '[{"produit": "SPASFON CPR B/30", "num_enregistrement": "N-S", "lot": "LS1", "peremption": "2031-05-31", "quantite": 2, "prix": 120.25},
                          {"produit": "SMECTA SACHETS B/30", "lot": null, "quantite": 1, "prix": 300}]';
        w text; c int; l1 uuid; l2 uuid; x record; rel uuid; d1 uuid; e1 uuid; e2 uuid; g1 uuid; g2 uuid; g3 uuid; g4 uuid; fn text; v text;
        t0 timestamptz;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'reglement_legere', 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', 'reglement_legere', 'SELECT'),
        'aucun droit direct sur les règlements';
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_titulaire_legere_confreres(text,uuid)',
                              'cloud_ecran_titulaire_legere_reglement_declarer(text,text,uuid,uuid,text,text,numeric,text)',
                              'cloud_ecran_titulaire_legere_mouvement_traiter(text,text,uuid,text,uuid,text,text)',
                              'cloud_ecran_titulaire_legere_reglements(text,uuid,uuid,text,date,date,integer,integer)',
                              'cloud_ecran_titulaire_legere_a_confirmer(text,uuid)',
                              'cloud_ecran_titulaire_legere_balance(text,uuid,date,date,integer,integer)',
                              'cloud_ecran_titulaire_legere_echanges(text,uuid,uuid,text,date,date,integer,integer)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['cloud_poste_legere_reglement_annoncer(text,uuid,bigint,text,text,numeric,text,bigint)',
                              'cloud_poste_legere_echange_annoncer(text,uuid,bigint,text,text,jsonb)',
                              'cloud_poste_legere_traiter(text,text,uuid,text,text,bigint)', 'cloud_poste_legere_mouvements(text,timestamptz)',
                              'cloud_legere_echanges_avis_a_envoyer(integer)',
                              'cloud_legere_mouvements_avis_a_envoyer(integer)', 'cloud_legere_mouvements_avis_noter(uuid,boolean)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'API du central seulement : ' || fn;
    END LOOP;
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_legere_nom_officine(uuid)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_legere_nom_officine(uuid)', 'EXECUTE'), 'interne : nom';

    -- Deux officines légères : L1 (service ouvert, reliée à A), L2 (non reliée)
    SELECT y.officine INTO l1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-124-1', true, 'Pharmacie Légère 124',
        '1 rue des Essais', '0550000126', w, c, 'titulaire.l124', 'Titulaire Légère', NULL, 'legere124@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    SELECT y.officine INTO l2 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-124-2', true, 'Pharmacie Légère 124 bis',
        '2 rue des Essais', '0550000127', w, c, 'titulaire.m124', 'Titulaire Légère bis', NULL, 'legere124b@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    UPDATE legere_service SET ouvert = true WHERE service = 'echanges';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id IN (l1, l2);
    PERFORM pg_temp.session('titulaire.l124', el);
    PERFORM pg_temp.session('titulaire.m124', em);
    PERFORM pg_temp.poste(oa);
    SELECT relation_id INTO rel FROM cloud_poste_relation_demander(ca, 'AG-L-124-1');
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel, true) = 'ok', 'relation acceptée';

    -- ---- Confrères reliés ----
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_confreres(el, l1);
    ASSERT x.confrere = oa AND x.officine = 'Pharmacie Équipée 124' AND x.wilaya_code = '16' AND x.wilaya IS NOT NULL, 'confrère relié, wilaya avec son nom';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_confreres(el, l2)), 'officine d''un autre : rien';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_confreres(em, l2)), 'légère non reliée : aucun confrère';

    -- ---- Déclaration par la légère : refus ----
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(em, pg_temp.code_action(em), l1, oa, 'recu', 'especes', 100, NULL) = 'refuse', 'officine d''un autre';
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(em, pg_temp.code_action(em), l2, oa, 'recu', 'especes', 100, NULL) = 'relation', 'confrère non relié';
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'prete', 'especes', 100, NULL) = 'sens', 'sens';
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'recu', 'troc', 100, NULL) = 'mode', 'mode';
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'recu', 'especes', 0, NULL) = 'montant', 'montant nul';
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'recu', 'especes', 1.005, NULL) = 'montant', '3 décimales';
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'recu', 'especes', 100000001, NULL) = 'montant', 'trop grand';
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'recu', 'cheque', 100, '<b>') = 'reference', 'référence avec balise';
    UPDATE legere_service_officine SET ouvert = false WHERE service = 'echanges' AND officine_id = l1;
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'recu', 'especes', 100, NULL) = 'service', 'service fermé';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;
    DELETE FROM code_second_facteur WHERE session_id = (SELECT id FROM session_distante WHERE empreinte_jeton = el);
    v := cloud_ecran_titulaire_legere_reglement_declarer(el, repeat('c', 64), l1, oa, 'recu', 'especes', 100, NULL);
    ASSERT v <> 'ok', 'code exigé : ' || v;
    ASSERT NOT EXISTS (SELECT 1 FROM reglement_legere WHERE legere = l1), 'rien de déclaré après un refus';

    -- ---- Déclaration réussie : g1 (la légère reçoit 200 DA en chèque) ----
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'recu', 'cheque', 200, ' CHQ 12 ') = 'ok', 'déclaré';
    SELECT * INTO x FROM reglement_legere WHERE legere = l1;
    g1 := x.id;
    ASSERT x.confrere = oa AND x.sens = 'recu' AND x.mode = 'cheque' AND x.montant = 200 AND x.reference = 'CHQ 12' AND x.declare_par = 'legere'
       AND x.etat = 'annonce' AND x.poste_ref IS NULL, 'règlement à confirmer par le confrère';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'legere_reglement_declarer' AND j.detail LIKE '%200.00 DA%'),
        'journal de sécurité de la déclaration';

    -- La légère ne confirme pas son propre règlement ; elle peut l'annuler (sans code), pas deux fois
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, pg_temp.code_action(el), l1, 'reglement', g1, 'confirmer', NULL) = 'decision', 'le sien : pas de confirmation';
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, NULL, l1, 'reglement', g1, 'contester', 'Erreur de saisie') = 'decision', 'le sien : pas de contestation';

    -- ---- Poste : file (sens vu du poste), confirmation du règlement de la légère ----
    PERFORM pg_temp.poste(oa);
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_mouvements(ca, NULL) m WHERE m.id = g1;
    ASSERT x.nature = 'reglement' AND x.legere = l1 AND x.legere_nom = 'Pharmacie Légère 124' AND x.sens = 'verse' AND x.montant = 200
       AND x.declare_par = 'legere' AND x.etat = 'annonce', 'file du poste : la légère a reçu = le poste a versé';
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'reglement', g1, 'contester', 'x', NULL) = 'raison', 'raison trop courte';
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'reglement', g1, 'confirmer', NULL, NULL) = 'reference', 'confirmation sans règlement local';
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'reglement', gen_random_uuid(), 'confirmer', NULL, 7) = 'inconnu', 'inconnu';
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'reglement', g1, 'confirmer', NULL, 7) = 'ok', 'confirmé par le poste (règlement local 7)';
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'reglement', g1, 'confirmer', NULL, 7) = 'ok', 'renvoi : ok';
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'reglement', g1, 'contester', 'Trop tard', NULL) = 'fige', 'déjà confirmé : figé';
    ASSERT (SELECT etat = 'confirme' AND poste_ref = 7 AND traite_le IS NOT NULL FROM reglement_legere WHERE id = g1), 'confirmé, relié';
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, NULL, l1, 'reglement', g1, 'annuler', NULL) = 'fige', 'confirmé : plus annulable';
    -- Le même règlement local annoncé ensuite : rendu tel quel (confirme), rien de créé
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l1, 7, 'verse', 'cheque', 200, NULL, NULL);
    ASSERT x.statut = 'confirme' AND x.id = g1 AND (SELECT count(*) FROM reglement_legere WHERE legere = l1) = 1, 'annonce du règlement local déjà relié : idempotente';

    -- ---- Poste : annonce d'un règlement (g2 : le poste reçoit 50 DA en espèces) ----
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l2, 8, 'recu', 'especes', 50, NULL, NULL);
    ASSERT x.statut = 'relation', 'légère non reliée';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l1, 8, 'donne', 'especes', 50, NULL, NULL);
    ASSERT x.statut = 'sens', 'sens d''un règlement';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l1, 8, 'recu', 'especes', 0, NULL, NULL);
    ASSERT x.statut = 'montant', 'montant';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l1, 8, 'recu', 'especes', 50, 'Reçu n° 5', NULL);
    ASSERT x.statut = 'ok', 'annoncé';
    g2 := x.id;
    ASSERT (SELECT sens = 'verse' AND declare_par = 'equipee' AND etat = 'annonce' AND poste_ref = 8 FROM reglement_legere WHERE id = g2),
        'vu de la légère : versé, à confirmer';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l1, 8, 'recu', 'especes', 50, 'Reçu n° 5', NULL);
    ASSERT x.statut = 'ok' AND x.id = g2, 'renvoi : même id';
    -- Double déclaration : la légère déclare le même règlement : renvoyée à la confirmation
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'verse', 'especes', 50, NULL) = 'double', 'double déclaration';
    -- Le poste ne confirme pas son propre règlement
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'reglement', g2, 'confirmer', NULL, 9) = 'decision', 'le sien : pas de confirmation au poste';
    -- La légère : refus de forme, puis confirmation avec code
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, NULL, l1, 'reglement', g2, 'annuler', NULL) = 'decision', 'pas le sien : pas d''annulation';
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, NULL, l1, 'reglement', g2, 'contester', 'ab') = 'raison', 'raison trop courte';
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, NULL, l1, 'reglement', g2, 'valider', NULL) = 'decision', 'décision inconnue';
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(em, NULL, l1, 'reglement', g2, 'confirmer', NULL) = 'refuse', 'autre titulaire';
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, NULL, l1, 'reglement', gen_random_uuid(), 'confirmer', NULL) = 'inconnu', 'inconnu';
    DELETE FROM code_second_facteur WHERE session_id = (SELECT id FROM session_distante WHERE empreinte_jeton = el);
    v := cloud_ecran_titulaire_legere_mouvement_traiter(el, repeat('c', 64), l1, 'reglement', g2, 'confirmer', NULL);
    ASSERT v <> 'ok' AND (SELECT etat FROM reglement_legere WHERE id = g2) = 'annonce', 'confirmation : code exigé : ' || v;
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_a_confirmer(el, l1);
    ASSERT x.reglements = 1 AND x.echanges = 0, 'un règlement à confirmer';
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, pg_temp.code_action(el), l1, 'reglement', g2, 'confirmer', NULL) = 'ok', 'confirmé par la légère';
    ASSERT (SELECT etat FROM reglement_legere WHERE id = g2) = 'confirme', 'g2 confirmé';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'legere_mouvement_traiter' AND j.detail LIKE '%50.00 DA%confirmé%'),
        'journal de sécurité de la confirmation';

    -- ---- Double déclaration rapprochée : la légère déclare (g3 : elle verse 80), le poste enregistre le même (reçu 80) ----
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'verse', 'virement', 80, NULL) = 'ok', 'g3 déclaré';
    SELECT id INTO g3 FROM reglement_legere WHERE legere = l1 AND montant = 80;
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l1, 10, 'recu', 'virement', 80, NULL, NULL);
    ASSERT x.statut = 'confirme' AND x.id = g3 AND (SELECT etat = 'confirme' AND poste_ref = 10 FROM reglement_legere WHERE id = g3),
        'même sens, même montant : confirmé et relié, rien de créé';

    -- ---- Annulations par le poste ----
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l1, 11, 'verse', 'especes', 30, NULL, NULL);
    g4 := x.id;
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l1, 12, 'recu', 'especes', 30, NULL, 11);
    ASSERT x.statut = 'annule' AND x.id = g4 AND (SELECT etat FROM reglement_legere WHERE id = g4) = 'annule'
       AND NOT EXISTS (SELECT 1 FROM reglement_legere WHERE poste_ref = 12), 'annulation avant réponse : retiré, aucun mouvement inverse';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l1, 13, 'recu', 'especes', 30, NULL, 999);
    ASSERT x.statut = 'annule' AND x.id IS NULL, 'annulation d''un règlement jamais annoncé : sans objet';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l1, 14, 'verse', 'especes', 50, NULL, 8);
    ASSERT x.statut = 'ok' AND (SELECT sens = 'recu' AND etat = 'annonce' FROM reglement_legere WHERE id = x.id),
        'annulation d''un règlement confirmé : mouvement inverse à confirmer';
    -- La légère conteste ce dernier
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, NULL, l1, 'reglement', x.id, 'contester', 'Annulation non convenue') = 'ok', 'contesté sans code';
    ASSERT (SELECT etat = 'conteste' AND raison = 'Annulation non convenue' FROM reglement_legere WHERE id = x.id), 'contesté avec sa raison';
    BEGIN
        INSERT INTO reglement_legere (legere, confrere, sens, mode, montant, declare_par, etat) VALUES (l1, oa, 'recu', 'especes', 1, 'legere', 'conteste');
        RAISE EXCEPTION 'contestation sans raison acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO reglement_legere (legere, confrere, sens, mode, montant, declare_par) VALUES (l1, oa, 'recu', 'especes', 1, 'equipee');
        RAISE EXCEPTION 'annonce du poste sans id local acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;

    -- ---- Échange hors demande annoncé par le poste (le poste donne : la légère reçoit) ----
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_echange_annoncer(ca, l1, 21, 'ECH-2026-00021', 'donne', '[]');
    ASSERT x.statut = 'lignes', 'sans ligne';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_echange_annoncer(ca, l1, 21, 'ECH-2026-00021', 'donne', '[{"produit": "<x>", "quantite": 1, "prix": 1}]');
    ASSERT x.statut = 'lignes', 'produit avec balise';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_echange_annoncer(ca, l1, 21, 'ECH-2026-00021', 'donne', '[{"produit": "A", "quantite": 0, "prix": 1}]');
    ASSERT x.statut = 'lignes', 'zéro boîte';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_echange_annoncer(ca, l1, 21, 'N-21', 'donne', lignes);
    ASSERT x.statut = 'reference', 'numéro ECH';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_echange_annoncer(ca, l2, 21, 'ECH-2026-00021', 'donne', lignes);
    ASSERT x.statut = 'relation', 'légère non reliée';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_echange_annoncer(ca, l1, 21, 'ECH-2026-00021', 'donne', lignes);
    ASSERT x.statut = 'ok', 'échange annoncé';
    e1 := x.id;
    SELECT * INTO x FROM echange_legere WHERE id = e1;
    ASSERT x.sens = 'recu' AND x.origine = 'poste' AND x.etat = 'annonce' AND x.valeur = 540.50 AND x.poste_numero = 'ECH-2026-00021'
       AND jsonb_array_length(x.lignes) = 2 AND x.lignes -> 0 ->> 'lot' = 'LS1' AND x.lignes -> 1 ->> 'lot' IS NULL AND x.demande_id IS NULL,
        'vu de la légère : reçu, à confirmer, valeur 2 × 120,25 + 300';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_echange_annoncer(ca, l1, 21, 'ECH-2026-00021', 'donne', lignes);
    ASSERT x.id = e1 AND (SELECT count(*) FROM echange_legere WHERE poste_ref = 21) = 1, 'renvoi : même id';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_a_confirmer(el, l1);
    ASSERT x.reglements = 0 AND x.echanges = 1, 'un échange à confirmer';
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'echange', e1, 'contester', 'Le sien', NULL) = 'decision', 'le poste ne conteste pas son annonce';
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, NULL, l1, 'echange', e1, 'annuler', NULL) = 'decision', 'échange : pas d''annulation par la légère';
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, pg_temp.code_action(el), l1, 'echange', e1, 'confirmer', NULL) = 'ok', 'échange confirmé';
    ASSERT (SELECT etat FROM echange_legere WHERE id = e1) = 'valide', 'échange valide';
    -- Second échange (le poste reçoit 10 DA) contesté par la légère
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_echange_annoncer(ca, l1, 22, NULL, 'recu', '[{"produit": "B", "quantite": 1, "prix": 10}]');
    e2 := x.id;
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, NULL, l1, 'echange', e2, 'contester', 'Jamais reçu ce produit') = 'ok', 'échange contesté';
    ASSERT (SELECT etat = 'contestee' AND conteste_raison = 'Jamais reçu ce produit' AND sens = 'donne' FROM echange_legere WHERE id = e2), 'contesté avec sa raison';

    -- ---- Remise de la légère (H2-3) contestée par le poste ----
    PERFORM pg_temp.poste(oa);
    SELECT demande_id INTO d1 FROM cloud_poste_confrere_demander(ca, l1, 'DEM-2026-12401', 'Amina H.', true, l);
    ASSERT cloud_ecran_titulaire_legere_demande_repondre(el, l1, d1, true, NULL, NULL, '[{"rang":1,"quantite":2}]') = 'ok', 'acceptée';
    ASSERT cloud_ecran_titulaire_legere_demande_remettre(el, pg_temp.code_action(el), l1, d1,
        '[{"rang":1,"lot":"LOT-R","peremption":"2031-01-31","quantite":2}]', '[{"rang":1,"prix":500}]') = 'ok', 'remise à 1 000 DA';
    SELECT * INTO x FROM echange_legere WHERE demande_id = d1;
    ASSERT x.origine = 'remise' AND x.etat = 'valide', 'remise : valide';
    ASSERT cloud_ecran_titulaire_legere_mouvement_traiter(el, NULL, l1, 'echange', x.id, 'contester', 'Pour voir') = 'inconnu', 'la légère ne conteste pas sa remise';
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'echange', x.id, 'confirmer', NULL, NULL) = 'decision', 'remise : rien à confirmer';
    UPDATE echange_legere SET echange_le = now() - interval '31 days' WHERE id = x.id;
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'echange', x.id, 'contester', 'Prix trop haut', NULL) = 'fige', 'plus de 30 jours : figée';
    UPDATE echange_legere SET echange_le = now() WHERE id = x.id;
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'echange', x.id, 'contester', 'Prix trop haut', NULL) = 'ok', 'valeur contestée par le poste';
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_traiter(ca, 'echange', x.id, 'contester', 'Prix trop haut', NULL) = 'ok', 'renvoi : ok';
    ASSERT (SELECT etat = 'contestee' AND conteste_raison = 'Prix trop haut' FROM echange_legere WHERE id = x.id), 'remise contestée';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.evenement LIKE 'legere_%' AND (j.detail ILIKE '%DOLIPRANE%' OR j.detail ILIKE '%SPASFON%' OR j.detail ILIKE '%Amina%')),
        'journal sans produit ni employé';

    -- ---- Solde : mouvements confirmés seulement (vu de la légère : donné/versé +, reçu −) ----
    -- (now() est le même dans la transaction : g1 est daté une heure plus tôt pour l'ordre de l'historique)
    UPDATE reglement_legere SET declare_le = now() - interval '1 hour' WHERE id = g1;
    -- g1 reçu 200 (−200), g2 versé 50 (+50), g3 versé 80 (+80), e1 reçu 540,50 (−540,50) ; contestés, annulés, remise contestée : hors solde
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_balance(el, l1, NULL, NULL, 1, 20);
    ASSERT x.total = 1 AND x.confrere = oa AND x.solde = -610.50 AND x.argent_recu = 200 AND x.argent_verse = 130 AND x.recu = 540.50 AND x.donne = 0
       AND x.contestee = 1010.00 AND x.a_confirmer = 0, 'balance : solde des mouvements confirmés, ' || x.solde || ' ' || x.contestee;
    ASSERT (SELECT string_agg(e.nature || ':' || e.sens || ':' || e.valeur || ':' || e.solde_apres || ':' || e.etat, ' | ' ORDER BY e.echange_le, e.id)
            FROM cloud_ecran_titulaire_legere_echanges(el, l1, NULL, 'reglement', NULL, NULL, 1, 20) e) LIKE 'reglement:recu:200.00:-200.00:valide%',
        'historique : règlements avec le solde après la ligne';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_legere_echanges(el, l1, NULL, NULL, NULL, NULL, 1, 50)) = 8, 'historique : échanges et règlements';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_legere_echanges(el, l1, NULL, 'recu', NULL, NULL, 1, 50)) = 1, 'filtre : échanges reçus';
    ASSERT (SELECT bool_and(a_traiter = false) FROM cloud_ecran_titulaire_legere_echanges(el, l1, NULL, NULL, NULL, NULL, 1, 50)), 'plus rien à traiter';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_legere_reglements(el, l1, NULL, NULL, NULL, NULL, 1, 20)) = 5, 'règlements : cinq';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_legere_reglements(el, l1, NULL, 'conteste', NULL, NULL, 1, 20)) = 1, 'filtre état';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_reglements(el, l1, NULL, NULL, NULL, NULL, 1, 20) r WHERE r.id = g1;
    ASSERT x.officine = 'Pharmacie Équipée 124' AND x.wilaya_code = '16' AND x.wilaya IS NOT NULL AND x.declare_par = 'legere' AND NOT x.a_traiter
       AND NOT x.annulable, 'règlement : confrère, wilaya avec son nom';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_reglements(em, l1, NULL, NULL, NULL, NULL, 1, 20)), 'autre titulaire : rien';

    -- ---- File du poste : curseur ----
    t0 := now();
    PERFORM pg_temp.poste(oa);
    PERFORM pg_temp.poste(oa);
    ASSERT (SELECT count(*) FROM cloud_poste_legere_mouvements(ca, NULL)) = 8, 'file complète : cinq règlements, deux échanges, une remise';
    PERFORM pg_temp.poste(oa);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_legere_mouvements(ca, t0 + interval '1 hour')), 'curseur : rien de plus récent';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_mouvements(ca, NULL) m WHERE m.id = e1;
    ASSERT x.nature = 'echange' AND x.sens = 'donne' AND x.etat = 'confirme' AND x.declare_par = 'poste' AND x.poste_ref = 21 AND x.reference = 'ECH-2026-00021',
        'échange vu du poste : donné, confirmé';

    -- ---- Courriels au titulaire léger ----
    ASSERT EXISTS (SELECT 1 FROM cloud_legere_mouvements_avis_a_envoyer(50) a WHERE a.mouvement_id = g1 AND a.nature = 'reglement_declare'
                   AND a.email = 'legere124@exemple.invalid' AND a.officine = 'Pharmacie Équipée 124' AND a.montant = 200), 'déclaré depuis son compte : alerte';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_mouvements_avis_a_envoyer(50) a WHERE a.mouvement_id = g2), 'annonce déjà confirmée : plus de courriel';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reglement_annoncer(ca, l1, 30, 'recu', 'autre', 12, NULL, NULL);
    ASSERT EXISTS (SELECT 1 FROM cloud_legere_mouvements_avis_a_envoyer(50) a WHERE a.mouvement_id = x.id AND a.nature = 'reglement_annonce'), 'annonce du confrère : à confirmer';
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_echange_annoncer(ca, l1, 31, NULL, 'donne', '[{"produit": "C", "quantite": 1, "prix": 5}]');
    ASSERT EXISTS (SELECT 1 FROM cloud_legere_mouvements_avis_a_envoyer(50) a WHERE a.mouvement_id = x.id AND a.nature = 'echange_annonce'), 'échange annoncé : à confirmer';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_echanges_avis_a_envoyer(50) a WHERE a.echange_id IN (e1, e2, x.id)), 'pas de courriel « remise » pour un échange du poste';
    PERFORM cloud_legere_mouvements_avis_noter(x.id, true);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_mouvements_avis_a_envoyer(50) a WHERE a.mouvement_id = x.id), 'envoyé une fois';
    PERFORM cloud_legere_mouvements_avis_noter(g1, false);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_mouvements_avis_a_envoyer(50) a WHERE a.mouvement_id = g1), 'échec : nouvel essai plus tard';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'confrere_avis_courriel' AND j.detail LIKE '%échange%')
       AND EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'confrere_avis_courriel_echec' AND j.detail LIKE '%règlement%'),
        'envois et échecs au journal';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.detail ILIKE '%legere124%' OR j.detail ILIKE '%@exemple%'), 'journal sans adresse';
END $$;

-- ---- Retour, puis aller rejoué deux fois ----
\ir ../retour/124_reglements_officine_legere_retour.sql
\ir ../retour/124_reglements_officine_legere_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.reglement_legere') IS NULL
       AND to_regprocedure('public.cloud_poste_legere_mouvements(text,timestamptz)') IS NULL
       AND to_regprocedure('public.cloud_ecran_titulaire_legere_reglement_declarer(text,text,uuid,uuid,text,text,numeric,text)') IS NULL, 'retour : tout retiré';
    ASSERT to_regclass('public.echange_legere') IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'echange_legere' AND column_name = 'origine')
       AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_legere_balance(text,uuid,date,date,integer,integer)', 'EXECUTE')
       AND NOT EXISTS (SELECT 1 FROM information_schema.routines r JOIN information_schema.parameters p USING (specific_name)
                       WHERE r.routine_name = 'cloud_ecran_titulaire_legere_balance' AND p.parameter_name = 'argent_recu'), 'retour : registre et fonctions du 123';
    ASSERT (SELECT count(*) FROM echange_legere WHERE demande_numero = 'DEM-2026-12401') = 1, 'retour : remises gardées';
END $$;
\ir ../124_reglements_officine_legere.sql
\ir ../124_reglements_officine_legere.sql
DO $$ BEGIN
    ASSERT to_regclass('public.reglement_legere') IS NOT NULL
       AND has_function_privilege('pharma_cloud_api', 'cloud_poste_legere_mouvements(text,timestamptz)', 'EXECUTE')
       AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_legere_reglements(text,uuid,uuid,text,date,date,integer,integer)', 'EXECUTE'),
        'aller rejoué deux fois, droits remis';
END $$;

\echo 'Tests 124 : tous réussis'
ROLLBACK;
