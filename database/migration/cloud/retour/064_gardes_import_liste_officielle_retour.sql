-- =====================================================================
-- Retour arrière du script central 064 (pharmacies de garde : import d'une liste officielle)
--   Ramène la base à l'état qu'elle avait AVANT le script 064. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 064, 063, 061 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : les lots déposés (organisme, fichier, décision) et le jugement de chacune de leurs lignes. Les gardes déjà
--   publiées restent au tableau (source « import » gardée, lien vers le lot vidé).
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_garde_import_deposer(text, text, text, jsonb);
DROP FUNCTION IF EXISTS cloud_ecran_garde_import_lots(text, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_garde_import_lignes(text, bigint, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_garde_import_publier(text, bigint, text);
DROP FUNCTION IF EXISTS cloud_ecran_garde_import_rejeter(text, bigint, text, text);
DROP FUNCTION IF EXISTS cloud_garde_trouver_officine(text, text);
DROP FUNCTION IF EXISTS cloud_garde_horodatage(text);
DO $retour$
BEGIN
    IF to_regclass('public.garde') IS NOT NULL THEN
        ALTER TABLE garde DROP CONSTRAINT IF EXISTS fk_garde_lot;
        UPDATE garde SET lot_id = NULL WHERE lot_id IS NOT NULL;
    END IF;
END $retour$;
DROP TABLE IF EXISTS garde_import_ligne;
DROP TABLE IF EXISTS garde_import_lot;
