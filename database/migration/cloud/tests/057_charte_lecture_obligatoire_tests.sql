-- =====================================================================
-- Tests du script 057 (lecture obligatoire de la charte avant la signature), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/057_charte_lecture_obligatoire_tests.sql
-- Parties de la charte ; lecture enregistrée (une fois par partie, par compte, officine et version) et notée au journal ; signature
-- refusée sans lecture complète (charte_non_lue) ou trop vite (charte_lecture_trop_rapide), avant le code ; lecture d'un autre compte
-- ou d'une autre officine sans effet ; adhésion (réseau par défaut et entraide) exigeant une signature conforme ; signatures
-- antérieures gardées (ou relecture exigée) ; nouvelle version : lecture remise à zéro ; droits.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_charte_lire(text, uuid, integer, integer)', 'EXECUTE'), 'pour les écrans';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_titulaire_charte_lire(text, uuid, integer, integer)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_titulaire_charte_lire(text, uuid, integer, integer)', 'EXECUTE'), 'pas pour l''API des postes';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_charte_signature_conforme(uuid, integer)', 'EXECUTE'), 'conformité : interne';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_charte_lecture', 'INSERT'), 'lectures : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_charte_reglage', 'UPDATE'), 'réglage : aucun droit direct';
    ASSERT (SELECT lecture_minimale_secondes FROM reseau_charte_reglage) = 120, 'temps minimal : 120 secondes par défaut';
    ASSERT (SELECT lecture_partie_secondes FROM reseau_charte_reglage) = 15, 'temps par partie : 15 secondes par défaut';
END $$;
-- Les blocs suivants testent le temps total ; le temps par partie (15 s) a son propre bloc à la fin
UPDATE reseau_charte_reglage SET lecture_partie_secondes = 0;

-- Parties : un article par partie, le titre et l'introduction avec le préambule ; une version sans article tient en une partie
DO $$
DECLARE v_texte text := (SELECT texte FROM reseau_charte WHERE version = 1);
BEGIN
    ASSERT (SELECT count(*) FROM cloud_charte_parties(v_texte)) = 10, 'charte 1 : préambule + 9 articles = 10 parties';
    ASSERT (SELECT texte FROM cloud_charte_parties(v_texte) WHERE partie = 1) LIKE 'Charte d''entraide%Préambule%', 'partie 1 : titre, introduction, préambule';
    ASSERT (SELECT texte FROM cloud_charte_parties(v_texte) WHERE partie = 2) LIKE '1. Objet%', 'partie 2 : article 1';
    ASSERT (SELECT texte FROM cloud_charte_parties(v_texte) WHERE partie = 10) LIKE '9. Signature%', 'partie 10 : article 9';
    ASSERT (SELECT count(*) FROM cloud_charte_parties(E'Texte sans article\n\nsuite')) = 1, 'sans article : une partie';
    ASSERT (SELECT count(*) FROM cloud_charte_parties(E'Titre\r\n\r\n1. A\r\nx\r\n\r\n2. B\r\ny')) = 2, 'fins de ligne Windows';
    ASSERT (SELECT string_agg(partie::text, ',' ORDER BY partie) FROM cloud_charte_parties(v_texte)) = '1,2,3,4,5,6,7,8,9,10', 'numéros contigus';
END $$;

