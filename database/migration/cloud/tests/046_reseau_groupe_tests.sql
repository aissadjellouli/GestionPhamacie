-- =====================================================================
-- Tests du script 046 (réseau d'officines : stock du groupe du titulaire), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/046_reseau_groupe_tests.sql
-- Groupe = officines d'un même compte titulaire actif (une officine d'un autre titulaire n'est jamais vue) ; réciprocité ; quantité
-- exacte par défaut, réserve, oui/non, plafond, limite du jour, exclusion des psychotropes ; journal des consultations (qui a consulté
-- mon stock, mon officine seulement) en ajout seul ; certificat d'une autre officine refusé ; aucun droit direct ni pour PUBLIC.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'reseau_consultation', 'SELECT'), 'journal : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'reseau_cercle', 'SELECT'), 'résumé des cercles : aucun droit direct';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_groupe(text, text, text, int)', 'EXECUTE'), 'recherche pour l''API';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_reseau_groupe(text, text, text, int)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_groupe_officines(uuid)', 'EXECUTE'), 'fonction interne';
END $$;

-- A et B : même titulaire ; C : autre titulaire
INSERT INTO officine (id, libelle) VALUES ('11111111-0000-0000-0000-000000000461', 'Essai 0461 A'),
    ('22222222-0000-0000-0000-000000000461', 'Essai 0461 B'), ('33333333-0000-0000-0000-000000000461', 'Essai 0461 C');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '6', '11111111-0000-0000-0000-000000000461', 'principal', '4611', now() + interval '1 year'),
       (repeat('b', 63) || '6', '22222222-0000-0000-0000-000000000461', 'principal', '4612', now() + interval '1 year'),
       (repeat('c', 63) || '6', '33333333-0000-0000-0000-000000000461', 'principal', '4613', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.a461', 'Titulaire A 0461', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 'a461@exemple.invalid', 'tests 046');
    PERFORM cloud_compte_distant_creer('titulaire.c461', 'Titulaire C 0461', 'titulaire', '$2a$12$' || repeat('c', 53), NULL, 'c461@exemple.invalid', 'tests 046');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par)
SELECT c.id, o.id, 'tests 046' FROM compte_distant c, (VALUES ('11111111-0000-0000-0000-000000000461'::uuid), ('22222222-0000-0000-0000-000000000461'::uuid)) o(id)
WHERE c.identifiant = 'titulaire.a461';
INSERT INTO compte_officine (compte_id, officine_id, accorde_par)
SELECT c.id, '33333333-0000-0000-0000-000000000461', 'tests 046' FROM compte_distant c WHERE c.identifiant = 'titulaire.c461';

-- Miroirs de chaque officine (officine posée : RLS forcée) : adhésions, identité, stock
CREATE TEMP TABLE essai_officines (id uuid, nom text) ON COMMIT DROP;
INSERT INTO essai_officines VALUES ('11111111-0000-0000-0000-000000000461', 'Pharmacie A'), ('22222222-0000-0000-0000-000000000461', 'Pharmacie B'),
    ('33333333-0000-0000-0000-000000000461', 'Pharmacie C');
DO $$
DECLARE o record;
BEGIN
    FOR o IN SELECT * FROM essai_officines LOOP
        PERFORM set_config('app.officine_id', o.id::text, true);
        INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, telephone, wilaya_code, commune)
        VALUES (o.id, 1, 1, 1, o.nom, '021000000', '16', 'Alger-Centre');
        INSERT INTO reseau_adhesion (officine_id, cercle, sync_epoque, sync_numero, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
        VALUES (o.id, 'groupe', 1, 2, true, 'quantite', false, false, NULL, 0, NULL);
        INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement, actif, bloque_vente, liste_psychotrope, stock_minimum)
        VALUES (o.id, 1, 1, 3, 'X46', true, false, NULL, 3), (o.id, 2, 1, 4, 'PSY46', true, false, 'II', NULL);
        INSERT INTO lot (officine_id, id, sync_epoque, sync_numero, produit_id, quantite_disponible, bloque, date_peremption)
        VALUES (o.id, 1, 1, 5, 1, 10, false, current_date + 100), (o.id, 2, 1, 6, 2, 4, false, current_date + 100);
    END LOOP;
    PERFORM set_config('app.officine_id', '11111111-0000-0000-0000-000000000461', true);
END $$;

-- Groupe confirmé par chaque officine depuis son poste (script 060) ; sans confirmation, aucune officine n'est dans le groupe d'une autre
DO $$ BEGIN
    IF to_regclass('public.reseau_groupe_confirmation') IS NOT NULL THEN
        ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', 'X46', NULL, 2) g WHERE g.statut = 'ok'), 'sans confirmation : aucun groupe';
        EXECUTE 'INSERT INTO reseau_groupe_confirmation (officine_id) SELECT id FROM essai_officines';
    END IF;
