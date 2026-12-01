-- =====================================================================
-- 082 — Tracodex Qarib, lot C2 : publication par l'API centrale (correctifs du script 080)
--   Constaté au lot C2 (2026-12-01) : deux points du 080 ne permettent pas à l'API centrale de remplir son rôle.
--   1. Purge du journal des envois : le 080 réserve cloud_vitrine_envoi_purger au propriétaire, alors que le service de publication de
--      l'API centrale doit l'appeler chaque jour (décision C1 : « purge des envois appelée par C2 »). Droit EXECUTE accordé au rôle de
--      l'API (pharma_cloud_api) ; la fonction garde ses propres bornes (30 jours au moins, 92 par défaut, dernier envoi appliqué toujours
--      gardé). Elle n'efface que le journal des envois (ajout seul, purge seule autorisée par la fonction).
--   2. Poste : la route GET /api/v1/vitrine/etat doit dire depuis quand l'officine est visible. cloud_poste_vitrine_etat ne le rend
--      pas. Nouvelle fonction cloud_poste_vitrine_publiee_depuis(certificat) : date à partir de laquelle l'officine remplit toutes
--      les conditions (la plus récente entre la date de son accord et l'ouverture du service par l'éditeur), NULL si elle n'est pas
--      publiable. C'est la date des conditions, pas celle d'un envoi : la vitrine l'affiche au plus tard à l'envoi suivant (6 minutes).
--   Aucune table, aucune donnée modifiée. Idempotent et rejouable. À passer après 080. Retour : retour/082_vitrine_publication_central_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_vitrine_envoi_purger(integer)') IS NULL OR to_regprocedure('public.cloud_poste_vitrine_etat(text)') IS NULL
       OR to_regprocedure('public.cloud_vitrine_evaluer(uuid)') IS NULL OR to_regprocedure('public.cloud_reseau_exiger_certificat(text)') IS NULL THEN
        RAISE EXCEPTION 'Script 080 exigé avant 082. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Date depuis laquelle l'officine du certificat est visible (NULL : non publiable) ----
CREATE OR REPLACE FUNCTION cloud_poste_vitrine_publiee_depuis(p_certificat text) RETURNS timestamptz
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_motif text; v_depuis timestamptz;
BEGIN
    SELECT e.motif INTO v_motif FROM cloud_vitrine_evaluer(v_off) e;
    IF v_motif IS DISTINCT FROM 'ok' THEN RETURN NULL; END IF;
    -- cloud_vitrine_evaluer rend l'officine posée telle qu'elle était : la lecture du miroir cloisonné reste celle de l'appelant
    SELECT greatest(p.accord_le, g.active_le) INTO v_depuis
    FROM vitrine_publication p CROSS JOIN vitrine_reglage g
    WHERE p.officine_id = v_off AND p.id = 1 AND p.sync_absente_le IS NULL AND g.id = 1;
    RETURN v_depuis;
END $$;

-- ---- 2. Droits ----
REVOKE ALL ON FUNCTION cloud_poste_vitrine_publiee_depuis(text) FROM PUBLIC;
DO $droits$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN
        GRANT EXECUTE ON FUNCTION cloud_poste_vitrine_publiee_depuis(text), cloud_vitrine_envoi_purger(integer) TO pharma_cloud_api;
    END IF;
END $droits$;

COMMENT ON FUNCTION cloud_poste_vitrine_publiee_depuis(text) IS 'Tracodex Qarib (script 082) : date depuis laquelle l''officine du certificat remplit les conditions de publication (la plus récente entre son accord et l''ouverture du service), NULL si elle n''est pas publiable ; pour le poste.';
COMMENT ON FUNCTION cloud_vitrine_envoi_purger(integer) IS 'Tracodex Qarib (script 080, droit à l''API par le 082) : purge du journal des envois (92 jours par défaut, 30 minimum ; le dernier appliqué est toujours gardé) ; appelée chaque jour par le service de publication de l''API centrale.';
