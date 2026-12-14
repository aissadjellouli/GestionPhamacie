-- =====================================================================
-- Retour du script 247 : plus aucun droit de timbre calculé (déclencheur et fonctions retirés, choix du titulaire retiré).
-- Le journal chaîné journal_droit_timbre est GARDÉ (le registre chaine_integrite ne se supprime pas, comme pour le 190) : vide,
-- il ne gêne rien ; s'il a des lignes, ce sont des droits à reverser, jamais effacés. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP TRIGGER IF EXISTS trg_droit_timbre_vente ON vente;
DROP FUNCTION IF EXISTS droit_timbre_depuis_vente();
DROP FUNCTION IF EXISTS droit_timbre_facture(bigint);
DROP FUNCTION IF EXISTS droit_timbre_total(date, date);
DROP FUNCTION IF EXISTS droit_timbre_reglage();
DROP FUNCTION IF EXISTS droit_timbre_calculer(numeric, jsonb);
DROP FUNCTION IF EXISTS droit_timbre_bareme_defaut();
DROP TABLE IF EXISTS parametre_droit_timbre;
DELETE FROM sync_table WHERE nom_table = 'parametre_droit_timbre';
