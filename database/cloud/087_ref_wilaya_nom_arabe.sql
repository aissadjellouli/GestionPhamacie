-- =====================================================================
-- 087 -- Référentiel central des wilayas (ref_wilaya) : nom en arabe, transporté par l'instantané signé de la vitrine
--   (application patient Tracodex Qarib en arabe ; recette du lot M, point 2 ; même chantier que le script local 211).
--   * ref_wilaya.nom_ar (facultatif) : nom arabe des 69 wilayas, posé seulement là où la colonne est vide (jamais écrasé). Rejouable.
--   SOURCES des noms arabes (relevées le 2026-12-01) :
--     * Wilayas 01 à 58 : fichier public « algeria-cities » (dépôt othmanus/algeria-cities, json/algeria_cities.json, dernière mise à jour
--       2021-04-05, sans licence déclarée : même source que les communes du script 180), champ wilaya_name, croisé avec les libellés
--       arabes de Wikidata (propriété ISO 3166-2 « DZ-01 » à « DZ-58 », préfixe « ولاية » retiré). 56 noms sur 58 sont identiques dans les
--       deux sources ; deux diffèrent : 44 Aïn Defla (fichier : عين الدفلة ; Wikidata et nom de la commune du référentiel : عين الدفلى)
--       et 46 Aïn Témouchent (fichier : عين تيموشنت ; Wikidata et commune du référentiel : عين تموشنت) : la forme de Wikidata, égale à
--       la commune chef-lieu du référentiel, est retenue. Pour 33 Illizi les deux sources donnent إليزي alors que la commune du
--       référentiel s'écrit إيليزي : à confirmer. Aucune source officielle (Journal officiel en arabe, ministère de l'Intérieur) n'a
--       été lue : ces noms ne sont PAS une transcription officielle contrôlée.
--     * Wilayas 59 à 69 (loi n° 26-06 du 4 avril 2026, JO n° 25 du 5 avril 2026) : la loi ne donne aucun nom ; le nom arabe est celui de la
--       commune chef-lieu du référentiel (même nom que la wilaya, dans la même wilaya) : 59 Aflou, 60 Barika, 61 El Kantara, 62 Bir El Ater,
--       63 El Aricha, 64 Ksar Chellala, 65 Aïn Ouessara, 66 Messaad, 67 Ksar El Boukhari, 68 Bou Saada, 69 El Abiodh Sidi Cheikh.
--       À VÉRIFIER : nom officiel de ces 11 wilayas non publié.
--   TOUS LES NOMS SONT À RELIRE PAR UN ARABOPHONE avant la mise en production.
--   * cloud_referentiel_colonnes_permises('wilaya') reçoit nom_ar en dernière colonne (même liste que referentiel_colonnes du script local
--     211) : empreintes des postes, écarts et ordres « referentiel » transportent le nom arabe ; les empreintes redeviennent égales des
--     deux côtés quand les deux scripts sont passés. ORDRE DE MISE EN PRODUCTION : ce script AVANT le script local 211 des postes.
--   * cloud_vitrine_instantane() : la clé « nomAr » de chaque wilaya (déjà prévue par le format vitrine-v1, jusqu'ici null) porte le nom arabe
--     (texte nettoyé, 1 à 100 caractères, comme les communes). Aucun changement de forme : la vitrine et l'application lisaient déjà nomAr.
--     La fonction reprend celle du script 085 telle quelle, à cette clé près.
--   Aucune donnée existante supprimée. Retour : retour/087_ref_wilaya_nom_arabe_retour.sql. Prérequis : 047, 051 et 085.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.ref_wilaya') IS NULL OR to_regprocedure('public.cloud_referentiel_colonnes_permises(text)') IS NULL
       OR to_regclass('public.vitrine_mentions') IS NULL OR to_regprocedure('public.cloud_vitrine_texte_propre(text,integer,integer)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 047, 051 et 085 exigés avant 087. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Colonne et noms ----
ALTER TABLE ref_wilaya ADD COLUMN IF NOT EXISTS nom_ar text;
COMMENT ON COLUMN ref_wilaya.nom_ar IS 'Script 087 : nom de la wilaya en arabe (algeria-cities croisé avec Wikidata pour 01 à 58 ; commune chef-lieu pour 59 à 69, À VÉRIFIER) ; à relire par un arabophone';

UPDATE ref_wilaya w SET nom_ar = v.nom_ar
FROM (VALUES
    ('01', 'أدرار'), ('02', 'الشلف'), ('03', 'الأغواط'), ('04', 'أم البواقي'), ('05', 'باتنة'),
    ('06', 'بجاية'), ('07', 'بسكرة'), ('08', 'بشار'), ('09', 'البليدة'), ('10', 'البويرة'),
    ('11', 'تمنراست'), ('12', 'تبسة'), ('13', 'تلمسان'), ('14', 'تيارت'), ('15', 'تيزي وزو'),
    ('16', 'الجزائر'), ('17', 'الجلفة'), ('18', 'جيجل'), ('19', 'سطيف'), ('20', 'سعيدة'),
    ('21', 'سكيكدة'), ('22', 'سيدي بلعباس'), ('23', 'عنابة'), ('24', 'قالمة'), ('25', 'قسنطينة'),
    ('26', 'المدية'), ('27', 'مستغانم'), ('28', 'المسيلة'), ('29', 'معسكر'), ('30', 'ورقلة'),
    ('31', 'وهران'), ('32', 'البيض'), ('33', 'إليزي'), ('34', 'برج بوعريريج'), ('35', 'بومرداس'),
    ('36', 'الطارف'), ('37', 'تندوف'), ('38', 'تيسمسيلت'), ('39', 'الوادي'), ('40', 'خنشلة'),
    ('41', 'سوق أهراس'), ('42', 'تيبازة'), ('43', 'ميلة'), ('44', 'عين الدفلى'), ('45', 'النعامة'),
    ('46', 'عين تموشنت'), ('47', 'غرداية'), ('48', 'غليزان'), ('49', 'تيميمون'), ('50', 'برج باجي مختار'),
    ('51', 'أولاد جلال'), ('52', 'بني عباس'), ('53', 'عين صالح'), ('54', 'عين قزام'), ('55', 'تقرت'),
    ('56', 'جانت'), ('57', 'المغير'), ('58', 'المنيعة'), ('59', 'أفلو'), ('60', 'بريكة'),
    ('61', 'القنطرة'), ('62', 'بئر العاتر'), ('63', 'العريشة'), ('64', 'قصر الشلالة'), ('65', 'عين وسارة'),
    ('66', 'مسعد'), ('67', 'قصر البخاري'), ('68', 'بوسعادة'), ('69', 'الأبيض سيدي الشيخ')) v(code, nom_ar)
WHERE w.code = v.code AND w.nom_ar IS NULL;

-- ---- 2. Colonnes de référence permises ----
CREATE OR REPLACE FUNCTION cloud_referentiel_colonnes_permises(p_referentiel text) RETURNS text[]
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT CASE p_referentiel
               WHEN 'region' THEN ARRAY['code', 'nom']
               WHEN 'wilaya' THEN ARRAY['code', 'nom', 'wilaya_origine', 'region_code', 'nom_ar']
               WHEN 'daira' THEN ARRAY['id', 'wilaya_code', 'nom', 'nom_ar']
               WHEN 'commune' THEN ARRAY['id', 'wilaya_code', 'daira_id', 'nom', 'nom_ar', 'daira_a_confirmer', 'source', 'latitude', 'longitude']
           END
$$;

-- ---- 3. Instantané « vitrine-v1 » : nomAr de la wilaya (reprise de la fonction du script 085, une clé change) ----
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
        'wilayas', (SELECT coalesce(jsonb_agg(jsonb_build_object('code', w.code, 'nom', coalesce(cloud_vitrine_texte_propre(w.nom, 1, 100), 'Wilaya ' || w.code), 'nomAr', cloud_vitrine_texte_propre(w.nom_ar, 1, 100)) ORDER BY w.code), '[]'::jsonb) FROM ref_wilaya w),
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

COMMENT ON FUNCTION cloud_vitrine_instantane() IS 'Tracodex Qarib (scripts 080, 085 et 087) : instantané vitrine-v1 en jsonb à liste fermée de colonnes, avec l''objet mentions et le nom arabe des wilayas ; numero = 0 (C2 le pose) ; interrupteur coupé : etat fermee sans officine ni garde ; lecture seule.';
