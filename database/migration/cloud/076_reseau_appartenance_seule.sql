-- =====================================================================
-- 076 -- Réseaux d'officines : seule l'appartenance au réseau donne le droit d'y chercher (décision du titulaire du 2026-11-30)
--   Règle : une officine peut chercher un produit dans un réseau dès qu'elle en est MEMBRE (groupe du titulaire, réseau par défaut
--   adhéré, réseau d'entraide), qu'elle partage son stock ou non. Avant : il fallait aussi que son propre cercle soit activé
--   (« réciprocité », statut non_adherent). Le partage reste le choix de chaque officine consultée : une officine dont le cercle
--   (ou l'exception du réseau) est désactivé n'est jamais consultée.
--   * cloud_reseau_membre_d_un_reseau(officine) (interne) : membre d'au moins un réseau = groupe du titulaire confirmé avec au moins
--     une autre officine (cloud_reseau_groupe_officines), OU adhésion à un réseau par défaut (reseau_defaut_adhesion), OU membre d'un
--     réseau d'entraide non dissous.
--   * cloud_poste_reseau_appartenance(certificat) : la même réponse pour l'officine du certificat (état de zone du poste : rien de la
--     recherche n'est proposé à une officine membre d'aucun réseau). Accordée à pharma_cloud_api.
--   * cloud_poste_reseau_groupe : non_membre (au lieu de non_adherent) quand l'officine n'est pas dans un groupe du titulaire.
--   * cloud_poste_reseau_zone : non_membre quand l'officine n'est pas membre du réseau cherché ; plus de refus non_adherent.
--   * cloud_poste_reseau_cascade : membre d'aucun réseau : refus global non_membre ; sinon seuls les réseaux dont l'officine est membre
--     sont interrogés (raisons de saut inchangées sauf non_adherent, qui disparaît).
--   * cloud_poste_reseau_rs4_etat : « prêt » = charte signée (le partage de l'officine qui cherche n'est plus exigé).
--   Gardes de rejeu ajoutées aux scripts 066 et 069 : les rejouer ensuite ne ramène pas les anciennes définitions.
--   Non modifié (à décider par le titulaire) : détection « sans_reciprocite » (053/059/066) et article 7 de la charte (047).
--   Retour : retour/076_reseau_appartenance_seule_retour.sql. Prérequis : 069. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_cascade'
                   AND prosrc LIKE '%Script 069%') THEN
        RAISE EXCEPTION 'Script 069 absent : le passer avant 076. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Appartenance à au moins un réseau (interne, jamais accordée) ----
CREATE OR REPLACE FUNCTION cloud_reseau_membre_d_un_reseau(p_officine uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM cloud_reseau_groupe_officines(p_officine))
        OR EXISTS (SELECT 1 FROM reseau_defaut_adhesion a WHERE a.officine_id = p_officine)
        OR EXISTS (SELECT 1 FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
                   WHERE m.officine_id = p_officine)
$$;
COMMENT ON FUNCTION cloud_reseau_membre_d_un_reseau(uuid) IS 'Réseaux d''officines (script 076) : l''officine est membre d''au moins un réseau (groupe du titulaire, réseau par défaut, réseau d''entraide), qu''elle partage son stock ou non.';

-- ---- 2. Appartenance vue du poste (état de zone) ----
CREATE OR REPLACE FUNCTION cloud_poste_reseau_appartenance(p_certificat text) RETURNS boolean
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN cloud_reseau_membre_d_un_reseau(v_off);
END $$;
COMMENT ON FUNCTION cloud_poste_reseau_appartenance(text) IS 'Réseaux d''officines (script 076) : l''officine du certificat est-elle membre d''au moins un réseau ? Faux : le poste ne propose aucune recherche ailleurs.';

