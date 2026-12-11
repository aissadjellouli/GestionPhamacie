-- =====================================================================
-- 232 -- Reste d'ordonnance : tiers payant à la délivrance du reste (réglage du titulaire) et boîtes rendues remises dans le reste
--   (« go recommandations » du titulaire du 2026-12-11, décisions 1 et 2)
--   * parametre_instance.tiers_payant_reste_ordonnance : réglage « Tiers payant sur un reste d'ordonnance » (Administration › Caisse ›
--     Instances d'ordonnance), DÉSACTIVÉ par défaut : les boîtes d'un reste délivré à une visite suivante sont payées par le patient
--     (aucune part de l'organisme) ; activé : contrôles Chifa habituels et part de l'organisme calculée normalement. Imposé par le serveur.
--   * reste_ordonnance_remise : retour (avoir) d'une vente qui a gardé ou délivré un reste, case « Remettre ces boîtes dans le reste à
--     délivrer » cochée : les boîtes rendues sont rajoutées au reste (rouvert s'il était « délivré », jamais au-delà du prescrit ; jamais
--     pour un reste clos avec motif). Une ligne par remise (reste, vente, retour, boîtes), ajout seul.
--   * proteger_reste_ordonnance : en plus des règles du 231, le délivré d'un reste ouvert ou délivré peut baisser, seulement jusqu'à
--     « boîtes délivrées − boîtes remises » enregistrées (la remise est écrite avant, dans la même transaction que le retour).
--   Tables locales, jamais envoyées au central. Aucune donnée existante modifiée ni supprimée (le réglage existant prend « non »).
--   Retour : retour/232_tiers_payant_reste_ordonnance_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 231.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reste_ordonnance') IS NULL OR to_regclass('public.reste_ordonnance_delivrance') IS NULL
       OR to_regclass('public.parametre_instance') IS NULL OR to_regclass('public.retour_client') IS NULL
       OR to_regclass('public.sync_table') IS NULL THEN
        RAISE EXCEPTION 'Passer 231_reste_ordonnance.sql avant 232. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Réglage du titulaire : tiers payant sur un reste d'ordonnance (non par défaut)
-- ---------------------------------------------------------------------
ALTER TABLE parametre_instance ADD COLUMN IF NOT EXISTS tiers_payant_reste_ordonnance boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN parametre_instance.tiers_payant_reste_ordonnance IS 'Script 232 : tiers payant sur la délivrance d''un reste d''ordonnance (non par défaut : payé par le patient)';

-- ---------------------------------------------------------------------
-- 2. Boîtes rendues remises dans le reste à délivrer
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS reste_ordonnance_remise (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reste_id    bigint NOT NULL REFERENCES reste_ordonnance(id),
    vente_id    bigint NOT NULL REFERENCES vente(id),
    retour_id   bigint NOT NULL REFERENCES retour_client(id),
    quantite    integer NOT NULL CHECK (quantite BETWEEN 1 AND 1000),
    le          timestamptz NOT NULL DEFAULT now(),
    par         bigint REFERENCES utilisateur(id)
);
COMMENT ON TABLE reste_ordonnance_remise IS 'Reste d''ordonnance (script 232) : boîtes rendues par un retour, remises dans le reste à délivrer';
CREATE INDEX IF NOT EXISTS idx_reste_ordonnance_remise_reste ON reste_ordonnance_remise (reste_id);
CREATE INDEX IF NOT EXISTS idx_reste_ordonnance_remise_vente ON reste_ordonnance_remise (vente_id);
CREATE INDEX IF NOT EXISTS idx_reste_ordonnance_remise_retour ON reste_ordonnance_remise (retour_id);

-- ---------------------------------------------------------------------
-- 3. Protections : celles du 231, plus la remise justifiée par les remises enregistrées
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION proteger_reste_ordonnance() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    champs CONSTANT text[] := ARRAY['quantite_delivree', 'statut', 'motif_cloture', 'cloture_le', 'cloture_par'];
    o jsonb;
    n jsonb;
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'Reste d''ordonnance : % ne se supprime pas (clore le reste avec un motif)', TG_TABLE_NAME;
    END IF;
    -- to_jsonb : les colonnes du reste n'existent pas sur la table des délivrances ni sur celle des remises
    IF TG_TABLE_NAME = 'reste_ordonnance' THEN
        o := to_jsonb(OLD);
        n := to_jsonb(NEW);
        -- Script 231 : délivrance ou clôture d'un reste ouvert
        IF o ->> 'statut' = 'ouvert' AND (n ->> 'quantite_delivree')::int >= (o ->> 'quantite_delivree')::int
           AND (n - champs) = (o - champs) THEN
            RETURN NEW;
        END IF;
        -- Script 232 : boîtes rendues remises dans un reste ouvert ou délivré (jamais clos), qui reste ou redevient ouvert ; le délivré ne
        -- descend qu'à « délivrances − remises » enregistrées (remise écrite avant, dans la transaction du retour)
        IF o ->> 'statut' IN ('ouvert', 'delivre') AND n ->> 'statut' IN ('ouvert', 'delivre')
           AND (n ->> 'quantite_delivree')::int < (o ->> 'quantite_delivree')::int
           AND (n - champs) = (o - champs) AND n ->> 'cloture_le' IS NULL AND n ->> 'motif_cloture' IS NULL
           AND (n ->> 'quantite_delivree')::int =
               (SELECT COALESCE(sum(d.quantite), 0) FROM reste_ordonnance_delivrance d WHERE d.reste_id = (o ->> 'id')::bigint)
             - (SELECT COALESCE(sum(m.quantite), 0) FROM reste_ordonnance_remise m WHERE m.reste_id = (o ->> 'id')::bigint) THEN
            RETURN NEW;
        END IF;
    END IF;
    RAISE EXCEPTION 'Reste d''ordonnance : % ne se modifie pas (reste clos ou délivré, délivrance ou remise enregistrée)', TG_TABLE_NAME;
END $$;
DROP TRIGGER IF EXISTS trg_reste_ordonnance_remise_protege ON reste_ordonnance_remise;
CREATE TRIGGER trg_reste_ordonnance_remise_protege BEFORE UPDATE OR DELETE ON reste_ordonnance_remise
    FOR EACH ROW EXECUTE FUNCTION proteger_reste_ordonnance();

-- ---------------------------------------------------------------------
-- 4. Synchronisation : table locale, jamais envoyée au central
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('reste_ordonnance_remise', 'jamais', '{}', '{}', false, 'Reste d''ordonnance à délivrer : boîtes rendues remises dans le reste, script 232')
ON CONFLICT (nom_table) DO NOTHING;
