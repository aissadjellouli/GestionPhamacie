-- =====================================================================
-- Retour arrière du script 204 (liste des médicaments de la CNAS)
--   Vide nomenclature_cnas : les codes CNAS, leur correspondance et les indicateurs de majoration (y compris ceux validés par le titulaire)
--   sont PERDUS ; les volets ne reconnaissent plus que les codes associés à la main (chifa_code_produit) et la majoration 20 % n'est
--   plus calculée. Rien d'autre ne change.
--   Rejouable sans erreur (table absente : rien à faire). A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les
--   outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $$
BEGIN
    IF to_regclass('nomenclature_cnas') IS NOT NULL THEN
        DELETE FROM nomenclature_cnas;
    END IF;
END $$;
