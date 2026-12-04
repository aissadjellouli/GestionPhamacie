-- =====================================================================
-- Tests du script 058 (réseaux d'officines : corrections des revues, groupe, entraide, référentiels, pages), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/058_reseau_corrections_groupe_entraide_tests.sql
-- Éditeur : titulaire refusé ; groupe : jour d'Algérie (I3), « exclu » selon la catégorie du produit même non détenu (F2) ; pages bornées
-- (I4) ; départ : dissolution et conclusion des demandes (I5), membre d'une officine résiliée hors de l'unanimité ; proposition de
-- référentiels : aucune partie au-delà de 60 000 octets, retraits comptés, rien de perdu (I6) ; droits.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_entraide_quitter(text, uuid, uuid, text)', 'EXECUTE'), 'départ pour les écrans';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_consultations(text, int, int)', 'EXECUTE'), 'consultations pour l''API';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_entraide_membres_actifs(uuid)', 'EXECUTE'), 'fonction interne';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_nomrefuse_liste(text, text, text, int, int)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT pg_get_functiondef('cloud_ecran_editeur(text)'::regprocedure) LIKE '%IS DISTINCT FROM%', 'éditeur : rôle absent refusé';
    ASSERT pg_get_functiondef('cloud_ecran_titulaire_entraide_quitter(text, uuid, uuid, text)'::regprocedure) LIKE '%cloud_entraide_dissoudre_si_seul%',
        'le départ passe par la dissolution commune';
END $$;

-- A, B, D : actives ; C : résiliée ; E : demandeuse. Un titulaire (A à E), un éditeur.
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000581', 'Essai 0581 A'), ('bbbbbbbb-0000-0000-0000-000000000581', 'Essai 0581 B'),
    ('cccccccc-0000-0000-0000-000000000581', 'Essai 0581 C'), ('dddddddd-0000-0000-0000-000000000581', 'Essai 0581 D'),
    ('eeeeeeee-0000-0000-0000-000000000581', 'Essai 0581 E');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '8', 'aaaaaaaa-0000-0000-0000-000000000581', 'principal', '5811', now() + interval '1 year'),
       (repeat('b', 63) || '8', 'bbbbbbbb-0000-0000-0000-000000000581', 'principal', '5812', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t581', 'Titulaire 0581', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't581@exemple.invalid', 'tests 058');
    PERFORM cloud_compte_distant_creer('editeur.e581', 'Éditeur 0581', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e581@exemple.invalid', 'tests 058');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, o.id, 'tests 058', ARRAY['consulter', 'journal_acces', 'ordres', 'reseaux'] FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t581' AND o.libelle LIKE 'Essai 0581 %';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('58', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.t581';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('5e', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'editeur.e581';
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c WHERE o.libelle LIKE 'Essai 0581 %' AND c.identifiant = 'titulaire.t581';

CREATE FUNCTION pg_temp.code(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;

-- ---- Éditeur : un compte titulaire n'ouvre pas l'écran de l'éditeur ----
DO $$
DECLARE refuse boolean := false;
BEGIN
    BEGIN PERFORM cloud_ecran_editeur(repeat('58', 32)); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'titulaire refusé sur l''écran de l''éditeur';
    ASSERT (SELECT session_id FROM cloud_ecran_editeur(repeat('5e', 32))) IS NOT NULL, 'éditeur accepté';
END $$;

-- ---- Groupe : miroirs de A et B (officine posée : RLS forcée), groupe confirmé par chacune ----
CREATE TEMP TABLE essai_off (id uuid, nom text) ON COMMIT DROP;
INSERT INTO essai_off VALUES ('aaaaaaaa-0000-0000-0000-000000000581', 'Pharmacie A'), ('bbbbbbbb-0000-0000-0000-000000000581', 'Pharmacie B');
DO $$
DECLARE o record;
BEGIN
    FOR o IN SELECT * FROM essai_off LOOP
        PERFORM set_config('app.officine_id', o.id::text, true);
        INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, telephone, wilaya_code, commune)
        VALUES (o.id, 1, 1, 1, o.nom, '021000000', '16', 'Alger-Centre');
        INSERT INTO reseau_adhesion (officine_id, cercle, sync_epoque, sync_numero, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
        VALUES (o.id, 'groupe', 1, 2, true, 'oui_non', false, false, NULL, 0, NULL);
    END LOOP;
    -- B détient X58 (10 boîtes), jamais PSY58 ; le catalogue de A connaît PSY58 (psychotrope)
    PERFORM set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000000581', true);
    INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement, actif, bloque_vente, liste_psychotrope)
    VALUES ('bbbbbbbb-0000-0000-0000-000000000581', 1, 1, 3, 'X58', true, false, NULL);
    INSERT INTO lot (officine_id, id, sync_epoque, sync_numero, produit_id, quantite_disponible, bloque, date_peremption)
    VALUES ('bbbbbbbb-0000-0000-0000-000000000581', 1, 1, 4, 1, 10, false, current_date + 100);
    PERFORM set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000581', true);
    INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement, actif, bloque_vente, liste_psychotrope)
    VALUES ('aaaaaaaa-0000-0000-0000-000000000581', 1, 1, 3, 'X58', true, false, NULL), ('aaaaaaaa-0000-0000-0000-000000000581', 2, 1, 4, 'PSY58', true, false, 'II');
END $$;
INSERT INTO reseau_groupe_confirmation (officine_id) SELECT id FROM essai_off;

-- I3 : la limite d'une recherche par jour compte depuis minuit d'Algérie (une consultation d'avant minuit ne compte pas)
DO $$
DECLARE v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers'; r record;
BEGIN
    PERFORM set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000000581', true);
    UPDATE reseau_adhesion SET recherches_jour = 1, plafond_boites = 5, exclure_psychotropes = true, sync_numero = 10 WHERE officine_id = 'bbbbbbbb-0000-0000-0000-000000000581';
    PERFORM set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000581', true);
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, le)
    VALUES ('aaaaaaaa-0000-0000-0000-000000000581', 'bbbbbbbb-0000-0000-0000-000000000581', 'groupe', 'N:X58', 1, 'disponible', v_debut - interval '1 minute');
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '8', 'X58', NULL, 2);
    ASSERT r.resultat = 'disponible', 'la consultation d''avant minuit (Algérie) ne compte pas : ' || coalesce(r.resultat, 'NULL');
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '8', 'X58', NULL, 2);
    ASSERT r.resultat = 'limite', 'la recherche du jour compte : limite d''une par jour atteinte';
    -- F2 : PSY58 n'est détenu par personne chez B, mais B exclut les psychotropes : « exclu » (catégorie du catalogue de A)
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '8', 'PSY58', NULL, 1);
    ASSERT r.resultat = 'exclu', 'psychotrope exclu même non détenu par l''officine consultée : ' || coalesce(r.resultat, 'NULL');
    -- Un produit ordinaire non détenu reste « indisponible » (jamais « exclu »)
    PERFORM set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000000581', true);
    UPDATE reseau_adhesion SET recherches_jour = NULL, sync_numero = 11 WHERE officine_id = 'bbbbbbbb-0000-0000-0000-000000000581';
    PERFORM set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000581', true);
    SELECT * INTO r FROM cloud_poste_reseau_groupe(repeat('a', 63) || '8', 'AUTRE58', NULL, 1);
    ASSERT r.resultat = 'indisponible', 'produit ordinaire non détenu : indisponible';
