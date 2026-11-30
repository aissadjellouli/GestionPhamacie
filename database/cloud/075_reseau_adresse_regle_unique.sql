-- =====================================================================
-- 075 -- Adresse de l'officine au central : une seule règle (décision du titulaire du 2026-11-30)
--   Constat : deux déclencheurs sur le miroir pharmacie tenaient reseau_officine.adresse avec des règles différentes : celui du 062
--   (cloud_reseau_pharmacie_adresse_change) la tronquait à 300 caractères, celui du 063 (cloud_garde_pharmacie_change) ne la tronquait
--   pas (le second passait après le premier : valeur finale non tronquée, espaces multiples gardés).
--   Règle (la même qu'à l'officine, script local 200, revue n° 106) : espaces retirés en début et en fin, espaces et retours à la ligne
--   répétés réduits à un seul espace, vide = aucune adresse (NULL), 1 à 1 000 caractères, JAMAIS tronquée.
--   * Une adresse reçue d'une officine qui ne respecte pas la règle ne bloque jamais la synchronisation : elle est mise en forme
--     (espaces) ; au-delà de 1 000 caractères (officine antérieure au script local 200), elle est gardée entière, non tronquée, et
--     l'événement « reseau_adresse_longue » est noté au journal de sécurité de l'officine (longueur seule, jamais le texte).
--   * Aucune contrainte sur la copie centrale de pharmacie (les envois des officines anciennes ne sont jamais refusés) ni sur
--     reseau_officine.adresse.
--   * Les deux déclencheurs gardent leur nom ; leurs fonctions appellent cloud_reseau_adresse_appliquer (même règle) ; elles sont
--     écrites par cloud_reseau_adresse_declencheurs(), que les scripts 062 et 063 appellent s'ils sont rejoués (garde de rejeu).
--   * Adresses déjà copiées : remises en forme une fois (nombre affiché).
--   Retour : retour/075_reseau_adresse_regle_unique_retour.sql. Prérequis : 063. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_garde_pharmacie_change()') IS NULL OR to_regprocedure('public.cloud_reseau_pharmacie_adresse_change()') IS NULL THEN
        RAISE EXCEPTION 'Scripts 062 et 063 absents : les passer avant 075. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Règle et application (internes, jamais accordées) ----
CREATE OR REPLACE FUNCTION cloud_reseau_adresse_normalisee(p_adresse text) RETURNS text
LANGUAGE sql IMMUTABLE AS $$
    SELECT nullif(btrim(regexp_replace(p_adresse, '\s+', ' ', 'g')), '')
$$;
COMMENT ON FUNCTION cloud_reseau_adresse_normalisee(text) IS 'Script 075 : adresse mise en forme comme à l''officine (script local 200) : espaces retirés en début et en fin, espaces répétés réduits, vide = NULL ; jamais tronquée.';

-- Copie l'adresse reçue dans reseau_officine ; vrai si elle a changé. Au-delà de 1 000 caractères : gardée entière et notée au journal.
CREATE OR REPLACE FUNCTION cloud_reseau_adresse_appliquer(p_officine uuid, p_adresse text) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v text := cloud_reseau_adresse_normalisee(p_adresse);
BEGIN
    UPDATE reseau_officine r SET adresse = v WHERE r.officine_id = p_officine AND r.adresse IS DISTINCT FROM v;
    IF NOT FOUND THEN RETURN false; END IF;
    IF char_length(v) > 1000 THEN
        PERFORM cloud_journaliser(p_officine, NULL, 'reseau_adresse_longue',
            format('adresse de la pharmacie reçue avec %s caractères (règle : 1 à 1 000) : gardée entière, jamais tronquée ; à raccourcir sur le poste (Langue et pharmacie)', char_length(v)));
    END IF;
    RETURN true;
END $$;

-- Fonctions des deux déclencheurs du miroir pharmacie (noms du 062 et du 063 gardés), écrites ici une seule fois
CREATE OR REPLACE FUNCTION cloud_reseau_adresse_declencheurs() RETURNS void
LANGUAGE plpgsql SET search_path = public, pg_temp AS $f$
BEGIN
    EXECUTE $d$
CREATE OR REPLACE FUNCTION cloud_reseau_pharmacie_adresse_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    -- Script 075 : règle unique de l'adresse (espaces mis en forme, jamais tronquée)
    IF TG_OP <> 'DELETE' THEN
        PERFORM cloud_reseau_adresse_appliquer(NEW.officine_id, NEW.adresse);
    END IF;
    RETURN NULL;
END $$;
$d$;
    EXECUTE $d$
CREATE OR REPLACE FUNCTION cloud_garde_pharmacie_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    -- Script 075 : règle unique de l'adresse (espaces mis en forme, jamais tronquée)
    PERFORM cloud_reseau_adresse_appliquer(NEW.officine_id, NEW.adresse);
    RETURN NULL;
END $$;
$d$;
END $f$;

DO $ecrire$ BEGIN PERFORM cloud_reseau_adresse_declencheurs(); END $ecrire$;

REVOKE ALL ON FUNCTION cloud_reseau_adresse_normalisee(text), cloud_reseau_adresse_appliquer(uuid, text), cloud_reseau_adresse_declencheurs(),
    cloud_reseau_pharmacie_adresse_change(), cloud_garde_pharmacie_change() FROM PUBLIC;

COMMENT ON COLUMN reseau_officine.adresse IS 'Adresse de l''officine (scripts 062, 063 ; règle unique depuis le 075), tenue par le miroir pharmacie : espaces mis en forme, 1 à 1 000 caractères attendus, jamais tronquée (au-delà : gardée et notée au journal).';

-- ---- 2. Adresses déjà copiées : remises en forme (miroirs lus officine par officine : RLS forcée) ----
DO $remplissage$
DECLARE o uuid; n integer := 0; p record;
BEGIN
    FOR o IN SELECT id FROM officine LOOP
        PERFORM set_config('app.officine_id', o::text, true);
        FOR p IN SELECT x.adresse FROM pharmacie x WHERE x.officine_id = o LOOP
            IF cloud_reseau_adresse_appliquer(o, p.adresse) THEN n := n + 1; END IF;
        END LOOP;
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
    RAISE NOTICE '075 : % adresse(s) d''officine remise(s) en forme', n;
END $remplissage$;
