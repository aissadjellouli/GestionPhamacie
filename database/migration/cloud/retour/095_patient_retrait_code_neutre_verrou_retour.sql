-- =====================================================================
-- Retour arrière du script central 095 (retrait par code : réponse neutre et compteur verrouillé)
--   Remet cloud_poste_patient_retrait_ouvrir telle que le 092 la définit : « autre_officine » est de nouveau rendu pour un code d'une autre officine,
--   et le compteur des codes faux n'est plus verrouillé. Même signature et mêmes droits : le client de l'officine n'a rien à changer.
--   Aucune donnée touchée. Rejouable sans erreur. Prérequis : 092.
-- =====================================================================
SET client_encoding = 'UTF8';

CREATE OR REPLACE FUNCTION cloud_poste_patient_retrait_ouvrir(p_certificat text, p_code text)
RETURNS TABLE (statut text, reservation_id uuid, role text, prenom text, expire_le timestamptz, ligne smallint, produit_id bigint, quantite integer, prix numeric)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g patient_reglage_editeur; v_code text := cloud_patient_code_normaliser(p_code); v_h bytea; r patient_reservation; d patient_dossier; n integer; v_trouve boolean;
BEGIN
    IF v_code !~ '^[0-9A-HJKMNP-TV-Z]{8}$' THEN RETURN QUERY SELECT 'format'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT count(*) INTO n FROM patient_code_essai e WHERE e.officine_id = v_off AND e.resultat = 'faux' AND e.le > now() - make_interval(mins => g.code_faux_minutes);
    IF n >= g.code_faux_max THEN RETURN QUERY SELECT 'limite'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    v_h := cloud_patient_code_hmac(v_code);
    SELECT * INTO r FROM patient_reservation x WHERE x.code_hmac = v_h;
    v_trouve := FOUND;
    IF NOT v_trouve OR r.officine_id <> v_off THEN
        INSERT INTO patient_code_essai (officine_id, resultat) VALUES (v_off, 'faux');
        IF n + 1 >= g.code_faux_max THEN PERFORM cloud_journaliser(v_off, NULL, 'patient_codes_faux', 'trop de codes de retrait faux en peu de temps : saisie bloquée quelques minutes'); END IF;
        RETURN QUERY SELECT CASE WHEN NOT v_trouve THEN 'inconnu' ELSE 'autre_officine' END, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric;
        RETURN;
    END IF;
    IF r.etat = 'retiree' THEN RETURN QUERY SELECT 'deja_retiree'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    IF r.etat = 'annulee' THEN RETURN QUERY SELECT 'annulee'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    IF r.etat = 'expiree' OR r.expire_le <= now() THEN RETURN QUERY SELECT 'expiree'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = r.dossier_id;
    RETURN QUERY SELECT 'ok'::text, r.id, r.role, d.prenom, r.expire_le, l.ligne, l.produit_id, l.quantite, l.prix_annonce
        FROM patient_reservation_ligne l WHERE l.reservation_id = r.id ORDER BY l.ligne;
END $$;

REVOKE ALL ON FUNCTION cloud_poste_patient_retrait_ouvrir(text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_patient_retrait_ouvrir(text, text) TO pharma_cloud_api;
COMMENT ON FUNCTION cloud_poste_patient_retrait_ouvrir(text, text) IS 'Tracodex Qarib (script 092) : ouvre une réservation par son code (HMAC, lié à l''officine, 40 bits) ; codes faux comptés par officine (limite réglable) ; aucune donnée du patient dans les refus.';
