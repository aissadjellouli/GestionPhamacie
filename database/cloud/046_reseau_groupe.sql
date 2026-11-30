-- =====================================================================
-- 046 -- Réseau d'officines, stock du groupe du titulaire (lot RS2, décisions du titulaire des 2026-11-28 et 2026-11-29)
--   Une officine cherche un produit (et la quantité souhaitée) dans les autres officines de son groupe (officines rattachées au même
--   compte titulaire actif, compte_officine) qui ont activé le cercle « groupe ». Par défaut AUCUNE restriction dans le groupe
--   (quantité exacte) ; chaque officine applique les restrictions que son titulaire a ajoutées (réponse oui/non, plafond par
--   recherche, réserve gardée, recherches par jour, exclusion des psychotropes et des produits sensibles).
--   * reseau_cercle, reseau_officine : résumés (réglages des cercles, nom et localisation de chaque officine) tenus à jour par
--     déclencheurs sur les miroirs reseau_adhesion et pharmacie (lus hors cloisonnement, sans aucun droit direct).
--   * reseau_consultation : journal de chaque consultation (qui, quelle officine consultée, cercle, clé produit, quantité demandée,
--     résultat) ; aucun droit direct ; chaque officine lit les consultations de SON stock.
--   * cloud_poste_reseau_groupe(certificat, n° d'enregistrement, code-barres, quantité) : recherche (réciprocité : l'officine qui
--     cherche doit elle-même avoir activé le groupe) ; cloud_poste_reseau_consultations(certificat, page, taille).
--   Jamais de prix d'achat, fournisseur, vente, patient ni médecin. Rôle pharma_cloud_api : ces deux fonctions seulement.
--   Coordonnées GPS retirées le 2026-11-29 (script local 181, central 048) : plus de latitude ni de longitude ici.
--   Prérequis : 045. Idempotent. À passer après 045.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_disponibilite') IS NULL THEN
        RAISE EXCEPTION 'Script 045 absent : passer 045 avant 046.';
    END IF;
END $prerequis$;

-- ---- 1. Résumés hors cloisonnement (aucun droit direct) ----
CREATE TABLE IF NOT EXISTS reseau_cercle (
    officine_id          uuid NOT NULL REFERENCES officine (id),
    cercle               text NOT NULL,
    actif                boolean NOT NULL,
    niveau               text NOT NULL,
    exclure_psychotropes boolean NOT NULL,
    exclure_sensibles    boolean NOT NULL,
    plafond_boites       integer,
    reserve_boites       integer,
    recherches_jour      integer,
    maj_le               timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (officine_id, cercle)
);
COMMENT ON TABLE reseau_cercle IS 'Réseau d''officines (script 046) : réglages de chaque cercle par officine, copie du miroir reseau_adhesion lisible par les fonctions de recherche ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS reseau_officine (
    officine_id  uuid PRIMARY KEY REFERENCES officine (id),
    nom          text,
    telephone    text,
    wilaya_code  text,
    commune      text,
    maj_le       timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE reseau_officine IS 'Réseau d''officines (script 046) : nom, téléphone et localisation de chaque officine (miroir pharmacie) pour les réponses aux autres officines ; aucun droit direct.';

-- Journal en ajout seul
CREATE OR REPLACE FUNCTION cloud_reseau_consultation_ajout_seul() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'reseau_consultation : journal en ajout seul';
END $$;

-- Garde de rejeu (script 069) : le journal est devenu la table reseau_consultation_detail (découpée par jour) et reseau_consultation une vue
-- de compatibilité ; rejouer ce script ensuite n'y touche plus.
DO $journal$ BEGIN
    IF to_regclass('public.reseau_consultation_detail') IS NOT NULL THEN
        RAISE NOTICE 'reseau_consultation : journal du script 069 gardé';
    ELSE
        EXECUTE $def$
