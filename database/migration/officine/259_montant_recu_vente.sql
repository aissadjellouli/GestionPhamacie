-- =====================================================================
-- 259 -- Montant reçu en espèces gardé avec la vente (point « montant reçu et rendu » de l'étude du 2026-12-14, docs/reste-a-prendre-logiciel-c.md) :
--   * paiement.montant_recu : somme remise par le client pour un paiement en espèces d'une vente ; le rendu s'en déduit
--     (montant_recu - montant). Une contestation de rendu peut ainsi être revérifiée. Null : paiement d'un autre mode, ou enregistré
--     avant ce script.
--   * Gardé à l'officine (exclu de l'envoi au central, inutile au central).
--   Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/259_montant_recu_vente_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 258.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.cheque_impaye') IS NULL THEN
        RAISE EXCEPTION 'Passer 258_cheque_client.sql avant 259. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE paiement ADD COLUMN IF NOT EXISTS montant_recu numeric(12,2);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_paiement_montant_recu') THEN
        ALTER TABLE paiement ADD CONSTRAINT ck_paiement_montant_recu
            CHECK (montant_recu IS NULL OR (mode = 'especes' AND montant_recu >= montant));
    END IF;
END $garde$;
COMMENT ON COLUMN paiement.montant_recu IS 'Script 259 : somme remise en espèces par le client (rendu = montant_recu - montant) ; null pour un autre mode ou avant le script';

UPDATE sync_table SET colonnes_exclues = '{cle_idempotence,cheque_numero,cheque_banque,cheque_date,cheque_tireur,montant_recu}'
WHERE nom_table = 'paiement' AND NOT ('montant_recu' = ANY (colonnes_exclues));

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
