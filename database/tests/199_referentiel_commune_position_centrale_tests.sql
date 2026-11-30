-- =====================================================================
-- Tests du script 199 (ordre « référentiel » du central : commune ajoutée ou corrigée avec sa position) et de son retour arrière, en
-- transaction ANNULÉE, depuis la racine du dépôt, après les scripts 180 à 183, sur une base JETABLE (jamais sur une base de travail) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/199_referentiel_commune_position_centrale_tests.sql
-- =====================================================================
BEGIN;

-- Aller, retour, aller
\ir ../migration/199_referentiel_commune_position_centrale.sql
\ir ../migration/retour/199_referentiel_commune_position_centrale_retour.sql
DO $$ BEGIN
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_commune_position') NOT LIKE '%serveur central%', 'retour : contrainte du 182';
END $$;
\ir ../migration/199_referentiel_commune_position_centrale.sql
\ir ../migration/199_referentiel_commune_position_centrale.sql

-- Deux communes d'essai inutilisées, dont la position vient de GeoNames
INSERT INTO commune (id, wilaya_code, daira_id, nom, nom_ar, daira_a_confirmer, source, latitude, longitude, position_source) VALUES
    (99198, '01', 1, 'Essai 199 A', 'تجربة أ', false, 'internet (algeria-cities)', 27.10000, -0.20000, 'GeoNames'),
    (99197, '01', 1, 'Essai 199 B', 'تجربة ب', false, 'internet (algeria-cities)', 27.20000, -0.30000, 'GeoNames');

-- Ordre du central : ajout d'une commune avec position (refusé avant 199), position changée (A), position identique (B)
SELECT * FROM referentiel_appliquer('{"format": "referentiel-v1", "version": 1, "tables": {"commune": [
    {"id": 99199, "wilaya_code": "01", "daira_id": 1, "nom": "Essai 199 C", "nom_ar": "تجربة ج", "daira_a_confirmer": false,
     "source": "JO 2026", "latitude": 27.5, "longitude": -0.4},
    {"id": 99198, "latitude": 27.15, "longitude": -0.25},
    {"id": 99197, "latitude": 27.2, "longitude": -0.3, "nom": "Essai 199 B corrigée"}]}}'::jsonb, true) \g /dev/null

DO $$ BEGIN
    ASSERT (SELECT position_source FROM commune WHERE id = 99199) = 'serveur central', 'commune ajoutée avec sa position : origine « serveur central »';
    ASSERT (SELECT latitude FROM commune WHERE id = 99199) = 27.5, 'position de la commune ajoutée';
    ASSERT (SELECT position_source || ' ' || latitude FROM commune WHERE id = 99198) = 'serveur central 27.15000', 'position changée : origine « serveur central »';
    ASSERT (SELECT position_source || ' ' || nom FROM commune WHERE id = 99197) = 'GeoNames Essai 199 B corrigée', 'position identique : origine gardée';
END $$;

-- Position retirée : origine vidée avec elle ; ordre sans position : origine inchangée
SELECT * FROM referentiel_appliquer('{"format": "referentiel-v1", "version": 2, "tables": {"commune": [
    {"id": 99198, "latitude": null, "longitude": null}, {"id": 99199, "nom": "Essai 199 C bis"}]}}'::jsonb, true) \g /dev/null
DO $$ BEGIN
    ASSERT (SELECT latitude IS NULL AND position_source IS NULL FROM commune WHERE id = 99198), 'position retirée : origine vidée';
    ASSERT (SELECT position_source FROM commune WHERE id = 99199) = 'serveur central', 'ordre sans position : origine inchangée';
END $$;

-- Retour refusé tant qu'une position vient du central
SAVEPOINT avant_retour;
\set ON_ERROR_STOP off
\ir ../migration/retour/199_referentiel_commune_position_centrale_retour.sql
\set retour_en_erreur :ERROR
\set ON_ERROR_STOP on
ROLLBACK TO SAVEPOINT avant_retour;
\if :retour_en_erreur
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour arrière aurait dû être refusé (position reçue du central)'; END $$;
\endif

ROLLBACK;
\echo '199 : tous réussis'
