-- =====================================================================
-- 083 -- Tracodex Qarib, lot C3 : deux lectures manquantes aux écrans de l'éditeur (« go C3 » du titulaire du 2026-12-01).
--   Le script 080 donne la liste des officines (avec leur motif) mais ni la liste des EXCLUSIONS avec leur motif saisi, ni les clés
--   publiques de signature : deux fonctions de LECTURE SEULE s'ajoutent, réservées à l'éditeur (session de l'éditeur exigée par
--   cloud_ecran_editeur), exécutables par le seul rôle des écrans. Aucune table, aucune donnée modifiée. Le numéro 082 est réservé au lot C2.
--   cloud_ecran_vitrine_exclusions(jeton, etat, page, taille) : exclusions (active, levee ou toutes), la plus récente d'abord, paginées
--     (page 1 à 10 000, taille 10 à 100) ; l'officine (libellé, nom public, commune), le motif, qui et quand, la levée éventuelle.
--   cloud_ecran_vitrine_cles(jeton) : clés publiques de signature (principale, secours), actives d'abord ; la clé PRIVÉE n'est jamais en base.
--   Retour : retour/083_vitrine_ecrans_exclusions_cles_retour.sql. Prérequis : 080. Idempotent et rejouable.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.vitrine_exclusion') IS NULL OR to_regclass('public.vitrine_cle_publique') IS NULL
       OR to_regprocedure('public.cloud_ecran_editeur(text)') IS NULL THEN
        RAISE EXCEPTION 'Script 080 exigé avant 083. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- Exclusions : état « active » (non levées), « levee » ou NULL / autre valeur vide = toutes ; une valeur inconnue ne rend rien
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_exclusions(p_empreinte_jeton text, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, exclusion_id bigint, officine_id uuid, libelle text, nom text, commune text, motif text, exclue_le timestamptz, par text,
               levee_le timestamptz, levee_par text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_etat text := nullif(btrim(coalesce(p_etat, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF v_etat IS NOT NULL AND v_etat NOT IN ('active', 'levee') THEN
        RETURN;
    END IF;
    RETURN QUERY
        SELECT count(*) OVER (), x.id, x.officine_id, o.libelle, coalesce(nullif(btrim(r.nom), ''), o.libelle), c.nom, x.motif, x.exclue_le,
               coalesce(a.nom, 'script d''installation'), x.levee_le, l.nom
        FROM vitrine_exclusion x
        JOIN officine o ON o.id = x.officine_id
        LEFT JOIN reseau_officine r ON r.officine_id = x.officine_id
        LEFT JOIN ref_commune c ON c.id = r.commune_id AND c.wilaya_code = r.wilaya_code
        LEFT JOIN compte_distant a ON a.id = x.exclue_par
        LEFT JOIN compte_distant l ON l.id = x.levee_par
        WHERE v_etat IS NULL OR (v_etat = 'active' AND x.levee_le IS NULL) OR (v_etat = 'levee' AND x.levee_le IS NOT NULL)
        ORDER BY x.exclue_le DESC, x.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Clés publiques de signature (lecture seule)
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_cles(p_empreinte_jeton text)
RETURNS TABLE (cle_id text, alg text, role text, cle_publique text, ajoutee_le timestamptz, retiree_le timestamptz)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT k.cle_id, k.alg, k.role, k.cle_publique, k.ajoutee_le, k.retiree_le
        FROM vitrine_cle_publique k ORDER BY (k.retiree_le IS NOT NULL), k.role, k.ajoutee_le DESC;
END $$;

REVOKE ALL ON FUNCTION cloud_ecran_vitrine_exclusions(text, text, int, int), cloud_ecran_vitrine_cles(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_vitrine_exclusions(text, text, int, int), cloud_ecran_vitrine_cles(text) TO pharma_cloud_ecrans;

COMMENT ON FUNCTION cloud_ecran_vitrine_exclusions(text, text, int, int) IS 'Tracodex Qarib (script 083) : exclusions de l''éditeur avec leur motif (actives, levées ou toutes), paginées ; lecture seule, éditeur seulement.';
COMMENT ON FUNCTION cloud_ecran_vitrine_cles(text) IS 'Tracodex Qarib (script 083) : clés publiques de signature en lecture seule (la clé privée n''est jamais en base) ; éditeur seulement.';
