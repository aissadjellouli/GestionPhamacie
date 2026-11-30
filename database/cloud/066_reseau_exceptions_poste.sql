-- =====================================================================
-- 066 -- Réseaux d'officines : exceptions de réglage par réseau, liste de tous les réseaux et départ depuis le poste
--   (décision du titulaire du 2026-11-29, « go réseaux sur poste »).
--   * Exceptions : le réglage par catégorie (miroir reseau_adhesion, résumé reseau_cercle : groupe, réseaux d'entraide, réseaux par défaut)
--     reste la valeur par défaut. Le miroir reseau_exception (script local 192, copié par la synchronisation ; 002 régénéré) porte, pour UN
--     réseau (« defaut:<niveau> » ou « entraide:<uuid> »), les seules valeurs qui diffèrent : actif, psychotropes, sensibles, plafond,
--     réserve, recherches par jour ; une valeur vide = celle de la catégorie. Résumé hors cloisonnement reseau_exception_cercle (comme
--     reseau_cercle, script 046) tenu par déclencheur : valeurs hors bornes ignorées, clé de réseau contrôlée.
--   * cloud_reseau_reglage(officine, réseau) : réglage EFFECTIF (exception, sinon catégorie) ; cloud_reseau_actif(officine, réseau).
--   * Intégration dans les recherches : cloud_poste_reseau_zone (062) applique, pour chaque officine interrogée, l'exception du réseau
--     concerné (actif, exclusions, plafond, réserve, limite de recherches) ; la limite de recherches d'une exception se compte réseau par
--     réseau ; cloud_poste_reseau_rs4_etat (062) donne « prêt » selon l'exception ; les faits vérifiables (cloud_reseau_faits de 062,
--     cloud_reseau_faits_plainte de 059) jugent la réciprocité selon le réglage effectif (jamais un signalement injuste). Le groupe du
--     titulaire (046/060) n'a pas d'exception : sa recherche ne change pas.
--   * cloud_poste_reseau_liste(certificat) : TOUS les réseaux de l'officine, pour le tableau du poste : les cinq réseaux par défaut
--     (rejoints ou non, avec la raison quand l'adhésion est impossible) et les réseaux d'entraide dont elle est membre. Lecture seule ;
--     intitulés et comptes seulement, jamais un nom de membre. (Le 061 reste : charte, groupe, totaux.)
--   * cloud_poste_reseau_quitter(certificat, réseau, auteur) : l'officine quitte un réseau depuis le poste, avec EXACTEMENT les règles des
--     écrans du titulaire : réseau par défaut = retrait de l'adhésion (047) ; réseau d'entraide = départ, votes visant le partant annulés,
--     dissolution s'il ne reste qu'un membre actif, demandes ouvertes conclues sans lui (049, 058, 059). Le poste a vérifié le droit
--     « reseau.regler » et le mot de passe de l'employé ; le central ne reçoit que son numéro (auteur) pour son journal : « depuis le
--     poste, employé n° X » (aucun nom). Statuts : ok (dissous ; libellé du réseau quitté, pour le message au titulaire),
--     reseau (clé invalide), auteur, non_membre.
--   Rôle pharma_cloud_api : cloud_poste_reseau_liste et cloud_poste_reseau_quitter seulement ; le reste n'a aucun droit direct.
--   Prérequis : 062, 059 et le miroir reseau_exception (002 régénéré après le script local 192). Retour : retour/066_…_retour.sql. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_rs4_reglage') IS NULL THEN
        RAISE EXCEPTION 'Script 062 absent : le passer avant 066. Rien n''a été modifié.';
    END IF;
    IF to_regclass('public.reseau_exception') IS NULL THEN
        RAISE EXCEPTION 'Miroir reseau_exception absent : repasser 002_tables_miroir.sql (régénéré après le script local 192) avant 066. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Résumé des exceptions (hors cloisonnement, aucun droit direct) ----
CREATE TABLE IF NOT EXISTS reseau_exception_cercle (
    officine_id          uuid NOT NULL REFERENCES officine (id),
    reseau               text NOT NULL,
    actif                boolean,
    exclure_psychotropes boolean,
    exclure_sensibles    boolean,
    plafond_boites       integer,
    reserve_boites       integer,
    recherches_jour      integer,
    maj_le               timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (officine_id, reseau),
    CONSTRAINT ck_reseau_exception_cercle_reseau CHECK (reseau ~ '^(entraide:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|defaut:(national|region|wilaya|daira|commune))$')
);
COMMENT ON TABLE reseau_exception_cercle IS 'Réseau d''officines (script 066) : exception de réglage d''un réseau par officine, copie du miroir reseau_exception lisible par les fonctions de recherche ; valeur vide = réglage de la catégorie (reseau_cercle) ; aucun droit direct.';

DO $droits$
BEGIN
    ALTER TABLE reseau_exception_cercle ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON reseau_exception_cercle FROM PUBLIC;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN REVOKE ALL ON reseau_exception_cercle FROM pharma_cloud_api; END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN REVOKE ALL ON reseau_exception_cercle FROM pharma_cloud_ecrans; END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN REVOKE ALL ON reseau_exception_cercle FROM pharma_cloud_etat; END IF;
END $droits$;

-- Tenue du résumé par déclencheur sur le miroir (valeurs hors bornes ignorées : le central ne se fie pas au poste)
CREATE OR REPLACE FUNCTION cloud_reseau_exception_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        DELETE FROM reseau_exception_cercle WHERE officine_id = OLD.officine_id AND reseau = OLD.reseau;
        RETURN NULL;
    END IF;
    -- Ligne absente de l'officine (chargement complet) ou clé invalide : plus d'exception pour ce réseau
    IF NEW.sync_absente_le IS NOT NULL OR NEW.reseau IS NULL
       OR NEW.reseau !~ '^(entraide:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|defaut:(national|region|wilaya|daira|commune))$' THEN
        DELETE FROM reseau_exception_cercle WHERE officine_id = NEW.officine_id AND reseau = NEW.reseau;
    ELSE
        INSERT INTO reseau_exception_cercle (officine_id, reseau, actif, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour, maj_le)
        VALUES (NEW.officine_id, NEW.reseau, NEW.actif, NEW.exclure_psychotropes, NEW.exclure_sensibles,
                CASE WHEN NEW.plafond_boites BETWEEN 1 AND 20 THEN NEW.plafond_boites END,
                CASE WHEN NEW.reserve_boites BETWEEN 0 AND 999 THEN NEW.reserve_boites END,
                CASE WHEN NEW.recherches_jour BETWEEN 1 AND 500 THEN NEW.recherches_jour END, now())
        ON CONFLICT (officine_id, reseau) DO UPDATE SET actif = EXCLUDED.actif, exclure_psychotropes = EXCLUDED.exclure_psychotropes,
            exclure_sensibles = EXCLUDED.exclure_sensibles, plafond_boites = EXCLUDED.plafond_boites, reserve_boites = EXCLUDED.reserve_boites,
            recherches_jour = EXCLUDED.recherches_jour, maj_le = now();
    END IF;
    RETURN NULL;
END $$;

DROP TRIGGER IF EXISTS trg_reseau_exception ON reseau_exception;
CREATE TRIGGER trg_reseau_exception AFTER INSERT OR UPDATE OR DELETE ON reseau_exception FOR EACH ROW EXECUTE FUNCTION cloud_reseau_exception_change();

-- Remplissage initial (miroirs lus officine par officine : RLS forcée)
DO $remplissage$
DECLARE o uuid;
BEGIN
    FOR o IN SELECT id FROM officine LOOP
        PERFORM set_config('app.officine_id', o::text, true);
        INSERT INTO reseau_exception_cercle (officine_id, reseau, actif, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
        SELECT x.officine_id, x.reseau, x.actif, x.exclure_psychotropes, x.exclure_sensibles,
               CASE WHEN x.plafond_boites BETWEEN 1 AND 20 THEN x.plafond_boites END,
               CASE WHEN x.reserve_boites BETWEEN 0 AND 999 THEN x.reserve_boites END,
               CASE WHEN x.recherches_jour BETWEEN 1 AND 500 THEN x.recherches_jour END
        FROM reseau_exception x
        WHERE x.officine_id = o AND x.sync_absente_le IS NULL
          AND x.reseau ~ '^(entraide:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|defaut:(national|region|wilaya|daira|commune))$'
        ON CONFLICT (officine_id, reseau) DO NOTHING;
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
END $remplissage$;

-- ---- 2. Réglage effectif d'un réseau : l'exception, sinon la catégorie ----
-- Aucune ligne si la catégorie n'a pas de réglage (réseau inconnu, officine jamais synchronisée) : le réseau est alors inactif.
-- recherches_propre : la limite de recherches vient de l'exception (comptée réseau par réseau) et non de la catégorie (comptée par catégorie).
CREATE OR REPLACE FUNCTION cloud_reseau_reglage(p_officine uuid, p_reseau text)
RETURNS TABLE (actif boolean, niveau text, exclure_psychotropes boolean, exclure_sensibles boolean, plafond_boites integer, reserve_boites integer,
               recherches_jour integer, recherches_propre boolean)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce(e.actif, c.actif), c.niveau, coalesce(e.exclure_psychotropes, c.exclure_psychotropes),
           coalesce(e.exclure_sensibles, c.exclure_sensibles), coalesce(e.plafond_boites, c.plafond_boites),
           coalesce(e.reserve_boites, c.reserve_boites), coalesce(e.recherches_jour, c.recherches_jour), e.recherches_jour IS NOT NULL
    FROM reseau_cercle c
    LEFT JOIN reseau_exception_cercle e ON e.officine_id = c.officine_id AND e.reseau = p_reseau
    WHERE c.officine_id = p_officine
      AND c.cercle = CASE WHEN p_reseau = 'groupe' THEN 'groupe' WHEN p_reseau LIKE 'entraide:%' THEN 'sous_reseaux' WHEN p_reseau LIKE 'defaut:%' THEN 'zone' END
$$;

CREATE OR REPLACE FUNCTION cloud_reseau_actif(p_officine uuid, p_reseau text) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce((SELECT r.actif FROM cloud_reseau_reglage(p_officine, p_reseau) r), false)
$$;

-- ---- 3. Recherche dans un réseau (062) : l'exception du réseau concerné s'applique à chaque officine ----
-- Garde de rejeu (script 068) : cloud_poste_reseau_zone redéfinie par le script 068 (seules les officines qui détiennent le produit) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_zone' AND prosrc LIKE '%Script 068%') THEN
        RAISE NOTICE 'cloud_poste_reseau_zone : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_zone(p_certificat text, p_reseau text, p_num_enregistrement text, p_code_barre text, p_quantite int)
RETURNS TABLE (statut text, nom text, telephone text, adresse text, wilaya_code text, commune text, zone text, distance_km numeric,
               resultat text, maj_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_cle text := cloud_reseau_cle(p_num_enregistrement, p_code_barre);
        g reseau_rs4_reglage;
        v_cercle text; v_niveau text; v_entraide uuid;
        v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
        v_psy boolean := false; v_sens boolean := false; v_rech uuid := gen_random_uuid();
        v_jour int; v_min int; v_essais int; v_deja boolean; v_cand int; v_excl int; v_eval jsonb;
        s_commune integer; s_wilaya text; s_daira integer; s_region text; s_lat numeric; s_lon numeric;
BEGIN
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
            FROM (
                SELECT a2.officine_id AS id FROM reseau_defaut_adhesion a1
                JOIN reseau_defaut_adhesion a2 ON a2.niveau = a1.niveau AND a2.code = a1.code AND a2.officine_id <> a1.officine_id
                WHERE v_cercle = 'zone' AND a1.officine_id = v_off AND a1.niveau = v_niveau
                UNION
                SELECT m2.officine_id FROM reseau_entraide_membre m2
                WHERE v_cercle = 'sous_reseaux' AND m2.reseau_id = v_entraide AND m2.officine_id <> v_off
            ) cand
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

-- ---- 4. État de RS4 (062) : « prêt » selon le réglage effectif de chaque réseau ----
-- Garde de rejeu (script 076) : fonction redéfinie par le script 076 (appartenance au réseau seule) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_rs4_etat' AND prosrc LIKE '%Script 076%') THEN
        RAISE NOTICE 'cloud_poste_reseau_rs4_etat : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_rs4_etat(p_certificat text)
RETURNS TABLE (actif boolean, reseau text, libelle text, pret boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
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
    SELECT true, 'defaut:' || p.niveau, p.libelle, v_charte AND cloud_reseau_actif(v_off, 'defaut:' || p.niveau)
    FROM cloud_reseau_defaut_proposes(v_off) p
    JOIN reseau_defaut_adhesion a ON a.officine_id = v_off AND a.niveau = p.niveau AND a.code = p.code
    UNION ALL
    SELECT true, 'entraide:' || e.id::text, e.intitule, v_charte AND cloud_reseau_actif(v_off, 'entraide:' || e.id::text)
    FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
    WHERE m.officine_id = v_off;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 5. Faits vérifiables (062, 059) : la réciprocité se juge sur le réglage effectif du réseau ----
-- Garde de rejeu (script 069) : fonction redéfinie par le script 069 (journal reseau_consultation_detail) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_faits' AND prosrc LIKE '%Script 069%') THEN
        RAISE NOTICE 'cloud_reseau_faits : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_faits(p_officine uuid, p_reseau text, OUT jours_limite integer, OUT essais_max integer, OUT sans_reciprocite integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
        v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
        v_l date; v_e date; v_s date;
BEGIN
    SELECT max(r.jusqu_au) FILTER (WHERE r.regle = 'limites'), max(r.jusqu_au) FILTER (WHERE r.regle = 'essais_quantites'),
           max(r.jusqu_au) FILTER (WHERE r.regle = 'sans_reciprocite')
    INTO v_l, v_e, v_s FROM reseau_fait_retenu r WHERE r.reseau = p_reseau AND r.officine_id = p_officine;
    SELECT count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date) INTO jours_limite FROM reseau_consultation c
    WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.resultat = 'limite' AND c.le > now() - interval '30 days'
      AND (c.le AT TIME ZONE 'Africa/Algiers')::date > coalesce(v_l, date '0001-01-01');
    essais_max := 0;
    IF v_e IS NULL OR v_e < v_jour THEN
        SELECT coalesce(max(q), 0) INTO essais_max FROM (
            SELECT count(DISTINCT c.quantite_demandee) q FROM reseau_consultation c
            WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.le >= v_debut
            GROUP BY c.officine_consultee, c.cle) x;
    END IF;
    sans_reciprocite := 0;
    IF (v_s IS NULL OR v_s < v_jour) AND NOT cloud_reseau_actif(p_officine, p_reseau) THEN
        SELECT count(*) INTO sans_reciprocite FROM reseau_consultation c
        WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.le >= v_debut;
    END IF;
END $$;
$def$;
    END IF;
END $rejeu$;

-- V1 (plaintes) : faits RÉELS et NEUFS (059), réciprocité selon le réglage effectif du réseau
-- Garde de rejeu (script 069) : fonction redéfinie par le script 069 (journal reseau_consultation_detail) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_faits_plainte' AND prosrc LIKE '%Script 069%') THEN
        RAISE NOTICE 'cloud_reseau_faits_plainte : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_faits_plainte(p_officine uuid, p_reseau text, OUT reel_limites integer, OUT neuf_limites integer,
    OUT reel_essais integer, OUT neuf_essais integer, OUT reel_sans integer, OUT neuf_sans integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_l date; v_e date; v_s date; v_ouvert boolean;
BEGIN
    SELECT max(r.jusqu_au) FILTER (WHERE r.regle = 'limites'), max(r.jusqu_au) FILTER (WHERE r.regle = 'essais_quantites'),
           max(r.jusqu_au) FILTER (WHERE r.regle = 'sans_reciprocite')
    INTO v_l, v_e, v_s FROM reseau_fait_retenu r WHERE r.reseau = p_reseau AND r.officine_id = p_officine;
    v_l := coalesce(v_l, date '0001-01-01'); v_e := coalesce(v_e, date '0001-01-01'); v_s := coalesce(v_s, date '0001-01-01');
    SELECT count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date),
           count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date) FILTER (WHERE (c.le AT TIME ZONE 'Africa/Algiers')::date > v_l)
    INTO reel_limites, neuf_limites FROM reseau_consultation c
    WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.resultat = 'limite' AND c.le > now() - interval '30 days';
    SELECT coalesce(max(q), 0), coalesce(max(qn), 0) INTO reel_essais, neuf_essais FROM (
        SELECT count(DISTINCT c.quantite_demandee) q,
               CASE WHEN (c.le AT TIME ZONE 'Africa/Algiers')::date > v_e THEN count(DISTINCT c.quantite_demandee) ELSE 0 END qn
        FROM reseau_consultation c
        WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.le > now() - interval '30 days'
        GROUP BY c.officine_consultee, c.cle, (c.le AT TIME ZONE 'Africa/Algiers')::date) x;
    v_ouvert := cloud_reseau_actif(p_officine, p_reseau);
    reel_sans := 0; neuf_sans := 0;
    IF NOT v_ouvert THEN
        SELECT count(*), count(*) FILTER (WHERE (c.le AT TIME ZONE 'Africa/Algiers')::date > v_s) INTO reel_sans, neuf_sans FROM reseau_consultation c
        WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.le > now() - interval '30 days';
    END IF;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 6. Tous les réseaux de l'officine, pour le tableau du poste ----
-- genre « defaut » : les cinq réseaux par défaut (reseau « defaut:<niveau> »), rejoint ou non ; indisponible : motif quand l'adhésion est
-- impossible (wilaya, commune, daira_a_confirmer : cloud_reseau_defaut_proposes). genre « entraide » : réseaux dont l'officine est
-- membre (50 au plus), reseau « entraide:<uuid> », visibilité, membres actifs, demandes d'entrée et votes en attente (comme le 061).
-- Intitulés et comptes seulement : jamais un nom de membre.
CREATE OR REPLACE FUNCTION cloud_poste_reseau_liste(p_certificat text)
RETURNS TABLE (reseau text, genre text, niveau text, libelle text, visibilite text, rejoint boolean, membres integer, demandes integer,
               votes integer, indisponible text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
    SELECT 'defaut:' || p.niveau, 'defaut'::text, p.niveau, p.libelle, NULL::text, a.officine_id IS NOT NULL,
           CASE WHEN a.officine_id IS NOT NULL THEN
               (SELECT count(*)::int FROM reseau_defaut_adhesion b JOIN officine o ON o.id = b.officine_id AND o.resiliee_le IS NULL
                WHERE b.niveau = a.niveau AND b.code = a.code) END,
           NULL::int, NULL::int, p.motif
    FROM cloud_reseau_defaut_proposes(v_off) p
    LEFT JOIN reseau_defaut_adhesion a ON a.officine_id = v_off AND a.niveau = p.niveau
    UNION ALL
    SELECT * FROM (
        SELECT 'entraide:' || e.id::text, 'entraide'::text, NULL::text, e.intitule, e.visibilite, true,
               cloud_entraide_membres_actifs(e.id),
               (SELECT count(*)::int FROM reseau_entraide_demande d
                 WHERE d.reseau_id = e.id AND d.statut = 'ouverte' AND d.expire_le > now() AND d.officine_id <> v_off
                   AND NOT EXISTS (SELECT 1 FROM reseau_entraide_reponse p WHERE p.demande_id = d.id AND p.officine_id = v_off)),
               (SELECT count(*)::int FROM reseau_vote t
                 WHERE t.entraide_id = e.id AND t.statut = 'ouvert' AND t.echeance > now() AND t.vise_officine IS DISTINCT FROM v_off
                   AND NOT EXISTS (SELECT 1 FROM reseau_vote_votant w WHERE w.vote_id = t.id AND w.officine_id = v_off)),
               NULL::text
        FROM reseau_entraide_membre m
        JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
        WHERE m.officine_id = v_off
        ORDER BY lower(e.intitule), e.id
        LIMIT 50
    ) x;
END $$;

-- ---- 7. Quitter un réseau depuis le poste : les règles des écrans du titulaire ----
CREATE OR REPLACE FUNCTION cloud_poste_reseau_quitter(p_certificat text, p_reseau text, p_auteur bigint)
RETURNS TABLE (statut text, dissous boolean, libelle text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_niveau text; v_reseau uuid; a reseau_defaut_adhesion; v_dissous boolean; d bigint; v_libelle text;
BEGIN
    IF p_auteur IS NULL OR p_auteur < 1 THEN
        RETURN QUERY SELECT 'auteur'::text, false, NULL::text; RETURN;
    END IF;
    IF p_reseau ~ '^defaut:(national|region|wilaya|daira|commune)$' THEN
        v_niveau := substr(p_reseau, 8);
        -- Même verrou que l'adhésion et le départ des écrans du titulaire (047)
        PERFORM pg_advisory_xact_lock(hashtextextended('reseau_officine:' || v_off::text, 0));
        SELECT * INTO a FROM reseau_defaut_adhesion x WHERE x.officine_id = v_off AND x.niveau = v_niveau;
        IF a.officine_id IS NULL THEN
            RETURN QUERY SELECT 'non_membre'::text, false, NULL::text; RETURN;
        END IF;
        SELECT p.libelle INTO v_libelle FROM cloud_reseau_defaut_proposes(v_off) p WHERE p.niveau = v_niveau;
        DELETE FROM reseau_defaut_adhesion x WHERE x.officine_id = v_off AND x.niveau = v_niveau;
        PERFORM cloud_journaliser(v_off, NULL, 'reseau_defaut_depart_poste',
            format('départ du réseau par défaut %s (%s) depuis le poste, employé n° %s', v_niveau, a.code, p_auteur));
        RETURN QUERY SELECT 'ok'::text, false, v_libelle; RETURN;
    ELSIF p_reseau ~ '^entraide:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$' THEN
        v_reseau := substr(p_reseau, 10)::uuid;
        -- Même verrou que le départ des écrans du titulaire (058)
        PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
        IF NOT EXISTS (SELECT 1 FROM reseau_entraide e JOIN reseau_entraide_membre m ON m.reseau_id = e.id AND m.officine_id = v_off
                       WHERE e.id = v_reseau AND e.dissous_le IS NULL) THEN
            RETURN QUERY SELECT 'non_membre'::text, false, NULL::text; RETURN;
        END IF;
        SELECT e.intitule INTO v_libelle FROM reseau_entraide e WHERE e.id = v_reseau;
        DELETE FROM reseau_entraide_membre m WHERE m.reseau_id = v_reseau AND m.officine_id = v_off;
        UPDATE reseau_vote z SET statut = 'annule', clos_le = now() WHERE z.entraide_id = v_reseau AND z.vise_officine = v_off AND z.statut = 'ouvert';
        PERFORM cloud_journaliser(v_off, NULL, 'entraide_depart_poste',
            format('départ du réseau d''entraide %s depuis le poste, employé n° %s', left(v_reseau::text, 8), p_auteur));
        v_dissous := cloud_entraide_dissoudre_si_seul(v_reseau);
        IF NOT v_dissous THEN
            -- Le membre parti ne compte plus : une demande peut alors être acceptée par tous les membres restants
            FOR d IN SELECT x.id FROM reseau_entraide_demande x WHERE x.reseau_id = v_reseau AND x.statut = 'ouverte' ORDER BY x.id LOOP
                PERFORM cloud_entraide_conclure(d);
            END LOOP;
        END IF;
        RETURN QUERY SELECT 'ok'::text, v_dissous, v_libelle; RETURN;
    END IF;
    RETURN QUERY SELECT 'reseau'::text, false, NULL::text;
END $$;

-- ---- 8. Droits : rien pour PUBLIC ; l'API centrale n'exécute que la liste et le départ du poste ----
REVOKE ALL ON FUNCTION cloud_reseau_exception_change(), cloud_reseau_reglage(uuid, text), cloud_reseau_actif(uuid, text),
    cloud_poste_reseau_liste(text), cloud_poste_reseau_quitter(text, text, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_reseau_liste(text), cloud_poste_reseau_quitter(text, text, bigint) TO pharma_cloud_api;
COMMENT ON FUNCTION cloud_poste_reseau_liste(text) IS 'Tous les réseaux de l''officine du certificat, pour le poste (script 066) : lecture seule, intitulés et comptes seulement, aucun nom de membre.';
COMMENT ON FUNCTION cloud_poste_reseau_quitter(text, text, bigint) IS 'Départ d''un réseau depuis le poste (script 066) : mêmes règles que les écrans du titulaire (047, 058, 059) ; l''auteur (numéro d''employé du poste) ne sert qu''au journal.';
