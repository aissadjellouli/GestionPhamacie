-- =====================================================================
-- Tests du script 211 (référentiel des wilayas : nom en arabe) et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, sur une base où les scripts 001 à 210 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/211_wilaya_nom_arabe_tests.sql
-- Rejeu sans erreur ; 69 wilayas avec un nom arabe propre et distinct ; 59 à 69 = commune chef-lieu du référentiel ; un nom déjà posé n'est
-- jamais écrasé et un nom vide est rempli ; colonnes de référence (empreintes) avec nom_ar en dernier ; ordre « referentiel » qui corrige un
-- nom arabe ; aucune autre donnée de la wilaya modifiée ; retour (colonne retirée, colonnes de référence d'avant) puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

-- Empreinte des colonnes autres que nom_ar avant le script (rien d'autre ne doit bouger)
CREATE TEMP TABLE avant AS SELECT code, nom, wilaya_origine, region_code FROM wilaya;
-- État de départ forcé (base déjà passée : on vide les noms pour rejouer le premier passage)
ALTER TABLE wilaya ADD COLUMN IF NOT EXISTS nom_ar text;
UPDATE wilaya SET nom_ar = NULL;

\ir ../211_wilaya_nom_arabe.sql
\ir ../211_wilaya_nom_arabe.sql

DO $$
DECLARE n int;
BEGIN
    ASSERT (SELECT count(*) FROM wilaya) = 69, '69 wilayas';
    ASSERT (SELECT count(*) FROM wilaya WHERE nom_ar IS NOT NULL) = 69, 'les 69 wilayas ont un nom arabe';
    ASSERT (SELECT count(DISTINCT nom_ar) FROM wilaya) = 69, 'noms arabes tous distincts';
    ASSERT NOT EXISTS (SELECT 1 FROM wilaya WHERE nom_ar <> btrim(nom_ar) OR char_length(nom_ar) NOT BETWEEN 1 AND 100), 'noms propres (sans espace en tête ou en fin, 1 à 100 caractères)';
    ASSERT NOT EXISTS (SELECT 1 FROM wilaya WHERE nom_ar ~ '[A-Za-z]'), 'aucune lettre latine dans un nom arabe';
    ASSERT (SELECT nom_ar FROM wilaya WHERE code = '16') = 'الجزائر' AND (SELECT nom_ar FROM wilaya WHERE code = '43') = 'ميلة', 'Alger et Mila';
    -- 59 à 69 : nom de la commune chef-lieu du référentiel (même nom que la wilaya, dans la même wilaya)
    -- Script 249 : la wilaya 68 s'écrit « Bou Saâda » (décret 26-206), sa commune chef-lieu reste « Bou Saada » au référentiel des communes
    SELECT count(*) INTO n FROM wilaya w JOIN commune c ON c.wilaya_code = w.code AND c.nom = replace(w.nom, 'Bou Saâda', 'Bou Saada') AND c.nom_ar = w.nom_ar WHERE w.code >= '59';
    ASSERT n = 11, format('59 à 69 : nom arabe de la commune chef-lieu (%s sur 11)', n);
    -- 01 à 58 : sauf 16 Alger (commune « Alger Centre »), 33 Illizi (إليزي ≠ إيليزي) et 34 Bordj Bou Arréridj (écriture de la commune), la commune chef-lieu a le même nom
    SELECT count(*) INTO n FROM wilaya w WHERE w.code < '59' AND NOT EXISTS (SELECT 1 FROM commune c WHERE c.wilaya_code = w.code AND c.nom_ar = w.nom_ar);
    ASSERT n <= 3, format('01 à 58 : %s wilaya(s) sans commune de même nom arabe (3 écarts connus : 16, 33 et 34)', n);
    ASSERT NOT EXISTS (SELECT 1 FROM wilaya w JOIN avant a ON a.code = w.code
                       WHERE (w.nom, w.wilaya_origine, w.region_code) IS DISTINCT FROM (a.nom, a.wilaya_origine, a.region_code)), 'nom, origine et région inchangés';
END $$;

-- Un nom déjà posé n'est jamais écrasé ; un nom vide est rempli
UPDATE wilaya SET nom_ar = 'نص محفوظ' WHERE code = '01';
UPDATE wilaya SET nom_ar = NULL WHERE code = '02';
\ir ../211_wilaya_nom_arabe.sql
DO $$
BEGIN
    ASSERT (SELECT nom_ar FROM wilaya WHERE code = '01') = 'نص محفوظ', 'nom déjà posé gardé';
    ASSERT (SELECT nom_ar FROM wilaya WHERE code = '02') = 'الشلف', 'nom vide rempli';
END $$;

-- Colonnes de référence : nom_ar en dernier pour la wilaya, les autres référentiels inchangés
DO $$
DECLARE e jsonb; w jsonb;
BEGIN
    ASSERT referentiel_colonnes('wilaya') = ARRAY['code', 'nom', 'wilaya_origine', 'region_code', 'nom_ar'], 'colonnes wilaya';
    ASSERT referentiel_colonnes('daira') = ARRAY['id', 'wilaya_code', 'nom', 'nom_ar'], 'colonnes daïra inchangées';
    ASSERT referentiel_colonnes('region') = ARRAY['code', 'nom'], 'colonnes région inchangées';
    e := referentiel_empreintes();
    SELECT r INTO w FROM jsonb_array_elements(e -> 'referentiels') r WHERE r ->> 'nom' = 'wilaya';
    ASSERT w -> 'colonnes' = '["code","nom","wilaya_origine","region_code","nom_ar"]'::jsonb, 'empreintes : colonnes wilaya';
    ASSERT jsonb_array_length(w -> 'lignes') = 69, 'empreintes : 69 wilayas';
END $$;

-- Ordre « referentiel » : correction d'un nom arabe (simulation puis application)
DO $$
DECLARE r record; v_ordre jsonb := '{"format":"referentiel-v1","tables":{"wilaya":[{"code":"03","nom_ar":"اختبار"}]}}'::jsonb;
BEGIN
    SELECT * INTO r FROM referentiel_appliquer(v_ordre, false) x WHERE x.referentiel = 'wilaya';
    ASSERT r.corrections = ARRAY['Laghouat'], 'correction annoncée';
    ASSERT (SELECT nom_ar FROM wilaya WHERE code = '03') = 'الأغواط', 'simulation : rien écrit';
    PERFORM * FROM referentiel_appliquer(v_ordre, true);
    ASSERT (SELECT nom_ar FROM wilaya WHERE code = '03') = 'اختبار', 'ordre appliqué : nom arabe corrigé';
    ASSERT (SELECT nom FROM wilaya WHERE code = '03') = 'Laghouat', 'nom français inchangé';
END $$;

\ir ../retour/211_wilaya_nom_arabe_retour.sql
\ir ../retour/211_wilaya_nom_arabe_retour.sql
DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'wilaya' AND column_name = 'nom_ar'), 'retour : colonne retirée';
    ASSERT referentiel_colonnes('wilaya') = ARRAY['code', 'nom', 'wilaya_origine', 'region_code'], 'retour : colonnes de référence du 183';
    ASSERT (SELECT count(*) FROM wilaya) = 69, 'retour : 69 wilayas gardées';
END $$;

\ir ../211_wilaya_nom_arabe.sql
DO $$
BEGIN
    ASSERT (SELECT count(*) FROM wilaya WHERE nom_ar IS NOT NULL) = 69, 'aller après retour : 69 noms';
    ASSERT referentiel_colonnes('wilaya') = ARRAY['code', 'nom', 'wilaya_origine', 'region_code', 'nom_ar'], 'aller après retour : colonnes';
END $$;

\echo 'Tests 211 : OK (transaction annulée)'
ROLLBACK;
