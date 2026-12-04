-- =====================================================================
-- Tests du script 064 (pharmacies de garde : import d'une liste officielle contrôlée par l'éditeur), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/064_gardes_import_liste_officielle_tests.sql
-- Droits (aucun droit direct) ; dépôt par l'éditeur ou un responsable (jamais un titulaire non désigné) ; jugement de chaque ligne (pharmacie
-- reconnue sur son nom et sa commune, ambiguë, inconnue, zone, type, période, passée, hors zone) ; rien de publié au dépôt ; publication et rejet
-- réservés à l'éditeur, avec code ; lignes rejugées à la publication ; lot décidé une seule fois ; un responsable ne voit que ses lots.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'garde_import_lot', 'SELECT'), 'lots : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'garde_import_ligne', 'SELECT'), 'lignes : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'garde_import_lot', 'SELECT'), 'lots : fermés à l''API des postes';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_garde_import_publier(text, bigint, text)', 'EXECUTE'), 'publication pour les écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_garde_import_publier(text, bigint, text)', 'EXECUTE'), 'publication fermée à l''API des postes';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_garde_trouver_officine(text, text)', 'EXECUTE'), 'recherche interne';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_garde_import_deposer(text, text, text, jsonb)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT cloud_garde_horodatage('2026-12-05T20:00') IS NOT NULL AND cloud_garde_horodatage('2026-13-45T20:00') IS NULL AND cloud_garde_horodatage('demain') IS NULL, 'date lue sans erreur';
END $$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e651', 'Éditeur 0651', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e651@exemple.invalid', 'tests 064');
    PERFORM cloud_compte_distant_creer('resp.r651', 'Responsable 0651', 'titulaire', '$2a$12$' || repeat('r', 53), NULL, 'r651@exemple.invalid', 'tests 064');
    PERFORM cloud_compte_distant_creer('titulaire.t651', 'Titulaire 0651', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't651@exemple.invalid', 'tests 064');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT x.jeton, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES ('editeur.e651', repeat('7e', 32)), ('resp.r651', repeat('7a', 32)), ('titulaire.t651', repeat('7b', 32))) x(identifiant, jeton)
JOIN compte_distant c ON c.identifiant = x.identifiant;
INSERT INTO garde_responsable (compte_id, niveau, code) SELECT id, 'commune', '557' FROM compte_distant WHERE identifiant = 'resp.r651';

CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;

-- A et A2 : même nom, deux communes ; B : Alger Centre ; la commune lève l'ambiguïté du nom
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000651', 'Essai 0651 A'), ('a2a2a2a2-0000-0000-0000-000000000651', 'Essai 0651 A2'),
    ('bbbbbbbb-0000-0000-0000-000000000651', 'Essai 0651 B');
INSERT INTO reseau_officine (officine_id, nom, wilaya_code, commune, commune_id) VALUES
    ('aaaaaaaa-0000-0000-0000-000000000651', 'Pharmacie de l''Espoir 0651', '16', 'Bab El Oued', 557),
    ('a2a2a2a2-0000-0000-0000-000000000651', 'Pharmacie de l''Espoir 0651', '16', 'Alger Centre', 556),
    ('bbbbbbbb-0000-0000-0000-000000000651', 'Pharmacie Horizon 0651', '16', 'Alger Centre', 556);

DO $$
DECLARE e text := repeat('7e', 32); r text := repeat('7a', 32); t text := repeat('7b', 32); refuse boolean := false;
        d1 text := to_char(now() AT TIME ZONE 'Africa/Algiers' + interval '3 days', 'YYYY-MM-DD');
        d0 text := to_char(now() AT TIME ZONE 'Africa/Algiers' - interval '5 days', 'YYYY-MM-DD');
        lot bigint; x record; n int; l jsonb;
