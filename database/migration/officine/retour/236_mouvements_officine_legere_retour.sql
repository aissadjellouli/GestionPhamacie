-- =====================================================================
-- Retour du script 236 : retire le suivi au central des règlements et échanges avec les officines légères (table legere_mouvement,
-- curseur confrere_releve.legere_depuis). Refusé s'il existe un mouvement suivi : le retirer ferait perdre le lien entre les règlements
-- et échanges locaux et le central (une nouvelle annonce créerait un doublon chez l'officine légère) ; restaurer plutôt la sauvegarde
-- prise avant le 236. Les règlements et échanges locaux (script 222) ne sont jamais touchés. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
DECLARE v_existe boolean := false;
BEGIN
    IF to_regclass('public.legere_mouvement') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM legere_mouvement)' INTO v_existe;
    END IF;
    IF v_existe THEN
        RAISE EXCEPTION 'Retour 236 refusé : des règlements ou échanges avec une officine légère sont suivis au central. Rien n''a été modifié.';
    END IF;
END $verif$;

DELETE FROM sync_table WHERE nom_table = 'legere_mouvement';
DROP TABLE IF EXISTS legere_mouvement;
ALTER TABLE confrere_releve DROP COLUMN IF EXISTS legere_depuis;
