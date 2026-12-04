-- =====================================================================
-- Retour arrière du script 209 (Tracodex Qarib, diffusion : dernière diffusion reçue du serveur central)
--   Retire la table vitrine_diffusion_locale et son classement sync_table.
--   PERDUE : la dernière valeur gardée (adresse officielle, option QR des tickets, textes) ; elle se reprend au central à la prochaine lecture
--   de l'état. A lancer avec une version de l'API d'avant 209 (sinon l'impression du ticket et de l'affiche ne trouve plus la table).
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================
SET client_encoding = 'UTF8';

DELETE FROM sync_table WHERE nom_table = 'vitrine_diffusion_locale';
DROP TABLE IF EXISTS vitrine_diffusion_locale;
