-- =====================================================================
-- 130 -- Stock réseau (« go stock réseau », décisions du titulaire du 2026-12-12 ; script officine 239)
--   1. « Voir tout le stock » dans le GROUPE DU TITULAIRE seulement (officines confirmées des deux côtés, script 060) :
--      * reseau_cercle.voir_tout_stock, copie du miroir reseau_adhesion.voir_tout_stock (réglage de chaque officine, faux par défaut,
--        groupe seulement) par le déclencheur trg_reseau_adhesion_voir_tout (le déclencheur du 046 reste tel quel) ;
--      * reseau_produit_nom : nom commercial, dosage et forme par officine et clé produit, tirés du miroir produit DÉJÀ reçu par le
--        central (aucune donnée nouvelle n'est envoyée par les officines) ; aucun droit direct ;
--      * cloud_poste_reseau_groupe_stock_officines(certificat) : officines du groupe qui ont ouvert leur stock ;
--      * cloud_poste_reseau_groupe_stock(certificat, officine, filtre, page, taille) : liste paginée et filtrée côté serveur du stock
--        de l'une d'elles (nom, dosage, forme ; quantité utilisable et péremption la plus proche seulement si son groupe répond en
--        quantité exacte ; réserve déduite ; exclusions psychotropes et produits sensibles du groupe appliquées) ; jamais de prix,
--        fournisseur, vente, patient ni médecin ; officine hors groupe, non confirmée ou réglage inactif : « non_autorise » ;
--      * reseau_groupe_stock_vue : chaque page vue est notée (ajout seul) ; cloud_poste_reseau_groupe_stock_vues(certificat, page,
--        taille) les montre à l'officine consultée (officine qui a regardé nommée : même titulaire).
--   2. Hors groupe (réseaux d'entraide et réseaux par défaut, cascade comprise) : réponse « Oui » (disponible), « Majorité » (au moins
--      la moitié de la quantité demandée, sans le tout, réserve déduite) ou « Non » (non rendue, comme avant) ; JAMAIS la quantité.
--      Plafond, limites, exclusions inchangés. Journal : réponse « majorite » (reseau_journal_resultat 10, colonne
--      reseau_consultation_jour.majorite) ; elle lit le stock et compte pour la limite propre de l'officine consultée.
--      Fonctions redéfinies : cloud_poste_reseau_zone, cloud_poste_reseau_cascade (076), cloud_reseau_journal_resultat,
--      cloud_reseau_journal_resumer, cloud_reseau_journal_lus_du_jour (069). Gardes de rejeu ajoutées aux scripts 069 et 076.
--   Prérequis : 002 régénéré (colonne reseau_adhesion.voir_tout_stock du script officine 239), 076, 129. Idempotent.
--   Retour : retour/130_stock_reseau_groupe_et_majorite_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'reseau_adhesion' AND column_name = 'voir_tout_stock') THEN
        RAISE EXCEPTION 'Miroir reseau_adhesion sans la colonne voir_tout_stock : repasser 002 régénéré (script officine 239) avant 130. Rien n''a été modifié.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_cascade' AND prosrc LIKE '%Script 076%')
       OR to_regclass('public.reseau_journal_resultat') IS NULL OR to_regclass('public.relation_legere_avis') IS NULL THEN
        RAISE EXCEPTION 'Passer les scripts centraux 001 à 129 avant 130. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Réglage « voir tout mon stock » (groupe du titulaire) ----
ALTER TABLE reseau_cercle ADD COLUMN IF NOT EXISTS voir_tout_stock boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN reseau_cercle.voir_tout_stock IS 'Script 130 : les officines du groupe du titulaire peuvent voir la liste du stock de cette officine (cercle groupe seulement ; faux par défaut ; copie du miroir reseau_adhesion).';

CREATE OR REPLACE FUNCTION cloud_reseau_adhesion_voir_tout() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v boolean;
BEGIN
    -- Script 130 : après le déclencheur du 046 (ordre des noms) ; seul le groupe du titulaire peut ouvrir son stock
    IF NEW.sync_absente_le IS NULL THEN
        v := NEW.cercle = 'groupe' AND coalesce(NEW.voir_tout_stock, false);
        UPDATE reseau_cercle c SET voir_tout_stock = v
        WHERE c.officine_id = NEW.officine_id AND c.cercle = NEW.cercle AND c.voir_tout_stock IS DISTINCT FROM v;
    END IF;
    RETURN NULL;
