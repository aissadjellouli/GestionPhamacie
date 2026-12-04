-- =====================================================================
-- 056 -- Résumé des réseaux d'officines pour le titulaire (menu « Réseaux » des écrans du central, demande du titulaire du
--   2026-11-29 : « où sont les réseaux ? »). Lecture seule.
--   * cloud_ecran_titulaire_reseaux_resume(jeton) : une ligne par officine rattachée au compte (rattachement non retiré, 50 au plus,
--     par nom) : accès aux réseaux (droit « reseaux » du script 055 sur l'officine ; « ordres » seul n'ouvre pas les réseaux),
--     version de
--     la charte courante et date de signature pour l'officine, réseaux par défaut rejoints, réseaux d'entraide, demandes d'entrée à
--     traiter, votes ouverts, signalements des 30 derniers jours. Sans accès : seule la ligne (nom, accès faux), aucun compte.
--   Aucune donnée de stock. Rôle pharma_cloud_ecrans : cette fonction seulement.
--   Prérequis : 053 et 055. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_vote') IS NULL THEN
        RAISE EXCEPTION 'Script 053 absent : passer 053 avant 056. Rien n''a été modifié.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname LIKE '%compte_officine%droits%' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%') THEN
        RAISE EXCEPTION 'Script 055 absent (droit « reseaux ») : passer 055 avant 056. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- Garde de rejeu (script 078) : fonction redéfinie par le 078 (signature montrée et sa version) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_reseaux_resume' AND prosrc LIKE '%Script 078%') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_reseaux_resume : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseaux_resume(p_empreinte_jeton text)
RETURNS TABLE (id uuid, libelle text, acces boolean, charte_version integer, charte_signee_le timestamptz, defaut_rejoints integer,
               entraide integer, demandes_a_traiter integer, votes_ouverts integer, signalements_30j integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_version integer; n integer := 0; o record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_titulaire(p_empreinte_jeton);
    SELECT max(c.version) INTO v_version FROM reseau_charte c;
    FOR o IN SELECT x.officine_id AS o_id, coalesce(r.nom, f.libelle) AS o_nom,
                    ('reseaux' = ANY (x.droits)) AS o_acces
             FROM compte_officine x
             JOIN officine f ON f.id = x.officine_id
             LEFT JOIN reseau_officine r ON r.officine_id = x.officine_id
             WHERE x.compte_id = v.compte_id AND x.retire_le IS NULL
             ORDER BY lower(coalesce(r.nom, f.libelle)), x.officine_id LIMIT 50 LOOP
        n := n + 1;
        IF NOT o.o_acces THEN
            RETURN QUERY SELECT o.o_id, o.o_nom, false, v_version, NULL::timestamptz, NULL::int, NULL::int, NULL::int, NULL::int, NULL::int;
            CONTINUE;
        END IF;
        RETURN QUERY SELECT o.o_id, o.o_nom, true, v_version,
            (SELECT s.signe_le FROM reseau_signature s WHERE s.officine_id = o.o_id AND s.version = v_version),
            (SELECT count(*)::int FROM reseau_defaut_adhesion a WHERE a.officine_id = o.o_id),
            (SELECT count(*)::int FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
              WHERE m.officine_id = o.o_id),
            -- Demandes d'entrée ouvertes dans les réseaux dont l'officine est membre, auxquelles elle n'a pas encore répondu
            (SELECT count(*)::int FROM reseau_entraide_demande d
              JOIN reseau_entraide_membre m ON m.reseau_id = d.reseau_id AND m.officine_id = o.o_id
              WHERE d.statut = 'ouverte' AND d.expire_le > now() AND d.officine_id <> o.o_id
                AND NOT EXISTS (SELECT 1 FROM reseau_entraide_reponse p WHERE p.demande_id = d.id AND p.officine_id = o.o_id)),
            (SELECT count(*)::int FROM reseau_vote t
              JOIN reseau_entraide_membre m ON m.reseau_id = t.entraide_id AND m.officine_id = o.o_id
              WHERE t.statut = 'ouvert' AND t.echeance > now()),
            (SELECT count(*)::int FROM reseau_signalement g WHERE g.officine_id = o.o_id AND g.cree_le > now() - interval '30 days');
    END LOOP;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'reseaux_resume', 'ok', 'officines:' || n);
END $$;
$def$;
        COMMENT ON FUNCTION cloud_ecran_titulaire_reseaux_resume(text) IS 'Résumé des réseaux de chaque officine du titulaire (script 056) ; accès = droit reseaux (script 055) ; aucune donnée de stock.';
    END IF;
END $rejeu$;

REVOKE ALL ON FUNCTION cloud_ecran_titulaire_reseaux_resume(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_reseaux_resume(text) TO pharma_cloud_ecrans;
