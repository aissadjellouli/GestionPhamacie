-- =====================================================================
-- Retour arrière du script central 065 (statut « autre_action » des codes de second facteur)
--   Ramène la base à l'état qu'elle avait AVANT le script 065. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord) ; ce dossier n'est jamais lu par les outils de mise à jour ni par 00_creer_base_centrale.ps1.
--   Rejouable sans erreur. Données perdues : seulement l'action notée sur les codes en cours (valables 5 minutes) ; aucun code ni
--   empreinte n'est touché. La définition d'avant de cloud_ecran_controler_code (script 030) est reposée ici ; la colonne action_code (marqueur de la garde de rejeu du 030)
--   est supprimée plus bas : le 030 rejoué reposerait la même définition.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_code_avec_action(text, text, text, text, text);

CREATE OR REPLACE FUNCTION cloud_ecran_controler_code(p_session bigint, p_objet text, p_empreinte_code text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE k code_second_facteur;
BEGIN
    SELECT * INTO k FROM code_second_facteur x
    WHERE x.session_id = p_session AND x.objet = p_objet AND x.utilise_le IS NULL AND x.annule_le IS NULL
    ORDER BY x.id DESC LIMIT 1 FOR UPDATE;
    IF NOT FOUND THEN RETURN 'aucun'; END IF;
    IF k.expire_le <= now() THEN RETURN 'expire'; END IF;
    IF k.essais >= 5 THEN RETURN 'epuise'; END IF;
    IF p_empreinte_code IS NULL OR k.empreinte_code <> p_empreinte_code THEN
        UPDATE code_second_facteur SET essais = essais + 1 WHERE id = k.id;
        PERFORM cloud_ecran_journaliser(k.compte_id, p_session, NULL, 'code_faux', 'refus', p_objet);
        RETURN CASE WHEN k.essais + 1 >= 5 THEN 'epuise' ELSE 'faux' END;
    END IF;
    UPDATE code_second_facteur SET utilise_le = now() WHERE id = k.id;
    RETURN 'ok';
END $$;

ALTER TABLE code_second_facteur DROP CONSTRAINT IF EXISTS ck_code_second_facteur_action;
ALTER TABLE code_second_facteur DROP COLUMN IF EXISTS action_code;