END $$;
DROP TRIGGER IF EXISTS trg_reseau_adhesion_voir_tout ON reseau_adhesion;
CREATE TRIGGER trg_reseau_adhesion_voir_tout AFTER INSERT OR UPDATE ON reseau_adhesion FOR EACH ROW EXECUTE FUNCTION cloud_reseau_adhesion_voir_tout();

-- ---- 2. Nom, dosage et forme par clé produit (miroir produit déjà reçu ; aucun droit direct) ----
CREATE TABLE IF NOT EXISTS reseau_produit_nom (
    officine_id uuid NOT NULL CONSTRAINT fk_reseau_produit_nom_officine REFERENCES officine (id),
    cle         text NOT NULL,
    nom         text NOT NULL,
    dosage      text,
    forme       text,
    PRIMARY KEY (officine_id, cle)
);
COMMENT ON TABLE reseau_produit_nom IS 'Réseau d''officines (script 130) : nom commercial, dosage et forme par officine et clé produit commune (miroir produit), pour la liste du stock vue par le groupe du titulaire ; aucun droit direct.';

-- Lit le miroir produit sous l'officine posée (RLS forcée) : refuse une autre officine que celle de la transaction (comme 045)
CREATE OR REPLACE FUNCTION cloud_reseau_produit_nom_recalculer(p_officine uuid, p_cle text) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF p_cle IS NULL THEN RETURN; END IF;
    IF p_officine IS DISTINCT FROM cloud_officine_courante() THEN
        RAISE EXCEPTION 'Réseau : nom recalculé pour une autre officine que celle de la transaction' USING ERRCODE = '42501';
    END IF;
    DELETE FROM reseau_produit_nom WHERE officine_id = p_officine AND cle = p_cle;
    INSERT INTO reseau_produit_nom (officine_id, cle, nom, dosage, forme)
    SELECT p_officine, p_cle, btrim(p.nom_commercial), nullif(btrim(p.dosage), ''), nullif(btrim(p.forme), '')
    FROM produit p
    WHERE p.officine_id = p_officine AND cloud_reseau_cle(p.num_enregistrement, p.code_barre) = p_cle
      AND p.sync_absente_le IS NULL AND nullif(btrim(p.nom_commercial), '') IS NOT NULL
    ORDER BY coalesce(p.actif, true) DESC, p.id
    LIMIT 1;
END $$;

CREATE OR REPLACE FUNCTION cloud_reseau_produit_nom_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_nouvelle text; v_ancienne text;
BEGIN
    IF TG_OP <> 'DELETE' THEN v_nouvelle := cloud_reseau_cle(NEW.num_enregistrement, NEW.code_barre); END IF;
    IF TG_OP <> 'INSERT' THEN v_ancienne := cloud_reseau_cle(OLD.num_enregistrement, OLD.code_barre); END IF;
    IF TG_OP = 'UPDATE' AND v_nouvelle IS NOT DISTINCT FROM v_ancienne
       AND (NEW.nom_commercial, NEW.dosage, NEW.forme, NEW.actif, NEW.sync_absente_le)
           IS NOT DISTINCT FROM (OLD.nom_commercial, OLD.dosage, OLD.forme, OLD.actif, OLD.sync_absente_le) THEN
        RETURN NULL;
    END IF;
    IF TG_OP <> 'DELETE' THEN PERFORM cloud_reseau_produit_nom_recalculer(NEW.officine_id, v_nouvelle); END IF;
    IF TG_OP <> 'INSERT' AND v_ancienne IS DISTINCT FROM v_nouvelle THEN PERFORM cloud_reseau_produit_nom_recalculer(OLD.officine_id, v_ancienne); END IF;
    RETURN NULL;
