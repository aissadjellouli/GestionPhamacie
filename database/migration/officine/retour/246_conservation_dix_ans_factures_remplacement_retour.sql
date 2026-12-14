-- =====================================================================
-- Retour du script 246 : minimum de conservation ramené à 6 ans (défaut 6) et nouvelles versions de facture de nouveau admises.
-- La durée réglée reste celle de la base (10 ans posés par le 246 : valeur toujours permise). Aucune donnée supprimée. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP TRIGGER IF EXISTS trg_facture_version_interdite ON facture_client_version;
DROP FUNCTION IF EXISTS facture_version_interdite();

ALTER TABLE parametre_fiscal ALTER COLUMN conservation_annees SET DEFAULT 6;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_parametre_fiscal_conservation'
                   AND pg_get_constraintdef(oid) LIKE '%conservation_annees >= 6)%') THEN
        ALTER TABLE parametre_fiscal DROP CONSTRAINT IF EXISTS ck_parametre_fiscal_conservation;
        ALTER TABLE parametre_fiscal ADD CONSTRAINT ck_parametre_fiscal_conservation CHECK (conservation_annees BETWEEN 6 AND 30);
    END IF;
END $garde$;
COMMENT ON COLUMN parametre_fiscal.conservation_annees IS NULL;
