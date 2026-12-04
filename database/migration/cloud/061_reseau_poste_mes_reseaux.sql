-- =====================================================================
-- 061 -- Réseaux d'officines : « Mes réseaux » sur le poste (décision du titulaire du 2026-11-29, proposition de design n° 9).
--   cloud_poste_reseau_mes_reseaux(certificat) : lecture seule, pour l'écran Administration › Réseau d'officines du poste. Officine déduite du
--   certificat (cloud_reseau_exiger_certificat), jamais un paramètre. Rend, en une seule liste :
--     * genre « resume » (une ligne) : version courante de la charte et dernière version signée par l'officine, état du groupe du titulaire
--       (confirmé ou non, autres officines du titulaire, combien ont confirmé), totaux des demandes d'entrée et des votes en attente ;
--     * genre « defaut » : réseaux par défaut rejoints (national, région, wilaya, daïra, commune), avec leur libellé ;
--     * genre « entraide » : réseaux d'entraide dont l'officine est membre : intitulé, public ou privé, nombre de membres actifs, demandes
--       d'entrée à traiter, votes à rendre (50 au plus).
--   Aucune donnée sur les autres officines au-delà des intitulés et des comptes : jamais de nom de membre, privé ou public.
--   « En attente » = demandes d'entrée ouvertes auxquelles l'officine n'a pas répondu ; votes ouverts où elle peut voter et n'a pas voté.
--   Rôle pharma_cloud_api : cette fonction seulement. Aucune table nouvelle, aucune fonction existante redéfinie (pas de garde de rejeu).
--   Prérequis : 060. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_groupe_confirmation') IS NULL THEN
        RAISE EXCEPTION 'Script 060 absent : le passer avant 061. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE OR REPLACE FUNCTION cloud_poste_reseau_mes_reseaux(p_certificat text)
RETURNS TABLE (genre text, niveau text, libelle text, visibilite text, membres integer, demandes integer, votes integer,
               charte_version integer, charte_signee_version integer, groupe_confirme boolean, autres_officines integer, autres_confirmees integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
    WITH entraide AS (
        SELECT e.id, e.intitule, e.visibilite AS visib,
               cloud_entraide_membres_actifs(e.id) AS nb,
               (SELECT count(*)::int FROM reseau_entraide_demande d
                 WHERE d.reseau_id = e.id AND d.statut = 'ouverte' AND d.expire_le > now() AND d.officine_id <> v_off
                   AND NOT EXISTS (SELECT 1 FROM reseau_entraide_reponse p WHERE p.demande_id = d.id AND p.officine_id = v_off)) AS dem,
               (SELECT count(*)::int FROM reseau_vote t
                 WHERE t.entraide_id = e.id AND t.statut = 'ouvert' AND t.echeance > now() AND t.vise_officine IS DISTINCT FROM v_off
                   AND NOT EXISTS (SELECT 1 FROM reseau_vote_votant w WHERE w.vote_id = t.id AND w.officine_id = v_off)) AS vot
        FROM reseau_entraide_membre m
        JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
        WHERE m.officine_id = v_off
        ORDER BY lower(e.intitule), e.id
        LIMIT 50
    )
    SELECT 'resume'::text, NULL::text, NULL::text, NULL::text, NULL::int,
           coalesce((SELECT sum(x.dem)::int FROM entraide x), 0), coalesce((SELECT sum(x.vot)::int FROM entraide x), 0),
           (SELECT max(c.version) FROM reseau_charte c),
           (SELECT max(s.version) FROM reseau_signature s WHERE s.officine_id = v_off),
           EXISTS (SELECT 1 FROM reseau_groupe_confirmation k WHERE k.officine_id = v_off),
           (SELECT count(DISTINCT b.officine_id)::int FROM compte_officine a
              JOIN compte_distant c ON c.id = a.compte_id AND c.role = 'titulaire' AND c.actif
              JOIN compte_officine b ON b.compte_id = a.compte_id AND b.retire_le IS NULL AND b.officine_id <> v_off
              JOIN officine o ON o.id = b.officine_id AND o.resiliee_le IS NULL
              WHERE a.officine_id = v_off AND a.retire_le IS NULL),
           (SELECT count(DISTINCT b.officine_id)::int FROM compte_officine a
              JOIN compte_distant c ON c.id = a.compte_id AND c.role = 'titulaire' AND c.actif
              JOIN compte_officine b ON b.compte_id = a.compte_id AND b.retire_le IS NULL AND b.officine_id <> v_off
              JOIN officine o ON o.id = b.officine_id AND o.resiliee_le IS NULL
              JOIN reseau_groupe_confirmation k ON k.officine_id = b.officine_id
              WHERE a.officine_id = v_off AND a.retire_le IS NULL)
    UNION ALL
    SELECT 'defaut', p.niveau, p.libelle, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL
    FROM cloud_reseau_defaut_proposes(v_off) p
    JOIN reseau_defaut_adhesion a ON a.officine_id = v_off AND a.niveau = p.niveau AND a.code = p.code
    UNION ALL
    SELECT 'entraide', NULL, x.intitule, x.visib, x.nb, x.dem, x.vot, NULL, NULL, NULL, NULL, NULL
    FROM entraide x;
END $$;

REVOKE ALL ON FUNCTION cloud_poste_reseau_mes_reseaux(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_reseau_mes_reseaux(text) TO pharma_cloud_api;
COMMENT ON FUNCTION cloud_poste_reseau_mes_reseaux(text) IS 'Réseaux de l''officine du certificat, pour le poste (script 061) : lecture seule, intitulés et comptes seulement, aucun nom de membre.';
