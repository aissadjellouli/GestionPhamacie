-- =====================================================================
-- Tests du script 093 (Tracodex Qarib : fonctions du relais vers le service patient et des postes) et de son retour, en transaction ANNULÉE, sur une base où les
-- scripts centraux jusqu'au 093 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/093_patient_relais_postes_complements_tests.sql
-- Dossier retrouvé par référence et pseudonyme ; vue du relais (états chez_choix_n, motif, réservations avec rang et lignes nommées, manquants, proposition avec origine,
-- jamais le code) ; annuaire des officines (commune, wilaya code ET nom) ; compte supprimé (dossiers annulés, photos effacées, dossiers effacés ou prénom neutralisé,
-- messages accusés) ; recours externe idempotent et sa référence ; lecture du QR d'activation (formes, service fermé, limite de 30 par 10 minutes, rien de gardé) ;
-- compléments avec leurs lignes ; proposition (manquants, échéance) ; droits ; retour arrière puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE SEQUENCE t093_n;
CREATE SEQUENCE t093_ref;
CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.moi(p_off uuid) RETURNS void LANGUAGE sql AS $$ SELECT set_config('app.officine_id', coalesce(p_off::text, ''), true) $$;
CREATE FUNCTION pg_temp.off(p_n text) RETURNS uuid LANGUAGE sql IMMUTABLE AS $$ SELECT ('b0000000-0000-0000-0000-00000000930' || p_n)::uuid $$;
CREATE FUNCTION pg_temp.cert(p_n text) RETURNS text LANGUAGE sql IMMUTABLE AS $$ SELECT repeat(p_n, 63) || '3' $$;
CREATE FUNCTION pg_temp.adh(p_off uuid, p_commune int, p_wilaya text, p_nom text, p_actif boolean DEFAULT true, p_silencieuse boolean DEFAULT false) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO patient_reglage (officine_id, id, sync_epoque, sync_numero, active, delai_retrait_minutes, reserve_boites, accord, charte_version, charte_empreinte, accord_le, modifie_le)
    VALUES (p_off, 1, 1, nextval('t093_n'), p_actif, 1440, 0, p_actif, 1, repeat('a', 64), now(), now());
    INSERT INTO patient_cle (officine_id, cle_id, sync_epoque, sync_numero, cle_publique, version, cree_le)
    VALUES (p_off, substr(replace(p_off::text, '-', ''), 1, 16), 1, nextval('t093_n'), repeat('A', 87), 1, now());
    INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES (p_off, 1, 5, CASE WHEN p_silencieuse THEN now() - interval '40 days' ELSE now() END);
    PERFORM set_config('app.officine_id', '', true);
    INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse)
    SELECT p_off, p_nom, '021000000', p_wilaya, c.nom, c.id, '5 rue d''essai' FROM ref_commune c WHERE c.id = p_commune;
END $$;
CREATE FUNCTION pg_temp.produit(p_off uuid, p_id bigint, p_num text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement) VALUES (p_off, p_id, 1, nextval('t093_n'), p_num);
    PERFORM set_config('app.officine_id', '', true);
END $$;
CREATE FUNCTION pg_temp.stock(p_off uuid, p_cle text, p_q int) RETURNS void LANGUAGE sql AS $$
    INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible) VALUES (p_off, p_cle, p_q, 2, false, false)
