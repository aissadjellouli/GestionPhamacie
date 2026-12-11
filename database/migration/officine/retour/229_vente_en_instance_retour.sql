-- =====================================================================
-- Retour du script 229 : retire la vente en instance d'ordonnance (tables, réglages, numérotation, protections, droit, classement de
-- synchronisation, types de mouvement « instance_sortie » et « instance_retour »).
-- Refusé s'il existe une instance ou un mouvement de stock d'instance : les boîtes prises sont sorties du stock par ces mouvements,
-- les supprimer fausserait le stock. Dans ce cas, restaurer la sauvegarde prise avant le 229 (section 1.4 de scripts-base-de-donnees.md).
-- Perte sinon : les réglages du titulaire. Le droit reste s'il est cité par le journal (le journal ne se modifie pas). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
DECLARE v_existe boolean := false;
BEGIN
    -- EXECUTE : la table peut ne pas exister (229 non passé), la requête n'est préparée qu'ici
    IF to_regclass('public.vente_instance') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM vente_instance)' INTO v_existe;
    END IF;
    IF v_existe OR EXISTS (SELECT 1 FROM mouvement_stock WHERE type IN ('instance_sortie', 'instance_retour')) THEN
        RAISE EXCEPTION 'Retour du 229 refusé : des ventes en instance existent (stock sorti). Restaurer la sauvegarde prise avant le 229. Rien n''a été modifié.';
    END IF;
END $verif$;

DELETE FROM sync_table WHERE nom_table IN ('parametre_instance', 'vente_instance', 'vente_instance_ligne');

DROP TABLE IF EXISTS vente_instance_ligne;
DROP TABLE IF EXISTS vente_instance;
DROP TABLE IF EXISTS parametre_instance;
DROP FUNCTION IF EXISTS proteger_vente_instance();
DROP FUNCTION IF EXISTS numeroter_vente_instance();

-- Droit : retiré des rôles, puis supprimé s'il n'est pas cité par le journal
DO $droit$
BEGIN
    IF EXISTS (SELECT 1 FROM permission WHERE code = 'caisse.vente_instance') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM role_permission WHERE permission_code = 'caisse.vente_instance';
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
        BEGIN
            DELETE FROM permission WHERE code = 'caisse.vente_instance';
        EXCEPTION WHEN foreign_key_violation THEN
            RAISE NOTICE 'Droit caisse.vente_instance gardé : cité par le journal.';
        END;
    END IF;
END $droit$;

DO $garde$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'mouvement_stock_type_check' AND pg_get_constraintdef(oid) LIKE '%''instance_retour''%') THEN
        ALTER TABLE mouvement_stock DROP CONSTRAINT mouvement_stock_type_check;
        ALTER TABLE mouvement_stock ADD CONSTRAINT mouvement_stock_type_check CHECK (type = ANY (ARRAY['entree', 'vente', 'retour_client',
            'retour_fournisseur', 'perime', 'casse', 'ajustement_inventaire', 'destruction', 'echantillon', 'manquant_reception',
            'echange_donne', 'echange_recu']));
    END IF;
END $garde$;
