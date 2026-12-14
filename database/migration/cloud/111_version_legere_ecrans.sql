-- =====================================================================
-- 111 -- Version légère, étape 1, sous-lot 1b : lectures pour les écrans de l'éditeur (« go 1b » du titulaire, 2026-12-10 ;
-- plan docs/taches/2026-12-10-version-legere-etape1).
-- Prérequis : 001 à 110.
--   * cloud_ecran_communes(jeton, wilaya) : communes d'une wilaya (id et nom), pour choisir la commune d'une officine légère ; donnée
--     publique (référentiel 047), session d'écran ouverte exigée, aucune journalisation ;
--   * cloud_ecran_officine_identite(jeton, officine) : type (équipée, légère) et n° d'agrément d'une officine, ÉDITEUR seulement ;
--   * cloud_ecran_legere_fiche (script 110) : mêmes colonnes, mais le courriel et le téléphone du compte du titulaire sont MASQUÉS,
--     comme dans la liste des comptes (scripts 037, 040, 089) : l'écran n'en a pas besoin en clair, et la règle des écrans du central
--     (test 031) est gardée.
-- Idempotent (CREATE OR REPLACE). Aucune donnée modifiée. Retour : retour/111_version_legere_ecrans_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.officine_legere') IS NULL OR to_regprocedure('public.cloud_ecran_legere_fiche(text,uuid)') IS NULL THEN
        RAISE EXCEPTION 'Script central 111 : passer d''abord les scripts 001 à 110. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- Communes d'une wilaya (référentiel public), triées par nom ; wilaya inconnue : aucune ligne
CREATE OR REPLACE FUNCTION cloud_ecran_communes(p_empreinte_jeton text, p_wilaya text)
RETURNS TABLE (commune_id integer, commune_nom text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_session_ouverte(p_empreinte_jeton);   -- session absente, échue ou incomplète : refus (28000)
    RETURN QUERY SELECT c.id, c.nom FROM ref_commune c WHERE c.wilaya_code = p_wilaya ORDER BY lower(c.nom), c.id;
END $$;

-- Type et n° d'agrément d'une officine (éditeur) ; officine inconnue : aucune ligne
CREATE OR REPLACE FUNCTION cloud_ecran_officine_identite(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (type text, agrement text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT o.type, o.agrement_numero FROM officine o WHERE o.id = p_officine;
END $$;

-- Fiche d'une officine légère (éditeur) : contact du titulaire masqué (« a***@domaine », « ***12 »)
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_legere_fiche(text,uuid)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_legere_fiche : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_legere_fiche(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (id uuid, nom text, adresse text, telephone text, wilaya_code text, wilaya text, commune_id integer, commune text, agrement text,
               etat text, etat_motif text, etat_le timestamptz, verifie_le timestamptz, verifie_par text, cree_le timestamptz, modifie_le timestamptz,
               titulaire_identifiant text, titulaire_nom text, titulaire_email text, titulaire_telephone text, titulaire_actif boolean)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT o.id, l.nom, l.adresse, l.telephone, l.wilaya_code, w.nom, l.commune_id, c.nom, o.agrement_numero, l.etat, l.etat_motif, l.etat_le,
           l.verifie_le, (SELECT e.nom FROM compte_distant e WHERE e.id = l.verifie_par), o.cree_le, l.modifie_le,
           t.identifiant, t.nom,
           CASE WHEN t.email IS NOT NULL THEN left(t.email, 1) || '***' || substr(t.email, strpos(t.email, '@')) END,
           CASE WHEN t.telephone IS NOT NULL THEN '***' || right(t.telephone, 2) END,
           t.actif
    FROM officine o JOIN officine_legere l ON l.officine_id = o.id
    JOIN ref_wilaya w ON w.code = l.wilaya_code JOIN ref_commune c ON c.id = l.commune_id
    LEFT JOIN LATERAL (SELECT cd.* FROM compte_officine x JOIN compte_distant cd ON cd.id = x.compte_id
                       WHERE x.officine_id = o.id AND x.retire_le IS NULL LIMIT 1) t ON true
    WHERE o.id = p_officine AND o.type = 'legere';
END $$
$def139$;
    END IF;
END $rejeu139$;

COMMENT ON FUNCTION cloud_ecran_communes(text, text) IS
    'Version légère (script 111) : communes d''une wilaya (référentiel public 047) pour les écrans ; session d''écran ouverte exigée.';
COMMENT ON FUNCTION cloud_ecran_officine_identite(text, uuid) IS
    'Version légère (script 111) : type et n° d''agrément d''une officine ; éditeur seulement.';
COMMENT ON FUNCTION cloud_ecran_legere_fiche(text, uuid) IS
    'Version légère (scripts 110 et 111) : fiche d''une officine légère pour l''éditeur ; contact du titulaire masqué.';

REVOKE ALL ON FUNCTION cloud_ecran_communes(text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION cloud_ecran_officine_identite(text, uuid) FROM PUBLIC;
REVOKE ALL ON FUNCTION cloud_ecran_legere_fiche(text, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_communes(text, text) TO pharma_cloud_ecrans;
GRANT EXECUTE ON FUNCTION cloud_ecran_officine_identite(text, uuid) TO pharma_cloud_ecrans;
GRANT EXECUTE ON FUNCTION cloud_ecran_legere_fiche(text, uuid) TO pharma_cloud_ecrans;
