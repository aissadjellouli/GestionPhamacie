-- =====================================================================
-- Retour du script 251 : retire le chiffrement des sauvegardes. REFUSÉ dès qu'une clé de restauration a été créée ou qu'un essai de
-- restauration a été noté (la clé publique est nécessaire pour savoir quel fichier de clé ouvre quelles sauvegardes ; les essais sont
-- des preuves). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $garde$
DECLARE v_lignes boolean := false;
BEGIN
    IF to_regclass('public.cle_sauvegarde') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM cle_sauvegarde)' INTO v_lignes;
    END IF;
    IF NOT v_lignes AND to_regclass('public.essai_restauration') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM essai_restauration)' INTO v_lignes;
    END IF;
    IF v_lignes THEN
        RAISE EXCEPTION 'Retour 251 refusé : une clé de restauration ou un essai de restauration existe (gardés). Rien n''a été modifié.';
    END IF;
END $garde$;

DROP TABLE IF EXISTS essai_restauration;
DROP TABLE IF EXISTS cle_sauvegarde;
DROP FUNCTION IF EXISTS cle_sauvegarde_protegee();
ALTER TABLE parametre_sauvegarde DROP COLUMN IF EXISTS derniere_alerte_non_chiffree;
ALTER TABLE parametre_sauvegarde DROP COLUMN IF EXISTS derniere_alerte_essai_restauration;
DELETE FROM sync_table WHERE nom_table IN ('cle_sauvegarde', 'essai_restauration');
