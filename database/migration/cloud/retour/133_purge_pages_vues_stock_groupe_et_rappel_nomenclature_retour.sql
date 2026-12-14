-- =====================================================================
-- Retour du 133 -- purge des pages vues du stock du groupe et rappel de la nomenclature. Remet l'ajout seul sans purge sur
-- reseau_groupe_stock_vue (déclencheur du script 130), retire les fonctions de purge et de rappel, et la table du rappel (une ligne : mois et
-- dates du dernier courriel ; aucune autre donnée). Les pages vues déjà purgées ne reviennent pas. A lancer SEUL, par le propriétaire de la
-- base (psql), dans l'ordre INVERSE des scripts. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF to_regclass('public.reseau_groupe_stock_vue') IS NOT NULL AND to_regprocedure('public.cloud_reseau_journal_ajout_seul()') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS trg_reseau_groupe_stock_vue_ajout_seul ON reseau_groupe_stock_vue;
        CREATE TRIGGER trg_reseau_groupe_stock_vue_ajout_seul BEFORE UPDATE OR DELETE ON reseau_groupe_stock_vue
            FOR EACH ROW EXECUTE FUNCTION cloud_reseau_journal_ajout_seul();
    END IF;
END $retour$;
DROP FUNCTION IF EXISTS cloud_reseau_groupe_stock_vue_purger();
DROP FUNCTION IF EXISTS cloud_reseau_groupe_stock_vue_garde();
DROP FUNCTION IF EXISTS cloud_ecran_nomenclature_rappel(text);
DROP FUNCTION IF EXISTS cloud_nomenclature_rappel_noter(boolean);
DROP FUNCTION IF EXISTS cloud_nomenclature_rappel_noter_a(boolean, timestamptz);
DROP FUNCTION IF EXISTS cloud_nomenclature_rappel_a_envoyer();
DROP FUNCTION IF EXISTS cloud_nomenclature_rappel_a_envoyer_a(timestamptz);
DROP FUNCTION IF EXISTS cloud_nomenclature_mois(timestamptz);
DROP TABLE IF EXISTS nomenclature_rappel;