END $$;

-- ---- I4 sécurité : numéro de page énorme sans dépassement d'entier ----
DO $$
DECLARE n bigint;
BEGIN
    PERFORM set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000581', true);
    SELECT count(*) INTO n FROM cloud_poste_reseau_consultations(repeat('a', 63) || '8', 2147483647, 100);
    ASSERT n = 0, 'consultations : page énorme acceptée';
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_entraide_liste(repeat('58', 32), 'aaaaaaaa-0000-0000-0000-000000000581', NULL, 2147483647, 100);
    SELECT count(*) INTO n FROM cloud_ecran_nomrefuse_liste(repeat('5e', 32), NULL, NULL, 2147483647, 100);
    SELECT count(*) INTO n FROM cloud_ecran_reference_versions(repeat('5e', 32), 2147483647, 100);
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_entraide_liste(repeat('58', 32), 'aaaaaaaa-0000-0000-0000-000000000581', NULL, -5, 100);
END $$;

-- ---- I5 : départ, dissolution, conclusion des demandes ; officine résiliée hors de l'unanimité ----
UPDATE officine SET resiliee_le = now() WHERE id = 'cccccccc-0000-0000-0000-000000000581';
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT x.id::uuid, x.nom, x.cle, 'public', 'aaaaaaaa-0000-0000-0000-000000000581', c.id
FROM compte_distant c, (VALUES ('11111111-0000-0000-0000-000000000581', 'Essai R1 581', 'essair1581'), ('22222222-0000-0000-0000-000000000581', 'Essai R2 581', 'essair2581'),
     ('33333333-0000-0000-0000-000000000581', 'Essai R3 581', 'essair3581'), ('44444444-0000-0000-0000-000000000581', 'Essai R4 581', 'essair4581')) x(id, nom, cle)
