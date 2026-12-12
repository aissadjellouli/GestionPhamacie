-- =====================================================================
-- Retour du script 235 : retire les colonnes de la mise en relation d'une fiche confrère avec une officine légère.
-- Refusé s'il existe une fiche avec une mise en relation (en attente, acceptée, refusée ou retirée) : la retirer ferait perdre le lien
-- avec le central ; retirer d'abord la relation depuis la fiche, ou restaurer la sauvegarde prise avant le 235. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
DECLARE v_existe boolean := false;
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'confrere' AND column_name = 'relation_legere') THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM confrere WHERE relation_legere IS NOT NULL OR officine_legere)' INTO v_existe;
    END IF;
    IF v_existe THEN
        RAISE EXCEPTION 'Retour 235 refusé : une fiche confrère a une mise en relation avec une officine légère. Rien n''a été modifié.';
    END IF;
END $verif$;

DROP INDEX IF EXISTS ux_confrere_relation_legere;
ALTER TABLE confrere DROP CONSTRAINT IF EXISTS ck_confrere_relation_legere;
ALTER TABLE confrere DROP COLUMN IF EXISTS relation_maj;
ALTER TABLE confrere DROP COLUMN IF EXISTS relation_etat;
ALTER TABLE confrere DROP COLUMN IF EXISTS relation_legere;
ALTER TABLE confrere DROP COLUMN IF EXISTS officine_legere;
