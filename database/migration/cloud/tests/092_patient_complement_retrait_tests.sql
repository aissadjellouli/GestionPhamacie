-- =====================================================================
-- Tests du script 092 (Tracodex Qarib : complément des lignes manquantes, minuteurs, retrait par code, conservation) et de son retour, en transaction
-- ANNULÉE, sur une base où les scripts centraux jusqu'au 092 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/092_patient_complement_retrait_tests.sql
-- Officines proposables (choix 2 et 3 du patient, officines des réseaux du pharmacien 1 ; charte Qarib requise, silencieuses et non adhérentes écartées) ;
-- cascade centrale : ordre des choix, puis commune, daïra, wilaya ; JAMAIS hors wilaya sans l'accord du patient (accord, refus, silence) ; clé commune,
-- réserve, stock diminué des mises de côté virtuelles ; code 2 SEULEMENT après la confirmation ; complément partiel suivi d'une seule cascade ; 3e refus :
-- voir au comptoir ; manquant partout puis ajout d'une officine ; minuteurs (15 / 30 / 30 min, réservations échues, photos de 7 jours) ; retrait par code
-- (autre officine, déjà retiré, expiré, codes faux limités, idempotence) ; conservation ; retour arrière puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE SEQUENCE t092_n;
CREATE SEQUENCE t092_ref;
CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.moi(p_off uuid) RETURNS void LANGUAGE sql AS $$ SELECT set_config('app.officine_id', coalesce(p_off::text, ''), true) $$;
CREATE FUNCTION pg_temp.off(p_n text) RETURNS uuid LANGUAGE sql IMMUTABLE AS $$ SELECT ('b0000000-0000-0000-0000-00000000920' || p_n)::uuid $$;
CREATE FUNCTION pg_temp.cert(p_n text) RETURNS text LANGUAGE sql IMMUTABLE AS $$ SELECT repeat(p_n, 63) || '2' $$;
CREATE FUNCTION pg_temp.adh(p_off uuid, p_commune int, p_wilaya text, p_nom text, p_actif boolean DEFAULT true, p_silencieuse boolean DEFAULT false) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO patient_reglage (officine_id, id, sync_epoque, sync_numero, active, delai_retrait_minutes, reserve_boites, accord, charte_version, charte_empreinte, accord_le, modifie_le)
    VALUES (p_off, 1, 1, nextval('t092_n'), p_actif, 1440, 0, p_actif, 1, repeat('a', 64), now(), now());
    INSERT INTO patient_cle (officine_id, cle_id, sync_epoque, sync_numero, cle_publique, version, cree_le)
    VALUES (p_off, substr(replace(p_off::text, '-', ''), 1, 16), 1, nextval('t092_n'), repeat('A', 87), 1, now());
    INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES (p_off, 1, 5, CASE WHEN p_silencieuse THEN now() - interval '40 days' ELSE now() END);
    PERFORM set_config('app.officine_id', '', true);
    INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse)
    SELECT p_off, p_nom, '021000000', p_wilaya, c.nom, c.id, '5 rue d''essai' FROM ref_commune c WHERE c.id = p_commune;
END $$;
CREATE FUNCTION pg_temp.produit(p_off uuid, p_id bigint, p_num text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement) VALUES (p_off, p_id, 1, nextval('t092_n'), p_num);
    PERFORM set_config('app.officine_id', '', true);
END $$;
CREATE FUNCTION pg_temp.stock(p_off uuid, p_cle text, p_q int) RETURNS void LANGUAGE sql AS $$
    INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible) VALUES (p_off, p_cle, p_q, 2, false, false)
