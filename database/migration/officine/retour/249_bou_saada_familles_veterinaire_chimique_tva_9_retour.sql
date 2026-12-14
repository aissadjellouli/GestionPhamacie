-- =====================================================================
-- Retour du script 249 : wilaya 68 de nouveau « Bou Saada » ; les deux catégories et le taux de 9 % sont retirés s'ils ne servent à
-- rien (aucun produit, aucune remise, aucun coefficient de saison, aucune ligne), sinon désactivés. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

UPDATE wilaya SET nom = 'Bou Saada' WHERE code = '68' AND nom = 'Bou Saâda';

DO $retour$
DECLARE c text;
BEGIN
    FOREACH c IN ARRAY ARRAY['veterinaire', 'chimique_non_therapeutique'] LOOP
        -- Coefficients de saison : clé en cascade (script 191) ; jamais effacés par ce retour (revue du 2026-12-14) : catégorie désactivée
        IF EXISTS (SELECT 1 FROM saison_famille_coefficient WHERE categorie_code = c) THEN
            UPDATE categorie_produit SET actif = false WHERE code = c;
            CONTINUE;
        END IF;
        BEGIN
            DELETE FROM categorie_produit WHERE code = c;
        EXCEPTION WHEN foreign_key_violation THEN
            UPDATE categorie_produit SET actif = false WHERE code = c;
        END;
    END LOOP;
END $retour$;
-- 9 % (seulement celui posé par le 249, libellé « Taux réduit ») : retiré s'il ne sert à aucun produit ni prestation, sinon gardé
DO $retour$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM produit WHERE taux_tva = 9) AND NOT EXISTS (SELECT 1 FROM type_prestation WHERE taux_tva = 9) THEN
        DELETE FROM taux_tva WHERE taux = 9 AND libelle = 'Taux réduit';
    END IF;
EXCEPTION WHEN foreign_key_violation THEN
    NULL;
END $retour$;