-- A et B : officines du titulaire T (droit « reseaux ») ; C : officine du titulaire U ; T2 : même officine A, autre compte
INSERT INTO officine (id, libelle) VALUES ('11111111-0000-0000-0000-000000000571', 'Essai 0571 A'), ('22222222-0000-0000-0000-000000000571', 'Essai 0571 B'),
    ('33333333-0000-0000-0000-000000000571', 'Essai 0571 C');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t571', 'Titulaire T 0571', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't571@exemple.invalid', 'tests 057');
    PERFORM cloud_compte_distant_creer('titulaire.u571', 'Titulaire U 0571', 'titulaire', '$2a$12$' || repeat('b', 53), NULL, 'u571@exemple.invalid', 'tests 057');
    PERFORM cloud_compte_distant_creer('titulaire.w571', 'Titulaire W 0571', 'titulaire', '$2a$12$' || repeat('c', 53), NULL, 'w571@exemple.invalid', 'tests 057');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, o.id, 'tests 057', ARRAY['consulter', 'reseaux'] FROM compte_distant c,
    (VALUES ('11111111-0000-0000-0000-000000000571'::uuid), ('22222222-0000-0000-0000-000000000571'::uuid)) o(id) WHERE c.identifiant = 'titulaire.t571';
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, '11111111-0000-0000-0000-000000000571', 'tests 057', ARRAY['consulter', 'reseaux'] FROM compte_distant c WHERE c.identifiant = 'titulaire.w571';
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, '33333333-0000-0000-0000-000000000571', 'tests 057', ARRAY['consulter', 'reseaux'] FROM compte_distant c WHERE c.identifiant = 'titulaire.u571';
-- Sans le droit « reseaux » : U n'a que « consulter » sur A
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, '11111111-0000-0000-0000-000000000571', 'tests 057', ARRAY['consulter'] FROM compte_distant c WHERE c.identifiant = 'titulaire.u571';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT j, c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c
JOIN (VALUES ('titulaire.t571', repeat('57', 32)), ('titulaire.u571', repeat('58', 32)), ('titulaire.w571', repeat('59', 32))) x(i, j) ON x.i = c.identifiant;
DO $$ BEGIN
    PERFORM set_config('app.officine_id', '11111111-0000-0000-0000-000000000571', true);
    INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, wilaya_code) VALUES ('11111111-0000-0000-0000-000000000571', 1, 1, 1, 'Pharmacie A', '16');
    PERFORM set_config('app.officine_id', '22222222-0000-0000-0000-000000000571', true);
    INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, wilaya_code) VALUES ('22222222-0000-0000-0000-000000000571', 1, 1, 1, 'Pharmacie B', '31');
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- Code de confirmation d'action valable pour la session du jeton donné
CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;

-- Affiche toutes les parties de la version courante (comme les pages « Partie suivante »)
CREATE FUNCTION pg_temp.lire_tout(p_jeton text, p_officine uuid) RETURNS integer LANGUAGE plpgsql AS $$
DECLARE v int := (SELECT max(version) FROM reseau_charte); n int := (SELECT count(*) FROM cloud_charte_parties((SELECT texte FROM reseau_charte WHERE version = (SELECT max(version) FROM reseau_charte))));
BEGIN
    FOR i IN 1..n LOOP PERFORM cloud_ecran_titulaire_charte_lire(p_jeton, p_officine, v, i); END LOOP;
    RETURN n;
END $$;

-- ---- Lecture d'une partie ----
DO $$
DECLARE a uuid := '11111111-0000-0000-0000-000000000571'; t text := repeat('57', 32); u text := repeat('58', 32); v int := (SELECT max(version) FROM reseau_charte);
        r record; prem timestamptz;
BEGIN
    -- Droit « reseaux » exigé, version courante exigée
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_charte_lire(u, a, v, 1)), 'sans droit reseaux : rien';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_charte_lire(t, a, v + 1, 1)), 'version non courante : rien';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_charte_lecture), 'aucune lecture enregistrée par ces refus';
    SELECT * INTO r FROM cloud_ecran_titulaire_charte_lire(t, a, v, 1);
    ASSERT r.partie = 1 AND r.parties = 10 AND r.texte LIKE 'Charte d''entraide%' AND r.signee_le IS NULL AND NOT r.lecture_complete, 'première partie';
    ASSERT r.premiere_lecture_le IS NOT NULL AND r.signature_possible_le >= r.premiere_lecture_le + interval '119 seconds', 'heure de signature possible';
    prem := r.premiere_lecture_le;
    -- Partie hors bornes : ramenée dans 1..10
    ASSERT (SELECT partie FROM cloud_ecran_titulaire_charte_lire(t, a, v, 99)) = 10, 'partie trop grande : la dernière';
    ASSERT (SELECT partie FROM cloud_ecran_titulaire_charte_lire(t, a, v, 0)) = 1, 'partie nulle : la première';
    ASSERT (SELECT partie FROM cloud_ecran_titulaire_charte_lire(t, a, v, NULL)) = 1, 'partie absente : la première';
    -- Réaffichage : une seule ligne par partie, première heure gardée
    PERFORM cloud_ecran_titulaire_charte_lire(t, a, v, 1);
    ASSERT (SELECT count(*) FROM reseau_charte_lecture WHERE officine_id = a AND compte_id = (SELECT id FROM compte_distant WHERE identifiant = 'titulaire.t571')) = 2, 'parties 1 et 10 seulement';
    ASSERT (SELECT min(affichee_le) FROM reseau_charte_lecture WHERE officine_id = a) = prem, 'première heure d''affichage gardée';
    -- Journal des accès : lecture notée, refus du droit noté
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'reseau_charte_lecture' AND resultat = 'ok' AND objet = 'charte:v' || v || ':p1:10'), 'lecture notée au journal';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'reseau_charte_lecture' AND resultat = 'refus'), 'refus du droit noté au journal';
    -- Ajout seul
    BEGIN DELETE FROM reseau_charte_lecture; ASSERT false, 'suppression refusée'; EXCEPTION WHEN raise_exception THEN NULL; END;