END $$;
DROP TRIGGER IF EXISTS trg_reseau_produit_nom ON produit;
CREATE TRIGGER trg_reseau_produit_nom AFTER INSERT OR UPDATE OR DELETE ON produit FOR EACH ROW EXECUTE FUNCTION cloud_reseau_produit_nom_change();

-- ---- 3. Pages de la liste vues (ajout seul ; aucun droit direct) ----
CREATE TABLE IF NOT EXISTS reseau_groupe_stock_vue (
    le                 timestamptz NOT NULL DEFAULT now(),
    officine_cherche   uuid NOT NULL CONSTRAINT fk_reseau_groupe_stock_vue_cherche REFERENCES officine (id),
    officine_consultee uuid NOT NULL CONSTRAINT fk_reseau_groupe_stock_vue_consultee REFERENCES officine (id),
    page               integer NOT NULL CONSTRAINT ck_reseau_groupe_stock_vue_page CHECK (page BETWEEN 1 AND 10000),
    filtre             boolean NOT NULL
);
COMMENT ON TABLE reseau_groupe_stock_vue IS 'Réseau d''officines (script 130) : chaque page de la liste du stock d''une officine vue par une autre officine du groupe du titulaire (date, officines, numéro de page, filtre utilisé ou non ; jamais le texte du filtre) ; ajout seul ; aucun droit direct.';
CREATE INDEX IF NOT EXISTS ix_reseau_groupe_stock_vue_consultee ON reseau_groupe_stock_vue (officine_consultee, le DESC);
-- Garde de rejeu (revue du 2026-12-13) : après le 133, le déclencheur de purge à 92 jours est gardé (rejouer le 130 ne le remplace pas)
DO $rejeu$
BEGIN
    IF to_regprocedure('public.cloud_reseau_groupe_stock_vue_garde()') IS NULL THEN
        DROP TRIGGER IF EXISTS trg_reseau_groupe_stock_vue_ajout_seul ON reseau_groupe_stock_vue;
        CREATE TRIGGER trg_reseau_groupe_stock_vue_ajout_seul BEFORE UPDATE OR DELETE ON reseau_groupe_stock_vue
            FOR EACH ROW EXECUTE FUNCTION cloud_reseau_journal_ajout_seul();
    ELSE
        RAISE NOTICE 'Script 130 rejoué après le 133 : déclencheur des pages vues (purge à 92 jours) gardé';
    END IF;
END $rejeu$;

DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['reseau_produit_nom', 'reseau_groupe_stock_vue'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', r);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', r); END IF;
    END LOOP;
END $droits$;

-- ---- 4. Remplissage (miroirs lus officine par officine : RLS forcée) ----
DO $remplissage$
DECLARE o uuid;
BEGIN
    FOR o IN SELECT id FROM officine LOOP
        PERFORM set_config('app.officine_id', o::text, true);
        UPDATE reseau_cercle c SET voir_tout_stock = (a.cercle = 'groupe' AND coalesce(a.voir_tout_stock, false))
        FROM reseau_adhesion a
        WHERE a.officine_id = o AND a.sync_absente_le IS NULL AND c.officine_id = a.officine_id AND c.cercle = a.cercle
          AND c.voir_tout_stock IS DISTINCT FROM (a.cercle = 'groupe' AND coalesce(a.voir_tout_stock, false));
        INSERT INTO reseau_produit_nom (officine_id, cle, nom, dosage, forme)
        SELECT DISTINCT ON (k.cle) o, k.cle, btrim(p.nom_commercial), nullif(btrim(p.dosage), ''), nullif(btrim(p.forme), '')
        FROM produit p CROSS JOIN LATERAL (SELECT cloud_reseau_cle(p.num_enregistrement, p.code_barre) AS cle) k
        WHERE p.officine_id = o AND k.cle IS NOT NULL AND p.sync_absente_le IS NULL AND nullif(btrim(p.nom_commercial), '') IS NOT NULL
        ORDER BY k.cle, coalesce(p.actif, true) DESC, p.id
        ON CONFLICT (officine_id, cle) DO NOTHING;
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
END $remplissage$;