WHERE c.identifiant = 'titulaire.t581';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT m.r::uuid, o.id, c.id FROM compte_distant c, officine o,
    (VALUES ('11111111-0000-0000-0000-000000000581', 'A'), ('11111111-0000-0000-0000-000000000581', 'B'),
            ('22222222-0000-0000-0000-000000000581', 'A'), ('22222222-0000-0000-0000-000000000581', 'B'), ('22222222-0000-0000-0000-000000000581', 'C'),
            ('33333333-0000-0000-0000-000000000581', 'A'), ('33333333-0000-0000-0000-000000000581', 'B'), ('33333333-0000-0000-0000-000000000581', 'C'),
            ('44444444-0000-0000-0000-000000000581', 'A'), ('44444444-0000-0000-0000-000000000581', 'B'), ('44444444-0000-0000-0000-000000000581', 'D')) m(r, l)
WHERE c.identifiant = 'titulaire.t581' AND o.libelle = 'Essai 0581 ' || m.l;
-- Demandes d'entrée de E dans R1 (ouverte), R3 et R4
INSERT INTO reseau_entraide_demande (reseau_id, officine_id, compte_id, origine, expire_le)
SELECT r::uuid, 'eeeeeeee-0000-0000-0000-000000000581', c.id, 'liste', now() + interval '7 days'
FROM compte_distant c, (VALUES ('11111111-0000-0000-0000-000000000581'), ('33333333-0000-0000-0000-000000000581'), ('44444444-0000-0000-0000-000000000581')) x(r)
WHERE c.identifiant = 'titulaire.t581';
-- Vote d'expulsion ouvert contre A dans R4
INSERT INTO reseau_vote (entraide_id, objet, vise_officine, raison_categorie, raison_texte, origine, echeance)
VALUES ('44444444-0000-0000-0000-000000000581', 'expulsion', 'aaaaaaaa-0000-0000-0000-000000000581', 'autre', 'essai', 'paliers', now() + interval '1 day');

DO $$
DECLARE j text := repeat('58', 32); a uuid := 'aaaaaaaa-0000-0000-0000-000000000581'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000581';
        d uuid := 'dddddddd-0000-0000-0000-000000000581'; e uuid := 'eeeeeeee-0000-0000-0000-000000000581'; x record; dem bigint;
