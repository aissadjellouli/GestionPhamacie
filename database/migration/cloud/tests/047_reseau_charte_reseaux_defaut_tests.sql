-- =====================================================================
-- Tests du script 047 (réseau d'officines RS3a : charte et réseaux par défaut), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/047_reseau_charte_reseaux_defaut_tests.sql
-- Référentiel de référence complet ; écrans réservés au titulaire rattaché avec le droit « ordres » ; réseaux proposés selon la
-- localisation (wilaya obligatoire, commune du référentiel pour la daïra et la commune) ; charte signée avant toute adhésion (version
-- courante, case cochée, code de confirmation, contrôles avant le code) ; adhésion et départ niveau par niveau ; adhésions retirées
-- quand la localisation change ; signatures en ajout seul ; aucun droit direct ni pour PUBLIC.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT (SELECT count(*) FROM ref_commune) = 1541 AND (SELECT count(*) FROM ref_daira) = 548 AND (SELECT count(*) FROM ref_wilaya) = 69
       AND (SELECT count(*) FROM ref_region) = 5, 'référentiel de référence : 1 541 communes, 548 daïras, 69 wilayas, 5 régions';
    ASSERT NOT EXISTS (SELECT 1 FROM ref_wilaya WHERE region_code IS NULL), 'chaque wilaya rattachée à une région';
    ASSERT (SELECT count(*) FROM reseau_charte) >= 1, 'charte version 1 livrée';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_defaut_adhesion', 'SELECT'), 'adhésions : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_signature', 'INSERT'), 'signatures : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'ref_commune', 'SELECT'), 'référentiel : aucun droit direct';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_adherer_reseau(text, uuid, text, text)', 'EXECUTE'), 'adhésion pour les écrans';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_titulaire_adherer_reseau(text, uuid, text, text)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_reseau_defaut_proposes(uuid)', 'EXECUTE'), 'fonction interne';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_titulaire_reseaux(text, uuid)', 'EXECUTE'), 'pas pour l''API des postes';
END $$;

-- A et B : officines du titulaire T ; A à Kouba (wilaya 16), B avec la wilaya seulement
INSERT INTO officine (id, libelle) VALUES ('11111111-0000-0000-0000-000000000471', 'Essai 0471 A'), ('22222222-0000-0000-0000-000000000471', 'Essai 0471 B');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t471', 'Titulaire T 0471', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't471@exemple.invalid', 'tests 047');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par)
SELECT c.id, o.id, 'tests 047' FROM compte_distant c, (VALUES ('11111111-0000-0000-0000-000000000471'::uuid), ('22222222-0000-0000-0000-000000000471'::uuid)) o(id)
WHERE c.identifiant = 'titulaire.t471';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('47', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.t471';
DO $$
DECLARE v_kouba int := (SELECT id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba');
BEGIN
    ASSERT v_kouba IS NOT NULL, 'Kouba dans le référentiel';
    PERFORM set_config('app.officine_id', '11111111-0000-0000-0000-000000000471', true);
    INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, wilaya_code, commune, commune_id)
    VALUES ('11111111-0000-0000-0000-000000000471', 1, 1, 1, 'Pharmacie A', '16', 'Kouba', v_kouba);
    PERFORM set_config('app.officine_id', '22222222-0000-0000-0000-000000000471', true);
    INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, wilaya_code) VALUES ('22222222-0000-0000-0000-000000000471', 1, 1, 1, 'Pharmacie B', '31');
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- Code de confirmation d'action valable (empreinte connue) pour la session du titulaire
CREATE FUNCTION pg_temp.code_action() RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = repeat('47', 32);
    SELECT repeat('c', 64);
$$;

DO $$
DECLARE j text := repeat('47', 32); a uuid := '11111111-0000-0000-0000-000000000471'; b uuid := '22222222-0000-0000-0000-000000000471';
        n int; r record; v int := (SELECT max(version) FROM reseau_charte);
