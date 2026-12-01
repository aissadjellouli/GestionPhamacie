-- =====================================================================
-- Tests du script 208 (espace en tête du nom arabe de la commune 1384 retiré) et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, sur une base où les scripts 001 à 207 sont passés :
--   psql -U <propriétaire> -d <base> -v ON_ERROR_STOP=1 -f database/tests/208_referentiel_commune_1384_espace_tests.sql
-- Nom corrigé ; aucune commune avec espace en tête ou en fin ; rejeu sans effet ; retour qui remet l'espace ; aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

-- État de départ forcé (base déjà corrigée : on remet le défaut d'origine)
UPDATE commune SET nom_ar = ' عين البيضاء أحريش' WHERE id = 1384;

\ir ../migration/208_referentiel_commune_1384_espace.sql
\ir ../migration/208_referentiel_commune_1384_espace.sql

DO $$
BEGIN
    IF (SELECT nom_ar FROM commune WHERE id = 1384) IS DISTINCT FROM 'عين البيضاء أحريش' THEN
        RAISE EXCEPTION 'Commune 1384 : nom arabe non corrigé';
    END IF;
    IF EXISTS (SELECT 1 FROM commune WHERE nom <> btrim(nom) OR nom_ar <> btrim(nom_ar)) THEN
        RAISE EXCEPTION 'Commune avec espace en tête ou en fin restante';
    END IF;
END $$;

\ir ../migration/retour/208_referentiel_commune_1384_espace_retour.sql
\ir ../migration/retour/208_referentiel_commune_1384_espace_retour.sql
DO $$
BEGIN
    IF (SELECT nom_ar FROM commune WHERE id = 1384) IS DISTINCT FROM ' عين البيضاء أحريش' THEN
        RAISE EXCEPTION 'Retour 208 : espace d''origine non remis';
    END IF;
END $$;

\ir ../migration/208_referentiel_commune_1384_espace.sql
DO $$
BEGIN
    IF (SELECT nom_ar FROM commune WHERE id = 1384) IS DISTINCT FROM 'عين البيضاء أحريش' THEN
        RAISE EXCEPTION 'Aller après retour : nom arabe non corrigé';
    END IF;
END $$;

\echo 'Tests 208 : OK (transaction annulée)'
ROLLBACK;
