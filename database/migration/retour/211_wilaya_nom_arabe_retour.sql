-- =====================================================================
-- Retour arrière du script 211 (référentiel des wilayas : nom en arabe)
--   Remet referentiel_colonnes('wilaya') comme au script 183 (sans nom_ar) puis retire la colonne wilaya.nom_ar.
--   PERDUS : les noms arabes des wilayas (relisibles dans le script 211, sauf un nom corrigé depuis par un ordre du serveur central).
--   L'API actuelle ne lit pas wilaya.nom_ar : le retour peut se faire avec la même version de l'API.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================
SET client_encoding = 'UTF8';

CREATE OR REPLACE FUNCTION referentiel_colonnes(p_table text) RETURNS text[]
LANGUAGE sql STABLE SET search_path = public, pg_temp AS $$
    SELECT array_agg(x.c ORDER BY x.n)
    FROM unnest(CASE p_table
                    WHEN 'region' THEN ARRAY['code', 'nom']
                    WHEN 'wilaya' THEN ARRAY['code', 'nom', 'wilaya_origine', 'region_code']
                    WHEN 'daira' THEN ARRAY['id', 'wilaya_code', 'nom', 'nom_ar']
                    WHEN 'commune' THEN ARRAY['id', 'wilaya_code', 'daira_id', 'nom', 'nom_ar', 'daira_a_confirmer', 'source', 'latitude', 'longitude']
                END) WITH ORDINALITY x(c, n)
    WHERE EXISTS (SELECT 1 FROM information_schema.columns k WHERE k.table_schema = 'public' AND k.table_name = p_table AND k.column_name = x.c)
$$;

ALTER TABLE wilaya DROP COLUMN IF EXISTS nom_ar;
