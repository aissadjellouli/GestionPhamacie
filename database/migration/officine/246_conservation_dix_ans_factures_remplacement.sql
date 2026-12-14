-- =====================================================================
-- 246 -- Conservation fiscale 10 ans et factures corrigées par remplacement (lot « petits correctifs », décisions du titulaire du
--        2026-12-13 ; docs/veille-reglementaire.md § 8, points I1 et I3)
--   1. Conservation : code des procédures fiscales, art. 64, rédaction de la loi de finances pour 2025 (loi 24-08, art. 99, JO n° 84
--      du 26/12/2024, lu) : livres, documents comptables et pièces justificatives gardés 10 ans ; autres documents 6 ans.
--      parametre_fiscal.conservation_annees passe à 10 (valeur ET minimum : 10 à 30, défaut 10). Une valeur plus basse est remontée
--      à 10 ; une valeur de 10 ou plus est gardée. Écriture faite sous le marqueur pharma.reglage_central (comme l'application d'un
--      modèle du central) : ce n'est pas une modification locale du titulaire, elle ne bloque pas un futur modèle « proposé ».
--      Ventes, paiements, annulations et retours : suppression refusée pendant cette durée (fonction conservation_fiscale_proteger du
--      script 112, inchangée, qui lit ce réglage) ; factures, journal fiscal, sceaux et clôtures : jamais supprimés (scripts 043, 112).
--   2. Factures (décret exécutif 05-468, art. 10) : une facture rejetée ne se corrige plus « sous le même numéro, version + 1 » ; elle
--      se REMPLACE (nouvelle facture, nouveau numéro ; l'ancienne passe « remplacée », lisible). Les versions déjà enregistrées
--      (facture_client_version) restent lisibles et imprimables ; toute NOUVELLE version est refusée par la base (déclencheur
--      trg_facture_version_interdite), second rempart derrière l'application.
--   Aucune donnée supprimée. Retour : retour/246_conservation_dix_ans_factures_remplacement_retour.sql. Idempotent. A exécuter après 243.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.parametre_fiscal') IS NULL OR to_regclass('public.facture_client_version') IS NULL
       OR to_regclass('public.demande_droit_personne') IS NULL THEN
        RAISE EXCEPTION 'Passer 243_droits_des_personnes_acces_rectification.sql (et 043, 112) avant 246. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Conservation 10 ans ----
ALTER TABLE parametre_fiscal ALTER COLUMN conservation_annees SET DEFAULT 10;
DO $dix_ans$
DECLARE v_avant text := current_setting('pharma.reglage_central', true);
BEGIN
    PERFORM set_config('pharma.reglage_central', 'on', true);
    UPDATE parametre_fiscal SET conservation_annees = 10 WHERE conservation_annees < 10;
    PERFORM set_config('pharma.reglage_central', coalesce(v_avant, ''), true);
END $dix_ans$;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_parametre_fiscal_conservation'
                   AND pg_get_constraintdef(oid) LIKE '%conservation_annees >= 10%') THEN
        ALTER TABLE parametre_fiscal DROP CONSTRAINT IF EXISTS ck_parametre_fiscal_conservation;
        ALTER TABLE parametre_fiscal ADD CONSTRAINT ck_parametre_fiscal_conservation CHECK (conservation_annees BETWEEN 10 AND 30);
    END IF;
END $garde$;
COMMENT ON COLUMN parametre_fiscal.conservation_annees IS 'Script 246 : durée de conservation des pièces fiscales, 10 à 30 ans (CPF art. 64, LF 2025) ; ventes, paiements, annulations et retours plus récents : suppression refusée';

-- ---- 2. Plus de nouvelle version d'une facture (remplacement seulement) ----
CREATE OR REPLACE FUNCTION facture_version_interdite() RETURNS trigger
LANGUAGE plpgsql SET search_path = 'public', 'pg_temp' AS $$
BEGIN
    RAISE EXCEPTION 'Factures : une facture rejetée ne se corrige plus sous le même numéro ; remplacez-la (nouvelle facture, décret 05-468 art. 10, script 246).'
        USING ERRCODE = 'P0001';
END $$;
COMMENT ON FUNCTION facture_version_interdite() IS 'Script 246 : refuse toute nouvelle version d''une facture (correction « version + 1 » remplacée par le remplacement) ; les versions existantes restent lisibles';
CREATE OR REPLACE TRIGGER trg_facture_version_interdite BEFORE INSERT ON facture_client_version
    FOR EACH ROW EXECUTE FUNCTION facture_version_interdite();
