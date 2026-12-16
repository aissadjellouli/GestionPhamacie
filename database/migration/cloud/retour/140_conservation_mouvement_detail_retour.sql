-- =====================================================================
-- Retour du script central 140 (conservation du miroir mouvement_detail) : règle de conservation, filtres de renvoi et index retirés. Le miroir lui-même
-- appartient à 002_tables_miroir.sql (non touché). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DELETE FROM cloud_conservation_miroir WHERE nom_table = 'mouvement_detail';
DO $declencheurs$
BEGIN
    IF to_regclass('public.mouvement_detail') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS trg_cloud_miroir_renvoi_filtre ON public.mouvement_detail;
        DROP TRIGGER IF EXISTS trg_cloud_miroir_renvoi_compter ON public.mouvement_detail;
    END IF;
END $declencheurs$;
DROP INDEX IF EXISTS ix_conservation_mouvement_detail_lot;
