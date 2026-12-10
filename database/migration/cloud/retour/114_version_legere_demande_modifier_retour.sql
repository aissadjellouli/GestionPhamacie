-- =====================================================================
-- Retour arrière du script 114 (correction d'une première demande par l'éditeur).
-- PERTE DE DONNÉES : les saisies d'origine gardées (demande_premiere.origine) et la trace de la dernière correction (modifie_le, modifie_par)
-- sont supprimées ; les valeurs corrigées restent dans la demande. Refusé si une demande a été corrigée, sauf « SET tracodex.retour_114_force = 'oui' ».
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF to_regclass('public.demande_premiere') IS NOT NULL
       AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'demande_premiere' AND column_name = 'origine')
       AND coalesce(current_setting('tracodex.retour_114_force', true), '') <> 'oui' THEN
        IF EXISTS (SELECT 1 FROM demande_premiere WHERE origine IS NOT NULL) THEN
            RAISE EXCEPTION 'Des demandes ont été corrigées : leur saisie d''origine serait perdue. Rien n''a été modifié (forcer : SET tracodex.retour_114_force = ''oui'').';
        END IF;
    END IF;
END $retour$;

DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_modifier(text, text, uuid, text, text, text, text, text, integer, text, text, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_origine(text, uuid);
ALTER TABLE IF EXISTS demande_premiere DROP COLUMN IF EXISTS origine;
ALTER TABLE IF EXISTS demande_premiere DROP COLUMN IF EXISTS modifie_le;
ALTER TABLE IF EXISTS demande_premiere DROP COLUMN IF EXISTS modifie_par;