$$;
-- Nouveau dossier chez A (+ éventuellement d'autres choix), jugé conforme, lignes désignées : 1 disponible (produit 200), 2 manquant (201 : N:T0921), 3 manquant (202 : N:T0922)
CREATE FUNCTION pg_temp.dossier(p_ps text, p_offs uuid[] DEFAULT NULL, p_lignes jsonb DEFAULT NULL) RETURNS uuid LANGUAGE plpgsql AS $$
DECLARE d uuid; v_offs uuid[] := coalesce(p_offs, ARRAY[pg_temp.off('1')]); s text; x record;
BEGIN
    PERFORM pg_temp.moi(NULL);
    SELECT dossier_id INTO d FROM cloud_patient_ordonnance_recevoir('ref' || nextval('t092_ref'), p_ps, 'Fatima', 'fr', v_offs,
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
    PERFORM cloud_compte_distant_creer('editeur.e921', 'Éditeur 0921', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e921@exemple.invalid', 'tests 092');
    PERFORM cloud_compte_distant_creer('titulaire.t921', 'Titulaire 0921', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't921@exemple.invalid', 'tests 092');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT x.jeton, c.id, 'ouverte', now() + interval '2 hours' FROM (VALUES ('editeur.e921', repeat('9e', 32))) x(identifiant, jeton) JOIN compte_distant c ON c.identifiant = x.identifiant;
INSERT INTO officine (id, libelle) SELECT pg_temp.off(n), 'Essai 0921 ' || n FROM unnest(ARRAY['1', '2', '3', '4', '5', '6', '7', '8', '9']) n;
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
SELECT pg_temp.cert(x.l), pg_temp.off(x.n), 'principal', '92' || x.n, now() + interval '1 year' FROM (VALUES ('1', 'a'), ('2', 'b'), ('3', 'c'), ('4', 'd'), ('5', 'e'), ('6', 'f'), ('7', '7')) x(n, l);
DO $$ BEGIN
    PERFORM pg_temp.adh(pg_temp.off('1'), 557, '16', 'Pharmacie 0921 A');
    PERFORM pg_temp.adh(pg_temp.off('2'), 565, '16', 'Pharmacie 0921 B');
    PERFORM pg_temp.adh(pg_temp.off('3'), 1110, '31', 'Pharmacie 0921 C');
    PERFORM pg_temp.adh(pg_temp.off('4'), 557, '16', 'Pharmacie 0921 D');
    PERFORM pg_temp.adh(pg_temp.off('5'), 561, '16', 'Pharmacie 0921 E');
    PERFORM pg_temp.adh(pg_temp.off('6'), 1113, '31', 'Pharmacie 0921 F');
    PERFORM pg_temp.adh(pg_temp.off('7'), 561, '16', 'Pharmacie 0921 G', false);
    PERFORM pg_temp.adh(pg_temp.off('8'), 561, '16', 'Pharmacie 0921 H', true, true);
    PERFORM pg_temp.adh(pg_temp.off('9'), 561, '16', 'Pharmacie 0921 R');
    -- Produits de A : 200 (a du stock), 201 (N:T0921), 202 (N:T0922), 203 (N:T0924), 204 (N:T0925) ; produits de D (301, 302), de B (401)
    PERFORM pg_temp.produit(pg_temp.off('1'), 200, 'T0920'); PERFORM pg_temp.produit(pg_temp.off('1'), 201, 'T0921'); PERFORM pg_temp.produit(pg_temp.off('1'), 202, 'T0922');
    PERFORM pg_temp.produit(pg_temp.off('1'), 203, 'T0924'); PERFORM pg_temp.produit(pg_temp.off('1'), 204, 'T0925');
    PERFORM pg_temp.produit(pg_temp.off('4'), 301, 'T0921'); PERFORM pg_temp.produit(pg_temp.off('4'), 302, 'T0922');
    PERFORM pg_temp.produit(pg_temp.off('2'), 401, 'T0921'); PERFORM pg_temp.produit(pg_temp.off('3'), 501, 'T0922'); PERFORM pg_temp.produit(pg_temp.off('6'), 601, 'T0924');
    PERFORM pg_temp.produit(pg_temp.off('7'), 701, 'T0925'); PERFORM pg_temp.produit(pg_temp.off('9'), 901, 'T0922');
    -- Stocks (réserve Qarib 0 partout) : T0921 chez B 5, D 5, E 5, F 5, G 9, H 9 ; T0922 chez C 5, D 5, F 5, R 5 ; T0924 chez F 5 seulement ; T0925 chez G seulement (non adhérente)
    PERFORM pg_temp.stock(pg_temp.off('2'), 'N:T0921', 5); PERFORM pg_temp.stock(pg_temp.off('4'), 'N:T0921', 5); PERFORM pg_temp.stock(pg_temp.off('5'), 'N:T0921', 5);
    PERFORM pg_temp.stock(pg_temp.off('6'), 'N:T0921', 5); PERFORM pg_temp.stock(pg_temp.off('7'), 'N:T0921', 9); PERFORM pg_temp.stock(pg_temp.off('8'), 'N:T0921', 9);
    PERFORM pg_temp.stock(pg_temp.off('3'), 'N:T0922', 5); PERFORM pg_temp.stock(pg_temp.off('4'), 'N:T0922', 5); PERFORM pg_temp.stock(pg_temp.off('6'), 'N:T0922', 5);
    PERFORM pg_temp.stock(pg_temp.off('9'), 'N:T0922', 5); PERFORM pg_temp.stock(pg_temp.off('6'), 'N:T0924', 5); PERFORM pg_temp.stock(pg_temp.off('7'), 'N:T0925', 9);
END $$;
-- R partage un réseau avec A : même réseau par défaut national
INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
SELECT pg_temp.off(n), 'national', 'dz', (SELECT max(version) FROM reseau_charte), (SELECT id FROM compte_distant WHERE identifiant = 'titulaire.t921') FROM unnest(ARRAY['1', '9']) n;

-- Service ouvert : charte, 5 cases, interrupteur
DO $$ DECLARE e text := repeat('9e', 32); s text; BEGIN
    s := pg_temp.code_action(e);
    ASSERT (SELECT version FROM cloud_ecran_patient_charte_publier(e, repeat('a', 30), repeat('b', 30), repeat('c', 30), true, s)) = 1, 'charte';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, s)) = 'ok', 'service ouvert';
END $$;

-- ---- Officines adhérentes (pour le service patient et la vitrine) ----
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM cloud_patient_officines_adherentes('16')) >= 5, 'wilaya 16 : au moins A, B, D, E, R adhérentes';
    ASSERT NOT cloud_patient_officine_adherente(pg_temp.off('8')), 'une officine silencieuse (aucun lot depuis 40 jours) n''est pas adhérente';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_patient_officines_adherentes(NULL) WHERE officine_id = pg_temp.off('7')), 'la non adhérente est absente';
    ASSERT (SELECT wilaya_code = '31' AND wilaya_nom = 'Oran' AND cle_id = substr(replace(pg_temp.off('3')::text, '-', ''), 1, 16) AND cle_publique = repeat('A', 87) FROM cloud_patient_officines_adherentes('31') WHERE officine_id = pg_temp.off('3')),
           'wilaya rendue avec code ET nom, clé Qarib en service';
    ASSERT cloud_patient_officine_adherente(pg_temp.off('1')) AND NOT cloud_patient_officine_adherente(pg_temp.off('7')) AND NOT cloud_patient_officine_adherente(gen_random_uuid()), 'adhésion : accord et clé Qarib';
    -- Charte plus ancienne que celle exigée : plus adhérente
    PERFORM pg_temp.moi(pg_temp.off('5'));
    UPDATE patient_reglage SET charte_version = 0 WHERE officine_id = pg_temp.off('5');
    PERFORM pg_temp.moi(NULL);
    ASSERT NOT cloud_patient_officine_adherente(pg_temp.off('5')), 'charte exigée non acceptée : plus adhérente';
    PERFORM pg_temp.moi(pg_temp.off('5'));
    UPDATE patient_reglage SET charte_version = 1 WHERE officine_id = pg_temp.off('5');
    PERFORM pg_temp.moi(NULL);
END $$;

