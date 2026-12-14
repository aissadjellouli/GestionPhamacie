-- =====================================================================
-- 095 -- Tracodex Qarib : retrait par code, réponse neutre et compteur des codes faux verrouillé
--   (audit sécurité A1, partie 2, constats Mineurs 3 et 4 ; « go corrections audit » du titulaire, 2026-12-05).
--   * cloud_poste_patient_retrait_ouvrir (092) : un code valide dans une AUTRE officine renvoie « inconnu », comme un code faux (plus de statut
--     « autre_officine » : une officine qui essaie des codes ne peut plus savoir qu'un code existe ailleurs). L'essai compte comme un code faux. La
--     distinction est gardée dans le journal de sécurité seulement (événement patient_code_autre_officine : aucun code, aucune autre officine,
--     aucune donnée du patient).
--   * Verrou pg_advisory_xact_lock par officine AVANT le comptage des codes faux : des saisies simultanées depuis plusieurs postes d'une même
--     officine ne peuvent plus dépasser code_faux_max (le verrou tient jusqu'à la fin de la transaction, donc jusqu'à l'essai noté).
--   Statuts rendus : ok, format, inconnu, deja_retiree, expiree, annulee, limite. Même signature et mêmes droits que le 092 (CREATE OR REPLACE) ;
--   aucune table ni donnée modifiée. Retour : retour/095_patient_retrait_code_neutre_verrou_retour.sql (remet la fonction du 092).
--   Prérequis : 092. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_poste_patient_retrait_ouvrir(text,text)') IS NULL OR to_regclass('public.patient_code_essai') IS NULL THEN
        RAISE EXCEPTION 'Script 092 exigé avant 095. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- Ouvre une réservation par son code (saisi ou scanné). Statuts : ok (une ligne par produit mis de côté), format, inconnu (code faux OU code d'une autre officine),
-- deja_retiree, expiree, annulee, limite (trop de codes faux récents : réessayer plus tard). Les messages d'erreur ne portent AUCUNE donnée du patient.
-- Garde de rejeu (revue du 2026-12-14) : définition remplacée par le script central 137 (Qarib sans prix, psychotrope reconnu par sa
-- classe) ; rejouer ce script après 137 ne la ramène pas en arrière (marqueur : « Script 137 » dans la définition).
DO $rejeu137$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_poste_patient_retrait_ouvrir(text,text)')) LIKE '%Script 137%' THEN
        RAISE NOTICE 'cloud_poste_patient_retrait_ouvrir : définition plus récente (script 137) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_patient_retrait_ouvrir(p_certificat text, p_code text)
RETURNS TABLE (statut text, reservation_id uuid, role text, prenom text, expire_le timestamptz, ligne smallint, produit_id bigint, quantite integer, prix numeric)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g patient_reglage_editeur; v_code text := cloud_patient_code_normaliser(p_code); v_h bytea; r patient_reservation; d patient_dossier; n integer; v_trouve boolean;
BEGIN
    IF v_code !~ '^[0-9A-HJKMNP-TV-Z]{8}$' THEN RETURN QUERY SELECT 'format'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    -- Une saisie à la fois par officine : le comptage, la décision et la note de l'essai faux forment un tout
    PERFORM pg_advisory_xact_lock(hashtextextended('patient_code_faux:' || v_off::text, 0));
    SELECT count(*) INTO n FROM patient_code_essai e WHERE e.officine_id = v_off AND e.resultat = 'faux' AND e.le > now() - make_interval(mins => g.code_faux_minutes);
    IF n >= g.code_faux_max THEN RETURN QUERY SELECT 'limite'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    v_h := cloud_patient_code_hmac(v_code);
    SELECT * INTO r FROM patient_reservation x WHERE x.code_hmac = v_h;
    v_trouve := FOUND;
    IF NOT v_trouve OR r.officine_id <> v_off THEN
        INSERT INTO patient_code_essai (officine_id, resultat) VALUES (v_off, 'faux');
        -- Distinction gardée au journal seulement : ni le code, ni l'autre officine, ni le patient
        IF v_trouve THEN PERFORM cloud_journaliser(v_off, NULL, 'patient_code_autre_officine', 'code de retrait valide dans une autre officine : réponse « inconnu » donnée'); END IF;
        IF n + 1 >= g.code_faux_max THEN PERFORM cloud_journaliser(v_off, NULL, 'patient_codes_faux', 'trop de codes de retrait faux en peu de temps : saisie bloquée quelques minutes'); END IF;
        RETURN QUERY SELECT 'inconnu'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric;
        RETURN;
    END IF;
    IF r.etat = 'retiree' THEN RETURN QUERY SELECT 'deja_retiree'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    IF r.etat = 'annulee' THEN RETURN QUERY SELECT 'annulee'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    IF r.etat = 'expiree' OR r.expire_le <= now() THEN RETURN QUERY SELECT 'expiree'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = r.dossier_id;
    RETURN QUERY SELECT 'ok'::text, r.id, r.role, d.prenom, r.expire_le, l.ligne, l.produit_id, l.quantite, l.prix_annonce
        FROM patient_reservation_ligne l WHERE l.reservation_id = r.id ORDER BY l.ligne;
END $$;
$def$;
    END IF;
END $rejeu137$;

REVOKE ALL ON FUNCTION cloud_poste_patient_retrait_ouvrir(text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_patient_retrait_ouvrir(text, text) TO pharma_cloud_api;
COMMENT ON FUNCTION cloud_poste_patient_retrait_ouvrir(text, text) IS 'Tracodex Qarib (script 095) : ouvre une réservation par son code (HMAC, lié à l''officine, 40 bits) ; codes faux comptés par officine sous verrou (limite réglable) ; un code d''une autre officine répond « inconnu » (distinction au journal seulement) ; aucune donnée du patient dans les refus.';
