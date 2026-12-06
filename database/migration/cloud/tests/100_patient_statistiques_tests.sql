-- Tests du 100 (transaction annulée) : colonnes et contrainte de fin de réservation, auteur posé sur chaque chemin (déclencheur et fonctions),
-- compteurs exacts, survie à la purge des dossiers, reprise idempotente, purge 6 ans sous la porte, lecture (seuil k = 5 officines, wilaya code et nom,
-- période et grain contrôlés), droits et search_path. Les données de lecture sont datées de 2001-2002 : elles ne se mélangent pas aux données réelles.
-- Le parcours complet par certificat d'officine et jeton éditeur est vérifié par les tests C# (lots 3 et 4).
BEGIN;
\ir ../100_patient_statistiques.sql
CREATE TEMP TABLE t100_avant AS SELECT coalesce(sum(nombre), 0) AS n, coalesce(sum(montant), 0) AS m, count(*) AS l FROM patient_stat_jour;
\ir ../100_patient_statistiques.sql
DO $t$
DECLARE a record; b record;
BEGIN
    SELECT * INTO a FROM t100_avant;
    SELECT coalesce(sum(nombre), 0) AS n, coalesce(sum(montant), 0) AS m, count(*) AS l INTO b FROM patient_stat_jour;
    IF a.n <> b.n OR a.m <> b.m OR a.l <> b.l THEN RAISE EXCEPTION '100 : un second passage change les compteurs (reprise non idempotente)'; END IF;
END $t$;

-- ---- Structure, droits, search_path ----
DO $t$
DECLARE f text;
BEGIN
    IF (SELECT count(*) FROM information_schema.columns WHERE table_name = 'patient_reservation' AND column_name IN ('fin_auteur', 'fin_employe', 'fin_le')) <> 3 THEN
        RAISE EXCEPTION '100 : colonnes de fin absentes';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_patient_reservation_fin') THEN RAISE EXCEPTION '100 : contrainte de fin absente'; END IF;
    -- aucune colonne personnelle dans les compteurs
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'patient_stat_jour'
               AND column_name ~ '(pseudo|dossier|employe|utilisateur|reservation|prenom)') THEN RAISE EXCEPTION '100 : donnée personnelle dans patient_stat_jour'; END IF;
    FOREACH f IN ARRAY ARRAY['cloud_patient_stat_ajouter(uuid,text,text,bigint,numeric,timestamptz)', 'cloud_patient_reservation_fin()', 'cloud_patient_stat_reservation()',
        'cloud_patient_stat_reservation_ligne()', 'cloud_patient_stat_evenement()', 'cloud_patient_stat_lire(date,date,text,text)',
        'cloud_ecran_patient_statistiques(text,date,date,text,text)'] LOOP
        IF to_regprocedure(f) IS NULL THEN RAISE EXCEPTION '100 : fonction absente %', f; END IF;
        IF NOT (SELECT p.prosecdef AND EXISTS (SELECT 1 FROM unnest(p.proconfig) c WHERE c LIKE 'search_path=%') FROM pg_proc p WHERE p.oid = to_regprocedure(f)) THEN
            RAISE EXCEPTION '100 : % doit être SECURITY DEFINER avec search_path fixé', f;
        END IF;
    END LOOP;
    IF has_table_privilege('pharma_cloud_api', 'patient_stat_jour', 'SELECT') OR has_table_privilege('pharma_cloud_ecrans', 'patient_stat_jour', 'SELECT')
       OR has_table_privilege('pharma_cloud_etat', 'patient_stat_jour', 'SELECT') THEN RAISE EXCEPTION '100 : droit direct sur patient_stat_jour'; END IF;
    IF NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_patient_statistiques(text,date,date,text,text)', 'EXECUTE') THEN RAISE EXCEPTION '100 : écrans sans accès à la lecture'; END IF;
    IF has_function_privilege('pharma_cloud_api', 'cloud_ecran_patient_statistiques(text,date,date,text,text)', 'EXECUTE')
       OR has_function_privilege('pharma_cloud_ecrans', 'cloud_patient_stat_lire(date,date,text,text)', 'EXECUTE')
       OR has_function_privilege('pharma_cloud_api', 'cloud_patient_stat_ajouter(uuid,text,text,bigint,numeric,timestamptz)', 'EXECUTE') THEN RAISE EXCEPTION '100 : droit en trop'; END IF;
    -- auteur posé dans les chemins existants
    IF position('fin_auteur = ''employe''' IN pg_get_functiondef('cloud_poste_patient_reservation_annuler(text,uuid,bigint)'::regprocedure)) = 0
       OR position('fin_employe = p_employe' IN pg_get_functiondef('cloud_poste_patient_reservation_annuler(text,uuid,bigint)'::regprocedure)) = 0 THEN RAISE EXCEPTION '100 : annulation par l''officine sans auteur ni employé'; END IF;
    IF position('compte_supprime' IN pg_get_functiondef('cloud_patient_compte_supprimer(text)'::regprocedure)) = 0 THEN RAISE EXCEPTION '100 : compte supprimé sans auteur'; END IF;
    IF position('cloud.patient_fin_employe' IN pg_get_functiondef('cloud_poste_patient_signaler(text,uuid,text,text,bigint)'::regprocedure)) = 0 THEN RAISE EXCEPTION '100 : signalement sans employé'; END IF;
    IF position('annule_patient' IN pg_get_functiondef('cloud_patient_dossier_annuler(uuid,text,text,text)'::regprocedure)) = 0 THEN RAISE EXCEPTION '100 : dossier annulé sans auteur par défaut'; END IF;
    IF position('patient_stat_jour' IN pg_get_functiondef('cloud_patient_purger()'::regprocedure)) = 0 THEN RAISE EXCEPTION '100 : purge des compteurs absente'; END IF;