BEGIN
    -- Sans le droit des réseaux (« reseaux » depuis le script 055, « ordres » avant) : rien n'est lu, toute décision refusée
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_reseaux(j, a)), 'droit des réseaux exigé pour lire';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(j, a, v, true, pg_temp.code_action())) = 'refuse', 'droit des réseaux exigé pour signer';
    UPDATE compte_officine SET droits = array_append(droits, CASE WHEN EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%') THEN 'reseaux' ELSE 'ordres' END) WHERE officine_id IN (a, b);

    -- Réseaux proposés à A (Kouba) : cinq niveaux, aucun motif, aucune adhésion ; charte non signée
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_reseaux(j, a) x WHERE x.indisponible IS NULL AND NOT x.adherent AND x.charte_signee_le IS NULL;
    ASSERT n = 5, 'cinq réseaux proposés à A';
    SELECT * INTO r FROM cloud_ecran_titulaire_reseaux(j, a) x WHERE x.niveau = 'region';
    ASSERT r.code_reseau = 'centre', 'Alger : région Centre';
    SELECT * INTO r FROM cloud_ecran_titulaire_reseaux(j, a) x WHERE x.niveau = 'daira';
    ASSERT r.libelle = 'Daïra de Hussein Dey', 'Kouba : daïra de Hussein Dey';
    -- B : wilaya seulement, daïra et commune indisponibles
    ASSERT (SELECT string_agg(x.niveau || '=' || coalesce(x.indisponible, '-'), ',' ORDER BY x.rang) FROM cloud_ecran_titulaire_reseaux(j, b) x)
         = 'national=-,region=-,wilaya=-,daira=commune,commune=commune', 'B : commune manquante pour la daïra et la commune';

    -- Adhésion avant la signature : refusée sans consommer le code
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(j, a, 'national', pg_temp.code_action())) = 'charte', 'charte d''abord';
    -- Signature : version périmée, case non cochée, sans code, puis bonne signature, puis déjà signée
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(j, a, v + 1, true, repeat('c', 64))) = 'version', 'version courante seulement';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(j, a, v, false, repeat('c', 64))) = 'non_cochee', 'case à cocher';
    -- Script 057 : la charte se lit d'abord, partie par partie (temps minimaux, total et par partie, ramenés à 0 ici ; le script 057 a ses propres tests)
    UPDATE reseau_charte_reglage SET lecture_minimale_secondes = 0, lecture_partie_secondes = 0;
    FOR n IN 1..(SELECT count(*) FROM cloud_charte_parties((SELECT texte FROM reseau_charte WHERE version = v))) LOOP
        PERFORM cloud_ecran_titulaire_charte_lire(j, a, v, n);
    END LOOP;
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(j, a, v, true, repeat('d', 64))) = 'faux', 'code faux';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(j, a, v, true, pg_temp.code_action())) = 'ok', 'charte signée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(j, a, v, true, pg_temp.code_action())) = 'deja_signee', 'une seule signature par version';
    ASSERT (SELECT count(*) FROM reseau_signature s WHERE s.officine_id = a) = 1, 'signature enregistrée';

    -- Adhésions niveau par niveau
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(j, a, 'national', pg_temp.code_action())) = 'ok', 'réseau national';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(j, a, 'national', pg_temp.code_action())) = 'deja', 'déjà adhérent';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(j, a, 'wilaya', pg_temp.code_action())) = 'ok', 'wilaya';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(j, a, 'commune', pg_temp.code_action())) = 'ok', 'commune';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(j, a, 'quartier', pg_temp.code_action())) = 'niveau', 'niveau inconnu';
    ASSERT (SELECT string_agg(x.niveau, ',' ORDER BY x.rang) FROM cloud_ecran_titulaire_reseaux(j, a) x WHERE x.adherent) = 'national,wilaya,commune', 'trois adhésions';
    -- B : charte signée, commune manquante → localisation
    FOR n IN 1..(SELECT count(*) FROM cloud_charte_parties((SELECT texte FROM reseau_charte WHERE version = v))) LOOP
        PERFORM cloud_ecran_titulaire_charte_lire(j, b, v, n);
    END LOOP;
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(j, b, v, true, pg_temp.code_action())) = 'ok', 'charte signée pour B';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(j, b, 'commune', pg_temp.code_action())) = 'localisation', 'B : commune manquante';
END $$;

-- A déménage à Oran sans commune : wilaya et commune retirées, national gardé
DO $$ BEGIN
    PERFORM set_config('app.officine_id', '11111111-0000-0000-0000-000000000471', true);
    UPDATE pharmacie SET wilaya_code = '31', commune_id = NULL, commune = NULL, sync_numero = 2 WHERE officine_id = '11111111-0000-0000-0000-000000000471';
    PERFORM set_config('app.officine_id', '', true);
    ASSERT (SELECT string_agg(niveau, ',') FROM reseau_defaut_adhesion WHERE officine_id = '11111111-0000-0000-0000-000000000471') = 'national',
        'adhésions qui ne correspondent plus à la localisation retirées';
    ASSERT (SELECT count(*) FROM journal_securite WHERE officine_id = '11111111-0000-0000-0000-000000000471' AND evenement = 'reseau_defaut_retire') = 2,
        'retraits notés au journal de l''officine';
END $$;

-- Départ, puis départ d'un réseau où l'officine n'est pas ; signatures en ajout seul
DO $$
DECLARE j text := repeat('47', 32); a uuid := '11111111-0000-0000-0000-000000000471'; refuse boolean := false;
BEGIN
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_quitter_reseau(j, a, 'national', pg_temp.code_action())) = 'ok', 'départ du réseau national';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_quitter_reseau(j, a, 'national', pg_temp.code_action())) = 'non_adherent', 'plus adhérent';
    ASSERT (SELECT count(*) FROM journal_acces_distant WHERE officine_id = a AND evenement IN ('reseau_charte', 'reseau_adhesion', 'reseau_depart')) >= 8,
        'décisions et refus au journal des accès';
    BEGIN DELETE FROM reseau_signature; EXCEPTION WHEN raise_exception THEN refuse := true; END;
    ASSERT refuse, 'signatures en ajout seul';
END $$;

\echo 'Tests 047 : tous réussis (transaction annulée)'
ROLLBACK;
