-- =====================================================================
-- Retour du 100 -- Tracodex Qarib : statistiques du central. Supprime la lecture, les déclencheurs, les compteurs (patient_stat_jour : LES COMPTEURS
-- ACCUMULES SONT PERDUS), la contrainte et les 3 colonnes de fin de réservation (auteur, employé, date de fin perdus) ; remet les fonctions
-- modifiées à leur version d'avant le 100. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_patient_statistiques(text, date, date, text, text);
DROP FUNCTION IF EXISTS cloud_patient_stat_lire(date, date, text, text);
DROP TRIGGER IF EXISTS trg_patient_reservation_fin ON patient_reservation;
DROP TRIGGER IF EXISTS trg_patient_reservation_stat ON patient_reservation;
DROP TRIGGER IF EXISTS trg_patient_reservation_ligne_stat ON patient_reservation_ligne;
DROP TRIGGER IF EXISTS trg_patient_jugement_stat ON patient_jugement;
DROP TRIGGER IF EXISTS trg_patient_refus_reception_stat ON patient_refus_reception;
DROP TRIGGER IF EXISTS trg_patient_signalement_stat ON patient_signalement;
DROP TRIGGER IF EXISTS trg_patient_dossier_choix_stat ON patient_dossier_choix;
DROP FUNCTION IF EXISTS cloud_patient_reservation_fin();
DROP FUNCTION IF EXISTS cloud_patient_stat_reservation();
DROP FUNCTION IF EXISTS cloud_patient_stat_reservation_ligne();
DROP FUNCTION IF EXISTS cloud_patient_stat_evenement();

-- Fonctions remises dans leur état d'avant le 100
CREATE OR REPLACE FUNCTION public.cloud_patient_dossier_annuler(p_dossier uuid, p_etat text, p_motif_fin text, p_motif_efface text) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE d patient_dossier;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    UPDATE patient_reservation SET etat = 'annulee' WHERE dossier_id = p_dossier AND etat = 'active';
    UPDATE patient_complement SET etat = 'annule', accord_requis = NULL, repondue_le = now() WHERE dossier_id = p_dossier AND etat IN ('attente_patient', 'en_confirmation');
    PERFORM cloud_patient_effacer_dossier(p_dossier, p_motif_efface);
    UPDATE patient_dossier SET etat = p_etat, echeance = NULL, clos_le = now(), motif_fin = p_motif_fin WHERE id = p_dossier;
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
END $$;


CREATE OR REPLACE FUNCTION public.cloud_patient_compte_supprimer(p_pseudonyme text) RETURNS integer
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $_$
DECLARE d record; n integer := 0;
BEGIN
    IF p_pseudonyme IS NULL OR p_pseudonyme !~ '^[A-Za-z0-9_-]{8,64}$' THEN RETURN 0; END IF;
    FOR d IN SELECT x.id, x.etat FROM patient_dossier x WHERE x.pseudonyme = p_pseudonyme ORDER BY x.cree_le FOR UPDATE LOOP
        IF EXISTS (SELECT 1 FROM patient_etat_transition t WHERE t.de = d.etat AND t.vers = 'annule') THEN
            PERFORM cloud_patient_dossier_annuler(d.id, 'annule', 'annule_patient', 'annule');
        ELSE
            PERFORM cloud_patient_effacer_dossier(d.id, 'annule');
        END IF;
    END LOOP;
    UPDATE patient_relais_file SET accuse_le = now(), charge = '{}'::jsonb WHERE pseudonyme = p_pseudonyme AND accuse_le IS NULL;
    UPDATE patient_dossier SET prenom = '-' WHERE pseudonyme = p_pseudonyme AND prenom <> '-'
        AND EXISTS (SELECT 1 FROM patient_effacement_officine f WHERE f.dossier_id = patient_dossier.id AND f.accuse_le IS NULL);
    PERFORM set_config('cloud.patient_purge', 'on', true);
    DELETE FROM patient_dossier x WHERE x.pseudonyme = p_pseudonyme
        AND NOT EXISTS (SELECT 1 FROM patient_enveloppe e WHERE e.dossier_id = x.id AND e.contenu IS NOT NULL)
        AND NOT EXISTS (SELECT 1 FROM patient_effacement_officine f WHERE f.dossier_id = x.id AND f.accuse_le IS NULL);
    GET DIAGNOSTICS n = ROW_COUNT;
    PERFORM set_config('cloud.patient_purge', 'off', true);
    PERFORM cloud_journaliser(NULL, NULL, 'patient_compte_supprime', 'compte patient supprimé : dossiers annulés et effacés (aucun pseudonyme dans le journal)');
    RETURN n;
END $_$;


