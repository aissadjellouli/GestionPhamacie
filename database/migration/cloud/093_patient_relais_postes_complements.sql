-- =====================================================================
-- 093 -- Tracodex Qarib, étape « Ordonnance et réservation », lot C5 (suite) : fonctions centrales manquantes pour le relais vers le service patient
--   et pour le poste (« go vague 3 » du titulaire, 2026-12-04 ; plan docs/taches/2026-12-01-application-patient/plan-p1-p2.md, § 6.3 ; contrat du relais :
--   src/Pharma.Shared/Patient/RelaisPatientV1.cs).
--   * Relais (API centrale -> service patient) :
--       cloud_patient_dossier_par_ref        dossier central d'une ordonnance du service patient (ref_externe + pseudonyme) ;
--       cloud_patient_relais_vue             vue d'un dossier à la forme DossierVueV1 du relais (états chez_choix_n, motif, réservations avec officine, rang, limite et
--                                            lignes nommées, manquants, proposition avec son origine), SANS le code (le code en clair n'est qu'une fois dans la file) ;
--       cloud_patient_annuaire_officines     officines adhérentes avec commune (identifiant, noms fr et ar), wilaya (code, nom fr et ar) et clé publique Qarib ;
--       cloud_patient_compte_supprimer       compte supprimé dans le service patient (par le patient ou par l'entretien des comptes inactifs, 2 ans) : dossiers actifs
--                                            annulés, photos effacées, dossiers effacés (sauf ceux qui attendent encore un accusé d'effacement d'une officine : prénom neutralisé) ;
--       patient_recours.ref_externe          identifiant du recours donné par le service patient ; cloud_patient_recours_deposer_externe (idempotent, retrouve la
--                                            sanction active) et cloud_patient_recours_reference (retour du service).
--   * Postes (certificat de l'officine) :
--       cloud_poste_patient_activation_lire  autorise la LECTURE du QR d'activation au comptoir (service ouvert, forme du jeton, 30 lectures par 10 minutes et par
--                                            officine) ; le prénom et les 4 derniers chiffres viennent du service patient (événement « activation_resume »), jamais
--                                            du central, qui ne connaît ni le téléphone ni ces chiffres ; aucun jeton gardé ;
--       cloud_poste_patient_complements      compléments à confirmer par l'officine avec TOUTES leurs lignes (une requête) ;
--       cloud_poste_patient_proposition      lignes manquantes à compléter et échéance de la proposition du pharmacien 1.
--   Aucune donnée existante modifiée ; une colonne et une table ajoutées. Retour : retour/093_patient_relais_postes_complements_retour.sql. Prérequis : 092. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_patient_minuteurs()') IS NULL OR to_regprocedure('public.cloud_patient_dossier_resume(uuid)') IS NULL
       OR to_regprocedure('public.cloud_poste_patient_activer(text,text,bigint)') IS NULL OR to_regclass('public.patient_recours') IS NULL THEN
        RAISE EXCEPTION 'Scripts 091 et 092 exigés avant 093. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Identifiant du recours donné par le service patient (idempotence du dépôt) ----
ALTER TABLE patient_recours ADD COLUMN IF NOT EXISTS ref_externe uuid;
CREATE UNIQUE INDEX IF NOT EXISTS ux_patient_recours_ref ON patient_recours (ref_externe) WHERE ref_externe IS NOT NULL;
COMMENT ON COLUMN patient_recours.ref_externe IS 'Script 093 : identifiant du recours donné par le service patient (un dépôt rejoué ne crée pas un second recours) ; vide pour un recours antérieur au script.';

-- ---- 2. Lectures du QR d'activation au comptoir (limite par officine ; jamais le jeton) ----
CREATE TABLE IF NOT EXISTS patient_activation_lecture (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    officine_id  uuid        NOT NULL REFERENCES officine (id),
    le           timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_patient_activation_lecture ON patient_activation_lecture (officine_id, le DESC);
COMMENT ON TABLE patient_activation_lecture IS 'Tracodex Qarib (script 093) : lectures de QR d''activation par officine (limite 30 par 10 minutes) ; ni jeton, ni nom, ni numéro ; effacée après 2 heures à chaque lecture ; aucun droit direct.';

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE patient_activation_lecture ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON patient_activation_lecture FROM PUBLIC;
    REVOKE ALL ON SEQUENCE patient_activation_lecture_id_seq FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON patient_activation_lecture FROM %I', r);
            EXECUTE format('REVOKE ALL ON SEQUENCE patient_activation_lecture_id_seq FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- ---- 3. Relais : retrouver un dossier, en donner la vue ----
CREATE OR REPLACE FUNCTION cloud_patient_dossier_par_ref(p_pseudonyme text, p_ref text) RETURNS uuid
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT d.id FROM patient_dossier d WHERE d.ref_externe = p_ref AND d.pseudonyme = p_pseudonyme
$$;
COMMENT ON FUNCTION cloud_patient_dossier_par_ref(text, text) IS 'Tracodex Qarib (script 093) : dossier central d''une ordonnance du service patient (ref_externe) ET de ce pseudonyme ; vide sinon ; interne au relais.';

-- Vue d'un dossier à la forme du relais (DossierVueV1). Le code n'y est JAMAIS : il part une seule fois (file « code », vidé à l'accusé).
-- États : « chez_choix » devient chez_choix_1 à 3 ; le motif n'est rendu que s'il fait partie des motifs du relais ; réservations annulées écartées ; rang 1 =
-- réservation principale, rang 2 = complément ; manquants = lignes « à voir au comptoir » ou « manquant partout » ; proposition = complément qui attend le patient
-- (origine « ajout_patient » rendue « choix_patient » : le patient l'a choisie lui-même).
-- Garde de rejeu (revue du 2026-12-14) : définition remplacée par le script central 137 (Qarib sans prix, psychotrope reconnu par sa
-- classe) ; rejouer ce script après 137 ne la ramène pas en arrière (marqueur : « Script 137 » dans la définition).
DO $rejeu137$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_patient_relais_vue(uuid)')) LIKE '%Script 137%' THEN
        RAISE NOTICE 'cloud_patient_relais_vue : définition plus récente (script 137) gardée';
    ELSE
        EXECUTE $def$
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
$def$;
    END IF;
END $rejeu137$;
COMMENT ON FUNCTION cloud_patient_relais_vue(uuid) IS 'Tracodex Qarib (script 093) : vue d''un dossier à la forme DossierVueV1 du relais (jamais le code, jamais la photo) ; l''API centrale y ajoute les codes de la file « code » ; interne au relais.';

-- Annuaire des officines adhérentes à la forme du relais : une officine sans commune du référentiel ou sans adresse n'est pas proposée (le service refuse un annuaire invalide)
CREATE OR REPLACE FUNCTION cloud_patient_annuaire_officines()
RETURNS TABLE (officine_id uuid, nom text, adresse text, commune_id integer, commune_nom text, commune_nom_ar text, wilaya_code text, wilaya_nom text, wilaya_nom_ar text,
               cle_publique text)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT a.officine_id, a.nom, btrim(ro.adresse), c.id, c.nom, c.nom_ar, a.wilaya_code, a.wilaya_nom, w.nom_ar, a.cle_publique
    FROM cloud_patient_officines_adherentes(NULL) a
    JOIN reseau_officine ro ON ro.officine_id = a.officine_id
    JOIN ref_commune c ON c.id = ro.commune_id AND c.wilaya_code = ro.wilaya_code
    LEFT JOIN ref_wilaya w ON w.code = a.wilaya_code
    WHERE coalesce(btrim(ro.adresse), '') <> '' AND a.nom IS NOT NULL AND a.wilaya_nom IS NOT NULL
    ORDER BY a.wilaya_code, c.nom, a.officine_id
$$;
COMMENT ON FUNCTION cloud_patient_annuaire_officines() IS 'Tracodex Qarib (script 093) : officines adhérentes à « ordonnance et réservation » avec commune, wilaya (code ET nom, noms arabes) et clé publique Qarib, pour l''événement « officines » du relais ; vide si le service est fermé.';

-- ---- 4. Compte supprimé dans le service patient (patient, ou entretien des comptes inactifs depuis 2 ans) ----
-- Les dossiers non terminés sont annulés (réservations annulées, photos effacées, ordres d'effacement aux officines) ; les messages encore à remettre à ce pseudonyme sont
-- accusés (plus de compte pour les recevoir) ; les dossiers sont effacés, sauf ceux dont une officine n'a pas encore accusé l'effacement (leur prénom est neutralisé,
-- la purge les effacera ensuite). Les refus comptés et les sanctions restent : ils suivent leurs règles de conservation (R27, clôture). Retourne le nombre de dossiers effacés.
CREATE OR REPLACE FUNCTION cloud_patient_compte_supprimer(p_pseudonyme text) RETURNS integer
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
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
END $$;
COMMENT ON FUNCTION cloud_patient_compte_supprimer(text) IS 'Tracodex Qarib (script 093) : compte supprimé dans le service patient (suppression par le patient ou compte inactif depuis 2 ans) : dossiers annulés, photos effacées, dossiers effacés ; refus comptés et sanctions gardés selon leurs règles ; retourne le nombre de dossiers effacés.';

-- ---- 5. Recours : dépôt idempotent venu du service patient, et retour de sa réponse ----
-- Décision contestée : « suspension » (suspension ou blocage sur signalement) ou « cloture ». Statuts : ok, deja (même ref : recours déjà déposé), format, inactive (aucune
-- sanction de ce type n'est en cours), inconnu, et ceux de cloud_patient_recours_deposer.
CREATE OR REPLACE FUNCTION cloud_patient_recours_deposer_externe(p_ref uuid, p_pseudonyme text, p_decision text, p_texte text) RETURNS TABLE (statut text, recours_id bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_id bigint; v_sanction bigint; v_texte text := coalesce(nullif(btrim(coalesce(p_texte, '')), ''), 'Recours déposé sans commentaire'); r record;
BEGIN
    IF p_ref IS NULL OR p_pseudonyme IS NULL OR p_pseudonyme !~ '^[A-Za-z0-9_-]{8,64}$' OR p_decision IS NULL OR p_decision NOT IN ('suspension', 'cloture') THEN
        RETURN QUERY SELECT 'format'::text, NULL::bigint; RETURN;
    END IF;
    SELECT x.id INTO v_id FROM patient_recours x WHERE x.ref_externe = p_ref;
    IF v_id IS NOT NULL THEN RETURN QUERY SELECT 'deja'::text, v_id; RETURN; END IF;
    SELECT s.id INTO v_sanction FROM patient_sanction s
    WHERE s.pseudonyme = p_pseudonyme AND s.levee_le IS NULL AND (s.fin IS NULL OR s.fin > now())
      AND ((p_decision = 'cloture' AND s.type = 'cloture') OR (p_decision = 'suspension' AND s.type IN ('suspension_signalement', 'blocage_signalement')))
    ORDER BY s.id DESC LIMIT 1;
    IF v_sanction IS NULL THEN RETURN QUERY SELECT 'inactive'::text, NULL::bigint; RETURN; END IF;
    SELECT * INTO r FROM cloud_patient_recours_deposer(p_pseudonyme, v_sanction, v_texte);
    IF r.statut = 'ok' THEN UPDATE patient_recours SET ref_externe = p_ref WHERE id = r.recours_id; END IF;
    RETURN QUERY SELECT r.statut, r.recours_id;
END $$;
COMMENT ON FUNCTION cloud_patient_recours_deposer_externe(uuid, text, text, text) IS 'Tracodex Qarib (script 093) : recours déposé dans le service patient (identifiant du service gardé : rejeu sans doublon) ; retrouve la sanction active de la décision contestée ; le texte n''est jamais journalisé.';

CREATE OR REPLACE FUNCTION cloud_patient_recours_reference(p_recours bigint) RETURNS uuid
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$ SELECT r.ref_externe FROM patient_recours r WHERE r.id = p_recours $$;
COMMENT ON FUNCTION cloud_patient_recours_reference(bigint) IS 'Tracodex Qarib (script 093) : identifiant du recours dans le service patient, pour lui remettre la réponse de l''éditeur ; vide pour un recours antérieur au script.';

-- ---- 6. Postes ----
-- Lecture du QR d'activation : autorisation seulement (le prénom et les 4 derniers chiffres viennent du service patient, par l'API centrale). Statuts : ok, format, ferme, limite.
CREATE OR REPLACE FUNCTION cloud_poste_patient_activation_lire(p_certificat text, p_jeton text, p_employe bigint) RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); n integer;
BEGIN
    IF p_employe IS NULL OR p_jeton IS NULL OR p_jeton !~ '^[A-Za-z0-9_-]{16,128}$' THEN RETURN QUERY SELECT 'format'::text; RETURN; END IF;
    IF NOT cloud_patient_ouvert() THEN RETURN QUERY SELECT 'ferme'::text; RETURN; END IF;
    DELETE FROM patient_activation_lecture l WHERE l.le < now() - interval '2 hours';
    SELECT count(*) INTO n FROM patient_activation_lecture l WHERE l.officine_id = v_off AND l.le > now() - interval '10 minutes';
    IF n >= 30 THEN
        PERFORM cloud_journaliser(v_off, NULL, 'patient_activation_limite', 'trop de lectures de QR d''activation en peu de temps : lecture bloquée quelques minutes');
        RETURN QUERY SELECT 'limite'::text; RETURN;
    END IF;
    INSERT INTO patient_activation_lecture (officine_id) VALUES (v_off);
    RETURN QUERY SELECT 'ok'::text;
END $$;
COMMENT ON FUNCTION cloud_poste_patient_activation_lire(text, text, bigint) IS 'Tracodex Qarib (script 093) : autorise la lecture d''un QR d''activation au comptoir (service ouvert, forme du jeton, 30 lectures par 10 minutes et par officine) ; le prénom et les 4 derniers chiffres viennent du service patient ; aucun jeton gardé.';

-- Compléments à confirmer par l'officine, avec leurs lignes (T9 : le prénom seulement, jamais la photo). Une ligne par ligne demandée.
CREATE OR REPLACE FUNCTION cloud_poste_patient_complements(p_certificat text)
RETURNS TABLE (complement_id bigint, dossier_id uuid, libelle_patient text, prenom text, etat text, recu_le timestamptz, echeance timestamptz, ligne smallint, libelle text,
               quantite integer, cle text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
        SELECT k.id, d.id, cloud_patient_libelle(d.pseudonyme, v_off), d.prenom, k.etat, greatest(d.modifie_le, k.proposee_le), k.echeance, l.ligne, l.libelle, l.quantite, l.cle
        FROM patient_complement k JOIN patient_dossier d ON d.id = k.dossier_id
        JOIN patient_complement_ligne cl ON cl.complement_id = k.id JOIN patient_dossier_ligne l ON l.dossier_id = k.dossier_id AND l.ligne = cl.ligne
        WHERE k.officine_id = v_off AND k.etat = 'en_confirmation' AND d.etat = 'complement_en_confirmation'
        ORDER BY greatest(d.modifie_le, k.proposee_le), k.id, l.ligne;
END $$;
COMMENT ON FUNCTION cloud_poste_patient_complements(text) IS 'Tracodex Qarib (script 093) : compléments à confirmer par l''officine du certificat, avec leurs lignes (prénom seulement, jamais la photo : T9).';

-- Lignes manquantes à compléter et échéance de la proposition du pharmacien 1 (les officines viennent de cloud_poste_patient_officines_proposables). Statuts : ok, inconnu, etat.
CREATE OR REPLACE FUNCTION cloud_poste_patient_proposition(p_certificat text, p_dossier uuid)
RETURNS TABLE (statut text, echeance timestamptz, ligne smallint, libelle text, quantite integer, cle text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); d patient_dossier;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier;
    IF NOT FOUND OR NOT EXISTS (SELECT 1 FROM patient_jugement j WHERE j.dossier_id = p_dossier AND j.officine_id = v_off AND j.decision = 'conforme') THEN
        RETURN QUERY SELECT 'inconnu'::text, NULL::timestamptz, NULL::smallint, NULL::text, NULL::integer, NULL::text; RETURN;
    END IF;
    IF d.etat <> 'complement_en_proposition' THEN
        RETURN QUERY SELECT 'etat'::text, NULL::timestamptz, NULL::smallint, NULL::text, NULL::integer, NULL::text; RETURN;
    END IF;
    RETURN QUERY SELECT 'ok'::text, d.echeance, l.ligne, l.libelle, l.quantite, l.cle
        FROM patient_dossier_ligne l WHERE l.dossier_id = p_dossier AND l.etat = 'manquant' ORDER BY l.ligne;
END $$;
COMMENT ON FUNCTION cloud_poste_patient_proposition(text, uuid) IS 'Tracodex Qarib (script 093) : lignes manquantes à compléter et échéance de la proposition, pour le pharmacien 1 (jugement conforme de cette officine exigé).';

-- ---- 7. Droits : rien pour PUBLIC ; l'API n'exécute que le relais et les postes ----
REVOKE ALL ON FUNCTION cloud_patient_dossier_par_ref(text, text), cloud_patient_relais_vue(uuid), cloud_patient_annuaire_officines(), cloud_patient_compte_supprimer(text),
    cloud_patient_recours_deposer_externe(uuid, text, text, text), cloud_patient_recours_reference(bigint), cloud_poste_patient_activation_lire(text, text, bigint),
    cloud_poste_patient_complements(text), cloud_poste_patient_proposition(text, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_patient_dossier_par_ref(text, text), cloud_patient_relais_vue(uuid), cloud_patient_annuaire_officines(), cloud_patient_compte_supprimer(text),
    cloud_patient_recours_deposer_externe(uuid, text, text, text), cloud_patient_recours_reference(bigint), cloud_poste_patient_activation_lire(text, text, bigint),
    cloud_poste_patient_complements(text), cloud_poste_patient_proposition(text, uuid) TO pharma_cloud_api;