END $$;

-- ---- Signature : lecture complète et temps minimal ----
DO $$
DECLARE a uuid := '11111111-0000-0000-0000-000000000571'; b uuid := '22222222-0000-0000-0000-000000000571';
        t text := repeat('57', 32); w text := repeat('59', 32); v int := (SELECT max(version) FROM reseau_charte); n int;
BEGIN
    -- Parties 1 et 10 seulement (test précédent) : non lue ; le code n'est pas consommé
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, a, v, true, repeat('d', 64))) = 'charte_non_lue', 'lecture incomplète : charte_non_lue (avant le code)';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_signature WHERE officine_id = a), 'aucune signature';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'reseau_charte' AND resultat = 'refus' AND objet = 'charte:charte_non_lue'), 'refus noté au journal';
    -- Adhésion avant la signature : refusée
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(t, a, 'national', pg_temp.code_action(t))) = 'charte', 'adhésion sans signature';
    -- Toutes les parties, mais trop vite
    n := pg_temp.lire_tout(t, a);
    ASSERT n = 10, 'dix parties';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, a, v, true, pg_temp.code_action(t))) = 'charte_lecture_trop_rapide', 'lecture trop rapide';
    -- Le contrôle du code passe après : un code faux ne change pas le statut de lecture
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, a, v, true, repeat('d', 64))) = 'charte_lecture_trop_rapide', 'lecture avant le code';
    -- Case non cochée et version périmée passent avant la lecture
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, a, v, false, repeat('c', 64))) = 'non_cochee', 'case à cocher';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, a, v + 1, true, repeat('c', 64))) = 'version', 'version courante';
    -- Lecture d'un autre compte (W, même officine) : ne compte pas pour T, et inversement
    PERFORM pg_temp.lire_tout(w, a);
    ASSERT (SELECT count(*) FROM reseau_charte_lecture WHERE officine_id = a) = 20, 'dix parties pour chacun des deux comptes';
    -- Lecture dans A : ne compte pas pour B
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, b, v, true, repeat('c', 64))) = 'charte_non_lue', 'autre officine : non lue';
    -- Temps écoulé (le premier affichage de T date de plus de 2 minutes) : la signature passe
    ALTER TABLE reseau_charte_lecture DISABLE TRIGGER trg_reseau_charte_lecture_ajout_seul;
    UPDATE reseau_charte_lecture SET affichee_le = affichee_le - interval '3 minutes' WHERE officine_id = a AND compte_id = (SELECT id FROM compte_distant WHERE identifiant = 'titulaire.t571');
    ALTER TABLE reseau_charte_lecture ENABLE TRIGGER trg_reseau_charte_lecture_ajout_seul;
    -- W lit toujours trop vite, T non
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(w, a, v, true, pg_temp.code_action(w))) = 'charte_lecture_trop_rapide', 'W : trop vite';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, a, v, true, pg_temp.code_action(t))) = 'ok', 'T : charte signée après lecture';
    ASSERT (SELECT lecture_verifiee FROM reseau_signature WHERE officine_id = a AND version = v), 'signature marquée « lecture vérifiée »';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, a, v, true, pg_temp.code_action(t))) = 'deja_signee', 'une seule signature';
    ASSERT (SELECT signee_le IS NOT NULL FROM cloud_ecran_titulaire_charte_lire(t, a, v, 2)), 'relecture possible après signature';
    ASSERT (SELECT count(*) FROM reseau_charte_lecture WHERE officine_id = a) = 20, 'aucun enregistrement après la signature';
    -- Adhésion (réseau par défaut) après signature conforme
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(t, a, 'national', pg_temp.code_action(t))) = 'ok', 'adhésion après signature conforme';
    ASSERT cloud_entraide_charte_signee(a), 'entraide : charte conforme';
    ASSERT NOT cloud_entraide_charte_signee(b), 'entraide : B non signée';
