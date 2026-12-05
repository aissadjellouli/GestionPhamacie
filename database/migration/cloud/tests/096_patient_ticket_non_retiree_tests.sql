-- =====================================================================
-- Tests du script 096 (Tracodex Qarib : ticket de préparation, annulation sans encaissement, réservations non retirées) et de son retour, en transaction
-- ANNULÉE, sur une base où les scripts centraux jusqu'au 096 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/096_patient_ticket_non_retiree_tests.sql
-- Fin du code gardée (4 caractères, vidée à la fin de la réservation), réservations actives du poste, annulation par le pharmacien (motif, code invalidé,
-- dossier annulé, patient prévenu, journal sans donnée du patient), compteur séparé des refus (rappel au 3e, suspension au 5e, période), échéance = même motif,
-- ordonnance refusée pendant la suspension, réglages de l'éditeur (bornes), conservation, droits, retour arrière puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE SEQUENCE t096_n;
CREATE SEQUENCE t096_ref;
CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.moi(p_off uuid) RETURNS void LANGUAGE sql AS $$ SELECT set_config('app.officine_id', coalesce(p_off::text, ''), true) $$;
CREATE FUNCTION pg_temp.off(p_n text) RETURNS uuid LANGUAGE sql IMMUTABLE AS $$ SELECT ('b0000000-0000-0000-0000-00000000960' || p_n)::uuid $$;
CREATE FUNCTION pg_temp.cert(p_n text) RETURNS text LANGUAGE sql IMMUTABLE AS $$ SELECT repeat(p_n, 63) || '6' $$;
CREATE FUNCTION pg_temp.adh(p_off uuid, p_commune int, p_wilaya text, p_nom text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO patient_reglage (officine_id, id, sync_epoque, sync_numero, active, delai_retrait_minutes, reserve_boites, accord, charte_version, charte_empreinte, accord_le, modifie_le)
    VALUES (p_off, 1, 1, nextval('t096_n'), true, 1440, 0, true, 1, repeat('a', 64), now(), now());
    INSERT INTO patient_cle (officine_id, cle_id, sync_epoque, sync_numero, cle_publique, version, cree_le)
    VALUES (p_off, substr(replace(p_off::text, '-', ''), 1, 16), 1, nextval('t096_n'), repeat('A', 87), 1, now());
    INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES (p_off, 1, 5, now());
    PERFORM set_config('app.officine_id', '', true);
    INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse)
    SELECT p_off, p_nom, '021000000', p_wilaya, c.nom, c.id, '5 rue d''essai' FROM ref_commune c WHERE c.id = p_commune;
END $$;
CREATE FUNCTION pg_temp.produit(p_off uuid, p_id bigint, p_num text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement) VALUES (p_off, p_id, 1, nextval('t096_n'), p_num);
    PERFORM set_config('app.officine_id', '', true);
END $$;
-- Dossier chez A seulement, jugé conforme, une ligne disponible chez A (produit 200) : une réservation chez A, son code est rendu dans la file du relais
CREATE FUNCTION pg_temp.dossier(p_ps text) RETURNS uuid LANGUAGE plpgsql AS $$
DECLARE d uuid; v_offs uuid[] := ARRAY[pg_temp.off('1')]; s text;
BEGIN
    PERFORM pg_temp.moi(NULL);
    SELECT dossier_id INTO d FROM cloud_patient_ordonnance_recevoir('ref' || nextval('t096_ref'), p_ps, 'Fatima', 'fr', v_offs,
        ARRAY(SELECT substr(replace(y::text, '-', ''), 1, 16) FROM unnest(v_offs) y), ARRAY(SELECT decode(repeat('ab', 220), 'hex') FROM unnest(v_offs)), 1, NULL);
    ASSERT d IS NOT NULL, 'dossier reçu';
    PERFORM pg_temp.moi(pg_temp.off('1'));
    SELECT statut INTO s FROM cloud_poste_patient_juger(pg_temp.cert('a'), d, 'conforme', NULL, 7, false, NULL);
    ASSERT s = 'ok', 'conforme';
    SELECT statut INTO s FROM cloud_poste_patient_designer_lignes(pg_temp.cert('a'), d, '[{"libelle":"Médicament A","quantite":2,"produit_id":200,"disponible":true,"prix":100}]'::jsonb, 7);
    ASSERT s = 'ok', 'lignes désignées';
    PERFORM pg_temp.moi(NULL);
    RETURN d;
