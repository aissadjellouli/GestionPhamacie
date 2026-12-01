-- =====================================================================
-- Retour arrière du script central 085 (Tracodex Qarib, chantier « Mentions légales »)
--   Remet cloud_vitrine_instantane() dans sa forme du script 080 (sans l'objet « mentions »), puis retire les deux fonctions des écrans, la fonction
--   de normalisation et la table vitrine_mentions (les mentions saisies sont PERDUES : les noter avant). L'API centrale et la vitrine de cette version
--   exigent l'objet « mentions » : les rétablir (ou retirer ce code) avant d'envoyer de nouveaux instantanés. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';
CREATE OR REPLACE FUNCTION cloud_vitrine_instantane() RETURNS jsonb
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE
    v_active boolean; v_officines jsonb := '[]'::jsonb; v_gardes jsonb := '[]'::jsonb; v_referentiel jsonb; v_feries jsonb; v_version int;
    v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    SELECT g.active INTO v_active FROM vitrine_reglage g WHERE g.id = 1;
    SELECT x.version INTO v_version FROM referentiel_version x WHERE x.id = 1;
    SELECT jsonb_build_object(
        'version', 'ref-' || coalesce(v_version, 0),
        'wilayas', (SELECT coalesce(jsonb_agg(jsonb_build_object('code', w.code, 'nom', coalesce(cloud_vitrine_texte_propre(w.nom, 1, 100), 'Wilaya ' || w.code), 'nomAr', NULL::text) ORDER BY w.code), '[]'::jsonb) FROM ref_wilaya w),
        'communes', (SELECT coalesce(jsonb_agg(jsonb_build_object('id', c.id, 'wilaya', c.wilaya_code, 'daira', c.daira_id, 'nom', coalesce(cloud_vitrine_texte_propre(c.nom, 1, 100), 'Commune ' || c.id),
                                                                  'nomAr', cloud_vitrine_texte_propre(c.nom_ar, 1, 100),
                                                                  'lat', c.latitude::float8, 'lon', c.longitude::float8,
                                                                  'approchee', coalesce(c.position_source, '') ILIKE '%approch%') ORDER BY c.id), '[]'::jsonb)
                     FROM ref_commune c)) INTO v_referentiel;
    SELECT coalesce(jsonb_agg(jsonb_build_object('jour', to_char(f.jour, 'YYYY-MM-DD'), 'fr', f.libelle_fr, 'ar', f.libelle_ar, 'en', f.libelle_en) ORDER BY f.jour), '[]'::jsonb)
    INTO v_feries FROM vitrine_jour_ferie f WHERE f.retire_le IS NULL AND f.jour >= v_jour - 1;

    IF coalesce(v_active, false) THEN
        WITH ev AS MATERIALIZED (
            SELECT t.officine_id, t.id_public, t.fiche, row_number() OVER (PARTITION BY t.id_public ORDER BY t.officine_id) AS rang
            FROM cloud_vitrine_evaluer_toutes() t WHERE t.motif = 'ok'),
        pub AS (SELECT e.officine_id, e.id_public, e.fiche FROM ev e WHERE e.rang = 1),
        gar AS (
            SELECT g.id AS garde_id, g.type, g.zone_niveau, g.debut, g.fin, c.id AS commune, u.id_public,
                   coalesce(u.fiche ->> 'nom', cloud_vitrine_texte_propre(r.nom, 2, 120), cloud_vitrine_texte_propre(o.libelle, 2, 120)) AS nom,
                   CASE WHEN u.id_public IS NOT NULL THEN u.fiche ->> 'adresse' ELSE cloud_vitrine_texte_propre(r.adresse, 1, 300) END AS adresse,
                   CASE WHEN u.id_public IS NOT NULL THEN u.fiche -> 'telephones' ->> 0 ELSE cloud_vitrine_telephone(r.telephone) END AS telephone
            FROM garde g
            JOIN officine o ON o.id = g.officine_id AND o.resiliee_le IS NULL
            JOIN reseau_officine r ON r.officine_id = g.officine_id
            JOIN ref_commune c ON c.id = r.commune_id AND c.wilaya_code = r.wilaya_code
            LEFT JOIN pub u ON u.officine_id = g.officine_id
            WHERE g.retiree_le IS NULL AND g.fin > now() - interval '1 day' AND g.debut < now() + interval '8 days')
        SELECT (SELECT coalesce(jsonb_agg(u.fiche ORDER BY u.id_public), '[]'::jsonb) FROM pub u),
               (SELECT coalesce(jsonb_agg(jsonb_build_object('officine', x.id_public, 'nom', x.nom, 'adresse', x.adresse, 'telephone', x.telephone, 'commune', x.commune,
                                                             'type', x.type, 'zone', x.zone_niveau,
                                                             'debut', to_char(x.debut AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'),
                                                             'fin', to_char(x.fin AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"')) ORDER BY x.debut, x.fin, x.garde_id), '[]'::jsonb)
                FROM gar x WHERE x.nom IS NOT NULL)
        INTO v_officines, v_gardes;
    END IF;

    RETURN jsonb_build_object('format', 'vitrine-v1', 'numero', 0, 'genereLe', to_char(now() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'),
                              'etat', CASE WHEN coalesce(v_active, false) THEN 'ouverte' ELSE 'fermee' END, 'fuseau', 'Africa/Algiers',
                              'referentiel', v_referentiel, 'feries', v_feries, 'officines', v_officines, 'gardes', v_gardes);
END $$;
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_mentions_regler(text, jsonb, text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_mentions(text);
DROP FUNCTION IF EXISTS cloud_vitrine_mention_valide(text, int, boolean);
DROP FUNCTION IF EXISTS cloud_vitrine_mention_normaliser(text);
DROP TABLE IF EXISTS vitrine_mentions;
COMMENT ON FUNCTION cloud_vitrine_instantane() IS 'Tracodex Qarib (script 080) : instantané vitrine-v1 en jsonb à liste fermée de colonnes ; numero = 0 (C2 le pose) ; interrupteur coupé : etat fermee sans officine ni garde ; lecture seule.';
