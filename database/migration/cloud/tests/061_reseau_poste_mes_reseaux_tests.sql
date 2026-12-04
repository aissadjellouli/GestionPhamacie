-- =====================================================================
-- Tests du script 061 (« Mes réseaux » sur le poste), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/061_reseau_poste_mes_reseaux_tests.sql
-- Droits (API des postes seulement), officine déduite du certificat (jamais d'une autre officine), résumé (charte, groupe, totaux),
-- réseaux par défaut avec leur libellé, réseaux d'entraide (public ou privé, membres, demandes et votes en attente), aucun nom de membre.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_mes_reseaux(text)', 'EXECUTE'), 'accordée à l''API des postes';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_reseau_mes_reseaux(text)', 'EXECUTE'), 'fermée aux écrans';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_reseau_mes_reseaux(text)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT (SELECT p.prosecdef FROM pg_proc p WHERE p.proname = 'cloud_poste_reseau_mes_reseaux'), 'SECURITY DEFINER';
    ASSERT (SELECT p.proconfig::text FROM pg_proc p WHERE p.proname = 'cloud_poste_reseau_mes_reseaux') LIKE '%search_path=public, pg_temp%', 'search_path fixé';
END $$;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000611', 'Essai 0611 A'), ('bbbbbbbb-0000-0000-0000-000000000611', 'Essai 0611 B'),
    ('cccccccc-0000-0000-0000-000000000611', 'Essai 0611 C'), ('dddddddd-0000-0000-0000-000000000611', 'Essai 0611 D');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '8', 'aaaaaaaa-0000-0000-0000-000000000611', 'principal', '6111', now() + interval '1 year'),
       (repeat('b', 63) || '8', 'bbbbbbbb-0000-0000-0000-000000000611', 'principal', '6112', now() + interval '1 year'),
       (repeat('d', 63) || '8', 'dddddddd-0000-0000-0000-000000000611', 'principal', '6113', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t611', 'Titulaire 0611', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't611@exemple.invalid', 'tests 061');
END $$;
-- Le titulaire gère A, B et C ; D est seule (aucun autre compte)
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, o.id, 'tests 061', ARRAY['consulter', 'reseaux'] FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t611' AND o.libelle IN ('Essai 0611 A', 'Essai 0611 B', 'Essai 0611 C');
INSERT INTO reseau_officine (officine_id, nom, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000611', 'Pharmacie A', '16', 'Alger-Centre'), ('bbbbbbbb-0000-0000-0000-000000000611', 'Pharmacie B', '16', 'Alger-Centre'),
       ('dddddddd-0000-0000-0000-000000000611', 'Pharmacie D', '16', 'Alger-Centre');

-- Réseaux d'entraide : E1 public (A, B, C, D), E2 privé (A, B) ; E3 privé sans A ; demande d'entrée de D dans E1 ; vote de visibilité dans E1
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT x.id, x.intitule, x.cle, x.visib, 'aaaaaaaa-0000-0000-0000-000000000611', c.id
FROM compte_distant c, (VALUES ('11111111-0000-0000-0000-000000000611'::uuid, 'Entraide 0611 ouvert', 'entraide0611ouvert', 'public'),
                               ('22222222-0000-0000-0000-000000000611'::uuid, 'Entraide 0611 prive', 'entraide0611prive', 'prive'),
                               ('33333333-0000-0000-0000-000000000611'::uuid, 'Entraide 0611 autre', 'entraide0611autre', 'prive')) x(id, intitule, cle, visib)
WHERE c.identifiant = 'titulaire.t611';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT m.r, m.o, c.id FROM compte_distant c, (VALUES
    ('11111111-0000-0000-0000-000000000611'::uuid, 'aaaaaaaa-0000-0000-0000-000000000611'::uuid), ('11111111-0000-0000-0000-000000000611', 'bbbbbbbb-0000-0000-0000-000000000611'),
    ('11111111-0000-0000-0000-000000000611', 'cccccccc-0000-0000-0000-000000000611'), ('11111111-0000-0000-0000-000000000611', 'dddddddd-0000-0000-0000-000000000611'),
    ('22222222-0000-0000-0000-000000000611', 'aaaaaaaa-0000-0000-0000-000000000611'), ('22222222-0000-0000-0000-000000000611', 'bbbbbbbb-0000-0000-0000-000000000611'),
    ('33333333-0000-0000-0000-000000000611', 'bbbbbbbb-0000-0000-0000-000000000611'), ('33333333-0000-0000-0000-000000000611', 'cccccccc-0000-0000-0000-000000000611')) m(r, o)
WHERE c.identifiant = 'titulaire.t611';

DO $$
DECLARE a uuid := 'aaaaaaaa-0000-0000-0000-000000000611'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000611'; d uuid := 'dddddddd-0000-0000-0000-000000000611';
        ca text := repeat('a', 63) || '8'; cb text := repeat('b', 63) || '8'; cd text := repeat('d', 63) || '8';
        t uuid; v integer; r record; n integer; refuse boolean := false;
BEGIN
    SELECT id INTO t FROM compte_distant WHERE identifiant = 'titulaire.t611';
    SELECT max(version) INTO v FROM reseau_charte;

    -- Certificat : sans contexte d'officine, ou celui d'une autre officine : refusé
    PERFORM set_config('app.officine_id', '', true);
    BEGIN PERFORM * FROM cloud_poste_reseau_mes_reseaux(ca); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'sans officine posée : refusé';
    refuse := false;
    PERFORM set_config('app.officine_id', b::text, true);
    BEGIN PERFORM * FROM cloud_poste_reseau_mes_reseaux(ca); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'le certificat de A avec l''officine B posée : refusé (l''officine vient du certificat)';

    -- A : rien de rejoint côté défaut, charte non signée, groupe non confirmé, rien en attente
    PERFORM set_config('app.officine_id', a::text, true);
    SELECT * INTO r FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'resume';
    ASSERT r.charte_version = v AND r.charte_signee_version IS NULL, 'charte non signée, version courante donnée';
    ASSERT NOT r.groupe_confirme AND r.autres_officines = 2 AND r.autres_confirmees = 0, 'groupe : non confirmé, deux autres officines du titulaire';
    ASSERT r.demandes = 0 AND r.votes = 0, 'aucune demande ni vote en attente';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'defaut') = 0, 'aucun réseau par défaut rejoint';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'resume') = 1, 'une seule ligne de résumé';