$$;
-- Nouveau dossier chez A (+ éventuellement d'autres choix), jugé conforme, lignes désignées : 1 disponible (produit 200), 2 manquant (201 : N:T0931), 3 manquant (202 : N:T0932)
CREATE FUNCTION pg_temp.dossier(p_ps text, p_offs uuid[] DEFAULT NULL, p_lignes jsonb DEFAULT NULL) RETURNS uuid LANGUAGE plpgsql AS $$
DECLARE d uuid; v_offs uuid[] := coalesce(p_offs, ARRAY[pg_temp.off('1')]); s text; x record;
BEGIN
    PERFORM pg_temp.moi(NULL);
    SELECT dossier_id INTO d FROM cloud_patient_ordonnance_recevoir('ref' || nextval('t093_ref'), p_ps, 'Fatima', 'fr', v_offs,
        ARRAY(SELECT substr(replace(y::text, '-', ''), 1, 16) FROM unnest(v_offs) y), ARRAY(SELECT decode(repeat('ab', 220), 'hex') FROM unnest(v_offs)), 1, NULL);
    ASSERT d IS NOT NULL, 'dossier reçu';
    PERFORM pg_temp.moi(pg_temp.off('1'));
    SELECT statut INTO s FROM cloud_poste_patient_juger(pg_temp.cert('a'), d, 'conforme', NULL, 7, false, NULL);
    ASSERT s = 'ok', 'conforme';
    SELECT statut INTO s FROM cloud_poste_patient_designer_lignes(pg_temp.cert('a'), d, coalesce(p_lignes, '[{"libelle":"Médicament A","quantite":2,"produit_id":200,"disponible":true,"prix":100},
        {"libelle":"Médicament B","quantite":1,"produit_id":201,"disponible":false},{"libelle":"Médicament C","quantite":1,"produit_id":202,"disponible":false}]'::jsonb), 7);
    ASSERT s = 'ok', 'lignes désignées';
    PERFORM pg_temp.moi(NULL);
    RETURN d;
END $$;
CREATE FUNCTION pg_temp.minuteurs(p_action text) RETURNS integer LANGUAGE sql AS $$ SELECT nombre FROM cloud_patient_minuteurs() WHERE action = p_action $$;
CREATE FUNCTION pg_temp.echu(p_dossier uuid) RETURNS void LANGUAGE sql AS $$
    UPDATE patient_dossier SET echeance = now() - interval '1 minute' WHERE id = p_dossier;
    UPDATE patient_complement SET echeance = now() - interval '1 minute' WHERE dossier_id = p_dossier AND etat IN ('attente_patient', 'en_confirmation');
$$;
CREATE FUNCTION pg_temp.etat(p_dossier uuid) RETURNS text LANGUAGE sql AS $$ SELECT etat FROM patient_dossier WHERE id = p_dossier $$;
CREATE FUNCTION pg_temp.courant(p_dossier uuid) RETURNS uuid LANGUAGE sql AS $$ SELECT officine_id FROM patient_complement WHERE dossier_id = p_dossier AND etat IN ('attente_patient', 'en_confirmation') ORDER BY id DESC LIMIT 1 $$;
-- Réponse de l'officine du complément (cert : lettre de l'officine)
CREATE FUNCTION pg_temp.repondre(p_n text, p_complement bigint, p_confirme boolean, p_motif text, p_lignes jsonb) RETURNS text LANGUAGE plpgsql AS $$ DECLARE r text; BEGIN
    PERFORM pg_temp.moi(pg_temp.off(p_n));
    SELECT statut INTO r FROM cloud_poste_patient_complement_repondre(pg_temp.cert(CASE p_n WHEN '1' THEN 'a' WHEN '2' THEN 'b' WHEN '3' THEN 'c' WHEN '4' THEN 'd' WHEN '5' THEN 'e' WHEN '6' THEN 'f' ELSE '7' END),
                                                                      p_complement, p_confirme, p_motif, p_lignes, 9);
    PERFORM pg_temp.moi(NULL);
    RETURN r;
END $$;
CREATE FUNCTION pg_temp.compl(p_dossier uuid) RETURNS bigint LANGUAGE sql AS $$ SELECT id FROM patient_complement WHERE dossier_id = p_dossier AND etat IN ('attente_patient', 'en_confirmation') ORDER BY id DESC LIMIT 1 $$;

-- ---- Fixtures ----
-- 1 A pharmacien 1 (Bab El Oued, wilaya 16) ; 2 B choix 2 (Birkhadem, daïra 176) ; 3 C choix 3 (Oran : hors wilaya) ; 4 D même commune que A ; 5 E autre daïra (Baraki) ;
-- 6 F Oran (hors wilaya, hors choix) ; 7 G non adhérente ; 8 H adhérente mais silencieuse ; 9 R réseau de A (réseau par défaut national, mêmes code) ; 10 non utilisée
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e931', 'Éditeur 0931', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e931@exemple.invalid', 'tests 093');
    PERFORM cloud_compte_distant_creer('titulaire.t931', 'Titulaire 0931', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't931@exemple.invalid', 'tests 093');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT x.jeton, c.id, 'ouverte', now() + interval '2 hours' FROM (VALUES ('editeur.e931', repeat('9f', 32))) x(identifiant, jeton) JOIN compte_distant c ON c.identifiant = x.identifiant;