END $t$;

-- ---- Chemins de fin et compteurs (fixture : une officine, un dossier) ----
CREATE TEMP TABLE t100 (nom text PRIMARY KEY, id uuid);
DO $t$
DECLARE o uuid; d uuid; r uuid; v_nom text; x record; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date; v_nb bigint; v_mt numeric;
BEGIN
    INSERT INTO officine (libelle) VALUES ('Essai 100') RETURNING id INTO o;
    INSERT INTO reseau_officine (officine_id, nom, wilaya_code) VALUES (o, 'Essai 100', '16');
    INSERT INTO t100 VALUES ('officine', o);
    -- Une réservation par dossier et par officine (uq_patient_reservation_officine) : un dossier par chemin de fin
    FOREACH v_nom IN ARRAY ARRAY['patient', 'echeance', 'signalement', 'employe', 'retiree', 'inconnu'] LOOP
        INSERT INTO patient_dossier (ref_externe, pseudonyme, prenom, nb_choix, avertissement_version, efface_avant)
        VALUES ('essai100' || v_nom, 'essai100pseudo' || v_nom, 'Essai', 1, 1, now() + interval '1 day') RETURNING id INTO d;
        INSERT INTO patient_reservation (dossier_id, officine_id, role, code_hmac, expire_le)
        VALUES (d, o, 'principale', sha256(convert_to(gen_random_uuid()::text, 'UTF8')), now() + interval '1 hour') RETURNING id INTO r;
        INSERT INTO patient_reservation_ligne (reservation_id, ligne, produit_id, cle, quantite, prix_annonce) VALUES (r, 1, 1, 'essai', 2, 150.00);
        INSERT INTO t100 VALUES (v_nom, r);
    END LOOP;
    -- réservations créées : 6, montant annoncé 6 x 300
    SELECT nombre, montant INTO v_nb, v_mt FROM patient_stat_jour WHERE officine_id = o AND jour = v_jour AND indicateur = 'reservee';
    IF v_nb <> 6 OR v_mt <> 1800 THEN RAISE EXCEPTION '100 : réservées % / % (attendu 6 / 1800)', v_nb, v_mt; END IF;
    IF (SELECT wilaya_code FROM patient_stat_jour WHERE officine_id = o AND indicateur = 'reservee') IS DISTINCT FROM '16' THEN RAISE EXCEPTION '100 : wilaya de l''officine non copiée'; END IF;
    -- active : aucun auteur permis
    BEGIN
        UPDATE patient_reservation SET fin_auteur = 'patient' WHERE id = (SELECT id FROM t100 WHERE nom = 'patient');
        RAISE EXCEPTION '100 : auteur accepté sur une réservation active';
    EXCEPTION WHEN check_violation THEN NULL; END;
    -- patient (réglage posé par dossier_annuler)
    PERFORM set_config('cloud.patient_fin_auteur', 'patient', true);
    UPDATE patient_reservation SET etat = 'annulee' WHERE id = (SELECT id FROM t100 WHERE nom = 'patient');
    -- signalement + employé
    PERFORM set_config('cloud.patient_fin_auteur', 'signalement', true);
    PERFORM set_config('cloud.patient_fin_employe', '7', true);
    UPDATE patient_reservation SET etat = 'annulee' WHERE id = (SELECT id FROM t100 WHERE nom = 'signalement');
    PERFORM set_config('cloud.patient_fin_auteur', '', true);
    PERFORM set_config('cloud.patient_fin_employe', '', true);
    -- échéance
    UPDATE patient_reservation SET etat = 'expiree', motif_fin = 'non_retiree' WHERE id = (SELECT id FROM t100 WHERE nom = 'echeance');
    -- employé de l'officine (comme cloud_poste_patient_reservation_annuler)
    UPDATE patient_reservation SET etat = 'annulee', motif_fin = 'non_retiree', fin_auteur = 'employe', fin_employe = 5, fin_le = now() WHERE id = (SELECT id FROM t100 WHERE nom = 'employe');
    -- retrait
    UPDATE patient_reservation SET etat = 'retiree', retiree_le = now(), retrait_ref = 'essai100' WHERE id = (SELECT id FROM t100 WHERE nom = 'retiree');
    -- sans auteur connu
    UPDATE patient_reservation SET etat = 'annulee' WHERE id = (SELECT id FROM t100 WHERE nom = 'inconnu');
    FOR x IN SELECT t.nom, r2.etat, r2.fin_auteur, r2.fin_employe, r2.fin_le FROM t100 t JOIN patient_reservation r2 ON r2.id = t.id WHERE t.nom NOT IN ('officine', 'dossier') LOOP
        IF x.nom = 'retiree' THEN
            IF x.fin_auteur IS NOT NULL OR x.fin_le IS NOT NULL THEN RAISE EXCEPTION '100 : auteur sur une réservation retirée'; END IF;
        ELSIF x.fin_auteur IS DISTINCT FROM x.nom OR x.fin_le IS NULL THEN RAISE EXCEPTION '100 : auteur % attendu, obtenu % ', x.nom, x.fin_auteur;
        END IF;
        IF x.nom = 'signalement' AND x.fin_employe IS DISTINCT FROM 7 THEN RAISE EXCEPTION '100 : employé du signalement non gardé'; END IF;
        IF x.nom = 'employe' AND x.fin_employe IS DISTINCT FROM 5 THEN RAISE EXCEPTION '100 : employé de l''annulation non gardé'; END IF;
        IF x.nom IN ('patient', 'echeance', 'inconnu') AND x.fin_employe IS NOT NULL THEN RAISE EXCEPTION '100 : employé sur une fin sans employé (%)', x.nom; END IF;
    END LOOP;
    -- compteurs exacts (montant annoncé non vendu : 300 par réservation)
    FOR x IN SELECT * FROM (VALUES ('annulee', 'patient'), ('annulee', 'signalement'), ('annulee', 'employe'), ('annulee', 'inconnu'), ('echue', ''), ('retiree', '')) v(i, m) LOOP
        SELECT nombre, montant INTO v_nb, v_mt FROM patient_stat_jour WHERE officine_id = o AND jour = v_jour AND indicateur = x.i AND motif = x.m;
        IF v_nb IS DISTINCT FROM 1 OR v_mt IS DISTINCT FROM 300 THEN RAISE EXCEPTION '100 : compteur % / % : % / % (attendu 1 / 300)', x.i, x.m, v_nb, v_mt; END IF;
    END LOOP;
    -- un second UPDATE sans changement d'état ne recompte pas
    UPDATE patient_reservation SET retiree_le = now() WHERE id = (SELECT id FROM t100 WHERE nom = 'retiree');
    IF (SELECT nombre FROM patient_stat_jour WHERE officine_id = o AND jour = v_jour AND indicateur = 'retiree') <> 1 THEN RAISE EXCEPTION '100 : retrait compté deux fois'; END IF;
    -- la suppression du dossier (purge) ne diminue aucun compteur
    PERFORM set_config('cloud.patient_purge', 'on', true);
    DELETE FROM patient_dossier WHERE id = d;
    PERFORM set_config('cloud.patient_purge', 'off', true);
    IF (SELECT sum(nombre) FROM patient_stat_jour WHERE officine_id = o) <> 12 THEN RAISE EXCEPTION '100 : les compteurs ont changé après suppression du dossier'; END IF;