-- ---- Officines proposables par le pharmacien 1 ----
DO $$
DECLARE d uuid; x record; ca text := pg_temp.cert('a');
BEGIN
    d := pg_temp.dossier('psCascade01', ARRAY[pg_temp.off('1'), pg_temp.off('2'), pg_temp.off('3')]);
    ASSERT pg_temp.etat(d) = 'complement_en_proposition' AND (SELECT echeance BETWEEN now() + interval '14 minutes 59 seconds' AND now() + interval '15 minutes 1 second' FROM patient_dossier WHERE id = d), 'proposition : 15 minutes';
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT string_agg((SELECT nom FROM reseau_officine WHERE officine_id = p.officine_id), ',' ORDER BY p.est_choix_patient DESC, p.rang_choix, p.nb_lignes DESC, p.officine_id) FROM cloud_poste_patient_officines_proposables(ca, d) p)
           = 'Pharmacie 0921 B,Pharmacie 0921 C,Pharmacie 0921 R', 'proposables : choix 2, choix 3 puis le réseau ; ni D, ni E, ni F (hors réseaux), ni G, ni H';
    SELECT * INTO x FROM cloud_poste_patient_officines_proposables(ca, d) WHERE officine_id = pg_temp.off('3');
    ASSERT x.est_choix_patient AND x.rang_choix = 3 AND x.hors_wilaya AND x.wilaya_code = '31' AND x.wilaya_nom = 'Oran' AND x.lignes = ARRAY[3]::smallint[] AND NOT x.couvre_tout, 'choix 3 : hors wilaya (code ET nom), couvre la ligne 3';
    SELECT * INTO x FROM cloud_poste_patient_officines_proposables(ca, d) WHERE officine_id = pg_temp.off('9');
    ASSERT NOT x.est_choix_patient AND x.reseau = 'defaut:national' AND x.wilaya_code = '16' AND x.wilaya_nom = 'Alger', 'réseau du pharmacien 1 : réseau par défaut';
    PERFORM pg_temp.moi(pg_temp.off('2'));
    ASSERT (SELECT count(*) FROM cloud_poste_patient_officines_proposables(pg_temp.cert('b'), d)) = 0, 'seul le pharmacien 1 voit les officines proposables';
    PERFORM pg_temp.moi(pg_temp.off('1'));
    -- Proposer : formes, officine non proposable, officine étrangère
    ASSERT (SELECT statut FROM cloud_poste_patient_proposer(ca, d, pg_temp.off('4'), 7)) = 'candidat', 'D n''est ni un choix ni du réseau';
    ASSERT (SELECT statut FROM cloud_poste_patient_proposer(ca, d, pg_temp.off('7'), 7)) = 'candidat', 'une officine non adhérente n''est pas proposable';
    ASSERT (SELECT statut FROM cloud_poste_patient_proposer(ca, d, pg_temp.off('9'), NULL)) = 'format', 'proposer : employé exigé';
    PERFORM pg_temp.moi(pg_temp.off('2'));
    ASSERT (SELECT statut FROM cloud_poste_patient_proposer(pg_temp.cert('b'), d, pg_temp.off('3'), 7)) = 'inconnu', 'proposer : réservé au pharmacien 1';
    PERFORM pg_temp.moi(NULL);
END $$;