-- ---- 5. Réponse « majorite » au journal des consultations (069) ----
INSERT INTO reseau_journal_resultat (id, code) VALUES (10, 'majorite') ON CONFLICT (id) DO NOTHING;
DO $controle$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM reseau_journal_resultat WHERE id = 10 AND code = 'majorite') THEN
        RAISE EXCEPTION 'reseau_journal_resultat : identifiant 10 déjà pris par une autre réponse. Rien n''a été modifié.';
    END IF;
END $controle$;
ALTER TABLE reseau_consultation_jour ADD COLUMN IF NOT EXISTS majorite integer NOT NULL DEFAULT 0;
COMMENT ON COLUMN reseau_consultation_jour.majorite IS 'Script 130 : nombre de réponses « Majorité » (au moins la moitié de la quantité demandée, hors groupe du titulaire).';

-- Réponse en texte → identifiant (069) : « majorite » = 10
CREATE OR REPLACE FUNCTION cloud_reseau_journal_resultat(p_code text) RETURNS smallint
LANGUAGE plpgsql IMMUTABLE AS $$
BEGIN
    -- Script 130 : « majorite » (au moins la moitié de la quantité demandée, hors groupe du titulaire)
    RETURN CASE p_code WHEN 'quantite' THEN 1 WHEN 'disponible' THEN 2 WHEN 'indisponible' THEN 3 WHEN 'limite' THEN 4 WHEN 'plafond' THEN 5
                       WHEN 'exclu' THEN 6 WHEN 'recherche' THEN 7 WHEN 'rafale' THEN 8 WHEN 'essais' THEN 9 WHEN 'majorite' THEN 10
                       ELSE cloud_reseau_journal_refus('réponse non reconnue : ' || coalesce(p_code, 'vide')) END;
END $$;

-- Résumé d'un jour (069) : réponses « majorite » dans leur colonne
CREATE OR REPLACE FUNCTION cloud_reseau_journal_resumer(p_jour date) RETURNS bigint
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_de timestamptz := p_jour::timestamp AT TIME ZONE 'Africa/Algiers';
        v_a timestamptz := (p_jour + 1)::timestamp AT TIME ZONE 'Africa/Algiers';
        n bigint;
BEGIN
    SELECT s.lignes INTO n FROM reseau_journal_jour_resume s WHERE s.jour = p_jour;
    IF FOUND THEN
        RETURN n;
    END IF;
    -- Script 130 : réponses « majorite » comptées à part (colonne majorite)
    -- Consultations reçues : l'officine qui cherche n'est gardée que dans le groupe du titulaire
    INSERT INTO reseau_consultation_jour (officine_consultee, officine_cherche, jour, niveau, quantite, disponible, indisponible, limite, plafond, exclu, majorite)
    SELECT c.officine_consultee, CASE WHEN c.niveau = 1 THEN c.officine_cherche END, p_jour, c.niveau,
           count(*) FILTER (WHERE c.resultat = 1), count(*) FILTER (WHERE c.resultat = 2), count(*) FILTER (WHERE c.resultat = 3),
           count(*) FILTER (WHERE c.resultat = 4), count(*) FILTER (WHERE c.resultat = 5), count(*) FILTER (WHERE c.resultat = 6),
           count(*) FILTER (WHERE c.resultat = 10)
    FROM reseau_consultation_detail c
    WHERE c.le >= v_de AND c.le < v_a AND c.officine_consultee <> c.officine_cherche
    GROUP BY c.officine_consultee, CASE WHEN c.niveau = 1 THEN c.officine_cherche END, c.niveau;
    -- Recherches : toutes (identifiants distincts, groupe et refus compris), comptées par la limite (lignes « recherche »), refus, stocks lus
    INSERT INTO reseau_recherche_jour (officine_cherche, jour, recherches, recherches_comptees, refus_limite, refus_rafale, refus_essais, officines_lues)
    SELECT c.officine_cherche, p_jour, count(DISTINCT c.recherche_id), count(*) FILTER (WHERE c.resultat = 7),
           count(*) FILTER (WHERE c.resultat = 4 AND c.officine_consultee = c.officine_cherche), count(*) FILTER (WHERE c.resultat = 8),
           count(*) FILTER (WHERE c.resultat = 9), count(*) FILTER (WHERE c.officine_consultee <> c.officine_cherche)
    FROM reseau_consultation_detail c
    WHERE c.le >= v_de AND c.le < v_a
    GROUP BY c.officine_cherche;
    SELECT count(*) INTO n FROM reseau_consultation_detail c WHERE c.le >= v_de AND c.le < v_a;
    INSERT INTO reseau_journal_jour_resume (jour, lignes) VALUES (p_jour, n);
    RETURN n;
