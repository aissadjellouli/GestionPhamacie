-- =====================================================================
-- 256 -- Vente au détail (comprimé, flacon) (décisions du titulaire du 2026-12-15 ; docs/regles-metier.md « Vente au détail ») :
--   * produit_vente_detail : produits que le titulaire autorise à la vente au détail (présence = autorisé). Il faut une contenance
--     (unités par boîte) d'au moins 2 ; jamais un psychotrope ni un stupéfiant (contrôlé par le logiciel), jamais en tiers payant.
--     Réglage propre à l'officine, jamais envoyé au serveur central.
--   * lot.unites_entamees : unités restantes des boîtes ouvertes du lot pour la vente au détail. Les boîtes entières restent dans
--     lot.quantite_disponible ; une boîte ouverte en sort (mouvement_stock « ouverture_detail », -1) et ses unités passent ici.
--   * ligne_vente.unites_par_boite : renseigné pour une ligne vendue au détail (quantite = unités, prix_unitaire = prix d'une unité) ;
--     null pour une ligne vendue à la boîte (comme avant).
--   * mouvement_detail : chaque mouvement d'unités (ouverture d'une boîte, vente, annulation, retour) ; montante comme mouvement_stock.
--   Aucune donnée existante modifiée ni supprimée (la liste des types de mouvement_stock est élargie, sans perdre de valeur).
--   Retour : retour/256_vente_au_detail_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 255.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.parametre_reception') IS NULL OR to_regclass('public.mouvement_stock') IS NULL
       OR to_regprocedure('public.sync_installer_declencheurs()') IS NULL THEN
        RAISE EXCEPTION 'Passer 255_peremption_minimale_reception.sql avant 256. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Produits vendus au détail (réglage du titulaire)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS produit_vente_detail (
    produit_id   bigint       PRIMARY KEY REFERENCES produit (id),
    modifie_le   timestamptz  NOT NULL DEFAULT now(),
    modifie_par  bigint       REFERENCES utilisateur (id)
);
COMMENT ON TABLE produit_vente_detail IS 'Vente au détail (script 256) : produits autorisés par le titulaire à la vente à l''unité (comprimé, flacon) ; contenance d''au moins 2, jamais un psychotrope, jamais en tiers payant';

-- ---------------------------------------------------------------------
-- 2. Unités des boîtes ouvertes, unité de la ligne de vente
-- ---------------------------------------------------------------------
ALTER TABLE lot ADD COLUMN IF NOT EXISTS unites_entamees integer NOT NULL DEFAULT 0;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_lot_unites_entamees') THEN
        ALTER TABLE lot ADD CONSTRAINT ck_lot_unites_entamees CHECK (unites_entamees >= 0);
    END IF;
END $garde$;
COMMENT ON COLUMN lot.unites_entamees IS 'Script 256 : unités restantes des boîtes ouvertes pour la vente au détail (hors quantite_disponible, qui compte les boîtes entières)';

ALTER TABLE ligne_vente ADD COLUMN IF NOT EXISTS unites_par_boite integer;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_ligne_vente_unites_par_boite') THEN
        ALTER TABLE ligne_vente ADD CONSTRAINT ck_ligne_vente_unites_par_boite
            CHECK (unites_par_boite IS NULL OR (unites_par_boite BETWEEN 2 AND 10000 AND produit_id IS NOT NULL));
    END IF;
END $garde$;
COMMENT ON COLUMN ligne_vente.unites_par_boite IS 'Script 256 : ligne vendue au détail (quantite en unités, prix_unitaire d''une unité), contenance de la boîte à la vente ; null : vendue à la boîte';

-- ---------------------------------------------------------------------
-- 3. Ouverture d'une boîte : mouvement de stock (une boîte entière en moins)
-- ---------------------------------------------------------------------
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'mouvement_stock_type_check' AND pg_get_constraintdef(oid) LIKE '%''ouverture_detail''%') THEN
        ALTER TABLE mouvement_stock DROP CONSTRAINT IF EXISTS mouvement_stock_type_check;
        ALTER TABLE mouvement_stock ADD CONSTRAINT mouvement_stock_type_check CHECK (type = ANY (ARRAY['entree', 'vente', 'retour_client',
            'retour_fournisseur', 'perime', 'casse', 'ajustement_inventaire', 'destruction', 'echantillon', 'manquant_reception',
            'echange_donne', 'echange_recu', 'instance_sortie', 'instance_retour', 'ouverture_detail']));
    END IF;
END $garde$;

-- ---------------------------------------------------------------------
-- 4. Mouvements d'unités
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS mouvement_detail (
    id              bigint       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    lot_id          bigint       NOT NULL REFERENCES lot (id),
    type            text         NOT NULL CHECK (type IN ('ouverture', 'vente', 'annulation_vente', 'retour_client')),
    unites          integer      NOT NULL CHECK (unites <> 0),
    ligne_vente_id  bigint       REFERENCES ligne_vente (id),
    reference       text,
    utilisateur_id  bigint       REFERENCES utilisateur (id),
    cree_le         timestamptz  NOT NULL DEFAULT now(),
    officine_id     uuid         NOT NULL DEFAULT officine_courante()
);
COMMENT ON TABLE mouvement_detail IS 'Vente au détail (script 256) : mouvements d''unités des boîtes ouvertes (ouverture +, vente -, annulation et retour +) ; lot.unites_entamees en est la somme';
CREATE INDEX IF NOT EXISTS ix_mouvement_detail_lot ON mouvement_detail (lot_id);
CREATE INDEX IF NOT EXISTS ix_mouvement_detail_ligne_vente ON mouvement_detail (ligne_vente_id) WHERE ligne_vente_id IS NOT NULL;

-- ---------------------------------------------------------------------
-- 5. Synchronisation : réglage local, mouvements montants comme mouvement_stock
-- ---------------------------------------------------------------------
-- Forme (nom, sens, colonnes_exclues, colonnes_patient, porteur) : celle que lit le générateur du miroir central (clé par défaut {id})
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('mouvement_detail', 'montante', '{}', '{}', false, 'Vente au détail : mouvements d''unités des boîtes ouvertes, script 256')
ON CONFLICT (nom_table) DO NOTHING;
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('produit_vente_detail', 'jamais', '{produit_id}', '{}', '{}', false, 'Vente au détail : produits autorisés par le titulaire, script 256')
ON CONFLICT (nom_table) DO NOTHING;
-- Clé de produit_vente_detail : son produit (rattrapage d'une première version du script qui gardait la clé par défaut {id})
UPDATE sync_table SET cle_colonnes = '{produit_id}' WHERE nom_table = 'produit_vente_detail' AND cle_colonnes = '{id}';

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