INSERT INTO officine (id, libelle) SELECT pg_temp.off(n), 'Essai 0931 ' || n FROM unnest(ARRAY['1', '2', '3', '4', '5', '6', '7', '8', '9']) n;
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
SELECT pg_temp.cert(x.l), pg_temp.off(x.n), 'principal', '93' || x.n, now() + interval '1 year' FROM (VALUES ('1', 'a'), ('2', 'b'), ('3', 'c'), ('4', 'd'), ('5', 'e'), ('6', 'f'), ('7', '7')) x(n, l);
DO $$ BEGIN
    PERFORM pg_temp.adh(pg_temp.off('1'), 557, '16', 'Pharmacie 0931 A');
    PERFORM pg_temp.adh(pg_temp.off('2'), 565, '16', 'Pharmacie 0931 B');
    PERFORM pg_temp.adh(pg_temp.off('3'), 1110, '31', 'Pharmacie 0931 C');
    PERFORM pg_temp.adh(pg_temp.off('4'), 557, '16', 'Pharmacie 0931 D');
    PERFORM pg_temp.adh(pg_temp.off('5'), 561, '16', 'Pharmacie 0931 E');
    PERFORM pg_temp.adh(pg_temp.off('6'), 1113, '31', 'Pharmacie 0931 F');
    PERFORM pg_temp.adh(pg_temp.off('7'), 561, '16', 'Pharmacie 0931 G', false);
    PERFORM pg_temp.adh(pg_temp.off('8'), 561, '16', 'Pharmacie 0931 H', true, true);
    PERFORM pg_temp.adh(pg_temp.off('9'), 561, '16', 'Pharmacie 0931 R');
    -- Produits de A : 200 (a du stock), 201 (N:T0931), 202 (N:T0932), 203 (N:T0934), 204 (N:T0935) ; produits de D (301, 302), de B (401)
    PERFORM pg_temp.produit(pg_temp.off('1'), 200, 'T0930'); PERFORM pg_temp.produit(pg_temp.off('1'), 201, 'T0931'); PERFORM pg_temp.produit(pg_temp.off('1'), 202, 'T0932');
    PERFORM pg_temp.produit(pg_temp.off('1'), 203, 'T0934'); PERFORM pg_temp.produit(pg_temp.off('1'), 204, 'T0935');
    PERFORM pg_temp.produit(pg_temp.off('4'), 301, 'T0931'); PERFORM pg_temp.produit(pg_temp.off('4'), 302, 'T0932');
    PERFORM pg_temp.produit(pg_temp.off('2'), 401, 'T0931'); PERFORM pg_temp.produit(pg_temp.off('3'), 501, 'T0932'); PERFORM pg_temp.produit(pg_temp.off('6'), 601, 'T0934');
    PERFORM pg_temp.produit(pg_temp.off('7'), 701, 'T0935'); PERFORM pg_temp.produit(pg_temp.off('9'), 901, 'T0932');
    -- Stocks (réserve Qarib 0 partout) : T0931 chez B 5, D 5, E 5, F 5, G 9, H 9 ; T0932 chez C 5, D 5, F 5, R 5 ; T0934 chez F 5 seulement ; T0935 chez G seulement (non adhérente)
    PERFORM pg_temp.stock(pg_temp.off('2'), 'N:T0931', 5); PERFORM pg_temp.stock(pg_temp.off('4'), 'N:T0931', 5); PERFORM pg_temp.stock(pg_temp.off('5'), 'N:T0931', 5);
    PERFORM pg_temp.stock(pg_temp.off('6'), 'N:T0931', 5); PERFORM pg_temp.stock(pg_temp.off('7'), 'N:T0931', 9); PERFORM pg_temp.stock(pg_temp.off('8'), 'N:T0931', 9);
    PERFORM pg_temp.stock(pg_temp.off('3'), 'N:T0932', 5); PERFORM pg_temp.stock(pg_temp.off('4'), 'N:T0932', 5); PERFORM pg_temp.stock(pg_temp.off('6'), 'N:T0932', 5);
    PERFORM pg_temp.stock(pg_temp.off('9'), 'N:T0932', 5); PERFORM pg_temp.stock(pg_temp.off('6'), 'N:T0934', 5); PERFORM pg_temp.stock(pg_temp.off('7'), 'N:T0935', 9);
END $$;
-- R partage un réseau avec A : même réseau par défaut national
INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
SELECT pg_temp.off(n), 'national', 'dz', (SELECT max(version) FROM reseau_charte), (SELECT id FROM compte_distant WHERE identifiant = 'titulaire.t931') FROM unnest(ARRAY['1', '9']) n;

-- Service ouvert : charte, 5 cases, interrupteur
DO $$ DECLARE e text := repeat('9f', 32); s text; BEGIN
    s := pg_temp.code_action(e);
    ASSERT (SELECT version FROM cloud_ecran_patient_charte_publier(e, repeat('a', 30), repeat('b', 30), repeat('c', 30), true, s)) = 1, 'charte';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, s)) = 'ok', 'service ouvert';
END $$;