END $$;

-- ---- Fixtures : A (officine 1, a le produit 200) et B (officine 2), service ouvert ----
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e961', 'Éditeur 0961', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e961@exemple.invalid', 'tests 096');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('96', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'editeur.e961';
INSERT INTO officine (id, libelle) SELECT pg_temp.off(n), 'Essai 0961 ' || n FROM unnest(ARRAY['1', '2']) n;
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
SELECT pg_temp.cert(x.l), pg_temp.off(x.n), 'principal', '96' || x.n, now() + interval '1 year' FROM (VALUES ('1', 'a'), ('2', 'b')) x(n, l);
DO $$ BEGIN
    PERFORM pg_temp.adh(pg_temp.off('1'), 557, '16', 'Pharmacie 0961 A');
    PERFORM pg_temp.adh(pg_temp.off('2'), 565, '16', 'Pharmacie 0961 B');
    PERFORM pg_temp.produit(pg_temp.off('1'), 200, 'T0960');
END $$;
DO $$ DECLARE e text := repeat('96', 32); s text; BEGIN
    -- Base neuve : charte 1 publiée puis service ouvert ; base déjà utilisée (essais) : la charte et l'ouverture existantes sont gardées
    IF NOT EXISTS (SELECT 1 FROM patient_charte) THEN
        s := pg_temp.code_action(e);
        ASSERT (SELECT version FROM cloud_ecran_patient_charte_publier(e, repeat('a', 30), repeat('b', 30), repeat('c', 30), true, s)) = 1, 'charte';
    END IF;
    IF NOT cloud_patient_ouvert() THEN
        s := pg_temp.code_action(e);
        ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, s)) = 'ok', 'service ouvert';
    END IF;
END $$;


-- Réception directe d'une ordonnance chez A (pour les essais de suspension)
CREATE FUNCTION pg_temp.recevoir_off1(p_ref text, p_ps text) RETURNS TABLE (statut text, dossier_id uuid) LANGUAGE plpgsql AS $$
DECLARE v_offs uuid[] := ARRAY[pg_temp.off('1')];
BEGIN
    PERFORM pg_temp.moi(NULL);
    RETURN QUERY SELECT * FROM cloud_patient_ordonnance_recevoir(p_ref, p_ps, 'Fatima', 'fr', v_offs,
        ARRAY(SELECT substr(replace(y::text, '-', ''), 1, 16) FROM unnest(v_offs) y), ARRAY(SELECT decode(repeat('ab', 220), 'hex') FROM unnest(v_offs)), 1, NULL);
END $$;

