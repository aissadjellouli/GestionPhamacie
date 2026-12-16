-- =====================================================================
-- Tests du script central 140 (conservation du miroir mouvement_detail) et de son retour, en transaction ANNULÉE, sur une base où les
-- scripts centraux jusqu'au 140 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/140_conservation_mouvement_detail_tests.sql
-- Retour ×2 puis aller ×2 ; règle « fille » du lot ; filtres de renvoi ; index de purge ; toutes les tables miroir ont une règle.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

SET client_min_messages = warning;
\ir ../retour/140_conservation_mouvement_detail_retour.sql
\ir ../retour/140_conservation_mouvement_detail_retour.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_conservation_miroir WHERE nom_table = 'mouvement_detail'), 'retour : règle retirée';
    ASSERT to_regclass('public.ix_conservation_mouvement_detail_lot') IS NULL, 'retour : index retiré';
    ASSERT to_regclass('public.mouvement_detail') IS NOT NULL, 'retour : miroir gardé (002)';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = 'public.mouvement_detail'::regclass AND tgname LIKE 'trg_cloud_miroir_renvoi_%'),
        'retour : filtres de renvoi retirés';
END $$;

SET client_min_messages = warning;
\ir ../140_conservation_mouvement_detail.sql
\ir ../140_conservation_mouvement_detail.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM cloud_conservation_miroir
            WHERE nom_table = 'mouvement_detail' AND regle = 'fille' AND mere = 'lot' AND lien = 'lot_id') = 1, 'règle fille du lot';
    ASSERT to_regclass('public.ix_conservation_mouvement_detail_lot') IS NOT NULL, 'index de purge';
    ASSERT (SELECT count(*) FROM pg_trigger WHERE tgrelid = 'public.mouvement_detail'::regclass
            AND tgname IN ('trg_cloud_miroir_renvoi_filtre', 'trg_cloud_miroir_renvoi_compter')) = 2, 'filtres de renvoi posés';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_table_miroir m WHERE NOT EXISTS (SELECT 1 FROM cloud_conservation_miroir c WHERE c.nom_table = m.nom_table)),
        'toutes les tables miroir ont une règle de conservation';
END $$;

ROLLBACK;
\echo 'Tests du script central 140 : tous réussis (transaction annulée)'