-- ---- Dossier par référence et vue du relais ----
DO $$
DECLARE d uuid; v jsonb; ca text := pg_temp.cert('a'); k bigint; ref text; s text;
BEGIN
    d := pg_temp.dossier('psVue0931', ARRAY[pg_temp.off('1'), pg_temp.off('2'), pg_temp.off('3')]);
    SELECT ref_externe INTO ref FROM patient_dossier WHERE id = d;
    ASSERT cloud_patient_dossier_par_ref('psVue0931', ref) = d, 'dossier retrouvé par sa référence et son pseudonyme';
    ASSERT cloud_patient_dossier_par_ref('psAutre0931', ref) IS NULL AND cloud_patient_dossier_par_ref('psVue0931', 'inconnue') IS NULL, 'autre pseudonyme ou référence inconnue : rien';
    ASSERT cloud_patient_relais_vue(gen_random_uuid()) IS NULL, 'dossier inconnu : pas de vue';

    -- Jugé conforme, lignes désignées, proposition en cours : A a la ligne 1 (code 1), B et C sont à compléter
    v := cloud_patient_relais_vue(d);
    ASSERT v ->> 'ref' = ref AND v ->> 'etat' = 'complement_en_proposition' AND (v ->> 'choixCourant')::int = 1 AND v -> 'motif' = 'null'::jsonb, 'vue : état, choix courant, pas de motif';
    ASSERT jsonb_array_length(v -> 'reservations') = 1 AND (v -> 'reservations' -> 0 ->> 'officineId')::uuid = pg_temp.off('1') AND (v -> 'reservations' -> 0 ->> 'rang')::int = 1
           AND (v -> 'reservations' -> 0 -> 'lignes' -> 0 ->> 'nom') = 'Médicament A' AND (v -> 'reservations' -> 0 -> 'lignes' -> 0 ->> 'quantite')::int = 2
           AND (v -> 'reservations' -> 0 -> 'lignes' -> 0 ->> 'prix')::numeric = 100 AND (v -> 'reservations' -> 0 ->> 'limiteLe') IS NOT NULL, 'vue : réservation 1 (rang 1, officine, lignes nommées, prix, limite)';
    ASSERT v ->> 'etat' <> 'chez_choix' AND jsonb_array_length(v -> 'manquants') = 0 AND v -> 'proposition' = 'null'::jsonb, 'vue : aucun manquant déclaré à voir, pas de proposition';
    ASSERT v::text !~* 'code"|code_hmac|enveloppe|telephone|pseudonyme|psVue', 'vue : jamais le code, la photo, le téléphone ni le pseudonyme';

    -- Proposition d'une officine hors choix (réseau) : le patient doit répondre ; origine « pharmacien »
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT statut FROM cloud_poste_patient_proposer(ca, d, pg_temp.off('9'), 7)) = 'ok', 'proposer le réseau';
    PERFORM pg_temp.moi(NULL);
    v := cloud_patient_relais_vue(d);
    ASSERT v ->> 'etat' = 'complement_en_attente_patient' AND (v -> 'proposition' ->> 'officineId')::uuid = pg_temp.off('9') AND v -> 'proposition' ->> 'origine' = 'pharmacien'
           AND (v -> 'proposition' ->> 'horsWilaya')::boolean = false AND (v -> 'proposition' ->> 'expireLe') IS NOT NULL, 'vue : proposition en attente du patient (origine pharmacien)';

    -- Choix du patient : confirmation directe, pas de proposition à montrer ; chez_choix_n quand le dossier est chez le choix n
    d := pg_temp.dossier('psVue0932', ARRAY[pg_temp.off('1'), pg_temp.off('2')]);
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT statut FROM cloud_poste_patient_proposer(ca, d, pg_temp.off('2'), 7)) = 'ok', 'proposer le choix 2';
    PERFORM pg_temp.moi(NULL);
    v := cloud_patient_relais_vue(d);
    ASSERT v ->> 'etat' = 'complement_en_confirmation' AND v -> 'proposition' = 'null'::jsonb, 'vue : complément en confirmation';
    SELECT dossier_id INTO d FROM cloud_patient_ordonnance_recevoir('refvue' || nextval('t093_ref'), 'psVue0933', 'Karim', 'fr', ARRAY[pg_temp.off('1'), pg_temp.off('2')],
        ARRAY[substr(replace(pg_temp.off('1')::text, '-', ''), 1, 16), substr(replace(pg_temp.off('2')::text, '-', ''), 1, 16)], ARRAY[decode(repeat('ab', 220), 'hex'), decode(repeat('ab', 220), 'hex')], 1, NULL);
    v := cloud_patient_relais_vue(d);
    ASSERT v ->> 'etat' = 'chez_choix_1' AND (v ->> 'choixCourant')::int = 1 AND jsonb_array_length(v -> 'reservations') = 0, 'vue : chez_choix_1';
    PERFORM pg_temp.moi(pg_temp.off('1'));
    s := (SELECT statut FROM cloud_poste_patient_juger(ca, d, 'non_conforme', 'illisible', 7, false, NULL));
    PERFORM pg_temp.moi(NULL);
    v := cloud_patient_relais_vue(d);
    ASSERT s = 'ok' AND v ->> 'etat' = 'refuse_illisible' AND v ->> 'motif' = 'illisible', 'vue : refus illisible avec son motif';
    SELECT dossier_id INTO d FROM cloud_patient_ordonnance_recevoir('refvue' || nextval('t093_ref'), 'psVue0934', 'Karim', 'fr', ARRAY[pg_temp.off('1')],
        ARRAY[substr(replace(pg_temp.off('1')::text, '-', ''), 1, 16)], ARRAY[decode(repeat('ab', 220), 'hex')], 1, NULL);
    PERFORM pg_temp.moi(pg_temp.off('1'));
    s := (SELECT statut FROM cloud_poste_patient_juger(ca, d, 'non_conforme', 'expiree', 7, false, NULL));
    PERFORM pg_temp.moi(NULL);
    v := cloud_patient_relais_vue(d);
    ASSERT s = 'ok' AND v ->> 'etat' = 'refuse_motif' AND v ->> 'motif' = 'expiree', 'vue : refus « expirée »';

    -- Lignes à voir au comptoir : mention dans les manquants
    d := pg_temp.dossier('psVue0935', ARRAY[pg_temp.off('1')],
        '[{"libelle":"Médicament A","quantite":2,"produit_id":200,"disponible":true,"prix":100},{"libelle":"Sans clé commune","quantite":3,"produit_id":null,"disponible":false}]'::jsonb);
    v := cloud_patient_relais_vue(d);
    ASSERT (v -> 'manquants' -> 0 ->> 'nom') = 'Sans clé commune' AND (v -> 'manquants' -> 0 ->> 'quantite')::int = 3 AND (v -> 'manquants' -> 0 ->> 'statut') = 'a_voir_comptoir',
           'vue : ligne sans clé commune = à voir au comptoir';
