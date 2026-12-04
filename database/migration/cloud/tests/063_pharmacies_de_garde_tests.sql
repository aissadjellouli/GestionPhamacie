-- =====================================================================
-- Tests du script 063 (pharmacies de garde : responsables de zone, tableau, confirmation, lecture par le poste), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/063_pharmacies_de_garde_tests.sql
-- Droits (aucun droit direct, écrans et API des postes séparés) ; désignation par l'éditeur seulement ; zone couverte (commune, daïra,
-- wilaya) ; contrôles avant le code ; ajout, doublon, retrait ; confirmation par le titulaire de l'officine ; lecture du poste (jour,
-- mienne), officine déduite du certificat ; adresse tenue par le miroir pharmacie.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'garde', 'SELECT'), 'garde : aucun droit direct (écrans)';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'garde', 'SELECT'), 'garde : aucun droit direct (API)';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'garde_responsable', 'SELECT'), 'responsables : aucun droit direct';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_garde_etat(text)', 'EXECUTE'), 'lecture du poste : API des postes';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_garde_etat(text)', 'EXECUTE'), 'lecture du poste fermée aux écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_garde_ajouter(text, text, text, text, timestamp, timestamp, text)', 'EXECUTE'), 'saisie fermée à l''API des postes';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_garde_ajouter(text, text, text, text, timestamp, timestamp, text)', 'EXECUTE'), 'saisie pour les écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_garde_verifier(uuid, text, text, timestamptz, timestamptz, uuid, boolean)', 'EXECUTE'), 'contrôle interne';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_garde_ajouter(text, text, text, text, timestamp, timestamp, text)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT (SELECT p.prosecdef FROM pg_proc p WHERE p.proname = 'cloud_poste_garde_etat'), 'SECURITY DEFINER';
    ASSERT (SELECT p.proconfig::text FROM pg_proc p WHERE p.proname = 'cloud_poste_garde_etat') LIKE '%search_path=public, pg_temp%', 'search_path fixé';
END $$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e641', 'Éditeur 0641', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e641@exemple.invalid', 'tests 063');
    PERFORM cloud_compte_distant_creer('resp.r641', 'Responsable 0641', 'titulaire', '$2a$12$' || repeat('r', 53), NULL, 'r641@exemple.invalid', 'tests 063');
    PERFORM cloud_compte_distant_creer('titulaire.t641', 'Titulaire 0641', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't641@exemple.invalid', 'tests 063');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT x.jeton, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES ('editeur.e641', repeat('6e', 32)), ('resp.r641', repeat('6a', 32)), ('titulaire.t641', repeat('6b', 32))) x(identifiant, jeton)
JOIN compte_distant c ON c.identifiant = x.identifiant;

-- Code de confirmation d'action valable pour la session dont le jeton est donné
CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;

-- Officines : A (Bab El Oued, wilaya 16), B (Alger Centre, wilaya 16), C (sans localisation), D (Bab El Oued, même commune que A)
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000641', 'Essai 0641 A'), ('bbbbbbbb-0000-0000-0000-000000000641', 'Essai 0641 B'),
    ('cccccccc-0000-0000-0000-000000000641', 'Essai 0641 C'), ('dddddddd-0000-0000-0000-000000000641', 'Essai 0641 D');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id) VALUES
    ('aaaaaaaa-0000-0000-0000-000000000641', 'Pharmacie Aube 0641', '021000001', '16', 'Bab El Oued', 557),
    ('bbbbbbbb-0000-0000-0000-000000000641', 'Pharmacie Brise 0641', '021000002', '16', 'Alger Centre', 556),
    ('cccccccc-0000-0000-0000-000000000641', 'Pharmacie Cime 0641', NULL, NULL, NULL, NULL),
    ('dddddddd-0000-0000-0000-000000000641', 'Pharmacie Dune 0641', '021000004', '16', 'Bab El Oued', 557);
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '4', 'aaaaaaaa-0000-0000-0000-000000000641', 'principal', '6411', now() + interval '1 year'),
       (repeat('b', 63) || '4', 'bbbbbbbb-0000-0000-0000-000000000641', 'principal', '6412', now() + interval '1 year');
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, 'aaaaaaaa-0000-0000-0000-000000000641', 'tests 063', ARRAY['consulter', 'reseaux'] FROM compte_distant c WHERE c.identifiant = 'titulaire.t641';

DO $$
DECLARE e text := repeat('6e', 32); r text := repeat('6a', 32); t text := repeat('6b', 32); refuse boolean := false;
        v_loc timestamp := date_trunc('hour', now() AT TIME ZONE 'Africa/Algiers') + interval '2 days';
        a uuid := 'aaaaaaaa-0000-0000-0000-000000000641'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000641'; n int; g bigint; x record;
