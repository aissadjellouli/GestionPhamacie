-- =====================================================================
-- Retour arrière du script central 096 (ticket de préparation, annulation sans encaissement, réservations non retirées)
--   Remet les fonctions telles que les scripts 091, 092 et 093 les définissent, retire les fonctions, le déclencheur, le compteur (table) et les colonnes du 096,
--   rétablit les contraintes d'avant. PERD : le motif « non_retiree » des réservations et des dossiers (les dossiers « non_retiree » repassent « annule_patient »
--   ou « expire »), les suspensions de réservations en cours et le compteur des non retirées. Aucune autre donnée touchée. Rejouable sans erreur.
--   Prérequis : 095 passé (ce retour ne défait que le 096).
-- =====================================================================
SET client_encoding = 'UTF8';

-- Données qui n'existeraient plus dans le schéma d'avant
UPDATE patient_dossier SET motif_fin = CASE WHEN etat = 'annule' THEN 'annule_patient' ELSE 'expire' END WHERE motif_fin = 'non_retiree';
DELETE FROM patient_sanction WHERE type = 'suspension_reservations';

DROP FUNCTION IF EXISTS cloud_ecran_patient_etat(text);
CREATE OR REPLACE FUNCTION cloud_ecran_patient_etat(p_empreinte_jeton text)
RETURNS TABLE (active boolean, case_r1 boolean, case_r4 boolean, case_r7 boolean, case_juriste boolean, case_anpdp boolean, active_le timestamptz, active_par_libelle text,
               charte_version_exigee integer, charte_version_courante integer,
               delai_choix_minutes integer, delai_proposition_minutes integer, delai_confirmation_minutes integer, delai_accord_minutes integer,
               refus_confirmation_max integer, refus_seuil_cloture integer, refus_periode_jours integer, blocage_signalement_jours integer, blocage_cloture_jours integer,
               infirmes_seuil integer, infirmes_jours integer, recours_jours integer, renvois_max integer, photo_jours_max integer,
               horaire_defaut_debut_min integer, horaire_defaut_fin_min integer, conservation_dossier_jours integer, code_faux_max integer, code_faux_minutes integer,
               modifie_le timestamptz, enveloppes_perimees bigint, dossiers_en_cours bigint, signalements_ouverts bigint, recours_ouverts bigint, officines_en_alerte bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; g patient_reglage_editeur; v_par text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT c.nom INTO v_par FROM compte_distant c WHERE c.id = g.active_par;
    RETURN QUERY SELECT g.active, g.case_r1, g.case_r4, g.case_r7, g.case_juriste, g.case_anpdp, g.active_le, v_par, g.charte_version_exigee, (SELECT max(c.version) FROM patient_charte c),
        g.delai_choix_minutes, g.delai_proposition_minutes, g.delai_confirmation_minutes, g.delai_accord_minutes, g.refus_confirmation_max::int, g.refus_seuil_cloture::int,
        g.refus_periode_jours, g.blocage_signalement_jours, g.blocage_cloture_jours, g.infirmes_seuil::int, g.infirmes_jours, g.recours_jours::int, g.renvois_max::int,
        g.photo_jours_max::int, g.horaire_defaut_debut_min::int, g.horaire_defaut_fin_min::int, g.conservation_dossier_jours, g.code_faux_max::int, g.code_faux_minutes::int, g.modifie_le,
        -- Alerte « photos de plus de 7 jours » : doit rester à 0
        (SELECT count(*) FROM patient_enveloppe e WHERE e.contenu IS NOT NULL AND e.efface_avant < now()),
        (SELECT count(*) FROM patient_dossier d WHERE d.clos_le IS NULL),
        (SELECT count(*) FROM patient_signalement s WHERE s.etat = 'ouvert'),
        (SELECT count(*) FROM patient_recours r WHERE r.etat = 'ouvert'),
        (SELECT count(*) FROM (SELECT s.officine_id FROM patient_signalement s WHERE s.etat = 'infirme' AND s.decision_le > now() - make_interval(days => g.infirmes_jours)
                               GROUP BY s.officine_id HAVING count(*) >= g.infirmes_seuil) z);
END $$;
GRANT EXECUTE ON FUNCTION cloud_ecran_patient_etat(text) TO pharma_cloud_ecrans;
REVOKE ALL ON FUNCTION cloud_ecran_patient_etat(text) FROM PUBLIC;

CREATE OR REPLACE FUNCTION cloud_ecran_patient_sanctions(p_empreinte_jeton text, p_type text, p_page int, p_taille int)
RETURNS TABLE (total bigint, sanction_id bigint, type_sanction text, debut timestamptz, fin timestamptz, levee_le timestamptz, recours_etat text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), s.id, s.type, s.debut, s.fin, s.levee_le, r.etat
        FROM patient_sanction s LEFT JOIN patient_recours r ON r.sanction_id = s.id
        WHERE (nullif(p_type, '') IS NULL AND s.type IN ('cloture', 'suspension_signalement', 'blocage_signalement')) OR s.type = p_type
        ORDER BY (s.levee_le IS NULL AND (s.fin IS NULL OR s.fin > now())) DESC, s.debut DESC, s.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_patient_delais(p_empreinte_jeton text, p_valeurs jsonb, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE
    v record; r text; g patient_reglage_editeur; n patient_reglage_editeur; k text; v_cles text[] := ARRAY['delai_choix_minutes', 'delai_proposition_minutes', 'delai_confirmation_minutes',
        'delai_accord_minutes', 'refus_confirmation_max', 'refus_seuil_cloture', 'refus_periode_jours', 'blocage_signalement_jours', 'blocage_cloture_jours', 'infirmes_seuil',
        'infirmes_jours', 'recours_jours', 'renvois_max', 'photo_jours_max', 'horaire_defaut_debut_min', 'horaire_defaut_fin_min', 'conservation_dossier_jours',
        'code_faux_max', 'code_faux_minutes'];
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('patient_reglage_editeur', 0));
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    n := g;
    IF p_valeurs IS NULL OR jsonb_typeof(p_valeurs) <> 'object' OR p_valeurs = '{}'::jsonb OR (p_valeurs - v_cles) <> '{}'::jsonb THEN
        r := 'format';
    ELSE
        FOREACH k IN ARRAY v_cles LOOP
            IF p_valeurs ? k AND (jsonb_typeof(p_valeurs -> k) <> 'number' OR (p_valeurs ->> k) !~ '^[0-9]{1,4}$') THEN r := 'format'; EXIT; END IF;
        END LOOP;
        IF r IS NULL THEN
            n.delai_choix_minutes := coalesce((p_valeurs ->> 'delai_choix_minutes')::int, g.delai_choix_minutes);
            n.delai_proposition_minutes := coalesce((p_valeurs ->> 'delai_proposition_minutes')::int, g.delai_proposition_minutes);
            n.delai_confirmation_minutes := coalesce((p_valeurs ->> 'delai_confirmation_minutes')::int, g.delai_confirmation_minutes);
            n.delai_accord_minutes := coalesce((p_valeurs ->> 'delai_accord_minutes')::int, g.delai_accord_minutes);
            n.refus_confirmation_max := coalesce((p_valeurs ->> 'refus_confirmation_max')::int, g.refus_confirmation_max);
            n.refus_seuil_cloture := coalesce((p_valeurs ->> 'refus_seuil_cloture')::int, g.refus_seuil_cloture);
            n.refus_periode_jours := coalesce((p_valeurs ->> 'refus_periode_jours')::int, g.refus_periode_jours);
            n.blocage_signalement_jours := coalesce((p_valeurs ->> 'blocage_signalement_jours')::int, g.blocage_signalement_jours);
            n.blocage_cloture_jours := coalesce((p_valeurs ->> 'blocage_cloture_jours')::int, g.blocage_cloture_jours);
            n.infirmes_seuil := coalesce((p_valeurs ->> 'infirmes_seuil')::int, g.infirmes_seuil);
            n.infirmes_jours := coalesce((p_valeurs ->> 'infirmes_jours')::int, g.infirmes_jours);
            n.recours_jours := coalesce((p_valeurs ->> 'recours_jours')::int, g.recours_jours);
            n.renvois_max := coalesce((p_valeurs ->> 'renvois_max')::int, g.renvois_max);
            n.photo_jours_max := coalesce((p_valeurs ->> 'photo_jours_max')::int, g.photo_jours_max);
            n.horaire_defaut_debut_min := coalesce((p_valeurs ->> 'horaire_defaut_debut_min')::int, g.horaire_defaut_debut_min);
            n.horaire_defaut_fin_min := coalesce((p_valeurs ->> 'horaire_defaut_fin_min')::int, g.horaire_defaut_fin_min);
            n.conservation_dossier_jours := coalesce((p_valeurs ->> 'conservation_dossier_jours')::int, g.conservation_dossier_jours);
            n.code_faux_max := coalesce((p_valeurs ->> 'code_faux_max')::int, g.code_faux_max);
            n.code_faux_minutes := coalesce((p_valeurs ->> 'code_faux_minutes')::int, g.code_faux_minutes);
            r := CASE WHEN n.delai_choix_minutes NOT BETWEEN 5 AND 240 OR n.delai_proposition_minutes NOT BETWEEN 1 AND 120 OR n.delai_confirmation_minutes NOT BETWEEN 5 AND 240
                           OR n.delai_accord_minutes NOT BETWEEN 5 AND 240 OR n.refus_confirmation_max NOT BETWEEN 1 AND 5 OR n.refus_seuil_cloture NOT BETWEEN 3 AND 20
                           OR n.refus_periode_jours NOT BETWEEN 1 AND 365 OR n.blocage_signalement_jours NOT BETWEEN 30 AND 3650 OR n.blocage_cloture_jours NOT BETWEEN 30 AND 3650
                           OR n.infirmes_seuil NOT BETWEEN 1 AND 50 OR n.infirmes_jours NOT BETWEEN 7 AND 365 OR n.recours_jours NOT BETWEEN 1 AND 60
                           OR n.renvois_max NOT BETWEEN 0 AND 5 OR n.photo_jours_max NOT BETWEEN 1 AND 7 OR n.horaire_defaut_debut_min NOT BETWEEN 0 AND 1439
                           OR n.horaire_defaut_fin_min NOT BETWEEN 1 AND 1440 OR n.horaire_defaut_fin_min <= n.horaire_defaut_debut_min
                           OR n.conservation_dossier_jours NOT BETWEEN 7 AND 365 OR n.code_faux_max NOT BETWEEN 3 AND 100 OR n.code_faux_minutes NOT BETWEEN 1 AND 240 THEN 'bornes'
                      WHEN (n.delai_choix_minutes, n.delai_proposition_minutes, n.delai_confirmation_minutes, n.delai_accord_minutes, n.refus_confirmation_max, n.refus_seuil_cloture,
                            n.refus_periode_jours, n.blocage_signalement_jours, n.blocage_cloture_jours, n.infirmes_seuil, n.infirmes_jours, n.recours_jours, n.renvois_max,
                            n.photo_jours_max, n.horaire_defaut_debut_min, n.horaire_defaut_fin_min, n.conservation_dossier_jours, n.code_faux_max, n.code_faux_minutes)
                           IS NOT DISTINCT FROM
                           (g.delai_choix_minutes, g.delai_proposition_minutes, g.delai_confirmation_minutes, g.delai_accord_minutes, g.refus_confirmation_max, g.refus_seuil_cloture,
                            g.refus_periode_jours, g.blocage_signalement_jours, g.blocage_cloture_jours, g.infirmes_seuil, g.infirmes_jours, g.recours_jours, g.renvois_max,
                            g.photo_jours_max, g.horaire_defaut_debut_min, g.horaire_defaut_fin_min, g.conservation_dossier_jours, g.code_faux_max, g.code_faux_minutes) THEN 'inchange' END;
        END IF;
    END IF;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_delais', 'refus', 'reglage:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE patient_reglage_editeur SET delai_choix_minutes = n.delai_choix_minutes, delai_proposition_minutes = n.delai_proposition_minutes,
        delai_confirmation_minutes = n.delai_confirmation_minutes, delai_accord_minutes = n.delai_accord_minutes, refus_confirmation_max = n.refus_confirmation_max,
        refus_seuil_cloture = n.refus_seuil_cloture, refus_periode_jours = n.refus_periode_jours, blocage_signalement_jours = n.blocage_signalement_jours,
        blocage_cloture_jours = n.blocage_cloture_jours, infirmes_seuil = n.infirmes_seuil, infirmes_jours = n.infirmes_jours, recours_jours = n.recours_jours,
        renvois_max = n.renvois_max, photo_jours_max = n.photo_jours_max, horaire_defaut_debut_min = n.horaire_defaut_debut_min, horaire_defaut_fin_min = n.horaire_defaut_fin_min,
        conservation_dossier_jours = n.conservation_dossier_jours, code_faux_max = n.code_faux_max, code_faux_minutes = n.code_faux_minutes,
        modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_delais', 'ok', 'reglage');
    PERFORM cloud_journaliser(NULL, NULL, 'patient_delais', 'délais et seuils de Tracodex Qarib « ordonnance et réservation » changés par l''éditeur');
    RETURN QUERY SELECT 'ok'::text;
END $$;

CREATE OR REPLACE FUNCTION cloud_patient_relais_vue(p_dossier uuid) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT jsonb_build_object(
        'ref', d.ref_externe,
        'etat', CASE WHEN d.etat = 'chez_choix' THEN 'chez_choix_' || coalesce(d.choix_courant, 1) ELSE d.etat END,
        'choixCourant', d.choix_courant,
        'motif', CASE WHEN d.motif_fin IN ('illisible', 'expiree', 'incomplete', 'psychotrope_sensible', 'falsification') THEN d.motif_fin END,
        'reservations', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                'reservationId', r.id, 'officineId', r.officine_id, 'rang', CASE r.role WHEN 'principale' THEN 1 ELSE 2 END, 'limiteLe', r.expire_le,
                'lignes', coalesce((SELECT jsonb_agg(jsonb_build_object('nom', l.libelle, 'quantite', x.quantite, 'prix', x.prix_annonce) ORDER BY x.ligne)
                                    FROM patient_reservation_ligne x JOIN patient_dossier_ligne l ON l.dossier_id = r.dossier_id AND l.ligne = x.ligne
                                    WHERE x.reservation_id = r.id), '[]'::jsonb)) ORDER BY r.cree_le)
            FROM patient_reservation r WHERE r.dossier_id = d.id AND r.etat <> 'annulee'), '[]'::jsonb),
        'manquants', coalesce((
            SELECT jsonb_agg(jsonb_build_object('nom', l.libelle, 'quantite', l.quantite, 'statut', l.etat) ORDER BY l.ligne)
            FROM patient_dossier_ligne l WHERE l.dossier_id = d.id AND l.etat IN ('a_voir_comptoir', 'manquant_partout')), '[]'::jsonb),
        'proposition', (
            SELECT jsonb_build_object('officineId', k.officine_id, 'horsWilaya', k.hors_wilaya OR k.accord_requis = 'hors_wilaya',
                                      'expireLe', coalesce(k.echeance, d.echeance, now()), 'origine', CASE k.origine WHEN 'ajout_patient' THEN 'choix_patient' ELSE k.origine END)
            FROM patient_complement k WHERE k.dossier_id = d.id AND k.etat = 'attente_patient' ORDER BY k.id DESC LIMIT 1))
    FROM patient_dossier d WHERE d.id = p_dossier
