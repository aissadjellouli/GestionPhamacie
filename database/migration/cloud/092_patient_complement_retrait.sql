-- =====================================================================
-- 092 -- Tracodex Qarib, étape « Ordonnance et réservation », lot C4 (suite) : complément des lignes manquantes, minuteurs, retrait par code
--   (« go vague 2 » du titulaire, 2026-12-04 ; plan docs/taches/2026-12-01-application-patient/plan-p1-p2.md, § 5.3 ; décisions T6 à T10, T12, D3 à D9).
--   * Cascade du complément (D7) : fonction SŒUR de la cascade des réseaux, sans toucher à cloud_poste_reseau_cascade (067, 068, 069, 076). Règles REPRISES :
--     clé produit commune cloud_reseau_cle (045) et résumé de stock reseau_disponibilite (index sur la clé, 068) ; réserve de boîtes jamais annoncées
--     (réserve de l'officine, sinon stock minimum du produit, sinon 2 : même formule que 062/066) ; exclusion des produits psychotropes ou sensibles ;
--     niveaux commune → daïra → wilaya et distance entre centres de communes (067) ; réseaux d'appartenance du pharmacien 1 (groupe du titulaire, réseau par
--     défaut adhéré, réseau d'entraide non dissous : 076) ; officine silencieuse écartée (seuil de 080, appliqué par cloud_patient_officine_adherente). Règles propres à Qarib : officine ADHÉRENTE à
--     « ordonnance et réservation » (charte Qarib exigée acceptée, clé Qarib en service, D8 et D14) ; stock diminué des mises de côté virtuelles actives.
--     NON reprises (À VÉRIFIER avec le titulaire) : plafond de boîtes, limites par jour et par minute, détection des abus et journal reseau_consultation_detail
--     (une consultation faite pour un patient ne compte pas contre l'officine du pharmacien 1 et ne doit pas déclencher la détection d'abus) ; le partage
--     de stock du réseau (cercle actif) et la charte des réseaux ne sont pas exigés : l'accord Qarib de l'officine tient lieu de consentement.
--   * Ordre de la cascade centrale (T7) : choix 2 puis choix 3 du patient (s'ils ont du stock), puis l'officine la plus proche (commune, daïra, wilaya, à
--     couverture égale la plus proche ; plus de lignes couvertes d'abord dans un même niveau) ; JAMAIS hors de la wilaya de l'officine 1 sans l'accord du
--     patient (demandé au patient, 30 minutes, sinon « voir au comptoir » : Q7). Complément partiel accepté (Q9) : le reste suit la cascade UNE seule fois.
--   * Minuteurs (D2) : cloud_patient_minuteurs() (appelée chaque minute par l'API centrale, lot C6) : 30 min d'ouverture du choix courant, 15 min de
--     proposition, 30 min de réponse du patient, 30 min de confirmation, 3 refus, expiration des réservations, effacement des photos à 7 jours.
--   * Retrait : cloud_poste_patient_retrait_ouvrir (code saisi ou scanné : HMAC, usage unique, lié à l'officine, essais faux comptés) et _consommer
--     (idempotent). Après un retrait, toutes les photos du dossier sont effacées.
--   * cloud_patient_purger : conservation (dossiers clos, refus comptés hors période ou après clôture, sanctions échues, files accusées).
--   Aucune donnée existante modifiée. Retour : retour/092_patient_complement_retrait_retour.sql. Prérequis : 091. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.patient_dossier') IS NULL OR to_regprocedure('public.cloud_patient_choix_suivant(uuid)') IS NULL
       OR to_regprocedure('public.cloud_patient_dossier_resume(uuid)') IS NULL OR to_regprocedure('public.cloud_poste_patient_designer_lignes(text,uuid,jsonb,bigint)') IS NULL THEN
        RAISE EXCEPTION 'Script 091 exigé avant 092. Rien n''a été modifié.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_cascade' AND prosrc LIKE '%Script 069%')
       OR to_regprocedure('public.cloud_reseau_membre_d_un_reseau(uuid)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 067 à 076 (cascade des réseaux) exigés avant 092. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Réseaux d'appartenance d'une officine (076 : groupe du titulaire, réseau par défaut adhéré, réseau d'entraide non dissous) ----
-- Une ligne par (officine du même réseau, réseau) ; interne
CREATE OR REPLACE FUNCTION cloud_patient_reseaux_communs(p_officine uuid) RETURNS TABLE (officine_id uuid, reseau text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT g, 'groupe' FROM cloud_reseau_groupe_officines(p_officine) g
    UNION ALL
    SELECT b.officine_id, 'defaut:' || b.niveau FROM reseau_defaut_adhesion a
        JOIN reseau_defaut_adhesion b ON b.niveau = a.niveau AND b.code = a.code AND b.officine_id <> a.officine_id
    WHERE a.officine_id = p_officine
    UNION ALL
    SELECT m2.officine_id, 'entraide:' || m1.reseau_id::text FROM reseau_entraide_membre m1
        JOIN reseau_entraide e ON e.id = m1.reseau_id AND e.dissous_le IS NULL
        JOIN reseau_entraide_membre m2 ON m2.reseau_id = m1.reseau_id AND m2.officine_id <> m1.officine_id
    WHERE m1.officine_id = p_officine
$$;
COMMENT ON FUNCTION cloud_patient_reseaux_communs(uuid) IS 'Tracodex Qarib (script 092) : officines qui partagent au moins un réseau avec l''officine donnée (groupe du titulaire, réseau par défaut adhéré au même niveau et code, réseau d''entraide non dissous : mêmes réseaux que le script 076) ; interne.';

-- ---- 2. Stock utilisable pour Qarib ----
-- Réserve de boîtes de l'officine pour Qarib (miroir patient_reglage, cloisonné : l'officine est posée le temps de la lecture) ; vide si non renseignée
CREATE OR REPLACE FUNCTION cloud_patient_reserve_boites(p_officine uuid) RETURNS integer
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_prec text := current_setting('app.officine_id', true); v_res integer;
BEGIN
    PERFORM set_config('app.officine_id', p_officine::text, true);
    SELECT r.reserve_boites INTO v_res FROM patient_reglage r WHERE r.officine_id = p_officine AND r.id = 1 AND r.sync_absente_le IS NULL;
    PERFORM set_config('app.officine_id', coalesce(v_prec, ''), true);
    RETURN v_res;
END $$;

-- Boîtes annonçables : stock du résumé - réserve (réserve Qarib, sinon stock minimum du produit, sinon 2) - mises de côté virtuelles actives ; 0 pour un produit
-- psychotrope ou sensible
CREATE OR REPLACE FUNCTION cloud_patient_dispo(p_officine uuid, p_cle text, p_reserve integer) RETURNS integer
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce((SELECT CASE WHEN d.psychotrope OR d.sensible THEN 0
                       ELSE greatest(coalesce(d.quantite, 0) - coalesce(p_reserve, d.stock_minimum, 2)
                                     - coalesce((SELECT sum(rl.quantite) FROM patient_reservation_ligne rl JOIN patient_reservation r ON r.id = rl.reservation_id
                                                 WHERE r.officine_id = p_officine AND r.etat = 'active' AND rl.cle = p_cle), 0), 0) END
                     FROM reseau_disponibilite d WHERE d.officine_id = p_officine AND d.cle = p_cle), 0)
$$;
COMMENT ON FUNCTION cloud_patient_dispo(uuid, text, integer) IS 'Tracodex Qarib (script 092) : boîtes annonçables d''une officine pour une clé produit (stock du résumé réseau, moins la réserve, moins les mises de côté virtuelles actives) ; 0 pour un produit psychotrope ou sensible.';

-- ---- 3. Candidats au complément ----
-- p_mode : 'cascade' (ordre de la cascade centrale : choix 2 et 3 du patient, puis le plus proche) ou 'proposables' (ce que le pharmacien 1 peut proposer :
-- choix 2 et 3 du patient + officines de SES réseaux). Lignes à compléter : celles du dossier à l'état « manquant » (avec clé). Sont écartées : l'officine du
-- pharmacien 1, les officines déjà sollicitées pour ce dossier, les non adhérentes, les silencieuses, celles sans stock annonçable d'au moins une ligne.
-- Une ligne par candidat, déjà ordonnée (colonne ordre). hors_wilaya : hors de la wilaya de l'officine du pharmacien 1.
CREATE OR REPLACE FUNCTION cloud_patient_complement_candidats(p_dossier uuid, p_mode text DEFAULT 'cascade')
RETURNS TABLE (ordre integer, officine_id uuid, rang_choix smallint, est_choix_patient boolean, reseau text, niveau text, hors_wilaya boolean, distance_km numeric,
               lignes smallint[], nb_lignes integer, couvre_tout boolean)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE
    d patient_dossier; v_off1 uuid; s_wil text; s_com integer; s_dai integer; s_lat numeric; s_lon numeric; v_nb integer; r record; v_lig smallint[]; v_acc jsonb := '[]'::jsonb;
    v_reserve integer; v_resultats integer := 0; v_evalues integer := 0;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier;
    IF NOT FOUND OR p_mode NOT IN ('cascade', 'proposables') THEN RETURN; END IF;
    SELECT j.officine_id INTO v_off1 FROM patient_jugement j WHERE j.dossier_id = p_dossier AND j.decision = 'conforme' ORDER BY j.id DESC LIMIT 1;
    SELECT count(*) INTO v_nb FROM patient_dossier_ligne l WHERE l.dossier_id = p_dossier AND l.etat = 'manquant' AND l.cle IS NOT NULL;
    IF v_off1 IS NULL OR v_nb = 0 THEN RETURN; END IF;
    SELECT o.wilaya_code, c.id, c.daira_id, c.latitude, c.longitude INTO s_wil, s_com, s_dai, s_lat, s_lon
    FROM reseau_officine o LEFT JOIN ref_commune c ON c.id = o.commune_id AND c.wilaya_code = o.wilaya_code WHERE o.officine_id = v_off1;

    -- Présélection : choix du patient (toujours) + détenteurs d'au moins une ligne (cascade) ou officines des réseaux du pharmacien 1 (proposables) ;
    -- niveau et distance depuis l'officine du pharmacien 1 ; les plus proches d'abord, au plus 150 hors choix du patient
    FOR r IN
        WITH pre AS (
            SELECT ch.officine_id, ch.rang AS rang_choix, NULL::text AS reseau FROM patient_dossier_choix ch
            WHERE ch.dossier_id = p_dossier AND ch.officine_id <> v_off1
            UNION ALL
            SELECT x.officine_id, NULL::smallint, x.reseau FROM (
                SELECT dd.officine_id, NULL::text AS reseau FROM reseau_disponibilite dd
                WHERE p_mode = 'cascade' AND dd.officine_id <> v_off1 AND NOT dd.psychotrope AND NOT dd.sensible
                  AND EXISTS (SELECT 1 FROM patient_dossier_ligne l WHERE l.dossier_id = p_dossier AND l.etat = 'manquant' AND l.cle = dd.cle AND dd.quantite >= l.quantite)
                  AND NOT EXISTS (SELECT 1 FROM patient_dossier_choix ch WHERE ch.dossier_id = p_dossier AND ch.officine_id = dd.officine_id)
                GROUP BY dd.officine_id
                UNION ALL
                SELECT rc.officine_id, string_agg(DISTINCT rc.reseau, ',' ORDER BY rc.reseau) FROM cloud_patient_reseaux_communs(v_off1) rc
                WHERE p_mode = 'proposables' AND NOT EXISTS (SELECT 1 FROM patient_dossier_choix ch WHERE ch.dossier_id = p_dossier AND ch.officine_id = rc.officine_id)
                GROUP BY rc.officine_id) x
        ), loc AS (
            SELECT p.officine_id, p.rang_choix, p.reseau, o.wilaya_code AS wil,
                   CASE WHEN o.commune_id IS NOT NULL AND o.commune_id = s_com THEN 1 WHEN c.daira_id IS NOT NULL AND c.daira_id = s_dai THEN 2
                        WHEN o.wilaya_code IS NOT NULL AND o.wilaya_code = s_wil THEN 3 ELSE 4 END AS niv,
                   CASE WHEN s_lat IS NOT NULL AND c.latitude IS NOT NULL THEN round((6371 * 2 * asin(sqrt(
                        sin(radians(c.latitude - s_lat) / 2) ^ 2 + cos(radians(s_lat)) * cos(radians(c.latitude)) * sin(radians((c.longitude - s_lon)) / 2) ^ 2)))::numeric, 1) END AS dist
            FROM pre p JOIN officine f ON f.id = p.officine_id AND f.resiliee_le IS NULL
            LEFT JOIN reseau_officine o ON o.officine_id = p.officine_id LEFT JOIN ref_commune c ON c.id = o.commune_id AND c.wilaya_code = o.wilaya_code
            WHERE NOT EXISTS (SELECT 1 FROM patient_complement k WHERE k.dossier_id = p_dossier AND k.officine_id = p.officine_id)
        )
        SELECT l.* FROM loc l ORDER BY (l.rang_choix IS NULL), l.rang_choix, l.niv, l.dist NULLS LAST, l.officine_id
    LOOP
        EXIT WHEN r.rang_choix IS NULL AND (v_resultats >= 150 OR v_evalues >= 400);
        IF r.rang_choix IS NULL THEN v_evalues := v_evalues + 1; END IF;
        IF NOT cloud_patient_officine_adherente(r.officine_id) THEN CONTINUE; END IF;
        v_reserve := cloud_patient_reserve_boites(r.officine_id);
        SELECT array_agg(l.ligne ORDER BY l.ligne) INTO v_lig FROM patient_dossier_ligne l
        WHERE l.dossier_id = p_dossier AND l.etat = 'manquant' AND l.cle IS NOT NULL AND cloud_patient_dispo(r.officine_id, l.cle, v_reserve) >= l.quantite;
        IF v_lig IS NULL THEN CONTINUE; END IF;
        v_resultats := v_resultats + 1;
        v_acc := v_acc || jsonb_build_object('officine_id', r.officine_id, 'rang_choix', r.rang_choix, 'reseau', r.reseau,
            'niveau', CASE r.niv WHEN 1 THEN 'commune' WHEN 2 THEN 'daira' WHEN 3 THEN 'wilaya' ELSE 'hors_wilaya' END, 'niv', r.niv, 'hors_wilaya', r.niv = 4 OR r.wil IS DISTINCT FROM s_wil,
            'distance_km', r.dist, 'lignes', to_jsonb(v_lig), 'nb_lignes', cardinality(v_lig), 'couvre_tout', cardinality(v_lig) = v_nb);
    END LOOP;

    RETURN QUERY
        SELECT (row_number() OVER (ORDER BY (x.rang_choix IS NULL), x.rang_choix, x.niv, x.nb_lignes DESC, x.distance_km NULLS LAST, x.officine_id))::integer,
               x.officine_id, x.rang_choix, x.rang_choix IS NOT NULL, x.reseau, x.niveau, x.hors_wilaya, x.distance_km,
               ARRAY(SELECT jsonb_array_elements_text(x.lignes))::smallint[], x.nb_lignes, x.couvre_tout
        FROM jsonb_to_recordset(v_acc) AS x(officine_id uuid, rang_choix smallint, reseau text, niveau text, niv integer, hors_wilaya boolean, distance_km numeric,
                                            lignes jsonb, nb_lignes integer, couvre_tout boolean)
        ORDER BY 1;
END $$;
COMMENT ON FUNCTION cloud_patient_complement_candidats(uuid, text) IS 'Tracodex Qarib (script 092) : candidats au complément d''un dossier (D7, D8) ; mode cascade (choix 2 et 3 du patient, puis le plus proche : commune, daïra, wilaya, hors wilaya) ou proposables (choix du patient + officines des réseaux du pharmacien 1) ; interne.';

-- ---- 4. Création d'une sollicitation de complément et fin du complément (internes) ----
-- Sollicite une officine pour les lignes p_lignes. Accord du patient requis si : l'officine proposée par le pharmacien n'est pas un choix du patient
-- (« proposition ») ou si elle est hors wilaya sans accord déjà donné (« hors_wilaya » : l'accord couvre aussi la proposition). Sinon : confirmation de l'officine.
CREATE OR REPLACE FUNCTION cloud_patient_complement_creer(p_dossier uuid, p_officine uuid, p_origine text, p_lignes smallint[], p_hors_wilaya boolean, p_employe bigint)
RETURNS TABLE (complement_id bigint, etat_complement text, accord_requis text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE g patient_reglage_editeur; d patient_dossier; v_rang smallint; v_acc text; v_et text; v_ech timestamptz; v_id bigint; v_choix boolean; v_dossier_etat text;
BEGIN
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    v_choix := EXISTS (SELECT 1 FROM patient_dossier_choix c WHERE c.dossier_id = p_dossier AND c.officine_id = p_officine);
    v_acc := CASE WHEN p_hors_wilaya AND NOT v_choix AND NOT d.wilaya_ok_hors THEN 'hors_wilaya'
                  WHEN p_origine = 'pharmacien' AND NOT v_choix THEN 'proposition' END;
    v_et := CASE WHEN v_acc IS NULL THEN 'en_confirmation' ELSE 'attente_patient' END;
    v_ech := now() + make_interval(mins => CASE WHEN v_acc IS NULL THEN g.delai_confirmation_minutes ELSE g.delai_accord_minutes END);
    SELECT coalesce(max(k.rang), 0) + 1 INTO v_rang FROM patient_complement k WHERE k.dossier_id = p_dossier;
    INSERT INTO patient_complement (dossier_id, rang, tour, officine_id, origine, etat, accord_requis, hors_wilaya, echeance, employe_id)
    VALUES (p_dossier, v_rang, greatest(d.tour_complement, 1), p_officine, p_origine, v_et, v_acc, p_hors_wilaya, v_ech, p_employe) RETURNING id INTO v_id;
    INSERT INTO patient_complement_ligne (complement_id, ligne) SELECT v_id, x FROM unnest(p_lignes) x;
    v_dossier_etat := CASE WHEN v_acc IS NULL THEN 'complement_en_confirmation' ELSE 'complement_en_attente_patient' END;
    UPDATE patient_dossier SET etat = v_dossier_etat, echeance = v_ech, tour_complement = greatest(tour_complement, 1) WHERE id = p_dossier;
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
    RETURN QUERY SELECT v_id, v_et, v_acc;
END $$;

-- Fin du complément : plus de candidat (lignes « manquant_partout », ou « a_voir_comptoir » si une officine a déjà refusé ou n'a pas répondu) ou voir au comptoir
-- (3e refus, accord hors wilaya refusé ou sans réponse). Le dossier passe à « reserve_partiel » : le patient est prévenu.
CREATE OR REPLACE FUNCTION cloud_patient_complement_finir(p_dossier uuid, p_raison text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d patient_dossier; v_refus boolean; v_etat_ligne text; v_exp timestamptz;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    v_refus := EXISTS (SELECT 1 FROM patient_complement k WHERE k.dossier_id = p_dossier AND k.etat IN ('refuse', 'sans_reponse', 'refuse_patient'));
    v_etat_ligne := CASE WHEN p_raison = 'voir_comptoir' OR v_refus THEN 'a_voir_comptoir' ELSE 'manquant_partout' END;
    UPDATE patient_dossier_ligne SET etat = v_etat_ligne WHERE dossier_id = p_dossier AND etat = 'manquant';
    UPDATE patient_complement SET etat = 'annule', accord_requis = NULL, repondue_le = now() WHERE dossier_id = p_dossier AND etat IN ('attente_patient', 'en_confirmation');
    SELECT max(r.expire_le) INTO v_exp FROM patient_reservation r WHERE r.dossier_id = p_dossier AND r.etat = 'active';
    UPDATE patient_dossier SET etat = 'reserve_partiel', echeance = coalesce(v_exp, now() + interval '1 day') WHERE id = p_dossier;
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'message',
        jsonb_build_object('code', CASE WHEN v_etat_ligne = 'manquant_partout' THEN 'complement_manquant_partout' ELSE 'complement_voir_comptoir' END, 'dossier', p_dossier));
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
    RETURN v_etat_ligne;
END $$;

-- Cascade centrale (T7) : sollicite le meilleur candidat suivant. Retour : candidat, accord_hors_wilaya (le patient doit donner son accord), fin, etat.
CREATE OR REPLACE FUNCTION cloud_patient_cascade_suivant(p_dossier uuid) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d patient_dossier; c record; v_id bigint;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    IF NOT FOUND OR d.etat NOT IN ('complement_en_proposition', 'complement_en_attente_patient', 'complement_en_confirmation', 'reserve_partiel') THEN RETURN 'etat'; END IF;
    IF d.tour_complement = 0 THEN UPDATE patient_dossier SET tour_complement = 1 WHERE id = p_dossier; END IF;
    -- 1. Premier candidat utilisable sans accord : choix du patient, ou dans la wilaya, ou hors wilaya avec l'accord déjà donné
    SELECT * INTO c FROM cloud_patient_complement_candidats(p_dossier, 'cascade') x
    WHERE NOT x.hors_wilaya OR x.est_choix_patient OR d.wilaya_ok_hors ORDER BY x.ordre LIMIT 1;
    IF c.officine_id IS NOT NULL THEN
        PERFORM cloud_patient_complement_creer(p_dossier, c.officine_id, CASE WHEN c.est_choix_patient THEN 'choix_patient' ELSE 'cascade' END, c.lignes, c.hors_wilaya, NULL);
        RETURN 'candidat';
    END IF;
    -- 2. Seulement hors wilaya : l'accord du patient est demandé UNE fois par dossier (Q7)
    IF NOT EXISTS (SELECT 1 FROM patient_complement k WHERE k.dossier_id = p_dossier AND k.hors_wilaya) THEN
        SELECT * INTO c FROM cloud_patient_complement_candidats(p_dossier, 'cascade') x WHERE x.hors_wilaya AND NOT x.est_choix_patient ORDER BY x.ordre LIMIT 1;
        IF c.officine_id IS NOT NULL THEN
            PERFORM cloud_patient_complement_creer(p_dossier, c.officine_id, 'cascade', c.lignes, true, NULL);
            RETURN 'accord_hors_wilaya';
        END IF;
    END IF;
    PERFORM cloud_patient_complement_finir(p_dossier, 'aucun');
    RETURN 'fin';
END $$;

-- ---- 5. Postes : proposition du pharmacien 1, détail, réponse de l'officine du complément ----
-- Officines que le pharmacien 1 peut proposer : choix 2 et 3 du patient (mis en avant) et officines de SES réseaux, adhérentes, avec du stock pour au moins une ligne.
-- Wilaya rendue avec son code ET son nom.
CREATE OR REPLACE FUNCTION cloud_poste_patient_officines_proposables(p_certificat text, p_dossier uuid)
RETURNS TABLE (officine_id uuid, nom text, adresse text, commune text, wilaya_code text, wilaya_nom text, distance_km numeric, est_choix_patient boolean, rang_choix smallint,
               reseau text, nb_lignes integer, couvre_tout boolean, hors_wilaya boolean, lignes smallint[])
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); d patient_dossier;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier;
    IF NOT FOUND OR d.etat <> 'complement_en_proposition'
       OR NOT EXISTS (SELECT 1 FROM patient_jugement j WHERE j.dossier_id = p_dossier AND j.officine_id = v_off AND j.decision = 'conforme') THEN
        RETURN;
    END IF;
    RETURN QUERY
        SELECT k.officine_id, coalesce(o.nom, f.libelle), o.adresse, o.commune, o.wilaya_code, w.nom, k.distance_km, k.est_choix_patient, k.rang_choix, k.reseau, k.nb_lignes,
               k.couvre_tout, k.hors_wilaya, k.lignes
        FROM cloud_patient_complement_candidats(p_dossier, 'proposables') k JOIN officine f ON f.id = k.officine_id
        LEFT JOIN reseau_officine o ON o.officine_id = k.officine_id LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
        ORDER BY k.ordre;
END $$;

-- Le pharmacien 1 propose une officine (T6). Statuts : ok (état du complément : attente_patient ou en_confirmation), format, inconnu, etat, candidat (officine non proposable).
CREATE OR REPLACE FUNCTION cloud_poste_patient_proposer(p_certificat text, p_dossier uuid, p_officine uuid, p_employe bigint)
RETURNS TABLE (statut text, etat_complement text, accord_requis text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); d patient_dossier; c record; k record;
BEGIN
    IF p_employe IS NULL OR p_officine IS NULL THEN RETURN QUERY SELECT 'format'::text, NULL::text, NULL::text; RETURN; END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    IF NOT FOUND OR NOT EXISTS (SELECT 1 FROM patient_jugement j WHERE j.dossier_id = p_dossier AND j.officine_id = v_off AND j.decision = 'conforme') THEN
        RETURN QUERY SELECT 'inconnu'::text, NULL::text, NULL::text; RETURN;
    END IF;
    IF d.etat <> 'complement_en_proposition' THEN RETURN QUERY SELECT 'etat'::text, NULL::text, NULL::text; RETURN; END IF;
    SELECT * INTO c FROM cloud_patient_complement_candidats(p_dossier, 'proposables') x WHERE x.officine_id = p_officine;
    IF c.officine_id IS NULL THEN RETURN QUERY SELECT 'candidat'::text, NULL::text, NULL::text; RETURN; END IF;
    SELECT * INTO k FROM cloud_patient_complement_creer(p_dossier, p_officine, CASE WHEN c.est_choix_patient THEN 'choix_patient' ELSE 'pharmacien' END, c.lignes, c.hors_wilaya, p_employe);
    RETURN QUERY SELECT 'ok'::text, k.etat_complement, k.accord_requis;
END $$;

-- Détail d'un complément à confirmer : lignes manquantes identifiées (clé commune et libellé de l'ordonnance) et PRÉNOM seulement ; jamais la photo (T9)
CREATE OR REPLACE FUNCTION cloud_poste_patient_complement_detail(p_certificat text, p_complement bigint)
RETURNS TABLE (statut text, libelle_patient text, prenom text, echeance timestamptz, ligne smallint, libelle text, quantite integer, cle text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); k patient_complement; d patient_dossier;
BEGIN
    SELECT * INTO k FROM patient_complement x WHERE x.id = p_complement AND x.officine_id = v_off;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::text, NULL::integer, NULL::text; RETURN; END IF;
    IF k.etat <> 'en_confirmation' THEN RETURN QUERY SELECT 'etat'::text, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::text, NULL::integer, NULL::text; RETURN; END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = k.dossier_id;
    RETURN QUERY SELECT 'ok'::text, cloud_patient_libelle(d.pseudonyme, v_off), d.prenom, k.echeance, l.ligne, l.libelle, l.quantite, l.cle
        FROM patient_complement_ligne cl JOIN patient_dossier_ligne l ON l.dossier_id = k.dossier_id AND l.ligne = cl.ligne WHERE cl.complement_id = k.id ORDER BY l.ligne;
END $$;

-- Réponse de l'officine du complément (T8) : p_confirme vrai avec p_lignes = tableau JSON [{ligne, produit_id, prix}] des lignes qu'elle met de côté (au moins une,
-- parmi celles demandées) ; faux avec un motif (rupture, ferme, autre). Après confirmation : code 2 envoyé au patient avec les prix de CETTE officine ; le reste suit la
-- cascade une seule fois (Q9). Un refus ou un silence compte : au 3e (réglable), « voir au comptoir ». Statuts : ok, format, inconnu, etat, ligne, prix, psychotrope.
-- Garde de rejeu (revue du 2026-12-14) : définition remplacée par le script central 137 (Qarib sans prix, psychotrope reconnu par sa
-- classe) ; rejouer ce script après 137 ne la ramène pas en arrière (marqueur : « Script 137 » dans la définition).
DO $rejeu137$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_poste_patient_complement_repondre(text,bigint,boolean,text,jsonb,bigint)')) LIKE '%Script 137%' THEN
        RAISE NOTICE 'cloud_poste_patient_complement_repondre : définition plus récente (script 137) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_patient_complement_repondre(p_certificat text, p_complement bigint, p_confirme boolean, p_motif text, p_lignes jsonb, p_employe bigint)
RETURNS TABLE (statut text, etat_dossier text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE
    v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g patient_reglage_editeur; k patient_complement; d patient_dossier; l jsonb; v_code record; v_res uuid; v_delai integer;
    v_ligne smallint; v_prod bigint; v_prix numeric; v_cle text; v_psy boolean; v_restant integer; v_etat text; v_arr smallint[] := ARRAY[]::smallint[];
BEGIN
    IF p_employe IS NULL OR p_confirme IS NULL OR (NOT p_confirme AND (p_motif IS NULL OR p_motif NOT IN ('rupture', 'ferme', 'autre')))
       OR (p_confirme AND (p_motif IS NOT NULL OR p_lignes IS NULL OR jsonb_typeof(p_lignes) <> 'array' OR jsonb_array_length(p_lignes) NOT BETWEEN 1 AND 30)) THEN
        RETURN QUERY SELECT 'format'::text, NULL::text; RETURN;
    END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT * INTO k FROM patient_complement x WHERE x.id = p_complement AND x.officine_id = v_off FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text, NULL::text; RETURN; END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = k.dossier_id FOR UPDATE;
    IF k.etat <> 'en_confirmation' OR d.etat <> 'complement_en_confirmation' THEN RETURN QUERY SELECT 'etat'::text, d.etat; RETURN; END IF;

    IF NOT p_confirme THEN
        UPDATE patient_complement SET etat = 'refuse', motif_refus = p_motif, repondue_le = now(), employe_id = p_employe WHERE id = k.id;
        UPDATE patient_dossier SET nb_refus_confirmation = nb_refus_confirmation + 1 WHERE id = d.id;
        IF d.nb_refus_confirmation + 1 >= g.refus_confirmation_max THEN
            PERFORM cloud_patient_complement_finir(d.id, 'voir_comptoir');
        ELSE
            PERFORM cloud_patient_cascade_suivant(d.id);
        END IF;
        SELECT x.etat INTO v_etat FROM patient_dossier x WHERE x.id = d.id;
        RETURN QUERY SELECT 'ok'::text, v_etat; RETURN;
    END IF;

    -- Contrôle de TOUTES les lignes avant toute écriture
    FOR l IN SELECT * FROM jsonb_array_elements(p_lignes) LOOP
        IF jsonb_typeof(l) <> 'object' OR (l - ARRAY['ligne', 'produit_id', 'prix']) <> '{}'::jsonb
           OR jsonb_typeof(l -> 'ligne') IS DISTINCT FROM 'number' OR (l ->> 'ligne') !~ '^[0-9]{1,2}$'
           OR jsonb_typeof(l -> 'produit_id') IS DISTINCT FROM 'number' OR (l ->> 'produit_id') !~ '^[0-9]{1,18}$' THEN
            RETURN QUERY SELECT 'format'::text, NULL::text; RETURN;
        END IF;
        v_ligne := (l ->> 'ligne')::smallint;
        IF NOT EXISTS (SELECT 1 FROM patient_complement_ligne cl WHERE cl.complement_id = k.id AND cl.ligne = v_ligne) OR v_ligne = ANY (v_arr) THEN
            RETURN QUERY SELECT 'ligne'::text, NULL::text; RETURN;
        END IF;
        v_arr := v_arr || v_ligne;
        IF NOT coalesce(CASE WHEN jsonb_typeof(l -> 'prix') = 'number' THEN (l ->> 'prix')::numeric BETWEEN 0 AND 9999999.99 AND (l ->> 'prix')::numeric = round((l ->> 'prix')::numeric, 2) END, false) THEN
            RETURN QUERY SELECT 'prix'::text, NULL::text; RETURN;
        END IF;
        SELECT coalesce(nullif(btrim(p.liste_psychotrope), '') IS NOT NULL OR coalesce(p.sensible, false), false) INTO v_psy FROM produit p
        WHERE p.officine_id = v_off AND p.id = (l ->> 'produit_id')::bigint AND p.sync_absente_le IS NULL;
        IF coalesce(v_psy, false) THEN RETURN QUERY SELECT 'psychotrope'::text, NULL::text; RETURN; END IF;
    END LOOP;

    SELECT coalesce(max(r.delai_retrait_minutes), 1440) INTO v_delai FROM (SELECT 1) un
        LEFT JOIN LATERAL (SELECT x.delai_retrait_minutes FROM patient_reglage x WHERE x.officine_id = v_off AND x.id = 1 AND x.sync_absente_le IS NULL) r ON true;
    -- Code 2 : seulement maintenant, après confirmation (T8)
    SELECT * INTO v_code FROM cloud_patient_code_tirer();
    INSERT INTO patient_reservation (dossier_id, officine_id, role, complement_id, code_hmac, expire_le)
    VALUES (d.id, v_off, 'complement', k.id, v_code.empreinte, now() + make_interval(mins => v_delai)) RETURNING id INTO v_res;
    FOR l IN SELECT * FROM jsonb_array_elements(p_lignes) LOOP
        v_ligne := (l ->> 'ligne')::smallint; v_prod := (l ->> 'produit_id')::bigint; v_prix := (l ->> 'prix')::numeric;
        SELECT cloud_reseau_cle(p.num_enregistrement, p.code_barre) INTO v_cle FROM produit p WHERE p.officine_id = v_off AND p.id = v_prod AND p.sync_absente_le IS NULL;
        INSERT INTO patient_reservation_ligne (reservation_id, ligne, produit_id, cle, quantite, prix_annonce)
        SELECT v_res, dl.ligne, v_prod, coalesce(v_cle, dl.cle), dl.quantite, v_prix FROM patient_dossier_ligne dl WHERE dl.dossier_id = d.id AND dl.ligne = v_ligne;
        UPDATE patient_dossier_ligne SET etat = 'complement_reserve' WHERE dossier_id = d.id AND ligne = v_ligne;
    END LOOP;
    UPDATE patient_complement SET etat = 'confirme', repondue_le = now(), employe_id = p_employe WHERE id = k.id;
    PERFORM cloud_patient_relais_noter(d.id, d.pseudonyme, 'code', jsonb_build_object('dossier', d.id, 'reservation', v_res, 'officine', v_off, 'code', v_code.code));

    SELECT count(*) INTO v_restant FROM patient_dossier_ligne dl WHERE dl.dossier_id = d.id AND dl.etat = 'manquant';
    IF v_restant > 0 AND d.tour_complement < 2 THEN
        -- Le reste suit la cascade UNE seule fois (Q9)
        UPDATE patient_dossier SET tour_complement = 2 WHERE id = d.id;
        PERFORM cloud_patient_cascade_suivant(d.id);
    ELSIF v_restant > 0 THEN
        PERFORM cloud_patient_complement_finir(d.id, 'aucun');
    ELSE
        UPDATE patient_dossier SET
            etat = CASE WHEN EXISTS (SELECT 1 FROM patient_dossier_ligne dl WHERE dl.dossier_id = d.id AND dl.etat IN ('a_voir_comptoir', 'manquant_partout')) THEN 'reserve_partiel' ELSE 'reserve' END,
            echeance = (SELECT max(r.expire_le) FROM patient_reservation r WHERE r.dossier_id = d.id AND r.etat = 'active')
        WHERE id = d.id;
        PERFORM cloud_patient_relais_noter(d.id, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(d.id));
    END IF;
    SELECT x.etat INTO v_etat FROM patient_dossier x WHERE x.id = d.id;
    RETURN QUERY SELECT 'ok'::text, v_etat;
END $$;
$def$;
    END IF;
END $rejeu137$;

-- ---- 6. Service patient : accord, ajout d'une officine ----
-- Réponse du patient à une proposition d'officine ou à la demande d'accord hors wilaya (T6, Q7, Q8). Statuts : ok, inconnu, etat.
--   accepte : l'officine est sollicitée (et l'accord hors wilaya, s'il était demandé, est donné pour ce dossier).
--   refuse : « garde son choix » (proposition) → cascade normale ; hors wilaya refusé → « voir au comptoir ».
CREATE OR REPLACE FUNCTION cloud_patient_accord_proposition(p_pseudonyme text, p_dossier uuid, p_accepte boolean) RETURNS TABLE (statut text, etat_dossier text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE g patient_reglage_editeur; d patient_dossier; k patient_complement; v_etat text;
BEGIN
    IF p_accepte IS NULL THEN RETURN QUERY SELECT 'format'::text, NULL::text; RETURN; END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier AND x.pseudonyme = p_pseudonyme FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text, NULL::text; RETURN; END IF;
    SELECT * INTO k FROM patient_complement x WHERE x.dossier_id = p_dossier AND x.etat = 'attente_patient' ORDER BY x.id DESC LIMIT 1 FOR UPDATE;
    IF d.etat <> 'complement_en_attente_patient' OR k.id IS NULL THEN RETURN QUERY SELECT 'etat'::text, d.etat; RETURN; END IF;
    IF p_accepte THEN
        UPDATE patient_complement SET etat = 'en_confirmation', accord_requis = NULL, echeance = now() + make_interval(mins => g.delai_confirmation_minutes) WHERE id = k.id;
        UPDATE patient_dossier SET etat = 'complement_en_confirmation', wilaya_ok_hors = d.wilaya_ok_hors OR k.accord_requis = 'hors_wilaya',
            echeance = now() + make_interval(mins => g.delai_confirmation_minutes) WHERE id = d.id;
        PERFORM cloud_patient_relais_noter(d.id, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(d.id));
    ELSIF k.accord_requis = 'hors_wilaya' THEN
        UPDATE patient_complement SET etat = 'refuse_patient', accord_requis = NULL, repondue_le = now() WHERE id = k.id;
        PERFORM cloud_patient_complement_finir(d.id, 'voir_comptoir');
    ELSE
        UPDATE patient_complement SET etat = 'refuse_patient', accord_requis = NULL, repondue_le = now() WHERE id = k.id;
        PERFORM cloud_patient_cascade_suivant(d.id);
    END IF;
    SELECT x.etat INTO v_etat FROM patient_dossier x WHERE x.id = d.id;
    RETURN QUERY SELECT 'ok'::text, v_etat;
END $$;

-- Après « manquant partout » : le patient ajoute une officine (T10). Statuts : ok, inconnu, etat, officine (non adhérente ou résiliée), deja (déjà sollicitée),
-- sans_stock (aucune ligne disponible chez elle).
CREATE OR REPLACE FUNCTION cloud_patient_ajouter_officine(p_pseudonyme text, p_dossier uuid, p_officine uuid) RETURNS TABLE (statut text, etat_dossier text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d patient_dossier; v_off1 uuid; v_reserve integer; v_lig smallint[]; v_etat text;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier AND x.pseudonyme = p_pseudonyme FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text, NULL::text; RETURN; END IF;
    IF d.etat <> 'reserve_partiel' OR NOT EXISTS (SELECT 1 FROM patient_dossier_ligne l WHERE l.dossier_id = p_dossier AND l.etat = 'manquant_partout' AND l.cle IS NOT NULL) THEN
        RETURN QUERY SELECT 'etat'::text, d.etat; RETURN;
    END IF;
    SELECT j.officine_id INTO v_off1 FROM patient_jugement j WHERE j.dossier_id = p_dossier AND j.decision = 'conforme' ORDER BY j.id DESC LIMIT 1;
    IF p_officine IS NULL OR p_officine = v_off1 OR NOT cloud_patient_officine_adherente(p_officine) THEN RETURN QUERY SELECT 'officine'::text, d.etat; RETURN; END IF;
    IF EXISTS (SELECT 1 FROM patient_complement k WHERE k.dossier_id = p_dossier AND k.officine_id = p_officine) THEN RETURN QUERY SELECT 'deja'::text, d.etat; RETURN; END IF;
    v_reserve := cloud_patient_reserve_boites(p_officine);
    SELECT array_agg(l.ligne ORDER BY l.ligne) INTO v_lig FROM patient_dossier_ligne l
    WHERE l.dossier_id = p_dossier AND l.etat = 'manquant_partout' AND l.cle IS NOT NULL AND cloud_patient_dispo(p_officine, l.cle, v_reserve) >= l.quantite;
    IF v_lig IS NULL THEN RETURN QUERY SELECT 'sans_stock'::text, d.etat; RETURN; END IF;
    UPDATE patient_dossier_ligne SET etat = 'manquant' WHERE dossier_id = p_dossier AND ligne = ANY (v_lig);
    UPDATE patient_dossier SET tour_complement = 2 WHERE id = p_dossier;
    PERFORM cloud_patient_complement_creer(p_dossier, p_officine, 'ajout_patient', v_lig, false, NULL);
    SELECT x.etat INTO v_etat FROM patient_dossier x WHERE x.id = p_dossier;
    RETURN QUERY SELECT 'ok'::text, v_etat;
END $$;

-- Officines adhérentes avec leur clé Qarib en service (pour le service patient et l'instantané de la vitrine) ; wilaya rendue avec code ET nom
CREATE OR REPLACE FUNCTION cloud_patient_officines_adherentes(p_wilaya text DEFAULT NULL)
RETURNS TABLE (officine_id uuid, nom text, adresse text, commune text, wilaya_code text, wilaya_nom text, cle_id text, cle_publique text, cle_version integer)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE r record; v_prec text := current_setting('app.officine_id', true); k record;
BEGIN
    IF NOT cloud_patient_ouvert() THEN RETURN; END IF;
    FOR r IN SELECT o.id, coalesce(ro.nom, o.libelle) AS nom, ro.adresse, ro.commune, ro.wilaya_code, w.nom AS wilaya_nom
             FROM officine o JOIN reseau_officine ro ON ro.officine_id = o.id LEFT JOIN ref_wilaya w ON w.code = ro.wilaya_code
             WHERE o.resiliee_le IS NULL AND (p_wilaya IS NULL OR ro.wilaya_code = p_wilaya) ORDER BY ro.wilaya_code, ro.commune, o.id LOOP
        IF NOT cloud_patient_officine_adherente(r.id) THEN CONTINUE; END IF;
        PERFORM set_config('app.officine_id', r.id::text, true);
        SELECT c.cle_id, c.cle_publique, c.version INTO k FROM patient_cle c WHERE c.officine_id = r.id AND c.retiree_le IS NULL AND c.sync_absente_le IS NULL ORDER BY c.version DESC LIMIT 1;
        PERFORM set_config('app.officine_id', coalesce(v_prec, ''), true);
        IF k.cle_id IS NULL THEN CONTINUE; END IF;
        RETURN QUERY SELECT r.id, r.nom, r.adresse, r.commune, r.wilaya_code, r.wilaya_nom, k.cle_id, k.cle_publique, k.version;
    END LOOP;
END $$;

-- ---- 7. Minuteurs (D2) : appelée chaque minute par l'API centrale ----
-- Chaque dossier est traité isolément : une erreur est notée au journal de sécurité (sans donnée de santé) et ne bloque pas les autres.
CREATE OR REPLACE FUNCTION cloud_patient_minuteurs() RETURNS TABLE (action text, nombre integer)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE
    r record; n_choix integer := 0; n_juge integer := 0; n_prop integer := 0; n_accord integer := 0; n_conf integer := 0; n_exp integer := 0; n_photos integer := 0; n_err integer := 0;
    g patient_reglage_editeur; v_res text;
BEGIN
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    -- a. Le choix courant n'a pas répondu : choix suivant (ou « sans réponse »)
    FOR r IN SELECT d.id FROM patient_dossier d WHERE d.etat = 'chez_choix' AND d.echeance <= now() ORDER BY d.echeance FOR UPDATE SKIP LOCKED LOOP
        BEGIN PERFORM cloud_patient_choix_suivant(r.id); n_choix := n_choix + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('choix du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- b. Conforme sans désignation des lignes dans le délai : dossier clos « sans réponse », photos effacées
    FOR r IN SELECT d.id, d.pseudonyme FROM patient_dossier d WHERE d.etat = 'juge_conforme' AND d.echeance <= now() ORDER BY d.echeance FOR UPDATE SKIP LOCKED LOOP
        BEGIN
            PERFORM cloud_patient_effacer_dossier(r.id, 'sans_reponse');
            UPDATE patient_dossier SET etat = 'sans_reponse', echeance = NULL, clos_le = now(), motif_fin = 'sans_reponse' WHERE id = r.id;
            PERFORM cloud_patient_relais_noter(r.id, r.pseudonyme, 'message', jsonb_build_object('code', 'sans_reponse', 'dossier', r.id));
            PERFORM cloud_patient_relais_noter(r.id, r.pseudonyme, 'dossier', cloud_patient_dossier_resume(r.id));
            n_juge := n_juge + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('désignation du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- c. 15 minutes sans proposition du pharmacien 1 : cascade centrale
    FOR r IN SELECT d.id FROM patient_dossier d WHERE d.etat = 'complement_en_proposition' AND d.echeance <= now() ORDER BY d.echeance FOR UPDATE SKIP LOCKED LOOP
        BEGIN PERFORM cloud_patient_cascade_suivant(r.id); n_prop := n_prop + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('proposition du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- d. Le patient n'a pas répondu (proposition : on garde son choix, cascade normale ; hors wilaya : voir au comptoir)
    FOR r IN SELECT d.id, k.id AS k_id, k.accord_requis FROM patient_dossier d JOIN patient_complement k ON k.dossier_id = d.id AND k.etat = 'attente_patient'
             WHERE d.etat = 'complement_en_attente_patient' AND k.echeance <= now() ORDER BY k.echeance FOR UPDATE OF d SKIP LOCKED LOOP
        BEGIN
            UPDATE patient_complement SET etat = 'sans_reponse', accord_requis = NULL, repondue_le = now() WHERE id = r.k_id;
            IF r.accord_requis = 'hors_wilaya' THEN PERFORM cloud_patient_complement_finir(r.id, 'voir_comptoir'); ELSE PERFORM cloud_patient_cascade_suivant(r.id); END IF;
            n_accord := n_accord + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('accord du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- e. 30 minutes sans confirmation de l'officine du complément : silence compté comme un refus ; au 3e, voir au comptoir
    FOR r IN SELECT d.id, d.nb_refus_confirmation, k.id AS k_id FROM patient_dossier d JOIN patient_complement k ON k.dossier_id = d.id AND k.etat = 'en_confirmation'
             WHERE d.etat = 'complement_en_confirmation' AND k.echeance <= now() ORDER BY k.echeance FOR UPDATE OF d SKIP LOCKED LOOP
        BEGIN
            UPDATE patient_complement SET etat = 'sans_reponse', repondue_le = now() WHERE id = r.k_id;
            UPDATE patient_dossier SET nb_refus_confirmation = nb_refus_confirmation + 1 WHERE id = r.id;
            IF r.nb_refus_confirmation + 1 >= g.refus_confirmation_max THEN PERFORM cloud_patient_complement_finir(r.id, 'voir_comptoir'); ELSE PERFORM cloud_patient_cascade_suivant(r.id); END IF;
            n_conf := n_conf + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('confirmation du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- f. Réservations échues ; dossier sans réservation active : retiré (au moins un retrait) ou expiré
    UPDATE patient_reservation SET etat = 'expiree' WHERE etat = 'active' AND expire_le <= now();
    GET DIAGNOSTICS n_exp = ROW_COUNT;
    FOR r IN SELECT d.id, d.pseudonyme, EXISTS (SELECT 1 FROM patient_reservation x WHERE x.dossier_id = d.id AND x.etat = 'retiree') AS retire FROM patient_dossier d
             WHERE d.etat IN ('reserve', 'reserve_partiel') AND NOT EXISTS (SELECT 1 FROM patient_reservation x WHERE x.dossier_id = d.id AND x.etat = 'active')
               AND (EXISTS (SELECT 1 FROM patient_reservation x WHERE x.dossier_id = d.id) OR d.echeance <= now() OR d.modifie_le < now() - interval '2 days') FOR UPDATE SKIP LOCKED LOOP
        BEGIN
            PERFORM cloud_patient_effacer_dossier(r.id, CASE WHEN r.retire THEN 'retire' ELSE 'expire' END);
            UPDATE patient_dossier SET etat = CASE WHEN r.retire THEN 'retire' ELSE 'expire' END, echeance = NULL, clos_le = now(), motif_fin = CASE WHEN r.retire THEN 'retire' ELSE 'expire' END WHERE id = r.id;
            PERFORM cloud_patient_relais_noter(r.id, r.pseudonyme, 'dossier', cloud_patient_dossier_resume(r.id));
            n_exp := n_exp + 1;
        EXCEPTION WHEN OTHERS THEN n_err := n_err + 1; PERFORM cloud_journaliser(NULL, NULL, 'patient_minuteur_erreur', left('réservation du dossier ' || r.id || ' : ' || SQLSTATE, 500)); END;
    END LOOP;
    -- g. Photos au central de plus de 7 jours (au plus) : effacées
    UPDATE patient_enveloppe SET contenu = NULL, efface_le = now(), efface_motif = 'echeance' WHERE contenu IS NOT NULL AND efface_avant <= now();
    GET DIAGNOSTICS n_photos = ROW_COUNT;
    -- Les officines qui ont reçu la photo d'un dossier dont l'échéance de 7 jours est passée reçoivent l'ordre de l'effacer
    INSERT INTO patient_effacement_officine (dossier_id, officine_id)
    SELECT c.dossier_id, c.officine_id FROM patient_dossier_choix c JOIN patient_dossier d ON d.id = c.dossier_id
    WHERE c.etat IN ('ouvert', 'accuse', 'jugee') AND d.efface_avant <= now() ON CONFLICT (dossier_id, officine_id) DO NOTHING;

    RETURN QUERY SELECT 'choix_sans_reponse'::text, n_choix UNION ALL SELECT 'designation_sans_reponse', n_juge UNION ALL SELECT 'proposition_cascade', n_prop
        UNION ALL SELECT 'accord_sans_reponse', n_accord UNION ALL SELECT 'confirmation_sans_reponse', n_conf UNION ALL SELECT 'reservations_echues', n_exp
        UNION ALL SELECT 'photos_effacees_echeance', n_photos UNION ALL SELECT 'erreurs', n_err;
END $$;
COMMENT ON FUNCTION cloud_patient_minuteurs() IS 'Tracodex Qarib (script 092) : à appeler chaque minute (D2) ; délais de choix (30 min d''ouverture), proposition (15 min), accord du patient (30 min), confirmation (30 min), 3 refus, réservations échues, photos de plus de 7 jours ; chaque dossier isolé ; aucune donnée de santé dans le journal.';

-- ---- 8. Retrait par code (caisse) ----
-- Ouvre une réservation par son code (saisi ou scanné). Statuts : ok (une ligne par produit mis de côté), format, inconnu (code faux), autre_officine, deja_retiree, expiree,
-- annulee, limite (trop de codes faux récents : réessayer plus tard). Les messages d'erreur ne portent AUCUNE donnée du patient.
-- Garde de rejeu (revue du 2026-12-14) : définition remplacée par le script central 137 (Qarib sans prix, psychotrope reconnu par sa
-- classe) ; rejouer ce script après 137 ne la ramène pas en arrière (marqueur : « Script 137 » dans la définition).
DO $rejeu137$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_poste_patient_retrait_ouvrir(text,text)')) LIKE '%Script 137%' THEN
        RAISE NOTICE 'cloud_poste_patient_retrait_ouvrir : définition plus récente (script 137) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_patient_retrait_ouvrir(p_certificat text, p_code text)
RETURNS TABLE (statut text, reservation_id uuid, role text, prenom text, expire_le timestamptz, ligne smallint, produit_id bigint, quantite integer, prix numeric)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g patient_reglage_editeur; v_code text := cloud_patient_code_normaliser(p_code); v_h bytea; r patient_reservation; d patient_dossier; n integer; v_trouve boolean;
BEGIN
    IF v_code !~ '^[0-9A-HJKMNP-TV-Z]{8}$' THEN RETURN QUERY SELECT 'format'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT count(*) INTO n FROM patient_code_essai e WHERE e.officine_id = v_off AND e.resultat = 'faux' AND e.le > now() - make_interval(mins => g.code_faux_minutes);
    IF n >= g.code_faux_max THEN RETURN QUERY SELECT 'limite'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    v_h := cloud_patient_code_hmac(v_code);
    SELECT * INTO r FROM patient_reservation x WHERE x.code_hmac = v_h;
    v_trouve := FOUND;
    IF NOT v_trouve OR r.officine_id <> v_off THEN
        INSERT INTO patient_code_essai (officine_id, resultat) VALUES (v_off, 'faux');
        IF n + 1 >= g.code_faux_max THEN PERFORM cloud_journaliser(v_off, NULL, 'patient_codes_faux', 'trop de codes de retrait faux en peu de temps : saisie bloquée quelques minutes'); END IF;
        RETURN QUERY SELECT CASE WHEN NOT v_trouve THEN 'inconnu' ELSE 'autre_officine' END, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric;
        RETURN;
    END IF;
    IF r.etat = 'retiree' THEN RETURN QUERY SELECT 'deja_retiree'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    IF r.etat = 'annulee' THEN RETURN QUERY SELECT 'annulee'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    IF r.etat = 'expiree' OR r.expire_le <= now() THEN RETURN QUERY SELECT 'expiree'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = r.dossier_id;
    RETURN QUERY SELECT 'ok'::text, r.id, r.role, d.prenom, r.expire_le, l.ligne, l.produit_id, l.quantite, l.prix_annonce
        FROM patient_reservation_ligne l WHERE l.reservation_id = r.id ORDER BY l.ligne;
END $$;
$def$;
    END IF;
END $rejeu137$;

-- Encaissement fait : la réservation est retirée (idempotent : même référence = même réponse ; autre référence = « deja ») ; toutes les photos du dossier sont effacées ;
-- le dossier est retiré quand plus aucune réservation n'est active. Statuts : ok, deja, inconnu, expiree, annulee, format.
CREATE OR REPLACE FUNCTION cloud_poste_patient_retrait_consommer(p_certificat text, p_reservation uuid, p_reference text, p_employe bigint) RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); r patient_reservation; d patient_dossier;
BEGIN
    IF p_employe IS NULL OR p_reference IS NULL OR p_reference !~ '^[A-Za-z0-9_.:-]{1,64}$' THEN RETURN QUERY SELECT 'format'::text; RETURN; END IF;
    SELECT * INTO r FROM patient_reservation x WHERE x.id = p_reservation AND x.officine_id = v_off FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text; RETURN; END IF;
    IF r.etat = 'retiree' THEN RETURN QUERY SELECT CASE WHEN r.retrait_ref = p_reference THEN 'ok' ELSE 'deja' END; RETURN; END IF;
    IF r.etat = 'annulee' THEN RETURN QUERY SELECT 'annulee'::text; RETURN; END IF;
    IF r.etat = 'expiree' OR r.expire_le <= now() THEN RETURN QUERY SELECT 'expiree'::text; RETURN; END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = r.dossier_id FOR UPDATE;
    UPDATE patient_reservation SET etat = 'retiree', retiree_le = now(), retrait_ref = p_reference WHERE id = r.id;
    PERFORM cloud_patient_effacer_dossier(d.id, 'retire');
    IF d.etat IN ('reserve', 'reserve_partiel') AND NOT EXISTS (SELECT 1 FROM patient_reservation x WHERE x.dossier_id = d.id AND x.etat = 'active') THEN
        UPDATE patient_dossier SET etat = 'retire', echeance = NULL, clos_le = now(), motif_fin = 'retire' WHERE id = d.id;
    END IF;
    PERFORM cloud_patient_relais_noter(d.id, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(d.id));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 9. Conservation ----
-- Dossiers clos depuis plus de conservation_dossier_jours (tout ce qui s'y rattache disparaît avec eux) ; refus comptés hors période ou après la fin d'une clôture ;
-- sanctions échues ; files du relais accusées depuis plus de 7 jours ; essais de codes de plus de 7 jours ; activations de plus de 30 jours.
CREATE OR REPLACE FUNCTION cloud_patient_purger() RETURNS TABLE (element text, nombre bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE g patient_reglage_editeur; n1 bigint; n2 bigint; n3 bigint; n4 bigint; n5 bigint; n6 bigint; n7 bigint;
BEGIN
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    PERFORM set_config('cloud.patient_purge', 'on', true);
    DELETE FROM patient_dossier d WHERE d.clos_le IS NOT NULL AND d.clos_le < now() - make_interval(days => g.conservation_dossier_jours)
        AND NOT EXISTS (SELECT 1 FROM patient_enveloppe e WHERE e.dossier_id = d.id AND e.contenu IS NOT NULL);
    GET DIAGNOSTICS n1 = ROW_COUNT;
    DELETE FROM patient_refus_compte r WHERE r.le < now() - make_interval(days => g.refus_periode_jours)
        OR EXISTS (SELECT 1 FROM patient_sanction s WHERE s.pseudonyme = r.pseudonyme AND s.type = 'cloture' AND s.fin <= now());
    GET DIAGNOSTICS n2 = ROW_COUNT;
    DELETE FROM patient_sanction s WHERE (s.fin IS NOT NULL AND s.fin <= now() AND NOT EXISTS (SELECT 1 FROM patient_recours r WHERE r.sanction_id = s.id AND r.etat = 'ouvert'))
        OR (s.type IN ('rappel', 'dernier') AND (s.debut < now() - make_interval(days => g.refus_periode_jours)
                OR EXISTS (SELECT 1 FROM patient_sanction c WHERE c.pseudonyme = s.pseudonyme AND c.type = 'cloture' AND c.fin <= now())))
        OR (s.levee_le IS NOT NULL AND s.levee_le < now() - make_interval(days => g.conservation_dossier_jours));
    GET DIAGNOSTICS n3 = ROW_COUNT;
    DELETE FROM patient_signalement s WHERE s.etat <> 'ouvert' AND s.decision_le < now() - make_interval(days => greatest(g.infirmes_jours, g.conservation_dossier_jours))
        AND NOT EXISTS (SELECT 1 FROM patient_sanction x WHERE x.signalement_id = s.id);
    GET DIAGNOSTICS n7 = ROW_COUNT;
    DELETE FROM patient_relais_file f WHERE f.accuse_le IS NOT NULL AND f.accuse_le < now() - interval '7 days';
    GET DIAGNOSTICS n4 = ROW_COUNT;
    DELETE FROM patient_code_essai e WHERE e.le < now() - interval '7 days';
    GET DIAGNOSTICS n5 = ROW_COUNT;
    DELETE FROM patient_activation a WHERE a.demandee_le < now() - interval '30 days';
    GET DIAGNOSTICS n6 = ROW_COUNT;
    PERFORM set_config('cloud.patient_purge', 'off', true);
    RETURN QUERY SELECT 'dossiers'::text, n1 UNION ALL SELECT 'refus_comptes', n2 UNION ALL SELECT 'sanctions', n3 UNION ALL SELECT 'relais', n4
        UNION ALL SELECT 'essais_codes', n5 UNION ALL SELECT 'activations', n6 UNION ALL SELECT 'signalements', n7;
END $$;
COMMENT ON FUNCTION cloud_patient_purger() IS 'Tracodex Qarib (script 092) : conservation (dossiers clos au-delà du réglage, refus comptés hors période ou après la clôture, sanctions échues, files accusées) ; à appeler chaque jour par l''API centrale.';

-- ---- 10. Droits : rien pour PUBLIC ; l'API des postes et du relais n'exécute que ses fonctions ----
REVOKE ALL ON FUNCTION cloud_patient_reseaux_communs(uuid), cloud_patient_reserve_boites(uuid), cloud_patient_dispo(uuid, text, integer), cloud_patient_complement_candidats(uuid, text),
    cloud_patient_complement_creer(uuid, uuid, text, smallint[], boolean, bigint), cloud_patient_complement_finir(uuid, text), cloud_patient_cascade_suivant(uuid),
    cloud_poste_patient_officines_proposables(text, uuid), cloud_poste_patient_proposer(text, uuid, uuid, bigint), cloud_poste_patient_complement_detail(text, bigint),
    cloud_poste_patient_complement_repondre(text, bigint, boolean, text, jsonb, bigint), cloud_patient_accord_proposition(text, uuid, boolean),
    cloud_patient_ajouter_officine(text, uuid, uuid), cloud_patient_officines_adherentes(text), cloud_patient_minuteurs(),
    cloud_poste_patient_retrait_ouvrir(text, text), cloud_poste_patient_retrait_consommer(text, uuid, text, bigint), cloud_patient_purger() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_patient_officines_proposables(text, uuid), cloud_poste_patient_proposer(text, uuid, uuid, bigint), cloud_poste_patient_complement_detail(text, bigint),
    cloud_poste_patient_complement_repondre(text, bigint, boolean, text, jsonb, bigint), cloud_patient_accord_proposition(text, uuid, boolean),
    cloud_patient_ajouter_officine(text, uuid, uuid), cloud_patient_officines_adherentes(text), cloud_patient_minuteurs(),
    cloud_poste_patient_retrait_ouvrir(text, text), cloud_poste_patient_retrait_consommer(text, uuid, text, bigint), cloud_patient_purger() TO pharma_cloud_api;

COMMENT ON FUNCTION cloud_poste_patient_retrait_ouvrir(text, text) IS 'Tracodex Qarib (script 092) : ouvre une réservation par son code (HMAC, lié à l''officine, 40 bits) ; codes faux comptés par officine (limite réglable) ; aucune donnée du patient dans les refus.';
COMMENT ON FUNCTION cloud_poste_patient_retrait_consommer(text, uuid, text, bigint) IS 'Tracodex Qarib (script 092) : encaissement fait : réservation retirée (idempotent sur la référence), photos du dossier effacées.';
COMMENT ON FUNCTION cloud_patient_cascade_suivant(uuid) IS 'Tracodex Qarib (script 092) : sollicite le meilleur candidat suivant pour les lignes manquantes (T7) ; jamais hors wilaya sans l''accord du patient ; interne.';