BEGIN
    -- Un titulaire non désigné n'a pas l'écran de saisie ; la désignation est réservée à l'éditeur
    BEGIN PERFORM cloud_ecran_garde_zone_liste(t, NULL, NULL, NULL, 1, 20); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'titulaire non désigné refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_garde_responsable_designer(r, 'titulaire.t641', 'Commune 16 · Bab El Oued', pg_temp.code_action(r)); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'désignation réservée à l''éditeur'; refuse := false;
    BEGIN PERFORM cloud_ecran_garde_zones(t); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'liste des zones réservée à l''éditeur';

    -- Désignation : contrôles avant le code, code exigé, doublon
    ASSERT (SELECT statut FROM cloud_ecran_garde_responsable_designer(e, 'inconnu.x', 'Commune 16 · Bab El Oued', repeat('c', 64))) = 'compte', 'compte inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_garde_responsable_designer(e, 'editeur.e641', 'Commune 16 · Bab El Oued', repeat('c', 64))) = 'compte', 'un éditeur n''est pas un titulaire désignable';
    ASSERT (SELECT statut FROM cloud_ecran_garde_responsable_designer(e, 'resp.r641', 'Commune 16 · Nulle part', repeat('c', 64))) = 'zone', 'zone inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_garde_responsable_designer(e, 'resp.r641', 'Commune 16 · Bab El Oued', repeat('d', 64))) = 'aucun', 'code exigé';
    ASSERT (SELECT statut FROM cloud_ecran_garde_responsable_designer(e, 'RESP.R641', 'commune 16 · bab el oued', pg_temp.code_action(e))) = 'ok', 'désigné (casse sans effet)';
    ASSERT (SELECT statut FROM cloud_ecran_garde_responsable_designer(e, 'resp.r641', 'Commune 16 · Bab El Oued', pg_temp.code_action(e))) = 'existe', 'doublon';
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_responsables(e, 1, 20)) = 1, 'liste des responsables';
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_zones(e)) = 69 + 548 + 1541, 'zones proposées : wilayas, daïras, communes';
    ASSERT (SELECT niveau || code FROM cloud_garde_zone_depuis_libelle('Daïra 16 · Bab El Oued')) = 'daira174', 'zone daïra résolue';

    -- Saisie par le responsable de la commune de A
    ASSERT (SELECT editeur FROM cloud_ecran_garde_mes_zones(r) LIMIT 1) = false, 'le responsable n''est pas l''éditeur';
    ASSERT (SELECT zone FROM cloud_ecran_garde_mes_zones(r) LIMIT 1) = 'Commune 16 · Bab El Oued', 'sa zone';
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_pharmacies(r)) = 2, 'pharmacies de sa commune seulement (A et D)';
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_pharmacies(e)) = 3, 'l''éditeur voit toutes les pharmacies localisées (A, B, D)';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Inconnue · Bab El Oued', 'commune', 'nuit', v_loc, v_loc + interval '10 hours', repeat('c', 64))) = 'pharmacie', 'pharmacie inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Brise 0641 · Alger Centre', 'commune', 'nuit', v_loc, v_loc + interval '10 hours', repeat('c', 64))) = 'hors_zone', 'zone non couverte';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Cime 0641 · commune non renseignée', 'commune', 'nuit', v_loc, v_loc + interval '10 hours', repeat('c', 64))) = 'localisation', 'officine sans localisation';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Aube 0641 · Bab El Oued', 'quartier', 'nuit', v_loc, v_loc + interval '10 hours', repeat('c', 64))) = 'zone', 'niveau de zone';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Aube 0641 · Bab El Oued', 'commune', 'matin', v_loc, v_loc + interval '10 hours', repeat('c', 64))) = 'type', 'type de garde';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Aube 0641 · Bab El Oued', 'commune', 'nuit', v_loc, v_loc - interval '1 hour', repeat('c', 64))) = 'periode', 'fin avant le début';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Aube 0641 · Bab El Oued', 'commune', 'nuit', v_loc, v_loc + interval '8 days', repeat('c', 64))) = 'periode', 'plus de 7 jours';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Aube 0641 · Bab El Oued', 'commune', 'nuit', v_loc - interval '10 days', v_loc - interval '9 days', repeat('c', 64))) = 'passee', 'garde passée';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Aube 0641 · Bab El Oued', 'wilaya', 'nuit', v_loc, v_loc + interval '10 hours', repeat('c', 64))) = 'hors_zone', 'un responsable de commune ne couvre pas la wilaya';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Aube 0641 · Bab El Oued', 'commune', 'nuit', v_loc, v_loc + interval '10 hours', repeat('d', 64))) IN ('aucun', 'faux'), 'code exigé (un code faux est refusé)';
    ASSERT NOT EXISTS (SELECT 1 FROM garde), 'rien n''est inscrit avant le code';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Aube 0641 · Bab El Oued', 'commune', 'nuit', v_loc, v_loc + interval '10 hours', pg_temp.code_action(r))) = 'ok', 'garde inscrite';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'pharmacie aube 0641 · bab el oued', 'commune', 'nuit', v_loc, v_loc + interval '10 hours', pg_temp.code_action(r))) = 'existe', 'doublon (casse sans effet)';
    ASSERT (SELECT zone_code || source FROM garde LIMIT 1) = '557saisie', 'zone déduite de l''officine, source saisie';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(e, 'Pharmacie Aube 0641 · Bab El Oued', 'wilaya', 'week_end', v_loc, v_loc + interval '30 hours', pg_temp.code_action(e))) = 'ok', 'l''éditeur inscrit une garde de wilaya';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(e, 'Pharmacie Brise 0641 · Alger Centre', 'commune', 'ferie', v_loc, v_loc + interval '10 hours', pg_temp.code_action(e))) = 'ok', 'l''éditeur inscrit une garde ailleurs';

    -- Liste : le responsable ne voit que sa zone ; la wilaya et l'autre commune lui échappent ; filtre par type
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_zone_liste(r, NULL, NULL, NULL, 1, 20)) = 1, 'le responsable voit sa commune seulement';
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_zone_liste(e, NULL, NULL, NULL, 1, 20)) = 3, 'l''éditeur voit tout';
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_zone_liste(e, NULL, NULL, 'ferie', 1, 20)) = 1, 'filtre par type';
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_zone_liste(e, (v_loc + interval '10 days')::date, NULL, NULL, 1, 20)) = 0, 'filtre par période';

    -- Un responsable de wilaya couvre la wilaya et ses communes
    ASSERT (SELECT statut FROM cloud_ecran_garde_responsable_designer(e, 'resp.r641', 'Wilaya 16 · ' || (SELECT nom FROM ref_wilaya WHERE code = '16'), pg_temp.code_action(e))) = 'ok', 'responsable de wilaya';
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_zone_liste(r, NULL, NULL, NULL, 1, 20)) = 3, 'la wilaya couvre toutes ses gardes';
    ASSERT (SELECT statut FROM cloud_ecran_garde_ajouter(r, 'Pharmacie Dune 0641 · Bab El Oued', 'wilaya', 'nuit', v_loc + interval '5 days', v_loc + interval '5 days 10 hours', pg_temp.code_action(r))) = 'ok', 'garde de wilaya par le responsable de wilaya';

    -- Confirmation par le titulaire de A (droit « reseaux »)
    SELECT id INTO g FROM garde WHERE officine_id = a AND zone_niveau = 'commune';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_gardes(t, a, 1, 20)) = 2, 'gardes de l''officine A (commune et wilaya)';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_gardes(t, b, 1, 20)) = 0, 'aucune garde d''une officine qui n''est pas la sienne';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_garde_tableau(t, a, 1, 20)) >= 2, 'tableau de la zone de A';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_garde_tableau(t, a, 1, 20) WHERE nom = 'Pharmacie Brise 0641'), 'une autre commune n''est pas dans le tableau de A';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_garde_confirmer(t, b, g, pg_temp.code_action(t))) = 'refuse', 'officine non rattachée au compte';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_garde_confirmer(t, a, 999999, repeat('c', 64))) = 'inconnue', 'garde inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_garde_confirmer(t, a, g, repeat('d', 64))) IN ('aucun', 'faux'), 'code exigé (un code faux est refusé)';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_garde_confirmer(t, a, g, pg_temp.code_action(t))) = 'ok', 'confirmée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_garde_confirmer(t, a, g, pg_temp.code_action(t))) = 'deja', 'déjà confirmée';
    ASSERT (SELECT confirmee_par IS NOT NULL FROM garde WHERE id = g), 'confirmation attribuée au compte';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_garde_confirmer(t, a, (SELECT id FROM garde WHERE officine_id = b), pg_temp.code_action(t))) = 'inconnue', 'la garde d''une autre officine n''est pas confirmable';

    -- Retrait : le responsable de wilaya retire ; la garde disparaît des listes
    SELECT id INTO g FROM garde WHERE officine_id = b;
    ASSERT (SELECT statut FROM cloud_ecran_garde_retirer(r, 999999, repeat('c', 64))) = 'inconnue', 'retrait d''une garde absente';
    ASSERT (SELECT statut FROM cloud_ecran_garde_retirer(r, g, pg_temp.code_action(r))) = 'ok', 'retirée (zone couverte par la wilaya)';
    ASSERT (SELECT statut FROM cloud_ecran_garde_retirer(r, g, pg_temp.code_action(r))) = 'inconnue', 'déjà retirée';
    ASSERT (SELECT retiree_le IS NOT NULL FROM garde WHERE id = g), 'retrait = date, jamais d''effacement';

    -- Journal des accès : refus et décisions
    SELECT count(*) INTO n FROM journal_acces_distant WHERE evenement = 'garde';
    ASSERT n >= 10, 'décisions et refus au journal des accès';
