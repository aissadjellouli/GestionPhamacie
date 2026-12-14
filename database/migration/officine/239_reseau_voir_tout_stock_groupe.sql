-- =====================================================================
-- 239 -- Stock réseau (« go stock réseau », décision du titulaire du 2026-12-12 ; script central 130)
--   Réglage de chaque officine « Les officines du groupe peuvent voir tout mon stock » : reseau_adhesion.voir_tout_stock, DÉSACTIVÉ par
--   défaut, permis pour le cercle « groupe » seulement (groupe du titulaire ; jamais hors groupe), réglé par le titulaire (droit
--   reseau.regler, journal des actions « reseau_regle » avec la valeur avant et après). Table montante (script 178) : la colonne part au
--   central avec la ligne du cercle ; le central (130) ne l'applique qu'aux officines du groupe confirmées des deux côtés.
--   Aucune autre donnée envoyée au central. Aucune donnée existante modifiée. Retour : retour/239_reseau_voir_tout_stock_groupe_retour.sql.
--   Idempotent et rejouable sur une base plus récente. A exécuter après 238.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_adhesion') IS NULL OR to_regclass('public.ligne_inventaire_ouverture') IS NULL THEN
        RAISE EXCEPTION 'Passer 238_raison_lot_instance_ouverture_comptage_pharmacie_fermee.sql (et 178) avant 239. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE reseau_adhesion ADD COLUMN IF NOT EXISTS voir_tout_stock boolean NOT NULL DEFAULT false;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reseau_adhesion_voir_tout_stock' AND conrelid = 'reseau_adhesion'::regclass) THEN
        ALTER TABLE reseau_adhesion ADD CONSTRAINT ck_reseau_adhesion_voir_tout_stock CHECK (NOT voir_tout_stock OR cercle = 'groupe');
    END IF;
END $garde$;
COMMENT ON COLUMN reseau_adhesion.voir_tout_stock IS 'Script 239 : les officines du groupe du titulaire peuvent voir la liste du stock de cette officine (cercle groupe seulement ; faux par défaut ; jamais prix, fournisseur, vente, patient ni médecin).';