CREATE OR REPLACE FUNCTION public.cloud_poste_patient_signaler(p_certificat text, p_dossier uuid, p_motif text, p_commentaire text, p_employe bigint) RETURNS TABLE(statut text, signalement_id bigint)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); d patient_dossier; v_comm text := nullif(btrim(coalesce(p_commentaire, '')), ''); v_id bigint;
BEGIN
    IF p_employe IS NULL OR p_motif IS NULL OR p_motif NOT IN ('falsification', 'trafic', 'menace', 'autre')
       OR v_comm IS NULL OR char_length(v_comm) NOT BETWEEN 3 AND 500 OR v_comm ~ '[<>[:cntrl:]]' THEN
        RETURN QUERY SELECT 'format'::text, NULL::bigint; RETURN;
    END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    IF NOT FOUND OR NOT (EXISTS (SELECT 1 FROM patient_dossier_choix c WHERE c.dossier_id = p_dossier AND c.officine_id = v_off AND c.etat IN ('ouvert', 'accuse', 'jugee'))
                         OR EXISTS (SELECT 1 FROM patient_reservation r WHERE r.dossier_id = p_dossier AND r.officine_id = v_off)
                         OR EXISTS (SELECT 1 FROM patient_complement k WHERE k.dossier_id = p_dossier AND k.officine_id = v_off AND k.etat IN ('en_confirmation', 'confirme'))) THEN
        RETURN QUERY SELECT 'inconnu'::text, NULL::bigint; RETURN;
    END IF;
    IF EXISTS (SELECT 1 FROM patient_signalement s WHERE s.dossier_id = p_dossier AND s.etat = 'ouvert') THEN RETURN QUERY SELECT 'deja'::text, NULL::bigint; RETURN; END IF;
    INSERT INTO patient_signalement (dossier_id, officine_id, employe_id, pseudonyme, motif, commentaire) VALUES (p_dossier, v_off, p_employe, d.pseudonyme, p_motif, v_comm)
    RETURNING id INTO v_id;
    INSERT INTO patient_sanction (pseudonyme, type, debut, signalement_id) VALUES (d.pseudonyme, 'suspension_signalement', now(), v_id);
    PERFORM cloud_patient_relais_noter(NULL, d.pseudonyme, 'sanction', jsonb_build_object('type', 'suspension_signalement', 'fin', NULL));
    IF EXISTS (SELECT 1 FROM patient_etat_transition t WHERE t.de = d.etat AND t.vers = 'signale') THEN
        PERFORM cloud_patient_dossier_annuler(p_dossier, 'signale', 'annule_signalement', 'signale');
    ELSE
        PERFORM cloud_patient_effacer_dossier(p_dossier, 'signale');
    END IF;
    -- Jamais le commentaire ni le motif dans le journal de sécurité
    PERFORM cloud_journaliser(v_off, NULL, 'patient_signalement', 'signalement d''une ordonnance par un pharmacien (décision de l''éditeur attendue)');
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;


CREATE OR REPLACE FUNCTION public.cloud_poste_patient_reservation_annuler(p_certificat text, p_reservation uuid, p_employe bigint) RETURNS TABLE(statut text, etat_dossier text, suite text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); r patient_reservation; d patient_dossier; v_suite text; v_reste integer;
BEGIN
    IF p_reservation IS NULL OR p_employe IS NULL OR p_employe <= 0 THEN RETURN QUERY SELECT 'format'::text, NULL::text, NULL::text; RETURN; END IF;
    SELECT * INTO r FROM patient_reservation x WHERE x.id = p_reservation AND x.officine_id = v_off FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text, NULL::text, NULL::text; RETURN; END IF;
    IF r.etat = 'retiree' THEN RETURN QUERY SELECT 'deja_retiree'::text, NULL::text, NULL::text; RETURN; END IF;
    IF r.etat = 'annulee' THEN RETURN QUERY SELECT 'annulee'::text, NULL::text, NULL::text; RETURN; END IF;
    IF r.etat = 'expiree' OR r.expire_le <= now() THEN RETURN QUERY SELECT 'expiree'::text, NULL::text, NULL::text; RETURN; END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = r.dossier_id FOR UPDATE;
    UPDATE patient_reservation SET etat = 'annulee', motif_fin = 'non_retiree' WHERE id = r.id;
    v_suite := cloud_patient_non_retiree_enregistrer(d.pseudonyme, d.id);
    SELECT count(*) INTO v_reste FROM patient_reservation x WHERE x.dossier_id = d.id AND x.etat = 'active';
    IF v_reste = 0 AND d.etat IN ('reserve', 'reserve_partiel') THEN
        PERFORM cloud_patient_dossier_annuler(d.id, 'annule', 'non_retiree', 'annule');
    ELSE
        PERFORM cloud_patient_relais_noter(d.id, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(d.id));
    END IF;
    PERFORM cloud_journaliser(v_off, NULL, 'patient_reservation_annulee', 'réservation annulée sans encaissement : patient non venu (aucune donnée du patient dans le journal)');
    RETURN QUERY SELECT 'ok'::text, (SELECT x.etat FROM patient_dossier x WHERE x.id = d.id), v_suite;
END $$;


CREATE OR REPLACE FUNCTION public.cloud_patient_purger() RETURNS TABLE(element text, nombre bigint)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE g patient_reglage_editeur; n1 bigint; n2 bigint; n3 bigint; n4 bigint; n5 bigint; n6 bigint; n7 bigint; n8 bigint;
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
    DELETE FROM patient_non_retiree_compte c WHERE c.le < now() - make_interval(days => g.non_retiree_periode_jours);
    GET DIAGNOSTICS n8 = ROW_COUNT;
    PERFORM set_config('cloud.patient_purge', 'off', true);
    RETURN QUERY SELECT 'dossiers'::text, n1 UNION ALL SELECT 'refus_comptes', n2 UNION ALL SELECT 'sanctions', n3 UNION ALL SELECT 'relais', n4
        UNION ALL SELECT 'essais_codes', n5 UNION ALL SELECT 'activations', n6 UNION ALL SELECT 'signalements', n7 UNION ALL SELECT 'non_retirees', n8;
END $$;


DROP FUNCTION IF EXISTS cloud_patient_stat_ajouter(uuid, text, text, bigint, numeric, timestamptz);
DROP TABLE IF EXISTS patient_stat_jour;
DROP TABLE IF EXISTS patient_stat_meta;
ALTER TABLE patient_reservation DROP CONSTRAINT IF EXISTS ck_patient_reservation_fin;
ALTER TABLE patient_reservation DROP COLUMN IF EXISTS fin_auteur;
ALTER TABLE patient_reservation DROP COLUMN IF EXISTS fin_employe;
ALTER TABLE patient_reservation DROP COLUMN IF EXISTS fin_le;
