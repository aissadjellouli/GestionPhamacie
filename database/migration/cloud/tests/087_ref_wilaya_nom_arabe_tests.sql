-- =====================================================================
-- Tests du script central 087 (nom arabe des wilayas du référentiel central et de l'instantané de la vitrine) et de son retour arrière,
-- en transaction ANNULÉE, depuis la racine du dépôt, sur une base où les scripts centraux jusqu'au 086 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/087_ref_wilaya_nom_arabe_tests.sql
-- Rejeu sans erreur ; 69 wilayas avec un nom arabe propre et distinct ; 59 à 69 = commune chef-lieu du référentiel ; un nom déjà posé n'est
-- jamais écrasé ; colonnes permises (empreintes des postes) avec nom_ar en dernier ; instantané : nomAr de chaque wilaya, LISTE FERMÉE des
-- clés d'une wilaya (code, nom, nomAr) ; retour (fonctions du 051 et du 085, colonne retirée) puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE FUNCTION pg_temp.cles(j jsonb) RETURNS text LANGUAGE sql AS $$ SELECT string_agg(k, ',' ORDER BY k COLLATE "C") FROM jsonb_object_keys(j) k $$;

-- État de départ forcé (base déjà passée : on vide les noms pour rejouer le premier passage)
ALTER TABLE ref_wilaya ADD COLUMN IF NOT EXISTS nom_ar text;
UPDATE ref_wilaya SET nom_ar = NULL;

\ir ../087_ref_wilaya_nom_arabe.sql
\ir ../087_ref_wilaya_nom_arabe.sql

DO $$
DECLARE n int; j jsonb;
BEGIN
    ASSERT (SELECT count(*) FROM ref_wilaya) = 69, '69 wilayas';
    ASSERT (SELECT count(*) FROM ref_wilaya WHERE nom_ar IS NOT NULL) = 69, 'les 69 wilayas ont un nom arabe';
    ASSERT (SELECT count(DISTINCT nom_ar) FROM ref_wilaya) = 69, 'noms arabes tous distincts';
    ASSERT NOT EXISTS (SELECT 1 FROM ref_wilaya WHERE nom_ar <> btrim(nom_ar) OR char_length(nom_ar) NOT BETWEEN 1 AND 100), 'noms propres (1 à 100 caractères, sans espace en tête ou en fin)';
    ASSERT NOT EXISTS (SELECT 1 FROM ref_wilaya WHERE nom_ar ~ '[A-Za-z]'), 'aucune lettre latine dans un nom arabe';
    -- Script 135 : la wilaya 68 s'écrit « Bou Saâda » (décret 26-206), sa commune chef-lieu reste « Bou Saada » au référentiel des communes
    SELECT count(*) INTO n FROM ref_wilaya w JOIN ref_commune c ON c.wilaya_code = w.code AND c.nom = replace(w.nom, 'Bou Saâda', 'Bou Saada') AND c.nom_ar = w.nom_ar WHERE w.code >= '59';
    ASSERT n = 11, format('59 à 69 : nom arabe de la commune chef-lieu (%s sur 11)', n);
    SELECT count(*) INTO n FROM ref_wilaya w WHERE w.code < '59' AND NOT EXISTS (SELECT 1 FROM ref_commune c WHERE c.wilaya_code = w.code AND c.nom_ar = w.nom_ar);
    ASSERT n <= 3, format('01 à 58 : %s wilaya(s) sans commune de même nom arabe (3 écarts connus : 16, 33 et 34)', n);

    ASSERT cloud_referentiel_colonnes_permises('wilaya') = ARRAY['code', 'nom', 'wilaya_origine', 'region_code', 'nom_ar'], 'colonnes permises wilaya';
    ASSERT (cloud_referentiel_colonnes_permises('commune'))[1] = 'id' AND cloud_referentiel_colonnes_permises('region') = ARRAY['code', 'nom'], 'autres référentiels inchangés';

    j := cloud_vitrine_instantane() -> 'referentiel' -> 'wilayas';
    ASSERT jsonb_array_length(j) = 69, 'instantané : 69 wilayas';
    ASSERT (SELECT count(*) FROM jsonb_array_elements(j) w WHERE jsonb_typeof(w -> 'nomAr') = 'string') = 69, 'instantané : nomAr de chaque wilaya';
    ASSERT (SELECT pg_temp.cles(w) FROM jsonb_array_elements(j) w LIMIT 1) = 'code,nom,nomAr', 'instantané : liste fermée des clés d''une wilaya';
    ASSERT (SELECT w ->> 'nomAr' FROM jsonb_array_elements(j) w WHERE w ->> 'code' = '43') = 'ميلة', 'instantané : 43 Mila';
    ASSERT (SELECT w ->> 'nom' FROM jsonb_array_elements(j) w WHERE w ->> 'code' = '43') = 'Mila', 'instantané : nom français inchangé';
    ASSERT (cloud_vitrine_instantane() ->> 'format') = 'vitrine-v1' AND (cloud_vitrine_instantane() -> 'mentions') IS NOT NULL, 'instantané : format et mentions gardés';
END $$;

-- Un nom déjà posé n'est jamais écrasé ; un nom vide est rempli ; un nom avec espaces est nettoyé dans l'instantané
UPDATE ref_wilaya SET nom_ar = 'نص محفوظ' WHERE code = '01';
UPDATE ref_wilaya SET nom_ar = NULL WHERE code = '02';
UPDATE ref_wilaya SET nom_ar = '  الأغواط  ' WHERE code = '03';
\ir ../087_ref_wilaya_nom_arabe.sql
DO $$
DECLARE j jsonb := cloud_vitrine_instantane() -> 'referentiel' -> 'wilayas';
BEGIN
    ASSERT (SELECT nom_ar FROM ref_wilaya WHERE code = '01') = 'نص محفوظ', 'nom déjà posé gardé';
    ASSERT (SELECT nom_ar FROM ref_wilaya WHERE code = '02') = 'الشلف', 'nom vide rempli';
    ASSERT (SELECT w ->> 'nomAr' FROM jsonb_array_elements(j) w WHERE w ->> 'code' = '03') = 'الأغواط', 'instantané : espaces retirés';
END $$;

\ir ../retour/087_ref_wilaya_nom_arabe_retour.sql
\ir ../retour/087_ref_wilaya_nom_arabe_retour.sql
DO $$
DECLARE j jsonb := cloud_vitrine_instantane() -> 'referentiel' -> 'wilayas';
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'ref_wilaya' AND column_name = 'nom_ar'), 'retour : colonne retirée';
    ASSERT cloud_referentiel_colonnes_permises('wilaya') = ARRAY['code', 'nom', 'wilaya_origine', 'region_code'], 'retour : colonnes permises du 051';
    ASSERT (SELECT count(*) FROM jsonb_array_elements(j) w WHERE jsonb_typeof(w -> 'nomAr') = 'null') = 69, 'retour : nomAr redevenu null (fonction du 085)';
    ASSERT (cloud_vitrine_instantane() -> 'mentions') IS NOT NULL, 'retour : mentions gardées';
    ASSERT (SELECT count(*) FROM ref_wilaya) = 69, 'retour : 69 wilayas gardées';
END $$;

\ir ../087_ref_wilaya_nom_arabe.sql
DO $$
BEGIN
    ASSERT (SELECT count(*) FROM ref_wilaya WHERE nom_ar IS NOT NULL) = 69, 'aller après retour : 69 noms';
    ASSERT (SELECT count(*) FROM jsonb_array_elements(cloud_vitrine_instantane() -> 'referentiel' -> 'wilayas') w WHERE jsonb_typeof(w -> 'nomAr') = 'string') = 69, 'aller après retour : nomAr dans l''instantané';
END $$;

\echo 'Tests 087 : tous réussis (transaction annulée)'
ROLLBACK;
