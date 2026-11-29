-- =====================================================================
-- Retour arrière du script 184 (orthographe de deux wilayas alignée sur le Journal officiel)
--   Remet « Aïn Oussera » (65) et « Bou Saâda » (68), seulement si le nom est encore celui posé par le 184.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

UPDATE wilaya SET nom = 'Aïn Oussera' WHERE code = '65' AND nom = 'Aïn Ouessara';
UPDATE wilaya SET nom = 'Bou Saâda' WHERE code = '68' AND nom = 'Bou Saada';
