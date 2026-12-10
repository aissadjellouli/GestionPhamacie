-- =====================================================================
-- Retour arrière du script 115 (passage en douceur vers le logiciel complet).
-- PERTE DE DONNÉES : les demandes de démonstration des titulaires et le texte d'offre de l'éditeur sont supprimés (le journal de sécurité les
-- garde). Refusé s'il existe une demande ou un texte d'offre, sauf « SET tracodex.retour_115_force = 'oui' ».
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE v_donnees boolean := false;
BEGIN
    IF coalesce(current_setting('tracodex.retour_115_force', true), '') = 'oui' THEN RETURN; END IF;
    -- Requêtes dynamiques : les tables peuvent déjà manquer (retour rejoué)
    IF to_regclass('public.legere_passage_demande') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM legere_passage_demande)' INTO v_donnees;
    END IF;
    IF NOT v_donnees AND to_regclass('public.legere_passage_reglage') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM legere_passage_reglage WHERE texte_offre IS NOT NULL)' INTO v_donnees;
    END IF;
    IF v_donnees THEN
        RAISE EXCEPTION 'Des demandes de démonstration ou un texte d''offre existent : ils seraient perdus. Rien n''a été modifié (forcer : SET tracodex.retour_115_force = ''oui'').';
    END IF;
END $retour$;

DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_passage(text, uuid);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_passage_demander(text, text, uuid, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_passage_liste(text, text, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_legere_passage_traiter(text, text, uuid, text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_passage_reglage(text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_passage_offre(text, text, text, text);
DROP TABLE IF EXISTS legere_passage_demande;
DROP TABLE IF EXISTS legere_passage_reglage;
