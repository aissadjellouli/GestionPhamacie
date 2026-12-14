-- =====================================================================
-- Retour du 132 -- engagement de confidentialité de l'intervenant technique. Remet la session du technicien (106) et l'affectation (106)
-- dans leur version d'avant, retire les fonctions de l'engagement, puis les deux tables (versions et acceptations).
-- REFUSÉ s'il reste une acceptation : ce sont des preuves (signature électronique simple), jamais effacées par ce retour.
-- A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE des scripts. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $garde$
DECLARE n bigint := 0;
BEGIN
    IF to_regclass('public.engagement_intervenant_acceptation') IS NOT NULL THEN
        EXECUTE 'SELECT count(*) FROM engagement_intervenant_acceptation' INTO n;
    END IF;
    IF n > 0 THEN
        RAISE EXCEPTION 'Retour du 132 refusé : des acceptations de l''engagement sont gardées (preuves). Rien n''a été modifié.';
    END IF;
END $garde$;

-- Versions d'avant le 132 (script 106), recopiées telles quelles
CREATE OR REPLACE FUNCTION cloud_ecran_technicien(p_empreinte_jeton text, OUT session_id bigint, OUT compte_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_session_ouverte(p_empreinte_jeton);
    IF v.role <> 'technicien' THEN
        RAISE EXCEPTION 'écran réservé au technicien' USING ERRCODE = '42501';
    END IF;
    session_id := v.session_id; compte_id := v.compte_id;
END $$;
COMMENT ON FUNCTION cloud_ecran_technicien(text) IS 'Session ouverte d''un compte technicien (script 106), sinon erreur 42501.';

CREATE OR REPLACE FUNCTION cloud_ecran_matinter_affecter(p_empreinte_jeton text, p_intervention bigint, p_technicien uuid, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record; v_nom text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT i.id, i.statut, i.officine_id INTO x FROM materiel_intervention i WHERE i.id = p_intervention FOR UPDATE;
    IF p_technicien IS NOT NULL THEN SELECT c.nom INTO v_nom FROM compte_distant c WHERE c.id = p_technicien AND c.role = 'technicien' AND c.actif; END IF;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.statut IN ('terminee', 'annulee') THEN 'fige'
              WHEN p_technicien IS NOT NULL AND v_nom IS NULL THEN 'technicien' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_intervention', 'refus', 'affecter:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_intervention i SET technicien_id = p_technicien, statut = CASE WHEN i.statut = 'ouverte' THEN 'prise_en_charge' ELSE i.statut END,
           pris_le = coalesce(i.pris_le, now()), modifie_le = now()
    WHERE i.id = p_intervention;
    PERFORM cloud_materiel_intervention_suivre(p_intervention, v.compte_id, 'affectee',
        CASE WHEN v_nom IS NULL THEN 'prise en charge par l''éditeur' ELSE 'affectée à ' || v_nom END);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'materiel_intervention', 'ok', 'affectee:' || p_intervention);
    RETURN QUERY SELECT 'ok'::text;
END $$;
COMMENT ON FUNCTION cloud_ecran_matinter_affecter(text, bigint, uuid, text) IS NULL;

DROP FUNCTION IF EXISTS cloud_ecran_engagement_techniciens(text);
DROP FUNCTION IF EXISTS cloud_ecran_techengagement_accepter(text, integer, text, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_techengagement_texte(text, text);
DROP FUNCTION IF EXISTS cloud_ecran_techengagement_etat(text);
DROP FUNCTION IF EXISTS cloud_ecran_technicien_session(text);
DROP TABLE IF EXISTS engagement_intervenant_acceptation;
DROP TABLE IF EXISTS engagement_intervenant_version;
DROP FUNCTION IF EXISTS cloud_engagement_a_jour(uuid);
DROP FUNCTION IF EXISTS cloud_engagement_version_en_vigueur();
DROP FUNCTION IF EXISTS cloud_engagement_ajout_seul();
DROP FUNCTION IF EXISTS cloud_engagement_societe_valide(text);
DROP FUNCTION IF EXISTS cloud_engagement_remplir(text, text, text, integer);
DROP FUNCTION IF EXISTS cloud_engagement_empreinte(text);
DROP FUNCTION IF EXISTS cloud_engagement_normaliser(text);