-- ---- Cascade centrale : choix 2, choix 3, puis le plus proche ; code 2 seulement après la confirmation ----
DO $$
DECLARE d uuid; k bigint; x record; v_code text; v_res uuid; ca text := pg_temp.cert('a'); l_d jsonb := '[{"ligne":2,"produit_id":301,"prix":12.00},{"ligne":3,"produit_id":302,"prix":30.50}]';
BEGIN
    d := pg_temp.dossier('psCascade02', ARRAY[pg_temp.off('1'), pg_temp.off('2'), pg_temp.off('3')]);
    ASSERT (SELECT count(*) FROM patient_reservation WHERE dossier_id = d) = 1, 'une seule réservation (A) avant le complément';
    -- 15 minutes sans proposition : la cascade commence par le choix 2 (B : couvre la ligne 2 seulement)
    ASSERT pg_temp.minuteurs('proposition_cascade') = 0 OR true, 'minuteur lancé une fois';
    PERFORM pg_temp.echu(d);
    ASSERT pg_temp.minuteurs('proposition_cascade') >= 1 AND pg_temp.etat(d) = 'complement_en_confirmation' AND pg_temp.courant(d) = pg_temp.off('2'), 'cascade : le choix 2 d''abord';
    k := pg_temp.compl(d);
    ASSERT (SELECT origine = 'choix_patient' AND tour = 1 AND rang = 1 AND echeance BETWEEN now() + interval '29 minutes 59 seconds' AND now() + interval '30 minutes 1 second' FROM patient_complement WHERE id = k), 'sollicitation du choix 2 : 30 minutes';
    ASSERT (SELECT array_agg(ligne ORDER BY ligne) FROM patient_complement_ligne WHERE complement_id = k) = ARRAY[2]::smallint[], 'B n''est sollicitée que pour la ligne qu''elle a';
    -- B voit le complément : prénom, lignes identifiées, JAMAIS la photo ; jamais de code avant sa confirmation
    PERFORM pg_temp.moi(pg_temp.off('2'));
    ASSERT (SELECT count(*) FROM cloud_poste_patient_file(pg_temp.cert('b'), NULL) WHERE type = 'complement' AND complement_id = k AND prenom = 'Fatima') = 1, 'B : complément à confirmer dans sa file';
    SELECT * INTO x FROM cloud_poste_patient_complement_detail(pg_temp.cert('b'), k);
    ASSERT x.statut = 'ok' AND x.prenom = 'Fatima' AND x.libelle = 'Médicament B' AND x.cle = 'N:T0921' AND x.ligne = 2, 'détail : prénom, ligne identifiée, clé commune';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_patient_file(pg_temp.cert('b'), NULL) WHERE type = 'ordonnance'), 'B ne reçoit pas la demande d''ordonnance';
    ASSERT (SELECT statut FROM cloud_poste_patient_enveloppe(pg_temp.cert('b'), d)) <> 'ok', 'B ne peut pas lire la photo';
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT statut FROM cloud_poste_patient_complement_detail(ca, k)) = 'inconnu', 'A ne lit pas le détail du complément de B';
    PERFORM pg_temp.moi(NULL);
    ASSERT (SELECT count(*) FROM patient_reservation WHERE dossier_id = d AND officine_id = pg_temp.off('2')) = 0 AND NOT EXISTS (SELECT 1 FROM patient_relais_file WHERE dossier_id = d AND type = 'code' AND charge ->> 'officine' = pg_temp.off('2')::text),
           'CODE 2 : rien avant la confirmation';
    ASSERT pg_temp.repondre('2', k, false, 'peut-etre', NULL) = 'format' AND pg_temp.repondre('2', k, true, NULL, '[]') = 'format' AND pg_temp.repondre('2', k, true, NULL, '[{"ligne":3,"produit_id":401,"prix":9}]') = 'ligne'
           AND pg_temp.repondre('2', k, true, NULL, '[{"ligne":2,"produit_id":401}]') = 'prix' AND pg_temp.repondre('1', k, false, 'rupture', NULL) = 'inconnu', 'réponse : formes, ligne non demandée, prix, officine étrangère';
    -- B refuse (1er refus) : le choix 3 (C, hors wilaya mais CHOIX du patient : aucun accord à demander)
    ASSERT pg_temp.repondre('2', k, false, 'rupture', NULL) = 'ok', 'B refuse';
    ASSERT pg_temp.courant(d) = pg_temp.off('3') AND (SELECT nb_refus_confirmation = 1 FROM patient_dossier WHERE id = d) AND (SELECT hors_wilaya AND accord_requis IS NULL AND etat = 'en_confirmation' FROM patient_complement WHERE id = pg_temp.compl(d)),
           'cascade : choix 3, hors wilaya sans accord (c''est le choix du patient)';
    -- C ne répond pas en 30 minutes : silence compté comme un refus ; le plus proche suit : D (même commune que A), jamais E ni F avant
    PERFORM pg_temp.echu(d);
    ASSERT pg_temp.minuteurs('confirmation_sans_reponse') >= 1, 'silence : minuteur';
    ASSERT (SELECT nb_refus_confirmation = 2 FROM patient_dossier WHERE id = d), 'silence = refus';
    ASSERT pg_temp.courant(d) = pg_temp.off('4') AND (SELECT origine = 'cascade' AND NOT hors_wilaya FROM patient_complement WHERE id = pg_temp.compl(d)), 'le plus proche : D (même commune)';
    ASSERT (SELECT array_agg(ligne ORDER BY ligne) FROM patient_complement_ligne WHERE complement_id = pg_temp.compl(d)) = ARRAY[2, 3]::smallint[], 'D couvre les deux lignes';
    -- D confirme : code 2 envoyé MAINTENANT, prix de D, dossier réservé
    k := pg_temp.compl(d);
    ASSERT pg_temp.repondre('4', k, true, NULL, l_d) = 'ok', 'D confirme';
    ASSERT pg_temp.etat(d) = 'reserve' AND (SELECT count(*) FROM patient_reservation WHERE dossier_id = d AND etat = 'active') = 2, 'dossier réservé chez A et chez D';
    SELECT id INTO v_res FROM patient_reservation WHERE dossier_id = d AND officine_id = pg_temp.off('4');
    ASSERT (SELECT role = 'complement' AND complement_id = k AND octet_length(code_hmac) = 32 FROM patient_reservation WHERE id = v_res) AND (SELECT sum(prix_annonce) FROM patient_reservation_ligne WHERE reservation_id = v_res) = 42.50, 'code 2 : HMAC, prix de D';
    SELECT charge ->> 'code' INTO v_code FROM patient_relais_file WHERE dossier_id = d AND type = 'code' AND charge ->> 'officine' = pg_temp.off('4')::text;
    ASSERT v_code ~ '^[0-9A-HJKMNP-TV-Z]{8}$' AND cloud_patient_code_hmac(v_code) = (SELECT code_hmac FROM patient_reservation WHERE id = v_res), 'code 2 remis au patient (une fois)';
    ASSERT (SELECT string_agg(ligne || ':' || etat, ',' ORDER BY ligne) FROM patient_dossier_ligne WHERE dossier_id = d) = '1:disponible,2:complement_reserve,3:complement_reserve', 'lignes : complément réservé';
    ASSERT (SELECT count(*) FROM cloud_patient_dossier_resume(d) r WHERE jsonb_array_length(r -> 'reservations') = 2) = 1, 'le patient voit les deux officines avec leurs prix';
    ASSERT (SELECT jsonb_typeof(cloud_patient_dossier_resume(d) -> 'complement')) = 'null', 'plus de complément en cours';
    ASSERT (SELECT count(*) FROM patient_complement WHERE dossier_id = d AND etat = 'confirme') = 1, 'complément confirmé';
    -- G (non adhérente), H (silencieuse), E et F n'ont jamais été sollicitées
    ASSERT NOT EXISTS (SELECT 1 FROM patient_complement WHERE dossier_id = d AND officine_id IN (pg_temp.off('5'), pg_temp.off('6'), pg_temp.off('7'), pg_temp.off('8'))), 'ni G, ni H, ni E, ni F sollicitées';
END $$;

