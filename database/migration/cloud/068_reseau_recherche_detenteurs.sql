-- =====================================================================
-- 068 -- Réseaux d'officines : recherche tenue en charge (question du titulaire du 2026-11-30 : 13 000 officines)
--   Constat : cloud_poste_reseau_zone (062, 066) et cloud_poste_reseau_cascade (067) évaluaient TOUTES les officines membres d'un niveau
--   (réglage effectif, charte, limite propre : plusieurs appels par officine), même celles qui n'ont pas le produit ; au niveau national,
--   des milliers d'officines par recherche.
--   Correction : seules les officines qui DÉTIENNENT le produit (résumé reseau_disponibilite, index sur la clé produit) sont évaluées.
--   Résultat inchangé : une officine sans le produit répondait « pas disponible », n'était pas inscrite au journal (aucun stock lu) et n'est
--   jamais rendue. Exception gardée : produit psychotrope ou sensible dans la recherche réseau par réseau : toutes les officines sont
--   évaluées, pour le statut produit_exclu (« toutes les officines du réseau l'excluent »).
--   Présélection en une requête, depuis les détenteurs (index sur la clé produit) : partage actif (exception, sinon catégorie), lieu préféré,
--   les plus proches d'abord, au plus 10 fois le nombre de résultats rendus (200 par défaut) par niveau ; l'évaluation détaillée (réglage
--   effectif, charte, plafond, réserve, limite propre) ne porte que sur eux. La cascade s'arrête dès que le nombre de résultats est atteint.
--   Recherche réseau par réseau : plan calculé à chaque appel (plan_cache_mode), le plan générique repartait des membres du réseau.
--   Mesures (base jetable, 13 000 officines, 6,5 millions de lignes de stock, PC de développement, 2026-11-30) : cascade 21 ms (produit
--   courant) et 10 ms (produit détenu par toutes) contre 1 136 et 1 920 ms ; réseau national seul 64 ms et 247 ms contre 871 et 1 551 ms ;
--   110 à 120 cascades par seconde sous 16 à 64 clients simultanés, sans échec.
--   Aucune table ni droit ne change. Prérequis : 067. Retour : retour/068_…_retour.sql. Idempotent.
--   Gardes de rejeu ajoutées aux scripts 066 et 067 : rejouer ces scripts ensuite ne ramène pas les anciennes définitions.
--   Script 069 : ces deux fonctions sont redéfinies (journal reseau_consultation_detail) ; gardes de rejeu ajoutées ici.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid)') IS NULL THEN
        RAISE EXCEPTION 'Script 067 absent : le passer avant 068. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Recherche dans UN réseau (062, 066) ----
