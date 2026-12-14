-- =====================================================================
-- 242 -- Compléments alimentaires : n° d'attestation de classification (décret 26-381, JO n° 85 du 6/12/2026 ;
--        docs/veille-reglementaire.md § 8, point I4)
--   produit.numero_attestation_classification : texte facultatif (1 à 60 caractères, sans espaces en tête ni en queue), saisi sur la fiche
--   produit ; la fiche ne le propose que pour la catégorie « complement_alimentaire ». Le format du n° n'est pas fixé par un texte lu :
--   aucun contrôle de forme, seulement la longueur.
--   Table envoyée au central (bidirectionnelle) : la colonne rejoint le miroir central (002 régénéré par le coordinateur).
--   Aucune donnée existante modifiée. Retour : retour/242_produit_numero_attestation_classification_retour.sql. Idempotent. A exécuter après 241.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.produit') IS NULL OR to_regclass('public.categorie_produit') IS NULL THEN
        RAISE EXCEPTION 'Passer 241_connexions_hors_api_et_interventions.sql (et 045) avant 242. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE produit ADD COLUMN IF NOT EXISTS numero_attestation_classification text NULL;
COMMENT ON COLUMN produit.numero_attestation_classification IS 'Script 242 : n° d''attestation de classification d''un complément alimentaire (décret 26-381), facultatif';

DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_produit_numero_attestation_classification') THEN
        ALTER TABLE produit ADD CONSTRAINT ck_produit_numero_attestation_classification
            CHECK (numero_attestation_classification IS NULL
                   OR (numero_attestation_classification = btrim(numero_attestation_classification)
                       AND char_length(numero_attestation_classification) BETWEEN 1 AND 60));
    END IF;
END $garde$;
