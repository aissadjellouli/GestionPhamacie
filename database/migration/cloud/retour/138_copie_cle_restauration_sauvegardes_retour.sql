-- =====================================================================
-- Retour du script central 138 : retire la copie des clés de restauration des sauvegardes. REFUSÉ s'il reste une copie (elle peut être la
-- seule clé d'une officine qui a perdu sa clé USB). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $garde$
DECLARE v_lignes boolean := false;
BEGIN
    IF to_regclass('public.cle_restauration_officine') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM cle_restauration_officine)' INTO v_lignes;
    END IF;
    IF v_lignes THEN
        RAISE EXCEPTION 'Retour 138 refusé : des copies de clés de restauration sont gardées. Rien n''a été modifié.';
    END IF;
END $garde$;

DROP FUNCTION IF EXISTS cloud_poste_cle_restauration_lire(text);
DROP FUNCTION IF EXISTS cloud_poste_cle_restauration_deposer(text, text, bytea);
DROP FUNCTION IF EXISTS cloud_cle_restauration_officine_appelante(text);
DROP TABLE IF EXISTS cle_restauration_officine;
DROP FUNCTION IF EXISTS cloud_cle_restauration_ajout_seul();
