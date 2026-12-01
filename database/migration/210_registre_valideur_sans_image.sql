-- =====================================================================
-- 210 -- Registre des psychotropes : valideur d'une délivrance sans image d'ordonnance
--   (décision du titulaire du 2026-12-01 : un psychotrope ou stupéfiant vendu SANS image d'ordonnance est validé par le code comptoir
--   d'un AUTRE employé actif qui a le droit « vendre sans ordonnance », jamais par le vendeur lui-même ; le journal et le registre
--   nomment le vendeur ET le valideur).
--   * registre_psychotrope.valideur_id (facultatif) : employé qui a validé la délivrance sans image. NULL pour toute autre ligne
--     (délivrance avec image, entrées, retours, destructions…) et pour les lignes déjà inscrites. Jamais le vendeur
--     (ck_registre_psy_valideur_autre : valideur_id <> utilisateur_id). Le registre reste non modifiable (trg_registre_immuable).
--   * La représentation canonique (registre_canonique, format registre-v1) n'est PAS changée : les empreintes déjà posées restent valables.
--   * La colonne PART au serveur central comme les autres n° d'employés (décision du titulaire du 2026-12-01, « ok recommandations psy ») :
--     elle n'est pas dans colonnes_exclues (retirée si une première version de ce script l'y avait mise) ; miroir central 002 régénéré.
--   Aucune donnée existante modifiée ni supprimée. Retour : retour/210_registre_valideur_sans_image_retour.sql.
--   Idempotent et rejouable sur une base plus récente. A exécuter après 209_vitrine_diffusion_locale.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.sync_table') IS NULL OR to_regclass('public.registre_psychotrope') IS NULL THEN
        RAISE EXCEPTION 'Registre ou synchronisation absents : passer toute la suite avant 210. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE registre_psychotrope ADD COLUMN IF NOT EXISTS valideur_id bigint REFERENCES utilisateur(id);
COMMENT ON COLUMN registre_psychotrope.valideur_id IS 'Script 210 : employé qui a validé (code comptoir) la délivrance sans image d''ordonnance ; NULL sinon ; jamais le vendeur (utilisateur_id)';

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_registre_psy_valideur_autre') THEN
        ALTER TABLE registre_psychotrope ADD CONSTRAINT ck_registre_psy_valideur_autre
            CHECK (valideur_id IS NULL OR valideur_id <> utilisateur_id);
    END IF;
END $$;

-- Ne part pas au central (le miroir central n'a pas la colonne)
UPDATE sync_table SET colonnes_exclues = array_remove(colonnes_exclues, 'valideur_id')
WHERE nom_table = 'registre_psychotrope' AND 'valideur_id' = ANY (colonnes_exclues);
