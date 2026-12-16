-- =====================================================================
-- Tests du script 256 (vente au détail) et de son retour, en transaction ANNULÉE, depuis la racine du dépôt, sur une base où les
-- scripts 001 à 255 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/256_vente_au_detail_tests.sql
-- Aller, aller ; colonnes et contraintes ; type de mouvement ; classement de synchronisation ; retour, retour, aller.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../256_vente_au_detail.sql
\ir ../256_vente_au_detail.sql

DO $$
DECLARE v_ok boolean;
BEGIN
    ASSERT (SELECT column_default FROM information_schema.columns WHERE table_name = 'lot' AND column_name = 'unites_entamees') = '0',
        'unités entamées à 0 par défaut';
    ASSERT NOT EXISTS (SELECT 1 FROM lot WHERE unites_entamees <> 0), 'aucun lot entamé au passage du script';
    ASSERT NOT EXISTS (SELECT 1 FROM ligne_vente WHERE unites_par_boite IS NOT NULL), 'les ventes existantes restent à la boîte';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'mouvement_stock_type_check') ~ 'ouverture_detail',
        'type « ouverture_detail »';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'mouvement_stock_type_check') ~ 'instance_retour',
        'les autres types restent';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'produit_vente_detail') = 'jamais', 'réglage local';
    ASSERT (SELECT cle_colonnes FROM sync_table WHERE nom_table = 'produit_vente_detail') = '{produit_id}', 'clé du réglage : le produit';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'mouvement_detail') = 'montante', 'mouvements envoyés comme mouvement_stock';
    BEGIN
        UPDATE lot SET unites_entamees = -1 WHERE id = (SELECT min(id) FROM lot);
        v_ok := NOT FOUND;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'unités entamées négatives refusées';
    BEGIN
        INSERT INTO mouvement_detail (lot_id, type, unites) SELECT min(id), 'vente', 0 FROM lot HAVING min(id) IS NOT NULL;
        v_ok := NOT FOUND;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'mouvement de 0 unité refusé';
END $$;

\ir ../retour/256_vente_au_detail_retour.sql
\ir ../retour/256_vente_au_detail_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.mouvement_detail') IS NULL, 'retour : mouvements retirés';
    ASSERT to_regclass('public.produit_vente_detail') IS NULL, 'retour : réglage retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'lot' AND column_name = 'unites_entamees'), 'retour : colonne du lot retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'ligne_vente' AND column_name = 'unites_par_boite'), 'retour : colonne de la vente retirée';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'mouvement_stock_type_check') !~ 'ouverture_detail', 'retour : types d''avant';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table IN ('produit_vente_detail', 'mouvement_detail')), 'retour : synchronisation retirée';
END $$;

\ir ../256_vente_au_detail.sql
DO $$
BEGIN
    ASSERT to_regclass('public.mouvement_detail') IS NOT NULL, 'aller après retour';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'mouvement_detail') = 'montante', 'aller après retour : synchronisation';
END $$;

\echo 'Tests 256 : OK'
ROLLBACK;
