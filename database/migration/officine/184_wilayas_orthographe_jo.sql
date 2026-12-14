-- =====================================================================
-- 184 -- Orthographe de deux wilayas alignée sur le Journal officiel (décision du titulaire du 2026-11-29)
--   Loi n° 26-06 du 4 avril 2026 (JO n° 25 du 5 avril 2026, art. 52 bis 16 et 52 bis 19) : la première commune de la wilaya,
--   qui lui donne son nom, s'écrit « Aïn Ouessara » et « Bou Saada » (la commune du référentiel, script 180, a déjà cette
--   orthographe). Wilaya 65 « Aïn Oussera » → « Aïn Ouessara » ; wilaya 68 « Bou Saâda » → « Bou Saada ».
--   Seul l'ancien nom est remplacé (un nom déjà corrigé ou changé autrement n'est jamais touché). Le référentiel de référence du
--   central est corrigé par le script central 054 ; une officine qui n'a pas encore ce script voit l'écart proposé (RS3d).
--   Retour arrière : database/migration/officine/retour/184_wilayas_orthographe_jo_retour.sql.
-- Idempotent. A exécuter après 183_referentiels_empreintes.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

UPDATE wilaya SET nom = 'Aïn Ouessara' WHERE code = '65' AND nom = 'Aïn Oussera';
-- Wilaya 68 : plus changée ici (décision du titulaire du 2026-12-13) : le décret présidentiel 26-206 écrit « Bou Saâda » ; le
-- script 249 remet ce nom. Rejouer ce script après le 249 ne le ramène donc plus à « Bou Saada ».
