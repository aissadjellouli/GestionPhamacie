-- =====================================================================
-- Tests du script 126 (lot 6 H2-5 : envoi de demandes par une officine légère) et de son retour, en transaction ANNULÉE, sur une base où
-- les scripts centraux jusqu'au 126 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/126_demandes_envoyees_officine_legere_tests.sql
-- Droits ; recherche dans le référentiel (jamais de psychotrope, stupéfiant ni retiré ; 3 caractères ; service ; autre officine) ;
-- envoi (refus : autre officine, service, destinataire léger ou inconnu, relation, texte libre, autre clé, doublon, produit inconnu,
-- quantité, psychotrope, stupéfiant, retiré, patient, 30 par jour, 20 ouvertes ; n° DEM suivi ; nom du titulaire ; lignes au format du
-- 109) ; file du poste (reçue avec le nom de la légère) ; réponse et remise du poste ; « reçu » ; annulation ; liste des envoyées ; retour,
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

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000126', 'Essai 126 A');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 61) || '126', 'aaaaaaaa-0000-0000-0000-000000000126', 'principal', '1261', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000126', 'Pharmacie Équipée 126', '021000126', '16', 'Alger-Centre')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code, commune = EXCLUDED.commune;
-- Une seconde officine équipée, non reliée
INSERT INTO officine (id, libelle) VALUES ('bbbbbbbb-0000-0000-0000-000000000126', 'Essai 126 B');

-- Référentiel d'essai (base vidée dans la transaction annulée)
DELETE FROM referentiel_produit;
INSERT INTO referentiel_fichier (nature, libelle, fichier, contenu, empreinte, octets, auteur)
VALUES ('nomenclature', 'Nomenclature 126', 'n126.xlsx', '\x504b030401'::bytea, encode(sha256('\x504b030401'::bytea || convert_to(clock_timestamp()::text, 'UTF8')), 'hex'), 5, 'tests 126');
INSERT INTO referentiel_produit_version (fichier_id, libelle, en_vigueur, non_renouveles, retraits, psychotropes, auteur)
SELECT max(id), 'Nomenclature 126', 4, 1, 1, 2, 'tests 126' FROM referentiel_fichier WHERE libelle = 'Nomenclature 126';
INSERT INTO referentiel_produit (version_id, situation, num_enregistrement, dci, marque, forme, dosage, liste, classe, recherche)
SELECT v.id, x.s, x.n, x.d, x.m, x.f, x.o, x.l, cloud_referentiel_classe(x.d, x.l), cloud_majuscule_sans_accent(concat_ws(' ', x.m, x.d, x.n, x.o, x.f))
FROM (SELECT max(id) AS id FROM referentiel_produit_version) v,
     (VALUES ('en_vigueur', '126/01', 'PARACETAMOL', 'DOLIPRANE-126', 'COMPRIME', '1 G', NULL),
             ('en_vigueur', '126/02', 'AMOXICILLINE', 'AMOXÉ-126', 'GELULE', '500 MG', 'LISTE I'),
             ('non_renouvele', '126/03', 'IBUPROFENE', 'IBU-126', 'COMPRIME', '400 MG', 'LISTE II'),
             ('en_vigueur', '126/04', 'PREGABALINE', 'LYRIQA-126', 'GELULE', '75 MG', 'LISTE I'),
             ('retire', '126/05', 'METAMIZOLE', 'ANCIEN-126', 'COMPRIME', '500 MG', NULL),
             ('en_vigueur', '126/06', 'TRAMADOL', 'TRAMA-126', 'GELULE', '50 MG', 'LISTE I')) AS x(s, n, d, m, f, o, l);
INSERT INTO referentiel_substance_surveillee (motif, classe, source) VALUES ('MORPHINE-126', 'stupefiant', 'tests 126');
INSERT INTO referentiel_produit (version_id, situation, num_enregistrement, dci, marque, forme, dosage, liste, classe, recherche)
SELECT max(id), 'en_vigueur', '126/07', 'MORPHINE-126', 'MORPHO-126', 'AMPOULE', '10 MG', 'LISTE I', cloud_referentiel_classe('MORPHINE-126', 'LISTE I'),
       'MORPHO-126 MORPHINE-126 126/07' FROM referentiel_produit_version;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e126', 'Éditeur 126', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e126@exemple.invalid', 'tests 126');
END $$;
SELECT pg_temp.session('editeur.e126', repeat('e6', 32));