END $$;

-- ---- Temps minimal réglable ----
DO $$
DECLARE b uuid := '22222222-0000-0000-0000-000000000571'; t text := repeat('57', 32); v int := (SELECT max(version) FROM reseau_charte);
BEGIN
    PERFORM pg_temp.lire_tout(t, b);
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, b, v, true, pg_temp.code_action(t))) = 'charte_lecture_trop_rapide', '120 s par défaut';
    UPDATE reseau_charte_reglage SET lecture_minimale_secondes = 0;
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, b, v, true, pg_temp.code_action(t))) = 'ok', 'temps minimal réglé à 0 : signature possible dès la dernière partie';
    ASSERT cloud_entraide_charte_signee(b), 'B conforme';
    UPDATE reseau_charte_reglage SET lecture_minimale_secondes = 120;
END $$;

-- ---- Signatures déjà en base (sans trace de lecture) : gardées, ou relecture exigée ----
DO $$
DECLARE c uuid := '33333333-0000-0000-0000-000000000571'; v int := (SELECT max(version) FROM reseau_charte); u text := repeat('58', 32);
BEGIN
    -- Signature antérieure au script (date avant l'entrée en vigueur), sans lecture vérifiée
    INSERT INTO reseau_signature (officine_id, version, compte_id, signe_le)
    SELECT c, v, id, (SELECT exige_depuis FROM reseau_charte_reglage) - interval '1 day' FROM compte_distant WHERE identifiant = 'titulaire.u571';
    ASSERT NOT (SELECT lecture_verifiee FROM reseau_signature WHERE officine_id = c), 'signature antérieure sans trace de lecture';
    ASSERT cloud_charte_signature_conforme(c, v), 'signature antérieure gardée par défaut';
    ASSERT cloud_entraide_charte_signee(c), 'entraide : signature antérieure gardée';
    UPDATE reseau_charte_reglage SET relecture_anterieures = true;
    ASSERT NOT cloud_charte_signature_conforme(c, v), 'relecture exigée : signature antérieure non conforme';
    ASSERT NOT cloud_entraide_charte_signee(c), 'entraide : relecture exigée';
    UPDATE reseau_charte_reglage SET relecture_anterieures = false;
    -- Signature postérieure sans lecture vérifiée (insertion directe) : non conforme
    ASSERT NOT cloud_charte_signature_conforme('11111111-0000-0000-0000-000000000571', v + 1), 'aucune signature pour une autre version';
END $$;

-- ---- Nouvelle version : lecture remise à zéro ----
INSERT INTO reseau_charte (version, texte)
SELECT max(version) + 1, 'Charte de test, version suivante' || E'\n\n' || 'Préambule' || E'\n' || repeat('Texte du préambule. ', 5) || E'\n\n' || '1. Article' || E'\n' || repeat('Texte de l''article. ', 5)
FROM reseau_charte;
DO $$
DECLARE a uuid := '11111111-0000-0000-0000-000000000571'; t text := repeat('57', 32); v int := (SELECT max(version) FROM reseau_charte);
BEGIN
    ASSERT v >= 2, 'nouvelle version (2, ou 3 après le script 078)';
    ASSERT NOT cloud_entraide_charte_signee(a), 'version 2 non signée : entraide refusée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(t, a, 'wilaya', pg_temp.code_action(t))) = 'charte', 'adhésion refusée : version 2 non signée';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_charte_lire(t, a, 1, 1)), 'l''ancienne version ne se lit plus comme courante';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, a, v, true, repeat('c', 64))) = 'charte_non_lue', 'lecture de la version 2 à refaire';
    ASSERT (SELECT parties FROM cloud_ecran_titulaire_charte_lire(t, a, v, 1)) = 2, 'version 2 : deux parties';
    PERFORM pg_temp.lire_tout(t, a);
    ASSERT (SELECT count(*) FROM reseau_charte_lecture WHERE officine_id = a AND version = v - 1) = 20, 'lectures de la version précédente gardées';
    ASSERT (SELECT count(*) FROM reseau_charte_lecture WHERE officine_id = a AND version = v) = 2, 'lectures de la nouvelle version : deux parties pour T';
END $$;

-- ---- Temps par partie (15 s) : la partie suivante n'est rendue qu'après 15 s sur la précédente ; 15 s aussi sur la dernière ----
UPDATE reseau_charte_reglage SET lecture_partie_secondes = 15, lecture_minimale_secondes = 0;
INSERT INTO officine (id, libelle) VALUES ('44444444-0000-0000-0000-000000000571', 'Essai 0571 D');
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, '44444444-0000-0000-0000-000000000571', 'tests 057', ARRAY['consulter', 'reseaux'] FROM compte_distant c WHERE c.identifiant = 'titulaire.t571';
CREATE FUNCTION pg_temp.vieillir(p_officine uuid) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    ALTER TABLE reseau_charte_lecture DISABLE TRIGGER trg_reseau_charte_lecture_ajout_seul;
    UPDATE reseau_charte_lecture SET affichee_le = affichee_le - interval '20 seconds' WHERE officine_id = p_officine;
    ALTER TABLE reseau_charte_lecture ENABLE TRIGGER trg_reseau_charte_lecture_ajout_seul;
END $$;
DO $$
DECLARE t text := repeat('57', 32); d uuid := '44444444-0000-0000-0000-000000000571'; v int := (SELECT max(version) FROM reseau_charte);
        n int; k int; r record;
BEGIN
    SELECT * INTO r FROM cloud_ecran_titulaire_charte_lire(t, d, v, 1);
    n := r.parties;
    ASSERT n >= 2, 'au moins deux parties pour ce test';
    ASSERT r.partie = 1, 'première partie';
    ASSERT (SELECT partie FROM cloud_ecran_titulaire_charte_lire(t, d, v, 2)) = 1, 'partie 2 trop tôt : la partie 1 est rendue de nouveau';
    ASSERT (SELECT count(*) FROM reseau_charte_lecture WHERE officine_id = d) = 1, 'partie 2 non enregistrée';
    PERFORM pg_temp.vieillir(d);
    ASSERT (SELECT partie FROM cloud_ecran_titulaire_charte_lire(t, d, v, n)) = 2, 'pas de saut : la suivante de la dernière lue';
    FOR k IN 3..n LOOP
        PERFORM pg_temp.vieillir(d);
        ASSERT (SELECT partie FROM cloud_ecran_titulaire_charte_lire(t, d, v, k)) = k, format('partie %s après 15 s', k);
    END LOOP;
    ASSERT (SELECT count(*) FROM reseau_charte_lecture WHERE officine_id = d) = n, 'toutes les parties enregistrées';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, d, v, true, pg_temp.code_action(t))) = 'charte_lecture_trop_rapide',
        'dernière partie lue depuis moins de 15 s : signature refusée';
    SELECT * INTO r FROM cloud_ecran_titulaire_charte_lire(t, d, v, n);
    ASSERT r.lecture_complete AND r.signature_possible_le >= (SELECT affichee_le FROM reseau_charte_lecture WHERE officine_id = d AND partie = n) + interval '15 seconds',
        'heure de signature possible : 15 s après la dernière partie';
    PERFORM pg_temp.vieillir(d);
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(t, d, v, true, pg_temp.code_action(t))) = 'ok', 'signature après 15 s sur la dernière partie';
END $$;

\echo 'Tests 057 : tous réussis (transaction annulée)'
ROLLBACK;
