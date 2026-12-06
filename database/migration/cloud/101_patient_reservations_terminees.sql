-- =====================================================================
-- 101 -- Tracodex Qarib : réservations TERMINÉES d'une officine (annulées ou échues), avec l'auteur de la fin.
-- Prérequis : script 100 (colonnes fin_auteur, fin_employe, fin_le de patient_reservation).
-- cloud_poste_patient_reservations (096) ne rend que les réservations actives : le poste ne peut pas y lire POURQUOI une réservation a disparu.
-- Cette lecture, additive, rend pour CETTE officine seulement les réservations annulées ou échues depuis une date (8 jours par défaut, 31 au plus,
-- 200 au plus) : identifiants de réservation et de dossier, état, auteur de la fin, employé (identifiant local de l'officine) et date.
-- Jamais le prénom, le code, la photo, les lignes ni les prix. Aucune table, aucune colonne, aucune fonction existante modifiée. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $m$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'patient_reservation' AND column_name = 'fin_auteur') THEN
        RAISE EXCEPTION '101 : le script 100 doit être passé avant (colonne patient_reservation.fin_auteur absente)';
    END IF;
END $m$;

CREATE OR REPLACE FUNCTION cloud_poste_patient_reservations_terminees(p_certificat text, p_depuis timestamptz DEFAULT NULL)
RETURNS TABLE (reservation_id uuid, dossier_id uuid, etat text, fin_auteur text, fin_employe bigint, fin_le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE
    v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
    v_depuis timestamptz := COALESCE(p_depuis, now() - interval '8 days');
BEGIN
    IF v_depuis < now() - interval '31 days' OR v_depuis > now() + interval '1 day' THEN
        RAISE EXCEPTION 'Tracodex Qarib : date de départ hors de la fenêtre permise (31 jours).' USING ERRCODE = '22023';
    END IF;
    RETURN QUERY
        SELECT x.id, x.dossier_id, x.etat, COALESCE(x.fin_auteur, 'inconnu'), x.fin_employe, COALESCE(x.fin_le, x.cree_le)
        FROM patient_reservation x
        WHERE x.officine_id = v_off AND x.etat IN ('annulee', 'expiree') AND COALESCE(x.fin_le, x.cree_le) >= v_depuis
        ORDER BY COALESCE(x.fin_le, x.cree_le) DESC, x.id
        LIMIT 200;   -- les 200 plus récentes : celles que le poste vient de voir disparaître
END $$;
COMMENT ON FUNCTION cloud_poste_patient_reservations_terminees(text, timestamptz) IS 'Tracodex Qarib (script 101) : réservations annulées ou échues de l''officine depuis une date (8 jours par défaut, 31 au plus, 200 au plus, les plus récentes) avec l''auteur de la fin (patient, employe, echeance, signalement, compte_supprime, central, inconnu) et l''employé (identifiant local) ; jamais le prénom, le code, les lignes ni les prix.';

REVOKE ALL ON FUNCTION cloud_poste_patient_reservations_terminees(text, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_patient_reservations_terminees(text, timestamptz) TO pharma_cloud_api;