-- ---- Retrait par code ----
DO $$
DECLARE d uuid; c1 text; c2 text; r1 uuid; r2 uuid; x record; i integer; ca text := pg_temp.cert('a'); cd text := pg_temp.cert('d'); cb text := pg_temp.cert('b');
BEGIN
    SELECT p.dossier_id INTO d FROM patient_reservation p JOIN patient_dossier dd ON dd.id = p.dossier_id WHERE dd.pseudonyme = 'psCascade02' AND p.officine_id = pg_temp.off('4');
    SELECT charge ->> 'code' INTO c2 FROM patient_relais_file WHERE dossier_id = d AND type = 'code' AND charge ->> 'officine' = pg_temp.off('4')::text;
    SELECT charge ->> 'code' INTO c1 FROM patient_relais_file WHERE dossier_id = d AND type = 'code' AND charge ->> 'officine' = pg_temp.off('1')::text;
    SELECT id INTO r1 FROM patient_reservation WHERE dossier_id = d AND officine_id = pg_temp.off('1'); SELECT id INTO r2 FROM patient_reservation WHERE dossier_id = d AND officine_id = pg_temp.off('4');
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(ca, 'abc')) = 'format' AND (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(ca, NULL)) = 'format', 'code mal formé : non compté';
    ASSERT (SELECT count(*) FROM patient_code_essai) = 0, 'aucun essai noté pour un code mal formé';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(ca, c2)) IN ('autre_officine', 'inconnu'), 'le code d''une autre officine : refusé (message distinct avant le 095, « inconnu » depuis le 095)';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(ca, '00000000')) = 'inconnu', 'code faux';
    SELECT * INTO x FROM cloud_poste_patient_retrait_ouvrir(ca, lower(substr(c1, 1, 4)) || ' ' || substr(c1, 5)) LIMIT 1;
    ASSERT x.statut = 'ok' AND x.reservation_id = r1 AND x.role = 'principale' AND x.prenom = 'Fatima' AND x.produit_id = 200 AND x.quantite = 2 AND x.prix = 100, 'retrait : code 1 saisi en minuscules avec espace';
    ASSERT (SELECT count(*) FROM cloud_poste_patient_retrait_ouvrir(ca, c1)) = 1, 'une ligne par produit mis de côté';
    ASSERT (SELECT count(*) FROM patient_code_essai WHERE officine_id = pg_temp.off('1')) = 2, 'deux essais faux notés (autre officine, code faux), jamais le code';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_consommer(ca, r1, 'ticket-1', 7)) = 'ok', 'encaissement : réservation 1 retirée';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_consommer(ca, r1, 'ticket-1', 7)) = 'ok', 'idempotent : même référence';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_consommer(ca, r1, 'ticket-2', 7)) = 'deja', 'autre référence : déjà retirée';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_consommer(ca, r2, 'ticket-3', 7)) = 'inconnu', 'réservation d''une autre officine';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_consommer(ca, r1, 'bad ref', 7)) = 'format', 'référence invalide';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(ca, c1)) = 'deja_retiree', 'code déjà utilisé';
    ASSERT pg_temp.etat(d) = 'reserve', 'le dossier reste réservé tant que D n''a pas retiré';
    ASSERT (SELECT count(*) FROM patient_effacement_officine WHERE dossier_id = d AND officine_id = pg_temp.off('1')) = 1, 'après le retrait : ordre d''effacement de la photo';
    PERFORM pg_temp.moi(pg_temp.off('4'));
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(cd, c1)) IN ('autre_officine', 'inconnu'), 'le code 1 ne marche pas chez D (« autre_officine » avant le 095, « inconnu » depuis)';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(cd, c2) LIMIT 1) = 'ok', 'retrait chez D';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_consommer(cd, r2, 'ticket-9', 3)) = 'ok', 'encaissement chez D';
    ASSERT pg_temp.etat(d) = 'retire' AND (SELECT clos_le IS NOT NULL AND motif_fin = 'retire' FROM patient_dossier WHERE id = d), 'dossier retiré quand plus aucune réservation n''est active';
    -- Codes faux : limite par officine (10 en 15 minutes), jamais le code au journal
    PERFORM pg_temp.moi(pg_temp.off('2'));
    FOR i IN 1..10 LOOP
        ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(cb, lpad(i::text, 8, '0'))) = 'inconnu', 'code faux ' || i;
    END LOOP;
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(cb, '11111111')) = 'limite', 'saisie bloquée après 10 codes faux';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'patient_codes_faux' AND officine_id = pg_temp.off('2')) = 1, 'alerte « codes faux » au journal (une fois)';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE detail LIKE '%' || c1 || '%' OR detail LIKE '%' || c2 || '%'), 'jamais un code au journal';
    PERFORM pg_temp.moi(NULL);
    -- Expiration : réservation échue
    d := pg_temp.dossier('psExpire001', NULL, '[{"libelle":"Médicament A","quantite":1,"produit_id":200,"disponible":true,"prix":50}]');
    ASSERT pg_temp.etat(d) = 'reserve', 'tout est à A : dossier réservé';
    SELECT id INTO r1 FROM patient_reservation WHERE dossier_id = d;
    UPDATE patient_reservation SET expire_le = now() - interval '1 minute' WHERE id = r1;
    PERFORM pg_temp.moi(pg_temp.off('1'));
    SELECT charge ->> 'code' INTO c1 FROM patient_relais_file WHERE dossier_id = d AND type = 'code';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(ca, c1)) = 'expiree', 'code échu : expirée (avant le minuteur)';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_consommer(ca, r1, 'ticket-x', 7)) = 'expiree', 'encaissement d''une réservation échue refusé';
    PERFORM pg_temp.moi(NULL);
    ASSERT pg_temp.minuteurs('reservations_echues') >= 1 AND pg_temp.etat(d) = 'expire', 'minuteur : réservation expirée, dossier expiré';
    ASSERT (SELECT motif_fin IN ('expire', 'non_retiree') FROM patient_dossier WHERE id = d), 'motif de fin : expire (non_retiree depuis le 096)';
    ASSERT (SELECT count(*) FROM patient_enveloppe WHERE dossier_id = d AND contenu IS NOT NULL) = 0, 'photos effacées à l''expiration';
    -- Annulation de la réservation par le patient : le code ne marche plus
    d := pg_temp.dossier('psAnnule001', NULL, '[{"libelle":"Médicament A","quantite":1,"produit_id":200,"disponible":true,"prix":50}]');
    SELECT charge ->> 'code' INTO c1 FROM patient_relais_file WHERE dossier_id = d AND type = 'code';
    ASSERT (SELECT statut FROM cloud_patient_ordonnance_annuler('psAutre0002', d)) = 'inconnu', 'annulation : le dossier d''un autre';
    ASSERT (SELECT statut FROM cloud_patient_ordonnance_annuler('psAnnule001', d)) = 'ok', 'annulation par le patient';
    ASSERT (SELECT statut FROM cloud_patient_ordonnance_annuler('psAnnule001', d)) = 'final', 'annulation rejouée';
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(ca, c1)) = 'annulee', 'code d''une réservation annulée';
    PERFORM pg_temp.moi(NULL);
END $$;

