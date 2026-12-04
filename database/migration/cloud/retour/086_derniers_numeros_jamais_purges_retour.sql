-- =====================================================================
-- Retour arrière du script central 086 (dernier n° émis par officine et par série, jamais purgé)
--   Ramène la base à l'état qu'elle avait AVANT le script 086 : déclencheurs de réception retirés, table cloud_numero_emis supprimée,
--   cloud_derniers_numeros() (072), cloud_dernier_ticket() (071) et cloud_effacement_tables_techniques() (071) remises dans leur
--   définition d'avant (copies présentes seules ; ticket : copies présentes et ventes purgées).
--   PERTE : les n° gardés par la table et PLUS PRÉSENTS dans les copies (documents purgés depuis le 086) disparaissent : le central
--   pourrait de nouveau les ignorer, donc ne plus empêcher la réémission d'un n° après un retour en arrière d'une officine. Refus clair
--   si une officine est dans ce cas ; pour retirer le 086 quand même, lancer avec  -v accord_perte=1.
--   A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE des scripts (le dernier d'abord) ; ce dossier n'est jamais
--   lu par les outils de mise à jour ni par 00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc.
-- =====================================================================
SET client_encoding = 'UTF8';

\if :{?accord_perte}
\else
DO $retour$
DECLARE o record; e record; v_perte text := '';
BEGIN
    IF to_regclass('public.cloud_numero_emis') IS NOT NULL THEN
        FOR o IN SELECT f.id FROM officine f ORDER BY f.id LOOP
            PERFORM set_config('app.officine_id', o.id::text, true);
            FOR e IN SELECT x.serie, x.annee, x.maximum FROM cloud_numero_emis x WHERE x.officine_id = o.id LOOP
                IF e.maximum > coalesce((SELECT max(l.maximum) FROM cloud_numeros_lus() l WHERE l.compteur = e.serie AND coalesce(l.annee, 0) = e.annee),
                                        CASE WHEN e.serie = 'ticket' THEN cloud_ticket_lu() END, 0) THEN
                    v_perte := v_perte || format(E'\n  officine %s, série %s%s : n° %s gardé, plus présent dans les copies', o.id, e.serie,
                                                 CASE WHEN e.annee > 0 THEN ' ' || e.annee ELSE '' END, e.maximum);
                END IF;
            END LOOP;
        END LOOP;
        PERFORM set_config('app.officine_id', '', true);
        IF v_perte <> '' THEN
            RAISE EXCEPTION E'Retour du 086 refusé : des n° gardés ne sont plus dans les copies (documents purgés) :%\nRien n''a été modifié ; pour retirer le 086 quand même : -v accord_perte=1', v_perte;
        END IF;
    END IF;
END $retour$;
\endif

BEGIN;

-- Déclencheurs de réception
DO $declencheurs$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['vente', 'facture_client', 'commande_fournisseur', 'retour_fournisseur', 'paiement', 'reglement_fournisseur', 'mouvement_tiroir'] LOOP
        IF to_regclass('public.' || t) IS NOT NULL THEN
            EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_numero_emis_ins ON public.%I', t);
            EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_numero_emis_maj ON public.%I', t);
        END IF;
    END LOOP;
END $declencheurs$;

-- Définitions d'avant le 086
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

CREATE OR REPLACE FUNCTION cloud_dernier_ticket() RETURNS bigint
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_officine_courante(); v_prefixe text; v bigint;
BEGIN
    IF v_off IS NULL THEN RAISE EXCEPTION 'Officine courante non posée (app.officine_id)'; END IF;
    IF to_regclass('public.vente') IS NULL THEN RETURN NULL; END IF;
    IF to_regclass('public.compteur_ticket') IS NOT NULL THEN
        EXECUTE 'SELECT prefixe FROM public.compteur_ticket WHERE officine_id = $1 AND id = 1' INTO v_prefixe USING v_off;
    END IF;
    v_prefixe := coalesce(nullif(v_prefixe, ''), 'T-');
    -- Préfixe comparé tel quel (aucune expression régulière construite avec lui), puis 1 à 18 chiffres seulement
    EXECUTE 'SELECT max(substr(numero, length($2) + 1)::bigint) FROM public.vente
             WHERE officine_id = $1 AND left(numero, length($2)) = $2 AND substr(numero, length($2) + 1) ~ ''^[0-9]{1,18}$'''
        INTO v USING v_off, v_prefixe;
    -- Script 071 : ventes purgées (conservation)
    RETURN greatest(v, (SELECT a.ticket_max FROM cloud_miroir_ancre a WHERE a.officine_id = v_off AND a.nom_table = 'vente'));
END $$;

CREATE OR REPLACE FUNCTION cloud_effacement_tables_techniques() RETURNS text[]
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT ARRAY['cloud_anomalie_integrite', 'cloud_integrite_sceau', 'cloud_integrite_etat', 'cloud_integrite_officine',
                 'ordre_central', 'descendant', 'officine_descendant', 'chargement', 'officine_volume_jour',
                 'cloud_journal_ancre', 'cloud_journal_renvoi_ignore', 'cloud_miroir_ancre', 'officine_epoque']
$$;

COMMENT ON FUNCTION cloud_derniers_numeros() IS 'Plus grands n° de factures, avoirs (par année), C-, R-, RC-, RG-, BS- reçus de l''officine courante (route /maximums, entrées réservées) ; script 072, revue n° 38.';
COMMENT ON FUNCTION cloud_dernier_ticket() IS 'Plus grand n° de ticket reçu de l''officine courante (route /maximums, entrée « #ticket ») ; script 024, S6.5-D6 a.';
REVOKE EXECUTE ON FUNCTION cloud_derniers_numeros(), cloud_dernier_ticket(), cloud_effacement_tables_techniques() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_derniers_numeros(), cloud_dernier_ticket() TO pharma_cloud_api;

-- Table et fonctions du 086
DROP TABLE IF EXISTS cloud_numero_emis;
DROP FUNCTION IF EXISTS cloud_numero_emis_declencheur();
DROP FUNCTION IF EXISTS cloud_numero_emis_declencheur_ligne();
DROP FUNCTION IF EXISTS cloud_numero_emis_recalculer();
DROP FUNCTION IF EXISTS cloud_numero_emis_noter(uuid, text, integer, bigint);
DROP FUNCTION IF EXISTS cloud_numero_emis_garde();
DROP FUNCTION IF EXISTS cloud_numeros_lus();
DROP FUNCTION IF EXISTS cloud_ticket_lu();

COMMIT;
