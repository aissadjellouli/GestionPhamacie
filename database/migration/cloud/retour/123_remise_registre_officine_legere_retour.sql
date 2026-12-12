-- =====================================================================
-- Retour arrière du script 123 (lot 6 H2-3 : remise par une officine légère et registre de ses échanges au central).
-- PERTE DE DONNÉES : le registre des échanges des officines légères (lignes, valeurs, contestations, suivi des courriels de remise) est
-- supprimé. Les remises déjà faites restent dans demande_officine (le poste de l'équipée les a déjà reçues). Aucune fonction d'un autre
-- script n'est touchée. Rejouable.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_demande_remettre(text, text, uuid, uuid, jsonb, jsonb);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_echanges(text, uuid, uuid, text, date, date, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_echange(text, uuid, uuid);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_balance(text, uuid, date, date, integer, integer);
DROP FUNCTION IF EXISTS cloud_legere_echanges_avis_a_envoyer(integer);
DROP FUNCTION IF EXISTS cloud_legere_echanges_avis_noter(uuid, boolean);
DROP FUNCTION IF EXISTS cloud_legere_prix_remise(jsonb, jsonb);
DROP TABLE IF EXISTS echange_legere;
