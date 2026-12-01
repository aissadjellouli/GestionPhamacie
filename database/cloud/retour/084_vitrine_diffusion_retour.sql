-- =====================================================================
-- Retour arrière du script central 084 (Tracodex Qarib, chantier « Diffusion »)
--   Retire les trois fonctions et la table vitrine_diffusion (adresse officielle, option QR des tickets, textes). Les postes gardent leur
--   dernière valeur locale mais ne la mettent plus à jour tant que le code central qui lit ces fonctions n'est pas retiré. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';
DROP FUNCTION IF EXISTS cloud_poste_vitrine_diffusion(text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_diffusion_regler(text, text, boolean, text, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_diffusion(text);
DROP TABLE IF EXISTS vitrine_diffusion;
