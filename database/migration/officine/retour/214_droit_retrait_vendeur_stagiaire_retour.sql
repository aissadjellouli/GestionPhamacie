-- =====================================================================
-- Retour arrière du script 214 (droit « patients.retirer » donné par défaut au vendeur et au stagiaire)
--   Retire patients.retirer au vendeur et au stagiaire, remet le libellé du script 212. Titulaire et pharmacien assistant le gardent.
--   PERDU : le droit donné à la main au vendeur ou au stagiaire avant ou après le 214 (il ne se distingue pas du droit donné par le script) ;
--   à redonner dans Administration › Utilisateurs et droits si besoin. Sans effet si le script n'a pas été passé (libellé du 212 en place).
--   L'API actuelle lit le droit comme avant : le retour peut se faire avec la même version de l'API.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE
    ancien CONSTANT text := 'Retirer une réservation Tracodex Qarib à la caisse par son code';
    nouveau CONSTANT text := 'Retirer une réservation Tracodex Qarib à la caisse par son code (vendeur et stagiaire par défaut)';
BEGIN
    IF EXISTS (SELECT 1 FROM permission WHERE code = 'patients.retirer' AND libelle = nouveau) THEN
        DELETE FROM role_permission
        WHERE permission_code = 'patients.retirer' AND role_id IN (SELECT id FROM role WHERE code IN ('vendeur', 'stagiaire'));
        UPDATE permission SET libelle = ancien WHERE code = 'patients.retirer' AND libelle = nouveau;
    END IF;
END $retour$;