-- ---- Fin du code et réservations actives du poste ----
DO $$
DECLARE d uuid; c1 text; r1 uuid; x record; ca text := pg_temp.cert('a'); cb text := pg_temp.cert('b');
BEGIN
    d := pg_temp.dossier('psTicket0001');
    SELECT charge ->> 'code' INTO c1 FROM patient_relais_file WHERE dossier_id = d AND type = 'code';
    SELECT id INTO r1 FROM patient_reservation WHERE dossier_id = d AND officine_id = pg_temp.off('1');
    ASSERT length(c1) = 8 AND (SELECT code_fin FROM patient_reservation WHERE id = r1) = right(c1, 4), 'fin du code : les 4 derniers caractères du code remis au patient';
    ASSERT NOT EXISTS (SELECT 1 FROM patient_reservation WHERE code_fin = c1), 'le code complet n''est pas gardé en clair';

    PERFORM pg_temp.moi(pg_temp.off('1'));
    SELECT count(*) AS n, min(prenom) AS prenom, min(code_fin) AS fin, min(role) AS role, min(produit_id) AS produit, min(quantite) AS qte, min(prix) AS prix INTO x
        FROM cloud_poste_patient_reservations(ca, d) WHERE statut = 'ok';
    ASSERT x.n = 1 AND x.prenom = 'Fatima' AND x.fin = right(c1, 4) AND x.role = 'principale' AND x.produit = 200 AND x.qte = 2 AND x.prix = 100, 'réservation active : prénom, fin du code, ligne et prix annoncé';
    -- Sans dossier : toutes les réservations actives de l'officine, avec leur dossier
    ASSERT EXISTS (SELECT 1 FROM cloud_poste_patient_reservations(ca) WHERE dossier_id = d AND reservation_id = r1), 'sans dossier : toutes les réservations actives de l''officine';
    ASSERT (SELECT dossier_id FROM cloud_poste_patient_reservations(ca, d) WHERE statut = 'ok' LIMIT 1) = d, 'le dossier est rendu avec la réservation';
    PERFORM pg_temp.moi(pg_temp.off('2'));
    ASSERT (SELECT statut FROM cloud_poste_patient_reservations(cb, d)) = 'aucune', 'une autre officine ne voit rien';
    ASSERT (SELECT count(*) FROM cloud_poste_patient_reservations(cb, d)) = 1, 'une seule ligne « aucune »';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_patient_reservations(cb) WHERE dossier_id = d), 'sans dossier : une autre officine ne voit pas les réservations de A';

    -- Retirée : la fin du code est vidée
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_consommer(ca, r1, 'ticket-96', 7)) = 'ok', 'encaissement';
    ASSERT (SELECT code_fin FROM patient_reservation WHERE id = r1) IS NULL, 'fin du code vidée après le retrait';
    ASSERT (SELECT statut FROM cloud_poste_patient_reservations(ca, d)) = 'aucune', 'plus de réservation active après le retrait';
    ASSERT (SELECT statut FROM cloud_poste_patient_reservation_annuler(ca, r1, 7)) = 'deja_retiree', 'une réservation retirée ne s''annule pas';
    PERFORM pg_temp.moi(NULL);
END $$;

