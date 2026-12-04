-- =====================================================================
-- Tests du script central 081 (espace en tête du nom arabe de la commune 1384 retiré) et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, sur une base où les scripts centraux jusqu'au 080 sont passés :
--   psql -U <propriétaire> -d <base centrale> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/081_referentiel_commune_1384_espace_tests.sql
-- Nom corrigé ; aucune commune avec espace en tête ou en fin ; rejeu sans effet ; retour qui remet l'espace ; aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

-- État de départ forcé (base déjà corrigée : on remet le défaut d'origine)
UPDATE ref_commune SET nom_ar = ' عين البيضاء أحريش' WHERE id = 1384;

\ir ../081_referentiel_commune_1384_espace.sql
\ir ../081_referentiel_commune_1384_espace.sql

DO $$
BEGIN
    IF (SELECT nom_ar FROM ref_commune WHERE id = 1384) IS DISTINCT FROM 'عين البيضاء أحريش' THEN
        RAISE EXCEPTION 'Commune 1384 : nom arabe non corrigé';
    END IF;
    IF EXISTS (SELECT 1 FROM ref_commune WHERE nom <> btrim(nom) OR nom_ar <> btrim(nom_ar)) THEN
        RAISE EXCEPTION 'Commune avec espace en tête ou en fin restante';
    END IF;
END $$;

\ir ../retour/081_referentiel_commune_1384_espace_retour.sql
\ir ../retour/081_referentiel_commune_1384_espace_retour.sql
DO $$
BEGIN
    IF (SELECT nom_ar FROM ref_commune WHERE id = 1384) IS DISTINCT FROM ' عين البيضاء أحريش' THEN
        RAISE EXCEPTION 'Retour 081 : espace d''origine non remis';
    END IF;
END $$;

\ir ../081_referentiel_commune_1384_espace.sql
DO $$
BEGIN
    IF (SELECT nom_ar FROM ref_commune WHERE id = 1384) IS DISTINCT FROM 'عين البيضاء أحريش' THEN
        RAISE EXCEPTION 'Aller après retour : nom arabe non corrigé';
    END IF;
END $$;

\echo 'Tests 081 : tous réussis (transaction annulée)'
ROLLBACK;