END $$;

-- ---- Annuaire des officines adhérentes (commune, wilaya code ET nom) ----
DO $$
DECLARE x record;
BEGIN
    SELECT * INTO x FROM cloud_patient_annuaire_officines() WHERE officine_id = pg_temp.off('1');
    ASSERT x.commune_id = 557 AND x.wilaya_code = '16' AND x.wilaya_nom = 'Alger' AND x.cle_publique = repeat('A', 87) AND x.adresse = '5 rue d''essai' AND x.nom = 'Pharmacie 0931 A'
           AND x.commune_nom IS NOT NULL, 'annuaire : commune, wilaya (code et nom), clé publique, adresse';
    SELECT * INTO x FROM cloud_patient_annuaire_officines() WHERE officine_id = pg_temp.off('3');
    ASSERT x.wilaya_code = '31' AND x.wilaya_nom = 'Oran', 'annuaire : wilaya 31 · Oran';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_patient_annuaire_officines() WHERE officine_id IN (pg_temp.off('7'), pg_temp.off('8'))), 'annuaire : ni la non adhérente ni la silencieuse';
    UPDATE reseau_officine SET adresse = NULL WHERE officine_id = pg_temp.off('5');
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_patient_annuaire_officines() WHERE officine_id = pg_temp.off('5')), 'annuaire : une officine sans adresse n''est pas proposée';
    UPDATE reseau_officine SET adresse = '5 rue d''essai' WHERE officine_id = pg_temp.off('5');
    ASSERT EXISTS (SELECT 1 FROM cloud_patient_annuaire_officines() WHERE officine_id = pg_temp.off('5')), 'annuaire : de nouveau proposée';
END $$;

-- ---- Compte supprimé : dossiers annulés et effacés, photos effacées, messages accusés ----
DO $$
DECLARE d1 uuid; d2 uuid; ca text := pg_temp.cert('a'); n integer; s text;
BEGIN
    d1 := pg_temp.dossier('psSupp0931');
    ASSERT (SELECT count(*) FROM patient_enveloppe WHERE dossier_id = d1 AND contenu IS NOT NULL) = 1, 'avant : la photo est chez le central';
    -- Dossier déjà refusé dont l'officine a accusé l'effacement : il disparaît ; le premier attend l'accusé de l'officine (prénom neutralisé)
    SELECT dossier_id INTO d2 FROM cloud_patient_ordonnance_recevoir('refsup' || nextval('t093_ref'), 'psSupp0931', 'Fatima', 'fr', ARRAY[pg_temp.off('2')],
        ARRAY[substr(replace(pg_temp.off('2')::text, '-', ''), 1, 16)], ARRAY[decode(repeat('ab', 220), 'hex')], 1, NULL);
    PERFORM pg_temp.moi(pg_temp.off('2'));
    s := (SELECT statut FROM cloud_poste_patient_juger(pg_temp.cert('b'), d2, 'non_conforme', 'illisible', 7, false, NULL));
    ASSERT s = 'ok', 'refus illisible chez B';
    ASSERT (SELECT statut FROM cloud_poste_patient_effacement_accuser(pg_temp.cert('b'), d2)) = 'ok', 'B accuse l''effacement';
    PERFORM pg_temp.moi(NULL);
    ASSERT EXISTS (SELECT 1 FROM patient_relais_file WHERE pseudonyme = 'psSupp0931' AND accuse_le IS NULL), 'avant : des messages sont à remettre';
    n := cloud_patient_compte_supprimer('psSupp0931');
    ASSERT n = 1, 'un dossier effacé (celui dont l''effacement est accusé)';
    ASSERT NOT EXISTS (SELECT 1 FROM patient_dossier WHERE id = d2), 'dossier refusé effacé';
    ASSERT (SELECT etat = 'annule' AND prenom = '-' FROM patient_dossier WHERE id = d1), 'dossier actif annulé, prénom neutralisé (il attend l''accusé de l''officine A)';
    ASSERT (SELECT count(*) FROM patient_enveloppe WHERE dossier_id = d1 AND contenu IS NOT NULL) = 0, 'photo effacée';
    ASSERT (SELECT count(*) FROM patient_reservation WHERE dossier_id = d1 AND etat = 'active') = 0 AND EXISTS (SELECT 1 FROM patient_effacement_officine WHERE dossier_id = d1 AND officine_id = pg_temp.off('1') AND accuse_le IS NULL),
           'réservation annulée, ordre d''effacement envoyé à l''officine';
    ASSERT NOT EXISTS (SELECT 1 FROM patient_relais_file WHERE pseudonyme = 'psSupp0931' AND accuse_le IS NULL), 'plus aucun message à remettre à un compte supprimé';
    n := cloud_patient_compte_supprimer('psSupp0931');
    ASSERT n = 0 AND cloud_patient_compte_supprimer(NULL) = 0 AND cloud_patient_compte_supprimer('x') = 0, 'rejeu ou valeur invalide : rien';
    -- L'officine accuse : la purge de conservation pourra effacer le dossier ; un nouveau passage l'efface tout de suite
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT statut FROM cloud_poste_patient_effacement_accuser(ca, d1)) = 'ok', 'A accuse l''effacement';
    PERFORM pg_temp.moi(NULL);
    n := cloud_patient_compte_supprimer('psSupp0931');
    ASSERT n = 1 AND NOT EXISTS (SELECT 1 FROM patient_dossier WHERE pseudonyme = 'psSupp0931'), 'dossier restant effacé après l''accusé';
    -- Un autre compte n'est pas touché
    d1 := pg_temp.dossier('psSupp0932');
    n := cloud_patient_compte_supprimer('psSupp0931');
    ASSERT n = 0 AND (SELECT etat FROM patient_dossier WHERE id = d1) = 'complement_en_proposition', 'un autre compte n''est pas touché';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'patient_compte_supprime' AND detail ~* 'psSupp'), 'le journal ne porte pas de pseudonyme';
