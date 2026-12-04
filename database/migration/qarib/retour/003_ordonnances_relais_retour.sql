-- =====================================================================
-- Retour arrière du script 003 (base qarib_patient). DESTRUCTIF : efface les ordonnances (enveloppes chiffrées comprises), les vues de
-- dossier, la file du relais, l'annuaire des officines et les recours. Les comptes, sessions et consentements (script 001) restent.
-- À ne passer que sur une base d'essai ou après décision explicite du titulaire et sauvegarde. À passer AVANT le retour du 001.
-- Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DROP TABLE IF EXISTS recours, relais_evenement, relais_numero, relais_sortant, dossier_vue, ordonnance_morceau, ordonnance_choix, ordonnance, officine_adherente;