END $t$;

-- ---- Annulation d'un dossier entier par le patient (fonction existante) : auteur par défaut ----
DO $t$
DECLARE o uuid := (SELECT id FROM t100 WHERE nom = 'officine'); d uuid; r uuid;
BEGIN
    INSERT INTO patient_dossier (ref_externe, pseudonyme, prenom, nb_choix, avertissement_version, efface_avant, etat)
    VALUES ('essai100b', 'essai100pseudo', 'Essai', 1, 1, now() + interval '1 day', 'reserve') RETURNING id INTO d;
    INSERT INTO patient_reservation (dossier_id, officine_id, role, code_hmac, expire_le)
    VALUES (d, o, 'principale', sha256(convert_to(gen_random_uuid()::text, 'UTF8')), now() + interval '1 hour') RETURNING id INTO r;
    PERFORM cloud_patient_dossier_annuler(d, 'annule', 'annule_patient', 'annule');
    IF (SELECT fin_auteur FROM patient_reservation WHERE id = r) IS DISTINCT FROM 'patient' THEN RAISE EXCEPTION '100 : annulation du dossier par le patient : auteur non posé'; END IF;
    IF coalesce(current_setting('cloud.patient_fin_auteur', true), '') <> '' THEN RAISE EXCEPTION '100 : réglage d''auteur non remis à zéro'; END IF;