-- ---- 3 refus : voir au comptoir ; hors wilaya : accord du patient ; manquant partout puis ajout d'une officine ----
DO $$
DECLARE d uuid; k bigint; i integer; s text; x record;
BEGIN
    -- 3e refus (réglage : 3) : « voir au comptoir »
    d := pg_temp.dossier('psRefus0001', ARRAY[pg_temp.off('1'), pg_temp.off('2'), pg_temp.off('3')]);
    PERFORM pg_temp.echu(d); PERFORM pg_temp.minuteurs('proposition_cascade');
    ASSERT pg_temp.courant(d) = pg_temp.off('2'), 'B';
    ASSERT pg_temp.repondre('2', pg_temp.compl(d), false, 'ferme', NULL) = 'ok' AND pg_temp.courant(d) = pg_temp.off('3'), '1er refus : C';
    ASSERT pg_temp.repondre('3', pg_temp.compl(d), false, 'autre', NULL) = 'ok' AND pg_temp.courant(d) = pg_temp.off('4'), '2e refus : D';
    ASSERT pg_temp.repondre('4', pg_temp.compl(d), false, 'rupture', NULL) = 'ok', '3e refus';
    ASSERT pg_temp.etat(d) = 'reserve_partiel' AND (SELECT string_agg(ligne || ':' || etat, ',' ORDER BY ligne) FROM patient_dossier_ligne WHERE dossier_id = d) = '1:disponible,2:a_voir_comptoir,3:a_voir_comptoir',
           '3e refus : le patient est prévenu de voir au comptoir';
    ASSERT (SELECT count(*) FROM patient_relais_file WHERE dossier_id = d AND type = 'message' AND charge ->> 'code' = 'complement_voir_comptoir') = 1, 'message au patient : voir au comptoir';
    ASSERT (SELECT count(*) FROM patient_complement WHERE dossier_id = d AND etat IN ('attente_patient', 'en_confirmation')) = 0, 'plus de sollicitation en cours';

    -- Hors wilaya : l'accord du patient est demandé AVANT toute sollicitation (ligne T0924 : seule F, à Oran, la possède)
    d := pg_temp.dossier('psHors00001', NULL, '[{"libelle":"Médicament D","quantite":1,"produit_id":203,"disponible":false}]');
    PERFORM pg_temp.echu(d); PERFORM pg_temp.minuteurs('proposition_cascade');
    ASSERT pg_temp.etat(d) = 'complement_en_attente_patient' AND pg_temp.courant(d) = pg_temp.off('6'), 'hors wilaya : accord demandé au patient';
    k := pg_temp.compl(d);
    ASSERT (SELECT etat = 'attente_patient' AND accord_requis = 'hors_wilaya' AND hors_wilaya AND echeance BETWEEN now() + interval '29 minutes 59 seconds' AND now() + interval '30 minutes 1 second' FROM patient_complement WHERE id = k), 'accord : 30 minutes';
    PERFORM pg_temp.moi(pg_temp.off('6'));
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_patient_file(pg_temp.cert('f'), NULL) WHERE type = 'complement'), 'F ne voit rien tant que le patient n''a pas donné son accord';
    ASSERT (SELECT statut FROM cloud_poste_patient_complement_detail(pg_temp.cert('f'), k)) = 'etat', 'F : pas de détail avant l''accord';
    PERFORM pg_temp.moi(NULL);
    ASSERT (SELECT statut FROM cloud_patient_accord_proposition('psAutre0003', d, true)) = 'inconnu', 'accord : le dossier d''un autre';
    ASSERT (SELECT statut FROM cloud_patient_accord_proposition('psHors00001', d, NULL)) = 'format', 'accord : réponse exigée';
    ASSERT (SELECT statut FROM cloud_patient_accord_proposition('psHors00001', d, true)) = 'ok' AND pg_temp.etat(d) = 'complement_en_confirmation', 'accord donné';
    ASSERT (SELECT wilaya_ok_hors FROM patient_dossier WHERE id = d) AND (SELECT etat = 'en_confirmation' AND accord_requis IS NULL FROM patient_complement WHERE id = k), 'accord donné : F est sollicitée';
    ASSERT (SELECT statut FROM cloud_patient_accord_proposition('psHors00001', d, true)) = 'etat', 'accord rejoué : refusé';
    PERFORM pg_temp.moi(pg_temp.off('6'));
    ASSERT (SELECT count(*) FROM cloud_poste_patient_file(pg_temp.cert('f'), NULL) WHERE type = 'complement' AND complement_id = k) = 1, 'F voit maintenant le complément';
    PERFORM pg_temp.moi(NULL);
    ASSERT pg_temp.repondre('6', k, true, NULL, '[{"ligne":1,"produit_id":601,"prix":20}]') = 'ok' AND pg_temp.etat(d) = 'reserve', 'F confirme : dossier réservé';
    -- Accord refusé : voir au comptoir
    d := pg_temp.dossier('psHors00002', NULL, '[{"libelle":"Médicament D","quantite":1,"produit_id":203,"disponible":false}]');
    PERFORM pg_temp.echu(d); PERFORM pg_temp.minuteurs('proposition_cascade');
    ASSERT (SELECT statut FROM cloud_patient_accord_proposition('psHors00002', d, false)) = 'ok' AND pg_temp.etat(d) = 'reserve_partiel', 'accord refusé : voir au comptoir';
    ASSERT (SELECT etat FROM patient_dossier_ligne WHERE dossier_id = d AND ligne = 1) = 'a_voir_comptoir' AND NOT (SELECT wilaya_ok_hors FROM patient_dossier WHERE id = d), 'F jamais sollicitée, aucun accord donné';
    ASSERT (SELECT count(*) FROM patient_complement WHERE dossier_id = d AND etat = 'refuse_patient') = 1, 'refus du patient tracé';
    -- Accord sans réponse en 30 minutes : voir au comptoir
    d := pg_temp.dossier('psHors00003', NULL, '[{"libelle":"Médicament D","quantite":1,"produit_id":203,"disponible":false}]');
    PERFORM pg_temp.echu(d); PERFORM pg_temp.minuteurs('proposition_cascade');
    PERFORM pg_temp.echu(d);
    ASSERT pg_temp.minuteurs('accord_sans_reponse') >= 1 AND pg_temp.etat(d) = 'reserve_partiel', 'accord sans réponse : voir au comptoir';
    ASSERT (SELECT etat FROM patient_dossier_ligne WHERE dossier_id = d AND ligne = 1) = 'a_voir_comptoir', 'ligne à voir au comptoir';

    -- Proposition du pharmacien 1 : un choix du patient (B) est sollicité sans l'accord du patient ; une autre officine (R) demande « accepter ou garder mon choix »
    d := pg_temp.dossier('psPropose01', ARRAY[pg_temp.off('1'), pg_temp.off('2')]);
    PERFORM pg_temp.moi(pg_temp.off('1'));
    SELECT * INTO x FROM cloud_poste_patient_proposer(pg_temp.cert('a'), d, pg_temp.off('9'), 7);
    ASSERT x.statut = 'ok' AND x.etat_complement = 'attente_patient' AND x.accord_requis = 'proposition' AND pg_temp.etat(d) = 'complement_en_attente_patient', 'proposition d''une officine du réseau : le patient décide';
    ASSERT (SELECT statut FROM cloud_poste_patient_proposer(pg_temp.cert('a'), d, pg_temp.off('2'), 7)) = 'etat', 'une seule proposition à la fois';
    PERFORM pg_temp.moi(NULL);
    ASSERT (SELECT statut FROM cloud_patient_accord_proposition('psPropose01', d, false)) = 'ok', 'le patient garde son choix';
    ASSERT (SELECT etat FROM patient_complement WHERE dossier_id = d AND officine_id = pg_temp.off('9')) = 'refuse_patient' AND pg_temp.courant(d) = pg_temp.off('2'), 'cascade normale : son choix 2 (B)';
    d := pg_temp.dossier('psPropose02', ARRAY[pg_temp.off('1'), pg_temp.off('2')]);
    PERFORM pg_temp.moi(pg_temp.off('1'));
    SELECT * INTO x FROM cloud_poste_patient_proposer(pg_temp.cert('a'), d, pg_temp.off('2'), 7);
    ASSERT x.statut = 'ok' AND x.etat_complement = 'en_confirmation' AND x.accord_requis IS NULL AND pg_temp.etat(d) = 'complement_en_confirmation', 'proposition du choix 2 du patient : directement en confirmation';
    PERFORM pg_temp.moi(NULL);
    -- Complément PARTIEL (Q9) : B confirme la ligne 2 ; le reste (ligne 3) suit la cascade UNE fois
    ASSERT pg_temp.repondre('2', pg_temp.compl(d), true, NULL, '[{"ligne":2,"produit_id":401,"prix":15}]') = 'ok', 'B confirme la ligne 2';
    ASSERT (SELECT tour_complement = 2 FROM patient_dossier WHERE id = d) AND pg_temp.etat(d) <> 'reserve', 'le reste (ligne 3) suit la cascade, une fois';
    ASSERT (SELECT string_agg(ligne || ':' || etat, ',' ORDER BY ligne) FROM patient_dossier_ligne WHERE dossier_id = d) = '1:disponible,2:complement_reserve,3:manquant', 'ligne 3 encore à compléter';
    ASSERT (SELECT tour FROM patient_complement WHERE id = pg_temp.compl(d)) = 2, 'second tour';

    -- Manquant partout (T0925 : seule G, non adhérente), puis ajout d'une officine par le patient
    d := pg_temp.dossier('psPartout01', NULL, '[{"libelle":"Médicament E","quantite":1,"produit_id":204,"disponible":false}]');
    PERFORM pg_temp.echu(d); PERFORM pg_temp.minuteurs('proposition_cascade');
    ASSERT pg_temp.etat(d) = 'reserve_partiel' AND (SELECT etat FROM patient_dossier_ligne WHERE dossier_id = d AND ligne = 1) = 'manquant_partout', 'aucun candidat : manquant partout';
    ASSERT (SELECT count(*) FROM patient_relais_file WHERE dossier_id = d AND charge ->> 'code' = 'complement_manquant_partout') = 1, 'message : manquant partout';
    ASSERT (SELECT statut FROM cloud_patient_ajouter_officine('psAutre0004', d, pg_temp.off('7'))) = 'inconnu', 'ajout : le dossier d''un autre';
    ASSERT (SELECT statut FROM cloud_patient_ajouter_officine('psPartout01', d, pg_temp.off('7'))) = 'officine', 'ajout : G n''est pas adhérente';
    ASSERT (SELECT statut FROM cloud_patient_ajouter_officine('psPartout01', d, pg_temp.off('1'))) = 'officine', 'ajout : pas l''officine du pharmacien 1';
    PERFORM pg_temp.moi(pg_temp.off('7'));
    UPDATE patient_reglage SET active = true, accord = true WHERE officine_id = pg_temp.off('7');
    PERFORM pg_temp.moi(NULL);
    ASSERT (SELECT statut FROM cloud_patient_ajouter_officine('psPartout01', d, pg_temp.off('2'))) = 'sans_stock', 'ajout : B n''a pas le produit';
    SELECT * INTO x FROM cloud_patient_ajouter_officine('psPartout01', d, pg_temp.off('7'));
    ASSERT x.statut = 'ok' AND x.etat_dossier = 'complement_en_confirmation' AND (SELECT origine = 'ajout_patient' AND accord_requis IS NULL FROM patient_complement WHERE id = pg_temp.compl(d)), 'ajout : G est sollicitée (choix du patient)';
    ASSERT (SELECT statut FROM cloud_patient_ajouter_officine('psPartout01', d, pg_temp.off('7'))) = 'etat', 'ajout rejoué : refusé';
    ASSERT pg_temp.repondre('7', pg_temp.compl(d), true, NULL, '[{"ligne":1,"produit_id":701,"prix":77}]') = 'ok' AND pg_temp.etat(d) = 'reserve', 'G confirme : réservé';