END $$;

INSERT INTO reseau_entraide_demande (reseau_id, officine_id, compte_id, origine, expire_le)
SELECT '11111111-0000-0000-0000-000000000611', 'dddddddd-0000-0000-0000-000000000611', id, 'liste', now() + interval '7 days'
FROM compte_distant WHERE identifiant = 'titulaire.t611';
INSERT INTO reseau_vote (entraide_id, objet, valeur, origine, demande_officine, demande_compte, echeance)
SELECT '11111111-0000-0000-0000-000000000611', 'visibilite', 'prive', 'membre', 'bbbbbbbb-0000-0000-0000-000000000611', id, now() + interval '72 hours'
FROM compte_distant WHERE identifiant = 'titulaire.t611';
INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
SELECT 'aaaaaaaa-0000-0000-0000-000000000611', x.niveau, x.code, (SELECT max(version) FROM reseau_charte), c.id
FROM compte_distant c, (VALUES ('national', 'dz'), ('wilaya', '16')) x(niveau, code) WHERE c.identifiant = 'titulaire.t611';
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT 'aaaaaaaa-0000-0000-0000-000000000611', (SELECT max(version) FROM reseau_charte), id, true FROM compte_distant WHERE identifiant = 'titulaire.t611';
INSERT INTO reseau_groupe_confirmation (officine_id) VALUES ('aaaaaaaa-0000-0000-0000-000000000611'), ('bbbbbbbb-0000-0000-0000-000000000611');

DO $$
DECLARE a uuid := 'aaaaaaaa-0000-0000-0000-000000000611'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000611'; d uuid := 'dddddddd-0000-0000-0000-000000000611';
        ca text := repeat('a', 63) || '8'; cb text := repeat('b', 63) || '8'; cd text := repeat('d', 63) || '8';
        v integer; r record; vote bigint; texte text;
