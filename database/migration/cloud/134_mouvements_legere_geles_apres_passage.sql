-- =====================================================================
-- 134 -- Mouvements d'une officine légère gelés après son passage au logiciel complet (revue de code du 2026-12-13)
--   La reprise (scripts 127 et 129) compte dans le solde d'ouverture les seuls mouvements confirmés ; les règlements « à confirmer » et les
--   échanges contestables sont montrés « gelés », hors du solde. Jusqu'ici l'officine équipée pouvait encore les confirmer ou les contester
--   après le passage (cloud_poste_legere_traiter, script 124) : les soldes des deux officines divergeaient, la reprise n'étant faite qu'une fois.
--   Désormais, dès le passage (officine_legere.passee_equipee_le, script 116), la réponse est « fige » (statut déjà connu du poste), sauf le
--   renvoi d'une décision déjà prise (« ok », inchangé). cloud_legere_passee(officine) : fonction interne, aucun droit.
--   Même signature et même type de retour que le 124. Rejeu : 124 puis 134. Prérequis : 001 à 133. Idempotent.
--   Retour : retour/134_mouvements_legere_geles_apres_passage_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_poste_legere_traiter(text,text,uuid,text,text,bigint)') IS NULL
       OR to_regprocedure('public.cloud_reseau_groupe_stock_vue_purger()') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'officine_legere' AND column_name = 'passee_equipee_le') THEN
        RAISE EXCEPTION 'Passer les scripts centraux 001 à 133 avant 134. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- Vrai si l'officine légère est passée au logiciel complet (interne)
CREATE OR REPLACE FUNCTION cloud_legere_passee(p_legere uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM officine_legere l WHERE l.officine_id = p_legere AND l.passee_equipee_le IS NOT NULL)
$$;

-- Réponse du poste (124) : gelée après le passage de la légère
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
        -- Script 134 : légère passée au logiciel complet : mouvement gelé (hors du solde d'ouverture repris, jamais changé ensuite)
        IF cloud_legere_passee(g.legere) THEN RETURN 'fige'; END IF;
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
        IF cloud_legere_passee(e.legere) THEN RETURN 'fige'; END IF;   -- Script 134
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
    REVOKE ALL ON FUNCTION cloud_legere_passee(uuid) FROM PUBLIC;
    REVOKE ALL ON FUNCTION cloud_poste_legere_traiter(text, text, uuid, text, text, bigint) FROM PUBLIC;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN
        REVOKE ALL ON FUNCTION cloud_poste_legere_traiter(text, text, uuid, text, text, bigint) FROM pharma_cloud_ecrans;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN
        GRANT EXECUTE ON FUNCTION cloud_poste_legere_traiter(text, text, uuid, text, text, bigint) TO pharma_cloud_api;
    END IF;
END $droits$;

COMMENT ON FUNCTION cloud_legere_passee(uuid) IS 'Script 134 : vrai si l''officine légère est passée au logiciel complet ; interne, aucun droit.';
COMMENT ON FUNCTION cloud_poste_legere_traiter(text, text, uuid, text, text, bigint) IS 'Lot 6 H2-4 (script 124), script 134 : le poste confirme ou conteste un règlement de la légère, ou conteste la valeur d''une remise (30 jours) ; gelé après le passage de la légère au logiciel complet.';
