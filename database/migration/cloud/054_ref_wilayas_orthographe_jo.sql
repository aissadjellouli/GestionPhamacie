-- =====================================================================
-- 054 -- Référentiel de référence du central : orthographe de deux wilayas alignée sur le Journal officiel (décision du titulaire
--   du 2026-11-29 ; même correction que le script local 184) : 65 « Aïn Oussera » → « Aïn Ouessara », 68 « Bou Saâda » →
--   « Bou Saada » (loi n° 26-06, JO n° 25 du 5 avril 2026, art. 52 bis 16 et 52 bis 19). Seul l'ancien nom est remplacé.
--   Une officine qui n'a pas encore le script local 184 voit l'écart dans ses référentiels (RS3d, script 051).
--   Prérequis : 047. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.ref_wilaya') IS NULL THEN
        RAISE EXCEPTION 'Script 047 absent : passer 047 avant 054. Rien n''a été modifié.';
    END IF;
END $prerequis$;

UPDATE ref_wilaya SET nom = 'Aïn Ouessara' WHERE code = '65' AND nom = 'Aïn Oussera';
-- Wilaya 68 : plus changée ici (décision du titulaire du 2026-12-13) : le décret présidentiel 26-206 écrit « Bou Saâda » ; le
-- script central 135 remet ce nom. Rejouer ce script après le 135 ne le ramène donc plus à « Bou Saada ».
