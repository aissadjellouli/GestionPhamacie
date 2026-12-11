-- =====================================================================
-- Retour du script 233 : retire la délivrance sur une ancienne ordonnance (tables, réglages, protection, droit, classement de
-- synchronisation).
-- Refusé s'il existe une délivrance : elle rattache une vente encaissée à une ancienne ordonnance (trace de la délivrance, compteur) ;
-- la supprimer effacerait cette trace. Dans ce cas, restaurer la sauvegarde prise avant le 233 (section 1.4 de scripts-base-de-donnees.md).
-- Perte sinon : les réglages du titulaire. Le droit reste s'il est cité par le journal (le journal ne se modifie pas). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
DECLARE v_existe boolean := false;
BEGIN
    -- EXECUTE : la table peut ne pas exister (233 non passé), la requête n'est préparée qu'ici
    IF to_regclass('public.delivrance_ancienne_ordonnance') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM delivrance_ancienne_ordonnance)' INTO v_existe;
    END IF;
    IF v_existe THEN
        RAISE EXCEPTION 'Retour du 233 refusé : des délivrances sur une ancienne ordonnance existent. Restaurer la sauvegarde prise avant le 233. Rien n''a été modifié.';
    END IF;
END $verif$;

DELETE FROM sync_table WHERE nom_table IN ('parametre_ancienne_ordonnance', 'delivrance_ancienne_ordonnance', 'delivrance_ancienne_ordonnance_ligne');

DROP TABLE IF EXISTS delivrance_ancienne_ordonnance_ligne;
DROP TABLE IF EXISTS delivrance_ancienne_ordonnance;
DROP TABLE IF EXISTS parametre_ancienne_ordonnance;
DROP FUNCTION IF EXISTS proteger_delivrance_ancienne_ordonnance();

-- Droit : retiré des rôles, puis supprimé s'il n'est pas cité par le journal
DO $droit$
BEGIN
    IF EXISTS (SELECT 1 FROM permission WHERE code = 'caisse.ancienne_ordonnance') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM role_permission WHERE permission_code = 'caisse.ancienne_ordonnance';
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
        BEGIN
            DELETE FROM permission WHERE code = 'caisse.ancienne_ordonnance';
        EXCEPTION WHEN foreign_key_violation THEN
            RAISE NOTICE 'Droit caisse.ancienne_ordonnance gardé : cité par le journal.';
        END;
    END IF;
END $droit$;