CREATE TABLE IF NOT EXISTS reseau_consultation (
    id                 bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    officine_cherche   uuid NOT NULL REFERENCES officine (id),
    officine_consultee uuid NOT NULL REFERENCES officine (id),
    cercle             text NOT NULL,
    cle                text NOT NULL,
    quantite_demandee  integer NOT NULL,
    resultat           text NOT NULL CHECK (resultat IN ('quantite', 'disponible', 'indisponible', 'limite', 'plafond', 'exclu')),
    le                 timestamptz NOT NULL DEFAULT now()
)
$def$;
        EXECUTE $def$COMMENT ON TABLE reseau_consultation IS 'Réseau d''officines (script 046) : journal des consultations (qui a cherché, quelle officine, quel produit, quel résultat) ; ajout seul ; aucun droit direct.'$def$;
        CREATE INDEX IF NOT EXISTS ix_reseau_consultation_consultee ON reseau_consultation (officine_consultee, id DESC);
        CREATE INDEX IF NOT EXISTS ix_reseau_consultation_jour ON reseau_consultation (officine_cherche, officine_consultee, cercle, le);
        DROP TRIGGER IF EXISTS trg_reseau_consultation_ajout_seul ON reseau_consultation;
        CREATE TRIGGER trg_reseau_consultation_ajout_seul BEFORE UPDATE OR DELETE ON reseau_consultation
            FOR EACH ROW EXECUTE FUNCTION cloud_reseau_consultation_ajout_seul();
    END IF;
END $journal$;

DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['reseau_cercle', 'reseau_officine']
                       || CASE WHEN to_regclass('public.reseau_consultation_detail') IS NULL THEN ARRAY['reseau_consultation'] ELSE ARRAY[]::text[] END LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', r);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', r); END IF;
    END LOOP;
END $droits$;

-- ---- 2. Tenue des résumés (déclencheurs sur les miroirs) ----
CREATE OR REPLACE FUNCTION cloud_reseau_adhesion_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        DELETE FROM reseau_cercle WHERE officine_id = OLD.officine_id AND cercle = OLD.cercle;
        RETURN NULL;
    END IF;
    -- Ligne absente de l'officine (chargement complet) : le cercle n'existe plus pour les autres officines
    IF NEW.sync_absente_le IS NOT NULL THEN
        DELETE FROM reseau_cercle WHERE officine_id = NEW.officine_id AND cercle = NEW.cercle;
    ELSE
        INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour, maj_le)
        VALUES (NEW.officine_id, NEW.cercle, coalesce(NEW.actif, false), coalesce(NEW.niveau, 'oui_non'), coalesce(NEW.exclure_psychotropes, true),
                coalesce(NEW.exclure_sensibles, true), NEW.plafond_boites, NEW.reserve_boites, NEW.recherches_jour, now())
        ON CONFLICT (officine_id, cercle) DO UPDATE SET actif = EXCLUDED.actif, niveau = EXCLUDED.niveau,
            exclure_psychotropes = EXCLUDED.exclure_psychotropes, exclure_sensibles = EXCLUDED.exclure_sensibles,
            plafond_boites = EXCLUDED.plafond_boites, reserve_boites = EXCLUDED.reserve_boites, recherches_jour = EXCLUDED.recherches_jour, maj_le = now();
    END IF;
    RETURN NULL;
END $$;

-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 047 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_defaut_recalculer(uuid)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_pharmacie_change') THEN
        RAISE NOTICE 'cloud_reseau_pharmacie_change : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_pharmacie_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        DELETE FROM reseau_officine WHERE officine_id = OLD.officine_id;
        RETURN NULL;
    END IF;
    INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, maj_le)
    VALUES (NEW.officine_id, NEW.nom, NEW.telephone, NEW.wilaya_code, NEW.commune, now())
    ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code,
        commune = EXCLUDED.commune, maj_le = now();
    RETURN NULL;
END $$;
$def$;
    END IF;
END $rejeu$;

DROP TRIGGER IF EXISTS trg_reseau_adhesion ON reseau_adhesion;
CREATE TRIGGER trg_reseau_adhesion AFTER INSERT OR UPDATE OR DELETE ON reseau_adhesion FOR EACH ROW EXECUTE FUNCTION cloud_reseau_adhesion_change();
DROP TRIGGER IF EXISTS trg_reseau_pharmacie ON pharmacie;
CREATE TRIGGER trg_reseau_pharmacie AFTER INSERT OR UPDATE OR DELETE ON pharmacie FOR EACH ROW EXECUTE FUNCTION cloud_reseau_pharmacie_change();