BEGIN
    ASSERT cloud_entraide_membres_actifs('22222222-0000-0000-0000-000000000581') = 2, 'membres actifs : l''officine résiliée ne compte pas';
    -- R1 (A, B) : A part, le réseau disparaît (E6) et sa demande est annulée
    SELECT * INTO x FROM cloud_ecran_titulaire_entraide_quitter(j, a, '11111111-0000-0000-0000-000000000581', pg_temp.code(j));
    ASSERT x.statut = 'ok' AND x.dissous, 'R1 dissous au départ de A';
    ASSERT (SELECT dissous_le FROM reseau_entraide WHERE id = '11111111-0000-0000-0000-000000000581') IS NOT NULL, 'R1 marqué dissous';
    ASSERT (SELECT statut FROM reseau_entraide_demande WHERE reseau_id = '11111111-0000-0000-0000-000000000581') = 'annulee', 'demande de R1 annulée';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_entraide_membre WHERE reseau_id = '11111111-0000-0000-0000-000000000581'), 'plus aucun membre dans R1';
    -- R2 (A, B, C résiliée) : après le départ de A, il ne reste que B d'actif : dissous
    SELECT * INTO x FROM cloud_ecran_titulaire_entraide_quitter(j, a, '22222222-0000-0000-0000-000000000581', pg_temp.code(j));
    ASSERT x.statut = 'ok' AND x.dissous, 'R2 dissous : un seul membre actif';
    -- R3 (A, B, C résiliée) : A et B suffisent à l'unanimité pour accepter E
    SELECT id INTO dem FROM reseau_entraide_demande WHERE reseau_id = '33333333-0000-0000-0000-000000000581';
    SELECT * INTO x FROM cloud_ecran_titulaire_entraide_repondre(j, a, dem, true, pg_temp.code(j));
    ASSERT x.statut = 'ok' AND x.etat = 'ouverte', 'B doit encore répondre';
    SELECT * INTO x FROM cloud_ecran_titulaire_entraide_repondre(j, b, dem, true, pg_temp.code(j));
    ASSERT x.statut = 'ok' AND x.etat = 'acceptee', 'l''officine résiliée n''est pas attendue : demande acceptée';
    ASSERT EXISTS (SELECT 1 FROM reseau_entraide_membre WHERE reseau_id = '33333333-0000-0000-0000-000000000581' AND officine_id = e), 'E membre de R3';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_entraide_demandes(j, a) y WHERE y.sens = 'recue' OR y.sens = 'envoyee') >= 0, 'liste des demandes lisible';
    -- R4 (A, B, D) : B et D ont accepté, A part : la demande de E est conclue sans A ; le vote visant A est annulé
    SELECT id INTO dem FROM reseau_entraide_demande WHERE reseau_id = '44444444-0000-0000-0000-000000000581';
    PERFORM cloud_ecran_titulaire_entraide_repondre(j, b, dem, true, pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_entraide_repondre(j, d, dem, true, pg_temp.code(j));
    ASSERT (SELECT statut FROM reseau_entraide_demande WHERE id = dem) = 'ouverte', 'A n''a pas répondu : demande ouverte';
    SELECT * INTO x FROM cloud_ecran_titulaire_entraide_quitter(j, a, '44444444-0000-0000-0000-000000000581', pg_temp.code(j));
    ASSERT x.statut = 'ok' AND NOT x.dissous, 'R4 reste (B, D)';
    ASSERT (SELECT statut FROM reseau_entraide_demande WHERE id = dem) = 'acceptee', 'départ de A : demande conclue sans lui';
    ASSERT EXISTS (SELECT 1 FROM reseau_entraide_membre WHERE reseau_id = '44444444-0000-0000-0000-000000000581' AND officine_id = e), 'E membre de R4';
    ASSERT (SELECT statut FROM reseau_vote WHERE entraide_id = '44444444-0000-0000-0000-000000000581') = 'annule', 'vote visant le membre parti annulé';
END $$;

-- ---- I6 : proposition de référentiels très volumineuse : parties de 60 000 octets au plus, retraits comptés, rien de perdu ----
INSERT INTO referentiel_reception (officine_id, referentiel, colonnes, comparable, version, lignes)
VALUES ('eeeeeeee-0000-0000-0000-000000000581', 'commune',
        ARRAY['id', 'wilaya_code', 'daira_id', 'nom', 'nom_ar', 'daira_a_confirmer', 'source'], true, 1, 0);
INSERT INTO referentiel_ecart (officine_id, referentiel, cle, nature, utilisee)
SELECT 'eeeeeeee-0000-0000-0000-000000000581', 'commune', c.id::text, 'ajout', false FROM ref_commune c;
INSERT INTO referentiel_ecart (officine_id, referentiel, cle, nature, utilisee)
SELECT 'eeeeeeee-0000-0000-0000-000000000581', 'commune', 'ZZ' || lpad(i::text, 8, '0'), 'en_trop', false FROM generate_series(1, 6000) i;
DO $$
DECLARE j text := repeat('58', 32); x record; n_lignes bigint; n_retraits bigint; n_parties bigint; v_max int; n_seuls bigint;
BEGIN
    SELECT * INTO x FROM cloud_ecran_titulaire_proposer_referentiel(j, 'eeeeeeee-0000-0000-0000-000000000581', pg_temp.code(j));
    ASSERT x.statut = 'ok' AND x.ordres >= 6, 'proposition faite en plusieurs ordres : ' || x.statut || ' ' || x.ordres;
    PERFORM set_config('app.officine_id', 'eeeeeeee-0000-0000-0000-000000000581', true);
    SELECT count(*), max(octet_length(o.donnees::text)),
           coalesce(sum(jsonb_array_length(o.donnees -> 'tables' -> 'commune')), 0),
           coalesce(sum(jsonb_array_length(o.donnees -> 'retraits' -> 'commune')), 0),
           count(*) FILTER (WHERE o.donnees -> 'tables' = '{}'::jsonb)
    INTO n_parties, v_max, n_lignes, n_retraits, n_seuls
    FROM ordre_central o WHERE o.officine_id = 'eeeeeeee-0000-0000-0000-000000000581' AND o.type = 'referentiel';
    ASSERT n_parties = x.ordres, 'un ordre par partie';
    ASSERT v_max <= 60000, 'aucun ordre au-delà de 60 000 octets : ' || v_max;
    ASSERT n_lignes = (SELECT count(*) FROM ref_commune), 'toutes les lignes à ajouter sont envoyées';
    ASSERT n_retraits = 6000, 'tous les retraits sont envoyés : ' || n_retraits;
    ASSERT n_seuls >= 1, 'les retraits ont leurs propres parties';
    ASSERT (SELECT count(DISTINCT (o.donnees ->> 'partie')::int) FROM ordre_central o WHERE o.officine_id = 'eeeeeeee-0000-0000-0000-000000000581' AND o.type = 'referentiel') = n_parties,
        'parties numérotées sans doublon';
    ASSERT (SELECT min((o.donnees ->> 'parties')::int) = max((o.donnees ->> 'parties')::int) AND max((o.donnees ->> 'parties')::int) = n_parties
            FROM ordre_central o WHERE o.officine_id = 'eeeeeeee-0000-0000-0000-000000000581' AND o.type = 'referentiel'), 'total des parties annoncé';
END $$;

\echo 'Tests 058 : tous réussis (transaction annulée)'
ROLLBACK;
