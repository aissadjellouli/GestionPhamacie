-- =====================================================================
-- Retour du script 237 : retire la reprise des échanges de la version légère (tables legere_reprise et legere_historique, mode
-- « reprise » des règlements). Refusé si une reprise a été faite (historique repris ou solde d'ouverture enregistré) : le retirer ferait
-- perdre l'historique et fausserait les soldes ; restaurer plutôt la sauvegarde prise avant le 237. Les règlements et échanges locaux
-- (script 222) ne sont jamais touchés. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
DECLARE v_existe boolean := false;
BEGIN
    IF to_regclass('public.legere_historique') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM legere_historique)' INTO v_existe;
    END IF;
    IF v_existe OR EXISTS (SELECT 1 FROM echange_reglement WHERE mode = 'reprise') THEN
        RAISE EXCEPTION 'Retour 237 refusé : les échanges de la version légère ont été repris (historique ou solde d''ouverture). Rien n''a été modifié.';
    END IF;
END $verif$;

DELETE FROM sync_table WHERE nom_table IN ('legere_reprise', 'legere_historique');
DROP TABLE IF EXISTS legere_historique;
DROP FUNCTION IF EXISTS legere_historique_ajout_seul();
DROP TABLE IF EXISTS legere_reprise;
ALTER TABLE echange_reglement DROP CONSTRAINT IF EXISTS ck_echange_reglement_reprise;
DO $garde$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'echange_reglement_mode_check' AND conrelid = 'echange_reglement'::regclass
               AND pg_get_constraintdef(oid) LIKE '%reprise%') THEN
        ALTER TABLE echange_reglement DROP CONSTRAINT echange_reglement_mode_check;
        ALTER TABLE echange_reglement ADD CONSTRAINT echange_reglement_mode_check CHECK (mode IN ('especes', 'cheque', 'virement', 'autre'));
    END IF;
END $garde$;
