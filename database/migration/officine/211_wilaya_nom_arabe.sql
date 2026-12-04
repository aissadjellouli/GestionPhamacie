-- =====================================================================
-- 211 -- Référentiel des wilayas : nom en arabe (application patient Tracodex Qarib en arabe ; recette du lot M, point 2)
--   * wilaya.nom_ar (facultatif) : nom arabe de chacune des 69 wilayas. Les communes et les daïras avaient déjà le leur (script 180).
--   * Posé seulement là où la colonne est vide : un nom déjà saisi ou reçu du serveur central n'est jamais écrasé. Rejouable.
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
--   * referentiel_colonnes('wilaya') (script 183) reçoit nom_ar en dernière colonne : le nom arabe fait partie des empreintes envoyées au
--     serveur central et des ordres « referentiel » (ajouts et corrections). Le script central 087 fait la même chose pour ref_wilaya :
--     les empreintes redeviennent égales des deux côtés quand les deux scripts sont passés. ORDRE DE MISE EN PRODUCTION : passer le
--     script central 087 AVANT celui-ci (un central sans 087 refuse la colonne nom_ar dans les empreintes : « format »).
--   * La table wilaya reste descendante (référentiel du central) : rien n'est envoyé au central par la synchronisation montante.
--   Aucune donnée existante supprimée. Retour : retour/211_wilaya_nom_arabe_retour.sql. Prérequis : 183 (et 118, 180).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.wilaya') IS NULL OR to_regprocedure('public.referentiel_colonnes(text)') IS NULL THEN
        RAISE EXCEPTION 'Wilayas ou référentiels du central absents : passer toute la suite avant 211. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE wilaya ADD COLUMN IF NOT EXISTS nom_ar text;
COMMENT ON COLUMN wilaya.nom_ar IS 'Script 211 : nom de la wilaya en arabe (algeria-cities croisé avec Wikidata pour 01 à 58 ; commune chef-lieu pour 59 à 69, À VÉRIFIER) ; à relire par un arabophone';

UPDATE wilaya w SET nom_ar = v.nom_ar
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

-- Colonnes de référence : nom_ar ajouté en dernier pour la wilaya (les autres référentiels sont inchangés)
CREATE OR REPLACE FUNCTION referentiel_colonnes(p_table text) RETURNS text[]
LANGUAGE sql STABLE SET search_path = public, pg_temp AS $$
    SELECT array_agg(x.c ORDER BY x.n)
    FROM unnest(CASE p_table
                    WHEN 'region' THEN ARRAY['code', 'nom']
                    WHEN 'wilaya' THEN ARRAY['code', 'nom', 'wilaya_origine', 'region_code', 'nom_ar']
                    WHEN 'daira' THEN ARRAY['id', 'wilaya_code', 'nom', 'nom_ar']
                    WHEN 'commune' THEN ARRAY['id', 'wilaya_code', 'daira_id', 'nom', 'nom_ar', 'daira_a_confirmer', 'source', 'latitude', 'longitude']
                END) WITH ORDINALITY x(c, n)
    WHERE EXISTS (SELECT 1 FROM information_schema.columns k WHERE k.table_schema = 'public' AND k.table_name = p_table AND k.column_name = x.c)
$$;