$$;

CREATE OR REPLACE FUNCTION cloud_patient_purger() RETURNS TABLE (element text, nombre bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE g patient_reglage_editeur; n1 bigint; n2 bigint; n3 bigint; n4 bigint; n5 bigint; n6 bigint; n7 bigint;
BEGIN
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    PERFORM set_config('cloud.patient_purge', 'on', true);
    DELETE FROM patient_dossier d WHERE d.clos_le IS NOT NULL AND d.clos_le < now() - make_interval(days => g.conservation_dossier_jours)
        AND NOT EXISTS (SELECT 1 FROM patient_enveloppe e WHERE e.dossier_id = d.id AND e.contenu IS NOT NULL);
    GET DIAGNOSTICS n1 = ROW_COUNT;
    DELETE FROM patient_refus_compte r WHERE r.le < now() - make_interval(days => g.refus_periode_jours)
        OR EXISTS (SELECT 1 FROM patient_sanction s WHERE s.pseudonyme = r.pseudonyme AND s.type = 'cloture' AND s.fin <= now());
    GET DIAGNOSTICS n2 = ROW_COUNT;
    DELETE FROM patient_sanction s WHERE (s.fin IS NOT NULL AND s.fin <= now() AND NOT EXISTS (SELECT 1 FROM patient_recours r WHERE r.sanction_id = s.id AND r.etat = 'ouvert'))
        OR (s.type IN ('rappel', 'dernier') AND (s.debut < now() - make_interval(days => g.refus_periode_jours)
                OR EXISTS (SELECT 1 FROM patient_sanction c WHERE c.pseudonyme = s.pseudonyme AND c.type = 'cloture' AND c.fin <= now())))
        OR (s.levee_le IS NOT NULL AND s.levee_le < now() - make_interval(days => g.conservation_dossier_jours));
    GET DIAGNOSTICS n3 = ROW_COUNT;
    DELETE FROM patient_signalement s WHERE s.etat <> 'ouvert' AND s.decision_le < now() - make_interval(days => greatest(g.infirmes_jours, g.conservation_dossier_jours))
        AND NOT EXISTS (SELECT 1 FROM patient_sanction x WHERE x.signalement_id = s.id);
    GET DIAGNOSTICS n7 = ROW_COUNT;
    DELETE FROM patient_relais_file f WHERE f.accuse_le IS NOT NULL AND f.accuse_le < now() - interval '7 days';
    GET DIAGNOSTICS n4 = ROW_COUNT;
    DELETE FROM patient_code_essai e WHERE e.le < now() - interval '7 days';
    GET DIAGNOSTICS n5 = ROW_COUNT;
    DELETE FROM patient_activation a WHERE a.demandee_le < now() - interval '30 days';
    GET DIAGNOSTICS n6 = ROW_COUNT;
    PERFORM set_config('cloud.patient_purge', 'off', true);
    RETURN QUERY SELECT 'dossiers'::text, n1 UNION ALL SELECT 'refus_comptes', n2 UNION ALL SELECT 'sanctions', n3 UNION ALL SELECT 'relais', n4
        UNION ALL SELECT 'essais_codes', n5 UNION ALL SELECT 'activations', n6 UNION ALL SELECT 'signalements', n7;
END $$;

CREATE OR REPLACE FUNCTION cloud_patient_minuteurs() RETURNS TABLE (action text, nombre integer)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE
    r record; n_choix integer := 0; n_juge integer := 0; n_prop integer := 0; n_accord integer := 0; n_conf integer := 0; n_exp integer := 0; n_photos integer := 0; n_err integer := 0;
    g patient_reglage_editeur; v_res text;
BEGIN
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    -- a. Le choix courant n'a pas répondu : choix suivant (ou « sans réponse »)
    FOR r IN SELECT d.id FROM patient_dossier d WHERE d.etat = 'chez_choix' AND d.echeance <= now() ORDER BY d.echeance FOR UPDATE SKIP LOCKED LOOP
        BEGIN PERFORM cloud_patient_choix_suivant(r.id); n_choix := n_choix + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('choix du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- b. Conforme sans désignation des lignes dans le délai : dossier clos « sans réponse », photos effacées
    FOR r IN SELECT d.id, d.pseudonyme FROM patient_dossier d WHERE d.etat = 'juge_conforme' AND d.echeance <= now() ORDER BY d.echeance FOR UPDATE SKIP LOCKED LOOP
        BEGIN
            PERFORM cloud_patient_effacer_dossier(r.id, 'sans_reponse');
            UPDATE patient_dossier SET etat = 'sans_reponse', echeance = NULL, clos_le = now(), motif_fin = 'sans_reponse' WHERE id = r.id;
            PERFORM cloud_patient_relais_noter(r.id, r.pseudonyme, 'message', jsonb_build_object('code', 'sans_reponse', 'dossier', r.id));
            PERFORM cloud_patient_relais_noter(r.id, r.pseudonyme, 'dossier', cloud_patient_dossier_resume(r.id));
            n_juge := n_juge + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('désignation du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- c. 15 minutes sans proposition du pharmacien 1 : cascade centrale
    FOR r IN SELECT d.id FROM patient_dossier d WHERE d.etat = 'complement_en_proposition' AND d.echeance <= now() ORDER BY d.echeance FOR UPDATE SKIP LOCKED LOOP
        BEGIN PERFORM cloud_patient_cascade_suivant(r.id); n_prop := n_prop + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('proposition du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- d. Le patient n'a pas répondu (proposition : on garde son choix, cascade normale ; hors wilaya : voir au comptoir)
    FOR r IN SELECT d.id, k.id AS k_id, k.accord_requis FROM patient_dossier d JOIN patient_complement k ON k.dossier_id = d.id AND k.etat = 'attente_patient'
             WHERE d.etat = 'complement_en_attente_patient' AND k.echeance <= now() ORDER BY k.echeance FOR UPDATE OF d SKIP LOCKED LOOP
        BEGIN
            UPDATE patient_complement SET etat = 'sans_reponse', accord_requis = NULL, repondue_le = now() WHERE id = r.k_id;
            IF r.accord_requis = 'hors_wilaya' THEN PERFORM cloud_patient_complement_finir(r.id, 'voir_comptoir'); ELSE PERFORM cloud_patient_cascade_suivant(r.id); END IF;
            n_accord := n_accord + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('accord du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- e. 30 minutes sans confirmation de l'officine du complément : silence compté comme un refus ; au 3e, voir au comptoir
    FOR r IN SELECT d.id, d.nb_refus_confirmation, k.id AS k_id FROM patient_dossier d JOIN patient_complement k ON k.dossier_id = d.id AND k.etat = 'en_confirmation'
             WHERE d.etat = 'complement_en_confirmation' AND k.echeance <= now() ORDER BY k.echeance FOR UPDATE OF d SKIP LOCKED LOOP
        BEGIN
            UPDATE patient_complement SET etat = 'sans_reponse', repondue_le = now() WHERE id = r.k_id;
            UPDATE patient_dossier SET nb_refus_confirmation = nb_refus_confirmation + 1 WHERE id = r.id;
            IF r.nb_refus_confirmation + 1 >= g.refus_confirmation_max THEN PERFORM cloud_patient_complement_finir(r.id, 'voir_comptoir'); ELSE PERFORM cloud_patient_cascade_suivant(r.id); END IF;
            n_conf := n_conf + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('confirmation du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- f. Réservations échues ; dossier sans réservation active : retiré (au moins un retrait) ou expiré
    UPDATE patient_reservation SET etat = 'expiree' WHERE etat = 'active' AND expire_le <= now();
    GET DIAGNOSTICS n_exp = ROW_COUNT;
    FOR r IN SELECT d.id, d.pseudonyme, EXISTS (SELECT 1 FROM patient_reservation x WHERE x.dossier_id = d.id AND x.etat = 'retiree') AS retire FROM patient_dossier d
             WHERE d.etat IN ('reserve', 'reserve_partiel') AND NOT EXISTS (SELECT 1 FROM patient_reservation x WHERE x.dossier_id = d.id AND x.etat = 'active')
               AND (EXISTS (SELECT 1 FROM patient_reservation x WHERE x.dossier_id = d.id) OR d.echeance <= now() OR d.modifie_le < now() - interval '2 days') FOR UPDATE SKIP LOCKED LOOP
        BEGIN
            PERFORM cloud_patient_effacer_dossier(r.id, CASE WHEN r.retire THEN 'retire' ELSE 'expire' END);
            UPDATE patient_dossier SET etat = CASE WHEN r.retire THEN 'retire' ELSE 'expire' END, echeance = NULL, clos_le = now(), motif_fin = CASE WHEN r.retire THEN 'retire' ELSE 'expire' END WHERE id = r.id;
            PERFORM cloud_patient_relais_noter(r.id, r.pseudonyme, 'dossier', cloud_patient_dossier_resume(r.id));
            n_exp := n_exp + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('réservation du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- g. Photos au central de plus de 7 jours (au plus) : effacées
    UPDATE patient_enveloppe SET contenu = NULL, efface_le = now(), efface_motif = 'echeance' WHERE contenu IS NOT NULL AND efface_avant <= now();
    GET DIAGNOSTICS n_photos = ROW_COUNT;
    -- Les officines qui ont reçu la photo d'un dossier dont l'échéance de 7 jours est passée reçoivent l'ordre de l'effacer
    INSERT INTO patient_effacement_officine (dossier_id, officine_id)
    SELECT c.dossier_id, c.officine_id FROM patient_dossier_choix c JOIN patient_dossier d ON d.id = c.dossier_id
    WHERE c.etat IN ('ouvert', 'accuse', 'jugee') AND d.efface_avant <= now() ON CONFLICT (dossier_id, officine_id) DO NOTHING;

    RETURN QUERY SELECT 'choix_sans_reponse'::text, n_choix UNION ALL SELECT 'designation_sans_reponse', n_juge UNION ALL SELECT 'proposition_cascade', n_prop
        UNION ALL SELECT 'accord_sans_reponse', n_accord UNION ALL SELECT 'confirmation_sans_reponse', n_conf UNION ALL SELECT 'reservations_echues', n_exp
        UNION ALL SELECT 'photos_effacees_echeance', n_photos UNION ALL SELECT 'erreurs', n_err;
END $$;

CREATE OR REPLACE FUNCTION cloud_patient_ordonnance_recevoir(p_ref_externe text, p_pseudonyme text, p_prenom text, p_langue text, p_officines uuid[],
    p_cle_ids text[], p_enveloppes bytea[], p_avertissement integer, p_origine uuid DEFAULT NULL)
RETURNS TABLE (statut text, dossier_id uuid)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE g patient_reglage_editeur; v_id uuid; n int; i int; s record; o patient_dossier; v_renvois smallint := 0; v_efface timestamptz;
BEGIN
    IF p_ref_externe IS NULL OR p_ref_externe !~ '^[A-Za-z0-9_-]{1,64}$' THEN RETURN QUERY SELECT 'format'::text, NULL::uuid; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('patient_recevoir:' || p_ref_externe, 0));
    SELECT d.id INTO v_id FROM patient_dossier d WHERE d.ref_externe = p_ref_externe;
    IF v_id IS NOT NULL THEN RETURN QUERY SELECT 'deja_recu'::text, v_id; RETURN; END IF;
    IF NOT cloud_patient_ouvert() THEN RETURN QUERY SELECT 'ferme'::text, NULL::uuid; RETURN; END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    n := coalesce(cardinality(p_officines), 0);
    IF p_pseudonyme IS NULL OR p_pseudonyme !~ '^[A-Za-z0-9_-]{8,64}$' OR p_prenom IS NULL OR char_length(p_prenom) NOT BETWEEN 1 AND 60 OR p_prenom ~ '[<>[:cntrl:]]'
       OR p_langue IS NULL OR p_langue NOT IN ('fr', 'ar', 'en') OR p_avertissement IS NULL OR p_avertissement < 1
       OR n NOT BETWEEN 1 AND 3 OR cardinality(p_cle_ids) IS DISTINCT FROM n OR cardinality(p_enveloppes) IS DISTINCT FROM n
       OR array_position(p_officines, NULL) IS NOT NULL OR array_position(p_cle_ids, NULL) IS NOT NULL OR array_position(p_enveloppes, NULL) IS NOT NULL
       OR (SELECT count(DISTINCT x) FROM unnest(p_officines) x) <> n THEN
        RETURN QUERY SELECT 'format'::text, NULL::uuid; RETURN;
    END IF;
    FOR i IN 1..n LOOP
        IF p_cle_ids[i] !~ '^[0-9a-f]{16}$' OR octet_length(p_enveloppes[i]) NOT BETWEEN 100 AND 40000000 THEN RETURN QUERY SELECT 'format'::text, NULL::uuid; RETURN; END IF;
    END LOOP;
    SELECT * INTO s FROM cloud_patient_sanction_active(p_pseudonyme);
    IF s.sanction_id IS NOT NULL THEN
        RETURN QUERY SELECT CASE WHEN s.type = 'cloture' THEN 'compte_clos' ELSE 'compte_suspendu' END, NULL::uuid; RETURN;
    END IF;
    FOR i IN 1..n LOOP
        IF NOT cloud_patient_officine_adherente(p_officines[i]) THEN RETURN QUERY SELECT 'officine_inactive'::text, NULL::uuid; RETURN; END IF;
    END LOOP;
    IF p_origine IS NOT NULL THEN
        SELECT * INTO o FROM patient_dossier x WHERE x.id = p_origine;
        IF NOT FOUND OR o.pseudonyme <> p_pseudonyme OR o.etat <> 'refuse_illisible' OR o.renvois >= g.renvois_max OR n <> 1
           OR NOT EXISTS (SELECT 1 FROM patient_dossier_choix c WHERE c.dossier_id = o.id AND c.rang = o.choix_courant AND c.officine_id = p_officines[1])
           OR EXISTS (SELECT 1 FROM patient_dossier x WHERE x.origine_id = o.id) THEN
            RETURN QUERY SELECT 'renvoi_refuse'::text, NULL::uuid; RETURN;
        END IF;
        v_renvois := o.renvois + 1;
    END IF;
    v_efface := now() + make_interval(days => g.photo_jours_max);
    INSERT INTO patient_dossier (ref_externe, pseudonyme, prenom, langue, nb_choix, avertissement_version, origine_id, renvois, efface_avant)
    VALUES (p_ref_externe, p_pseudonyme, p_prenom, p_langue, n, p_avertissement, p_origine, v_renvois, v_efface) RETURNING id INTO v_id;
    FOR i IN 1..n LOOP
        INSERT INTO patient_dossier_choix (dossier_id, rang, officine_id) VALUES (v_id, i, p_officines[i]);
        INSERT INTO patient_enveloppe (dossier_id, rang, cle_id, contenu, empreinte, taille_octets, efface_avant)
        VALUES (v_id, i, p_cle_ids[i], p_enveloppes[i], encode(sha256(p_enveloppes[i]), 'hex'), octet_length(p_enveloppes[i]), v_efface);
    END LOOP;
    PERFORM cloud_patient_choix_ouvrir(v_id, 1::smallint);
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

DROP TRIGGER IF EXISTS trg_patient_reservation_code_fin ON patient_reservation;
DROP FUNCTION IF EXISTS cloud_patient_reservation_code_fin();
CREATE OR REPLACE FUNCTION cloud_patient_code_tirer(OUT code text, OUT empreinte bytea)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE b bytea; n bigint; i int; s text; h bytea;
BEGIN
    LOOP
        b := gen_random_bytes(5); n := 0;
        FOR i IN 0..4 LOOP n := (n << 8) | get_byte(b, i); END LOOP;
        s := '';
        FOR i IN REVERSE 7..0 LOOP s := s || substr('0123456789ABCDEFGHJKMNPQRSTVWXYZ', ((n >> (5 * i)) & 31)::int + 1, 1); END LOOP;
        h := cloud_patient_code_hmac(s);
        IF h IS NULL THEN RAISE EXCEPTION 'Clé des codes absente (script 091 à repasser).'; END IF;
        IF NOT EXISTS (SELECT 1 FROM patient_reservation r WHERE r.code_hmac = h) THEN code := s; empreinte := h; RETURN; END IF;
    END LOOP;
END $$;
DROP FUNCTION IF EXISTS cloud_poste_patient_reservation_annuler(text, uuid, bigint);
DROP FUNCTION IF EXISTS cloud_poste_patient_reservations(text, uuid);
DROP FUNCTION IF EXISTS cloud_patient_non_retiree_enregistrer(text, uuid);
DROP TABLE IF EXISTS patient_non_retiree_compte;

ALTER TABLE patient_reglage_editeur DROP CONSTRAINT IF EXISTS ck_patient_reglage_editeur_nr_seuils;
ALTER TABLE patient_reglage_editeur DROP COLUMN IF EXISTS non_retiree_seuil_rappel, DROP COLUMN IF EXISTS non_retiree_seuil_suspension,
    DROP COLUMN IF EXISTS non_retiree_periode_jours, DROP COLUMN IF EXISTS non_retiree_suspension_jours;

ALTER TABLE patient_sanction DROP CONSTRAINT IF EXISTS ck_patient_sanction_fin;
ALTER TABLE patient_sanction ADD CONSTRAINT ck_patient_sanction_fin CHECK ((type IN ('cloture', 'blocage_signalement')) = (fin IS NOT NULL));
ALTER TABLE patient_sanction DROP CONSTRAINT IF EXISTS ck_patient_sanction_type;
ALTER TABLE patient_sanction ADD CONSTRAINT ck_patient_sanction_type CHECK (type IN ('rappel', 'dernier', 'cloture', 'suspension_signalement', 'blocage_signalement'));

ALTER TABLE patient_dossier DROP CONSTRAINT IF EXISTS ck_patient_dossier_motif_fin;
ALTER TABLE patient_dossier ADD CONSTRAINT ck_patient_dossier_motif_fin CHECK (motif_fin IS NULL OR motif_fin IN
    ('illisible', 'expiree', 'incomplete', 'psychotrope_sensible', 'falsification', 'annule_patient', 'annule_signalement', 'sans_reponse', 'expire', 'retire'));

ALTER TABLE patient_reservation DROP CONSTRAINT IF EXISTS ck_patient_reservation_motif_fin;
ALTER TABLE patient_reservation DROP CONSTRAINT IF EXISTS ck_patient_reservation_code_fin;
ALTER TABLE patient_reservation DROP COLUMN IF EXISTS motif_fin, DROP COLUMN IF EXISTS code_fin;
