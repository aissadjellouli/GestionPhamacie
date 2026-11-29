-- =====================================================================
-- Tests du script 183 (référentiels proposés par le serveur central, lot RS3d) et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, après 180 (et 181/182) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/183_referentiels_empreintes_tests.sql
-- Empreintes : 4 référentiels, une ligne par clé, indicateur « utilisée » (commune de la pharmacie, daïra d'une commune) ; aperçu sans
-- écriture ; ajouts et corrections des seules colonnes reçues ; retrait d'une ligne inutilisée seulement ; format faux refusé ; retour.
-- =====================================================================
BEGIN;

\ir ../migration/183_referentiels_empreintes.sql
\ir ../migration/183_referentiels_empreintes.sql

-- Empreintes : structure, nombres, indicateur « utilisée »
UPDATE pharmacie SET wilaya_code = '16', commune_id = (SELECT id FROM commune WHERE wilaya_code = '16' AND nom = 'Kouba') WHERE id = 1;
SELECT (SELECT string_agg(r ->> 'nom', ',' ORDER BY n) FROM jsonb_array_elements(referentiel_empreintes() -> 'referentiels') WITH ORDINALITY x(r, n)) = 'region,wilaya,daira,commune'
   AND (SELECT jsonb_array_length(r -> 'lignes') FROM jsonb_array_elements(referentiel_empreintes() -> 'referentiels') r WHERE r ->> 'nom' = 'commune') = (SELECT count(*) FROM commune)
   AND (SELECT (l ->> 'u')::boolean FROM jsonb_array_elements(referentiel_empreintes() -> 'referentiels') r, jsonb_array_elements(r -> 'lignes') l
        WHERE r ->> 'nom' = 'commune' AND l ->> 'c' = (SELECT id::text FROM commune WHERE wilaya_code = '16' AND nom = 'Kouba'))
   AND (SELECT (l ->> 'u')::boolean FROM jsonb_array_elements(referentiel_empreintes() -> 'referentiels') r, jsonb_array_elements(r -> 'lignes') l
        WHERE r ->> 'nom' = 'region' AND l ->> 'c' = 'sud')
   AND (SELECT length(l ->> 'e') FROM jsonb_array_elements(referentiel_empreintes() -> 'referentiels') r, jsonb_array_elements(r -> 'lignes') l
        WHERE r ->> 'nom' = 'wilaya' AND l ->> 'c' = '16') = 16
   AND (SELECT r -> 'colonnes' ->> 0 FROM jsonb_array_elements(referentiel_empreintes() -> 'referentiels') r WHERE r ->> 'nom' = 'daira') = 'id' AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'empreintes : 4 référentiels, une ligne par clé, utilisée, 16 caractères, clé en premier'; END $$;
\endif

-- Ordre : une commune ajoutée, une corrigée (nom seulement : nom_ar et source non reçus gardés), une retirée (inutilisée), une gardée
-- (utilisée), une région ajoutée
INSERT INTO commune (id, wilaya_code, daira_id, nom, source) VALUES (99001, '16', (SELECT daira_id FROM commune WHERE nom = 'Kouba' AND wilaya_code = '16'), 'Essai inutilisée', 'test');
CREATE TEMP TABLE essai_ordre AS SELECT jsonb_build_object('format', 'referentiel-v1', 'version', 2, 'source', 'test',
    'tables', jsonb_build_object(
        'region', jsonb_build_array(jsonb_build_object('code', 'essai', 'nom', 'Essai')),
        'commune', jsonb_build_array(
            jsonb_build_object('id', 99002, 'wilaya_code', '16', 'daira_id', (SELECT daira_id FROM commune WHERE nom = 'Kouba' AND wilaya_code = '16'), 'nom', 'Essai nouvelle', 'source', 'test', 'daira_a_confirmer', false),
            jsonb_build_object('id', (SELECT id FROM commune WHERE nom = 'Kouba' AND wilaya_code = '16'), 'nom', 'Kouba (corrigée)'))),
    'retraits', jsonb_build_object('commune', jsonb_build_array('99001', (SELECT id::text FROM commune WHERE nom = 'Kouba (corrigée)' OR (nom = 'Kouba' AND wilaya_code = '16'))))) AS d;

-- Aperçu : rien n'est écrit
SELECT (SELECT ajouts FROM referentiel_appliquer((SELECT d FROM essai_ordre), false) WHERE referentiel = 'commune') = ARRAY['Essai nouvelle']
   AND (SELECT corrections FROM referentiel_appliquer((SELECT d FROM essai_ordre), false) WHERE referentiel = 'commune') = ARRAY['Kouba (corrigée)']
   AND (SELECT retraits || gardees FROM referentiel_appliquer((SELECT d FROM essai_ordre), false) WHERE referentiel = 'commune') = ARRAY['Essai inutilisée', 'Kouba']
   AND NOT EXISTS (SELECT 1 FROM commune WHERE id = 99002) AND EXISTS (SELECT 1 FROM commune WHERE id = 99001) AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aperçu : ajout, correction, retrait, ligne gardée, rien d''écrit'; END $$;
\endif

-- Application
SELECT count(*) = 4 AS ok FROM referentiel_appliquer((SELECT d FROM essai_ordre), true) \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'application : une ligne par référentiel'; END $$;
\endif
SELECT EXISTS (SELECT 1 FROM commune WHERE id = 99002 AND nom = 'Essai nouvelle')
   AND NOT EXISTS (SELECT 1 FROM commune WHERE id = 99001)
   AND (SELECT nom || '/' || coalesce(nom_ar, '?') || '/' || source FROM commune WHERE id = (SELECT commune_id FROM pharmacie WHERE id = 1))
       LIKE 'Kouba (corrigée)/%/internet%'
   AND EXISTS (SELECT 1 FROM region WHERE code = 'essai') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'application : ajout, correction du nom seul, retrait de la ligne inutilisée, commune utilisée gardée'; END $$;
\endif
-- Rejeu de l'ordre : déjà à jour
SELECT (SELECT cardinality(ajouts) + cardinality(corrections) FROM referentiel_appliquer((SELECT d FROM essai_ordre), false) WHERE referentiel = 'commune') = 0 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'rejeu : rien à changer'; END $$;
\endif
-- Format faux : refusé
DO $$ DECLARE refuse boolean := false;
BEGIN
    BEGIN PERFORM * FROM referentiel_appliquer('{"format": "autre"}'::jsonb, true); EXCEPTION WHEN invalid_parameter_value THEN refuse := true; END;
    ASSERT refuse, 'format faux refusé';
END $$;

-- Retour arrière, puis aller de nouveau
\ir ../migration/retour/183_referentiels_empreintes_retour.sql
\ir ../migration/retour/183_referentiels_empreintes_retour.sql
SELECT to_regprocedure('referentiel_empreintes()') IS NULL AND to_regprocedure('referentiel_appliquer(jsonb,boolean)') IS NULL AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour retire les fonctions'; END $$;
\endif
\ir ../migration/183_referentiels_empreintes.sql

\echo 'Tests 183 : OK (transaction annulée)'
ROLLBACK;