BEGIN
    SELECT max(version) INTO v FROM reseau_charte;
    PERFORM set_config('app.officine_id', a::text, true);

    -- Résumé de A : charte signée, groupe confirmé par A et par B (C n'a pas confirmé), 1 demande, 1 vote
    SELECT * INTO r FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'resume';
    ASSERT r.charte_signee_version = v AND r.charte_version = v, 'charte signée, avec sa version';
    ASSERT r.groupe_confirme AND r.autres_officines = 2 AND r.autres_confirmees = 1, 'groupe : confirmé, une autre officine sur deux a confirmé';
    ASSERT r.demandes = 1 AND r.votes = 1, 'totaux : une demande, un vote en attente';

    -- Réseaux par défaut rejoints, avec leur libellé
    ASSERT (SELECT string_agg(x.niveau, ',' ORDER BY x.niveau) FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'defaut') = 'national,wilaya', 'national et wilaya rejoints';
    ASSERT (SELECT x.libelle FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'defaut' AND x.niveau = 'national') = 'Réseau national', 'libellé national';
    ASSERT (SELECT x.libelle FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'defaut' AND x.niveau = 'wilaya') LIKE 'Wilaya 16 · %', 'libellé de la wilaya';

    -- Réseaux d'entraide : E1 (public, 4 membres) et E2 (privé, 2 membres) ; jamais E3 (A n'en est pas membre)
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'entraide') = 2, 'deux réseaux d''entraide, pas celui dont A n''est pas membre';
    SELECT * INTO r FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'entraide' AND x.libelle = 'Entraide 0611 ouvert';
    ASSERT r.visibilite = 'public' AND r.membres = 4 AND r.demandes = 1 AND r.votes = 1, 'E1 : public, 4 membres, une demande, un vote';
    SELECT * INTO r FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'entraide' AND x.libelle = 'Entraide 0611 prive';
    ASSERT r.visibilite = 'prive' AND r.membres = 2 AND r.demandes = 0 AND r.votes = 0, 'E2 : privé, 2 membres, rien en attente';

    -- A a voté : plus de vote en attente
    SELECT id INTO vote FROM reseau_vote WHERE entraide_id = '11111111-0000-0000-0000-000000000611';
    INSERT INTO reseau_vote_votant (vote_id, officine_id) VALUES (vote, a);
    ASSERT (SELECT x.votes FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'resume') = 0, 'après son vote : aucun vote en attente';
    -- A a répondu à la demande d'entrée : plus de demande en attente
    INSERT INTO reseau_entraide_reponse (demande_id, officine_id, compte_id, accepte)
    SELECT dm.id, a, c.id, true FROM reseau_entraide_demande dm, compte_distant c WHERE dm.reseau_id = '11111111-0000-0000-0000-000000000611' AND c.identifiant = 'titulaire.t611';
    ASSERT (SELECT x.demandes FROM cloud_poste_reseau_mes_reseaux(ca) x WHERE x.genre = 'resume') = 0, 'après sa réponse : aucune demande en attente';

    -- B : n'a ni voté ni répondu (les compteurs de A n'influencent pas B) ; 3 réseaux, dont E3 privé
    PERFORM set_config('app.officine_id', b::text, true);
    SELECT * INTO r FROM cloud_poste_reseau_mes_reseaux(cb) x WHERE x.genre = 'resume';
    ASSERT r.demandes = 1 AND r.votes = 1, 'B : une demande et un vote en attente';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_mes_reseaux(cb) x WHERE x.genre = 'entraide') = 3, 'B : trois réseaux d''entraide';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_mes_reseaux(cb) x WHERE x.genre = 'defaut') = 0, 'B : aucun réseau par défaut (adhésion propre à chaque officine)';

    -- D est seule (aucun autre compte), non membre des réseaux par défaut : seul E1, aucun défaut
    PERFORM set_config('app.officine_id', d::text, true);
    SELECT * INTO r FROM cloud_poste_reseau_mes_reseaux(cd) x WHERE x.genre = 'resume';
    ASSERT r.autres_officines = 0 AND NOT r.groupe_confirme AND r.charte_signee_version IS NULL, 'D : seule, rien confirmé, charte non signée';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_mes_reseaux(cd) x WHERE x.genre = 'entraide') = 1, 'D : un seul réseau d''entraide';
    ASSERT (SELECT x.votes FROM cloud_poste_reseau_mes_reseaux(cd) x WHERE x.genre = 'entraide') = 1, 'D peut voter : un vote en attente';

    -- Aucun nom de membre ni de la table des membres dans le résultat : colonnes et valeurs
    SELECT string_agg(coalesce(x.libelle, '') || coalesce(x.visibilite, ''), ' | ') INTO texte FROM cloud_poste_reseau_mes_reseaux(cd) x;
    ASSERT texte NOT LIKE '%Pharmacie%' AND texte NOT LIKE '%Essai 0611%', 'aucun nom d''officine membre dans la réponse : ' || texte;

    -- Réseau dissous : n'apparaît plus
    UPDATE reseau_entraide SET dissous_le = now() WHERE id = '11111111-0000-0000-0000-000000000611';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_mes_reseaux(cd) x WHERE x.genre = 'entraide') = 0, 'réseau dissous : retiré de la liste';
    PERFORM set_config('app.officine_id', '', true);
END $$;

\echo 'Tests 061 : tous réussis (transaction annulée)'
ROLLBACK;