-- Garde de rejeu (script 069) : fonction redéfinie par le script 069 (journal reseau_consultation_detail) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_zone' AND prosrc LIKE '%Script 069%') THEN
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
BEGIN
    -- Script 068 : seules les officines qui détiennent le produit sont évaluées ; psychotrope ou produit sensible : toutes (statut produit_exclu)
    SELECT * INTO g FROM reseau_rs4_reglage x WHERE x.id = 1;
    IF NOT coalesce(g.active, false) THEN
        statut := 'indisponible_rs4'; RETURN NEXT; RETURN;
    END IF;
    IF p_reseau ~ '^defaut:(national|region|wilaya|daira|commune)$' THEN
        v_cercle := 'zone'; v_niveau := substr(p_reseau, 8);
        IF NOT EXISTS (SELECT 1 FROM reseau_defaut_adhesion a WHERE a.officine_id = v_off AND a.niveau = v_niveau) THEN
            statut := 'reseau_inconnu'; RETURN NEXT; RETURN;
        END IF;
    ELSIF p_reseau ~ '^entraide:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$' THEN
        v_cercle := 'sous_reseaux'; v_entraide := substr(p_reseau, 10)::uuid;
        IF NOT EXISTS (SELECT 1 FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
                       WHERE m.reseau_id = v_entraide AND m.officine_id = v_off) THEN
            statut := 'reseau_inconnu'; RETURN NEXT; RETURN;
        END IF;
    ELSE
        statut := 'reseau_inconnu'; RETURN NEXT; RETURN;
    END IF;
    IF NOT cloud_reseau_actif(v_off, p_reseau) THEN
        statut := 'non_adherent'; RETURN NEXT; RETURN;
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

    -- Recherches comptées l'une après l'autre pour une même officine qui cherche (limites justes même en parallèle)
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_consultation:' || v_off::text, 0));
    SELECT count(*) FILTER (WHERE c.le >= v_debut), count(*) FILTER (WHERE c.le > now() - interval '1 minute') INTO v_jour, v_min
    FROM reseau_consultation c WHERE c.officine_cherche = v_off AND c.cercle IN ('zone', 'sous_reseaux') AND c.resultat = 'recherche' AND c.le >= least(v_debut, now() - interval '1 minute');
    SELECT count(DISTINCT c.quantite_demandee), coalesce(bool_or(c.quantite_demandee = p_quantite), false) INTO v_essais, v_deja
    FROM reseau_consultation c WHERE c.officine_cherche = v_off AND c.reseau = p_reseau AND c.cle = v_cle AND c.resultat = 'recherche' AND c.le >= v_debut;
    -- Refus : une ligne « refus » est notée (la détection des abus la voit) ; aucune donnée n'est lue
    IF v_jour >= g.limite_jour OR v_min >= g.limite_minute OR (NOT v_deja AND v_essais >= g.essais_quantites) THEN
        INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, recherche_id)
        VALUES (v_off, v_off, v_cercle, v_cle, p_quantite,
                CASE WHEN v_jour >= g.limite_jour THEN 'limite' WHEN v_min >= g.limite_minute THEN 'rafale' ELSE 'essais' END, p_reseau, v_rech);
        statut := CASE WHEN v_jour >= g.limite_jour THEN 'limite' WHEN v_min >= g.limite_minute THEN 'rafale' ELSE 'essais' END;
        PERFORM cloud_reseau_limite_prevenir(v_off, ARRAY(SELECT DISTINCT c.officine_consultee FROM reseau_consultation c
            WHERE c.officine_cherche = v_off AND c.reseau = p_reseau AND c.le >= v_debut AND c.officine_consultee <> v_off), p_reseau);
        RETURN NEXT; RETURN;
    END IF;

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
            WHEN b.recherches_jour IS NOT NULL AND (SELECT count(*) FROM reseau_consultation c
                   WHERE c.officine_cherche = v_off AND c.officine_consultee = b.id AND c.cercle = v_cercle
                     AND (c.reseau = p_reseau OR NOT b.limite_propre)
                     AND c.le >= v_debut AND c.resultat IN ('disponible', 'indisponible')) >= b.recherches_jour THEN 'limite'
            WHEN greatest(coalesce(b.d_quantite, 0) - coalesce(b.reserve_boites, b.d_min, 2), 0) >= p_quantite THEN 'disponible'
            ELSE 'indisponible' END AS res) e
    ) x;
    SELECT count(*), count(*) FILTER (WHERE r ->> 'res' = 'exclu') INTO v_cand, v_excl FROM jsonb_array_elements(v_eval) r;

    -- Journal : UNE instruction (ligne de l'officine qui cherche + une ligne par officine dont le stock du produit a été lu)
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, recherche_id)
    SELECT v_off, v_off, v_cercle, v_cle, p_quantite, 'recherche', p_reseau, v_rech
    UNION ALL
    SELECT v_off, (r ->> 'id')::uuid, v_cercle, v_cle, p_quantite, r ->> 'res', p_reseau, v_rech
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

