-- Tests du 101 (transaction annulée) : fenêtre, officine étrangère, états, auteur et employé rendus, droits, rejeu et retour arrière.
BEGIN;
\ir ../101_patient_reservations_terminees.sql
\ir ../101_patient_reservations_terminees.sql
CREATE FUNCTION pg_temp.off(p_n text) RETURNS uuid LANGUAGE sql IMMUTABLE AS $$ SELECT ('b0000000-0000-0000-0000-00000001010' || p_n)::uuid $$;
CREATE FUNCTION pg_temp.cert(p_n text) RETURNS text LANGUAGE sql IMMUTABLE AS $$ SELECT repeat(p_n, 63) || '1' $$;
-- Appel comme le fait l'API : l'officine courante est posée d'après le certificat (comme DansOfficineAsync)
CREATE FUNCTION pg_temp.term(p_c text, p_d timestamptz DEFAULT NULL) RETURNS TABLE (reservation_id uuid, dossier_id uuid, etat text, fin_auteur text, fin_employe bigint, fin_le timestamptz)
LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', COALESCE((SELECT officine_id::text FROM certificat WHERE empreinte = p_c), ''), true);
    RETURN QUERY SELECT * FROM cloud_poste_patient_reservations_terminees(p_c, p_d);
END $$;
INSERT INTO officine (id, libelle) SELECT pg_temp.off(n), 'Essai 101 ' || n FROM unnest(ARRAY['1', '2']) n;
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
SELECT pg_temp.cert(x.n), pg_temp.off(x.n), 'principal', '101' || x.n, now() + interval '1 year' FROM (VALUES ('1'), ('2')) x(n);
DO $t$
DECLARE o1 uuid := pg_temp.off('1'); o2 uuid := pg_temp.off('2'); d uuid; r uuid; n integer; x record; c1 text := pg_temp.cert('1'); c2 text := pg_temp.cert('2');
BEGIN
    -- Une réservation par dossier et par officine : un dossier par cas
    CREATE TEMP TABLE t101 (nom text PRIMARY KEY, id uuid) ON COMMIT DROP;
    FOREACH n IN ARRAY ARRAY[1, 2, 3, 4, 5, 6, 7] LOOP
        INSERT INTO patient_dossier (ref_externe, pseudonyme, prenom, nb_choix, avertissement_version, efface_avant)
        VALUES ('essai101-' || n, 'essai101pseudo' || n, 'Essai', 1, 1, now() + interval '1 day') RETURNING id INTO d;
        INSERT INTO patient_reservation (dossier_id, officine_id, role, code_hmac, expire_le)
        VALUES (d, CASE WHEN n = 7 THEN o2 ELSE o1 END, 'principale', sha256(convert_to(gen_random_uuid()::text, 'UTF8')), now() + interval '1 hour') RETURNING id INTO r;
        INSERT INTO t101 VALUES ((ARRAY['active', 'employe', 'echeance', 'signalement', 'patient', 'ancienne', 'autre_officine'])[n], r);
    END LOOP;
    UPDATE patient_reservation SET etat = 'annulee', motif_fin = 'non_retiree', fin_auteur = 'employe', fin_employe = 5, fin_le = now() - interval '1 hour' WHERE id = (SELECT id FROM t101 WHERE nom = 'employe');
    UPDATE patient_reservation SET etat = 'expiree', motif_fin = 'non_retiree', fin_auteur = 'echeance', fin_le = now() - interval '2 hours' WHERE id = (SELECT id FROM t101 WHERE nom = 'echeance');
    UPDATE patient_reservation SET etat = 'annulee', fin_auteur = 'signalement', fin_employe = 9, fin_le = now() - interval '3 hours' WHERE id = (SELECT id FROM t101 WHERE nom = 'signalement');
    UPDATE patient_reservation SET etat = 'annulee', fin_auteur = 'patient', fin_le = now() - interval '4 hours' WHERE id = (SELECT id FROM t101 WHERE nom = 'patient');
    UPDATE patient_reservation SET etat = 'annulee', fin_auteur = 'patient', fin_le = now() - interval '20 days' WHERE id = (SELECT id FROM t101 WHERE nom = 'ancienne');
    UPDATE patient_reservation SET etat = 'annulee', fin_auteur = 'patient', fin_le = now() - interval '1 hour' WHERE id = (SELECT id FROM t101 WHERE nom = 'autre_officine');

    -- Fenêtre par défaut (8 jours) : 4 terminées de l'officine 1 ; ni l'active, ni l'ancienne (20 jours), ni l'autre officine
    SELECT count(*) INTO n FROM pg_temp.term(c1);
    IF n <> 4 THEN RAISE EXCEPTION '101 : % réservations terminées rendues (attendu 4)', n; END IF;
    IF EXISTS (SELECT 1 FROM pg_temp.term(c1) f JOIN t101 t ON t.id = f.reservation_id WHERE t.nom IN ('active', 'ancienne', 'autre_officine')) THEN
        RAISE EXCEPTION '101 : réservation active, ancienne ou d''une autre officine rendue'; END IF;
    -- Auteur, employé, état exacts
    FOR x IN SELECT t.nom, f.* FROM pg_temp.term(c1) f JOIN t101 t ON t.id = f.reservation_id LOOP
        IF x.nom = 'employe' AND (x.etat <> 'annulee' OR x.fin_auteur <> 'employe' OR x.fin_employe <> 5) THEN RAISE EXCEPTION '101 : employé mal rendu'; END IF;
        IF x.nom = 'echeance' AND (x.etat <> 'expiree' OR x.fin_auteur <> 'echeance' OR x.fin_employe IS NOT NULL) THEN RAISE EXCEPTION '101 : échéance mal rendue'; END IF;
        IF x.nom = 'signalement' AND (x.fin_auteur <> 'signalement' OR x.fin_employe <> 9) THEN RAISE EXCEPTION '101 : signalement mal rendu'; END IF;
        IF x.nom = 'patient' AND (x.fin_auteur <> 'patient' OR x.fin_employe IS NOT NULL) THEN RAISE EXCEPTION '101 : patient mal rendu'; END IF;
    END LOOP;
    -- Ordre rendu par la fonction : les plus récentes d'abord (rang d'apparition de WITH ORDINALITY, sans retrier les lignes)
    IF (SELECT array_agg(t.nom ORDER BY f.rang) FROM pg_temp.term(c1) WITH ORDINALITY AS f(reservation_id, dossier_id, etat, fin_auteur, fin_employe, fin_le, rang)
        JOIN t101 t ON t.id = f.reservation_id) <> ARRAY['employe', 'echeance', 'signalement', 'patient'] THEN
        RAISE EXCEPTION '101 : ordre inattendu (les plus récentes d''abord attendu)'; END IF;
    -- Fenêtre explicite : 25 jours en arrière rend aussi l'ancienne
    SELECT count(*) INTO n FROM pg_temp.term(c1, now() - interval '25 days');
    IF n <> 5 THEN RAISE EXCEPTION '101 : fenêtre de 25 jours : % (attendu 5)', n; END IF;
    -- Fenêtre trop large ou date dans le futur : 22023
    BEGIN PERFORM * FROM pg_temp.term(c1, now() - interval '40 days'); RAISE EXCEPTION '101 : 40 jours acceptés';
    EXCEPTION WHEN SQLSTATE '22023' THEN NULL; END;
    BEGIN PERFORM * FROM pg_temp.term(c1, now() + interval '3 days'); RAISE EXCEPTION '101 : date future acceptée';
    EXCEPTION WHEN SQLSTATE '22023' THEN NULL; END;
    -- L'autre officine ne voit que la sienne
    SELECT count(*) INTO n FROM pg_temp.term(c2);
    IF n <> 1 THEN RAISE EXCEPTION '101 : officine 2 : % (attendu 1)', n; END IF;
    -- Certificat inconnu : refus
    BEGIN PERFORM * FROM pg_temp.term(repeat('z', 64)); RAISE EXCEPTION '101 : certificat inconnu accepté';
    EXCEPTION WHEN OTHERS THEN IF SQLERRM LIKE '101 :%' THEN RAISE; END IF; END;
    -- Aucune colonne personnelle dans le retour
    IF EXISTS (SELECT 1 FROM unnest(ARRAY['prenom', 'code', 'photo', 'pseudonyme', 'prix', 'ligne']) c WHERE c = ANY (SELECT a.attname FROM pg_proc p CROSS JOIN LATERAL unnest(p.proargnames) a(attname)
               WHERE p.proname = 'cloud_poste_patient_reservations_terminees')) THEN RAISE EXCEPTION '101 : donnée personnelle dans le retour'; END IF;
    -- Droits et search_path
    IF NOT has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_reservations_terminees(text,timestamptz)', 'EXECUTE') THEN RAISE EXCEPTION '101 : api sans droit'; END IF;
    IF has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_patient_reservations_terminees(text,timestamptz)', 'EXECUTE') THEN RAISE EXCEPTION '101 : écrans avec droit'; END IF;
    IF NOT (SELECT prosecdef AND proconfig @> ARRAY['search_path=public, pg_temp'] FROM pg_proc WHERE proname = 'cloud_poste_patient_reservations_terminees') THEN RAISE EXCEPTION '101 : search_path non fixé'; END IF;
END $t$;
-- Retour arrière : la fonction disparaît, rien d'autre
\ir ../retour/101_patient_reservations_terminees_retour.sql
DO $t$ BEGIN IF to_regprocedure('cloud_poste_patient_reservations_terminees(text,timestamptz)') IS NOT NULL THEN RAISE EXCEPTION '101 retour : fonction encore présente'; END IF; END $t$;
\echo 'Tests 101 : tous réussis (transaction annulée)'
ROLLBACK;
