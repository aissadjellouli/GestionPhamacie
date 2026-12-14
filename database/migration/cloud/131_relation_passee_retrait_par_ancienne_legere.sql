-- =====================================================================
-- 131 -- Retrait d'une relation par une ancienne officine légère passée au logiciel complet (décision du titulaire du 2026-12-12)
--   Après le passage (scripts 116 et 129), les relations acceptées avant le passage continuent (cloud_relation_legere_passee) ; jusqu'ici
--   seule l'officine équipée pouvait les retirer (cloud_poste_relation_retirer, script 121). Désormais l'ancienne légère, depuis son poste :
--     * cloud_poste_relations_passees_legere(certificat) : relations acceptées avant son passage (officine, nom, wilaya, commune) ;
--     * cloud_poste_relation_passee_retirer(certificat, relation) : même effet qu'un retrait ordinaire (cloud_relation_legere_retirer du
--       121 : relation « retirée par l'officine légère », demandes ouvertes entre les deux annulées « Relation retirée », journal des deux
--       officines), plus une ligne « relation_passee_retiree » au journal de l'ancienne légère avec son certificat.
--       Statuts : ok (retirée, ou déjà close : même résultat), inconnu (pas une relation passée de cette officine).
--   Côté équipée, la relève existante (cloud_poste_relations) délie la fiche du confrère comme pour un retrait ordinaire.
--   Prérequis : 001 à 130. Idempotent. Retour : retour/131_relation_passee_retrait_par_ancienne_legere_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_relation_legere_passee(uuid,uuid)') IS NULL
       OR to_regprocedure('public.cloud_relation_legere_retirer(uuid,text,uuid,text)') IS NULL
       OR to_regprocedure('public.cloud_poste_reseau_groupe_stock_vues(text,integer,integer)') IS NULL THEN
        RAISE EXCEPTION 'Passer les scripts centraux 001 à 130 avant 131. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- Relations acceptées avant le passage de l'officine du certificat (ancienne légère) ; identité de l'autre officine (déjà connue d'elle)
CREATE OR REPLACE FUNCTION cloud_poste_relations_passees_legere(p_certificat text)
RETURNS TABLE (relation_id uuid, officine uuid, nom text, wilaya_code text, commune text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    -- Script 131
    RETURN QUERY
    SELECT r.id, r.equipee, coalesce(o.nom, f.libelle), o.wilaya_code, o.commune
    FROM relation_legere r
    JOIN officine f ON f.id = r.equipee
    LEFT JOIN reseau_officine o ON o.officine_id = r.equipee
    WHERE r.legere = v_off AND r.etat = 'acceptee' AND cloud_relation_legere_passee(r.equipee, r.legere)
    ORDER BY coalesce(o.nom, f.libelle), r.id
    LIMIT 200;
END $$;

-- Retrait par l'ancienne légère : même effet qu'un retrait ordinaire par l'officine légère
CREATE OR REPLACE FUNCTION cloud_poste_relation_passee_retirer(p_certificat text, p_relation uuid)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); r relation_legere; n integer;
BEGIN
    -- Script 131
    SELECT * INTO r FROM relation_legere x WHERE x.id = p_relation AND x.legere = v_off FOR UPDATE;
    IF NOT FOUND OR NOT EXISTS (SELECT 1 FROM officine_legere l WHERE l.officine_id = v_off AND l.passee_equipee_le IS NOT NULL) THEN
        RETURN QUERY SELECT 'inconnu'::text; RETURN;
    END IF;
    IF r.etat <> 'acceptee' THEN RETURN QUERY SELECT 'ok'::text; RETURN; END IF;   -- déjà close : même résultat
    IF NOT cloud_relation_legere_passee(r.equipee, r.legere) THEN RETURN QUERY SELECT 'inconnu'::text; RETURN; END IF;
    n := cloud_relation_legere_retirer(p_relation, 'legere', NULL, NULL);
    PERFORM cloud_journaliser(v_off, p_certificat, 'relation_passee_retiree',
        format('relation %s retirée depuis le poste après le passage au logiciel complet (%s demande(s) ouverte(s) annulée(s))', left(p_relation::text, 8), n));
    RETURN QUERY SELECT 'ok'::text;
END $$;

COMMENT ON FUNCTION cloud_poste_relations_passees_legere(text) IS 'Script 131 : relations acceptées avant le passage de l''ancienne officine légère du certificat au logiciel complet.';
COMMENT ON FUNCTION cloud_poste_relation_passee_retirer(text, uuid) IS 'Script 131 : retrait d''une relation passée par l''ancienne officine légère (même effet qu''un retrait ordinaire par la légère ; journal des deux officines).';

-- ---- Droits : rien pour PUBLIC ni pour les écrans ; l'API des postes seulement ----
DO $droits$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_poste_relations_passees_legere(text)', 'cloud_poste_relation_passee_retirer(text,uuid)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f); END IF;
    END LOOP;
END $droits$;
