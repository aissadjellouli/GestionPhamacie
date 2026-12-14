-- =====================================================================
-- 249 -- Référentiels de conformité (lot « petits correctifs », décisions du titulaire du 2026-12-13 ; docs/veille-reglementaire.md § 8)
--   1. Wilaya 68 écrite « Bou Saâda » comme au décret présidentiel 26-206 (le script 184 avait écrit « Bou Saada » ; il ne la change
--      plus). Même correction au central (script central 135). Seul l'ancien nom est remplacé.
--   2. Catégories de produits (liste fermée) : « Produits vétérinaires » et « Produits chimiques non thérapeutiques », marchandises
--      autorisées en officine (arrêté n° 52 du 10/07/1995, source secondaire) ; non comptées en « médicaments » ; aucun taux de TVA
--      proposé d'office [À VÉRIFIER avec le comptable] (le taux se choisit sur la fiche).
--   3. Taux de TVA de 9 % (code des TCA, art. 23) disponible au choix (« Taux réduit ») ; jamais posé d'office sur un produit. Un taux
--      déjà présent (ajouté par le titulaire) est gardé tel quel.
--   Aucune autre donnée modifiée. Retour : retour/249_bou_saada_familles_veterinaire_chimique_tva_9_retour.sql. Idempotent.
--   A exécuter après 248.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.parametre_anonymisation') IS NULL OR to_regclass('public.taux_tva') IS NULL OR to_regclass('public.wilaya') IS NULL THEN
        RAISE EXCEPTION 'Passer 248_anonymisation_patients_inactifs.sql (et 171, 125) avant 249. Rien n''a été modifié.';
    END IF;
END $prerequis$;

UPDATE wilaya SET nom = 'Bou Saâda' WHERE code = '68' AND nom = 'Bou Saada';

INSERT INTO categorie_produit (code, libelle, medicament, ordre) VALUES
    ('veterinaire', 'Produits vétérinaires', false, 82),
    ('chimique_non_therapeutique', 'Produits chimiques non thérapeutiques', false, 84)
ON CONFLICT (code) DO NOTHING;

INSERT INTO taux_tva (taux, libelle) VALUES (9, 'Taux réduit') ON CONFLICT (taux) DO NOTHING;