END $$;

-- ---- Recours : dépôt idempotent venu du service patient ----
DO $$
DECLARE d uuid; ca text := pg_temp.cert('a'); r record; ref uuid := gen_random_uuid(); ref2 uuid := gen_random_uuid(); s text;
BEGIN
    d := pg_temp.dossier('psRec0931');
    PERFORM pg_temp.moi(pg_temp.off('1'));
    s := (SELECT statut FROM cloud_poste_patient_signaler(ca, d, 'trafic', 'commentaire de test', 7));
    PERFORM pg_temp.moi(NULL);
    ASSERT s = 'ok' AND EXISTS (SELECT 1 FROM patient_sanction WHERE pseudonyme = 'psRec0931' AND type = 'suspension_signalement' AND levee_le IS NULL), 'signalement : suspension';
    ASSERT (SELECT statut FROM cloud_patient_recours_deposer_externe(ref, 'psRec0931', 'cloture', 'texte')) = 'inactive', 'aucune clôture en cours : décision inactive';
    ASSERT (SELECT statut FROM cloud_patient_recours_deposer_externe(ref, 'psRec0931', 'autre', 'texte')) = 'format'
           AND (SELECT statut FROM cloud_patient_recours_deposer_externe(NULL, 'psRec0931', 'suspension', 'texte')) = 'format'
           AND (SELECT statut FROM cloud_patient_recours_deposer_externe(ref, 'x', 'suspension', 'texte')) = 'format', 'formes refusées';
    ASSERT (SELECT statut FROM cloud_patient_recours_deposer_externe(ref, 'psInconnu931', 'suspension', 'texte')) = 'inactive', 'autre pseudonyme : aucune sanction';
    SELECT * INTO r FROM cloud_patient_recours_deposer_externe(ref, 'psRec0931', 'suspension', NULL);
    ASSERT r.statut = 'ok' AND r.recours_id IS NOT NULL, 'recours déposé (texte absent : texte par défaut)';
    ASSERT cloud_patient_recours_reference(r.recours_id) = ref, 'référence du recours rendue au service';
    ASSERT (SELECT statut = 'deja' AND recours_id = r.recours_id FROM cloud_patient_recours_deposer_externe(ref, 'psRec0931', 'suspension', 'texte')), 'même identifiant : rejeu sans doublon';
    ASSERT (SELECT statut FROM cloud_patient_recours_deposer_externe(ref2, 'psRec0931', 'suspension', 'texte')) = 'deja', 'un seul recours par décision (Q4)';
    ASSERT (SELECT count(*) FROM patient_recours WHERE pseudonyme = 'psRec0931') = 1 AND cloud_patient_recours_reference(-1) IS NULL, 'un seul recours ; référence inconnue : vide';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE detail ~* 'psRec|texte|commentaire de test'), 'le journal ne porte ni pseudonyme ni texte';