BEGIN
    BEGIN PERFORM cloud_ecran_garde_import_lots(t, 1, 10); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'un titulaire non désigné ne dépose ni ne lit'; refuse := false;
    BEGIN PERFORM cloud_ecran_garde_import_publier(r, 1, pg_temp.code_action(r)); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'la publication est réservée à l''éditeur'; refuse := false;
    BEGIN PERFORM cloud_ecran_garde_import_rejeter(r, 1, 'motif', pg_temp.code_action(r)); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'le rejet est réservé à l''éditeur';

    -- Dépôt : contrôles du lot
    ASSERT (SELECT statut FROM cloud_ecran_garde_import_deposer(e, 'x', 'liste.csv', '[{}]'::jsonb)) = 'organisme', 'organisme de 2 caractères au moins';
    ASSERT (SELECT statut FROM cloud_ecran_garde_import_deposer(e, 'DSP Alger', 'liste.csv', '{"a":1}'::jsonb)) = 'format', 'liste attendue';
    ASSERT (SELECT statut FROM cloud_ecran_garde_import_deposer(e, 'DSP Alger', 'liste.csv', '[]'::jsonb)) = 'vide', 'liste vide';
    ASSERT NOT EXISTS (SELECT 1 FROM garde_import_lot), 'aucun lot créé par un refus';

    -- Dépôt par l'éditeur : une ligne valide (A, commune), une ambiguë (nom sans commune), une inconnue, une de B, une passée, un type inconnu, une date illisible, un doublon de A
    l := jsonb_build_array(
        jsonb_build_object('pharmacie', 'PHARMACIE DE L''ESPOIR 0651', 'commune', 'bab el oued', 'zone', 'commune', 'type', 'nuit', 'debut', d1 || 'T20:00', 'fin', d1 || 'T23:59'),
        jsonb_build_object('pharmacie', 'Pharmacie de l''Espoir 0651', 'commune', '', 'zone', 'commune', 'type', 'nuit', 'debut', d1 || 'T20:00', 'fin', d1 || 'T23:59'),
        jsonb_build_object('pharmacie', 'Pharmacie Inconnue', 'commune', 'Bab El Oued', 'zone', 'commune', 'type', 'nuit', 'debut', d1 || 'T20:00', 'fin', d1 || 'T23:59'),
        jsonb_build_object('pharmacie', 'Pharmacie Horizon 0651', 'commune', 'Alger Centre', 'zone', 'wilaya', 'type', 'week_end', 'debut', d1 || 'T12:00', 'fin', d1 || 'T23:00'),
        jsonb_build_object('pharmacie', 'Pharmacie Horizon 0651', 'commune', 'Alger Centre', 'zone', 'commune', 'type', 'nuit', 'debut', d0 || 'T20:00', 'fin', d0 || 'T23:00'),
        jsonb_build_object('pharmacie', 'Pharmacie Horizon 0651', 'commune', 'Alger Centre', 'zone', 'commune', 'type', 'matin', 'debut', d1 || 'T20:00', 'fin', d1 || 'T23:00'),
        jsonb_build_object('pharmacie', 'Pharmacie Horizon 0651', 'commune', 'Alger Centre', 'zone', 'commune', 'type', 'nuit', 'debut', '2026-13-45T20:00', 'fin', d1 || 'T23:00'),
        jsonb_build_object('pharmacie', 'Pharmacie de l''Espoir 0651', 'commune', 'Bab El Oued', 'zone', 'commune', 'type', 'nuit', 'debut', d1 || 'T20:00', 'fin', d1 || 'T23:30'),
        to_jsonb('ligne illisible'::text));
    SELECT * INTO x FROM cloud_ecran_garde_import_deposer(e, 'DSP d''Alger', 'gardes.csv', l);
    ASSERT x.statut = 'ok' AND x.lignes = 9 AND x.valides = 3, format('lot déposé : %s lignes, %s valides', x.lignes, x.valides);
    lot := x.lot;
    ASSERT (SELECT string_agg(g.numero || ':' || g.statut, ',' ORDER BY g.numero) FROM garde_import_ligne g WHERE g.lot_id = lot)
        = '1:ok,2:ambigue,3:pharmacie,4:ok,5:passee,6:type,7:periode,8:ok,9:format', 'jugement de chaque ligne';
    ASSERT NOT EXISTS (SELECT 1 FROM garde WHERE lot_id IS NOT NULL), 'rien n''est publié au dépôt';
    ASSERT (SELECT officine_id IS NULL FROM garde_import_ligne WHERE lot_id = lot AND numero = 2), 'ligne ambiguë : aucune officine devinée';

    -- Lecture : l'éditeur voit le lot ; les lignes refusées passent d'abord ; le responsable ne voit pas ce lot
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_import_lots(e, 1, 10)) = 1, 'lot visible par l''éditeur';
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_import_lots(r, 1, 10)) = 0, 'un responsable ne voit pas le lot de l''éditeur';
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_import_lignes(r, lot, 1, 20)) = 0, 'ni ses lignes';
    ASSERT (SELECT statut FROM cloud_ecran_garde_import_lignes(e, lot, 1, 20) LIMIT 1) <> 'ok', 'refusées d''abord';

    -- Publication : inconnu, code, puis les lignes valides (la ligne 8 est un doublon de la 1 : refusée à la publication)
    ASSERT (SELECT statut FROM cloud_ecran_garde_import_publier(e, 999999, repeat('c', 64))) = 'inconnu', 'lot inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_garde_import_publier(e, lot, repeat('d', 64))) = 'aucun', 'code exigé';
    ASSERT NOT EXISTS (SELECT 1 FROM garde), 'rien sans code';
    SELECT * INTO x FROM cloud_ecran_garde_import_publier(e, lot, pg_temp.code_action(e));
    ASSERT x.statut = 'ok' AND x.publiees = 2 AND x.ignorees = 7, format('publication : %s publiées, %s ignorées', x.publiees, x.ignorees);
    ASSERT (SELECT count(*) FROM garde WHERE lot_id = lot AND source = 'import') = 2, 'deux gardes inscrites, source import';
    ASSERT (SELECT statut FROM garde_import_lot WHERE id = lot) = 'publie', 'lot publié';
    ASSERT (SELECT statut FROM cloud_ecran_garde_import_publier(e, lot, pg_temp.code_action(e))) = 'decide', 'un lot ne se publie qu''une fois';
    ASSERT (SELECT statut FROM cloud_ecran_garde_import_rejeter(e, lot, 'trop tard', pg_temp.code_action(e))) = 'decide', 'ni ne se rejette après publication';

    -- Responsable : dépôt limité à sa zone (B est hors zone), lot visible par lui seul, puis rejet par l'éditeur
    SELECT * INTO x FROM cloud_ecran_garde_import_deposer(r, 'Conseil de l''Ordre', 'ordre.csv', jsonb_build_array(
        jsonb_build_object('pharmacie', 'Pharmacie Horizon 0651', 'commune', 'Alger Centre', 'zone', 'commune', 'type', 'nuit', 'debut', d1 || 'T21:00', 'fin', d1 || 'T23:00'),
        jsonb_build_object('pharmacie', 'Pharmacie de l''Espoir 0651', 'commune', 'Bab El Oued', 'zone', 'commune', 'type', 'ferie', 'debut', d1 || 'T08:00', 'fin', d1 || 'T18:00')));
    ASSERT x.statut = 'ok' AND x.valides = 1, 'le responsable ne valide que sa zone';
    lot := x.lot;
    ASSERT (SELECT statut FROM garde_import_ligne WHERE lot_id = lot AND numero = 1) = 'hors_zone', 'hors zone du déposant';
    ASSERT (SELECT count(*) FROM cloud_ecran_garde_import_lots(r, 1, 10)) = 1, 'le responsable voit son lot';
    ASSERT (SELECT statut FROM cloud_ecran_garde_import_rejeter(e, lot, 'ab', repeat('c', 64))) = 'motif', 'motif de 3 caractères au moins';
    ASSERT (SELECT statut FROM cloud_ecran_garde_import_rejeter(e, lot, 'Liste périmée', pg_temp.code_action(e))) = 'ok', 'lot rejeté';
    ASSERT (SELECT statut || motif FROM garde_import_lot WHERE id = lot) = 'rejeteListe périmée', 'rejet : statut et motif';
    ASSERT (SELECT count(*) FROM garde WHERE lot_id = lot) = 0, 'un lot rejeté ne publie rien';
    ASSERT (SELECT statut FROM cloud_ecran_garde_import_publier(e, lot, pg_temp.code_action(e))) = 'decide', 'un lot rejeté ne se publie plus';

    -- Lignes rejugées à la publication : une garde inscrite entre le dépôt et la publication n'est pas dupliquée
    SELECT * INTO x FROM cloud_ecran_garde_import_deposer(e, 'DSP d''Alger', 'bis.csv', jsonb_build_array(
        jsonb_build_object('pharmacie', 'Pharmacie Horizon 0651', 'commune', 'Alger Centre', 'zone', 'commune', 'type', 'ferie', 'debut', d1 || 'T08:00', 'fin', d1 || 'T18:00')));
    ASSERT x.valides = 1, 'ligne valide au dépôt';
    lot := x.lot;
    INSERT INTO garde (officine_id, zone_niveau, zone_code, type, debut, fin, source)
    VALUES ('bbbbbbbb-0000-0000-0000-000000000651', 'commune', '556', 'ferie', cloud_garde_horodatage(d1 || 'T08:00'), cloud_garde_horodatage(d1 || 'T18:00'), 'saisie');
    SELECT * INTO x FROM cloud_ecran_garde_import_publier(e, lot, pg_temp.code_action(e));
    ASSERT x.statut = 'ok' AND x.publiees = 0 AND x.ignorees = 1, 'doublon apparu entre-temps : ignoré';
    ASSERT (SELECT statut FROM garde_import_ligne WHERE lot_id = lot AND numero = 1) = 'existe', 'motif noté sur la ligne';

    SELECT count(*) INTO n FROM journal_acces_distant WHERE evenement = 'garde_import';
    ASSERT n >= 8, 'dépôts, publications et rejets au journal des accès';
END $$;

\echo 'Tests 064 : tous réussis (transaction annulée)'
ROLLBACK;