-- ---- Annulation par le pharmacien : le patient n'est pas venu ----
DO $$
DECLARE d uuid; c1 text; r1 uuid; x record; ca text := pg_temp.cert('a'); cb text := pg_temp.cert('b'); v_j int;
BEGIN
    d := pg_temp.dossier('psAnnule0001');
    SELECT charge ->> 'code' INTO c1 FROM patient_relais_file WHERE dossier_id = d AND type = 'code';
    SELECT id INTO r1 FROM patient_reservation WHERE dossier_id = d AND officine_id = pg_temp.off('1');
    SELECT count(*) INTO v_j FROM journal_securite WHERE evenement = 'patient_reservation_annulee';

    PERFORM pg_temp.moi(pg_temp.off('2'));
    ASSERT (SELECT statut FROM cloud_poste_patient_reservation_annuler(cb, r1, 7)) = 'inconnu', 'une autre officine ne peut pas annuler';
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT statut FROM cloud_poste_patient_reservation_annuler(ca, r1, 0)) = 'format', 'employé invalide : format';
    ASSERT (SELECT statut FROM cloud_poste_patient_reservation_annuler(ca, NULL, 7)) = 'format', 'réservation absente : format';
    ASSERT (SELECT etat FROM patient_reservation WHERE id = r1) = 'active', 'rien n''a changé après les refus';

    SELECT * INTO x FROM cloud_poste_patient_reservation_annuler(ca, r1, 7);
    ASSERT x.statut = 'ok' AND x.etat_dossier = 'annule' AND x.suite = 'aucune', 'annulation : dossier annulé, aucune suite au premier non retiré';
    ASSERT (SELECT etat = 'annulee' AND motif_fin = 'non_retiree' AND code_fin IS NULL FROM patient_reservation WHERE id = r1), 'réservation annulée, motif non_retiree, fin du code vidée';
    ASSERT (SELECT etat = 'annule' AND motif_fin = 'non_retiree' AND clos_le IS NOT NULL FROM patient_dossier WHERE id = d), 'dossier annulé avec le motif non_retiree';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(ca, c1)) = 'annulee', 'code invalidé : retrait refusé « annulée »';
    ASSERT (SELECT statut FROM cloud_poste_patient_reservation_annuler(ca, r1, 7)) = 'annulee', 'deuxième annulation : déjà annulée';
    ASSERT (SELECT statut FROM cloud_poste_patient_reservations(ca, d)) = 'aucune', 'plus rien d''actif';
    ASSERT (SELECT count(*) FROM patient_non_retiree_compte WHERE pseudonyme = 'psAnnule0001') = 1, 'une non retirée comptée';
    ASSERT (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = 'psAnnule0001') = 0, 'jamais comptée parmi les refus d''ordonnance';
    -- Patient prévenu : message « non_retiree » et nouvel état du dossier dans la file du relais
    ASSERT (SELECT count(*) FROM patient_relais_file WHERE dossier_id = d AND type = 'message' AND charge ->> 'code' = 'non_retiree' AND charge ->> 'suite' = 'aucune') = 1, 'patient prévenu';
    ASSERT (SELECT cloud_patient_relais_vue(d) ->> 'motif') = 'non_retiree' AND (SELECT cloud_patient_relais_vue(d) ->> 'etat') = 'annule', 'vue du dossier : annulé, non retirée';
    -- Journal : événement sans donnée du patient, sans code, sans dossier
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'patient_reservation_annulee') = v_j + 1, 'journal : une ligne';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'patient_reservation_annulee' AND (detail ~* 'psAnnule|Fatima|Médicament' OR detail LIKE '%' || c1 || '%' OR detail LIKE '%' || d::text || '%')),
        'journal : ni pseudonyme, ni prénom, ni produit, ni code, ni dossier';
    PERFORM pg_temp.moi(NULL);
END $$;

