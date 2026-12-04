-- =====================================================================
-- Retour arrière du script central 087 (nom arabe des wilayas du référentiel central)
--   Ramène la base à l'état qu'elle avait AVANT le script 087. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 087, 086, 085 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : les noms arabes des wilayas (relisibles dans le script 087). Les postes qui ont déjà le script local 211 envoient la
--   colonne nom_ar : le central d'avant 087 la refuse (« format ») tant qu'ils ne sont pas eux aussi revenus en arrière.
-- Définitions restaurées : cloud_referentiel_colonnes_permises (051) et cloud_vitrine_instantane (085).
-- =====================================================================
SET client_encoding = 'UTF8';

CREATE OR REPLACE FUNCTION cloud_referentiel_colonnes_permises(p_referentiel text) RETURNS text[]
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT CASE p_referentiel
               WHEN 'region' THEN ARRAY['code', 'nom']
               WHEN 'wilaya' THEN ARRAY['code', 'nom', 'wilaya_origine', 'region_code']
               WHEN 'daira' THEN ARRAY['id', 'wilaya_code', 'nom', 'nom_ar']
               WHEN 'commune' THEN ARRAY['id', 'wilaya_code', 'daira_id', 'nom', 'nom_ar', 'daira_a_confirmer', 'source', 'latitude', 'longitude']
           END
$$;

CREATE OR REPLACE FUNCTION cloud_vitrine_instantane() RETURNS jsonb
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE
    v_active boolean; v_officines jsonb := '[]'::jsonb; v_gardes jsonb := '[]'::jsonb; v_referentiel jsonb; v_feries jsonb; v_version int;
    v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date; v_mentions jsonb;
BEGIN
    SELECT g.active INTO v_active FROM vitrine_reglage g WHERE g.id = 1;
    -- Mentions légales (script 085) : liste fermée de clés ; valeur non renseignée = null (« À COMPLÉTER » dans l'application)
    SELECT jsonb_build_object(
        'editeur', jsonb_build_object('raisonSociale', m.ed_raison_sociale, 'formeJuridique', m.ed_forme_juridique, 'adresse', m.ed_adresse, 'rc', m.ed_rc, 'nif', m.ed_nif,
                                      'directeur', m.ed_directeur, 'telephone', m.ed_telephone, 'courriel', m.ed_courriel),
        'hebergeur', jsonb_build_object('nom', m.heb_nom, 'adresse', m.heb_adresse, 'telephone', m.heb_telephone),
        'droits', jsonb_build_object('adresse', m.droits_adresse, 'courriel', m.droits_courriel),
        'journalProxyJours', m.journal_proxy_jours) INTO v_mentions FROM vitrine_mentions m WHERE m.id = 1;
    IF v_mentions IS NULL THEN
        v_mentions := jsonb_build_object('editeur', jsonb_build_object('raisonSociale', NULL::text, 'formeJuridique', NULL::text, 'adresse', NULL::text, 'rc', NULL::text, 'nif', NULL::text,
                                                                       'directeur', NULL::text, 'telephone', NULL::text, 'courriel', NULL::text),
                                         'hebergeur', jsonb_build_object('nom', NULL::text, 'adresse', NULL::text, 'telephone', NULL::text),
                                         'droits', jsonb_build_object('adresse', NULL::text, 'courriel', NULL::text), 'journalProxyJours', NULL::int);
    END IF;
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
                              'referentiel', v_referentiel, 'feries', v_feries, 'officines', v_officines, 'gardes', v_gardes,
                              'mentions', v_mentions);
END $$;

COMMENT ON FUNCTION cloud_vitrine_instantane() IS 'Tracodex Qarib (scripts 080 et 085) : instantané vitrine-v1 en jsonb à liste fermée de colonnes, avec l''objet mentions ; numero = 0 (C2 le pose) ; interrupteur coupé : etat fermee sans officine ni garde ; lecture seule.';

ALTER TABLE ref_wilaya DROP COLUMN IF EXISTS nom_ar;