END $$;

-- ---- Lecture du QR d'activation au comptoir : autorisation seulement ----
DO $$
DECLARE ca text := pg_temp.cert('a'); jeton text := 'AAAAAAAAAAAAAAAAAAAAAA'; n int := 0;
BEGIN
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT statut FROM cloud_poste_patient_activation_lire(ca, 'court', 7)) = 'format' AND (SELECT statut FROM cloud_poste_patient_activation_lire(ca, jeton, NULL)) = 'format'
           AND (SELECT statut FROM cloud_poste_patient_activation_lire(ca, NULL, 7)) = 'format' AND (SELECT statut FROM cloud_poste_patient_activation_lire(ca, 'AAAAAAAAAAAAAAAA<AAAAAA', 7)) = 'format', 'formes refusées';
    ASSERT (SELECT statut FROM cloud_poste_patient_activation_lire(ca, jeton, 7)) = 'ok', 'lecture autorisée';
    ASSERT (SELECT count(*) FROM patient_activation) = 0, 'lire ne crée aucune activation (seule la confirmation en crée une)';
    -- Service fermé
    UPDATE patient_reglage_editeur SET active = false WHERE id = 1;
    ASSERT (SELECT statut FROM cloud_poste_patient_activation_lire(ca, jeton, 7)) = 'ferme', 'service fermé';
    UPDATE patient_reglage_editeur SET active = true WHERE id = 1;
    -- Limite : 30 lectures en 10 minutes par officine
    WHILE n < 40 LOOP
        n := n + 1;
        EXIT WHEN (SELECT statut FROM cloud_poste_patient_activation_lire(ca, jeton, 7)) = 'limite';
    END LOOP;
    ASSERT n <= 30 AND (SELECT count(*) FROM patient_activation_lecture WHERE officine_id = pg_temp.off('1')) = 30, 'limite atteinte à 30 lectures';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'patient_activation_limite' AND officine_id = pg_temp.off('1')), 'limite journalisée (sans jeton)';
    PERFORM pg_temp.moi(pg_temp.off('2'));
    ASSERT (SELECT statut FROM cloud_poste_patient_activation_lire(pg_temp.cert('b'), jeton, 7)) = 'ok', 'la limite est propre à chaque officine';
    -- Les lectures de plus de 2 heures disparaissent
    UPDATE patient_activation_lecture SET le = now() - interval '3 hours' WHERE officine_id = pg_temp.off('1');
    PERFORM cloud_poste_patient_activation_lire(pg_temp.cert('b'), jeton, 7);
    ASSERT NOT EXISTS (SELECT 1 FROM patient_activation_lecture WHERE officine_id = pg_temp.off('1')), 'lectures anciennes effacées';
    PERFORM pg_temp.moi(NULL);
    -- Certificat inconnu : refusé
    BEGIN
        PERFORM cloud_poste_patient_activation_lire(repeat('z', 64), jeton, 7);
        ASSERT false, 'un certificat inconnu doit être refusé';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
END $$;