-- ---- Compteur : rappel au 3e, suspension au 5e sur la période de 30 jours, séparé des refus ----
DO $$
DECLARE d uuid; r uuid; x record; i int; ca text := pg_temp.cert('a'); ps text := 'psCompteur01'; fin1 timestamptz;
BEGIN
    FOR i IN 1..5 LOOP
        IF i = 5 THEN
            -- une trace de plus de 30 jours ne compte plus : à la 5e annulation il n'y en a que 4 sur la période
            UPDATE patient_non_retiree_compte SET le = now() - interval '40 days' WHERE id = (SELECT min(id) FROM patient_non_retiree_compte WHERE pseudonyme = ps);
        END IF;
        d := pg_temp.dossier(ps);
        SELECT id INTO r FROM patient_reservation WHERE dossier_id = d;
        PERFORM pg_temp.moi(pg_temp.off('1'));
        SELECT * INTO x FROM cloud_poste_patient_reservation_annuler(ca, r, 7);
        PERFORM pg_temp.moi(NULL);
        ASSERT x.statut = 'ok', 'annulation ' || i;
        IF i IN (1, 2) THEN ASSERT x.suite = 'aucune', 'pas de suite avant le 3e (' || i || ')'; END IF;
        IF i IN (3, 4, 5) THEN ASSERT x.suite = 'rappel', 'rappel à l''ordre dès le 3e sur la période (' || i || ')'; END IF;
    END LOOP;
    ASSERT (SELECT count(*) FROM patient_sanction WHERE pseudonyme = ps AND type = 'suspension_reservations') = 0, 'pas de suspension à 4 sur la période';
    ASSERT (SELECT (charge ->> 'restants')::int FROM patient_relais_file WHERE pseudonyme = ps AND charge ->> 'code' = 'non_retiree' AND charge ->> 'suite' = 'rappel' ORDER BY id DESC LIMIT 1) = 1,
        'rappel : une réservation de plus avant la suspension';

    -- 5 sur la période : suspension des réservations
    d := pg_temp.dossier(ps);
    SELECT id INTO r FROM patient_reservation WHERE dossier_id = d;
    PERFORM pg_temp.moi(pg_temp.off('1'));
    SELECT * INTO x FROM cloud_poste_patient_reservation_annuler(ca, r, 7);
    PERFORM pg_temp.moi(NULL);
    ASSERT x.suite = 'suspension', 'suspension des réservations au 5e sur la période';
    SELECT fin INTO fin1 FROM patient_sanction WHERE pseudonyme = ps AND type = 'suspension_reservations';
    ASSERT fin1 BETWEEN now() + interval '29 days 23 hours' AND now() + interval '30 days 1 hour', 'suspension : 30 jours par défaut';
    ASSERT (SELECT charge ->> 'suite' = 'suspension' AND (charge ->> 'fin')::timestamptz = fin1 FROM patient_relais_file WHERE pseudonyme = ps AND charge ->> 'code' = 'non_retiree' ORDER BY id DESC LIMIT 1),
        'message de suspension avec sa fin';
    ASSERT (SELECT etat FROM cloud_patient_compte_etat(ps)) = 'ok', 'le compte reste ouvert (seules les réservations sont suspendues)';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_patient_sanction_active(ps) WHERE sanction_id IS NOT NULL), 'ni suspension de compte, ni clôture';
    ASSERT (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = ps) = 0, 'aucun refus d''ordonnance compté';

    -- Ordonnance refusée pendant la suspension ; autre patient non touché
    ASSERT (SELECT statut FROM pg_temp.recevoir_off1('r-susp96', ps)) = 'reservations_suspendues', 'ordonnance refusée pendant la suspension';
    ASSERT (SELECT statut FROM pg_temp.recevoir_off1('r-ok96', 'psAutre0001')) = 'ok', 'un autre patient n''est pas touché';
    -- Pas de deuxième sanction pendant la suspension (une échéance de plus)
    d := (SELECT dossier_id FROM pg_temp.recevoir_off1('r-ok96b', 'psAutre0001'));
    ASSERT (SELECT count(*) FROM patient_sanction WHERE pseudonyme = ps AND type = 'suspension_reservations') = 1, 'une seule suspension';
    -- Écran des sanctions de l'éditeur : la suspension des réservations est listée (les rappels restent derrière leur filtre)
    ASSERT EXISTS (SELECT 1 FROM cloud_ecran_patient_sanctions(repeat('96', 32), '', 1, 50) WHERE type_sanction = 'suspension_reservations'), 'écran des sanctions : suspension des réservations listée';
    ASSERT EXISTS (SELECT 1 FROM cloud_ecran_patient_sanctions(repeat('96', 32), 'suspension_reservations', 1, 50)), 'filtre par type';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_patient_sanctions(repeat('96', 32), '', 1, 50) WHERE type_sanction = 'rappel'), 'les rappels restent derrière leur filtre';
    -- Suspension échue : plus de refus
    UPDATE patient_sanction SET debut = now() - interval '31 days', fin = now() - interval '1 day' WHERE pseudonyme = ps AND type = 'suspension_reservations';
    ASSERT (SELECT statut FROM pg_temp.recevoir_off1('r-susp96b', ps)) = 'ok', 'suspension échue : ordonnance acceptée de nouveau';
END $$;

