-- =====================================================================
-- 231 -- Reste d'ordonnance à délivrer (lot 3b, décision Q5 du titulaire du 2026-12-09 : délivrance partielle de l'ordonnance)
--   À une vente avec ordonnance (médecin ou ordonnance scannée), le vendeur note pour un produit du panier la quantité prescrite : ce qui
--   n'est pas délivré maintenant est gardé, rattaché au patient bénéficiaire et à l'ordonnance de la vente, et rappelé à la Caisse au
--   prochain choix du patient ; « Délivrer le reste » le met au panier (nouvelle délivrance partielle possible).
--   * reste_ordonnance            : un produit d'une ordonnance : boîtes prescrites, boîtes déjà délivrées (cumul), état (ouvert,
--                                   délivré, clos avec motif), vente d'origine. Un seul reste ouvert par ordonnance et produit.
--   * reste_ordonnance_delivrance : chaque délivrance (vente, boîtes), ajout seul.
--   Pas réutilisé : demande_patient (script 116) suit l'attente d'un produit en rupture (alerte au retour du stock, SMS) ; un reste
--   d'ordonnance se délivre même quand le stock est là, il est lié à une ordonnance et à des ventes.
--   Jamais supprimés ; un reste ne change que par une délivrance ou une clôture motivée. Tables locales, jamais envoyées au central.
--   Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/231_reste_ordonnance_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 230.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.parametre_inventaire_equipe') IS NULL OR to_regclass('public.vente_instance') IS NULL
       OR to_regclass('public.ordonnance') IS NULL OR to_regclass('public.sync_table') IS NULL THEN
        RAISE EXCEPTION 'Passer 230_inventaire_plusieurs_employes.sql avant 231. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Restes d'ordonnance
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS reste_ordonnance (
    id                  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    patient_id          bigint NOT NULL REFERENCES patient(id),
    ordonnance_id       bigint NOT NULL REFERENCES ordonnance(id),
    produit_id          bigint NOT NULL REFERENCES produit(id),
    quantite_prescrite  integer NOT NULL CHECK (quantite_prescrite BETWEEN 1 AND 1000),
    quantite_delivree   integer NOT NULL DEFAULT 0 CHECK (quantite_delivree >= 0),
    statut              text NOT NULL DEFAULT 'ouvert' CHECK (statut IN ('ouvert', 'delivre', 'clos')),
    vente_id            bigint NOT NULL REFERENCES vente(id),
    cree_le             timestamptz NOT NULL DEFAULT now(),
    cree_par            bigint REFERENCES utilisateur(id),
    motif_cloture       text,
    cloture_le          timestamptz,
    cloture_par         bigint REFERENCES utilisateur(id),
    CONSTRAINT ck_reste_ordonnance_quantites CHECK (quantite_delivree <= quantite_prescrite),
    CONSTRAINT ck_reste_ordonnance_ouvert CHECK (statut <> 'ouvert' OR quantite_delivree < quantite_prescrite),
    CONSTRAINT ck_reste_ordonnance_delivre CHECK (statut <> 'delivre' OR quantite_delivree = quantite_prescrite),
    CONSTRAINT ck_reste_ordonnance_clos CHECK (statut <> 'clos' OR length(btrim(coalesce(motif_cloture, ''))) >= 3)
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_reste_ordonnance_ouvert ON reste_ordonnance (ordonnance_id, produit_id) WHERE statut = 'ouvert';
CREATE INDEX IF NOT EXISTS idx_reste_ordonnance_patient ON reste_ordonnance (patient_id, cree_le DESC);
CREATE INDEX IF NOT EXISTS idx_reste_ordonnance_vente ON reste_ordonnance (vente_id);

CREATE TABLE IF NOT EXISTS reste_ordonnance_delivrance (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reste_id    bigint NOT NULL REFERENCES reste_ordonnance(id),
    vente_id    bigint NOT NULL REFERENCES vente(id),
    quantite    integer NOT NULL CHECK (quantite BETWEEN 1 AND 1000),
    le          timestamptz NOT NULL DEFAULT now(),
    par         bigint REFERENCES utilisateur(id)
);
CREATE INDEX IF NOT EXISTS idx_reste_ordonnance_delivrance_reste ON reste_ordonnance_delivrance (reste_id);
CREATE INDEX IF NOT EXISTS idx_reste_ordonnance_delivrance_vente ON reste_ordonnance_delivrance (vente_id);

-- ---------------------------------------------------------------------
-- 2. Protections : jamais de suppression ; un reste ouvert ne change que par ses boîtes délivrées et sa clôture ; une délivrance
--    ne se modifie pas
-- ---------------------------------------------------------------------
-- Script 232 : fonction redéfinie (boîtes rendues par un retour remises dans le reste) ; créée ici seulement si le 232 n'est pas passé
-- (rejeu de la suite sur une base plus récente : la version du 232 est gardée)
DO $garde$
BEGIN
    IF to_regclass('public.reste_ordonnance_remise') IS NULL THEN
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
END $garde$;
DROP TRIGGER IF EXISTS trg_reste_ordonnance_protege ON reste_ordonnance;
CREATE TRIGGER trg_reste_ordonnance_protege BEFORE UPDATE OR DELETE ON reste_ordonnance FOR EACH ROW EXECUTE FUNCTION proteger_reste_ordonnance();
DROP TRIGGER IF EXISTS trg_reste_ordonnance_delivrance_protege ON reste_ordonnance_delivrance;
CREATE TRIGGER trg_reste_ordonnance_delivrance_protege BEFORE UPDATE OR DELETE ON reste_ordonnance_delivrance
    FOR EACH ROW EXECUTE FUNCTION proteger_reste_ordonnance();

-- ---------------------------------------------------------------------
-- 3. Synchronisation : tables locales, jamais envoyées au central
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('reste_ordonnance', 'jamais', '{}', '{}', false, 'Reste d''ordonnance à délivrer : produits prescrits non encore délivrés, script 231'),
    ('reste_ordonnance_delivrance', 'jamais', '{}', '{}', false, 'Reste d''ordonnance à délivrer : délivrances, script 231')
ON CONFLICT (nom_table) DO NOTHING;
