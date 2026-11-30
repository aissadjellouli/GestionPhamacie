-- =====================================================================
-- 062 -- Réseau d'officines, lot RS4 : recherche dans les réseaux par défaut et les réseaux d'entraide, orientation des patients
--   (décision du titulaire du 2026-11-29 : coder RS4 maintenant, mais DÉSACTIVÉ par un réglage de l'éditeur, jusqu'à la levée des
--   conditions R1 à R5 : avis du CNOP, cadre légal de la cession entre officines, droit de la concurrence, hébergeur agréé, modèle
--   commercial).
--   * INTERRUPTEUR : reseau_rs4_reglage (une ligne), « RS4 activé », FAUX par défaut ; l'éditeur le change depuis ses écrans, avec un
--     code de confirmation (cloud_ecran_editeur_reseau_rs4_etat / cloud_ecran_editeur_reseau_rs4_regler). Tant qu'il est faux : le central refuse toute
--     recherche hors groupe (statut « indisponible_rs4 », AUCUNE donnée lue ni journalisée) et le poste n'affiche rien de RS4.
--     Les autres réglages de la ligne (limites par défaut) ne se changent que par script.
--   * cloud_poste_reseau_zone(certificat, réseau, n° d'enregistrement, code-barres, quantité) : recherche dans UN réseau de l'officine
--     (« defaut:<niveau> » ou « entraide:<uuid> »). Réponse OUI/NON seulement pour la quantité souhaitée (jamais une quantité réelle,
--     quel que soit le niveau réglé par l'officine consultée), plafond de quantité par officine (5 par défaut, réglable), réserve protégée,
--     exclusion des psychotropes et des produits sensibles SELON LA CATÉGORIE DU PRODUIT, officines proches d'abord (distance entre
--     les centres des communes, sinon niveau commun : commune, daïra, wilaya, région, national), 20 officines au plus, seules celles
--     qui peuvent fournir sont rendues. Réciprocité (l'officine qui cherche doit avoir activé le cercle), charte courante signée par les
--     deux officines, recherches suspendues refusées.
--   * Limites par défaut (reseau_rs4_reglage) : 50 recherches par jour et par officine (jour d'Algérie), 10 par minute, 3 quantités
--     différentes par produit et par réseau et par jour (anti-dichotomie : impossible de retrouver un stock en essayant 1, 2, 3...).
--     Chaque refus est journalisé (« limite », « rafale », « essais »).
--   * Journal : chaque recherche est notée en UNE SEULE instruction (une ligne « recherche » pour l'officine qui cherche + une ligne par
--     officine dont le stock du produit a été lu) ; la détection des abus (053, 059) tourne donc une fois par recherche.
--   * Détection des abus sur TOUTES les recherches, GROUPE compris (revues du 2026-11-29) : la recherche du groupe est notée elle aussi
--     en une seule instruction, avec le réseau « groupe » ; essais de quantités, limites atteintes et réciprocité y sont signalés. Dans
--     le groupe du titulaire (aucune restriction par défaut, décision du titulaire), un signalement reste un RAPPEL d'information :
--     jamais de suspension, de vote ni de dossier. QUESTION AU TITULAIRE : voir docs/regles-metier.md (2026-11-29, RS4).
--   * Dépassement d'une limite (jour, minute, essais, ou limite de l'officine consultée) : le titulaire de chaque officine consultée (sans nommer
--     celle qui cherche) et celui de l'officine qui cherche sont prévenus, au plus une fois par jour et par couple (reseau_limite_notifiee).
--   * L'éditeur règle les limites à l'écran (cloud_ecran_editeur_reseau_rs4_limites : bornes contrôlées, code de confirmation, journal) ; l'ACTIVATION
--     exige en plus la case « Les conditions R1 à R5 sont levées », vérifiée ici (statut « conditions »).
--   * cloud_poste_reseau_rs4_etat(certificat) : état de l'interrupteur et réseaux dans lesquels l'officine peut chercher (clé « defaut:... »
--     ou « entraide:... », libellé, prêt ou non) ; interrupteur faux = une seule ligne, rien d'autre.
--   * Adresse de l'officine (miroir pharmacie) copiée dans le résumé reseau_officine par un déclencheur séparé (orientation des patients :
--     nom, adresse, téléphone ; jamais de donnée du patient).
--   Redéfinitions (gardes de rejeu ajoutées aux scripts 053, 058 et 059) : cloud_reseau_libelle, cloud_reseau_faits, cloud_reseau_palier,
--   cloud_poste_reseau_groupe, cloud_poste_reseau_consultations. Aucun droit direct sur les tables ; rôle pharma_cloud_api : les deux
--   fonctions du poste ; rôle pharma_cloud_ecrans : les deux fonctions de l'éditeur.
--   Prérequis : 061. Idempotent. À passer après 061.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_poste_reseau_mes_reseaux(text)') IS NULL OR to_regclass('public.reseau_groupe_confirmation') IS NULL THEN
        RAISE EXCEPTION 'Script 061 absent : le passer avant 062. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Réglage de l'éditeur (une ligne) ----
CREATE TABLE IF NOT EXISTS reseau_rs4_reglage (
    id               smallint PRIMARY KEY CHECK (id = 1),
    active           boolean NOT NULL DEFAULT false,
    limite_jour      integer NOT NULL DEFAULT 50 CHECK (limite_jour BETWEEN 1 AND 1000),
    limite_minute    integer NOT NULL DEFAULT 10 CHECK (limite_minute BETWEEN 1 AND 100),
    essais_quantites integer NOT NULL DEFAULT 3 CHECK (essais_quantites BETWEEN 1 AND 10),
    plafond_defaut   integer NOT NULL DEFAULT 5 CHECK (plafond_defaut BETWEEN 1 AND 20),
    resultats_max    integer NOT NULL DEFAULT 20 CHECK (resultats_max BETWEEN 5 AND 50),
    modifie_le       timestamptz NOT NULL DEFAULT now(),
    modifie_par      uuid REFERENCES compte_distant (id)
);
COMMENT ON TABLE reseau_rs4_reglage IS 'Réseau RS4 (script 062) : interrupteur « RS4 activé » (faux par défaut, changé par l''éditeur avec un code de confirmation) et limites par défaut des recherches hors groupe ; aucun droit direct.';
INSERT INTO reseau_rs4_reglage (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

-- Notifications de dépassement de limite : au plus une par jour (jour d'Algérie) et par couple d'officines (P4.2, P4.3)
CREATE TABLE IF NOT EXISTS reseau_limite_notifiee (
    officine_cherche   uuid NOT NULL REFERENCES officine (id),
    officine_consultee uuid NOT NULL REFERENCES officine (id),
    jour               date NOT NULL,
    PRIMARY KEY (officine_cherche, officine_consultee, jour)
);
COMMENT ON TABLE reseau_limite_notifiee IS 'Réseau RS4 (script 062) : couples d''officines déjà prévenus d''un dépassement de limite un jour donné ; aucun droit direct.';
ALTER TABLE reseau_limite_notifiee ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON reseau_limite_notifiee FROM PUBLIC;
DO $droits$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN REVOKE ALL ON reseau_limite_notifiee FROM pharma_cloud_api; END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN REVOKE ALL ON reseau_limite_notifiee FROM pharma_cloud_ecrans; END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN REVOKE ALL ON reseau_limite_notifiee FROM pharma_cloud_etat; END IF;
END $droits$;

-- ---- 2. Journal des consultations : recherche, refus, réseau « groupe » ----
-- Garde de rejeu (script 069) : journal devenu reseau_consultation_detail (reseau_consultation : vue) ; rejouer ce script ensuite n'y touche plus.
DO $journal$ BEGIN
    IF to_regclass('public.reseau_consultation_detail') IS NOT NULL THEN
        RAISE NOTICE 'reseau_consultation : journal du script 069 gardé';
    ELSE
        ALTER TABLE reseau_consultation ADD COLUMN IF NOT EXISTS recherche_id uuid;
        COMMENT ON COLUMN reseau_consultation.recherche_id IS 'Script 062 : une recherche = une valeur (lignes de la même recherche) ; vide avant le 062.';
        CREATE INDEX IF NOT EXISTS ix_reseau_consultation_marqueur ON reseau_consultation (officine_cherche, le) WHERE resultat = 'recherche';
    END IF;
END $journal$;

DO $contraintes$
DECLARE r record; v_journal boolean := to_regclass('public.reseau_consultation_detail') IS NULL;
BEGIN
    -- Résultats : « recherche » (ligne de l'officine qui cherche), refus « limite » (jour), « rafale » (minute), « essais » (quantités)
    FOR r IN SELECT c.conname FROM pg_constraint c WHERE c.conrelid = 'reseau_consultation'::regclass AND c.contype = 'c'
                AND pg_get_constraintdef(c.oid) LIKE '%resultat%' AND pg_get_constraintdef(c.oid) NOT LIKE '%rafale%' LOOP
        EXECUTE format('ALTER TABLE reseau_consultation DROP CONSTRAINT %I', r.conname);
    END LOOP;
    -- (après le script 069, reseau_consultation est une vue : ses contraintes ne sont plus posées)
    IF v_journal AND NOT EXISTS (SELECT 1 FROM pg_constraint c WHERE c.conrelid = 'reseau_consultation'::regclass AND pg_get_constraintdef(c.oid) LIKE '%rafale%') THEN
        ALTER TABLE reseau_consultation ADD CONSTRAINT ck_reseau_consultation_resultat
            CHECK (resultat IN ('quantite', 'disponible', 'indisponible', 'limite', 'plafond', 'exclu', 'recherche', 'rafale', 'essais'));
    END IF;
    -- Réseau « groupe » accepté (consultation, signalement, période retenue)
    FOR r IN SELECT c.conrelid::regclass AS tbl, c.conname FROM pg_constraint c
             WHERE c.conrelid IN ('reseau_consultation'::regclass, 'reseau_signalement'::regclass, 'reseau_fait_retenu'::regclass) AND c.contype = 'c'
               AND pg_get_constraintdef(c.oid) LIKE '%entraide:%' AND pg_get_constraintdef(c.oid) NOT LIKE '%groupe%' LOOP
        EXECUTE format('ALTER TABLE %s DROP CONSTRAINT %I', r.tbl, r.conname);
    END LOOP;
    IF v_journal AND NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reseau_consultation_reseau' AND pg_get_constraintdef(oid) LIKE '%groupe%') THEN
        ALTER TABLE reseau_consultation ADD CONSTRAINT ck_reseau_consultation_reseau
            CHECK (reseau IS NULL OR reseau ~ '^(groupe|entraide:[0-9a-f-]{36}|defaut:(national|region|wilaya|daira|commune))$');
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reseau_signalement_reseau' AND pg_get_constraintdef(oid) LIKE '%groupe%') THEN
        ALTER TABLE reseau_signalement ADD CONSTRAINT ck_reseau_signalement_reseau
            CHECK (reseau ~ '^(groupe|entraide:[0-9a-f-]{36}|defaut:(national|region|wilaya|daira|commune))$');
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reseau_fait_retenu_reseau' AND pg_get_constraintdef(oid) LIKE '%groupe%') THEN
        ALTER TABLE reseau_fait_retenu ADD CONSTRAINT ck_reseau_fait_retenu_reseau
            CHECK (reseau ~ '^(groupe|entraide:[0-9a-f-]{36}|defaut:(national|region|wilaya|daira|commune))$');
    END IF;
END $contraintes$;

DO $droits$
BEGIN
    ALTER TABLE reseau_rs4_reglage ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON reseau_rs4_reglage FROM PUBLIC;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN REVOKE ALL ON reseau_rs4_reglage FROM pharma_cloud_api; END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN REVOKE ALL ON reseau_rs4_reglage FROM pharma_cloud_ecrans; END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN REVOKE ALL ON reseau_rs4_reglage FROM pharma_cloud_etat; END IF;
END $droits$;

-- Interrupteur lu par les fonctions (interne, jamais accordée)
CREATE OR REPLACE FUNCTION cloud_reseau_rs4_active() RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce((SELECT g.active FROM reseau_rs4_reglage g WHERE g.id = 1), false)
$$;

-- ---- 3. Adresse de l'officine dans le résumé (déclencheur séparé : aucune fonction existante redéfinie) ----
ALTER TABLE reseau_officine ADD COLUMN IF NOT EXISTS adresse text;
COMMENT ON COLUMN reseau_officine.adresse IS 'Adresse de l''officine (script 062, miroir pharmacie) : rendue aux officines d''un même réseau pour l''orientation des patients.';

-- Garde de rejeu (script 075) : fonction réécrite par le script 075 (règle unique de l'adresse, jamais tronquée) ; rejouer ce script
-- ensuite la réécrit dans sa forme du 075 (cloud_reseau_adresse_declencheurs), jamais dans l'ancienne.
DO $rejeu$ BEGIN
    IF to_regprocedure('public.cloud_reseau_adresse_declencheurs()') IS NOT NULL THEN
        PERFORM cloud_reseau_adresse_declencheurs();
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_pharmacie_adresse_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP <> 'DELETE' THEN
        UPDATE reseau_officine r SET adresse = left(nullif(btrim(NEW.adresse), ''), 300) WHERE r.officine_id = NEW.officine_id AND r.adresse IS DISTINCT FROM left(nullif(btrim(NEW.adresse), ''), 300);
    END IF;
    RETURN NULL;
END $$;
$def$;
    END IF;
END $rejeu$;
DROP TRIGGER IF EXISTS trg_reseau_pharmacie_adresse ON pharmacie;
CREATE TRIGGER trg_reseau_pharmacie_adresse AFTER INSERT OR UPDATE ON pharmacie FOR EACH ROW EXECUTE FUNCTION cloud_reseau_pharmacie_adresse_change();

DO $remplissage$
DECLARE o uuid;
BEGIN
    FOR o IN SELECT id FROM officine LOOP
        PERFORM set_config('app.officine_id', o::text, true);
        -- Garde de rejeu (script 075) : règle unique de l'adresse (jamais tronquée) quand le 075 est passé
        IF to_regprocedure('public.cloud_reseau_adresse_appliquer(uuid,text)') IS NOT NULL THEN
            PERFORM cloud_reseau_adresse_appliquer(o, p.adresse) FROM pharmacie p WHERE p.officine_id = o;
        ELSE
            UPDATE reseau_officine r SET adresse = left(nullif(btrim(p.adresse), ''), 300)
            FROM pharmacie p WHERE p.officine_id = o AND r.officine_id = o AND r.adresse IS DISTINCT FROM left(nullif(btrim(p.adresse), ''), 300);
        END IF;
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
END $remplissage$;

-- ---- 4. Libellé d'un réseau : « groupe » en plus (053) ----
CREATE OR REPLACE FUNCTION cloud_reseau_libelle(p_reseau text) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT CASE WHEN p_reseau = 'groupe' THEN 'groupe du titulaire'
                WHEN p_reseau LIKE 'entraide:%' THEN
                    coalesce('réseau d''entraide « ' || (SELECT e.intitule FROM reseau_entraide e WHERE e.id::text = substr(p_reseau, 10)) || ' »', 'réseau d''entraide')
                ELSE 'réseau par défaut ' || CASE substr(p_reseau, 8) WHEN 'national' THEN 'national' WHEN 'region' THEN 'de la région'
                    WHEN 'wilaya' THEN 'de la wilaya' WHEN 'daira' THEN 'de la daïra' ELSE 'de la commune' END END
$$;

-- ---- 5. Faits vérifiables (059) : le réseau « groupe » a son cercle ----
-- Garde de rejeu (script 066) : fonction redéfinie par le script 066 (exceptions de réglage par réseau) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_actif(uuid,text)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_faits') THEN
        RAISE NOTICE 'cloud_reseau_faits : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_faits(p_officine uuid, p_reseau text, OUT jours_limite integer, OUT essais_max integer, OUT sans_reciprocite integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_cercle text := CASE WHEN p_reseau = 'groupe' THEN 'groupe' WHEN p_reseau LIKE 'entraide:%' THEN 'sous_reseaux' ELSE 'zone' END;
        v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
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
    IF (v_s IS NULL OR v_s < v_jour) AND NOT EXISTS (SELECT 1 FROM reseau_cercle r WHERE r.officine_id = p_officine AND r.cercle = v_cercle AND r.actif) THEN
        SELECT count(*) INTO sans_reciprocite FROM reseau_consultation c
        WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.le >= v_debut;
    END IF;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 6. Paliers (059) : dans le groupe du titulaire, un signalement reste un rappel d'information (aucune sanction) ----
-- Garde de rejeu (script 077) : fonction redéfinie par le script 077 (« sans réciprocité » retirée) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_palier' AND prosrc LIKE '%Script 077%') THEN
        RAISE NOTICE 'cloud_reseau_palier : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_palier(p_signalement bigint) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE s reseau_signalement; n integer; v_palier text; v_libelle text; v_entraide uuid;
BEGIN
    SELECT * INTO s FROM reseau_signalement x WHERE x.id = p_signalement;
    v_libelle := cloud_reseau_libelle(s.reseau);
    SELECT count(*) INTO n FROM reseau_signalement x WHERE x.officine_id = s.officine_id AND x.reseau = s.reseau AND x.cree_le > now() - interval '30 days';
    IF s.reseau = 'groupe' THEN
        v_palier := 'rappel';
        PERFORM cloud_reseau_notifier(s.officine_id, 'rappel', left(format('Information (%s, %s) : %s. Faits : %s. Aucune sanction n''est prévue dans votre groupe ; ce message vous prévient seulement.',
            v_libelle, to_char(s.jour, 'DD/MM/YYYY'), cloud_reseau_regle_libelle(s.regle), s.faits), 400));
    ELSIF n <= 1 THEN
        v_palier := 'rappel';
        PERFORM cloud_reseau_notifier(s.officine_id, 'rappel', left(format('Rappel à l''ordre (%s, %s) : %s. Faits : %s. Une récidive peut mener à l''exclusion du réseau et au signalement aux membres.',
            v_libelle, to_char(s.jour, 'DD/MM/YYYY'), cloud_reseau_regle_libelle(s.regle), s.faits), 400));
    ELSIF n = 2 OR (s.reseau LIKE 'entraide:%' AND cloud_entraide_membres_actifs(substr(s.reseau, 10)::uuid) < 3) THEN
        v_palier := 'suspension';
        INSERT INTO reseau_suspension (reseau, officine_id, fin, signalement_id) VALUES (s.reseau, s.officine_id, now() + interval '7 days', s.id);
        PERFORM cloud_reseau_notifier(s.officine_id, 'suspension', left(format('Recherches suspendues 7 jours dans le %s : second signalement en 30 jours (%s). Une nouvelle récidive mène au vote d''expulsion ou à la décision de l''éditeur.',
            v_libelle, cloud_reseau_regle_libelle(s.regle)), 400));
    ELSIF s.reseau LIKE 'entraide:%' THEN
        v_palier := 'vote';
        v_entraide := substr(s.reseau, 10)::uuid;
        PERFORM cloud_reseau_ouvrir_vote(v_entraide, 'expulsion', s.officine_id, NULL, 'comportement_signale',
            left(format('%s signalements en 30 jours, dernier : %s', n, cloud_reseau_regle_libelle(s.regle)), 300), 'paliers', NULL, NULL);
    ELSE
        v_palier := 'dossier';
        INSERT INTO reseau_dossier (officine_id, niveau, signalements) VALUES (s.officine_id, substr(s.reseau, 8), n) ON CONFLICT DO NOTHING;
        UPDATE reseau_dossier d SET signalements = n WHERE d.officine_id = s.officine_id AND d.niveau = substr(s.reseau, 8) AND d.statut = 'ouvert';
        PERFORM cloud_reseau_notifier(s.officine_id, 'dossier', left(format('Récidive dans le %s (%s signalements en 30 jours) : le dossier est soumis à la décision de l''éditeur, qui peut vous exclure de ce réseau.',
            v_libelle, n), 400));
    END IF;
    UPDATE reseau_signalement SET palier = v_palier WHERE id = s.id;
    PERFORM cloud_journaliser(s.officine_id, NULL, 'reseau_signalement', left(format('signalement (%s, %s) : %s ; palier : %s', v_libelle, s.regle, s.faits, v_palier), 500));
    RETURN v_palier;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Dépassement d'une limite : prévient le titulaire de chaque officine consultée (sans nommer l'officine qui cherche) et celui de l'officine
-- qui cherche, au plus une fois par jour et par couple d'officines, par les ordres « reseau_message » existants (interne, jamais accordée)
CREATE OR REPLACE FUNCTION cloud_reseau_limite_prevenir(p_cherche uuid, p_consultees uuid[], p_reseau text) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE c uuid; v_neuf boolean := false; v_lib text := cloud_reseau_libelle(p_reseau);
        v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    FOREACH c IN ARRAY coalesce(p_consultees, ARRAY[]::uuid[]) LOOP
        IF c = p_cherche THEN CONTINUE; END IF;
        INSERT INTO reseau_limite_notifiee (officine_cherche, officine_consultee, jour) VALUES (p_cherche, c, v_jour) ON CONFLICT DO NOTHING;
        IF FOUND THEN
            v_neuf := true;
            PERFORM cloud_reseau_notifier(c, 'rappel', left(format('Limite de recherches dépassée dans le %s : une officine du réseau a atteint sa limite de recherches sur votre stock aujourd''hui. Aucune action n''est obligatoire ; vous pouvez désactiver ce partage depuis le poste.', v_lib), 400));
        END IF;
    END LOOP;
    IF v_neuf THEN
        PERFORM cloud_reseau_notifier(p_cherche, 'rappel', left(format('Limite de recherches atteinte dans le %s : les titulaires des officines concernées en sont informés (au plus une fois par jour et par officine). Reprise demain, ou contactez directement l''officine.', v_lib), 400));
    END IF;
END $$;

-- ---- 7. Recherche dans le groupe (058) : une seule instruction de journal, réseau « groupe » ----
-- Garde de rejeu (script 069) : fonction redéfinie par le script 069 (journal reseau_consultation_detail) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_groupe' AND prosrc LIKE '%Script 069%') THEN
        RAISE NOTICE 'cloud_poste_reseau_groupe : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_groupe(p_certificat text, p_num_enregistrement text, p_code_barre text, p_quantite int)
RETURNS TABLE (statut text, officine_id uuid, nom text, telephone text, wilaya_code text, commune text,
               resultat text, quantite integer, peremption_proche date, maj_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_cle text := cloud_reseau_cle(p_num_enregistrement, p_code_barre);
        v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
        v_psy boolean := false; v_sens boolean := false; v_rech uuid := gen_random_uuid(); v_rows jsonb;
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
    -- Catégorie du produit : résumés des officines qui le détiennent (indicateurs seuls), catalogue de l'officine qui cherche (RLS : la sienne)
    SELECT coalesce(bool_or(z.psychotrope), false), coalesce(bool_or(z.sensible), false) INTO v_psy, v_sens FROM reseau_disponibilite z WHERE z.cle = v_cle;
    IF NOT (v_psy AND v_sens) THEN
        SELECT v_psy OR coalesce(bool_or(nullif(btrim(p.liste_psychotrope), '') IS NOT NULL), false), v_sens OR coalesce(bool_or(coalesce(p.sensible, false)), false)
        INTO v_psy, v_sens FROM produit p
        WHERE p.officine_id = v_off AND p.sync_absente_le IS NULL AND cloud_reseau_cle(p.num_enregistrement, p.code_barre) = v_cle;
    END IF;
    -- Recherches comptées l'une après l'autre pour une même officine qui cherche (limites justes même en parallèle)
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_consultation:' || v_off::text, 0));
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
            WHEN g.recherches_jour IS NOT NULL AND (SELECT count(*) FROM reseau_consultation c
                   WHERE c.officine_cherche = v_off AND c.officine_consultee = g.officine_id AND c.cercle = 'groupe'
                     AND c.le >= v_debut AND c.resultat IN ('quantite', 'disponible', 'indisponible')) >= g.recherches_jour THEN 'limite'
            WHEN g.niveau = 'quantite' THEN 'quantite'
            WHEN u.util >= p_quantite THEN 'disponible' ELSE 'indisponible' END AS res) e
    ) x;
    -- Journal : une seule instruction pour toute la recherche (la détection des abus tourne une fois)
    IF jsonb_array_length(v_rows) > 0 THEN
        INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, recherche_id)
        SELECT v_off, (r ->> 'id')::uuid, 'groupe', v_cle, p_quantite, r ->> 'res', 'groupe', v_rech FROM jsonb_array_elements(v_rows) r;
    END IF;
    RETURN QUERY SELECT 'ok'::text, (r.v ->> 'id')::uuid, r.v ->> 'nom', r.v ->> 'tel', r.v ->> 'wilaya', r.v ->> 'commune', r.v ->> 'res',
                        (r.v ->> 'qte')::int, (r.v ->> 'per')::date, (r.v ->> 'maj')::timestamptz
                 FROM jsonb_array_elements(v_rows) WITH ORDINALITY r(v, n) ORDER BY r.n;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Qui a consulté mon stock : les lignes de l'officine qui cherche (recherche, refus) ne sont jamais montrées aux autres
-- Garde de rejeu (script 069) : fonction redéfinie par le script 069 (journal reseau_consultation_detail) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_consultations' AND prosrc LIKE '%Script 069%') THEN
        RAISE NOTICE 'cloud_poste_reseau_consultations : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_consultations(p_certificat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, le timestamptz, officine text, cercle text, cle text, quantite_demandee integer, resultat text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    RETURN QUERY
        SELECT count(*) OVER (), c.le,
               -- Groupe du titulaire : l'officine est nommée ; réseaux par défaut et d'entraide : jamais nommée
               CASE WHEN c.cercle = 'groupe' THEN coalesce(o.nom, f.libelle) ELSE NULL END,
               c.cercle, c.cle, c.quantite_demandee, c.resultat
        FROM reseau_consultation c
        JOIN officine f ON f.id = c.officine_cherche
        LEFT JOIN reseau_officine o ON o.officine_id = c.officine_cherche
        WHERE c.officine_consultee = v_off AND c.officine_cherche <> c.officine_consultee
        ORDER BY c.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 8. Recherche dans un réseau par défaut ou d'entraide ----
-- statut : ok ; indisponible_rs4 (interrupteur faux : rien n'est lu) ; reseau_inconnu (format ou réseau dont l'officine n'est pas membre) ;
-- non_adherent (cercle « zone » ou « sous_reseaux » non activé par l'officine qui cherche : réciprocité) ; charte (charte courante non
-- signée) ; suspendu (recherches suspendues dans ce réseau) ; produit_sans_cle ; quantite_invalide (1 à 20) ; limite (50 recherches du
-- jour), rafale (10 par minute), essais (plus de 3 quantités différentes du même produit dans ce réseau le même jour) : refus
-- journalisés ; produit_exclu (toutes les officines du réseau l'excluent selon sa catégorie).
-- Rend les officines qui PEUVENT fournir la quantité (resultat « disponible » toujours), 20 au plus, les plus proches d'abord.
-- Garde de rejeu (script 066) : fonction redéfinie par le script 066 (exceptions de réglage par réseau) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_actif(uuid,text)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_zone') THEN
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
    IF NOT EXISTS (SELECT 1 FROM reseau_cercle r WHERE r.officine_id = v_off AND r.cercle = v_cercle AND r.actif) THEN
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
                   r.exclure_psychotropes, r.exclure_sensibles, r.plafond_boites, r.reserve_boites, r.recherches_jour,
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
            JOIN reseau_cercle r ON r.officine_id = cand.id AND r.cercle = v_cercle AND r.actif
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

-- ---- 9. État de RS4 et réseaux de recherche de l'officine (poste) ----
-- Interrupteur faux : UNE ligne (actif faux), rien d'autre. Sinon : une ligne « actif vrai » sans réseau, puis un réseau par ligne.
-- pret : l'officine peut y chercher (cercle activé, charte courante signée).
-- Garde de rejeu (script 066) : fonction redéfinie par le script 066 (exceptions de réglage par réseau) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_actif(uuid,text)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_rs4_etat') THEN
        RAISE NOTICE 'cloud_poste_reseau_rs4_etat : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_reseau_rs4_etat(p_certificat text)
RETURNS TABLE (actif boolean, reseau text, libelle text, pret boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_charte boolean; v_zone boolean; v_entraide boolean;
BEGIN
    IF NOT cloud_reseau_rs4_active() THEN
        RETURN QUERY SELECT false, NULL::text, NULL::text, false;
        RETURN;
    END IF;
    v_charte := cloud_entraide_charte_signee(v_off);
    v_zone := EXISTS (SELECT 1 FROM reseau_cercle c WHERE c.officine_id = v_off AND c.cercle = 'zone' AND c.actif);
    v_entraide := EXISTS (SELECT 1 FROM reseau_cercle c WHERE c.officine_id = v_off AND c.cercle = 'sous_reseaux' AND c.actif);
    RETURN QUERY
    SELECT true, NULL::text, NULL::text, false
    UNION ALL
    SELECT true, 'defaut:' || p.niveau, p.libelle, v_charte AND v_zone
    FROM cloud_reseau_defaut_proposes(v_off) p
    JOIN reseau_defaut_adhesion a ON a.officine_id = v_off AND a.niveau = p.niveau AND a.code = p.code
    UNION ALL
    SELECT true, 'entraide:' || e.id::text, e.intitule, v_charte AND v_entraide
    FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
    WHERE m.officine_id = v_off;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 10. Écrans de l'éditeur : interrupteur « RS4 activé » ----
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_rs4_etat(p_empreinte_jeton text)
RETURNS TABLE (active boolean, modifie_le timestamptz, par text, limite_jour integer, limite_minute integer, essais_quantites integer,
               plafond_defaut integer, resultats_max integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT g.active, g.modifie_le, coalesce(c.nom, 'script d''installation'), g.limite_jour, g.limite_minute, g.essais_quantites, g.plafond_defaut, g.resultats_max
        FROM reseau_rs4_reglage g LEFT JOIN compte_distant c ON c.id = g.modifie_par WHERE g.id = 1;
END $$;

-- Changement de l'interrupteur. Statuts : ok, format (valeur absente), inchange (déjà dans cet état : aucun code consommé), conditions
-- (ACTIVATION sans la case « Les conditions R1 à R5 sont levées » : refusée ; la DÉSACTIVATION n'exige pas la case), puis ceux du code de
-- confirmation (faux, expire, epuise, aucun). Contrôles AVANT le code. Journal des accès de l'éditeur et journal de sécurité.
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_rs4_regler(p_empreinte_jeton text, p_active boolean, p_conditions boolean, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_actuel boolean;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_rs4_reglage', 0));
    SELECT g.active INTO v_actuel FROM reseau_rs4_reglage g WHERE g.id = 1;
    r := CASE WHEN p_active IS NULL THEN 'format' WHEN p_active = v_actuel THEN 'inchange'
              WHEN p_active AND NOT coalesce(p_conditions, false) THEN 'conditions' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'reseau_interrupteur', 'refus', 'reglage:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE reseau_rs4_reglage SET active = p_active, modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'reseau_interrupteur', 'ok', CASE WHEN p_active THEN 'active' ELSE 'desactive' END);
    PERFORM cloud_journaliser(NULL, NULL, CASE WHEN p_active THEN 'reseau_zone_activee' ELSE 'reseau_zone_desactivee' END,
        CASE WHEN p_active THEN 'recherche dans les réseaux (RS4) activée par l''éditeur, conditions R1 à R5 déclarées levées' ELSE 'recherche dans les réseaux (RS4) désactivée par l''éditeur' END);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Limites par défaut réglables par l'éditeur. Statuts : ok, format (valeur absente), limite_jour (1 à 1000), limite_minute (1 à 100),
-- essais (1 à 10), plafond (1 à 20), resultats (5 à 50), inchange (aucune valeur changée : aucun code consommé), puis ceux du code de
-- confirmation. Bornes contrôlées ici AVANT le code (et par les CHECK de la table). Journal des accès et journal de sécurité.
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_rs4_limites(p_empreinte_jeton text, p_limite_jour integer, p_limite_minute integer,
    p_essais integer, p_plafond integer, p_resultats integer, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; g reseau_rs4_reglage;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_rs4_reglage', 0));
    SELECT * INTO g FROM reseau_rs4_reglage x WHERE x.id = 1;
    r := CASE WHEN p_limite_jour IS NULL OR p_limite_minute IS NULL OR p_essais IS NULL OR p_plafond IS NULL OR p_resultats IS NULL THEN 'format'
              WHEN p_limite_jour NOT BETWEEN 1 AND 1000 THEN 'limite_jour'
              WHEN p_limite_minute NOT BETWEEN 1 AND 100 THEN 'limite_minute'
              WHEN p_essais NOT BETWEEN 1 AND 10 THEN 'essais'
              WHEN p_plafond NOT BETWEEN 1 AND 20 THEN 'plafond'
              WHEN p_resultats NOT BETWEEN 5 AND 50 THEN 'resultats'
              WHEN (p_limite_jour, p_limite_minute, p_essais, p_plafond, p_resultats) =
                   (g.limite_jour, g.limite_minute, g.essais_quantites, g.plafond_defaut, g.resultats_max) THEN 'inchange' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'reseau_limites', 'refus', 'reglage:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE reseau_rs4_reglage SET limite_jour = p_limite_jour, limite_minute = p_limite_minute, essais_quantites = p_essais, plafond_defaut = p_plafond,
        resultats_max = p_resultats, modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'reseau_limites', 'ok', 'limites');
    PERFORM cloud_journaliser(NULL, NULL, 'reseau_zone_limites', left(format('limites de recherche dans les réseaux (RS4) changées par l''éditeur : %s par jour (avant %s), %s par minute (avant %s), %s quantités (avant %s), plafond %s (avant %s), %s résultats (avant %s)',
        p_limite_jour, g.limite_jour, p_limite_minute, g.limite_minute, p_essais, g.essais_quantites, p_plafond, g.plafond_defaut, p_resultats, g.resultats_max), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 11. Droits : rien pour PUBLIC ----
REVOKE ALL ON FUNCTION cloud_reseau_rs4_active(), cloud_reseau_pharmacie_adresse_change(), cloud_reseau_libelle(text),
    cloud_reseau_faits(uuid, text), cloud_reseau_palier(bigint), cloud_poste_reseau_groupe(text, text, text, int),
    cloud_poste_reseau_consultations(text, int, int), cloud_poste_reseau_zone(text, text, text, text, int), cloud_poste_reseau_rs4_etat(text),
    cloud_ecran_editeur_reseau_rs4_etat(text), cloud_ecran_editeur_reseau_rs4_regler(text, boolean, boolean, text),
    cloud_ecran_editeur_reseau_rs4_limites(text, integer, integer, integer, integer, integer, text), cloud_reseau_limite_prevenir(uuid, uuid[], text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_reseau_groupe(text, text, text, int), cloud_poste_reseau_consultations(text, int, int),
    cloud_poste_reseau_zone(text, text, text, text, int), cloud_poste_reseau_rs4_etat(text) TO pharma_cloud_api;
GRANT EXECUTE ON FUNCTION cloud_ecran_editeur_reseau_rs4_etat(text), cloud_ecran_editeur_reseau_rs4_regler(text, boolean, boolean, text),
    cloud_ecran_editeur_reseau_rs4_limites(text, integer, integer, integer, integer, integer, text) TO pharma_cloud_ecrans;