END $$;
DO $$
DECLARE r record; n int; refuse boolean := false;
BEGIN
    -- A voit B (même titulaire), jamais C ; quantité exacte, réserve 0 réglée : 10 boîtes ; psychotrope compris par défaut
    SELECT count(*) INTO n FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', 'X46', NULL, 2);
    ASSERT n = 1, 'une seule autre officine du groupe : B';
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', 'X46', NULL, 2);
    ASSERT r.statut = 'ok' AND r.nom = 'Pharmacie B' AND r.resultat = 'quantite' AND r.quantite = 10 AND r.peremption_proche = current_date + 100,
        'groupe sans restriction : quantité exacte';
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', 'PSY46', NULL, 1);
    ASSERT r.resultat = 'quantite' AND r.quantite = 4, 'psychotrope partagé par défaut dans le groupe';
    -- Certificat d'une autre officine : refusé
    BEGIN PERFORM cloud_poste_reseau_groupe(repeat('b', 63) || '6', 'X46', NULL, 1); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'certificat d''une autre officine que celle posée refusé';
    -- Produit sans clé, quantité invalide
    ASSERT (SELECT statut FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', NULL, '  ', 1)) = 'produit_sans_cle', 'produit sans clé';
    ASSERT (SELECT statut FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', 'X46', NULL, 0)) = 'quantite_invalide', 'quantité 0 refusée';
END $$;

-- B ajoute des restrictions : réponse oui/non, réserve = stock minimum, plafond 5, 5 recherches par jour, psychotropes exclus
DO $$ BEGIN
    PERFORM set_config('app.officine_id', '22222222-0000-0000-0000-000000000461', true);
    UPDATE reseau_adhesion SET niveau = 'oui_non', reserve_boites = NULL, plafond_boites = 5, recherches_jour = 5, exclure_psychotropes = true, sync_numero = 10
    WHERE officine_id = '22222222-0000-0000-0000-000000000461';
    PERFORM set_config('app.officine_id', '11111111-0000-0000-0000-000000000461', true);
END $$;
DO $$
DECLARE r record;
BEGIN
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', 'X46', NULL, 5);
    ASSERT r.resultat = 'disponible' AND r.quantite IS NULL, 'oui/non : 10 - 3 (stock minimum) = 7 boîtes utilisables pour 5 demandées, quantité jamais montrée';
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', 'X46', NULL, 6);
    ASSERT r.resultat = 'plafond', 'au-dessus du plafond de 5 : refus';
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', 'PSY46', NULL, 1);
    ASSERT r.resultat = 'exclu', 'psychotrope exclu par B';
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', 'X46', NULL, 5);
    ASSERT r.resultat IN ('disponible', 'indisponible'), '5e recherche du jour comptée (les 3 du début aussi)';
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', 'X46', NULL, 1);
    ASSERT r.resultat = 'limite', '6e recherche : limite de 5 par jour atteinte';
END $$;

-- Script 076 : A désactive le partage du groupe, reste membre du groupe : elle cherche toujours (réciprocité plus exigée)
DO $$ BEGIN
    UPDATE reseau_adhesion SET actif = false, sync_numero = 20 WHERE officine_id = '11111111-0000-0000-0000-000000000461';
    ASSERT (SELECT statut FROM cloud_poste_reseau_groupe(repeat('a', 63) || '6', 'X46', NULL, 1) LIMIT 1) <> 'non_adherent', 'membre du groupe sans partage : recherche permise (076)';
END $$;

-- Qui a consulté mon stock : B voit les consultations de A (nommée), jamais celles d'une autre officine ; journal en ajout seul
DO $$
DECLARE n int; refuse boolean := false;
BEGIN
    PERFORM set_config('app.officine_id', '22222222-0000-0000-0000-000000000461', true);
    SELECT count(*) INTO n FROM cloud_poste_reseau_consultations(repeat('b', 63) || '6', 1, 50) c WHERE c.officine = 'Pharmacie A';
    ASSERT n = 9, 'B voit les 9 consultations de son stock par A (refus compris ; 076 : la recherche sans partage compte)';
    PERFORM set_config('app.officine_id', '33333333-0000-0000-0000-000000000461', true);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_reseau_consultations(repeat('c', 63) || '6', 1, 50)), 'C : aucune consultation';
    BEGIN DELETE FROM reseau_consultation; EXCEPTION WHEN raise_exception THEN refuse := true; END;
    ASSERT refuse, 'journal en ajout seul';
END $$;

\echo 'Tests 046 : tous réussis (transaction annulée)'
ROLLBACK;
