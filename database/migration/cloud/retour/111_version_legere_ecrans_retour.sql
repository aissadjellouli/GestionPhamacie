-- =====================================================================
-- Retour du script central 111 (version légère, lectures des écrans) : retire cloud_ecran_communes et cloud_ecran_officine_identite,
-- remet cloud_ecran_legere_fiche du script 110 (contact du titulaire en clair). Aucune donnée touchée. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_communes(text, text);
DROP FUNCTION IF EXISTS cloud_ecran_officine_identite(text, uuid);

DO $retour$
BEGIN
    IF to_regprocedure('public.cloud_ecran_legere_fiche(text,uuid)') IS NULL THEN
        RETURN;   -- script 110 retiré : rien à remettre
    END IF;
    EXECUTE $def$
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
           t.identifiant, t.nom, t.email, t.telephone, t.actif
    FROM officine o JOIN officine_legere l ON l.officine_id = o.id
    JOIN ref_wilaya w ON w.code = l.wilaya_code JOIN ref_commune c ON c.id = l.commune_id
    LEFT JOIN LATERAL (SELECT cd.* FROM compte_officine x JOIN compte_distant cd ON cd.id = x.compte_id
                       WHERE x.officine_id = o.id AND x.retire_le IS NULL LIMIT 1) t ON true
    WHERE o.id = p_officine AND o.type = 'legere';
END $$;
$def$;
    COMMENT ON FUNCTION cloud_ecran_legere_fiche(text, uuid) IS 'Version légère (script 110) : fiche d''une officine légère pour l''éditeur.';
END $retour$;
