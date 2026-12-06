-- =====================================================================
-- 099 -- Tracodex Qarib : refus d'une ordonnance à la réception, SANS ouvrir la photo (décision du titulaire du 2026-12-05, « go C », lot C1)
--   * patient_refus_reception : refus par l'officine (motif de la liste fermée, employé local, date) ; statistiques de l'éditeur. Le commentaire
--     libre reste à l'officine (jamais au central) ; le motif n'est JAMAIS montré au patient.
--   * cloud_poste_patient_decliner(certificat, dossier, motif, employé) : seulement par l'officine du choix en cours, tant que la photo n'a pas été
--     ouverte (aucune prise) ; sinon il faut juger ou signaler. La demande passe au choix suivant du patient (cloud_patient_choix_suivant, 097 :
--     ordre d'effacement de la photo à l'officine), ou se clôt « sans réponse » s'il n'y en a plus.
--   Statuts : ok, format, inconnu (pas le choix en cours de cette officine), ouverte (photo déjà ouverte : juger ou signaler).
--   Aucune donnée existante modifiée. Retour : retour/099_patient_refus_reception_retour.sql. Idempotent ; rejouable. A exécuter après 098.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_patient_choix_suivant(uuid)') IS NULL OR to_regprocedure('public.cloud_patient_limites()') IS NULL THEN
        RAISE EXCEPTION 'Passer 097 et 098 avant 099. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS patient_refus_reception (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    dossier_id  uuid        NOT NULL REFERENCES patient_dossier (id) ON DELETE CASCADE,
    officine_id uuid        NOT NULL REFERENCES officine (id),
    rang        smallint    NOT NULL CONSTRAINT ck_patient_refus_reception_rang CHECK (rang BETWEEN 1 AND 3),
    employe_id  bigint      NOT NULL,
    motif       text        NOT NULL CONSTRAINT ck_patient_refus_reception_motif CHECK (motif IN ('pas_de_pharmacien', 'fermeture', 'surcharge', 'autre')),
    refuse_le   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_patient_refus_reception UNIQUE (dossier_id, rang)
);
CREATE INDEX IF NOT EXISTS ix_patient_refus_reception_officine ON patient_refus_reception (officine_id, refuse_le);
COMMENT ON TABLE patient_refus_reception IS 'Tracodex Qarib (script 099) : ordonnance déclinée par l''officine sans ouvrir la photo (motif de la liste fermée, jamais montré au patient) ; statistiques de l''éditeur';

CREATE OR REPLACE FUNCTION cloud_poste_patient_decliner(p_certificat text, p_dossier uuid, p_motif text, p_employe bigint)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); d patient_dossier; c patient_dossier_choix;
BEGIN
    IF p_employe IS NULL OR p_motif IS NULL OR p_motif NOT IN ('pas_de_pharmacien', 'fermeture', 'surcharge', 'autre') THEN
        RETURN QUERY SELECT 'format'::text; RETURN;
    END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text; RETURN; END IF;
    SELECT * INTO c FROM patient_dossier_choix x
    WHERE x.dossier_id = p_dossier AND x.rang = d.choix_courant AND x.officine_id = v_off AND x.etat IN ('ouvert', 'accuse');
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text; RETURN; END IF;
    -- Photo déjà ouverte (prise par un pharmacien) : décliner n'est plus possible, il faut juger ou signaler
    IF c.pris_par IS NOT NULL THEN RETURN QUERY SELECT 'ouverte'::text; RETURN; END IF;
    INSERT INTO patient_refus_reception (dossier_id, officine_id, rang, employe_id, motif) VALUES (p_dossier, v_off, c.rang, p_employe, p_motif)
    ON CONFLICT (dossier_id, rang) DO NOTHING;
    PERFORM cloud_patient_choix_suivant(p_dossier);
    -- Jamais le motif dans le journal de sécurité
    PERFORM cloud_journaliser(v_off, NULL, 'patient_refus_reception', 'ordonnance déclinée à la réception par l''officine (passage au choix suivant)');
    RETURN QUERY SELECT 'ok'::text;
END $$;
COMMENT ON FUNCTION cloud_poste_patient_decliner(text, uuid, text, bigint) IS 'Tracodex Qarib (script 099) : refus à la réception sans ouvrir la photo, passage au choix suivant du patient';

REVOKE ALL ON FUNCTION cloud_poste_patient_decliner(text, uuid, text, bigint) FROM PUBLIC;
REVOKE ALL ON patient_refus_reception FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_patient_decliner(text, uuid, text, bigint) TO pharma_cloud_api;