-- ---- Compléments à confirmer avec leurs lignes ; proposition avec ses manquants ----
DO $$
DECLARE d uuid; k bigint; ca text := pg_temp.cert('a'); cb text := pg_temp.cert('b'); x record; n int;
BEGIN
    d := pg_temp.dossier('psCompl0931', ARRAY[pg_temp.off('1'), pg_temp.off('2'), pg_temp.off('3')]);
    -- Proposition : manquants (lignes 2 et 3) et échéance de 15 minutes, pour le pharmacien 1 seulement
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT count(*) FROM cloud_poste_patient_proposition(ca, d)) = 2, 'proposition : deux lignes';
    ASSERT (SELECT count(*) FROM cloud_poste_patient_proposition(ca, d) WHERE statut = 'ok' AND ligne IN (2, 3) AND cle IN ('N:T0931', 'N:T0932')) = 2, 'proposition : lignes manquantes avec clé commune';
    ASSERT (SELECT bool_and(echeance BETWEEN now() + interval '14 minutes 59 seconds' AND now() + interval '15 minutes 1 second') FROM cloud_poste_patient_proposition(ca, d)), 'proposition : échéance de 15 minutes';
    ASSERT (SELECT libelle FROM cloud_poste_patient_proposition(ca, d) WHERE ligne = 2) = 'Médicament B', 'proposition : libellé de la ligne';
    PERFORM pg_temp.moi(pg_temp.off('2'));
    SELECT statut INTO x FROM cloud_poste_patient_proposition(cb, d);
    ASSERT x.statut = 'inconnu', 'proposition : réservée au pharmacien 1';
    PERFORM pg_temp.moi(NULL);
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT count(*) FROM cloud_poste_patient_proposition(ca, gen_random_uuid())) = 1, 'dossier inconnu : une ligne de statut';
    PERFORM pg_temp.moi(NULL);
    -- B est proposée (choix 2) : complément à confirmer
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT statut FROM cloud_poste_patient_proposer(ca, d, pg_temp.off('2'), 7)) = 'ok', 'proposer B';
    ASSERT (SELECT statut FROM cloud_poste_patient_proposition(ca, d) LIMIT 1) = 'etat', 'proposition : plus d''actualité une fois l''officine proposée';
    PERFORM pg_temp.moi(pg_temp.off('2'));
    k := pg_temp.compl(d);
    SELECT count(*) AS n, min(prenom) AS prenom, min(libelle) AS libelle, min(cle) AS cle, min(complement_id) AS compl INTO x FROM cloud_poste_patient_complements(cb) WHERE dossier_id = d;
    ASSERT x.n = 1 AND x.prenom = 'Fatima' AND x.libelle = 'Médicament B' AND x.cle = 'N:T0931' AND x.compl = k, 'B : un complément à confirmer, une ligne (prénom, libellé, clé)';
    ASSERT (SELECT bool_and(etat = 'en_confirmation' AND dossier_id = d AND libelle_patient LIKE 'Patient %' AND echeance IS NOT NULL) FROM cloud_poste_patient_complements(cb) WHERE dossier_id = d), 'B : état, dossier, libellé du patient, échéance';
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT count(*) FROM cloud_poste_patient_complements(ca) WHERE dossier_id = d) = 0, 'A ne voit pas le complément de B';
    PERFORM pg_temp.moi(pg_temp.off('3'));
    ASSERT (SELECT count(*) FROM cloud_poste_patient_complements(pg_temp.cert('c')) WHERE dossier_id = d) = 0, 'C non plus';
    PERFORM pg_temp.moi(NULL);
    -- B confirme : plus rien à confirmer
    ASSERT pg_temp.repondre('2', k, true, NULL, '[{"ligne":2,"produit_id":401,"prix":9}]') = 'ok', 'B confirme';
    PERFORM pg_temp.moi(pg_temp.off('2'));
    ASSERT (SELECT count(*) FROM cloud_poste_patient_complements(cb) WHERE dossier_id = d) = 0, 'confirmé : plus à confirmer';
    PERFORM pg_temp.moi(NULL);
END $$;

-- ---- Droits ----
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_patient_dossier_par_ref(text, text)', 'EXECUTE') AND has_function_privilege('pharma_cloud_api', 'cloud_patient_relais_vue(uuid)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_api', 'cloud_patient_annuaire_officines()', 'EXECUTE') AND has_function_privilege('pharma_cloud_api', 'cloud_patient_compte_supprimer(text)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_api', 'cloud_patient_recours_deposer_externe(uuid, text, text, text)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_api', 'cloud_patient_recours_reference(bigint)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_activation_lire(text, text, bigint)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_complements(text)', 'EXECUTE') AND has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_proposition(text, uuid)', 'EXECUTE'),
           'l''API exécute les neuf fonctions';
    ASSERT NOT has_function_privilege('public', 'cloud_patient_compte_supprimer(text)', 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_patient_compte_supprimer(text)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_patient_relais_vue(uuid)', 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_patient_complements(text)', 'EXECUTE'),
           'rien pour PUBLIC ni pour les écrans';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'patient_activation_lecture', 'SELECT') AND NOT has_table_privilege('pharma_cloud_api', 'patient_activation_lecture', 'INSERT')
           AND NOT has_table_privilege('pharma_cloud_api', 'patient_recours', 'SELECT'), 'aucun droit direct sur les tables';
    ASSERT (SELECT relrowsecurity FROM pg_class WHERE oid = 'patient_activation_lecture'::regclass), 'sécurité au niveau des lignes activée';
END $$;

-- ---- Retour arrière du 093 puis aller de nouveau ----
\ir ../retour/093_patient_relais_postes_complements_retour.sql
\ir ../retour/093_patient_relais_postes_complements_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_patient_relais_vue(uuid)') IS NULL AND to_regprocedure('public.cloud_poste_patient_proposition(text,uuid)') IS NULL
           AND to_regclass('public.patient_activation_lecture') IS NULL
           AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'patient_recours' AND column_name = 'ref_externe'), 'retour : fonctions, table et colonne retirées';
    ASSERT to_regprocedure('public.cloud_patient_minuteurs()') IS NOT NULL AND to_regclass('public.patient_recours') IS NOT NULL, 'retour : le 091 et le 092 restent';
END $$;
\ir ../093_patient_relais_postes_complements.sql
\ir ../093_patient_relais_postes_complements.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_patient_relais_vue(uuid)') IS NOT NULL AND has_function_privilege('pharma_cloud_api', 'cloud_patient_relais_vue(uuid)', 'EXECUTE')
           AND to_regclass('public.patient_activation_lecture') IS NOT NULL, 'aller de nouveau : fonctions, table et droits';
END $$;

\echo 'Tests 093 : tous réussis (transaction annulée)'
ROLLBACK;