END $t$;

-- ---- Purge 6 ans civils sous la porte purge_journaux_active ----
DO $t$
DECLARE o uuid := gen_random_uuid(); v_n bigint;
BEGIN
    INSERT INTO patient_stat_jour (officine_id, jour, indicateur, nombre) VALUES (o, DATE '2001-03-05', 'recue', 1), (o, (now() AT TIME ZONE 'Africa/Algiers')::date, 'recue', 1);
    UPDATE cloud_parametre SET purge_journaux_active = false WHERE id = 1;
    PERFORM * FROM cloud_patient_purger();
    IF (SELECT count(*) FROM patient_stat_jour WHERE officine_id = o) <> 2 THEN RAISE EXCEPTION '100 : purge des compteurs porte fermée'; END IF;
    UPDATE cloud_parametre SET purge_journaux_active = true WHERE id = 1;
    SELECT p.nombre INTO v_n FROM cloud_patient_purger() p WHERE p.element = 'statistiques';
    IF v_n IS NULL OR v_n < 1 THEN RAISE EXCEPTION '100 : la ligne statistiques de la purge manque ou est vide'; END IF;
    IF (SELECT count(*) FROM patient_stat_jour WHERE officine_id = o) <> 1
       OR NOT EXISTS (SELECT 1 FROM patient_stat_jour WHERE officine_id = o AND jour = (now() AT TIME ZONE 'Africa/Algiers')::date) THEN RAISE EXCEPTION '100 : purge des compteurs de plus de 6 ans'; END IF;
END $t$;

