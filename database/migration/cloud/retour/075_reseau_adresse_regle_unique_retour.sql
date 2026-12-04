-- =====================================================================
-- Retour arrière du script central 075 (adresse de l'officine au central : une seule règle, jamais tronquée)
--   Rend les définitions du 062 (cloud_reseau_pharmacie_adresse_change : tronque à 300 caractères) et du 063 (cloud_garde_pharmacie_change :
--   espaces retirés en début et fin seulement), puis retire les fonctions du 075. Les deux déclencheurs restent (mêmes noms).
--   Les adresses déjà mises en forme le restent (aucune donnée touchée) ; les événements « reseau_adresse_longue » restent au journal.
--   A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE des scripts ; ce dossier n'est jamais lu par les outils
--   de mise à jour ni par 00_creer_base_centrale.ps1. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

-- Définitions du 062 et du 063 (copies exactes)
CREATE OR REPLACE FUNCTION cloud_reseau_pharmacie_adresse_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP <> 'DELETE' THEN
        UPDATE reseau_officine r SET adresse = left(nullif(btrim(NEW.adresse), ''), 300) WHERE r.officine_id = NEW.officine_id AND r.adresse IS DISTINCT FROM left(nullif(btrim(NEW.adresse), ''), 300);
    END IF;
    RETURN NULL;
END $$;
CREATE OR REPLACE FUNCTION cloud_garde_pharmacie_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    UPDATE reseau_officine SET adresse = nullif(btrim(NEW.adresse), '') WHERE officine_id = NEW.officine_id AND adresse IS DISTINCT FROM nullif(btrim(NEW.adresse), '');
    RETURN NULL;
END $$;
REVOKE ALL ON FUNCTION cloud_reseau_pharmacie_adresse_change(), cloud_garde_pharmacie_change() FROM PUBLIC;
COMMENT ON COLUMN reseau_officine.adresse IS 'Adresse de l''officine (script 063), tenue par le miroir pharmacie ; lue seulement pour les pharmacies de garde.';

-- Fonctions du 075 (plus rien ne les appelle ; leur absence rend au 062 et au 063 leurs définitions s'ils sont rejoués)
DROP FUNCTION IF EXISTS cloud_reseau_adresse_declencheurs();
DROP FUNCTION IF EXISTS cloud_reseau_adresse_appliquer(uuid, text);
DROP FUNCTION IF EXISTS cloud_reseau_adresse_normalisee(text);
