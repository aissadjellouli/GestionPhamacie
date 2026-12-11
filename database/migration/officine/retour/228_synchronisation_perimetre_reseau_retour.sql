-- =====================================================================
-- Retour du script 228 : sync_sens_effectif reprend sa forme du script 127 (médecins seulement), sync_definir_perimetre et les colonnes
-- perimetre et perimetre_reseau sont retirées, puis les déclencheurs sont reposés sur toutes les tables montantes (comme avant 228 :
-- toutes les modifications repartent dans la file). Aucune donnée de l'officine modifiée. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

CREATE OR REPLACE FUNCTION sync_sens_effectif(p_table sync_table, p_param sync_parametre) RETURNS text
LANGUAGE sql STABLE AS $$
    SELECT CASE WHEN p_table.nom_table = 'medecin' AND p_param.envoyer_medecins THEN 'montante' ELSE p_table.sens END
$$;

DROP FUNCTION IF EXISTS sync_definir_perimetre(text);
ALTER TABLE sync_parametre DROP CONSTRAINT IF EXISTS ck_sync_parametre_perimetre;
ALTER TABLE sync_parametre DROP COLUMN IF EXISTS perimetre;
ALTER TABLE sync_table DROP COLUMN IF EXISTS perimetre_reseau;

SELECT sync_installer_declencheurs();
