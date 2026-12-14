-- =====================================================================
-- Tests du script 249 (Bou Saâda, catégories vétérinaire et chimique, TVA 9 %) et de son retour, en transaction ANNULÉE, depuis la
-- racine du dépôt, sur une base où les scripts 001 à 248 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/249_bou_saada_familles_veterinaire_chimique_tva_9_tests.sql
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../249_bou_saada_familles_veterinaire_chimique_tva_9.sql
\ir ../retour/249_bou_saada_familles_veterinaire_chimique_tva_9_retour.sql
\ir ../retour/249_bou_saada_familles_veterinaire_chimique_tva_9_retour.sql
DO $$ BEGIN ASSERT (SELECT nom FROM wilaya WHERE code = '68') = 'Bou Saada', 'retour : ancien nom'; END $$;
\ir ../249_bou_saada_familles_veterinaire_chimique_tva_9.sql
\ir ../249_bou_saada_familles_veterinaire_chimique_tva_9.sql

DO $$
BEGIN
    ASSERT (SELECT nom FROM wilaya WHERE code = '68') = 'Bou Saâda', 'wilaya 68 au décret 26-206';
    ASSERT (SELECT count(*) FROM categorie_produit WHERE code IN ('veterinaire', 'chimique_non_therapeutique') AND actif AND NOT medicament) = 2,
        'deux catégories, hors médicaments';
    ASSERT EXISTS (SELECT 1 FROM taux_tva WHERE taux = 9 AND actif), '9 % disponible';
    ASSERT NOT EXISTS (SELECT 1 FROM taux_tva_categorie WHERE categorie_code IN ('veterinaire', 'chimique_non_therapeutique')), 'aucun taux d''office';
END $$;

\echo 'Tests 249 : tous réussis (transaction annulée)'
ROLLBACK;