-- ---- Lecture : seuil k = 5 officines, wilaya code et nom ----
DO $t$
DECLARE n integer; x record; v_nom text;
BEGIN
    SELECT nom INTO v_nom FROM ref_wilaya WHERE code = '16';
    -- 7 officines en 2001 : 5 en wilaya 16, 1 en 31, 1 sans wilaya
    INSERT INTO patient_stat_jour (officine_id, jour, indicateur, motif, wilaya_code, nombre, montant)
    SELECT md5('t100-' || g)::uuid, DATE '2001-03-05', i.ind, i.mo, CASE WHEN g <= 5 THEN '16' WHEN g = 6 THEN '31' END, i.nb, i.mt
    FROM generate_series(1, 7) g CROSS JOIN (VALUES ('recue', '', 10, 0), ('retiree', '', 4, 1000), ('annulee', 'patient', 1, 300), ('non_conforme', 'illisible', 2, 0)) i(ind, mo, nb, mt);
    -- 4 officines seulement en 2002
    INSERT INTO patient_stat_jour (officine_id, jour, indicateur, motif, wilaya_code, nombre)
    SELECT md5('t100b-' || g)::uuid, DATE '2002-03-05', 'recue', '', '16', 3 FROM generate_series(1, 4) g;

    SELECT * INTO x FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', NULL, 'mois') WHERE section = 'statut';
    IF x.cle <> 'ok' THEN RAISE EXCEPTION '100 : 7 officines : lecture refusée'; END IF;
    SELECT l.officines INTO n FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', NULL, 'mois') l WHERE l.section = 'meta' AND l.cle = 'officines';
    IF n <> 7 THEN RAISE EXCEPTION '100 : officines comptées %', n; END IF;
    IF (SELECT l.nombre FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', NULL, 'mois') l WHERE l.section = 'entonnoir' AND l.cle = 'recue') <> 70 THEN RAISE EXCEPTION '100 : entonnoir faux'; END IF;
    IF (SELECT l.nombre FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', NULL, 'mois') l WHERE l.section = 'annulation' AND l.cle = 'patient') <> 7 THEN RAISE EXCEPTION '100 : annulations par auteur fausses'; END IF;
    IF (SELECT l.nombre FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', NULL, 'mois') l WHERE l.section = 'rejet' AND l.cle = 'illisible') <> 14 THEN RAISE EXCEPTION '100 : rejets par motif faux'; END IF;
    -- wilaya 16 visible avec code ET nom ; 31 et inconnue (2 officines < 5) non montrées, ni « Autres wilayas »
    SELECT * INTO x FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', NULL, 'mois') l WHERE l.section = 'wilaya' AND l.cle = '16' AND l.indicateur = 'recue';
    IF x.cle IS NULL OR x.libelle IS DISTINCT FROM v_nom OR x.officines <> 5 OR x.nombre <> 50 THEN RAISE EXCEPTION '100 : ligne de la wilaya 16 fausse'; END IF;
    IF EXISTS (SELECT 1 FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', NULL, 'mois') l WHERE l.section = 'wilaya' AND l.cle <> '16') THEN RAISE EXCEPTION '100 : wilaya sous le seuil montrée'; END IF;
    -- filtre sur une wilaya sous le seuil
    IF (SELECT l.cle FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', '31', 'mois') l WHERE l.section = 'statut') <> 'insuffisant'
       OR EXISTS (SELECT 1 FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', '31', 'mois') l WHERE l.section <> 'statut') THEN RAISE EXCEPTION '100 : wilaya à 1 officine lisible'; END IF;
    -- total national sous le seuil : tout masqué
    IF (SELECT l.cle FROM cloud_patient_stat_lire(DATE '2002-01-01', DATE '2002-12-31', NULL, 'mois') l WHERE l.section = 'statut') <> 'insuffisant'
       OR EXISTS (SELECT 1 FROM cloud_patient_stat_lire(DATE '2002-01-01', DATE '2002-12-31', NULL, 'mois') l WHERE l.section <> 'statut') THEN RAISE EXCEPTION '100 : 4 officines lisibles'; END IF;
    -- évolution présente
    IF NOT EXISTS (SELECT 1 FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', NULL, 'semaine') l WHERE l.section = 'evolution' AND l.debut = DATE '2001-03-05') THEN RAISE EXCEPTION '100 : évolution absente'; END IF;
    -- paramètres contrôlés
    BEGIN PERFORM * FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2002-06-30', NULL, 'mois'); RAISE EXCEPTION '100 : période > 366 jours acceptée';
    EXCEPTION WHEN SQLSTATE '22023' THEN NULL; END;
    BEGIN PERFORM * FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', NULL, 'jour'); RAISE EXCEPTION '100 : grain invalide accepté';
    EXCEPTION WHEN SQLSTATE '22023' THEN NULL; END;
    BEGIN PERFORM * FROM cloud_patient_stat_lire(DATE '2001-01-01', DATE '2001-12-31', '1; DROP', 'mois'); RAISE EXCEPTION '100 : wilaya invalide acceptée';
    EXCEPTION WHEN SQLSTATE '22023' THEN NULL; END;
    BEGIN PERFORM * FROM cloud_ecran_patient_statistiques('jeton-inexistant', DATE '2001-01-01', DATE '2001-12-31', NULL, 'mois'); RAISE EXCEPTION '100 : lecture sans session éditeur';
    EXCEPTION WHEN SQLSTATE '28000' THEN NULL; END;
END $t$;
\echo 'Tests 100 : tous réussis (transaction annulée)'
ROLLBACK;
