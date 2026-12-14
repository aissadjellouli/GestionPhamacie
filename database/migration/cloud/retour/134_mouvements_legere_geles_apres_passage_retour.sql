-- =====================================================================
-- Retour arrière du script central 134 (mouvements d'une officine légère gelés après son passage)
--   Rend la définition du 124 de cloud_poste_legere_traiter et retire cloud_legere_passee. Aucune donnée touchée.
--   A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE des scripts ; ce dossier n'est jamais lu par les outils
--   de mise à jour ni par 00_creer_base_centrale.ps1. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

CREATE OR REPLACE FUNCTION cloud_poste_legere_traiter(p_certificat text, p_nature text, p_id uuid, p_decision text, p_raison text, p_ref bigint)
RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g reglement_legere; e echange_legere; v_raison text := nullif(btrim(p_raison), '');
BEGIN
    IF p_decision = 'contester' AND (v_raison IS NULL OR char_length(v_raison) NOT BETWEEN 3 AND 300 OR v_raison ~ '[<>\r\n]') THEN RETURN 'raison'; END IF;
    IF p_nature = 'reglement' THEN
        SELECT * INTO g FROM reglement_legere x WHERE x.id = p_id AND x.confrere = v_off FOR UPDATE;
        IF g.id IS NULL THEN RETURN 'inconnu'; END IF;
        IF g.declare_par <> 'legere' OR p_decision IS NULL OR p_decision NOT IN ('confirmer', 'contester') THEN RETURN 'decision'; END IF;
        -- Renvoi d'une confirmation déjà prise (même règlement local) : ok
        IF g.etat = 'confirme' AND p_decision = 'confirmer' AND g.poste_ref = p_ref THEN RETURN 'ok'; END IF;
        IF g.etat = 'conteste' AND p_decision = 'contester' THEN RETURN 'ok'; END IF;
        IF g.etat <> 'annonce' THEN RETURN 'fige'; END IF;
        IF p_decision = 'confirmer' THEN
            IF p_ref IS NULL OR p_ref <= 0 OR EXISTS (SELECT 1 FROM reglement_legere x WHERE x.confrere = v_off AND x.poste_ref = p_ref) THEN RETURN 'reference'; END IF;
            UPDATE reglement_legere x SET etat = 'confirme', poste_ref = p_ref, traite_le = now(), modifie_le = now() WHERE x.id = p_id;
        ELSE
            UPDATE reglement_legere x SET etat = 'conteste', raison = v_raison, traite_le = now(), modifie_le = now() WHERE x.id = p_id;
        END IF;
        PERFORM cloud_journaliser(g.legere, NULL, CASE WHEN p_decision = 'confirmer' THEN 'legere_mouvement_confirme' ELSE 'legere_mouvement_conteste' END,
            format('règlement de %s DA %s par le confrère', to_char(g.montant, 'FM999999990.00'), CASE WHEN p_decision = 'confirmer' THEN 'confirmé' ELSE 'contesté' END));
        PERFORM cloud_journaliser(v_off, p_certificat, CASE WHEN p_decision = 'confirmer' THEN 'legere_mouvement_confirme' ELSE 'legere_mouvement_conteste' END,
            format('règlement de %s DA de l''officine légère %s', to_char(g.montant, 'FM999999990.00'), CASE WHEN p_decision = 'confirmer' THEN 'confirmé' ELSE 'contesté' END));
        RETURN 'ok';
    ELSIF p_nature = 'echange' THEN
        SELECT * INTO e FROM echange_legere x WHERE x.id = p_id AND x.confrere = v_off FOR UPDATE;
        IF e.id IS NULL THEN RETURN 'inconnu'; END IF;
        IF e.origine <> 'remise' OR p_decision IS DISTINCT FROM 'contester' THEN RETURN 'decision'; END IF;
        IF e.etat = 'contestee' THEN RETURN 'ok'; END IF;
        IF e.etat <> 'valide' OR e.echange_le < now() - interval '30 days' THEN RETURN 'fige'; END IF;
        UPDATE echange_legere x SET etat = 'contestee', conteste_raison = v_raison, conteste_le = now(), modifie_le = now() WHERE x.id = p_id;
        PERFORM cloud_journaliser(e.legere, NULL, 'legere_mouvement_conteste', format('valeur de la remise %s (%s DA) contestée par le confrère', coalesce(e.demande_numero, '?'), to_char(e.valeur, 'FM999999990.00')));
        PERFORM cloud_journaliser(v_off, p_certificat, 'legere_mouvement_conteste', format('valeur de la remise %s de l''officine légère contestée', coalesce(e.demande_numero, '?')));
        RETURN 'ok';
    END IF;
    RETURN 'decision';
END $$;

DO $droits$
BEGIN
    REVOKE ALL ON FUNCTION cloud_poste_legere_traiter(text, text, uuid, text, text, bigint) FROM PUBLIC;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN
        REVOKE ALL ON FUNCTION cloud_poste_legere_traiter(text, text, uuid, text, text, bigint) FROM pharma_cloud_ecrans;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN
        GRANT EXECUTE ON FUNCTION cloud_poste_legere_traiter(text, text, uuid, text, text, bigint) TO pharma_cloud_api;
    END IF;
END $droits$;

COMMENT ON FUNCTION cloud_poste_legere_traiter(text, text, uuid, text, text, bigint) IS 'Lot 6 H2-4 (script 124) : le poste confirme ou conteste un règlement de la légère, ou conteste la valeur d''une remise (30 jours).';
DROP FUNCTION IF EXISTS cloud_legere_passee(uuid);
