-- =====================================================================
-- 140 -- Vente au détail (script officine 256) : conservation au central du miroir mouvement_detail (mouvements d'unités des boîtes
-- ouvertes : ouverture, vente, annulation, retour client), envoyé par les officines comme mouvement_stock.
--   * cloud_conservation_miroir : mouvement_detail « fille » du lot (lien lot_id) : part avec son lot, jamais avant lui.
--   * Filtres de renvoi (déclencheurs trg_cloud_miroir_renvoi_filtre et _compter) posés par cloud_conservation_miroir_appliquer
--     (script 073), comme pour toute table purgée.
--   * Index de la purge (officine_id, lot_id), comme ix_conservation_mouvement_stock_lot (script 071). Sans CONCURRENTLY : table neuve,
--     et le script reste jouable dans une transaction (tests).
-- Aucune donnée existante modifiée. Retour : retour/140_conservation_mouvement_detail_retour.sql. Idempotent. A exécuter après 139 et
-- après 002_tables_miroir.sql régénéré (miroir mouvement_detail).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.journal_central_motif') IS NULL OR to_regclass('public.cloud_conservation_miroir') IS NULL
       OR to_regprocedure('public.cloud_conservation_miroir_appliquer()') IS NULL THEN
        RAISE EXCEPTION 'Passer 139_carnet_operations_central_motif_lectures.sql avant 140. Rien n''a été modifié.';
    END IF;
    IF to_regclass('public.mouvement_detail') IS NULL THEN
        RAISE EXCEPTION 'Miroir mouvement_detail absent : repasser 002_tables_miroir.sql régénéré (script officine 256). Rien n''a été modifié.';
    END IF;
END $prerequis$;

INSERT INTO cloud_conservation_miroir (nom_table, regle, mere, lien, ordre, colonne_date, motif) VALUES
    ('mouvement_detail', 'fille', 'lot', 'lot_id', NULL, NULL, 'part avec son lot (vente au détail, script officine 256 ; classé au script 140)')
ON CONFLICT (nom_table) DO UPDATE SET regle = EXCLUDED.regle, mere = EXCLUDED.mere, lien = EXCLUDED.lien, ordre = EXCLUDED.ordre,
    colonne_date = EXCLUDED.colonne_date, motif = EXCLUDED.motif;
DO $appliquer$ BEGIN PERFORM cloud_conservation_miroir_appliquer(); END $appliquer$;

CREATE INDEX IF NOT EXISTS ix_conservation_mouvement_detail_lot ON mouvement_detail (officine_id, lot_id);