-- ---- Échéance d'une réservation : même motif « non_retiree », comptée ----
DO $$
DECLARE d uuid; r uuid; ps text := 'psEchu0001'; v_n int;
BEGIN
    d := pg_temp.dossier(ps);
    SELECT id INTO r FROM patient_reservation WHERE dossier_id = d;
    UPDATE patient_reservation SET expire_le = now() - interval '1 minute' WHERE id = r;
    ASSERT (SELECT code_fin FROM patient_reservation WHERE id = r) IS NOT NULL, 'fin du code encore là avant le minuteur';
    PERFORM cloud_patient_minuteurs();
    ASSERT (SELECT etat = 'expiree' AND motif_fin = 'non_retiree' AND code_fin IS NULL FROM patient_reservation WHERE id = r), 'réservation échue : motif non_retiree, fin du code vidée';
    ASSERT (SELECT etat = 'expire' AND motif_fin = 'non_retiree' FROM patient_dossier WHERE id = d), 'dossier expiré avec le motif non_retiree';
    ASSERT (SELECT count(*) FROM patient_non_retiree_compte WHERE pseudonyme = ps) = 1, 'échéance comptée comme une non retirée';
    ASSERT (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = ps) = 0, 'pas un refus d''ordonnance';
    ASSERT (SELECT count(*) FROM patient_relais_file WHERE dossier_id = d AND charge ->> 'code' = 'non_retiree') = 1, 'patient prévenu';
    SELECT count(*) INTO v_n FROM patient_non_retiree_compte WHERE pseudonyme = ps;
    PERFORM cloud_patient_minuteurs();
    ASSERT (SELECT count(*) FROM patient_non_retiree_compte WHERE pseudonyme = ps) = v_n, 'un second passage ne recompte pas';
    ASSERT (SELECT cloud_patient_relais_vue(d) ->> 'motif') = 'non_retiree' AND (SELECT cloud_patient_relais_vue(d) ->> 'etat') = 'expire', 'vue : expiré, non retirée';
END $$;

-- ---- Un retrait avant l'échéance ne compte pas ; une réservation retirée puis un complément échu ----
DO $$
DECLARE d uuid; r uuid; ps text := 'psRetire0001'; ca text := pg_temp.cert('a');
BEGIN
    d := pg_temp.dossier(ps);
    SELECT id INTO r FROM patient_reservation WHERE dossier_id = d;
    PERFORM pg_temp.moi(pg_temp.off('1'));
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_consommer(ca, r, 'ticket-96b', 7)) = 'ok', 'retrait';
    PERFORM pg_temp.moi(NULL);
    PERFORM cloud_patient_minuteurs();
    ASSERT (SELECT count(*) FROM patient_non_retiree_compte WHERE pseudonyme = ps) = 0, 'un retrait ne compte pas comme non retiré';
    ASSERT (SELECT etat FROM patient_dossier WHERE id = d) = 'retire', 'dossier retiré';
END $$;

-- ---- Réglages de l'éditeur ----
DO $$
DECLARE e text := repeat('96', 32); s text; g record;
BEGIN
    SELECT * INTO g FROM cloud_ecran_patient_etat(e);
    ASSERT g.non_retiree_seuil_rappel = 3 AND g.non_retiree_seuil_suspension = 5 AND g.non_retiree_periode_jours = 30 AND g.non_retiree_suspension_jours = 30, 'valeurs par défaut validées : 3, 5, 30 jours, 30 jours';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"non_retiree_seuil_rappel":2,"non_retiree_seuil_suspension":4,"non_retiree_periode_jours":60,"non_retiree_suspension_jours":15}'::jsonb, s)) = 'ok', 'réglage accepté';
    SELECT * INTO g FROM cloud_ecran_patient_etat(e);
    ASSERT g.non_retiree_seuil_rappel = 2 AND g.non_retiree_seuil_suspension = 4 AND g.non_retiree_periode_jours = 60 AND g.non_retiree_suspension_jours = 15, 'valeurs relues';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"non_retiree_seuil_rappel":4,"non_retiree_seuil_suspension":4}'::jsonb, s)) = 'bornes', 'la suspension doit venir après le rappel';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"non_retiree_periode_jours":0}'::jsonb, s)) = 'bornes', 'période hors bornes';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"non_retiree_suspension_jours":366}'::jsonb, s)) = 'bornes', 'durée hors bornes';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"non_retiree_seuil_rappel":2,"non_retiree_seuil_suspension":4,"non_retiree_periode_jours":60,"non_retiree_suspension_jours":15}'::jsonb, s)) = 'inchange', 'inchangé';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"non_retiree_seuil_rappel":"x"}'::jsonb, s)) = 'format', 'valeur illisible : format';
