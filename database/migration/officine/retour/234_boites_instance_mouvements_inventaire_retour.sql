-- =====================================================================
-- Retour du script 234 : retire les boîtes identifiées des instances d'ordonnance et les mouvements notés pendant le comptage d'un
-- inventaire (tables, déclencheur, statuts « en_instance » et « perdue », événement « instance », classement de synchronisation).
-- Refusé s'il existe une boîte prise en instance, une boîte « en_instance » ou « perdue », un événement « instance » ou un mouvement noté
-- pendant un comptage : les supprimer effacerait la trace des boîtes ou des réponses des employés (écarts d'inventaire). Dans ce cas,
-- restaurer la sauvegarde prise avant le 234 (section 1.4 de scripts-base-de-donnees.md). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
DECLARE v_existe boolean := false;
BEGIN
    -- EXECUTE : les tables peuvent ne pas exister (234 non passé), la requête n'est préparée qu'ici
    IF to_regclass('public.vente_instance_boite') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM vente_instance_boite)' INTO v_existe;
    END IF;
    IF NOT v_existe AND to_regclass('public.ligne_inventaire_mouvement') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM ligne_inventaire_mouvement)' INTO v_existe;
    END IF;
    IF NOT v_existe THEN
        v_existe := EXISTS (SELECT 1 FROM boite WHERE statut IN ('en_instance', 'perdue'))
                    OR EXISTS (SELECT 1 FROM boite_evenement WHERE type = 'instance');
    END IF;
    IF v_existe THEN
        RAISE EXCEPTION 'Retour du 234 refusé : des boîtes ont été prises en instance ou des mouvements ont été notés pendant un comptage. Restaurer la sauvegarde prise avant le 234. Rien n''a été modifié.';
    END IF;
END $verif$;

DELETE FROM sync_table WHERE nom_table IN ('vente_instance_boite', 'ligne_inventaire_mouvement');

DROP TRIGGER IF EXISTS trg_mouvement_pendant_comptage ON mouvement_stock;
DROP FUNCTION IF EXISTS noter_mouvement_pendant_comptage();
DROP TABLE IF EXISTS ligne_inventaire_mouvement;
DROP TABLE IF EXISTS vente_instance_boite;

DO $garde$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_statut_check' AND pg_get_constraintdef(oid) LIKE '%''en_instance''%') THEN
        ALTER TABLE boite DROP CONSTRAINT boite_statut_check;
        ALTER TABLE boite ADD CONSTRAINT boite_statut_check CHECK (statut = ANY (ARRAY['en_stock', 'vendue', 'retournee_fournisseur', 'detruite',
            'retour_client', 'donnee', 'manquante', 'cedee']));
    END IF;
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_evenement_type_check' AND pg_get_constraintdef(oid) LIKE '%''instance''%') THEN
        ALTER TABLE boite_evenement DROP CONSTRAINT boite_evenement_type_check;
        ALTER TABLE boite_evenement ADD CONSTRAINT boite_evenement_type_check CHECK (type = ANY (ARRAY['reception', 'vente', 'retour_client',
            'retour_fournisseur', 'destruction', 'blocage', 'correction', 'inventaire', 'echantillon', 'manquant_reception', 'echange']));
    END IF;
END $garde$;
