-- =====================================================================
-- 098 -- Tracodex Qarib : limites d'envoi des ordonnances réglables par l'éditeur (décision du titulaire du 2026-12-05, « go A B », lot B1)
--   * patient_reglage_editeur : ordonnances_actives_max (ordonnances en cours par patient, défaut 3, 1 à 20) et ordonnances_jour_max
--     (envois par patient sur 24 heures glissantes, défaut 10, 1 à 50). Valeurs par défaut identiques à celles du service patient.
--   * cloud_ecran_patient_delais : les deux limites s'ajoutent aux délais et seuils (mêmes contrôles : clés fermées, bornes, code de l'éditeur, journal).
--   * cloud_ecran_patient_etat : deux colonnes de plus (le type de retour change : recréée, droits redonnés).
--   * cloud_patient_limites() : lue par le relais du central (rôle pharma_cloud_api), qui les remet au service patient ; celui-ci les applique
--     aux NOUVEAUX envois seulement (aucune ordonnance déjà envoyée n'est refusée après coup).
--   Aucune donnée existante modifiée. Retour : retour/098_patient_limites_envoi_retour.sql. Idempotent ; rejouable. A exécuter après 097.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.patient_reglage_editeur') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'patient_reglage_editeur' AND column_name = 'non_retiree_suspension_jours') THEN
        RAISE EXCEPTION 'Passer 096_patient_ticket_non_retiree.sql avant 098. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE patient_reglage_editeur ADD COLUMN IF NOT EXISTS ordonnances_actives_max smallint NOT NULL DEFAULT 3;
ALTER TABLE patient_reglage_editeur ADD COLUMN IF NOT EXISTS ordonnances_jour_max smallint NOT NULL DEFAULT 10;
DO $contraintes$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_patient_reglage_editeur_actives_max') THEN
        ALTER TABLE patient_reglage_editeur ADD CONSTRAINT ck_patient_reglage_editeur_actives_max CHECK (ordonnances_actives_max BETWEEN 1 AND 20);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_patient_reglage_editeur_jour_max') THEN
        ALTER TABLE patient_reglage_editeur ADD CONSTRAINT ck_patient_reglage_editeur_jour_max CHECK (ordonnances_jour_max BETWEEN 1 AND 50);
    END IF;
END $contraintes$;
COMMENT ON COLUMN patient_reglage_editeur.ordonnances_actives_max IS 'Tracodex Qarib (script 098) : ordonnances en cours au plus par patient (1 à 20), appliqué par le service patient aux nouveaux envois';
COMMENT ON COLUMN patient_reglage_editeur.ordonnances_jour_max IS 'Tracodex Qarib (script 098) : envois au plus par patient sur 24 heures glissantes (1 à 50), appliqué par le service patient aux nouveaux envois';
CREATE OR REPLACE FUNCTION cloud_ecran_patient_delais(p_empreinte_jeton text, p_valeurs jsonb, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE
    v record; r text; g patient_reglage_editeur; n patient_reglage_editeur; k text; v_cles text[] := ARRAY['delai_choix_minutes', 'delai_proposition_minutes', 'delai_confirmation_minutes',
        'delai_accord_minutes', 'refus_confirmation_max', 'refus_seuil_cloture', 'refus_periode_jours', 'blocage_signalement_jours', 'blocage_cloture_jours', 'infirmes_seuil',
        'infirmes_jours', 'recours_jours', 'renvois_max', 'photo_jours_max', 'horaire_defaut_debut_min', 'horaire_defaut_fin_min', 'conservation_dossier_jours',
        'code_faux_max', 'code_faux_minutes',
        'non_retiree_seuil_rappel', 'non_retiree_seuil_suspension', 'non_retiree_periode_jours', 'non_retiree_suspension_jours',
        'ordonnances_actives_max', 'ordonnances_jour_max'];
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
            n.non_retiree_seuil_rappel := coalesce((p_valeurs ->> 'non_retiree_seuil_rappel')::int, g.non_retiree_seuil_rappel);
            n.non_retiree_seuil_suspension := coalesce((p_valeurs ->> 'non_retiree_seuil_suspension')::int, g.non_retiree_seuil_suspension);
            n.non_retiree_periode_jours := coalesce((p_valeurs ->> 'non_retiree_periode_jours')::int, g.non_retiree_periode_jours);
            n.non_retiree_suspension_jours := coalesce((p_valeurs ->> 'non_retiree_suspension_jours')::int, g.non_retiree_suspension_jours);
            n.ordonnances_actives_max := coalesce((p_valeurs ->> 'ordonnances_actives_max')::int, g.ordonnances_actives_max);
            n.ordonnances_jour_max := coalesce((p_valeurs ->> 'ordonnances_jour_max')::int, g.ordonnances_jour_max);
            r := CASE WHEN n.delai_choix_minutes NOT BETWEEN 5 AND 240 OR n.delai_proposition_minutes NOT BETWEEN 1 AND 120 OR n.delai_confirmation_minutes NOT BETWEEN 5 AND 240
                           OR n.delai_accord_minutes NOT BETWEEN 5 AND 240 OR n.refus_confirmation_max NOT BETWEEN 1 AND 5 OR n.refus_seuil_cloture NOT BETWEEN 3 AND 20
                           OR n.refus_periode_jours NOT BETWEEN 1 AND 365 OR n.blocage_signalement_jours NOT BETWEEN 30 AND 3650 OR n.blocage_cloture_jours NOT BETWEEN 30 AND 3650
                           OR n.infirmes_seuil NOT BETWEEN 1 AND 50 OR n.infirmes_jours NOT BETWEEN 7 AND 365 OR n.recours_jours NOT BETWEEN 1 AND 60
                           OR n.renvois_max NOT BETWEEN 0 AND 5 OR n.photo_jours_max NOT BETWEEN 1 AND 7 OR n.horaire_defaut_debut_min NOT BETWEEN 0 AND 1439
                           OR n.horaire_defaut_fin_min NOT BETWEEN 1 AND 1440 OR n.horaire_defaut_fin_min <= n.horaire_defaut_debut_min
                           OR n.conservation_dossier_jours NOT BETWEEN 7 AND 365 OR n.code_faux_max NOT BETWEEN 3 AND 100 OR n.code_faux_minutes NOT BETWEEN 1 AND 240
                           OR n.non_retiree_seuil_rappel NOT BETWEEN 1 AND 20 OR n.non_retiree_seuil_suspension NOT BETWEEN 2 AND 50
                           OR n.non_retiree_seuil_suspension <= n.non_retiree_seuil_rappel OR n.non_retiree_periode_jours NOT BETWEEN 1 AND 365
                           OR n.non_retiree_suspension_jours NOT BETWEEN 1 AND 365
                           OR n.ordonnances_actives_max NOT BETWEEN 1 AND 20 OR n.ordonnances_jour_max NOT BETWEEN 1 AND 50 THEN 'bornes'
                      WHEN (n.delai_choix_minutes, n.delai_proposition_minutes, n.delai_confirmation_minutes, n.delai_accord_minutes, n.refus_confirmation_max, n.refus_seuil_cloture,
                            n.refus_periode_jours, n.blocage_signalement_jours, n.blocage_cloture_jours, n.infirmes_seuil, n.infirmes_jours, n.recours_jours, n.renvois_max,
                            n.photo_jours_max, n.horaire_defaut_debut_min, n.horaire_defaut_fin_min, n.conservation_dossier_jours, n.code_faux_max, n.code_faux_minutes,
                            n.non_retiree_seuil_rappel, n.non_retiree_seuil_suspension, n.non_retiree_periode_jours, n.non_retiree_suspension_jours,
                            n.ordonnances_actives_max, n.ordonnances_jour_max)
                           IS NOT DISTINCT FROM
                           (g.delai_choix_minutes, g.delai_proposition_minutes, g.delai_confirmation_minutes, g.delai_accord_minutes, g.refus_confirmation_max, g.refus_seuil_cloture,
                            g.refus_periode_jours, g.blocage_signalement_jours, g.blocage_cloture_jours, g.infirmes_seuil, g.infirmes_jours, g.recours_jours, g.renvois_max,
                            g.photo_jours_max, g.horaire_defaut_debut_min, g.horaire_defaut_fin_min, g.conservation_dossier_jours, g.code_faux_max, g.code_faux_minutes,
                            g.non_retiree_seuil_rappel, g.non_retiree_seuil_suspension, g.non_retiree_periode_jours, g.non_retiree_suspension_jours,
                            g.ordonnances_actives_max, g.ordonnances_jour_max) THEN 'inchange' END;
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
        non_retiree_seuil_rappel = n.non_retiree_seuil_rappel, non_retiree_seuil_suspension = n.non_retiree_seuil_suspension,
        non_retiree_periode_jours = n.non_retiree_periode_jours, non_retiree_suspension_jours = n.non_retiree_suspension_jours,
        ordonnances_actives_max = n.ordonnances_actives_max, ordonnances_jour_max = n.ordonnances_jour_max,
        modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_delais', 'ok', 'reglage');
    PERFORM cloud_journaliser(NULL, NULL, 'patient_delais', 'délais et seuils de Tracodex Qarib « ordonnance et réservation » changés par l''éditeur');
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- cloud_ecran_patient_etat : deux colonnes de plus (le type de retour change : recréée, droits redonnés)
DROP FUNCTION IF EXISTS cloud_ecran_patient_etat(text);
DROP FUNCTION IF EXISTS cloud_ecran_patient_etat(text);
CREATE OR REPLACE FUNCTION cloud_ecran_patient_etat(p_empreinte_jeton text)
RETURNS TABLE (active boolean, case_r1 boolean, case_r4 boolean, case_r7 boolean, case_juriste boolean, case_anpdp boolean, active_le timestamptz, active_par_libelle text,
               charte_version_exigee integer, charte_version_courante integer,
               delai_choix_minutes integer, delai_proposition_minutes integer, delai_confirmation_minutes integer, delai_accord_minutes integer,
               refus_confirmation_max integer, refus_seuil_cloture integer, refus_periode_jours integer, blocage_signalement_jours integer, blocage_cloture_jours integer,
               infirmes_seuil integer, infirmes_jours integer, recours_jours integer, renvois_max integer, photo_jours_max integer,
               horaire_defaut_debut_min integer, horaire_defaut_fin_min integer, conservation_dossier_jours integer, code_faux_max integer, code_faux_minutes integer,
               non_retiree_seuil_rappel integer, non_retiree_seuil_suspension integer, non_retiree_periode_jours integer, non_retiree_suspension_jours integer,
               ordonnances_actives_max integer, ordonnances_jour_max integer,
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
        g.photo_jours_max::int, g.horaire_defaut_debut_min::int, g.horaire_defaut_fin_min::int, g.conservation_dossier_jours, g.code_faux_max::int, g.code_faux_minutes::int,
        g.non_retiree_seuil_rappel::int, g.non_retiree_seuil_suspension::int, g.non_retiree_periode_jours, g.non_retiree_suspension_jours,
        g.ordonnances_actives_max::int, g.ordonnances_jour_max::int, g.modifie_le,
        -- Alerte « photos de plus de 7 jours » : doit rester à 0
        (SELECT count(*) FROM patient_enveloppe e WHERE e.contenu IS NOT NULL AND e.efface_avant < now()),
        (SELECT count(*) FROM patient_dossier d WHERE d.clos_le IS NULL),
        (SELECT count(*) FROM patient_signalement s WHERE s.etat = 'ouvert'),
        (SELECT count(*) FROM patient_recours r WHERE r.etat = 'ouvert'),
        (SELECT count(*) FROM (SELECT s.officine_id FROM patient_signalement s WHERE s.etat = 'infirme' AND s.decision_le > now() - make_interval(days => g.infirmes_jours)
                               GROUP BY s.officine_id HAVING count(*) >= g.infirmes_seuil) z);
END $$;

-- Limites remises au service patient par le relais du central
CREATE OR REPLACE FUNCTION cloud_patient_limites() RETURNS TABLE (ordonnances_actives_max integer, ordonnances_jour_max integer)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT g.ordonnances_actives_max::int, g.ordonnances_jour_max::int FROM patient_reglage_editeur g WHERE g.id = 1
$$;

REVOKE ALL ON FUNCTION cloud_ecran_patient_etat(text), cloud_patient_limites() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_patient_etat(text) TO pharma_cloud_ecrans;
GRANT EXECUTE ON FUNCTION cloud_patient_limites() TO pharma_cloud_api;