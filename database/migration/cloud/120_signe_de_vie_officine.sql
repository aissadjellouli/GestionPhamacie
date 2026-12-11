-- =====================================================================
-- 120 — Signe de vie d'une officine sans le pack G (décision du titulaire du 2026-12-11, « ok recommandations pack G », lot B2 ;
--       docs/offre-et-options.md, « Étude (b) », décision D2)
--   Une officine qui n'envoie aucun lot depuis officine_silence_jours (15 par défaut) est « silencieuse » : sa fiche est retirée de
--   Tracodex Qarib (cloud_vitrine_evaluer) et les ordonnances ne lui sont plus proposées (cloud_patient_officine_adherente). Sans le pack
--   G, une officine n'envoie que le périmètre réseau (script officine 228) : sans changement de ses réglages, plus aucun lot ne part.
--   * officine_epoque.dernier_contact_le : dernier échange descendant (POST /api/v1/echange, toutes les 1 à 5 minutes), noté au plus une
--     fois par heure par cloud_noter_contact() (officine posée par l'API : cloisonnement de la table, aucune officine en paramètre).
--   * Les deux fonctions ci-dessus sont reprises À L'IDENTIQUE (définitions du script 119), sauf la date lue : la plus récente du dernier
--     lot reçu et du dernier contact. dernier_recu_le garde son sens (dernier lot) pour les écrans et la supervision.
-- Idempotent. Retour arrière : retour/120_signe_de_vie_officine_retour.sql. Prérequis : 001 à 119.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_passage_legere_fiche(uuid)') IS NULL OR to_regprocedure('public.cloud_vitrine_evaluer(uuid)') IS NULL
       OR to_regprocedure('public.cloud_patient_officine_adherente(uuid)') IS NULL
       OR pg_get_functiondef('public.cloud_texte_sans_invisibles(text)'::regprocedure) LIKE '%cntrl%' THEN
        RAISE EXCEPTION 'Scripts 001 à 119 exigés avant 120. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE officine_epoque ADD COLUMN IF NOT EXISTS dernier_contact_le timestamptz;
COMMENT ON COLUMN officine_epoque.dernier_contact_le IS 'Script 120 : dernier échange descendant de l''officine (au plus une mise à jour par heure) ; signe de vie sans lot (officine sans le pack G).';

CREATE OR REPLACE FUNCTION cloud_noter_contact() RETURNS boolean
LANGUAGE sql SET search_path = public, pg_temp AS $$
    WITH m AS (
        UPDATE officine_epoque e SET dernier_contact_le = now()
        WHERE e.officine_id = cloud_officine_courante()
          AND e.epoque = (SELECT max(x.epoque) FROM officine_epoque x WHERE x.officine_id = cloud_officine_courante())
          AND (e.dernier_contact_le IS NULL OR e.dernier_contact_le < now() - interval '1 hour')
        RETURNING 1)
    SELECT EXISTS (SELECT 1 FROM m)
$$;
COMMENT ON FUNCTION cloud_noter_contact() IS 'Script 120 : note le contact de l''officine courante (app.officine_id), au plus une fois par heure ; vrai si noté.';
REVOKE ALL ON FUNCTION cloud_noter_contact() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_noter_contact() TO pharma_cloud_api;

COMMENT ON COLUMN vitrine_reglage.officine_silence_jours IS 'Une officine sans aucun lot reçu ni échange descendant (script 120) depuis ce nombre de jours (3 à 90, 15 par défaut) est retirée de la publication (motif silencieuse).';

CREATE OR REPLACE FUNCTION public.cloud_vitrine_evaluer(p_officine uuid) RETURNS TABLE(motif text, id_public text, fiche jsonb)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $_$
#variable_conflict use_column
DECLARE
    v_prec text := current_setting('app.officine_id', true);
    o officine; v_reg vitrine_reglage; p vitrine_publication; v_commune ref_commune;
    v_motif text; v_id text; v_fiche jsonb; v_semaine jsonb; v_exceptions jsonb; v_maj timestamptz; v_dernier timestamptz;
    v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    SELECT * INTO o FROM officine x WHERE x.id = p_officine;
    IF NOT FOUND OR o.resiliee_le IS NOT NULL THEN
        RETURN QUERY SELECT 'resiliee'::text, NULL::text, NULL::jsonb; RETURN;
    END IF;
    IF EXISTS (SELECT 1 FROM vitrine_exclusion x WHERE x.officine_id = p_officine AND x.levee_le IS NULL) THEN
        RETURN QUERY SELECT 'exclue'::text, NULL::text, NULL::jsonb; RETURN;
    END IF;
    SELECT * INTO v_reg FROM vitrine_reglage x WHERE x.id = 1;

    -- Miroirs cloisonnés (FORCE ROW LEVEL SECURITY) : l'officine est posée le temps de la lecture
    PERFORM set_config('app.officine_id', p_officine::text, true);
    SELECT * INTO p FROM vitrine_publication x WHERE x.officine_id = p_officine AND x.id = 1 AND x.sync_absente_le IS NULL;
    v_motif := CASE
        WHEN p.officine_id IS NULL OR NOT coalesce(p.accord, false) THEN 'sans_accord'
        WHEN p.charte_version IS NULL OR p.charte_version < v_reg.charte_version_exigee THEN 'charte_ancienne'
        WHEN NOT EXISTS (SELECT 1 FROM vitrine_charte c WHERE c.version = p.charte_version
                         AND p.charte_empreinte IN (c.empreinte_fr, c.empreinte_ar, c.empreinte_en)) THEN 'charte_incoherente'
        WHEN p.nom_public IS NULL OR p.adresse_publique IS NULL OR p.telephone_1 IS NULL THEN 'fiche_incomplete'
    END;
    IF v_motif IS NULL THEN
        SELECT c.* INTO v_commune FROM reseau_officine r JOIN ref_commune c ON c.id = r.commune_id AND c.wilaya_code = r.wilaya_code
        WHERE r.officine_id = p_officine;
        IF NOT FOUND THEN v_motif := 'sans_commune'; END IF;
    END IF;
    IF v_motif IS NULL THEN
        IF NOT cloud_vitrine_texte_valide(p.nom_public, 2, 120) OR NOT cloud_vitrine_texte_valide(p.adresse_publique, 1, 300)
           OR p.telephone_1 !~ '^0[0-9]{8,9}$' OR (p.telephone_2 IS NOT NULL AND p.telephone_2 !~ '^0[0-9]{8,9}$')
           OR p.feries IS NULL OR p.feries NOT IN ('ferme', 'normal')
           -- Semaine : chaque plage valide, aucune plage d'un même jour ne chevauche une autre
           OR EXISTS (SELECT 1 FROM vitrine_horaire h WHERE h.officine_id = p_officine AND h.sync_absente_le IS NULL
                      AND (h.jour BETWEEN 1 AND 7 AND h.plage BETWEEN 1 AND 3 AND h.debut_min BETWEEN 0 AND 1439
                           AND h.fin_min BETWEEN 1 AND 1440 AND h.fin_min > h.debut_min) IS NOT TRUE)
           OR EXISTS (SELECT 1 FROM vitrine_horaire a JOIN vitrine_horaire b ON b.officine_id = a.officine_id AND b.jour = a.jour AND b.plage > a.plage
                      AND b.sync_absente_le IS NULL AND a.debut_min < b.fin_min AND b.debut_min < a.fin_min
                      WHERE a.officine_id = p_officine AND a.sync_absente_le IS NULL)
           -- Exceptions utiles (qui finissent aujourd'hui ou plus tard, 60 jours d'avance au plus) : valides et sans recouvrement
           OR EXISTS (SELECT 1 FROM vitrine_exception x WHERE x.officine_id = p_officine AND x.sync_absente_le IS NULL AND x.au >= v_jour AND x.du <= v_jour + 60
                      AND (x.au >= x.du AND x.au - x.du <= 60
                           AND ((x.nature = 'fermee' AND x.plages IS NULL) OR (x.nature = 'horaires' AND cloud_vitrine_plages_valides(x.plages)))) IS NOT TRUE)
           OR EXISTS (SELECT 1 FROM vitrine_exception a JOIN vitrine_exception b ON b.officine_id = a.officine_id AND b.id > a.id AND b.sync_absente_le IS NULL
                      AND b.au >= v_jour AND b.du <= v_jour + 60 AND a.du <= b.au AND b.du <= a.au
                      WHERE a.officine_id = p_officine AND a.sync_absente_le IS NULL AND a.au >= v_jour AND a.du <= v_jour + 60) THEN
            v_motif := 'donnees_invalides';
        END IF;
    END IF;
    IF v_motif IS NULL THEN
        SELECT max(greatest(e.dernier_recu_le, e.dernier_contact_le)) INTO v_dernier FROM officine_epoque e WHERE e.officine_id = p_officine;
        IF v_dernier IS NULL OR v_dernier < now() - make_interval(days => v_reg.officine_silence_jours) THEN
            v_motif := 'silencieuse';
        END IF;
    END IF;

    IF v_motif IS NULL THEN
        v_motif := 'ok';
        v_id := cloud_vitrine_id_public(p_officine);
        SELECT coalesce(jsonb_agg(jsonb_build_object('jour', j.jour, 'plages', j.plages) ORDER BY j.jour), '[]'::jsonb) INTO v_semaine
        FROM (SELECT h.jour, jsonb_agg(jsonb_build_array(h.debut_min, h.fin_min) ORDER BY h.debut_min, h.fin_min) AS plages
              FROM vitrine_horaire h WHERE h.officine_id = p_officine AND h.sync_absente_le IS NULL GROUP BY h.jour) j;
        SELECT coalesce(jsonb_agg(jsonb_build_object('du', to_char(x.du, 'YYYY-MM-DD'), 'au', to_char(x.au, 'YYYY-MM-DD'), 'nature', x.nature,
                                  'plages', CASE WHEN x.nature = 'fermee' THEN '[]'::jsonb
                                                 ELSE (SELECT jsonb_agg(jsonb_build_array(x.plages[i], x.plages[i + 1]) ORDER BY i)
                                                       FROM generate_series(1, cardinality(x.plages), 2) AS i) END) ORDER BY x.du, x.au), '[]'::jsonb) INTO v_exceptions
        FROM (SELECT y.* FROM vitrine_exception y WHERE y.officine_id = p_officine AND y.sync_absente_le IS NULL AND y.au >= v_jour AND y.du <= v_jour + 60
              ORDER BY y.du, y.au LIMIT 60) x;
        v_maj := greatest(coalesce(p.modifie_le, p.sync_recu_le),
                          (SELECT max(h.modifie_le) FROM vitrine_horaire h WHERE h.officine_id = p_officine AND h.sync_absente_le IS NULL),
                          (SELECT max(x.cree_le) FROM vitrine_exception x WHERE x.officine_id = p_officine AND x.sync_absente_le IS NULL));
        v_fiche := jsonb_build_object('id', v_id, 'nom', p.nom_public, 'adresse', p.adresse_publique,
                                      'telephones', CASE WHEN p.telephone_2 IS NULL THEN jsonb_build_array(p.telephone_1) ELSE jsonb_build_array(p.telephone_1, p.telephone_2) END,
                                      'commune', v_commune.id, 'feries', p.feries, 'semaine', v_semaine, 'exceptions', v_exceptions,
                                      'majLe', to_char(v_maj AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'));
    END IF;
    PERFORM set_config('app.officine_id', coalesce(v_prec, ''), true);
    RETURN QUERY SELECT v_motif, v_id, v_fiche;
END $_$;

CREATE OR REPLACE FUNCTION public.cloud_patient_officine_adherente(p_officine uuid) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE v_prec text := current_setting('app.officine_id', true); v_ok boolean; v_exigee integer; v_silence integer;
BEGIN
    IF p_officine IS NULL THEN RETURN false; END IF;
    IF NOT EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NULL)
       OR EXISTS (SELECT 1 FROM vitrine_exclusion x WHERE x.officine_id = p_officine AND x.levee_le IS NULL) THEN
        RETURN false;
    END IF;
    SELECT g.charte_version_exigee INTO v_exigee FROM patient_reglage_editeur g WHERE g.id = 1;
    SELECT v.officine_silence_jours INTO v_silence FROM vitrine_reglage v WHERE v.id = 1;
    PERFORM set_config('app.officine_id', p_officine::text, true);
    SELECT EXISTS (SELECT 1 FROM patient_reglage r WHERE r.officine_id = p_officine AND r.id = 1 AND r.sync_absente_le IS NULL
                   AND coalesce(r.active, false) AND coalesce(r.accord, false) AND r.retrait_le IS NULL AND r.charte_version >= coalesce(v_exigee, 1))
       AND EXISTS (SELECT 1 FROM patient_cle c WHERE c.officine_id = p_officine AND c.sync_absente_le IS NULL AND c.retiree_le IS NULL)
       AND EXISTS (SELECT 1 FROM officine_epoque e WHERE e.officine_id = p_officine AND greatest(e.dernier_recu_le, e.dernier_contact_le) >= now() - make_interval(days => coalesce(v_silence, 15)))
    INTO v_ok;
    PERFORM set_config('app.officine_id', coalesce(v_prec, ''), true);
    RETURN coalesce(v_ok, false);
END $$;