-- Remplissage initial (miroirs lus officine par officine : RLS forcée)
DO $remplissage$
DECLARE o uuid;
BEGIN
    FOR o IN SELECT id FROM officine LOOP
        PERFORM set_config('app.officine_id', o::text, true);
        INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
        SELECT a.officine_id, a.cercle, coalesce(a.actif, false), coalesce(a.niveau, 'oui_non'), coalesce(a.exclure_psychotropes, true),
               coalesce(a.exclure_sensibles, true), a.plafond_boites, a.reserve_boites, a.recherches_jour
        FROM reseau_adhesion a WHERE a.officine_id = o AND a.sync_absente_le IS NULL
        ON CONFLICT (officine_id, cercle) DO NOTHING;
        INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
        SELECT p.officine_id, p.nom, p.telephone, p.wilaya_code, p.commune FROM pharmacie p WHERE p.officine_id = o
        ON CONFLICT (officine_id) DO NOTHING;
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
END $remplissage$;

-- ---- 3. Contrôle commun du certificat (même règle que les autres fonctions du poste) ----
CREATE OR REPLACE FUNCTION cloud_reseau_exiger_certificat(p_certificat text) RETURNS uuid
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_officine_courante();
BEGIN
    IF v_off IS NULL OR p_certificat IS NULL OR NOT EXISTS (
        SELECT 1 FROM certificat k JOIN officine o ON o.id = k.officine_id
        WHERE k.empreinte = p_certificat AND k.officine_id = v_off AND k.revoque_le IS NULL AND k.echeance > now() AND o.resiliee_le IS NULL) THEN
        RAISE EXCEPTION 'certificat valable de l''officine exigé' USING ERRCODE = '42501';
    END IF;
    RETURN v_off;
END $$;

-- Autres officines du groupe : rattachées à un même compte titulaire actif, rattachements en cours, officines non parties
-- Garde de rejeu (script 060) : fonction redéfinie par le script 060 (groupe confirmé par chaque officine) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regclass('public.reseau_groupe_confirmation') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_groupe_officines') THEN
        RAISE NOTICE 'cloud_reseau_groupe_officines : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_groupe_officines(p_officine uuid) RETURNS SETOF uuid
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT DISTINCT b.officine_id
    FROM compte_officine a
    JOIN compte_distant c ON c.id = a.compte_id AND c.role = 'titulaire' AND c.actif
    JOIN compte_officine b ON b.compte_id = a.compte_id AND b.retire_le IS NULL AND b.officine_id <> p_officine
    JOIN officine o ON o.id = b.officine_id AND o.resiliee_le IS NULL
    WHERE a.officine_id = p_officine AND a.retire_le IS NULL
$$;
$def$;
    END IF;
END $rejeu$;

