-- =====================================================================
-- 100 -- Tracodex Qarib : statistiques du serveur central (lot 2 de la tâche 2026-12-05-stats-qarib ; décisions du titulaire du 2026-12-06)
--   1. patient_reservation : fin_auteur (patient, employe, echeance, signalement, compte_supprime, central, inconnu), fin_employe, fin_le ; posés sur
--      TOUS les chemins de fin (annulation par l'officine, échéance, annulation par le patient, compte supprimé, signalement) ; reprise de l'existant
--      (fin_le approché par la clôture du dossier ; annulation « annule_patient » historique rangée « inconnu » : patient et compte supprimé indistincts).
--   2. patient_stat_jour : compteurs par officine et par jour (entonnoir, annulations par auteur, montant annoncé non vendu), SANS pseudonyme, dossier
--      ni employé ; survit à la purge des dossiers ; gardée 6 ans civils (cloud_patient_purger, sous la porte purge_journaux_active comme les journaux).
--      Alimentée par déclencheurs (réservation, jugement, déclin, signalement, ouverture d'un choix) ; reprise de l'existant avant leur création.
--   3. cloud_ecran_patient_statistiques : lecture éditeur, seuil d'anonymat k = 5 officines, wilaya (code et nom). Aucune officine nommée.
--   Aucune donnée existante supprimée. Retour : retour/100_patient_statistiques_retour.sql (supprime les compteurs accumulés). Idempotent ; rejouable.
--   A exécuter après 099. Sauvegarde complète du serveur central AVANT tout passage.
-- =====================================================================
SET client_encoding = 'UTF8';

-- ---- 1. Colonnes de fin de réservation ----
ALTER TABLE patient_reservation ADD COLUMN IF NOT EXISTS fin_auteur text;
ALTER TABLE patient_reservation ADD COLUMN IF NOT EXISTS fin_employe bigint;
ALTER TABLE patient_reservation ADD COLUMN IF NOT EXISTS fin_le timestamptz;
COMMENT ON COLUMN patient_reservation.fin_auteur IS 'Tracodex Qarib (script 100) : qui a mis fin à la réservation annulée ou échue : patient, employe (de l''officine), echeance, signalement, compte_supprime, central, inconnu (existant avant le script).';
COMMENT ON COLUMN patient_reservation.fin_employe IS 'Tracodex Qarib (script 100) : identifiant local de l''employé (annulation ou signalement) ; disparaît avec le dossier ; JAMAIS repris dans patient_stat_jour.';
COMMENT ON COLUMN patient_reservation.fin_le IS 'Tracodex Qarib (script 100) : date de fin (annulation ou échéance) ; approchée pour l''existant (clôture du dossier).';

-- Reprise de l'existant (une réservation annulée ou échue sans auteur)
UPDATE patient_reservation r SET
    fin_auteur = CASE WHEN r.etat = 'expiree' THEN 'echeance'
                      WHEN r.motif_fin = 'non_retiree' THEN 'employe'
                      WHEN d.motif_fin = 'annule_signalement' THEN 'signalement'
                      ELSE 'inconnu' END,
    fin_le = CASE WHEN r.etat = 'expiree' THEN r.expire_le ELSE coalesce(d.clos_le, d.modifie_le, r.cree_le) END
FROM patient_dossier d
WHERE d.id = r.dossier_id AND r.etat IN ('annulee', 'expiree') AND r.fin_auteur IS NULL;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_patient_reservation_fin' AND conrelid = 'public.patient_reservation'::regclass) THEN
        ALTER TABLE patient_reservation ADD CONSTRAINT ck_patient_reservation_fin CHECK (
            (fin_auteur IS NULL OR fin_auteur IN ('patient', 'employe', 'echeance', 'signalement', 'compte_supprime', 'central', 'inconnu'))
            AND ((fin_auteur IS NOT NULL) = (etat IN ('annulee', 'expiree')))
            AND (fin_employe IS NULL OR fin_auteur IN ('employe', 'signalement'))
            AND (fin_le IS NULL OR fin_auteur IS NOT NULL));
    END IF;
END $$;

-- ---- 2. Compteurs par jour ----
CREATE TABLE IF NOT EXISTS patient_stat_jour (
    officine_id uuid        NOT NULL,   -- sans clé étrangère : la ligne survit à l'officine (conservation 6 ans)
    jour        date        NOT NULL,   -- jour d'Algérie
    indicateur  text        NOT NULL,
    motif       text        NOT NULL DEFAULT '',
    wilaya_code text,                   -- wilaya de l'officine au moment de l'événement (peut être inconnue)
    nombre      bigint      NOT NULL DEFAULT 0,
    montant     numeric(14,2) NOT NULL DEFAULT 0,
    PRIMARY KEY (officine_id, jour, indicateur, motif),
    CONSTRAINT ck_patient_stat_jour_indicateur CHECK (indicateur IN ('recue', 'conforme', 'non_conforme', 'signalee', 'declinee', 'reservee', 'retiree', 'annulee', 'echue')),
    CONSTRAINT ck_patient_stat_jour_motif CHECK (char_length(motif) <= 40),
    CONSTRAINT ck_patient_stat_jour_nombre CHECK (nombre >= 0 AND montant >= 0)
);
CREATE INDEX IF NOT EXISTS ix_patient_stat_jour_jour ON patient_stat_jour (jour, indicateur);
CREATE INDEX IF NOT EXISTS ix_patient_stat_jour_wilaya ON patient_stat_jour (wilaya_code, jour);
COMMENT ON TABLE patient_stat_jour IS 'Tracodex Qarib (script 100) : compteurs par officine et par jour (entonnoir, annulations par auteur, montant annoncé non vendu) ; AUCUN pseudonyme, dossier, réservation ni employé ; gardée 6 ans civils (cloud_patient_purger) ; aucun droit direct.';
COMMENT ON COLUMN patient_stat_jour.montant IS 'Montant annoncé (prix annoncé x quantité) : indicatif, la boîte reste en stock ; ce n''est pas une perte.';

CREATE TABLE IF NOT EXISTS patient_stat_meta (
    cle     text        PRIMARY KEY,
    valeur  text,
    pose_le timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE patient_stat_meta IS 'Tracodex Qarib (script 100) : marqueurs des statistiques (reprise de l''existant faite) ; aucun droit direct.';

REVOKE ALL ON TABLE patient_stat_jour, patient_stat_meta FROM PUBLIC;
DO $$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_etat', 'pharma_cloud_ecrans'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON TABLE patient_stat_jour, patient_stat_meta FROM %I', r);
        END IF;
    END LOOP;
END $$;

-- Ajout d'un compteur (interne : appelée par les déclencheurs seulement ; aucun droit)
CREATE OR REPLACE FUNCTION cloud_patient_stat_ajouter(p_officine uuid, p_indicateur text, p_motif text, p_nombre bigint, p_montant numeric, p_quand timestamptz)
RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path TO 'public', 'pg_temp' AS $$
DECLARE v_wil text;
BEGIN
    SELECT o.wilaya_code INTO v_wil FROM reseau_officine o WHERE o.officine_id = p_officine;
    INSERT INTO patient_stat_jour AS t (officine_id, jour, indicateur, motif, wilaya_code, nombre, montant)
    VALUES (p_officine, (coalesce(p_quand, now()) AT TIME ZONE 'Africa/Algiers')::date, p_indicateur, coalesce(p_motif, ''), v_wil, coalesce(p_nombre, 0), coalesce(p_montant, 0))
    ON CONFLICT (officine_id, jour, indicateur, motif) DO UPDATE
        SET nombre = t.nombre + excluded.nombre, montant = t.montant + excluded.montant, wilaya_code = coalesce(excluded.wilaya_code, t.wilaya_code);
END $$;
REVOKE ALL ON FUNCTION cloud_patient_stat_ajouter(uuid, text, text, bigint, numeric, timestamptz) FROM PUBLIC;
COMMENT ON FUNCTION cloud_patient_stat_ajouter(uuid, text, text, bigint, numeric, timestamptz) IS 'Tracodex Qarib (script 100) : ajoute un compteur du jour (upsert) ; interne, appelée par les déclencheurs ; aucun droit.';

-- ---- 3. Fonctions existantes : auteur de la fin posé (corps d''origine, une zone ajoutée par chemin) ----
CREATE OR REPLACE FUNCTION public.cloud_patient_dossier_annuler(p_dossier uuid, p_etat text, p_motif_fin text, p_motif_efface text) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE d patient_dossier; v_prec text := coalesce(current_setting('cloud.patient_fin_auteur', true), '');
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    -- Auteur de la fin (script 100) : posé par l'appelant (compte supprimé, signalement), sinon déduit du motif de fin du dossier
    IF v_prec = '' THEN
        PERFORM set_config('cloud.patient_fin_auteur', CASE p_motif_fin WHEN 'annule_patient' THEN 'patient' WHEN 'annule_signalement' THEN 'signalement' ELSE 'inconnu' END, true);
    END IF;
    UPDATE patient_reservation SET etat = 'annulee' WHERE dossier_id = p_dossier AND etat = 'active';
    PERFORM set_config('cloud.patient_fin_auteur', v_prec, true);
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
    PERFORM set_config('cloud.patient_fin_auteur', 'compte_supprime', true);   -- script 100 : auteur de la fin des réservations
    FOR d IN SELECT x.id, x.etat FROM patient_dossier x WHERE x.pseudonyme = p_pseudonyme ORDER BY x.cree_le FOR UPDATE LOOP
        IF EXISTS (SELECT 1 FROM patient_etat_transition t WHERE t.de = d.etat AND t.vers = 'annule') THEN
            PERFORM cloud_patient_dossier_annuler(d.id, 'annule', 'annule_patient', 'annule');
        ELSE
            PERFORM cloud_patient_effacer_dossier(d.id, 'annule');
        END IF;
    END LOOP;
    PERFORM set_config('cloud.patient_fin_auteur', '', true);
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
    PERFORM set_config('cloud.patient_fin_auteur', 'signalement', true);   -- script 100 : auteur et employé de la fin des réservations
    PERFORM set_config('cloud.patient_fin_employe', p_employe::text, true);
    IF EXISTS (SELECT 1 FROM patient_etat_transition t WHERE t.de = d.etat AND t.vers = 'signale') THEN
        PERFORM cloud_patient_dossier_annuler(p_dossier, 'signale', 'annule_signalement', 'signale');
    ELSE
        PERFORM cloud_patient_effacer_dossier(p_dossier, 'signale');
    END IF;
    PERFORM set_config('cloud.patient_fin_auteur', '', true);
    PERFORM set_config('cloud.patient_fin_employe', '', true);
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
    UPDATE patient_reservation SET etat = 'annulee', motif_fin = 'non_retiree', fin_auteur = 'employe', fin_employe = p_employe, fin_le = now() WHERE id = r.id;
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
DECLARE g patient_reglage_editeur; n1 bigint; n2 bigint; n3 bigint; n4 bigint; n5 bigint; n6 bigint; n7 bigint; n8 bigint; n9 bigint := 0;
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
    -- Compteurs statistiques par jour (script 100) : 6 ans civils, même porte que les journaux (purge_journaux_active)
    IF coalesce((SELECT p.purge_journaux_active FROM cloud_parametre p WHERE p.id = 1), false) THEN
        DELETE FROM patient_stat_jour s WHERE s.jour < (cloud_journal_conservation_limite() AT TIME ZONE 'Africa/Algiers')::date;
        GET DIAGNOSTICS n9 = ROW_COUNT;
    END IF;
    PERFORM set_config('cloud.patient_purge', 'off', true);
    RETURN QUERY SELECT 'dossiers'::text, n1 UNION ALL SELECT 'refus_comptes', n2 UNION ALL SELECT 'sanctions', n3 UNION ALL SELECT 'relais', n4
        UNION ALL SELECT 'essais_codes', n5 UNION ALL SELECT 'activations', n6 UNION ALL SELECT 'signalements', n7 UNION ALL SELECT 'non_retirees', n8 UNION ALL SELECT 'statistiques', n9;
END $$;


-- ---- 4. Déclencheurs ----
-- 4.1 Auteur de la fin d'une réservation (BEFORE) : échéance = echeance ; sinon réglage de transaction posé par l'appelant, à défaut « inconnu »
CREATE OR REPLACE FUNCTION cloud_patient_reservation_fin() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path TO 'public', 'pg_temp' AS $$
DECLARE v_a text; v_e text;
BEGIN
    IF OLD.etat = 'active' AND NEW.etat IN ('annulee', 'expiree') THEN
        IF NEW.fin_auteur IS NULL THEN
            IF NEW.etat = 'expiree' THEN
                v_a := 'echeance';
            ELSE
                v_a := coalesce(nullif(current_setting('cloud.patient_fin_auteur', true), ''), 'inconnu');
                IF v_a NOT IN ('patient', 'employe', 'signalement', 'compte_supprime', 'central') THEN v_a := 'inconnu'; END IF;
            END IF;
            NEW.fin_auteur := v_a;
        END IF;
        IF NEW.fin_employe IS NULL AND NEW.fin_auteur IN ('employe', 'signalement') THEN
            v_e := nullif(current_setting('cloud.patient_fin_employe', true), '');
            IF v_e ~ '^[0-9]{1,18}$' THEN NEW.fin_employe := v_e::bigint; END IF;
        END IF;
        NEW.fin_le := coalesce(NEW.fin_le, now());
    END IF;
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION cloud_patient_reservation_fin() FROM PUBLIC;

-- 4.2 Compteurs : réservation (créée, retirée, annulée par auteur, échue)
CREATE OR REPLACE FUNCTION cloud_patient_stat_reservation() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path TO 'public', 'pg_temp' AS $$
DECLARE v_montant numeric;
BEGIN
    IF TG_OP = 'INSERT' THEN
        PERFORM cloud_patient_stat_ajouter(NEW.officine_id, 'reservee', '', 1, 0, now());
    ELSIF OLD.etat = 'active' AND NEW.etat IS DISTINCT FROM OLD.etat THEN
        SELECT coalesce(sum(l.prix_annonce * l.quantite), 0) INTO v_montant FROM patient_reservation_ligne l WHERE l.reservation_id = NEW.id;
        IF NEW.etat = 'retiree' THEN PERFORM cloud_patient_stat_ajouter(NEW.officine_id, 'retiree', '', 1, v_montant, now());
        ELSIF NEW.etat = 'annulee' THEN PERFORM cloud_patient_stat_ajouter(NEW.officine_id, 'annulee', coalesce(NEW.fin_auteur, 'inconnu'), 1, v_montant, now());
        ELSIF NEW.etat = 'expiree' THEN PERFORM cloud_patient_stat_ajouter(NEW.officine_id, 'echue', '', 1, v_montant, now());
        END IF;
    END IF;
    RETURN NULL;
END $$;
REVOKE ALL ON FUNCTION cloud_patient_stat_reservation() FROM PUBLIC;

-- 4.3 Compteurs : montant annoncé d'une réservation créée (les lignes arrivent après la réservation)
CREATE OR REPLACE FUNCTION cloud_patient_stat_reservation_ligne() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path TO 'public', 'pg_temp' AS $$
DECLARE v_off uuid;
BEGIN
    SELECT r.officine_id INTO v_off FROM patient_reservation r WHERE r.id = NEW.reservation_id;
    IF v_off IS NOT NULL THEN PERFORM cloud_patient_stat_ajouter(v_off, 'reservee', '', 0, NEW.prix_annonce * NEW.quantite, now()); END IF;
    RETURN NULL;
END $$;
REVOKE ALL ON FUNCTION cloud_patient_stat_reservation_ligne() FROM PUBLIC;

-- 4.4 Compteurs : jugement, déclin à la réception, signalement, ordonnance présentée à l'officine (choix ouvert)
CREATE OR REPLACE FUNCTION cloud_patient_stat_evenement() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path TO 'public', 'pg_temp' AS $$
BEGIN
    IF TG_TABLE_NAME = 'patient_jugement' THEN PERFORM cloud_patient_stat_ajouter(NEW.officine_id, NEW.decision, coalesce(NEW.motif, ''), 1, 0, now());
    ELSIF TG_TABLE_NAME = 'patient_refus_reception' THEN PERFORM cloud_patient_stat_ajouter(NEW.officine_id, 'declinee', NEW.motif, 1, 0, now());
    ELSIF TG_TABLE_NAME = 'patient_signalement' THEN PERFORM cloud_patient_stat_ajouter(NEW.officine_id, 'signalee', NEW.motif, 1, 0, now());
    ELSIF TG_TABLE_NAME = 'patient_dossier_choix' THEN
        IF NEW.etat = 'ouvert' AND OLD.etat IS DISTINCT FROM 'ouvert' THEN PERFORM cloud_patient_stat_ajouter(NEW.officine_id, 'recue', '', 1, 0, now()); END IF;
    END IF;
    RETURN NULL;
END $$;
REVOKE ALL ON FUNCTION cloud_patient_stat_evenement() FROM PUBLIC;

-- ---- 5. Reprise de l'existant (avant la création des déclencheurs : pas de double compte ; une seule fois) ----
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM patient_stat_meta WHERE cle = 'reprise_100') THEN RETURN; END IF;
    INSERT INTO patient_stat_jour AS t (officine_id, jour, indicateur, motif, wilaya_code, nombre, montant)
    SELECT e.officine_id, (e.quand AT TIME ZONE 'Africa/Algiers')::date, e.indicateur, e.motif, max(o.wilaya_code), sum(e.n), sum(e.m)
    FROM (
        SELECT c.officine_id, c.ouvert_le AS quand, 'recue' AS indicateur, ''::text AS motif, 1::bigint AS n, 0::numeric AS m FROM patient_dossier_choix c WHERE c.ouvert_le IS NOT NULL
        UNION ALL SELECT j.officine_id, j.juge_le, j.decision, coalesce(j.motif, ''), 1, 0 FROM patient_jugement j
        UNION ALL SELECT f.officine_id, f.refuse_le, 'declinee', f.motif, 1, 0 FROM patient_refus_reception f
        UNION ALL SELECT s.officine_id, s.signale_le, 'signalee', s.motif, 1, 0 FROM patient_signalement s
        UNION ALL SELECT r.officine_id, r.cree_le, 'reservee', '', 1, 0 FROM patient_reservation r
        UNION ALL SELECT r.officine_id, r.cree_le, 'reservee', '', 0, l.prix_annonce * l.quantite FROM patient_reservation r JOIN patient_reservation_ligne l ON l.reservation_id = r.id
        UNION ALL SELECT r.officine_id, r.retiree_le, 'retiree', '', 1, coalesce((SELECT sum(l.prix_annonce * l.quantite) FROM patient_reservation_ligne l WHERE l.reservation_id = r.id), 0)
                  FROM patient_reservation r WHERE r.etat = 'retiree' AND r.retiree_le IS NOT NULL
        UNION ALL SELECT r.officine_id, r.fin_le, CASE r.etat WHEN 'annulee' THEN 'annulee' ELSE 'echue' END, CASE r.etat WHEN 'annulee' THEN r.fin_auteur ELSE '' END, 1,
                         coalesce((SELECT sum(l.prix_annonce * l.quantite) FROM patient_reservation_ligne l WHERE l.reservation_id = r.id), 0)
                  FROM patient_reservation r WHERE r.etat IN ('annulee', 'expiree') AND r.fin_le IS NOT NULL
    ) e LEFT JOIN reseau_officine o ON o.officine_id = e.officine_id
    GROUP BY e.officine_id, (e.quand AT TIME ZONE 'Africa/Algiers')::date, e.indicateur, e.motif
    ON CONFLICT (officine_id, jour, indicateur, motif) DO UPDATE SET nombre = t.nombre + excluded.nombre, montant = t.montant + excluded.montant;
    INSERT INTO patient_stat_meta (cle, valeur) VALUES ('reprise_100', 'faite');
END $$;

-- ---- 6. Création des déclencheurs ----
DROP TRIGGER IF EXISTS trg_patient_reservation_fin ON patient_reservation;
CREATE TRIGGER trg_patient_reservation_fin BEFORE UPDATE ON patient_reservation FOR EACH ROW EXECUTE FUNCTION cloud_patient_reservation_fin();
DROP TRIGGER IF EXISTS trg_patient_reservation_stat ON patient_reservation;
CREATE TRIGGER trg_patient_reservation_stat AFTER INSERT OR UPDATE OF etat ON patient_reservation FOR EACH ROW EXECUTE FUNCTION cloud_patient_stat_reservation();
DROP TRIGGER IF EXISTS trg_patient_reservation_ligne_stat ON patient_reservation_ligne;
CREATE TRIGGER trg_patient_reservation_ligne_stat AFTER INSERT ON patient_reservation_ligne FOR EACH ROW EXECUTE FUNCTION cloud_patient_stat_reservation_ligne();
DROP TRIGGER IF EXISTS trg_patient_jugement_stat ON patient_jugement;
CREATE TRIGGER trg_patient_jugement_stat AFTER INSERT ON patient_jugement FOR EACH ROW EXECUTE FUNCTION cloud_patient_stat_evenement();
DROP TRIGGER IF EXISTS trg_patient_refus_reception_stat ON patient_refus_reception;
CREATE TRIGGER trg_patient_refus_reception_stat AFTER INSERT ON patient_refus_reception FOR EACH ROW EXECUTE FUNCTION cloud_patient_stat_evenement();
DROP TRIGGER IF EXISTS trg_patient_signalement_stat ON patient_signalement;
CREATE TRIGGER trg_patient_signalement_stat AFTER INSERT ON patient_signalement FOR EACH ROW EXECUTE FUNCTION cloud_patient_stat_evenement();
DROP TRIGGER IF EXISTS trg_patient_dossier_choix_stat ON patient_dossier_choix;
CREATE TRIGGER trg_patient_dossier_choix_stat AFTER UPDATE OF etat ON patient_dossier_choix FOR EACH ROW EXECUTE FUNCTION cloud_patient_stat_evenement();

-- ---- 7. Lecture ----
-- Cœur de lecture (interne, sans contrôle de session : testé directement ; aucun droit). Seuil d'anonymat k = 5 officines distinctes.
-- Sections : statut (cle ok | insuffisant), meta (officines ; donnees_depuis), entonnoir, rejet (cle = motif ; indicateur non_conforme | declinee),
-- annulation (cle = auteur), wilaya (cle = code, libelle = nom ; indicateurs recue, retiree, annulee ; code vide = « Autres wilayas »), evolution (debut = début de semaine ou de mois).
CREATE OR REPLACE FUNCTION cloud_patient_stat_lire(p_du date, p_au date, p_wilaya text, p_grain text)
RETURNS TABLE(section text, cle text, libelle text, indicateur text, officines integer, debut date, nombre bigint, montant numeric)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path TO 'public', 'pg_temp' AS $$
#variable_conflict use_column
DECLARE k constant integer := 5; v_off integer; v_wil text := nullif(btrim(coalesce(p_wilaya, '')), ''); v_depuis date;
BEGIN
    IF p_du IS NULL OR p_au IS NULL OR p_du > p_au OR p_au - p_du > 366 THEN RAISE EXCEPTION 'période invalide' USING ERRCODE = '22023'; END IF;
    IF p_grain IS NULL OR p_grain NOT IN ('semaine', 'mois') THEN RAISE EXCEPTION 'grain invalide' USING ERRCODE = '22023'; END IF;
    IF v_wil IS NOT NULL AND v_wil !~ '^[0-9]{2}$' THEN RAISE EXCEPTION 'wilaya invalide' USING ERRCODE = '22023'; END IF;
    SELECT count(DISTINCT s.officine_id) INTO v_off FROM patient_stat_jour s WHERE s.jour BETWEEN p_du AND p_au AND (v_wil IS NULL OR s.wilaya_code = v_wil);
    IF v_off < k THEN
        RETURN QUERY SELECT 'statut'::text, 'insuffisant'::text, NULL::text, NULL::text, NULL::integer, NULL::date, NULL::bigint, NULL::numeric;
        RETURN;
    END IF;
    SELECT min(s.jour) INTO v_depuis FROM patient_stat_jour s;
    RETURN QUERY SELECT 'statut'::text, 'ok'::text, NULL::text, NULL::text, NULL::integer, NULL::date, NULL::bigint, NULL::numeric;
    RETURN QUERY SELECT 'meta'::text, 'officines'::text, NULL::text, NULL::text, v_off, NULL::date, NULL::bigint, NULL::numeric;
    RETURN QUERY SELECT 'meta'::text, 'donnees_depuis'::text, NULL::text, NULL::text, NULL::integer, v_depuis, NULL::bigint, NULL::numeric;
    RETURN QUERY SELECT 'entonnoir'::text, s.indicateur, s.indicateur, s.indicateur, NULL::integer, NULL::date, sum(s.nombre)::bigint, sum(s.montant)
        FROM patient_stat_jour s WHERE s.jour BETWEEN p_du AND p_au AND (v_wil IS NULL OR s.wilaya_code = v_wil) GROUP BY s.indicateur;
    RETURN QUERY SELECT 'rejet'::text, s.motif, s.motif, s.indicateur, NULL::integer, NULL::date, sum(s.nombre)::bigint, sum(s.montant)
        FROM patient_stat_jour s WHERE s.jour BETWEEN p_du AND p_au AND (v_wil IS NULL OR s.wilaya_code = v_wil) AND s.indicateur IN ('non_conforme', 'declinee')
        GROUP BY s.motif, s.indicateur;
    RETURN QUERY SELECT 'annulation'::text, s.motif, s.motif, s.indicateur, NULL::integer, NULL::date, sum(s.nombre)::bigint, sum(s.montant)
        FROM patient_stat_jour s WHERE s.jour BETWEEN p_du AND p_au AND (v_wil IS NULL OR s.wilaya_code = v_wil) AND s.indicateur = 'annulee'
        GROUP BY s.motif, s.indicateur;
    IF v_wil IS NULL THEN
        RETURN QUERY
        WITH base AS (SELECT coalesce(s.wilaya_code, '') AS w, s.officine_id, s.indicateur, s.nombre FROM patient_stat_jour s WHERE s.jour BETWEEN p_du AND p_au),
             grp AS (SELECT b.w, count(DISTINCT b.officine_id) AS n FROM base b GROUP BY b.w),
             vis AS (SELECT g.w FROM grp g WHERE g.n >= k AND g.w <> ''),
             b2 AS (SELECT CASE WHEN b.w IN (SELECT w FROM vis) THEN b.w ELSE '' END AS g, b.officine_id, b.indicateur, b.nombre FROM base b),
             agg AS (SELECT x.g, count(DISTINCT x.officine_id) AS n FROM b2 x GROUP BY x.g HAVING x.g <> '' OR count(DISTINCT x.officine_id) >= k)
        SELECT 'wilaya'::text, a.g, CASE a.g WHEN '' THEN 'Autres wilayas' ELSE coalesce(rw.nom, a.g) END, i.ind, a.n::integer, NULL::date,
               coalesce((SELECT sum(x.nombre) FROM b2 x WHERE x.g = a.g AND x.indicateur = i.ind), 0)::bigint, NULL::numeric
        FROM agg a CROSS JOIN (VALUES ('recue'), ('retiree'), ('annulee')) AS i(ind) LEFT JOIN ref_wilaya rw ON rw.code = a.g;
    END IF;
    RETURN QUERY
        WITH e AS (SELECT CASE p_grain WHEN 'semaine' THEN date_trunc('week', s.jour::timestamp)::date ELSE date_trunc('month', s.jour::timestamp)::date END AS d,
                          s.officine_id, s.indicateur, s.nombre, s.montant
                   FROM patient_stat_jour s WHERE s.jour BETWEEN p_du AND p_au AND (v_wil IS NULL OR s.wilaya_code = v_wil)),
             ok AS (SELECT x.d FROM e x GROUP BY x.d HAVING count(DISTINCT x.officine_id) >= k)
        SELECT 'evolution'::text, NULL::text, NULL::text, x.indicateur, NULL::integer, x.d, sum(x.nombre)::bigint, sum(x.montant)
        FROM e x WHERE x.d IN (SELECT d FROM ok) GROUP BY x.d, x.indicateur ORDER BY x.d, x.indicateur;
END $$;
REVOKE ALL ON FUNCTION cloud_patient_stat_lire(date, date, text, text) FROM PUBLIC;
COMMENT ON FUNCTION cloud_patient_stat_lire(date, date, text, text) IS 'Tracodex Qarib (script 100) : lecture agrégée des compteurs, seuil d''anonymat k = 5 officines (wilaya, évolution, total) ; interne, appelée par cloud_ecran_patient_statistiques ; aucun droit.';

-- Lecture éditeur : session éditeur exigée (comme les autres écrans de l'éditeur)
CREATE OR REPLACE FUNCTION cloud_ecran_patient_statistiques(p_empreinte_jeton text, p_du date, p_au date, p_wilaya text, p_grain text)
RETURNS TABLE(section text, cle text, libelle text, indicateur text, officines integer, debut date, nombre bigint, montant numeric)
LANGUAGE plpgsql SECURITY DEFINER SET search_path TO 'public', 'pg_temp' AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT * FROM cloud_patient_stat_lire(p_du, p_au, p_wilaya, p_grain);
END $$;
REVOKE ALL ON FUNCTION cloud_ecran_patient_statistiques(text, date, date, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_patient_statistiques(text, date, date, text, text) TO pharma_cloud_ecrans;
COMMENT ON FUNCTION cloud_ecran_patient_statistiques(text, date, date, text, text) IS 'Tracodex Qarib (script 100) : statistiques agrégées pour l''éditeur (entonnoir, rejets par motif, annulations par auteur, par wilaya code et nom, évolution) ; seuil d''anonymat k = 5 officines ; jamais d''officine nommée, d''employé ni de pseudonyme.';