END $$;
-- Les seuils réglés s'appliquent : rappel dès la 2e
DO $$
DECLARE d uuid; r uuid; x record; ca text := pg_temp.cert('a'); i int;
BEGIN
    FOR i IN 1..2 LOOP
        d := pg_temp.dossier('psSeuils0001');
        SELECT id INTO r FROM patient_reservation WHERE dossier_id = d;
        PERFORM pg_temp.moi(pg_temp.off('1'));
        SELECT * INTO x FROM cloud_poste_patient_reservation_annuler(ca, r, 7);
        PERFORM pg_temp.moi(NULL);
    END LOOP;
    ASSERT x.suite = 'rappel', 'seuil de rappel réglé à 2 : rappel dès la 2e';
END $$;
DO $$
DECLARE e text := repeat('96', 32); s text;
BEGIN
    s := pg_temp.code_action(e);
    PERFORM cloud_ecran_patient_delais(e, '{"non_retiree_seuil_rappel":3,"non_retiree_seuil_suspension":5,"non_retiree_periode_jours":30,"non_retiree_suspension_jours":30}'::jsonb, s);
END $$;

-- ---- Conservation : traces hors période effacées ----
DO $$
DECLARE n bigint;
BEGIN
    INSERT INTO patient_non_retiree_compte (pseudonyme, le) VALUES ('psVieux0001', now() - interval '45 days'), ('psRecent001', now() - interval '2 days');
    SELECT nombre INTO n FROM cloud_patient_purger() WHERE element = 'non_retirees';
    ASSERT n >= 1, 'la purge compte les traces effacées';
    ASSERT NOT EXISTS (SELECT 1 FROM patient_non_retiree_compte WHERE pseudonyme = 'psVieux0001') AND EXISTS (SELECT 1 FROM patient_non_retiree_compte WHERE pseudonyme = 'psRecent001'),
        'trace hors période effacée, trace récente gardée';
END $$;

-- ---- Contraintes ----
DO $$
DECLARE refus boolean := false;
BEGIN
    BEGIN INSERT INTO patient_sanction (pseudonyme, type, debut) VALUES ('psContrainte1', 'suspension_reservations', now()); EXCEPTION WHEN check_violation THEN refus := true; END;
    ASSERT refus, 'une suspension des réservations a toujours une fin';
    refus := false;
    BEGIN UPDATE patient_reservation SET motif_fin = 'autre' WHERE id = (SELECT min(id::text)::uuid FROM patient_reservation); EXCEPTION WHEN check_violation THEN refus := true; END;
    ASSERT refus, 'motif_fin : « non_retiree » seulement, et seulement annulée ou échue';
END $$;

