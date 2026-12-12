-- =====================================================================
-- 235 -- Lot 6 H2-1 : fiche confrère reliée à une officine LÉGÈRE (« go all H2 » du titulaire du 2026-12-11 ; script central 121)
--   Mise en relation demandée depuis la fiche d'un confrère (n° d'agrément), acceptée par le titulaire de l'officine légère au central.
--   * confrere.relation_legere : identifiant de la mise en relation au central (demande en attente, acceptée, refusée ou retirée) ;
--   * confrere.relation_etat : état vu à la dernière relève (demandee, acceptee, refusee, retiree) ; relation_maj : date de cet état ;
--   * confrere.officine_legere : vrai quand la fiche est reliée (officine_reseau) à une officine légère par une relation acceptée.
--     Une fiche reliée à une légère : demandes par le central, PSYCHOTROPES ET STUPÉFIANTS TOUJOURS REFUSÉS (décision du 2026-12-09),
--     quel que soit le réglage E3 du titulaire.
--   Colonnes locales, jamais envoyées au central (table confrere : sync_table « jamais »). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/235_confrere_relie_officine_legere_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 234.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.vente_instance_boite') IS NULL OR NOT EXISTS (SELECT 1 FROM information_schema.columns
            WHERE table_name = 'confrere' AND column_name = 'officine_reseau') THEN
        RAISE EXCEPTION 'Passer 234_boites_instance_mouvements_inventaire.sql (et 225) avant 235. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE confrere ADD COLUMN IF NOT EXISTS officine_legere boolean NOT NULL DEFAULT false;
ALTER TABLE confrere ADD COLUMN IF NOT EXISTS relation_legere uuid;
ALTER TABLE confrere ADD COLUMN IF NOT EXISTS relation_etat text;
ALTER TABLE confrere ADD COLUMN IF NOT EXISTS relation_maj timestamptz;

-- Liste des états et cohérence (posée une seule fois ; refaite seulement si sa définition n'a pas la forme finale)
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_confrere_relation_legere' AND conrelid = 'confrere'::regclass
                   AND pg_get_constraintdef(oid) LIKE '%COALESCE(relation_etat%') THEN
        ALTER TABLE confrere DROP CONSTRAINT IF EXISTS ck_confrere_relation_legere;
        ALTER TABLE confrere ADD CONSTRAINT ck_confrere_relation_legere CHECK (
            (relation_etat IS NULL OR relation_etat = ANY (ARRAY['demandee', 'acceptee', 'refusee', 'retiree']))
            AND (relation_etat IS NULL) = (relation_legere IS NULL)
            AND (NOT officine_legere OR (officine_reseau IS NOT NULL AND coalesce(relation_etat, '') = 'acceptee')));
    END IF;
END $garde$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_confrere_relation_legere ON confrere (relation_legere) WHERE relation_legere IS NOT NULL;

COMMENT ON COLUMN confrere.officine_legere IS 'Script 235 : fiche reliée (officine_reseau) à une officine légère par une mise en relation acceptée ; psychotropes toujours refusés';
COMMENT ON COLUMN confrere.relation_legere IS 'Script 235 : identifiant de la mise en relation avec une officine légère au central (script central 121)';
COMMENT ON COLUMN confrere.relation_etat IS 'Script 235 : état de la mise en relation vu à la relève (demandee, acceptee, refusee, retiree)';
COMMENT ON COLUMN confrere.relation_maj IS 'Script 235 : date de l''état de la mise en relation au central';
