-- =====================================================================
-- 094 -- Tracodex Qarib, étape « Ordonnance et réservation » : coupure de l'interrupteur de l'éditeur avec son motif
--   (décision du titulaire du 2026-12-05, option C ; écrans de l'éditeur, /patients).
--   * cloud_ecran_patient_couper(jeton, motif, empreinte du code) : coupe l'étape ; le motif est OBLIGATOIRE et journalisé.
--       'maintenance'  : les cinq cases préalables (R1, R4, R7, juriste, ANPDP) restent cochées : réouverture avec le code seulement (la charte reste exigée) ;
--       'conformite'   : problème de conformité : les cinq cases sont effacées, tout est à revérifier avant de rouvrir.
--     Statuts : ok, format (motif absent ou inconnu), inchange (déjà coupée et rien à effacer : aucun code consommé), puis ceux du code de confirmation.
--     Les contrôles passent AVANT le code ; session de l'éditeur exigée ; droit : écrans seulement, jamais PUBLIC.
--   cloud_ecran_patient_regler (091) n'est pas modifiée : elle sert toujours à l'ouverture ; l'écran n'appelle plus sa branche « couper ».
--   Aucune table ni donnée modifiée. Retour : retour/094_patient_coupure_motif_retour.sql. Prérequis : 091. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_ecran_patient_regler(text,boolean,boolean,boolean,boolean,boolean,boolean,text)') IS NULL THEN
        RAISE EXCEPTION 'Script 091 exigé avant 094. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE OR REPLACE FUNCTION cloud_ecran_patient_couper(p_empreinte_jeton text, p_motif text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; g patient_reglage_editeur;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('patient_reglage_editeur', 0));
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    r := CASE WHEN p_motif IS NULL OR p_motif NOT IN ('maintenance', 'conformite') THEN 'format'
              WHEN NOT g.active AND (p_motif = 'maintenance' OR NOT (g.case_r1 OR g.case_r4 OR g.case_r7 OR g.case_juriste OR g.case_anpdp)) THEN 'inchange' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_interrupteur', 'refus', 'coupure:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE patient_reglage_editeur SET active = false,
        case_r1 = CASE WHEN p_motif = 'conformite' THEN false ELSE case_r1 END, case_r4 = CASE WHEN p_motif = 'conformite' THEN false ELSE case_r4 END,
        case_r7 = CASE WHEN p_motif = 'conformite' THEN false ELSE case_r7 END, case_juriste = CASE WHEN p_motif = 'conformite' THEN false ELSE case_juriste END,
        case_anpdp = CASE WHEN p_motif = 'conformite' THEN false ELSE case_anpdp END,
        modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_interrupteur', 'ok', 'desactive:' || p_motif);
    PERFORM cloud_journaliser(NULL, NULL, 'patient_desactive',
        CASE p_motif WHEN 'maintenance' THEN 'Tracodex Qarib « ordonnance et réservation » coupé par l''éditeur pour maintenance : les cinq conditions restent levées'
                     ELSE 'Tracodex Qarib « ordonnance et réservation » coupé par l''éditeur pour un problème de conformité : les cinq conditions sont à revérifier' END);
    RETURN QUERY SELECT 'ok'::text;
END $$;

REVOKE ALL ON FUNCTION cloud_ecran_patient_couper(text, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_patient_couper(text, text, text) TO pharma_cloud_ecrans;
COMMENT ON FUNCTION cloud_ecran_patient_couper(text, text, text) IS 'Tracodex Qarib (script 094) : coupure de l''interrupteur avec motif obligatoire (maintenance : les 5 cases restent ; conformite : les 5 cases sont effacées), journalisée ; session de l''éditeur ; statuts ok, format, inchange puis ceux du code.';
