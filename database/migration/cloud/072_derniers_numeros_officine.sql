-- =====================================================================
-- 072 -- Plus grands n° de documents reçus d'une officine (revue de code du 2026-11-30, n° 38 ; décision du titulaire du 2026-11-30 :
--   après un retour en arrière, l'officine avance ses compteurs au plus grand n° connu du central + 1, jamais de n° réémis)
--   Script de la base CENTRALE, à passer par le propriétaire, AVANT le script 196 des officines.
--   * cloud_derniers_numeros() : pour l'officine courante (app.officine_id), plus grand n° reçu par compteur :
--       facture, avoir (par année : « F-AAAA-NNNN », « AV-AAAA-NNNN » de facture_client) ; commande (« C- », commande_fournisseur),
--       retour (« R- », retour_fournisseur), recu (« RC- », paiement.numero_recu), reglement (« RG- », reglement_fournisseur),
--       bon_sortie (« BS- », mouvement_tiroir). Lignes présentes (toutes époques, absentes du dernier chargement comprises : ce sont
--       justement les documents perdus par une restauration) et lignes archivées (ligne_remplacee). Aucune donnée de ligne : des n°.
--     Lue par la route GET /api/v1/maximums (entrées réservées « #facture-AAAA », « #avoir-AAAA », « #commande », « #retour »,
--     « #recu », « #reglement », « #bon_sortie ») ; une officine antérieure les ignore (ce ne sont pas des noms de table).
--     Limite : un n° dont la ligne a été purgée (conservation, script 071 : plus de 6 ans) n'est pas compté ; le script 086 la lève
--     (table cloud_numero_emis jamais purgée, maximum avec les copies présentes ; définition remplacée, garde de rejeu ici).
--   Prérequis : 071 (définition finale de cloud_maximums_officine). Retour : retour/072_derniers_numeros_officine_retour.sql.
--   Idempotent. Aucune donnée existante modifiée.
-- =====================================================================
SET client_encoding = 'UTF8';

-- Garde de rejeu (2026-12-01) : définition remplacée par le script 086 (table cloud_numero_emis, n° jamais purgés) ; rejouer ce script
-- après 086 ne la ramène pas en arrière (marqueur : table cloud_numero_emis, posée par 086).
DO $rejeu086$ BEGIN
    IF to_regclass('public.cloud_numero_emis') IS NOT NULL THEN
        RAISE NOTICE 'cloud_derniers_numeros : définition plus récente (script 086) gardée';
    ELSE
        EXECUTE $def086$
CREATE OR REPLACE FUNCTION cloud_derniers_numeros()
RETURNS TABLE (compteur text, annee int, maximum bigint)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE
    v_off uuid := cloud_officine_courante();
    s     record;
    v     bigint;
    v_arc bigint;
BEGIN
    IF v_off IS NULL THEN RAISE EXCEPTION 'Officine courante non posée (app.officine_id)'; END IF;
    -- Factures et avoirs : par année (« F-2026-0042 », « AV-2026-0003 »)
    IF to_regclass('public.facture_client') IS NOT NULL THEN
        RETURN QUERY
        SELECT CASE WHEN x.m[1] = 'F' THEN 'facture' ELSE 'avoir' END, x.m[2]::int, max(x.m[3]::bigint)
        FROM (SELECT regexp_match(f.numero, '^(F|AV)-([0-9]{4})-([0-9]{1,9})$') AS m FROM public.facture_client f WHERE f.officine_id = v_off
              UNION ALL
              SELECT regexp_match(l.ancienne ->> 'numero', '^(F|AV)-([0-9]{4})-([0-9]{1,9})$') FROM ligne_remplacee l
              WHERE l.officine_id = v_off AND l.nom_table = 'facture_client') x
        WHERE x.m IS NOT NULL
        GROUP BY 1, 2;
    END IF;
    -- Séquences de l'officine : préfixe comparé tel quel (aucune expression régulière construite avec lui), puis 1 à 18 chiffres
    FOR s IN SELECT * FROM (VALUES ('commande', 'commande_fournisseur', 'numero', 'C-'), ('retour', 'retour_fournisseur', 'numero', 'R-'),
                                   ('recu', 'paiement', 'numero_recu', 'RC-'), ('reglement', 'reglement_fournisseur', 'numero', 'RG-'),
                                   ('bon_sortie', 'mouvement_tiroir', 'numero', 'BS-')) AS t (c, tbl, col, prefixe) LOOP
        CONTINUE WHEN to_regclass('public.' || s.tbl) IS NULL;
        EXECUTE format('SELECT max(substr(%1$I, length($2) + 1)::bigint) FROM public.%2$I WHERE officine_id = $1 AND left(%1$I, length($2)) = $2 '
                       || 'AND substr(%1$I, length($2) + 1) ~ ''^[0-9]{1,18}$''', s.col, s.tbl)
            INTO v USING v_off, s.prefixe;
        SELECT max(substr(l.ancienne ->> s.col, length(s.prefixe) + 1)::bigint) INTO v_arc FROM ligne_remplacee l
        WHERE l.officine_id = v_off AND l.nom_table = s.tbl AND left(l.ancienne ->> s.col, length(s.prefixe)) = s.prefixe
          AND substr(l.ancienne ->> s.col, length(s.prefixe) + 1) ~ '^[0-9]{1,18}$';
        IF v IS NOT NULL OR v_arc IS NOT NULL THEN
            compteur := s.c; annee := NULL; maximum := greatest(v, v_arc);
            RETURN NEXT;
        END IF;
    END LOOP;
END $$;
$def086$;
    END IF;
END $rejeu086$;
REVOKE EXECUTE ON FUNCTION cloud_derniers_numeros() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_derniers_numeros() TO pharma_cloud_api;
COMMENT ON FUNCTION cloud_derniers_numeros() IS 'Plus grands n° de factures, avoirs (par année), C-, R-, RC-, RG-, BS- reçus de l''officine courante (route /maximums, entrées réservées) ; script 072, revue n° 38.';
