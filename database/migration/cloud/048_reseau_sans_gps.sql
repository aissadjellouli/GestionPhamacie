-- =====================================================================
-- 048 -- Réseau d'officines : coordonnées GPS retirées du serveur central (décision du titulaire du 2026-11-29 ; script local 181)
--   * cloud_reseau_pharmacie_change redéfinie sans latitude ni longitude (AVANT de retirer les colonnes : le déclencheur du miroir
--     pharmacie ne doit jamais lire une colonne absente).
--   * reseau_officine.latitude / longitude et miroir pharmacie.latitude / longitude supprimées (constaté le 2026-11-29 : aucune
--     coordonnée reçue). Une officine pas encore à jour qui envoie encore ces colonnes : elles sont ignorées (002 régénéré, colonnes
--     reçues = liste de cloud_table_miroir).
--   La position d'une officine sera déduite du centre de sa commune (référentiel, sans service externe).
--   Prérequis : 047. Idempotent. À passer après 047 (et après 002 régénéré).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_defaut_adhesion') IS NULL THEN
        RAISE EXCEPTION 'Script 047 absent : passer 047 avant 048. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- Résumé tenu par le miroir pharmacie (définition du 047, sans coordonnées)
CREATE OR REPLACE FUNCTION cloud_reseau_pharmacie_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        DELETE FROM reseau_officine WHERE officine_id = OLD.officine_id;
        PERFORM cloud_reseau_defaut_recalculer(OLD.officine_id);
        RETURN NULL;
    END IF;
    INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, maj_le)
    VALUES (NEW.officine_id, NEW.nom, NEW.telephone, NEW.wilaya_code, NEW.commune, NEW.commune_id, now())
    ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code,
        commune = EXCLUDED.commune, commune_id = EXCLUDED.commune_id, maj_le = now();
    PERFORM cloud_reseau_defaut_recalculer(NEW.officine_id);
    RETURN NULL;
END $$;
REVOKE ALL ON FUNCTION cloud_reseau_pharmacie_change() FROM PUBLIC;

ALTER TABLE reseau_officine DROP COLUMN IF EXISTS latitude;
ALTER TABLE reseau_officine DROP COLUMN IF EXISTS longitude;
ALTER TABLE pharmacie DROP COLUMN IF EXISTS latitude;
ALTER TABLE pharmacie DROP COLUMN IF EXISTS longitude;