-- ---- 4. Recherche dans le groupe ----
-- statut : ok (une ligne par officine du groupe qui a activé le groupe), non_adherent (l'officine qui cherche n'a pas activé le
-- groupe : réciprocité), produit_sans_cle (ni n° d'enregistrement ni code-barres), quantite_invalide (1 à 999).
-- resultat : quantite (quantité utilisable : stock moins réserve), disponible / indisponible (réponse oui/non pour la quantité
-- demandée), plafond (quantité demandée au-dessus du plafond de cette officine), limite (recherches du jour épuisées chez elle),
-- exclu (produit que cette officine ne partage pas : psychotrope ou produit sensible exclu).
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 058 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_groupe') THEN
        RAISE NOTICE 'cloud_poste_reseau_groupe : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_groupe(p_certificat text, p_num_enregistrement text, p_code_barre text, p_quantite int)
RETURNS TABLE (statut text, officine_id uuid, nom text, telephone text, wilaya_code text, commune text,
               resultat text, quantite integer, peremption_proche date, maj_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_cle text := cloud_reseau_cle(p_num_enregistrement, p_code_barre);
        g record; d reseau_disponibilite; v_res text; v_qte int; v_reserve int; v_utilisable int; v_jour int;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM reseau_cercle r WHERE r.officine_id = v_off AND r.cercle = 'groupe' AND r.actif) THEN
        RETURN QUERY SELECT 'non_adherent'::text, NULL::uuid, NULL::text, NULL::text, NULL::text, NULL::text, NULL::text, NULL::int, NULL::date, NULL::timestamptz;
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
    -- Recherches comptées l'une après l'autre pour une même officine qui cherche (limites justes même en parallèle)
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_consultation:' || v_off::text, 0));
    FOR g IN SELECT r.*, o.nom AS o_nom, o.telephone AS o_tel, o.wilaya_code AS o_wilaya, o.commune AS o_commune, f.libelle AS libelle
             FROM cloud_reseau_groupe_officines(v_off) x(id)
             JOIN reseau_cercle r ON r.officine_id = x.id AND r.cercle = 'groupe' AND r.actif
             JOIN officine f ON f.id = x.id
             LEFT JOIN reseau_officine o ON o.officine_id = x.id
             ORDER BY coalesce(o.nom, f.libelle) LOOP
        SELECT * INTO d FROM reseau_disponibilite z WHERE z.officine_id = g.officine_id AND z.cle = v_cle;
        v_qte := NULL;
        IF d.officine_id IS NOT NULL AND ((g.exclure_psychotropes AND d.psychotrope) OR (g.exclure_sensibles AND d.sensible)) THEN
            v_res := 'exclu';
        ELSIF g.plafond_boites IS NOT NULL AND p_quantite > g.plafond_boites THEN
            v_res := 'plafond';
        ELSE
            IF g.recherches_jour IS NOT NULL THEN
                SELECT count(*) INTO v_jour FROM reseau_consultation c
                WHERE c.officine_cherche = v_off AND c.officine_consultee = g.officine_id AND c.cercle = 'groupe'
                  AND c.le >= date_trunc('day', now()) AND c.resultat IN ('quantite', 'disponible', 'indisponible');
            END IF;
            IF g.recherches_jour IS NOT NULL AND v_jour >= g.recherches_jour THEN
                v_res := 'limite';
            ELSE
                -- Réserve : réglée, sinon stock minimum du produit, sinon 2 ; 0 : aucune
                v_reserve := coalesce(g.reserve_boites, d.stock_minimum, 2);
                v_utilisable := greatest(coalesce(d.quantite, 0) - v_reserve, 0);
                IF g.niveau = 'quantite' THEN
                    v_res := 'quantite';
                    v_qte := v_utilisable;
                ELSE
                    v_res := CASE WHEN v_utilisable >= p_quantite THEN 'disponible' ELSE 'indisponible' END;
                END IF;
            END IF;
        END IF;
        INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat)
        VALUES (v_off, g.officine_id, 'groupe', v_cle, p_quantite, v_res);
        RETURN QUERY SELECT 'ok'::text, g.officine_id, coalesce(g.o_nom, g.libelle), g.o_tel, g.o_wilaya, g.o_commune, v_res, v_qte,
                            CASE WHEN v_res = 'quantite' THEN d.peremption_proche END, coalesce(d.maj_le, g.maj_le);
    END LOOP;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 5. Qui a consulté mon stock ----
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 058 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_consultations') THEN
        RAISE NOTICE 'cloud_poste_reseau_consultations : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_consultations(p_certificat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, le timestamptz, officine text, cercle text, cle text, quantite_demandee integer, resultat text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    RETURN QUERY
        SELECT count(*) OVER (), c.le,
               -- Groupe du titulaire : l'officine est nommée ; autres cercles (lots suivants) : selon leurs règles d'anonymat
               CASE WHEN c.cercle = 'groupe' THEN coalesce(o.nom, f.libelle) ELSE NULL END,
               c.cercle, c.cle, c.quantite_demandee, c.resultat
        FROM reseau_consultation c
        JOIN officine f ON f.id = c.officine_cherche
        LEFT JOIN reseau_officine o ON o.officine_id = c.officine_cherche
        WHERE c.officine_consultee = v_off
        ORDER BY c.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- Droits : rien pour PUBLIC ; l'API centrale n'exécute que les deux fonctions du poste ----
REVOKE ALL ON FUNCTION cloud_reseau_adhesion_change(), cloud_reseau_pharmacie_change(), cloud_reseau_exiger_certificat(text),
    cloud_reseau_groupe_officines(uuid), cloud_poste_reseau_groupe(text, text, text, int), cloud_poste_reseau_consultations(text, int, int),
    cloud_reseau_consultation_ajout_seul() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_reseau_groupe(text, text, text, int), cloud_poste_reseau_consultations(text, int, int) TO pharma_cloud_api;