-- ---- 2. Recherche en cascade (067) ----
-- Garde de rejeu (script 069) : fonction redéfinie par le script 069 (journal reseau_consultation_detail) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_cascade' AND prosrc LIKE '%Script 069%') THEN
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
BEGIN
    -- Script 068 : hors groupe, seules les officines qui détiennent le produit sont évaluées (une officine sans le produit ne peut pas répondre « oui »)
    recherche_id := v_rech;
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
        IF NOT EXISTS (SELECT 1 FROM reseau_consultation c WHERE c.officine_cherche = v_off AND c.recherche_id = p_precedente) THEN
            statut := 'precedente_inconnue'; RETURN NEXT; RETURN;
        END IF;
        SELECT coalesce(array_agg(DISTINCT c.officine_consultee), ARRAY[]::uuid[]) INTO v_vues FROM reseau_consultation c
        WHERE c.officine_cherche = v_off AND c.recherche_id = p_precedente AND c.officine_consultee <> v_off;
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

    -- ---- Niveau 1 : groupe du titulaire ----
    IF EXISTS (SELECT 1 FROM reseau_cercle r WHERE r.officine_id = v_off AND r.cercle = 'groupe' AND r.actif) THEN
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
                WHEN gc.recherches_jour IS NOT NULL AND (SELECT count(*) FROM reseau_consultation c
                       WHERE c.officine_cherche = v_off AND c.officine_consultee = gc.officine_id AND c.cercle = 'groupe'
                         AND c.le >= v_debut AND c.resultat IN ('quantite', 'disponible', 'indisponible')) >= gc.recherches_jour THEN 'limite'
                WHEN gc.niveau = 'quantite' THEN 'quantite'
                WHEN u.util >= p_quantite THEN 'disponible' ELSE 'indisponible' END AS res) e
            WHERE NOT (y.id = ANY (v_vues))
              AND (v_type IS NULL OR (v_type = 'commune' AND o.commune_id = v_lieu::integer) OR (v_type = 'daira' AND cc.daira_id = v_lieu::integer)
                   OR (v_type = 'wilaya' AND o.wilaya_code = v_lieu))
        ) x;
        v_vues := v_vues || ARRAY(SELECT (r ->> 'id')::uuid FROM jsonb_array_elements(v_eval) r);
        v_journal := v_journal || coalesce((SELECT jsonb_agg(jsonb_build_object('id', r ->> 'id', 'cercle', 'groupe', 'reseau', 'groupe', 'res', r ->> 'res'))
                                            FROM jsonb_array_elements(v_eval) r), '[]'::jsonb);
        v_res := v_res || coalesce((SELECT jsonb_agg(r || jsonb_build_object('rang', 1, 'niveau', 'groupe', 'reseau', 'groupe', 'libelle', 'Groupe du titulaire'))
                                    FROM jsonb_array_elements(v_eval) r
                                    WHERE r ->> 'res' = 'disponible' OR (r ->> 'res' = 'quantite' AND coalesce((r ->> 'qte')::int, 0) > 0)), '[]'::jsonb);
    ELSIF EXISTS (SELECT 1 FROM cloud_reseau_groupe_officines(v_off)) THEN
        v_saut := v_saut || jsonb_build_object('niveau', 'groupe', 'reseau', 'groupe', 'libelle', 'Groupe du titulaire', 'raison', 'non_adherent');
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
                                      WHEN NOT cloud_reseau_actif(v_off, 'entraide:' || e.id::text) THEN 'non_adherent'
                                      WHEN cloud_reseau_suspendu(v_off, 'entraide:' || e.id::text) THEN 'suspendu' END) ORDER BY e.intitule, e.id)
            FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL WHERE m.officine_id = v_off));
    END IF;
    -- Réseaux par défaut (rangs 3 à 7)
    v_niveaux := v_niveaux || coalesce((
        SELECT jsonb_agg(jsonb_build_object('rang', l.rang, 'niveau', l.niv, 'reseaux', jsonb_build_array(jsonb_build_object(
                   'reseau', 'defaut:' || l.niv, 'libelle', coalesce(p.libelle, l.lib),
                   'raison', CASE WHEN a.officine_id IS NULL THEN 'non_membre'
                                  WHEN v_hors IS NOT NULL THEN v_hors
                                  WHEN NOT cloud_reseau_actif(v_off, 'defaut:' || l.niv) THEN 'non_adherent'
                                  WHEN cloud_reseau_suspendu(v_off, 'defaut:' || l.niv) THEN 'suspendu' END))) ORDER BY l.rang)
        FROM (VALUES (3, 'commune', 'Commune'), (4, 'daira', 'Daïra'), (5, 'wilaya', 'Wilaya'), (6, 'region', 'Région'), (7, 'national', 'Réseau national')) l(rang, niv, lib)
        LEFT JOIN reseau_defaut_adhesion a ON a.officine_id = v_off AND a.niveau = l.niv
        LEFT JOIN cloud_reseau_defaut_proposes(v_off) p ON p.niveau = l.niv AND p.code = a.code), '[]'::jsonb);
    v_prets := ARRAY(SELECT r ->> 'reseau' FROM jsonb_array_elements(v_niveaux) x, jsonb_array_elements(x -> 'reseaux') r WHERE r ->> 'raison' IS NULL);

    -- ---- Limites : la cascade = une recherche hors groupe ----
    IF cardinality(v_prets) > 0 THEN
        SELECT count(*) FILTER (WHERE c.le >= v_debut), count(*) FILTER (WHERE c.le > now() - interval '1 minute') INTO v_jour, v_min
        FROM reseau_consultation c WHERE c.officine_cherche = v_off AND c.cercle IN ('zone', 'sous_reseaux') AND c.resultat = 'recherche'
          AND c.le >= least(v_debut, now() - interval '1 minute');
        SELECT count(DISTINCT c.quantite_demandee), coalesce(bool_or(c.quantite_demandee = p_quantite), false) INTO v_essais, v_deja
        FROM reseau_consultation c WHERE c.officine_cherche = v_off AND c.cle = v_cle AND c.resultat = 'recherche' AND c.le >= v_debut;
        v_hors := CASE WHEN v_jour >= g.limite_jour THEN 'limite' WHEN v_min >= g.limite_minute THEN 'rafale'
                       WHEN NOT v_deja AND v_essais >= g.essais_quantites THEN 'essais' END;
        IF v_hors IS NOT NULL THEN
            -- Refus : une ligne par réseau prêt (vue par la détection des abus), aucune donnée lue ; titulaires prévenus comme en 062
            v_journal := v_journal || coalesce((SELECT jsonb_agg(jsonb_build_object('id', v_off::text, 'reseau', k,
                                                    'cercle', CASE WHEN k LIKE 'entraide:%' THEN 'sous_reseaux' ELSE 'zone' END, 'res', v_hors))
                                                FROM unnest(v_prets) k), '[]'::jsonb);
            FOREACH v_k IN ARRAY v_prets LOOP
                PERFORM cloud_reseau_limite_prevenir(v_off, ARRAY(SELECT DISTINCT c.officine_consultee FROM reseau_consultation c
                    WHERE c.officine_cherche = v_off AND c.reseau = v_k AND c.le >= v_debut AND c.officine_consultee <> v_off), v_k);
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
                WHEN b.recherches_jour IS NOT NULL AND (SELECT count(*) FROM reseau_consultation c
                       WHERE c.officine_cherche = v_off AND c.officine_consultee = b.id
                         AND c.cercle = CASE WHEN b.reseau LIKE 'entraide:%' THEN 'sous_reseaux' ELSE 'zone' END
                         AND (c.reseau = b.reseau OR NOT b.limite_propre)
                         AND c.le >= v_debut AND c.resultat IN ('disponible', 'indisponible')) >= b.recherches_jour THEN 'limite'
                WHEN greatest(coalesce(b.d_quantite, 0) - coalesce(b.reserve_boites, b.d_min, 2), 0) >= p_quantite THEN 'disponible'
                ELSE 'indisponible' END AS res) e
        ) x;

        v_vues := v_vues || ARRAY(SELECT (r ->> 'id')::uuid FROM jsonb_array_elements(v_eval) r);
        -- Journal : une ligne par officine dont le stock du produit a été lu (comme 062)
        v_journal := v_journal || coalesce((SELECT jsonb_agg(jsonb_build_object('id', r ->> 'id', 'reseau', r ->> 'reseau', 'res', r ->> 'res',
                                                'cercle', CASE WHEN r ->> 'reseau' LIKE 'entraide:%' THEN 'sous_reseaux' ELSE 'zone' END))
                                            FROM jsonb_array_elements(v_eval) r WHERE (r ->> 'stock')::boolean), '[]'::jsonb);
        v_res := v_res || coalesce((SELECT jsonb_agg(r || jsonb_build_object('rang', (n ->> 'rang')::int, 'niveau', n ->> 'niveau'))
                                    FROM jsonb_array_elements(v_eval) r WHERE r ->> 'res' = 'disponible'), '[]'::jsonb);
        FOR v_k IN SELECT DISTINCT r ->> 'reseau' FROM jsonb_array_elements(v_eval) r WHERE r ->> 'res' = 'limite' LOOP
            PERFORM cloud_reseau_limite_prevenir(v_off, ARRAY(SELECT (r ->> 'id')::uuid FROM jsonb_array_elements(v_eval) r
                                                              WHERE r ->> 'res' = 'limite' AND r ->> 'reseau' = v_k), v_k);
        END LOOP;
    END LOOP;

    -- ---- Journal en UNE instruction : ligne « recherche » de la cascade (si un niveau hors groupe a tourné) + officines interrogées + refus ----
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, recherche_id)
    SELECT v_off, v_off, 'zone', v_cle, p_quantite, 'recherche', NULL, v_rech WHERE v_marque
    UNION ALL
    SELECT v_off, (j ->> 'id')::uuid, j ->> 'cercle', v_cle, p_quantite, j ->> 'res', j ->> 'reseau', v_rech FROM jsonb_array_elements(v_journal) j;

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

-- Droits inchangés (062, 067) : rien pour PUBLIC, API des postes seulement
REVOKE ALL ON FUNCTION cloud_poste_reseau_zone(text, text, text, text, integer), cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_reseau_zone(text, text, text, text, integer), cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid) TO pharma_cloud_api;