END $$;

-- Poste : jour (zone de l'officine du certificat) et mienne (ses gardes à venir) ; officine déduite du certificat
DO $$
DECLARE a uuid := 'aaaaaaaa-0000-0000-0000-000000000641'; x record; n int;
        v_ca text := repeat('a', 63) || '4'; v_cb text := repeat('b', 63) || '4'; refuse boolean := false;
BEGIN
    -- Une garde en cours chez D (commune de A) et une de wilaya chez B, posées directement pour les heures du jour
    INSERT INTO garde (officine_id, zone_niveau, zone_code, type, debut, fin, source)
    VALUES ('dddddddd-0000-0000-0000-000000000641', 'commune', '557', 'nuit', now() - interval '1 hour', now() + interval '3 hours', 'saisie'),
           ('bbbbbbbb-0000-0000-0000-000000000641', 'wilaya', '16', 'nuit', now() - interval '1 hour', now() + interval '3 hours', 'saisie'),
           ('bbbbbbbb-0000-0000-0000-000000000641', 'commune', '556', 'week_end', now() - interval '2 hours', now() + interval '3 hours', 'saisie');
    PERFORM set_config('app.officine_id', a::text, true);
    SELECT count(*) INTO n FROM cloud_poste_garde_etat(v_ca) WHERE genre = 'jour';
    ASSERT n = 2, format('A voit la garde de sa commune (D) et celle de sa wilaya (B), pas celle d''Alger Centre : %s', n);
    ASSERT (SELECT nom || telephone FROM cloud_poste_garde_etat(v_ca) WHERE genre = 'jour' AND zone_niveau = 'commune') = 'Pharmacie Dune 0641021000004', 'nom et téléphone publics';
    ASSERT (SELECT count(*) FROM cloud_poste_garde_etat(v_ca) WHERE genre = 'mienne') = 2, 'ses gardes à venir : commune et wilaya (deux jours plus tard et cinq jours plus tard : une seule dans 30 jours chacune)';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_garde_etat(v_ca) WHERE genre = 'mienne' AND nom IS NOT NULL), 'la ligne « mienne » ne porte aucun nom';
    ASSERT (SELECT bool_or(confirmee) FROM cloud_poste_garde_etat(v_ca) WHERE genre = 'mienne'), 'confirmation visible sur le poste';
    -- B voit la garde de wilaya et la sienne, pas celle de la commune de A
    PERFORM set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000000641', true);
    ASSERT (SELECT count(*) FROM cloud_poste_garde_etat(v_cb) WHERE genre = 'jour') = 2, 'B : wilaya et sa commune';
    ASSERT (SELECT bool_or(moi) FROM cloud_poste_garde_etat(v_cb) WHERE genre = 'jour'), 'B se reconnaît';
    -- Certificat d'une autre officine : refusé
    BEGIN PERFORM cloud_poste_garde_etat(v_ca); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'officine courante différente du certificat : refus';
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- Adresse tenue par le miroir pharmacie
DO $$
DECLARE a uuid := 'aaaaaaaa-0000-0000-0000-000000000641';
BEGIN
    PERFORM set_config('app.officine_id', a::text, true);
    INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, adresse, telephone, wilaya_code, commune, commune_id)
    VALUES (a, 1, 1, 1, 'Pharmacie Aube 0641', '12 rue des Essais, Bab El Oued', '021000001', '16', 'Bab El Oued', 557);
    ASSERT (SELECT adresse FROM reseau_officine WHERE officine_id = a) = '12 rue des Essais, Bab El Oued', 'adresse reprise du miroir pharmacie';
    UPDATE pharmacie SET adresse = '14 rue des Essais' WHERE officine_id = a AND id = 1;
    ASSERT (SELECT adresse FROM reseau_officine WHERE officine_id = a) = '14 rue des Essais', 'adresse mise à jour';
    PERFORM set_config('app.officine_id', '', true);
END $$;

\echo 'Tests 063 : tous réussis (transaction annulée)'
ROLLBACK;
