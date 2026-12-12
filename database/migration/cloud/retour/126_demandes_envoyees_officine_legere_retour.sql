-- =====================================================================
-- Retour du script 126 (lot 6 H2-5) : retire les fonctions d'envoi de demandes par une officine légère. Aucune donnée retirée : les demandes
-- déjà envoyées restent dans demande_officine et suivent le circuit du script 109 (le poste y répond et remet). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_demande_recue(text, uuid, uuid);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_demande_annuler(text, uuid, uuid, text);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_demandes_envoyees(text, uuid, text, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_demande_envoyer(text, uuid, uuid, boolean, jsonb);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_produits_choisis(text, uuid, bigint[]);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_produits(text, uuid, text, integer, integer);
