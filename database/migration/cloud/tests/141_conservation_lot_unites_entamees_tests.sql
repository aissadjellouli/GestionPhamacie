-- =====================================================================
-- Tests du script central 141 (purge d'un lot ou d'une boîte qui ont encore des unités) et de son retour, en transaction ANNULÉE, sur une
-- base où les scripts centraux jusqu'au 141 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/141_conservation_lot_unites_entamees_tests.sql
-- Retour ×2 puis aller ×2 ; règle du lot (unités entamées, mouvements d'unités) ; règle de la boîte (« entamee » gardée).
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

SET client_min_messages = warning;
\ir ../retour/141_conservation_lot_unites_entamees_retour.sql
\ir ../retour/141_conservation_lot_unites_entamees_retour.sql

DO $$
BEGIN
    ASSERT (cloud_miroir_regle('lot')).prefiltre = 'x.quantite_disponible <= 0', 'retour : règle du lot du 073';
    ASSERT (cloud_miroir_regle('boite')).prefiltre !~ 'entamee', 'retour : règle de la boîte du 073';
END $$;

\ir ../141_conservation_lot_unites_entamees.sql
\ir ../141_conservation_lot_unites_entamees.sql

DO $$
DECLARE r record;
BEGIN
    r := cloud_miroir_regle('lot');
    ASSERT r.prefiltre ~ 'unites_entamees', 'lot avec unités entamées gardé';
    ASSERT r.reference ~ 'mouvement_detail' AND r.condition ~ 'mouvement_detail', 'dernier mouvement : boîtes ou unités';
    ASSERT r.condition ~ 'cree_le IS NULL', 'mouvement non daté : lot gardé (073)';
    ASSERT (cloud_miroir_regle('boite')).prefiltre ~ 'entamee', 'boîte ouverte au détail gardée';
    ASSERT (cloud_miroir_regle('mouvement_stock')).prefiltre = 'x.cree_le < $LIM', 'autres règles inchangées';
END $$;

ROLLBACK;
\echo 'Tests du script central 141 : tous réussis (transaction annulée)'