-- ---- Droits ----
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_reservations(text, uuid)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_reservation_annuler(text, uuid, bigint)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_poste_patient_reservations(text, uuid)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_poste_patient_reservation_annuler(text, uuid, bigint)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_patient_reservation_annuler(text, uuid, bigint)', 'EXECUTE'), 'droits des fonctions du poste';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_patient_non_retiree_enregistrer(text, uuid)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_patient_non_retiree_enregistrer(text, uuid)', 'EXECUTE'), 'le compteur est interne';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_patient_etat(text)', 'EXECUTE') AND NOT has_function_privilege('public', 'cloud_ecran_patient_etat(text)', 'EXECUTE'), 'droits de l''écran redonnés';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'patient_non_retiree_compte', 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', 'patient_non_retiree_compte', 'SELECT')
           AND NOT has_table_privilege('public', 'patient_non_retiree_compte', 'SELECT'), 'aucun droit direct sur le compteur';
    ASSERT (SELECT relrowsecurity FROM pg_class WHERE oid = 'public.patient_non_retiree_compte'::regclass), 'sécurité par ligne activée sur le compteur';
    ASSERT (SELECT bool_and(prosecdef) FROM pg_proc WHERE proname IN ('cloud_poste_patient_reservations', 'cloud_poste_patient_reservation_annuler', 'cloud_patient_non_retiree_enregistrer')), 'SECURITY DEFINER';
    ASSERT (SELECT bool_and('search_path=public, pg_temp' = ANY (proconfig)) FROM pg_proc WHERE proname IN ('cloud_poste_patient_reservations', 'cloud_poste_patient_reservation_annuler', 'cloud_patient_non_retiree_enregistrer')), 'search_path fixé';
END $$;

-- ---- Aller de nouveau (idempotent), retour arrière puis aller de nouveau ----
\ir ../096_patient_ticket_non_retiree.sql
\ir ../retour/096_patient_ticket_non_retiree_retour.sql
\ir ../retour/096_patient_ticket_non_retiree_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_poste_patient_reservation_annuler(text,uuid,bigint)') IS NULL AND to_regclass('public.patient_non_retiree_compte') IS NULL, 'retour : fonctions et table retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'patient_reservation' AND column_name IN ('code_fin', 'motif_fin'))
           AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'patient_reglage_editeur' AND column_name LIKE 'non_retiree%'), 'retour : colonnes retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM patient_dossier WHERE motif_fin = 'non_retiree') AND NOT EXISTS (SELECT 1 FROM patient_sanction WHERE type = 'suspension_reservations'), 'retour : motifs et suspensions effacés';
    ASSERT (SELECT prosrc LIKE '%UPDATE patient_reservation SET etat = ''expiree'' WHERE etat = ''active''%' FROM pg_proc WHERE oid = 'public.cloud_patient_minuteurs()'::regprocedure), 'retour : minuteurs du 092 remis';
    ASSERT (SELECT prosrc NOT LIKE '%reservations_suspendues%' FROM pg_proc WHERE proname = 'cloud_patient_ordonnance_recevoir'), 'retour : réception du 091 remise';
    ASSERT (SELECT prosrc NOT LIKE '%qarib.fin_%' FROM pg_proc WHERE proname = 'cloud_patient_code_tirer'), 'retour : tirage du code du 091 remis';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_patient_minuteurs()', 'EXECUTE') AND has_function_privilege('pharma_cloud_api', 'cloud_patient_ordonnance_recevoir(text, text, text, text, uuid[], text[], bytea[], integer, uuid)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_patient_etat(text)', 'EXECUTE') AND NOT has_function_privilege('public', 'cloud_ecran_patient_etat(text)', 'EXECUTE'), 'retour : droits gardés';
    ASSERT pg_get_function_result('public.cloud_ecran_patient_etat(text)'::regprocedure) NOT LIKE '%non_retiree%', 'retour : écran d''état recréé sans les colonnes du 096';
END $$;
\ir ../096_patient_ticket_non_retiree.sql
\ir ../096_patient_ticket_non_retiree.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_poste_patient_reservation_annuler(text,uuid,bigint)') IS NOT NULL AND to_regclass('public.patient_non_retiree_compte') IS NOT NULL, 'aller de nouveau : fonctions et table';
    ASSERT pg_get_function_result('public.cloud_ecran_patient_etat(text)'::regprocedure) LIKE '%non_retiree_seuil_rappel%', 'aller de nouveau : écran d''état à jour';
    ASSERT (SELECT prosrc LIKE '%reservations_suspendues%' FROM pg_proc WHERE proname = 'cloud_patient_ordonnance_recevoir'), 'aller de nouveau : réception du 096';
END $$;

\echo 'Tests 096 : tous réussis (transaction annulée)'
ROLLBACK;