END $$;

-- Consultations du jour (069) : la réponse « majorite » lit le stock et compte pour la limite propre de l'officine consultée
CREATE OR REPLACE FUNCTION cloud_reseau_journal_lus_du_jour(p_cherche uuid, p_debut timestamptz) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    -- Script 130 : la réponse « majorite » lit le stock : elle compte comme les autres (1, 2, 3)
    -- Une lecture des lignes du jour (index officine_cherche, le), regroupées d'abord ; les clés ne sont formées que pour les groupes
    WITH g AS (
        SELECT c.officine_consultee, c.niveau, c.entraide, count(*) AS n
        FROM reseau_consultation_detail c
        WHERE c.officine_cherche = p_cherche AND c.le >= p_debut AND c.resultat IN (1, 2, 3, 10)
        GROUP BY c.officine_consultee, c.niveau, c.entraide)
    SELECT coalesce(jsonb_object_agg(x.k, x.n), '{}'::jsonb) FROM (
        SELECT g.officine_consultee::text || '|' || CASE g.niveau WHEN 1 THEN 'groupe' WHEN 2 THEN 'sous_reseaux' ELSE 'zone' END AS k, sum(g.n) AS n
        FROM g GROUP BY 1
        UNION ALL
        SELECT g.officine_consultee::text || '|' || cloud_reseau_journal_reseau(g.niveau, g.entraide), g.n
        FROM g WHERE g.niveau NOT IN (1, 8)) x
$$;

-- ---- 6. Recherche dans UN réseau (076) : « Oui » ou « Majorité », jamais la quantité ----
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
    -- Script 130 : réponse « Oui » (disponible), « Majorité » (au moins la moitié de la quantité demandée, réserve déduite) ou « Non » (non rendue) ;
    -- jamais la quantité (décision du titulaire du 2026-12-12)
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
            WHEN greatest(coalesce(b.d_quantite, 0) - coalesce(b.reserve_boites, b.d_min, 2), 0) * 2 >= p_quantite THEN 'majorite'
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
                        r ->> 'res', (r ->> 'maj')::timestamptz
                 FROM jsonb_array_elements(v_eval) r WHERE r ->> 'res' IN ('disponible', 'majorite')
                 ORDER BY (r ->> 'dist')::numeric NULLS LAST,
                          CASE r ->> 'zone' WHEN 'commune' THEN 1 WHEN 'daira' THEN 2 WHEN 'wilaya' THEN 3 WHEN 'region' THEN 4 ELSE 5 END, r ->> 'nom'
                 LIMIT g.resultats_max;
END $$;

-- ---- 7. Recherche en cascade (076) : hors groupe, « Oui » ou « Majorité », jamais la quantité ; groupe inchangé ----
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
    -- Script 130 : hors groupe, réponse « Oui » (disponible), « Majorité » (au moins la moitié de la quantité demandée, réserve déduite) ou « Non »
    -- (non rendue) ; jamais la quantité (décision du titulaire du 2026-12-12) ; groupe du titulaire inchangé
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
                WHEN greatest(coalesce(b.d_quantite, 0) - coalesce(b.reserve_boites, b.d_min, 2), 0) * 2 >= p_quantite THEN 'majorite'
                ELSE 'indisponible' END AS res) e
        ) x;

        v_vues := v_vues || ARRAY(SELECT (r ->> 'id')::uuid FROM jsonb_array_elements(v_eval) r);
        -- Journal : une ligne par officine dont le stock du produit a été lu (comme 062)
        v_journal := v_journal || coalesce((SELECT jsonb_agg(jsonb_build_object('id', r ->> 'id', 'reseau', r ->> 'reseau', 'res', r ->> 'res'))
                                            FROM jsonb_array_elements(v_eval) r WHERE (r ->> 'stock')::boolean), '[]'::jsonb);
        v_res := v_res || coalesce((SELECT jsonb_agg(r || jsonb_build_object('rang', (n ->> 'rang')::int, 'niveau', n ->> 'niveau'))
                                    FROM jsonb_array_elements(v_eval) r WHERE r ->> 'res' IN ('disponible', 'majorite')), '[]'::jsonb);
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

