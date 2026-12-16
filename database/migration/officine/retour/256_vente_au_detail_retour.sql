-- =====================================================================
-- Retour du script 256 : retire la vente au détail (produits autorisés, unités des boîtes ouvertes, unité de la ligne de vente,
-- mouvements d'unités, type de mouvement « ouverture_detail », classement de synchronisation).
-- Refusé s'il existe une vente au détail, une boîte ouverte ou un mouvement d'unités : les boîtes ouvertes sont sorties du stock, et
-- les supprimer fausserait le stock et les ventes. Dans ce cas, restaurer la sauvegarde prise avant le 256 (section 1.4 de
-- scripts-base-de-donnees.md). Perte sinon : la liste des produits autorisés au détail. Idempotent. A lancer seul, hors de la suite numérotée.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
DECLARE v_existe boolean := false;
BEGIN
    -- EXECUTE : la table ou les colonnes peuvent ne pas exister (256 non passé), la requête n'est préparée qu'ici
    IF to_regclass('public.mouvement_detail') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM mouvement_detail)' INTO v_existe;
    END IF;
    IF NOT v_existe AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'ligne_vente' AND column_name = 'unites_par_boite') THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM ligne_vente WHERE unites_par_boite IS NOT NULL)' INTO v_existe;
    END IF;
    IF NOT v_existe AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'lot' AND column_name = 'unites_entamees') THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM lot WHERE unites_entamees <> 0)' INTO v_existe;
    END IF;
    IF v_existe OR EXISTS (SELECT 1 FROM mouvement_stock WHERE type = 'ouverture_detail') THEN
        RAISE EXCEPTION 'Retour du 256 refusé : des ventes au détail ou des boîtes ouvertes existent (stock sorti). Restaurer la sauvegarde prise avant le 256. Rien n''a été modifié.';
    END IF;
END $verif$;

DELETE FROM sync_table WHERE nom_table IN ('produit_vente_detail', 'mouvement_detail');

DROP TABLE IF EXISTS mouvement_detail;
DROP TABLE IF EXISTS produit_vente_detail;
ALTER TABLE ligne_vente DROP CONSTRAINT IF EXISTS ck_ligne_vente_unites_par_boite;
ALTER TABLE ligne_vente DROP COLUMN IF EXISTS unites_par_boite;
ALTER TABLE lot DROP CONSTRAINT IF EXISTS ck_lot_unites_entamees;
ALTER TABLE lot DROP COLUMN IF EXISTS unites_entamees;

DO $garde$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'mouvement_stock_type_check' AND pg_get_constraintdef(oid) LIKE '%''ouverture_detail''%') THEN
        ALTER TABLE mouvement_stock DROP CONSTRAINT mouvement_stock_type_check;
        ALTER TABLE mouvement_stock ADD CONSTRAINT mouvement_stock_type_check CHECK (type = ANY (ARRAY['entree', 'vente', 'retour_client',
            'retour_fournisseur', 'perime', 'casse', 'ajustement_inventaire', 'destruction', 'echantillon', 'manquant_reception',
            'echange_donne', 'echange_recu', 'instance_sortie', 'instance_retour']));
    END IF;
END $garde$;

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
