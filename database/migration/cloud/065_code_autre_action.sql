-- =====================================================================
-- 065 -- Codes de second facteur : statut « autre_action » (décision du titulaire du 2026-11-29)
--   Avant : l'empreinte HMAC d'un code porte l'action (calculée par l'application, clé en mémoire) ; la base ne pouvait donc pas
--   distinguer « code faux » de « code demandé pour une autre action » : les deux répondaient « faux ».
--   Maintenant :
--   * code_second_facteur.action_code : l'ACTION pour laquelle le code a été demandé, en clair (liste fermée tenue par l'application,
--     ActionsCode ; la base n'accepte que sa forme : minuscules, chiffres, tiret bas). Jamais le code ni son empreinte. NULL pour la
--     connexion et pour les codes antérieurs au script.
--   * cloud_ecran_code_avec_action(jeton, objet, empreinte, canal, action) : comme cloud_ecran_facteur_demander_code (037)
--     (mêmes statuts, mêmes limites) ; dans la même transaction elle note l'action du code créé.
--   * cloud_ecran_controler_code (030) : accepte une empreinte « étiquetée » « <64 hexadécimaux>:<action> » (la forme sans étiquette
--     reste valable : comportement d'avant). Si l'action étiquetée diffère de celle notée à la demande du code : statut
--     « autre_action », le code reste REFUSÉ et l'essai est COMPTÉ dans la limite de 5 (au 5e : « epuise », comme un code faux).
--     Sinon : contrôle de l'empreinte comme avant (« faux » si elle diffère). L'étiquette n'ouvre rien : une étiquette mensongère
--     donne une empreinte différente de celle notée, donc « faux ». Les quelque cinquante fonctions qui appellent ce contrôle ne changent pas.
--   Choix (plutôt qu'une seconde empreinte) : une seconde empreinte obligerait l'application à calculer et envoyer l'empreinte du code
--   pour CHAQUE autre action, et révélerait à la base qu'un code est « bon pour une autre action » ; l'étiquette en clair ne révèle que
--   ce que l'utilisateur a lui-même demandé, et n'ajoute aucun secret en base.
--   Prérequis : scripts 030 et 037 (comptes distants, envoi des codes). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.code_second_facteur') IS NULL OR to_regprocedure('public.cloud_ecran_facteur_demander_code(text,text,text,text)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 030 et 037 absents : les passer avant 065. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Action de la demande de code, en clair ----
ALTER TABLE code_second_facteur ADD COLUMN IF NOT EXISTS action_code text;
DO $contrainte$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public.code_second_facteur'::regclass AND conname = 'ck_code_second_facteur_action') THEN
        ALTER TABLE code_second_facteur ADD CONSTRAINT ck_code_second_facteur_action
            CHECK (action_code IS NULL OR (objet = 'action' AND action_code ~ '^[a-z][a-z0-9_]{0,31}$'));
    END IF;
END $contrainte$;
COMMENT ON COLUMN code_second_facteur.action_code IS 'Script 065 : action pour laquelle le code a été demandé (liste fermée tenue par l''application), en clair ; jamais le code ni son empreinte.';

-- ---- 2. Contrôle d'un code : statut autre_action ----
-- Statuts : ok, faux, autre_action, expire, epuise, aucun. Un essai faux ou d'une autre action est compté (5 au plus).
CREATE OR REPLACE FUNCTION cloud_ecran_controler_code(p_session bigint, p_objet text, p_empreinte_code text) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE k code_second_facteur; v_empreinte text := p_empreinte_code; v_action text; v_pos int;
BEGIN
    SELECT * INTO k FROM code_second_facteur x
    WHERE x.session_id = p_session AND x.objet = p_objet AND x.utilise_le IS NULL AND x.annule_le IS NULL
    ORDER BY x.id DESC LIMIT 1 FOR UPDATE;
    IF NOT FOUND THEN RETURN 'aucun'; END IF;
    IF k.expire_le <= now() THEN RETURN 'expire'; END IF;
    IF k.essais >= 5 THEN RETURN 'epuise'; END IF;
    -- Empreinte étiquetée « <empreinte>:<action> » (action en cours de confirmation, donnée par l'application)
    v_pos := position(':' IN coalesce(p_empreinte_code, ''));
    IF v_pos > 0 THEN
        v_empreinte := left(p_empreinte_code, v_pos - 1);
        v_action := substr(p_empreinte_code, v_pos + 1);
    END IF;
    IF v_action ~ '^[a-z][a-z0-9_]{0,31}$' AND k.action_code IS NOT NULL AND k.action_code <> v_action THEN
        -- Code demandé pour une autre action : refusé, essai compté
        UPDATE code_second_facteur SET essais = essais + 1 WHERE id = k.id;
        PERFORM cloud_ecran_journaliser(k.compte_id, p_session, NULL, 'code_faux', 'refus', p_objet || ':autre_action');
        RETURN CASE WHEN k.essais + 1 >= 5 THEN 'epuise' ELSE 'autre_action' END;
    END IF;
    IF v_empreinte IS NULL OR k.empreinte_code <> v_empreinte THEN
        UPDATE code_second_facteur SET essais = essais + 1 WHERE id = k.id;
        PERFORM cloud_ecran_journaliser(k.compte_id, p_session, NULL, 'code_faux', 'refus', p_objet);
        RETURN CASE WHEN k.essais + 1 >= 5 THEN 'epuise' ELSE 'faux' END;
    END IF;
    UPDATE code_second_facteur SET utilise_le = now() WHERE id = k.id;
    RETURN 'ok';
END $$;

-- ---- 3. Nouveau code avec son action ----
-- Mêmes règles et mêmes statuts que cloud_ecran_facteur_demander_code (037) ; l'action est notée sur le code créé, dans la même
-- transaction. Connexion : action NULL ; objet « action » : action obligatoire (forme contrôlée, liste fermée tenue par l'application).
CREATE OR REPLACE FUNCTION cloud_ecran_code_avec_action(p_empreinte_jeton text, p_objet text, p_empreinte_code text, p_canal text, p_action text)
RETURNS TABLE (statut text, identifiant text, email text, telephone text, expire_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE r record; v record;
BEGIN
    IF p_objet IS NULL OR (p_objet = 'connexion' AND p_action IS NOT NULL)
       OR (p_objet = 'action' AND (p_action IS NULL OR p_action !~ '^[a-z][a-z0-9_]{0,31}$')) THEN
        RAISE EXCEPTION 'action du code invalide' USING ERRCODE = '22023';
    END IF;
    SELECT * INTO r FROM cloud_ecran_facteur_demander_code(p_empreinte_jeton, p_objet, p_empreinte_code, p_canal);
    IF r.statut = 'envoye' AND p_action IS NOT NULL THEN
        SELECT * INTO v FROM cloud_ecran_session_valable(p_empreinte_jeton);
        UPDATE code_second_facteur k SET action_code = p_action
        WHERE k.id = (SELECT max(x.id) FROM code_second_facteur x
                      WHERE x.session_id = v.session_id AND x.objet = p_objet AND x.utilise_le IS NULL AND x.annule_le IS NULL);
    END IF;
    RETURN QUERY SELECT r.statut, r.identifiant, r.email, r.telephone, r.expire_le;
END $$;

REVOKE ALL ON FUNCTION cloud_ecran_code_avec_action(text, text, text, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_code_avec_action(text, text, text, text, text) TO pharma_cloud_ecrans;
COMMENT ON FUNCTION cloud_ecran_code_avec_action(text, text, text, text, text) IS 'Script 065 : nouveau code de second facteur avec l''action pour laquelle il est demandé (statut autre_action au contrôle).';