-- ---- 8. Liste du stock d'une officine du groupe du titulaire ----
-- Officines du groupe (confirmées des deux côtés, 060) qui ont activé le cercle groupe ET ouvert leur stock (voir_tout_stock)
CREATE OR REPLACE FUNCTION cloud_poste_reseau_groupe_stock_officines(p_certificat text)
RETURNS TABLE (officine_id uuid, nom text, wilaya_code text, commune text, maj_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    -- Script 130
    RETURN QUERY
    SELECT y.id, coalesce(o.nom, f.libelle), o.wilaya_code, o.commune, (SELECT max(d.maj_le) FROM reseau_disponibilite d WHERE d.officine_id = y.id)
    FROM cloud_reseau_groupe_officines(v_off) y(id)
    JOIN reseau_cercle g ON g.officine_id = y.id AND g.cercle = 'groupe' AND g.actif AND g.voir_tout_stock
    JOIN officine f ON f.id = y.id AND f.resiliee_le IS NULL
    LEFT JOIN reseau_officine o ON o.officine_id = y.id
    ORDER BY coalesce(o.nom, f.libelle), y.id;
END $$;
COMMENT ON FUNCTION cloud_poste_reseau_groupe_stock_officines(text) IS 'Réseau d''officines (script 130) : officines du groupe du titulaire de l''officine du certificat qui ont ouvert la liste de leur stock au groupe.';

-- Liste paginée et filtrée (nom commercial, sans majuscules) du stock utilisable d'une officine du groupe. Statuts : ok (lignes),
-- vide (aucune ligne pour ce filtre ou cette page), non_autorise (hors groupe, groupe non confirmé, cercle inactif ou stock non ouvert :
-- même réponse dans tous les cas). Quantité et péremption seulement si le groupe de l'officine consultée répond en quantité exacte.
-- Garde de rejeu (revue du 2026-12-13) : définition remplacée par le script 136 ; rejouer ce script après 136 ne la ramène pas
-- en arrière (marqueur : « Script 136 » dans la définition).
DO $rejeu$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_poste_reseau_groupe_stock(text,uuid,text,integer,integer)')) LIKE '%Script 136%' THEN
        RAISE NOTICE 'cloud_poste_reseau_groupe_stock : définition plus récente (script 136) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_groupe_stock(p_certificat text, p_officine uuid, p_filtre text, p_page int, p_taille int)
RETURNS TABLE (statut text, total bigint, nom text, dosage text, forme text, quantite integer, peremption_proche date, maj_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        g reseau_cercle;
        v_taille int := least(greatest(coalesce(p_taille, 20), 5), 50);
        v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_filtre text := left(nullif(btrim(coalesce(p_filtre, '')), ''), 60);
        v_motif text;
BEGIN
    -- Script 130
    IF p_officine IS NOT NULL AND EXISTS (SELECT 1 FROM cloud_reseau_groupe_officines(v_off) y(id) WHERE y.id = p_officine) THEN
        SELECT c.* INTO g FROM reseau_cercle c JOIN officine f ON f.id = c.officine_id AND f.resiliee_le IS NULL
        WHERE c.officine_id = p_officine AND c.cercle = 'groupe' AND c.actif AND c.voir_tout_stock;
    END IF;
    IF g.officine_id IS NULL THEN
        statut := 'non_autorise'; RETURN NEXT; RETURN;
    END IF;
    v_motif := CASE WHEN v_filtre IS NOT NULL
                    THEN '%' || replace(replace(replace(lower(v_filtre), '\', '\\'), '%', '\%'), '_', '\_') || '%' END;
    INSERT INTO reseau_groupe_stock_vue (officine_cherche, officine_consultee, page, filtre) VALUES (v_off, p_officine, v_page, v_filtre IS NOT NULL);
    RETURN QUERY
    SELECT 'ok'::text, count(*) OVER (), l.nom, l.dosage, l.forme,
           CASE WHEN g.niveau = 'quantite' THEN l.util END, CASE WHEN g.niveau = 'quantite' THEN l.peremption_proche END, l.maj_le
    FROM (
        SELECT coalesce(n.nom, 'Produit ' || substr(d.cle, 3)) AS nom, n.dosage, n.forme, d.cle, d.peremption_proche, d.maj_le,
               greatest(d.quantite - coalesce(g.reserve_boites, d.stock_minimum, 2), 0) AS util
        FROM reseau_disponibilite d
        LEFT JOIN reseau_produit_nom n ON n.officine_id = d.officine_id AND n.cle = d.cle
        WHERE d.officine_id = p_officine
          -- Exclusions du groupe selon la catégorie du produit (comme la recherche, 058 F2 : toutes les officines qui le détiennent)
          AND NOT (g.exclure_psychotropes AND (d.psychotrope OR EXISTS (SELECT 1 FROM reseau_disponibilite z WHERE z.cle = d.cle AND z.psychotrope)))
          AND NOT (g.exclure_sensibles AND (d.sensible OR EXISTS (SELECT 1 FROM reseau_disponibilite z WHERE z.cle = d.cle AND z.sensible)))
          AND (v_motif IS NULL OR lower(coalesce(n.nom, '')) LIKE v_motif)
    ) l
    WHERE l.util > 0
    ORDER BY lower(l.nom), l.cle
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
    IF NOT FOUND THEN
        RETURN QUERY SELECT 'vide'::text, 0::bigint, NULL::text, NULL::text, NULL::text, NULL::int, NULL::date, NULL::timestamptz;
    END IF;
END $$;
$def$;
    END IF;
END $rejeu$;
COMMENT ON FUNCTION cloud_poste_reseau_groupe_stock(text, uuid, text, integer, integer) IS 'Réseau d''officines (script 130) : liste paginée et filtrée du stock utilisable d''une officine du groupe du titulaire qui l''a ouverte (réserve déduite, exclusions du groupe ; quantité seulement en réponse « quantité exacte ») ; chaque page vue est notée.';

-- Pages de la liste du stock de l'officine du certificat vues par les autres officines du groupe (les plus récentes d'abord)
CREATE OR REPLACE FUNCTION cloud_poste_reseau_groupe_stock_vues(p_certificat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, le timestamptz, officine text, page integer, filtre boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    -- Script 130
    RETURN QUERY
        SELECT count(*) OVER (), v.le, coalesce(o.nom, f.libelle), v.page, v.filtre
        FROM reseau_groupe_stock_vue v
        JOIN officine f ON f.id = v.officine_cherche
        LEFT JOIN reseau_officine o ON o.officine_id = v.officine_cherche
        WHERE v.officine_consultee = v_off
        ORDER BY v.le DESC, v.officine_cherche OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
COMMENT ON FUNCTION cloud_poste_reseau_groupe_stock_vues(text, integer, integer) IS 'Réseau d''officines (script 130) : pages de la liste du stock de l''officine du certificat vues par les autres officines du groupe du titulaire.';

-- ---- 9. Droits : fonctions internes fermées ; l'API des postes reçoit les trois fonctions du poste ----
REVOKE ALL ON FUNCTION cloud_reseau_adhesion_voir_tout(), cloud_reseau_produit_nom_recalculer(uuid, text), cloud_reseau_produit_nom_change(),
    cloud_poste_reseau_groupe_stock_officines(text), cloud_poste_reseau_groupe_stock(text, uuid, text, integer, integer),
    cloud_poste_reseau_groupe_stock_vues(text, integer, integer) FROM PUBLIC;
DO $droits$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN
        GRANT EXECUTE ON FUNCTION cloud_poste_reseau_groupe_stock_officines(text), cloud_poste_reseau_groupe_stock(text, uuid, text, integer, integer),
            cloud_poste_reseau_groupe_stock_vues(text, integer, integer) TO pharma_cloud_api;
    END IF;
END $droits$;
