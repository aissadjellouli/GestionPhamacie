-- =====================================================================
-- Tests du script 205 (codes CNAS fabriqués en Algérie absents des factures étudiées « à valider ») et de son retour arrière, en
-- transaction ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 203 et 204 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/tests/205_cnas_algerie_absents_factures_a_valider_tests.sql
-- =====================================================================
BEGIN;

-- Départ connu : état des scripts 203 et 204 seuls pour ces codes (les choix déjà faits par un titulaire sont gardés)
\ir ../migration/retour/205_cnas_algerie_absents_factures_a_valider_retour.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM nomenclature_cnas WHERE a_valider AND valide_le IS NULL) = 142, 'départ : 142 à valider (204)';
END $$;

-- Un code validé par le titulaire avant 205 n'est jamais remis « à valider »
UPDATE nomenclature_cnas SET valide_par = (SELECT min(id) FROM utilisateur), valide_le = now() WHERE code = '00016';

-- Aller, retour, aller, rejeu
\ir ../migration/205_cnas_algerie_absents_factures_a_valider.sql
\ir ../migration/retour/205_cnas_algerie_absents_factures_a_valider_retour.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM nomenclature_cnas WHERE a_valider AND valide_le IS NULL) = 142, 'retour : de nouveau 142';
END $$;
\ir ../migration/205_cnas_algerie_absents_factures_a_valider.sql
\ir ../migration/205_cnas_algerie_absents_factures_a_valider.sql

DO $$ BEGIN
    ASSERT (SELECT count(*) FROM nomenclature_cnas WHERE a_valider) = 142 + 2434 - 1, '2 434 codes marqués, sauf celui déjà validé';
    ASSERT NOT (SELECT a_valider FROM nomenclature_cnas WHERE code = '00016'), 'code validé par le titulaire : intact';
    ASSERT NOT EXISTS (SELECT 1 FROM nomenclature_cnas WHERE a_valider AND statut_deduit IS NULL
                       AND niveau_correspondance NOT IN ('dci_marque_dosage_cond', 'dci_marque_dosage')), 'correspondances incertaines non marquées';
    ASSERT (SELECT count(*) FROM nomenclature_cnas WHERE majorable_20) = 999, 'aucun indicateur de majoration changé';
END $$;

ROLLBACK;
\echo '205 : tous réussis'