DO $$
DECLARE ee text := repeat('e6', 32); el text := repeat('61', 32); em text := repeat('62', 32);
        ca text := repeat('a', 61) || '126'; oa uuid := 'aaaaaaaa-0000-0000-0000-000000000126'; ob uuid := 'bbbbbbbb-0000-0000-0000-000000000126';
        w text; c int; l1 uuid; l2 uuid; x record; rel uuid; n bigint; fn text; p1 bigint; p2 bigint; p3 bigint; psy bigint; ret bigint; stu bigint;
        d1 uuid; d2 uuid; num1 text; i int;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;
    SELECT id INTO p1 FROM referentiel_produit WHERE marque = 'DOLIPRANE-126';
    SELECT id INTO p2 FROM referentiel_produit WHERE marque = 'AMOXÉ-126';
    SELECT id INTO p3 FROM referentiel_produit WHERE marque = 'IBU-126';
    SELECT id INTO psy FROM referentiel_produit WHERE marque = 'LYRIQA-126';
    SELECT id INTO ret FROM referentiel_produit WHERE marque = 'ANCIEN-126';
    SELECT id INTO stu FROM referentiel_produit WHERE marque = 'MORPHO-126';
    ASSERT (SELECT classe FROM referentiel_produit WHERE id = psy) = 'psychotrope' AND (SELECT classe FROM referentiel_produit WHERE id = stu) = 'stupefiant',
        'classes d''essai';

    -- ---- Droits ----
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_titulaire_legere_produits(text,uuid,text,integer,integer)',
                              'cloud_ecran_titulaire_legere_produits_choisis(text,uuid,bigint[])',
                              'cloud_ecran_titulaire_legere_demande_envoyer(text,uuid,uuid,boolean,jsonb)',
                              'cloud_ecran_titulaire_legere_demandes_envoyees(text,uuid,text,integer,integer)',
                              'cloud_ecran_titulaire_legere_demande_annuler(text,uuid,uuid,text)',
                              'cloud_ecran_titulaire_legere_demande_recue(text,uuid,uuid)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;

    -- Deux officines légères : L1 (reliée à A), L2 (non reliée)
    SELECT y.officine INTO l1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-126-1', true, 'Pharmacie Légère 126',
        '1 rue des Essais', '0550000136', w, c, 'titulaire.l126', 'Titulaire <Légère> 126', NULL, 'legere126@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    SELECT y.officine INTO l2 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-126-2', true, 'Pharmacie Légère 126 bis',
        '2 rue des Essais', '0550000137', w, c, 'titulaire.m126', 'Titulaire Légère bis', NULL, 'legere126b@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    UPDATE legere_service SET ouvert = true WHERE service = 'echanges';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id IN (l1, l2);
    PERFORM pg_temp.session('titulaire.l126', el);
    PERFORM pg_temp.session('titulaire.m126', em);
    PERFORM pg_temp.poste(oa);
    SELECT relation_id INTO rel FROM cloud_poste_relation_demander(ca, 'AG-L-126-1');
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel, true) = 'ok', 'relation acceptée';

    -- ---- Recherche dans le référentiel ----
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_legere_produits(el, l1, '126', 1, 10);
    ASSERT n = 3, 'sans psychotrope, stupéfiant ni retiré : ' || n;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_produits(el, l1, '126', 1, 10) y WHERE y.id IN (psy, ret, stu)), 'jamais proposés';
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_legere_produits(el, l1, 'amoxe', 1, 10);
    ASSERT n = 1, 'sans accent';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_produits(el, l1, 'am', 1, 10)), '3 caractères au moins';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_produits(em, l1, '126', 1, 10)), 'officine d''un autre : rien';
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_legere_produits_choisis(el, l1, ARRAY[p2, psy, p1, ret]);
    ASSERT n = 2, 'choisis : psychotrope et retiré écartés';
    SELECT y.id INTO x FROM cloud_ecran_titulaire_legere_produits_choisis(el, l1, ARRAY[p2, p1]) y LIMIT 1;
    ASSERT x.id = p2, 'ordre des choisis gardé';

    -- ---- Envoi : refus ----
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(em, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1)))) = 'refuse', 'officine d''un autre';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(em, l2, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1)))) = 'relation', 'non reliée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, ob, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1)))) = 'relation', 'équipée non reliée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, l2, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1)))) = 'destinataire', 'jamais à une légère (Q16)';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, NULL, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1)))) = 'destinataire', 'destinataire absent';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, '[{"produit": "DOLIPRANE 1 G", "quantite": 1}]')) = 'lignes', 'texte libre refusé';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1, 'nom', 'x')))) = 'lignes', 'autre clé refusée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1), jsonb_build_object('produit', p1, 'quantite', 2)))) = 'lignes', 'doublon';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, '[{"produit": 999999999999, "quantite": 1}]')) = 'lignes', 'produit inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 0)))) = 'lignes', 'quantité nulle';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1000)))) = 'lignes', 'quantité trop grande';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1.5)))) = 'lignes', 'quantité non entière';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, '[]')) = 'lignes', 'aucune ligne';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1), jsonb_build_object('produit', psy, 'quantite', 1)))) = 'psychotrope', 'psychotrope refusé';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', stu, 'quantite', 1)))) = 'psychotrope', 'stupéfiant refusé';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', ret, 'quantite', 1)))) = 'retire', 'retiré refusé';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, NULL, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1)))) = 'patient', 'patient';
    UPDATE legere_service_officine SET ouvert = false WHERE service = 'echanges' AND officine_id = l1;
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1)))) = 'service', 'service fermé';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_produits(el, l1, '126', 1, 10)), 'service fermé : aucune recherche';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;
    ASSERT NOT EXISTS (SELECT 1 FROM demande_officine WHERE emettrice = l1), 'rien d''envoyé après les refus';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l1 AND j.evenement = 'confrere_demande_refusee' AND j.detail LIKE '%psychotrope%'),
        'refus psychotrope journalisé';

    -- ---- Envoi accepté ----
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true,
        jsonb_build_array(jsonb_build_object('produit', p2, 'quantite', 3), jsonb_build_object('produit', p1, 'quantite', 2)));
    ASSERT x.statut = 'ok' AND x.numero ~ '^DEM-[0-9]{4}-00001$', 'première demande : ' || x.statut || ' ' || coalesce(x.numero, '');
    d1 := x.demande_id; num1 := x.numero;
    SELECT * INTO x FROM demande_officine WHERE id = d1;
    ASSERT x.emettrice = l1 AND x.destinataire = oa AND x.etat = 'envoyee' AND x.patient_attend AND x.echeance > now() + interval '23 hours', 'demande créée';
    ASSERT x.employe = 'Titulaire  Légère  126', 'nom du titulaire sans balise : ' || x.employe;
    ASSERT x.lignes -> 0 ->> 'produit' = 'AMOXÉ-126 500 MG GELULE' AND x.lignes -> 0 ->> 'num_enregistrement' = '126/02' AND (x.lignes -> 0 ->> 'quantite')::int = 3
           AND (x.lignes -> 1 ->> 'rang')::int = 2, 'lignes au format du 109, ordre gardé';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, false, jsonb_build_array(jsonb_build_object('produit', p3, 'quantite', 1)));
    ASSERT x.statut = 'ok' AND x.numero = left(num1, 9) || '00002', 'n° suivant : ' || x.numero;
    d2 := x.demande_id;

    -- ---- File du poste : demande reçue, nom de la légère ----
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_confrere_file(ca) f WHERE f.demande_id = d1;
    ASSERT x.sens = 'recue' AND x.officine_nom = 'Pharmacie Légère 126' AND x.officine_telephone = '0550000136' AND x.employe = 'Titulaire  Légère  126',
        'reçue au poste avec le nom de la légère';

    -- ---- Liste des envoyées ----
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_legere_demandes_envoyees(el, l1, NULL, 1, 20);
    ASSERT n = 2, 'deux envoyées';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_demandes_envoyees(el, l1, 'envoyee', 1, 20) y WHERE y.id = d1;
    ASSERT x.officine = 'Pharmacie Équipée 126' AND x.wilaya_code = '16' AND x.wilaya IS NOT NULL AND x.total = 2, 'confrère et wilaya avec son nom';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_demandes_envoyees(em, l1, NULL, 1, 20)), 'officine d''un autre : rien';

    -- ---- Réponse et remise du poste, puis « reçu » ----
    ASSERT cloud_ecran_titulaire_legere_demande_recue(el, l1, d1) = 'fige', '« reçu » avant la remise : refusé';
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_confrere_repondre(ca, d1, true, NULL, '[{"rang": 1, "quantite": 2}, {"rang": 2, "quantite": 2}]') = 'ok', 'acceptée au poste';
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_confrere_remettre(ca, d1, jsonb_build_array(
        jsonb_build_object('rang', 1, 'lot', 'L1', 'peremption', to_char(current_date + 400, 'YYYY-MM-DD'), 'quantite', 2),
        jsonb_build_object('rang', 2, 'lot', 'L2', 'peremption', to_char(current_date + 400, 'YYYY-MM-DD'), 'quantite', 2))) = 'ok', 'remise au poste';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_demandes_envoyees(el, l1, NULL, 1, 20) LIMIT 1;
    ASSERT x.id = d1 AND x.etat = 'remise' AND jsonb_array_length(x.remise) = 2, 'remise en tête de liste';
    ASSERT cloud_ecran_titulaire_legere_demande_recue(em, l1, d1) = 'refuse', '« reçu » d''un autre';
    ASSERT cloud_ecran_titulaire_legere_demande_recue(el, l1, d1) = 'ok', '« reçu »';
    ASSERT (SELECT etat FROM demande_officine WHERE id = d1) = 'recue', 'état reçue';
    ASSERT cloud_ecran_titulaire_legere_demande_recue(el, l1, d1) = 'fige', 'deux fois : figé';
    ASSERT cloud_ecran_titulaire_legere_demande_annuler(el, l1, d1, 'plus besoin') = 'fige', 'reçue : plus annulable';

    -- ---- Annulation ----
    ASSERT cloud_ecran_titulaire_legere_demande_annuler(el, l1, d2, 'x') = 'raison', 'raison trop courte';
    ASSERT cloud_ecran_titulaire_legere_demande_annuler(el, l1, d2, '<b>non</b>') = 'raison', 'raison avec balise';
    ASSERT cloud_ecran_titulaire_legere_demande_annuler(em, l1, d2, 'plus besoin') = 'refuse', 'annulation d''un autre';
    ASSERT cloud_ecran_titulaire_legere_demande_annuler(el, l1, gen_random_uuid(), 'plus besoin') = 'inconnue', 'inconnue';
    ASSERT cloud_ecran_titulaire_legere_demande_annuler(el, l1, d2, '  Patient parti  ') = 'ok', 'annulée';
    SELECT * INTO x FROM demande_officine WHERE id = d2;
    ASSERT x.etat = 'annulee' AND x.raison = 'Patient parti', 'raison gardée sans espaces de bord';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = oa AND j.evenement = 'confrere_demande_annulee'), 'annulation journalisée chez le confrère';

    -- ---- Limites : 20 ouvertes vers un même confrère, puis 30 par jour ----
    FOR i IN 1..20 LOOP
        ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1)))) = 'ok', 'envoi ' || i;
    END LOOP;
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1)))) = 'ouvertes', '20 ouvertes';
    UPDATE demande_officine SET etat = 'annulee', raison = 'essai' WHERE emettrice = l1 AND etat = 'envoyee';
    FOR i IN 1..8 LOOP
        PERFORM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1)));
    END LOOP;
    SELECT count(*) INTO n FROM demande_officine WHERE emettrice = l1;
    ASSERT n = 30, '30 envoyées aujourd''hui : ' || n;
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_legere_demande_envoyer(el, l1, oa, true, jsonb_build_array(jsonb_build_object('produit', p1, 'quantite', 1)))) = 'limite', '30 par jour';
END $$;

-- ---- Retour (deux fois), puis aller (deux fois) ----
\ir ../retour/126_demandes_envoyees_officine_legere_retour.sql
\ir ../retour/126_demandes_envoyees_officine_legere_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_ecran_titulaire_legere_demande_envoyer(text,uuid,uuid,boolean,jsonb)') IS NULL
           AND to_regprocedure('public.cloud_ecran_titulaire_legere_produits(text,uuid,text,integer,integer)') IS NULL, 'retour : fonctions retirées';
    ASSERT EXISTS (SELECT 1 FROM demande_officine d JOIN officine_legere l ON l.officine_id = d.emettrice WHERE l.nom = 'Pharmacie Légère 126'),
        'retour : demandes gardées';
END $$;
\ir ../126_demandes_envoyees_officine_legere.sql
\ir ../126_demandes_envoyees_officine_legere.sql
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_legere_demande_envoyer(text,uuid,uuid,boolean,jsonb)', 'EXECUTE'),
        'aller rejoué deux fois, droits remis';
END $$;

\echo 'Tests 126 : tous réussis'
ROLLBACK;
