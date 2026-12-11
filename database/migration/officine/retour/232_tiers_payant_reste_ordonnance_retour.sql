-- =====================================================================
-- Retour du script 232 : retire le réglage « Tiers payant sur un reste d'ordonnance » (le réglage choisi est perdu : retour au
-- comportement « payé par le patient ») et la table des remises ; remet la protection des restes du script 231.
-- Refusé s'il existe une remise : elle justifie le délivré actuel des restes ; dans ce cas, restaurer la sauvegarde prise avant le 232
-- (section 1.4 de scripts-base-de-donnees.md). Aucune autre donnée touchée. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
DECLARE v_existe boolean := false;
BEGIN
    -- EXECUTE : la table peut ne pas exister (232 non passé), la requête n'est préparée qu'ici
    IF to_regclass('public.reste_ordonnance_remise') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM reste_ordonnance_remise)' INTO v_existe;
    END IF;
    IF v_existe THEN
        RAISE EXCEPTION 'Retour du 232 refusé : des boîtes rendues ont été remises dans des restes d''ordonnance. Restaurer la sauvegarde prise avant le 232. Rien n''a été modifié.';
    END IF;
END $verif$;

DELETE FROM sync_table WHERE nom_table = 'reste_ordonnance_remise';
DROP TABLE IF EXISTS reste_ordonnance_remise;

-- Protection du script 231 (seulement si ses tables existent)
DO $protection$
BEGIN
    IF to_regclass('public.reste_ordonnance') IS NOT NULL THEN
        EXECUTE $fonction$
CREATE OR REPLACE FUNCTION proteger_reste_ordonnance() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    champs CONSTANT text[] := ARRAY['quantite_delivree', 'statut', 'motif_cloture', 'cloture_le', 'cloture_par'];
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'Reste d''ordonnance : % ne se supprime pas (clore le reste avec un motif)', TG_TABLE_NAME;
    END IF;
    -- to_jsonb : les colonnes du reste n'existent pas sur la table des délivrances
    IF TG_TABLE_NAME = 'reste_ordonnance' AND to_jsonb(OLD) ->> 'statut' = 'ouvert'
       AND (to_jsonb(NEW) ->> 'quantite_delivree')::int >= (to_jsonb(OLD) ->> 'quantite_delivree')::int
       AND (to_jsonb(NEW) - champs) = (to_jsonb(OLD) - champs) THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'Reste d''ordonnance : % ne se modifie pas (reste clos ou délivré, ou délivrance enregistrée)', TG_TABLE_NAME;
END $$;
$fonction$;
    END IF;
END $protection$;

DO $colonne$
BEGIN
    IF to_regclass('public.parametre_instance') IS NOT NULL THEN
        ALTER TABLE parametre_instance DROP COLUMN IF EXISTS tiers_payant_reste_ordonnance;
    END IF;
END $colonne$;
