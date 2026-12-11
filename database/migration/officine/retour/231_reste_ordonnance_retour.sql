-- =====================================================================
-- Retour du script 231 : retire les restes d'ordonnance (tables, protections, classement de synchronisation).
-- Refusé s'il existe un reste d'ordonnance : il est lié à des ventes et à des ordonnances de patients ; dans ce cas, restaurer la
-- sauvegarde prise avant le 231 (section 1.4 de scripts-base-de-donnees.md). Aucune autre donnée touchée. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
DECLARE v_existe boolean := false;
BEGIN
    -- EXECUTE : la table peut ne pas exister (231 non passé), la requête n'est préparée qu'ici
    IF to_regclass('public.reste_ordonnance') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM reste_ordonnance)' INTO v_existe;
    END IF;
    IF v_existe THEN
        RAISE EXCEPTION 'Retour du 231 refusé : des restes d''ordonnance existent. Restaurer la sauvegarde prise avant le 231. Rien n''a été modifié.';
    END IF;
END $verif$;

DELETE FROM sync_table WHERE nom_table IN ('reste_ordonnance', 'reste_ordonnance_delivrance');
DROP TABLE IF EXISTS reste_ordonnance_delivrance;
DROP TABLE IF EXISTS reste_ordonnance;
DROP FUNCTION IF EXISTS proteger_reste_ordonnance();