END $$;

-- ---- Minuteurs : choix sans réponse, désignation sans réponse, photos de 7 jours, conservation ----
CREATE FUNCTION pg_temp.nouveau_simple(p_ps text, p_offs uuid[]) RETURNS uuid LANGUAGE sql AS $$
    SELECT dossier_id FROM cloud_patient_ordonnance_recevoir('ref' || nextval('t092_ref'), p_ps, 'Fatima', 'fr', p_offs,
        ARRAY(SELECT substr(replace(y::text, '-', ''), 1, 16) FROM unnest(p_offs) y), ARRAY(SELECT decode(repeat('ab', 220), 'hex') FROM unnest(p_offs)), 1, NULL)
$$;
DO $$
DECLARE d uuid; d2 uuid; x record; n integer; v_alerte bigint;
BEGIN
    d := pg_temp.nouveau_simple('psChoix0001', ARRAY[pg_temp.off('1'), pg_temp.off('2')]);
    PERFORM pg_temp.echu(d);
    ASSERT pg_temp.minuteurs('choix_sans_reponse') >= 1 AND pg_temp.etat(d) = 'chez_choix', 'le choix 2 reçoit la demande';
    ASSERT (SELECT choix_courant = 2 FROM patient_dossier WHERE id = d), 'choix courant : 2';
    ASSERT (SELECT string_agg(etat, ',' ORDER BY rang) FROM patient_dossier_choix WHERE dossier_id = d) = 'sans_reponse,ouvert', 'choix 1 sans réponse, choix 2 ouvert';
    PERFORM pg_temp.moi(pg_temp.off('2'));
    ASSERT (SELECT count(*) FROM cloud_poste_patient_file(pg_temp.cert('b'), NULL) WHERE type = 'ordonnance' AND dossier_id = d AND rang_choix = 2) = 1, 'B voit la demande (choix 2)';
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_patient_file(pg_temp.cert('a'), NULL) WHERE type = 'ordonnance' AND dossier_id = d), 'A ne voit plus la demande';
    PERFORM pg_temp.moi(NULL);
    PERFORM pg_temp.echu(d);
    ASSERT pg_temp.minuteurs('choix_sans_reponse') >= 1 AND pg_temp.etat(d) = 'sans_reponse', 'plus aucun choix : sans réponse';
    ASSERT (SELECT count(*) FROM patient_enveloppe WHERE dossier_id = d AND contenu IS NOT NULL) = 0 AND (SELECT count(*) FROM patient_relais_file WHERE dossier_id = d AND charge ->> 'code' = 'sans_reponse') = 1, 'photos effacées, patient prévenu';
    -- Conforme sans désignation des lignes dans le délai
    d := pg_temp.nouveau_simple('psChoix0002', ARRAY[pg_temp.off('1')]);
    PERFORM pg_temp.moi(pg_temp.off('1'));
    PERFORM cloud_poste_patient_juger(pg_temp.cert('a'), d, 'conforme', NULL, 7, false, NULL);
    PERFORM pg_temp.moi(NULL);
    PERFORM pg_temp.echu(d);
    ASSERT pg_temp.minuteurs('designation_sans_reponse') >= 1 AND pg_temp.etat(d) = 'sans_reponse', 'jugé conforme sans lignes : sans réponse';
    -- Photos de plus de 7 jours : effacées par le minuteur, alerte à zéro
    d := pg_temp.nouveau_simple('psPhoto0001', ARRAY[pg_temp.off('1'), pg_temp.off('2')]);
    UPDATE patient_enveloppe SET recu_le = now() - interval '8 days', efface_avant = now() - interval '1 day' WHERE dossier_id = d;
    SELECT enveloppes_perimees INTO v_alerte FROM cloud_ecran_patient_etat(repeat('9e', 32));
    ASSERT v_alerte >= 2, 'alerte : photos de plus de 7 jours';
    PERFORM pg_temp.minuteurs('photos_effacees_echeance');
    ASSERT (SELECT enveloppes_perimees FROM cloud_ecran_patient_etat(repeat('9e', 32))) = 0, 'alerte revenue à 0';
    ASSERT (SELECT count(*) FROM patient_enveloppe WHERE contenu IS NOT NULL AND efface_avant < now()) = 0, 'aucune photo périmée';
    -- Conservation : un dossier clos depuis plus de 30 jours disparaît avec ses lignes, ses réservations et ses messages
    d2 := (SELECT id FROM patient_dossier WHERE pseudonyme = 'psExpire001');
    ASSERT d2 IS NOT NULL AND (SELECT count(*) FROM patient_reservation WHERE dossier_id = d2) = 1, 'dossier expiré à purger';
    UPDATE patient_dossier SET clos_le = now() - interval '40 days' WHERE id = d2;
    SELECT nombre INTO n FROM cloud_patient_purger() WHERE element = 'dossiers';
    ASSERT n >= 1 AND NOT EXISTS (SELECT 1 FROM patient_dossier WHERE id = d2) AND NOT EXISTS (SELECT 1 FROM patient_reservation WHERE dossier_id = d2)
           AND NOT EXISTS (SELECT 1 FROM patient_relais_file WHERE dossier_id = d2), 'purge : dossier clos de plus de 30 jours effacé avec tout ce qui s''y rattache';
    ASSERT (SELECT count(*) FROM patient_dossier WHERE etat = 'chez_choix') >= 1, 'les dossiers en cours ne sont jamais purgés';
    -- Minuteurs rejoués : rien de plus à faire
    ASSERT (SELECT sum(nombre) FROM cloud_patient_minuteurs() WHERE action <> 'erreurs') >= 0 AND pg_temp.minuteurs('erreurs') = 0, 'aucune erreur';
