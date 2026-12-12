-- =====================================================================
-- Retour arrière du script 122 (lot 6 H2-2 : réception et réponse des demandes par une officine légère sur le portail).
-- PERTE DE DONNÉES : le suivi des courriels d'arrivée et de rappel est supprimé (un courriel déjà envoyé pourrait repartir si le script
-- est repassé). Les réponses déjà données restent dans demande_officine. Aucune fonction d'un autre script n'est touchée. Rejouable.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_demandes(text, uuid, text, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_demande_repondre(text, uuid, uuid, boolean, text, text, jsonb);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_demandes_compteur(text, uuid);
DROP FUNCTION IF EXISTS cloud_legere_avis_a_envoyer(integer);
DROP FUNCTION IF EXISTS cloud_legere_avis_noter(uuid, text, boolean);
DROP FUNCTION IF EXISTS cloud_legere_raison_refus(text, text);
DROP FUNCTION IF EXISTS cloud_legere_raisons_refus();
DROP TABLE IF EXISTS demande_legere_avis;
