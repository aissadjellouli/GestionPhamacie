-- =====================================================================
-- Retour du 217 -- Tracodex Qarib : journal des événements statistiques. Supprime la table patient_qarib_evenement (les événements accumulés sont
-- PERDUS : à ne lancer qu'avec l'accord du titulaire, après sauvegarde), le sel des empreintes, les fonctions et les lignes de sync_table.
-- Aucune table source (patient_ordonnance_locale, patient_refus_reception_locale, patient_stock_reserve, patient_retrait_local, journal_audit) n'est
-- touchée. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP TABLE IF EXISTS patient_qarib_evenement;
DROP TABLE IF EXISTS patient_qarib_sel;
DROP FUNCTION IF EXISTS patient_qarib_evenement_purger(integer);
DROP FUNCTION IF EXISTS patient_qarib_evenement_noter(text, text, text, text, text, bigint, bigint, numeric, timestamptz);
DROP FUNCTION IF EXISTS patient_qarib_evenement_ajout_seul();
DROP FUNCTION IF EXISTS patient_qarib_empreinte(text);
DROP FUNCTION IF EXISTS patient_qarib_sel_assurer();
DROP FUNCTION IF EXISTS patient_qarib_sel_immuable();
DELETE FROM sync_table WHERE nom_table IN ('patient_qarib_evenement', 'patient_qarib_sel');