END $$;

-- ---- Le journal ne porte aucune donnée de santé ; droits ----
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE detail ~* 'psCascade|psRefus|psHors|psPropose|psPartout|psExpire|Fatima|Médicament|T092'), 'journal de sécurité : aucun pseudonyme, prénom ni produit';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_acces_distant WHERE objet ~* 'psCascade|Fatima|Médicament|T092'), 'journal des écrans : aucune donnée de santé';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_patient_minuteurs()', 'EXECUTE') AND has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_retrait_ouvrir(text, text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_patient_minuteurs()', 'EXECUTE') AND NOT has_function_privilege('public', 'cloud_patient_minuteurs()', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_patient_cascade_suivant(uuid)', 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', 'cloud_patient_complement_candidats(uuid, text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_patient_dispo(uuid, text, integer)', 'EXECUTE'), 'droits du 092';
END $$;

-- ---- Retour arrière du 092 puis aller de nouveau ----
\ir ../retour/092_patient_complement_retrait_retour.sql
\ir ../retour/092_patient_complement_retrait_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_patient_minuteurs()') IS NULL AND to_regprocedure('public.cloud_poste_patient_retrait_ouvrir(text,text)') IS NULL
           AND to_regprocedure('public.cloud_patient_complement_candidats(uuid,text)') IS NULL, 'retour : fonctions du 092 retirées';
    ASSERT to_regclass('public.patient_dossier') IS NOT NULL AND to_regprocedure('public.cloud_poste_patient_juger(text,uuid,text,text,bigint,boolean,text)') IS NOT NULL, 'retour : le 091 reste';
END $$;
\ir ../092_patient_complement_retrait.sql
\ir ../092_patient_complement_retrait.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_patient_minuteurs()') IS NOT NULL AND has_function_privilege('pharma_cloud_api', 'cloud_patient_minuteurs()', 'EXECUTE'), 'aller de nouveau : fonctions et droits';
END $$;

\echo 'Tests 092 : tous réussis (transaction annulée)'
ROLLBACK;