-- ---- 3. Recherche dans le groupe du titulaire (069) : appartenance seule ----
CREATE OR REPLACE FUNCTION cloud_poste_reseau_groupe(p_certificat text, p_num_enregistrement text, p_code_barre text, p_quantite int)
RETURNS TABLE (statut text, officine_id uuid, nom text, telephone text, wilaya_code text, commune text,
               resultat text, quantite integer, peremption_proche date, maj_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_cle text := cloud_reseau_cle(p_num_enregistrement, p_code_barre);
        v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
        v_psy boolean := false; v_sens boolean := false; v_rech uuid := gen_random_uuid(); v_rows jsonb; v_lus jsonb; v_prod integer;
BEGIN
    -- Script 069 : journal reseau_consultation_detail (identifiants), consultations du jour lues une fois
    -- Script 076 : seule l'appartenance au groupe du titulaire est exigée (le partage du stock de l'officine qui cherche ne l'est plus)
    IF NOT EXISTS (SELECT 1 FROM cloud_reseau_groupe_officines(v_off)) THEN
        RETURN QUERY SELECT 'non_membre'::text, NULL::uuid, NULL::text, NULL::text, NULL::text, NULL::text, NULL::text, NULL::int, NULL::date, NULL::timestamptz;
        RETURN;
    END IF;
    IF v_cle IS NULL THEN
        RETURN QUERY SELECT 'produit_sans_cle'::text, NULL::uuid, NULL::text, NULL::text, NULL::text, NULL::text, NULL::text, NULL::int, NULL::date, NULL::timestamptz;
        RETURN;
    END IF;
    IF p_quantite IS NULL OR p_quantite < 1 OR p_quantite > 999 THEN
        RETURN QUERY SELECT 'quantite_invalide'::text, NULL::uuid, NULL::text, NULL::text, NULL::text, NULL::text, NULL::text, NULL::int, NULL::date, NULL::timestamptz;
        RETURN;
    END IF;
    -- Catégorie du produit : résumés des officines qui le détiennent (indicateurs seuls), catalogue de l'officine qui cherche (RLS : la sienne)
    SELECT coalesce(bool_or(z.psychotrope), false), coalesce(bool_or(z.sensible), false) INTO v_psy, v_sens FROM reseau_disponibilite z WHERE z.cle = v_cle;
    IF NOT (v_psy AND v_sens) THEN
        SELECT v_psy OR coalesce(bool_or(nullif(btrim(p.liste_psychotrope), '') IS NOT NULL), false), v_sens OR coalesce(bool_or(coalesce(p.sensible, false)), false)
        INTO v_psy, v_sens FROM produit p
        WHERE p.officine_id = v_off AND p.sync_absente_le IS NULL AND cloud_reseau_cle(p.num_enregistrement, p.code_barre) = v_cle;
    END IF;
    -- Recherches comptées l'une après l'autre pour une même officine qui cherche (limites justes même en parallèle)
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_consultation:' || v_off::text, 0));
    v_lus := cloud_reseau_journal_lus_du_jour(v_off, v_debut);
    SELECT coalesce(jsonb_agg(jsonb_build_object('id', x.id, 'nom', x.nom, 'tel', x.tel, 'wilaya', x.wilaya, 'commune', x.commune, 'res', x.res,
                                                 'qte', x.qte, 'per', x.per, 'maj', x.maj) ORDER BY x.nom, x.id), '[]'::jsonb)
    INTO v_rows
    FROM (
        SELECT g.officine_id AS id, coalesce(o.nom, f.libelle) AS nom, o.telephone AS tel, o.wilaya_code AS wilaya, o.commune AS commune, e.res,
               CASE WHEN e.res = 'quantite' THEN u.util END AS qte, CASE WHEN e.res = 'quantite' THEN d.peremption_proche END AS per,
               coalesce(d.maj_le, g.maj_le) AS maj
        FROM cloud_reseau_groupe_officines(v_off) y(id)
        JOIN reseau_cercle g ON g.officine_id = y.id AND g.cercle = 'groupe' AND g.actif
        JOIN officine f ON f.id = y.id
        LEFT JOIN reseau_officine o ON o.officine_id = y.id
        LEFT JOIN reseau_disponibilite d ON d.officine_id = y.id AND d.cle = v_cle
        CROSS JOIN LATERAL (SELECT greatest(coalesce(d.quantite, 0) - coalesce(g.reserve_boites, d.stock_minimum, 2), 0) AS util) u
        CROSS JOIN LATERAL (SELECT CASE
            WHEN (g.exclure_psychotropes AND v_psy) OR (g.exclure_sensibles AND v_sens) THEN 'exclu'
            WHEN g.plafond_boites IS NOT NULL AND p_quantite > g.plafond_boites THEN 'plafond'
            WHEN g.recherches_jour IS NOT NULL AND coalesce((v_lus ->> (g.officine_id::text || '|groupe'))::int, 0) >= g.recherches_jour THEN 'limite'
            WHEN g.niveau = 'quantite' THEN 'quantite'
            WHEN u.util >= p_quantite THEN 'disponible' ELSE 'indisponible' END AS res) e
    ) x;
    -- Journal : une seule instruction pour toute la recherche (la détection des abus tourne une fois)
    IF jsonb_array_length(v_rows) > 0 THEN
        v_prod := cloud_reseau_journal_produit(v_cle);
        INSERT INTO reseau_consultation_detail (officine_cherche, officine_consultee, recherche_id, entraide, produit, quantite, niveau, resultat)
        SELECT v_off, (r ->> 'id')::uuid, v_rech, NULL, v_prod, p_quantite, 1, cloud_reseau_journal_resultat(r ->> 'res') FROM jsonb_array_elements(v_rows) r;
    END IF;
    RETURN QUERY SELECT 'ok'::text, (r.v ->> 'id')::uuid, r.v ->> 'nom', r.v ->> 'tel', r.v ->> 'wilaya', r.v ->> 'commune', r.v ->> 'res',
                        (r.v ->> 'qte')::int, (r.v ->> 'per')::date, (r.v ->> 'maj')::timestamptz
                 FROM jsonb_array_elements(v_rows) WITH ORDINALITY r(v, n) ORDER BY r.n;
END $$;

-- ---- 4. Recherche dans UN réseau (069) : appartenance au réseau cherché seule ----
-- Garde de rejeu (script 130) : fonction redéfinie par le script 130 (réponse « Oui » / « Majorité ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_zone' AND prosrc LIKE '%Script 130%') THEN
        RAISE NOTICE 'cloud_poste_reseau_zone : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_zone(p_certificat text, p_reseau text, p_num_enregistrement text, p_code_barre text, p_quantite int)
RETURNS TABLE (statut text, nom text, telephone text, adresse text, wilaya_code text, commune text, zone text, distance_km numeric,
               resultat text, maj_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp SET plan_cache_mode = force_custom_plan AS $$
-- plan_cache_mode (068) : plan calculé à chaque appel ; le plan générique repartait des membres du réseau (mesuré 168 ms contre 65 ms sur 13 000 officines)
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_cle text := cloud_reseau_cle(p_num_enregistrement, p_code_barre);
        g reseau_rs4_reglage;
        v_cercle text; v_niveau text; v_entraide uuid;
        v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
        v_psy boolean := false; v_sens boolean := false; v_rech uuid := gen_random_uuid();
        v_ids uuid[]; s_ccommune integer; s_clat numeric; s_clon numeric; v_code text;
        v_jour int; v_min int; v_essais int; v_deja boolean; v_cand int; v_excl int; v_eval jsonb;
        s_commune integer; s_wilaya text; s_daira integer; s_region text; s_lat numeric; s_lon numeric;
        v_niv smallint; v_prod integer; v_prod_connu integer; v_lus jsonb;
BEGIN
    -- Script 068 : seules les officines qui détiennent le produit sont évaluées ; psychotrope ou produit sensible : toutes (statut produit_exclu)
    -- Script 069 : journal reseau_consultation_detail (niveau, réseau d'entraide, produit en identifiants), limites lues en une requête
    -- Script 076 : seule l'appartenance au réseau cherché est exigée (non_membre sinon) ; le partage de l'officine qui cherche ne l'est plus
    SELECT * INTO g FROM reseau_rs4_reglage x WHERE x.id = 1;
    IF NOT coalesce(g.active, false) THEN
        statut := 'indisponible_rs4'; RETURN NEXT; RETURN;
    END IF;
    IF p_reseau ~ '^defaut:(national|region|wilaya|daira|commune)$' THEN
        v_cercle := 'zone'; v_niveau := substr(p_reseau, 8);
        IF NOT EXISTS (SELECT 1 FROM reseau_defaut_adhesion a WHERE a.officine_id = v_off AND a.niveau = v_niveau) THEN
            statut := 'non_membre'; RETURN NEXT; RETURN;
        END IF;
    ELSIF p_reseau ~ '^entraide:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$' THEN
        v_cercle := 'sous_reseaux'; v_entraide := substr(p_reseau, 10)::uuid;
        IF NOT EXISTS (SELECT 1 FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
                       WHERE m.reseau_id = v_entraide AND m.officine_id = v_off) THEN
            statut := 'non_membre'; RETURN NEXT; RETURN;
        END IF;
    ELSE
        statut := 'reseau_inconnu'; RETURN NEXT; RETURN;
    END IF;
    IF NOT cloud_entraide_charte_signee(v_off) THEN
        statut := 'charte'; RETURN NEXT; RETURN;
    END IF;
    IF cloud_reseau_suspendu(v_off, p_reseau) THEN
        statut := 'suspendu'; RETURN NEXT; RETURN;
    END IF;
    IF v_cle IS NULL THEN
        statut := 'produit_sans_cle'; RETURN NEXT; RETURN;
    END IF;
    IF p_quantite IS NULL OR p_quantite < 1 OR p_quantite > 20 THEN
        statut := 'quantite_invalide'; RETURN NEXT; RETURN;
    END IF;
    SELECT x.niveau INTO v_niv FROM cloud_reseau_journal_niveau(p_reseau) x;

    -- Recherches comptées l'une après l'autre pour une même officine qui cherche (limites justes même en parallèle)
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_consultation:' || v_off::text, 0));
    -- Lignes du jour de l'officine qui cherche (index officine_cherche, le) lues une fois : recherches du jour et de la minute (hors groupe),
    -- quantités déjà demandées pour ce produit dans ce réseau
    SELECT p.id INTO v_prod_connu FROM reseau_journal_produit p WHERE p.cle = v_cle;
    SELECT count(*) FILTER (WHERE c.le >= v_debut AND c.resultat = 7 AND c.niveau <> 1),
           count(*) FILTER (WHERE c.le > now() - interval '1 minute' AND c.resultat = 7 AND c.niveau <> 1),
           count(DISTINCT c.quantite) FILTER (WHERE c.le >= v_debut AND c.resultat = 7 AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_entraide
                                                AND c.produit = v_prod_connu),
           coalesce(bool_or(c.quantite = p_quantite) FILTER (WHERE c.le >= v_debut AND c.resultat = 7 AND c.niveau = v_niv
                                                               AND c.entraide IS NOT DISTINCT FROM v_entraide AND c.produit = v_prod_connu), false)
    INTO v_jour, v_min, v_essais, v_deja
    FROM reseau_consultation_detail c WHERE c.officine_cherche = v_off AND c.le >= least(v_debut, now() - interval '1 minute');
    -- Refus : une ligne « refus » est notée (la détection des abus la voit) ; aucune donnée n'est lue
    IF v_jour >= g.limite_jour OR v_min >= g.limite_minute OR (NOT v_deja AND v_essais >= g.essais_quantites) THEN
        INSERT INTO reseau_consultation_detail (officine_cherche, officine_consultee, recherche_id, entraide, produit, quantite, niveau, resultat)
        VALUES (v_off, v_off, v_rech, v_entraide, cloud_reseau_journal_produit(v_cle), p_quantite, v_niv,
                CASE WHEN v_jour >= g.limite_jour THEN 4 WHEN v_min >= g.limite_minute THEN 8 ELSE 9 END);
        statut := CASE WHEN v_jour >= g.limite_jour THEN 'limite' WHEN v_min >= g.limite_minute THEN 'rafale' ELSE 'essais' END;
        PERFORM cloud_reseau_limite_prevenir(v_off, ARRAY(SELECT DISTINCT c.officine_consultee FROM reseau_consultation_detail c
            WHERE c.officine_cherche = v_off AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_entraide AND c.le >= v_debut
              AND c.officine_consultee <> v_off), p_reseau);
        RETURN NEXT; RETURN;
    END IF;
    v_lus := cloud_reseau_journal_lus_du_jour(v_off, v_debut);

    -- Catégorie du produit : résumés des officines qui le détiennent (indicateurs seuls), catalogue de l'officine qui cherche (RLS : la sienne)
    SELECT coalesce(bool_or(z.psychotrope), false), coalesce(bool_or(z.sensible), false) INTO v_psy, v_sens FROM reseau_disponibilite z WHERE z.cle = v_cle;
    IF NOT (v_psy AND v_sens) THEN
        SELECT v_psy OR coalesce(bool_or(nullif(btrim(p.liste_psychotrope), '') IS NOT NULL), false), v_sens OR coalesce(bool_or(coalesce(p.sensible, false)), false)
        INTO v_psy, v_sens FROM produit p
        WHERE p.officine_id = v_off AND p.sync_absente_le IS NULL AND cloud_reseau_cle(p.num_enregistrement, p.code_barre) = v_cle;
    END IF;
    -- Présélection (068), chemin choisi ici (plan simple pour chaque cas) : détenteurs du produit au partage actif (catégorie ou exception,
    -- en une requête), les plus proches, au plus 10 fois le nombre de résultats rendus ; psychotrope ou produit sensible : toutes les
    -- officines du réseau (statut produit_exclu, « toutes l'excluent »). Réseau d'entraide : détenteurs (ou tous si psychotrope/sensible).
    SELECT c.id, c.latitude, c.longitude INTO s_ccommune, s_clat, s_clon
    FROM reseau_officine o JOIN ref_commune c ON c.id = o.commune_id AND c.wilaya_code = o.wilaya_code WHERE o.officine_id = v_off;
    IF v_cercle = 'zone' AND NOT (v_psy OR v_sens) THEN
        -- Depuis les détenteurs du produit (index sur la clé), puis l'adhésion au même réseau : mesuré 21 ms contre 175 ms depuis les membres
        SELECT a1.code INTO v_code FROM reseau_defaut_adhesion a1 WHERE a1.officine_id = v_off AND a1.niveau = v_niveau;
        v_ids := ARRAY(
            SELECT dd.officine_id FROM reseau_disponibilite dd
            JOIN reseau_defaut_adhesion a2 ON a2.officine_id = dd.officine_id AND a2.niveau = v_niveau AND a2.code = v_code
            JOIN reseau_cercle rc ON rc.officine_id = dd.officine_id AND rc.cercle = 'zone'
            LEFT JOIN reseau_exception_cercle ex ON ex.officine_id = dd.officine_id AND ex.reseau = p_reseau
            LEFT JOIN reseau_officine o2 ON o2.officine_id = dd.officine_id
            LEFT JOIN ref_commune c2 ON c2.id = o2.commune_id AND c2.wilaya_code = o2.wilaya_code
            WHERE dd.cle = v_cle AND dd.officine_id <> v_off AND coalesce(ex.actif, rc.actif)
            ORDER BY CASE WHEN s_clat IS NOT NULL AND c2.latitude IS NOT NULL
                          THEN (c2.latitude - s_clat) ^ 2 + ((c2.longitude - s_clon) * cos(radians(s_clat))) ^ 2 END NULLS LAST, dd.officine_id
            LIMIT coalesce(g.resultats_max, 20) * 10);
    ELSIF v_cercle = 'zone' THEN
        v_ids := ARRAY(
            SELECT a2.officine_id FROM reseau_defaut_adhesion a1
            JOIN reseau_defaut_adhesion a2 ON a2.niveau = a1.niveau AND a2.code = a1.code AND a2.officine_id <> a1.officine_id
            WHERE a1.officine_id = v_off AND a1.niveau = v_niveau);
    ELSE
        v_ids := ARRAY(
            SELECT m2.officine_id FROM reseau_entraide_membre m2
            WHERE m2.reseau_id = v_entraide AND m2.officine_id <> v_off
              AND (v_psy OR v_sens OR EXISTS (SELECT 1 FROM reseau_disponibilite dd WHERE dd.officine_id = m2.officine_id AND dd.cle = v_cle)));
    END IF;
    -- Position de l'officine qui cherche
    SELECT c.id, c.daira_id, c.latitude, c.longitude, o.wilaya_code, w.region_code INTO s_commune, s_daira, s_lat, s_lon, s_wilaya, s_region
    FROM reseau_officine o LEFT JOIN ref_commune c ON c.id = o.commune_id AND c.wilaya_code = o.wilaya_code LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE o.officine_id = v_off;

    SELECT coalesce(jsonb_agg(jsonb_build_object('id', x.id, 'res', x.res, 'stock', x.stock, 'nom', x.nom, 'tel', x.tel, 'adresse', x.adresse,
                                                 'wilaya', x.wilaya, 'commune', x.commune, 'zone', x.zone, 'dist', x.dist, 'maj', x.maj)), '[]'::jsonb)
    INTO v_eval
    FROM (
        SELECT b.id, e.res, b.d_officine IS NOT NULL AS stock, coalesce(b.o_nom, b.libelle) AS nom, b.o_tel AS tel, b.o_adresse AS adresse,
               b.o_wilaya AS wilaya, b.o_commune AS commune, b.d_maj AS maj,
               CASE WHEN b.o_commune_id IS NOT NULL AND b.o_commune_id = s_commune THEN 'commune'
                    WHEN b.c_daira IS NOT NULL AND b.c_daira = s_daira THEN 'daira'
                    WHEN b.o_wilaya IS NOT NULL AND b.o_wilaya = s_wilaya THEN 'wilaya'
                    WHEN b.w_region IS NOT NULL AND b.w_region = s_region THEN 'region' ELSE 'national' END AS zone,
               CASE WHEN s_lat IS NOT NULL AND b.c_lat IS NOT NULL THEN round((6371 * 2 * asin(sqrt(
                        sin(radians(b.c_lat - s_lat) / 2) ^ 2 + cos(radians(s_lat)) * cos(radians(b.c_lat)) * sin(radians(b.c_lon - s_lon) / 2) ^ 2)))::numeric, 1) END AS dist
        FROM (
            SELECT cand.id, f.libelle, o.nom AS o_nom, o.telephone AS o_tel, o.adresse AS o_adresse, o.wilaya_code AS o_wilaya, o.commune AS o_commune,
                   o.commune_id AS o_commune_id, cc.daira_id AS c_daira, cc.latitude AS c_lat, cc.longitude AS c_lon, w.region_code AS w_region,
                   r.exclure_psychotropes, r.exclure_sensibles, r.plafond_boites, r.reserve_boites, r.recherches_jour, r.recherches_propre AS limite_propre,
                   d.officine_id AS d_officine, d.quantite AS d_quantite, d.stock_minimum AS d_min, d.maj_le AS d_maj
            FROM unnest(v_ids) cand(id)
            JOIN officine f ON f.id = cand.id AND f.resiliee_le IS NULL
            JOIN LATERAL cloud_reseau_reglage(cand.id, p_reseau) r ON r.actif
            LEFT JOIN reseau_officine o ON o.officine_id = cand.id
            LEFT JOIN ref_commune cc ON cc.id = o.commune_id AND cc.wilaya_code = o.wilaya_code
            LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
            LEFT JOIN reseau_disponibilite d ON d.officine_id = cand.id AND d.cle = v_cle
            WHERE cloud_entraide_charte_signee(cand.id)
        ) b
        CROSS JOIN LATERAL (SELECT CASE
            WHEN (b.exclure_psychotropes AND v_psy) OR (b.exclure_sensibles AND v_sens) THEN 'exclu'
            WHEN p_quantite > coalesce(b.plafond_boites, g.plafond_defaut) THEN 'plafond'
            WHEN b.recherches_jour IS NOT NULL
                 AND coalesce((v_lus ->> (b.id::text || '|' || CASE WHEN b.limite_propre THEN p_reseau ELSE v_cercle END))::int, 0) >= b.recherches_jour THEN 'limite'
            WHEN greatest(coalesce(b.d_quantite, 0) - coalesce(b.reserve_boites, b.d_min, 2), 0) >= p_quantite THEN 'disponible'
            ELSE 'indisponible' END AS res) e
    ) x;
    SELECT count(*), count(*) FILTER (WHERE r ->> 'res' = 'exclu') INTO v_cand, v_excl FROM jsonb_array_elements(v_eval) r;

    -- Journal : UNE instruction (ligne de l'officine qui cherche + une ligne par officine dont le stock du produit a été lu)
    v_prod := cloud_reseau_journal_produit(v_cle);
    INSERT INTO reseau_consultation_detail (officine_cherche, officine_consultee, recherche_id, entraide, produit, quantite, niveau, resultat)
    SELECT v_off, v_off, v_rech, v_entraide, v_prod, p_quantite, v_niv, 7
    UNION ALL
    SELECT v_off, (r ->> 'id')::uuid, v_rech, v_entraide, v_prod, p_quantite, v_niv, cloud_reseau_journal_resultat(r ->> 'res')
    FROM jsonb_array_elements(v_eval) r WHERE (r ->> 'stock')::boolean;

    PERFORM cloud_reseau_limite_prevenir(v_off, ARRAY(SELECT (r ->> 'id')::uuid FROM jsonb_array_elements(v_eval) r WHERE r ->> 'res' = 'limite'), p_reseau);

    IF v_cand > 0 AND v_cand = v_excl THEN
        statut := 'produit_exclu'; RETURN NEXT; RETURN;
    END IF;
    RETURN QUERY SELECT 'ok'::text, r ->> 'nom', r ->> 'tel', r ->> 'adresse', r ->> 'wilaya', r ->> 'commune', r ->> 'zone', (r ->> 'dist')::numeric,
                        'disponible'::text, (r ->> 'maj')::timestamptz
                 FROM jsonb_array_elements(v_eval) r WHERE r ->> 'res' = 'disponible'
                 ORDER BY (r ->> 'dist')::numeric NULLS LAST,
                          CASE r ->> 'zone' WHEN 'commune' THEN 1 WHEN 'daira' THEN 2 WHEN 'wilaya' THEN 3 WHEN 'region' THEN 4 ELSE 5 END, r ->> 'nom'
                 LIMIT g.resultats_max;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 5. Recherche en cascade (069) : réseaux dont l'officine est membre ----
-- Garde de rejeu (script 130) : fonction redéfinie par le script 130 (réponse « Oui » / « Majorité ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_cascade' AND prosrc LIKE '%Script 130%') THEN
        RAISE NOTICE 'cloud_poste_reseau_cascade : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_cascade(p_certificat text, p_num_enregistrement text, p_code_barre text, p_quantite int,
                                                      p_lieu_type text, p_lieu text, p_precedente uuid)
RETURNS TABLE (statut text, niveau text, reseau text, libelle text, raison text, nom text, telephone text, adresse text, wilaya_code text,
               commune text, distance_km numeric, resultat text, quantite integer, peremption_proche date, maj_le timestamptz, recherche_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_cle text := cloud_reseau_cle(p_num_enregistrement, p_code_barre);
        g reseau_rs4_reglage;
        v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
        v_rech uuid := gen_random_uuid();
        v_psy boolean := false; v_sens boolean := false;
        v_type text := nullif(btrim(coalesce(p_lieu_type, '')), ''); v_lieu text := nullif(btrim(coalesce(p_lieu, '')), '');
        v_vues uuid[] := ARRAY[]::uuid[];
        v_res jsonb := '[]'; v_saut jsonb := '[]'; v_journal jsonb := '[]'; v_eval jsonb; v_cands jsonb;
        v_niveaux jsonb := '[]'; n jsonb; v_prets text[] := ARRAY[]::text[]; v_k text;
        v_hors text; v_jour int; v_min int; v_essais int; v_deja boolean; v_marque boolean := false; v_code text;
        s_commune integer; s_lat numeric; s_lon numeric; l_lat numeric; l_lon numeric;
        v_lus jsonb; v_prod integer; v_prod_connu integer;
BEGIN
    -- Script 068 : hors groupe, seules les officines qui détiennent le produit sont évaluées (une officine sans le produit ne peut pas répondre « oui »)
    -- Script 069 : journal reseau_consultation_detail (identifiants), limites lues en une requête, « Élargir » sur une recherche de moins de 24 heures
    -- Script 076 : seuls les réseaux dont l'officine est membre sont interrogés, qu'elle partage son stock ou non ; membre d'aucun réseau : non_membre
    recherche_id := v_rech;
    IF NOT cloud_reseau_membre_d_un_reseau(v_off) THEN
        statut := 'non_membre'; RETURN NEXT; RETURN;
    END IF;
    IF v_cle IS NULL THEN
        statut := 'produit_sans_cle'; RETURN NEXT; RETURN;
    END IF;
    IF p_quantite IS NULL OR p_quantite < 1 OR p_quantite > 999 THEN
        statut := 'quantite_invalide'; RETURN NEXT; RETURN;
    END IF;
    IF (v_type IS NULL) <> (v_lieu IS NULL)
       OR (v_type IS NOT NULL AND NOT (
            (v_type = 'commune' AND v_lieu ~ '^[0-9]{1,6}$' AND EXISTS (SELECT 1 FROM ref_commune c WHERE c.id = v_lieu::integer))
         OR (v_type = 'daira' AND v_lieu ~ '^[0-9]{1,6}$' AND EXISTS (SELECT 1 FROM ref_daira d WHERE d.id = v_lieu::integer))
         OR (v_type = 'wilaya' AND v_lieu ~ '^[0-9]{2}$' AND EXISTS (SELECT 1 FROM ref_wilaya w WHERE w.code = v_lieu)))) THEN
        statut := 'lieu_invalide'; RETURN NEXT; RETURN;
    END IF;
    IF p_precedente IS NOT NULL THEN
        -- Recherche précédente de moins de 24 heures (index officine_cherche, le : quelques partitions seulement)
        IF NOT EXISTS (SELECT 1 FROM reseau_consultation_detail c WHERE c.officine_cherche = v_off AND c.le > now() - interval '1 day'
                       AND c.recherche_id = p_precedente) THEN
            statut := 'precedente_inconnue'; RETURN NEXT; RETURN;
        END IF;
        SELECT coalesce(array_agg(DISTINCT c.officine_consultee), ARRAY[]::uuid[]) INTO v_vues FROM reseau_consultation_detail c
        WHERE c.officine_cherche = v_off AND c.le > now() - interval '1 day' AND c.recherche_id = p_precedente AND c.officine_consultee <> v_off;
    END IF;
    SELECT * INTO g FROM reseau_rs4_reglage x WHERE x.id = 1;

    -- Catégorie du produit (comme 058 et 062) et point de départ des distances
    SELECT coalesce(bool_or(z.psychotrope), false), coalesce(bool_or(z.sensible), false) INTO v_psy, v_sens FROM reseau_disponibilite z WHERE z.cle = v_cle;
    IF NOT (v_psy AND v_sens) THEN
        SELECT v_psy OR coalesce(bool_or(nullif(btrim(p.liste_psychotrope), '') IS NOT NULL), false), v_sens OR coalesce(bool_or(coalesce(p.sensible, false)), false)
        INTO v_psy, v_sens FROM produit p
        WHERE p.officine_id = v_off AND p.sync_absente_le IS NULL AND cloud_reseau_cle(p.num_enregistrement, p.code_barre) = v_cle;
    END IF;
    SELECT c.id, c.latitude, c.longitude INTO s_commune, s_lat, s_lon
    FROM reseau_officine o JOIN ref_commune c ON c.id = o.commune_id AND c.wilaya_code = o.wilaya_code WHERE o.officine_id = v_off;
    IF v_type IS NOT NULL THEN
        SELECT x.latitude, x.longitude INTO l_lat, l_lon FROM cloud_reseau_centre_lieu(v_type, v_lieu) x;
    ELSE
        l_lat := s_lat; l_lon := s_lon;
    END IF;

    -- Recherches comptées l'une après l'autre pour une même officine qui cherche (même verrou que 058 et 062)
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_consultation:' || v_off::text, 0));
    -- Consultations du jour par officine consultée (limites propres), lues une fois
    v_lus := cloud_reseau_journal_lus_du_jour(v_off, v_debut);

    -- ---- Niveau 1 : groupe du titulaire ----
    IF EXISTS (SELECT 1 FROM cloud_reseau_groupe_officines(v_off)) THEN
        SELECT coalesce(jsonb_agg(jsonb_build_object('id', x.id, 'res', x.res, 'qte', x.qte, 'per', x.per, 'maj', x.maj, 'nom', x.nom, 'tel', x.tel,
                                                     'adresse', x.adresse, 'wilaya', x.wilaya, 'commune', x.commune, 'dist', x.dist)), '[]'::jsonb)
        INTO v_eval
        FROM (
            SELECT y.id, e.res, CASE WHEN e.res = 'quantite' THEN u.util END AS qte, CASE WHEN e.res = 'quantite' THEN d.peremption_proche END AS per,
                   coalesce(d.maj_le, gc.maj_le) AS maj, coalesce(o.nom, f.libelle) AS nom, o.telephone AS tel, o.adresse, o.wilaya_code AS wilaya,
                   o.commune,
                   CASE WHEN l_lat IS NOT NULL AND cc.latitude IS NOT NULL THEN round((6371 * 2 * asin(sqrt(
                        sin(radians(cc.latitude - l_lat) / 2) ^ 2 + cos(radians(l_lat)) * cos(radians(cc.latitude)) * sin(radians(cc.longitude - l_lon) / 2) ^ 2)))::numeric, 1) END AS dist
            FROM cloud_reseau_groupe_officines(v_off) y(id)
            JOIN reseau_cercle gc ON gc.officine_id = y.id AND gc.cercle = 'groupe' AND gc.actif
            JOIN officine f ON f.id = y.id
            LEFT JOIN reseau_officine o ON o.officine_id = y.id
            LEFT JOIN ref_commune cc ON cc.id = o.commune_id AND cc.wilaya_code = o.wilaya_code
            LEFT JOIN reseau_disponibilite d ON d.officine_id = y.id AND d.cle = v_cle
            CROSS JOIN LATERAL (SELECT greatest(coalesce(d.quantite, 0) - coalesce(gc.reserve_boites, d.stock_minimum, 2), 0) AS util) u
            CROSS JOIN LATERAL (SELECT CASE
                WHEN (gc.exclure_psychotropes AND v_psy) OR (gc.exclure_sensibles AND v_sens) THEN 'exclu'
                WHEN gc.plafond_boites IS NOT NULL AND p_quantite > gc.plafond_boites THEN 'plafond'
                WHEN gc.recherches_jour IS NOT NULL AND coalesce((v_lus ->> (gc.officine_id::text || '|groupe'))::int, 0) >= gc.recherches_jour THEN 'limite'
                WHEN gc.niveau = 'quantite' THEN 'quantite'
                WHEN u.util >= p_quantite THEN 'disponible' ELSE 'indisponible' END AS res) e
            WHERE NOT (y.id = ANY (v_vues))
              AND (v_type IS NULL OR (v_type = 'commune' AND o.commune_id = v_lieu::integer) OR (v_type = 'daira' AND cc.daira_id = v_lieu::integer)
                   OR (v_type = 'wilaya' AND o.wilaya_code = v_lieu))
        ) x;
        v_vues := v_vues || ARRAY(SELECT (r ->> 'id')::uuid FROM jsonb_array_elements(v_eval) r);
        v_journal := v_journal || coalesce((SELECT jsonb_agg(jsonb_build_object('id', r ->> 'id', 'reseau', 'groupe', 'res', r ->> 'res'))
                                            FROM jsonb_array_elements(v_eval) r), '[]'::jsonb);
        v_res := v_res || coalesce((SELECT jsonb_agg(r || jsonb_build_object('rang', 1, 'niveau', 'groupe', 'reseau', 'groupe', 'libelle', 'Groupe du titulaire'))
                                    FROM jsonb_array_elements(v_eval) r
                                    WHERE r ->> 'res' = 'disponible' OR (r ->> 'res' = 'quantite' AND coalesce((r ->> 'qte')::int, 0) > 0)), '[]'::jsonb);
    END IF;

    -- ---- Niveaux hors groupe : liste dans l'ordre, prêts ou sautés ----
    v_hors := CASE WHEN NOT coalesce(g.active, false) THEN 'indisponible_rs4'
                   WHEN p_quantite > 20 THEN 'quantite'
                   WHEN NOT cloud_entraide_charte_signee(v_off) THEN 'charte' END;
    -- Réseaux d'entraide (un seul niveau, rang 2)
    IF NOT EXISTS (SELECT 1 FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL WHERE m.officine_id = v_off) THEN
        v_saut := v_saut || jsonb_build_object('niveau', 'entraide', 'reseau', NULL, 'libelle', 'Réseaux privés', 'raison', 'non_membre');
    ELSE
        v_niveaux := v_niveaux || jsonb_build_object('rang', 2, 'niveau', 'entraide', 'reseaux', (
            SELECT jsonb_agg(jsonb_build_object('reseau', 'entraide:' || e.id::text, 'libelle', e.intitule,
                       'raison', CASE WHEN v_hors IS NOT NULL THEN v_hors
                                      WHEN cloud_reseau_suspendu(v_off, 'entraide:' || e.id::text) THEN 'suspendu' END) ORDER BY e.intitule, e.id)
            FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL WHERE m.officine_id = v_off));
    END IF;
    -- Réseaux par défaut (rangs 3 à 7)
    v_niveaux := v_niveaux || coalesce((
        SELECT jsonb_agg(jsonb_build_object('rang', l.rang, 'niveau', l.niv, 'reseaux', jsonb_build_array(jsonb_build_object(
                   'reseau', 'defaut:' || l.niv, 'libelle', coalesce(p.libelle, l.lib),
                   'raison', CASE WHEN a.officine_id IS NULL THEN 'non_membre'
                                  WHEN v_hors IS NOT NULL THEN v_hors
                                  WHEN cloud_reseau_suspendu(v_off, 'defaut:' || l.niv) THEN 'suspendu' END))) ORDER BY l.rang)
        FROM (VALUES (3, 'commune', 'Commune'), (4, 'daira', 'Daïra'), (5, 'wilaya', 'Wilaya'), (6, 'region', 'Région'), (7, 'national', 'Réseau national')) l(rang, niv, lib)
        LEFT JOIN reseau_defaut_adhesion a ON a.officine_id = v_off AND a.niveau = l.niv
        LEFT JOIN cloud_reseau_defaut_proposes(v_off) p ON p.niveau = l.niv AND p.code = a.code), '[]'::jsonb);
    v_prets := ARRAY(SELECT r ->> 'reseau' FROM jsonb_array_elements(v_niveaux) x, jsonb_array_elements(x -> 'reseaux') r WHERE r ->> 'raison' IS NULL);

    -- ---- Limites : la cascade = une recherche hors groupe ----
    IF cardinality(v_prets) > 0 THEN
        SELECT p.id INTO v_prod_connu FROM reseau_journal_produit p WHERE p.cle = v_cle;
        SELECT count(*) FILTER (WHERE c.le >= v_debut AND c.resultat = 7 AND c.niveau <> 1),
               count(*) FILTER (WHERE c.le > now() - interval '1 minute' AND c.resultat = 7 AND c.niveau <> 1),
               count(DISTINCT c.quantite) FILTER (WHERE c.le >= v_debut AND c.resultat = 7 AND c.produit = v_prod_connu),
               coalesce(bool_or(c.quantite = p_quantite) FILTER (WHERE c.le >= v_debut AND c.resultat = 7 AND c.produit = v_prod_connu), false)
        INTO v_jour, v_min, v_essais, v_deja
        FROM reseau_consultation_detail c WHERE c.officine_cherche = v_off AND c.le >= least(v_debut, now() - interval '1 minute');
        v_hors := CASE WHEN v_jour >= g.limite_jour THEN 'limite' WHEN v_min >= g.limite_minute THEN 'rafale'
                       WHEN NOT v_deja AND v_essais >= g.essais_quantites THEN 'essais' END;
        IF v_hors IS NOT NULL THEN
            -- Refus : une ligne par réseau prêt (vue par la détection des abus), aucune donnée lue ; titulaires prévenus comme en 062
            v_journal := v_journal || coalesce((SELECT jsonb_agg(jsonb_build_object('id', v_off::text, 'reseau', k, 'res', v_hors))
                                                FROM unnest(v_prets) k), '[]'::jsonb);
            FOREACH v_k IN ARRAY v_prets LOOP
                PERFORM cloud_reseau_limite_prevenir(v_off, ARRAY(SELECT DISTINCT c.officine_consultee FROM reseau_consultation_detail c
                    CROSS JOIN cloud_reseau_journal_niveau(v_k) k
                    WHERE c.officine_cherche = v_off AND c.niveau = k.niveau AND c.entraide IS NOT DISTINCT FROM k.entraide AND c.le >= v_debut
                      AND c.officine_consultee <> v_off), v_k);
            END LOOP;
            v_niveaux := (SELECT jsonb_agg(x || jsonb_build_object('reseaux', (SELECT jsonb_agg(r || CASE WHEN r ->> 'raison' IS NULL
                              THEN jsonb_build_object('raison', v_hors) ELSE '{}'::jsonb END) FROM jsonb_array_elements(x -> 'reseaux') r)))
                          FROM jsonb_array_elements(v_niveaux) x);
            v_prets := ARRAY[]::text[];
        ELSE
            v_marque := true;
        END IF;
    END IF;

    -- ---- Niveaux hors groupe, dans l'ordre : chaque officine n'est interrogée qu'une fois ----
    FOR n IN SELECT x FROM jsonb_array_elements(v_niveaux) x ORDER BY (x ->> 'rang')::int LOOP
        -- Règle « jusqu'à 20 résultats » (068) : la cascade s'arrête dès que le nombre de résultats rendus est atteint
        EXIT WHEN jsonb_array_length(v_res) >= coalesce(g.resultats_max, 20);
        v_saut := v_saut || coalesce((SELECT jsonb_agg(jsonb_build_object('niveau', n ->> 'niveau', 'reseau', r ->> 'reseau', 'libelle', r ->> 'libelle',
                                                                         'raison', r ->> 'raison'))
                                      FROM jsonb_array_elements(n -> 'reseaux') r WHERE r ->> 'raison' IS NOT NULL), '[]'::jsonb);
        CONTINUE WHEN NOT EXISTS (SELECT 1 FROM jsonb_array_elements(n -> 'reseaux') r WHERE r ->> 'raison' IS NULL);
        IF n ->> 'niveau' = 'entraide' THEN
            -- Un membre de plusieurs réseaux privés : interrogé une fois, dans le premier (ordre des intitulés) où il partage
            SELECT coalesce(jsonb_agg(jsonb_build_object('id', z.id, 'reseau', z.reseau, 'libelle', z.libelle)), '[]'::jsonb) INTO v_cands
            FROM (SELECT DISTINCT ON (m2.officine_id) m2.officine_id AS id, r.reseau, r.libelle
                  FROM jsonb_array_elements(n -> 'reseaux') WITH ORDINALITY rr(v, rn)
                  CROSS JOIN LATERAL (SELECT rr.v ->> 'reseau' AS reseau, rr.v ->> 'libelle' AS libelle) r
                  JOIN reseau_entraide_membre m2 ON m2.reseau_id = substr(r.reseau, 10)::uuid AND m2.officine_id <> v_off
                  JOIN LATERAL cloud_reseau_reglage(m2.officine_id, r.reseau) q ON q.actif
                  WHERE rr.v ->> 'raison' IS NULL AND NOT (m2.officine_id = ANY (v_vues))
                    AND EXISTS (SELECT 1 FROM reseau_disponibilite dd WHERE dd.officine_id = m2.officine_id AND dd.cle = v_cle)
                  ORDER BY m2.officine_id, rr.rn) z;
        ELSE
            -- Présélection (068) : détenteurs du produit au partage actif (catégorie ou exception, en une requête), dans le lieu préféré,
            -- les plus proches du point de départ, au plus 10 fois le nombre de résultats rendus ; l'évaluation détaillée suit
            -- Depuis les détenteurs du produit (index sur la clé), puis l'adhésion au même réseau (code lu d'abord)
            SELECT a1.code INTO v_code FROM reseau_defaut_adhesion a1 WHERE a1.officine_id = v_off AND a1.niveau = n ->> 'niveau';
            SELECT coalesce(jsonb_agg(jsonb_build_object('id', z.id, 'reseau', z.reseau, 'libelle', z.libelle)), '[]'::jsonb)
            INTO v_cands
            FROM (
                SELECT dd.officine_id AS id, 'defaut:' || (n ->> 'niveau') AS reseau, n -> 'reseaux' -> 0 ->> 'libelle' AS libelle
                FROM reseau_disponibilite dd
                JOIN reseau_defaut_adhesion a2 ON a2.officine_id = dd.officine_id AND a2.niveau = n ->> 'niveau' AND a2.code = v_code
                JOIN reseau_cercle rc ON rc.officine_id = dd.officine_id AND rc.cercle = 'zone'
                LEFT JOIN reseau_exception_cercle ex ON ex.officine_id = dd.officine_id AND ex.reseau = 'defaut:' || (n ->> 'niveau')
                LEFT JOIN reseau_officine o2 ON o2.officine_id = dd.officine_id
                LEFT JOIN ref_commune c2 ON c2.id = o2.commune_id AND c2.wilaya_code = o2.wilaya_code
                WHERE dd.cle = v_cle AND dd.officine_id <> v_off AND NOT (dd.officine_id = ANY (v_vues))
                  AND coalesce(ex.actif, rc.actif)
                  AND (v_type IS NULL OR (v_type = 'commune' AND o2.commune_id = v_lieu::integer) OR (v_type = 'daira' AND c2.daira_id = v_lieu::integer)
                       OR (v_type = 'wilaya' AND o2.wilaya_code = v_lieu))
                ORDER BY CASE WHEN l_lat IS NOT NULL AND c2.latitude IS NOT NULL
                              THEN (c2.latitude - l_lat) ^ 2 + ((c2.longitude - l_lon) * cos(radians(l_lat))) ^ 2 END NULLS LAST, a2.officine_id
                LIMIT coalesce(g.resultats_max, 20) * 10
            ) z;
        END IF;

        SELECT coalesce(jsonb_agg(jsonb_build_object('id', x.id, 'reseau', x.reseau, 'libelle', x.libelle, 'res', x.res, 'stock', x.stock, 'nom', x.nom,
                                                     'tel', x.tel, 'adresse', x.adresse, 'wilaya', x.wilaya, 'commune', x.commune, 'dist', x.dist, 'maj', x.maj)), '[]'::jsonb)
        INTO v_eval
        FROM (
            SELECT b.id, b.reseau, b.libelle, e.res, b.d_officine IS NOT NULL AS stock, coalesce(b.o_nom, b.f_libelle) AS nom, b.o_tel AS tel,
                   b.o_adresse AS adresse, b.o_wilaya AS wilaya, b.o_commune AS commune, b.d_maj AS maj,
                   CASE WHEN l_lat IS NOT NULL AND b.c_lat IS NOT NULL THEN round((6371 * 2 * asin(sqrt(
                        sin(radians(b.c_lat - l_lat) / 2) ^ 2 + cos(radians(l_lat)) * cos(radians(b.c_lat)) * sin(radians(b.c_lon - l_lon) / 2) ^ 2)))::numeric, 1) END AS dist
            FROM (
                SELECT k.id, k.reseau, k.libelle, f.libelle AS f_libelle, o.nom AS o_nom, o.telephone AS o_tel, o.adresse AS o_adresse,
                       o.wilaya_code AS o_wilaya, o.commune AS o_commune, cc.latitude AS c_lat, cc.longitude AS c_lon,
                       r.exclure_psychotropes, r.exclure_sensibles, r.plafond_boites, r.reserve_boites, r.recherches_jour, r.recherches_propre AS limite_propre,
                       d.officine_id AS d_officine, d.quantite AS d_quantite, d.stock_minimum AS d_min, d.maj_le AS d_maj
                FROM jsonb_to_recordset(v_cands) k(id uuid, reseau text, libelle text)
                JOIN officine f ON f.id = k.id AND f.resiliee_le IS NULL
                JOIN LATERAL cloud_reseau_reglage(k.id, k.reseau) r ON r.actif
                LEFT JOIN reseau_officine o ON o.officine_id = k.id
                LEFT JOIN ref_commune cc ON cc.id = o.commune_id AND cc.wilaya_code = o.wilaya_code
                LEFT JOIN reseau_disponibilite d ON d.officine_id = k.id AND d.cle = v_cle
                WHERE cloud_entraide_charte_signee(k.id)
                  AND (v_type IS NULL OR (v_type = 'commune' AND o.commune_id = v_lieu::integer) OR (v_type = 'daira' AND cc.daira_id = v_lieu::integer)
                       OR (v_type = 'wilaya' AND o.wilaya_code = v_lieu))
            ) b
            CROSS JOIN LATERAL (SELECT CASE
                WHEN (b.exclure_psychotropes AND v_psy) OR (b.exclure_sensibles AND v_sens) THEN 'exclu'
                WHEN p_quantite > coalesce(b.plafond_boites, g.plafond_defaut) THEN 'plafond'
                WHEN b.recherches_jour IS NOT NULL
                     AND coalesce((v_lus ->> (b.id::text || '|' || CASE WHEN b.limite_propre THEN b.reseau
                                                                        WHEN b.reseau LIKE 'entraide:%' THEN 'sous_reseaux' ELSE 'zone' END))::int, 0) >= b.recherches_jour THEN 'limite'
                WHEN greatest(coalesce(b.d_quantite, 0) - coalesce(b.reserve_boites, b.d_min, 2), 0) >= p_quantite THEN 'disponible'
                ELSE 'indisponible' END AS res) e
        ) x;

        v_vues := v_vues || ARRAY(SELECT (r ->> 'id')::uuid FROM jsonb_array_elements(v_eval) r);
        -- Journal : une ligne par officine dont le stock du produit a été lu (comme 062)
        v_journal := v_journal || coalesce((SELECT jsonb_agg(jsonb_build_object('id', r ->> 'id', 'reseau', r ->> 'reseau', 'res', r ->> 'res'))
                                            FROM jsonb_array_elements(v_eval) r WHERE (r ->> 'stock')::boolean), '[]'::jsonb);
        v_res := v_res || coalesce((SELECT jsonb_agg(r || jsonb_build_object('rang', (n ->> 'rang')::int, 'niveau', n ->> 'niveau'))
                                    FROM jsonb_array_elements(v_eval) r WHERE r ->> 'res' = 'disponible'), '[]'::jsonb);
        FOR v_k IN SELECT DISTINCT r ->> 'reseau' FROM jsonb_array_elements(v_eval) r WHERE r ->> 'res' = 'limite' LOOP
            PERFORM cloud_reseau_limite_prevenir(v_off, ARRAY(SELECT (r ->> 'id')::uuid FROM jsonb_array_elements(v_eval) r
                                                              WHERE r ->> 'res' = 'limite' AND r ->> 'reseau' = v_k), v_k);
        END LOOP;
    END LOOP;

    -- ---- Journal en UNE instruction : ligne « recherche » de la cascade (si un niveau hors groupe a tourné) + officines interrogées + refus ----
    IF v_marque OR jsonb_array_length(v_journal) > 0 THEN
        v_prod := cloud_reseau_journal_produit(v_cle);
        INSERT INTO reseau_consultation_detail (officine_cherche, officine_consultee, recherche_id, entraide, produit, quantite, niveau, resultat)
        SELECT v_off, v_off, v_rech, NULL, v_prod, p_quantite, 8, 7 WHERE v_marque
        UNION ALL
        SELECT v_off, (j ->> 'id')::uuid, v_rech, k.entraide, v_prod, p_quantite, k.niveau, cloud_reseau_journal_resultat(j ->> 'res')
        FROM jsonb_array_elements(v_journal) j CROSS JOIN LATERAL cloud_reseau_journal_niveau(j ->> 'reseau') k;
    END IF;

    -- ---- Résultats : ordre des niveaux, puis la plus proche, 20 au plus (réglage de l'éditeur) ----
    RETURN QUERY
    SELECT 'ok'::text, r ->> 'niveau', r ->> 'reseau', r ->> 'libelle', NULL::text, r ->> 'nom', r ->> 'tel', r ->> 'adresse', r ->> 'wilaya',
           r ->> 'commune', (r ->> 'dist')::numeric, r ->> 'res', (r ->> 'qte')::int, (r ->> 'per')::date, (r ->> 'maj')::timestamptz, v_rech
    FROM jsonb_array_elements(v_res) r
    ORDER BY (r ->> 'rang')::int, (r ->> 'dist')::numeric NULLS LAST, r ->> 'nom'
    LIMIT coalesce(g.resultats_max, 20);
    RETURN QUERY
    SELECT 'saute'::text, s ->> 'niveau', s ->> 'reseau', s ->> 'libelle', s ->> 'raison', NULL::text, NULL::text, NULL::text, NULL::text,
           NULL::text, NULL::numeric, NULL::text, NULL::int, NULL::date, NULL::timestamptz, v_rech
    FROM jsonb_array_elements(v_saut) WITH ORDINALITY s0(s, i) ORDER BY s0.i;
    IF jsonb_array_length(v_res) = 0 THEN
        RETURN QUERY SELECT 'vide'::text, NULL::text, NULL::text, NULL::text, NULL::text, NULL::text, NULL::text, NULL::text, NULL::text,
                            NULL::text, NULL::numeric, NULL::text, NULL::int, NULL::date, NULL::timestamptz, v_rech;
    END IF;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 6. État de RS4 (066) : « prêt » = charte signée ----
CREATE OR REPLACE FUNCTION cloud_poste_reseau_rs4_etat(p_certificat text)
RETURNS TABLE (actif boolean, reseau text, libelle text, pret boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
-- Script 076 : « prêt » = charte signée ; le partage du stock de l'officine qui cherche n'est plus exigé
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_charte boolean;
BEGIN
    IF NOT cloud_reseau_rs4_active() THEN
        RETURN QUERY SELECT false, NULL::text, NULL::text, false;
        RETURN;
    END IF;
    v_charte := cloud_entraide_charte_signee(v_off);
    RETURN QUERY
    SELECT true, NULL::text, NULL::text, false
    UNION ALL
    SELECT true, 'defaut:' || p.niveau, p.libelle, v_charte
    FROM cloud_reseau_defaut_proposes(v_off) p
    JOIN reseau_defaut_adhesion a ON a.officine_id = v_off AND a.niveau = p.niveau AND a.code = p.code
    UNION ALL
    SELECT true, 'entraide:' || e.id::text, e.intitule, v_charte
    FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
    WHERE m.officine_id = v_off;
END $$;

-- ---- 7. Droits : les fonctions redéfinies gardent les leurs (CREATE OR REPLACE) ; les nouvelles ----
REVOKE ALL ON FUNCTION cloud_reseau_membre_d_un_reseau(uuid), cloud_poste_reseau_appartenance(text) FROM PUBLIC;
DO $droits$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN
        GRANT EXECUTE ON FUNCTION cloud_poste_reseau_appartenance(text) TO pharma_cloud_api;
    END IF;
END $droits$;
