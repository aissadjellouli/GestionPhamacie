-- =====================================================================
-- 069 -- Réseaux d'officines : journal des consultations allégé, découpé par jour et purgé (décisions du titulaire du 2026-11-30)
--   Constat : le journal reseau_consultation (046, colonnes ajoutées par 053 et 062) grossissait trop : une recherche y écrit jusqu'à
--   200 lignes (une par officine dont le stock est lu, environ 55 en moyenne), mesuré 302 octets par ligne (textes répétés, 6 index),
--   sans aucune purge.
--   Décisions :
--   1. Détail gardé 92 jours, découpé par JOUR (partitions par plage sur la date « le », jour d'Africa/Algiers) ; purge par suppression des
--      partitions de plus de 92 jours (instantanée, jamais d'effacement ligne à ligne), notée au journal de sécurité.
--   2. Résumé quotidien gardé 6 ans civils (un résumé de l'année A est gardé jusqu'au 31/12 de A + 6) : reseau_consultation_jour (jour, officine consultée, niveau, officine qui cherche SEULEMENT dans le
--      groupe du titulaire, comptes de chaque réponse) et reseau_recherche_jour (recherches par officine qui cherche et par jour, pour
--      calibrer la limite de 50 recherches par jour).
--   3. Toujours une ligne par officine dont le stock a été lu.
--   4. Textes génériques dans des tables de référence (petits entiers, clés étrangères) : reseau_journal_niveau (groupe, entraide,
--      commune, daira, wilaya, region, national, cascade = ligne « recherche » de la cascade), reseau_journal_resultat (quantite,
--      disponible, indisponible, limite, plafond, exclu, recherche, rafale, essais), reseau_journal_produit (clé « N:… » / « C:… »,
--      alimentée à la volée, ajout seul). Réseau d'entraide : uuid seulement pour le niveau entraide.
--   5. Détail réduit au strict nécessaire (reseau_consultation_detail) : le, officine_cherche, officine_consultee, recherche_id, entraide,
--      produit, quantite, niveau, resultat ; ni id ni cercle (déduit du niveau) ; DEUX index : (officine_consultee, le DESC) pour « Qui a
--      consulté mon stock », trié par date ; (officine_cherche, le) pour les limites, la détection des abus et « Élargir ».
--   Partition manquante : partition par défaut (comme lot_recu, script 001) ; l'entretien quotidien range ses lignes dans leur jour
--   (partition détachée puis copiée, jamais effacée ligne à ligne) et crée les partitions des 7 prochains jours.
--   Compatibilité : vue reseau_consultation (anciennes colonnes : cercle déduit, réseau en texte, résultat et clé en texte, id = ordre
--   d'écriture) avec INSTEAD OF INSERT (anciens tests) et refus de toute modification. Les fonctions qui écrivent (groupe, recherche
--   réseau par réseau, cascade, refus) écrivent DIRECTEMENT dans le détail, en UNE instruction par recherche : la détection des abus
--   (déclencheur par instruction déplacé sur le détail) tourne une fois par recherche.
--   Redéfinitions (gardes de rejeu ajoutées aux scripts 046, 053, 059, 062, 066, 067 et 068) : cloud_poste_reseau_groupe et
--   cloud_poste_reseau_consultations (062), cloud_poste_reseau_zone et cloud_poste_reseau_cascade (068), cloud_reseau_faits et
--   cloud_reseau_faits_plainte (066), cloud_reseau_detecter (059). « Élargir » : la recherche précédente doit dater de moins de 24 heures.
--   Entretien : cloud_reseau_journal_entretenir() (SECURITY DEFINER), appelée chaque jour par le service d'arrière-plan de l'API centrale
--   (EntretienJournalReseau : au démarrage puis toutes les 24 h) ; seule fonction nouvelle accordée à pharma_cloud_api.
--   Reprise des lignes existantes (textes convertis, contrôle avant toute écriture, même nombre de lignes), en une transaction.
--   Prérequis : 068. Retour : retour/069_…_retour.sql. Idempotent. Obligation légale de conservation : À VÉRIFIER (docs/regles-metier.md).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_cascade'
                   AND (prosrc LIKE '%Script 068%' OR prosrc LIKE '%Script 069%')) THEN
        RAISE EXCEPTION 'Script 068 absent : le passer avant 069. Rien n''a été modifié.';
    END IF;
    IF current_setting('server_version_num')::int < 180000 THEN
        RAISE EXCEPTION 'PostgreSQL 18 exigé. Rien n''a été modifié.';
    END IF;
END $prerequis$;

BEGIN;

-- ---- 1. Tables de référence (petits entiers ; aucun droit direct) ----
CREATE TABLE IF NOT EXISTS reseau_journal_niveau (
    id     smallint PRIMARY KEY,
    code   text NOT NULL UNIQUE,
    cercle text NOT NULL CHECK (cercle IN ('groupe', 'sous_reseaux', 'zone'))
);
COMMENT ON TABLE reseau_journal_niveau IS 'Réseau d''officines (script 069) : niveau d''une consultation (groupe, entraide, commune, daira, wilaya, region, national ; cascade = ligne « recherche » de la cascade) et cercle déduit ; aucun droit direct.';
INSERT INTO reseau_journal_niveau (id, code, cercle) VALUES
    (1, 'groupe', 'groupe'), (2, 'entraide', 'sous_reseaux'), (3, 'commune', 'zone'), (4, 'daira', 'zone'), (5, 'wilaya', 'zone'),
    (6, 'region', 'zone'), (7, 'national', 'zone'), (8, 'cascade', 'zone')
ON CONFLICT (id) DO NOTHING;

CREATE TABLE IF NOT EXISTS reseau_journal_resultat (
    id   smallint PRIMARY KEY,
    code text NOT NULL UNIQUE
);
COMMENT ON TABLE reseau_journal_resultat IS 'Réseau d''officines (script 069) : réponse d''une consultation (quantite, disponible, indisponible, limite, plafond, exclu ; recherche, rafale, essais pour la ligne de l''officine qui cherche) ; aucun droit direct.';
INSERT INTO reseau_journal_resultat (id, code) VALUES
    (1, 'quantite'), (2, 'disponible'), (3, 'indisponible'), (4, 'limite'), (5, 'plafond'), (6, 'exclu'), (7, 'recherche'), (8, 'rafale'), (9, 'essais')
ON CONFLICT (id) DO NOTHING;

CREATE TABLE IF NOT EXISTS reseau_journal_produit (
    id  integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    cle text NOT NULL UNIQUE CHECK (cle ~ '^[NC]:.+$')
);
COMMENT ON TABLE reseau_journal_produit IS 'Réseau d''officines (script 069) : clé produit commune (« N:… » ou « C:… », cloud_reseau_cle) remplacée dans le journal par un identifiant entier ; alimentée à la volée ; ajout seul ; aucun droit direct.';

DO $controle$
BEGIN
    IF (SELECT count(*) FROM reseau_journal_niveau) <> 8 OR EXISTS (SELECT 1 FROM reseau_journal_niveau n
        WHERE (n.id, n.code, n.cercle) NOT IN ((1, 'groupe', 'groupe'), (2, 'entraide', 'sous_reseaux'), (3, 'commune', 'zone'), (4, 'daira', 'zone'),
                                              (5, 'wilaya', 'zone'), (6, 'region', 'zone'), (7, 'national', 'zone'), (8, 'cascade', 'zone')))
       OR (SELECT count(*) FROM reseau_journal_resultat) NOT IN (9, 10) OR EXISTS (SELECT 1 FROM reseau_journal_resultat r
        WHERE (r.id, r.code) NOT IN ((1, 'quantite'), (2, 'disponible'), (3, 'indisponible'), (4, 'limite'), (5, 'plafond'), (6, 'exclu'),
                                     (7, 'recherche'), (8, 'rafale'), (9, 'essais'), (10, 'majorite'))) THEN
        -- (10, 'majorite') : ajoutée par le script 130 (rejeu de ce script après le 130)
        RAISE EXCEPTION 'Tables de référence du journal modifiées à la main : rien n''a été modifié.';
    END IF;
END $controle$;

-- ---- 2. Détail découpé par jour (aucun droit direct) ----
-- Ordre des colonnes choisi pour l'alignement (horodatage, identifiants, puis entiers) ; entraide vide hors niveau « entraide » ;
-- recherche_id vide seulement pour les lignes écrites avant le script 062 (reprises telles quelles).
CREATE TABLE IF NOT EXISTS reseau_consultation_detail (
    le                 timestamptz NOT NULL DEFAULT now(),
    officine_cherche   uuid NOT NULL CONSTRAINT fk_reseau_consultation_detail_cherche REFERENCES officine (id),
    officine_consultee uuid NOT NULL CONSTRAINT fk_reseau_consultation_detail_consultee REFERENCES officine (id),
    recherche_id       uuid,
    entraide           uuid,
    produit            integer NOT NULL CONSTRAINT fk_reseau_consultation_detail_produit REFERENCES reseau_journal_produit (id),
    quantite           smallint NOT NULL CONSTRAINT ck_reseau_consultation_detail_quantite CHECK (quantite BETWEEN 1 AND 999),
    niveau             smallint NOT NULL CONSTRAINT fk_reseau_consultation_detail_niveau REFERENCES reseau_journal_niveau (id),
    resultat           smallint NOT NULL CONSTRAINT fk_reseau_consultation_detail_resultat REFERENCES reseau_journal_resultat (id),
    CONSTRAINT ck_reseau_consultation_detail_entraide CHECK ((niveau = 2) = (entraide IS NOT NULL))
) PARTITION BY RANGE (le);
COMMENT ON TABLE reseau_consultation_detail IS 'Réseau d''officines (script 069) : journal des consultations, une ligne par officine dont le stock a été lu (et une ligne pour l''officine qui cherche : recherche ou refus) ; une partition par jour d''Algérie, gardée 92 jours ; ajout seul ; aucun droit direct.';
CREATE TABLE IF NOT EXISTS reseau_consultation_detail_defaut PARTITION OF reseau_consultation_detail DEFAULT;
CREATE INDEX IF NOT EXISTS ix_reseau_consultation_detail_consultee ON reseau_consultation_detail (officine_consultee, le DESC);
CREATE INDEX IF NOT EXISTS ix_reseau_consultation_detail_cherche ON reseau_consultation_detail (officine_cherche, le);

-- ---- 3. Résumés quotidiens, gardés 6 ans civils (année A gardée jusqu'au 31/12 de A + 6) (aucun droit direct) ----
CREATE TABLE IF NOT EXISTS reseau_consultation_jour (
    officine_consultee uuid NOT NULL CONSTRAINT fk_reseau_consultation_jour_consultee REFERENCES officine (id),
    officine_cherche   uuid CONSTRAINT fk_reseau_consultation_jour_cherche REFERENCES officine (id),
    jour               date NOT NULL,
    niveau             smallint NOT NULL CONSTRAINT fk_reseau_consultation_jour_niveau REFERENCES reseau_journal_niveau (id),
    quantite           integer NOT NULL,
    disponible         integer NOT NULL,
    indisponible       integer NOT NULL,
    limite             integer NOT NULL,
    plafond            integer NOT NULL,
    exclu              integer NOT NULL,
    CONSTRAINT ck_reseau_consultation_jour_cherche CHECK (officine_cherche IS NULL OR niveau = 1)
);
COMMENT ON TABLE reseau_consultation_jour IS 'Réseau d''officines (script 069) : résumé quotidien des consultations de chaque officine (jour d''Algérie, niveau ; officine qui cherche seulement dans le groupe du titulaire ; nombre de chaque réponse), gardé 6 ans civils (jusqu''au 31/12 de l''année + 6) ; aucun droit direct.';
CREATE UNIQUE INDEX IF NOT EXISTS ux_reseau_consultation_jour ON reseau_consultation_jour (jour, officine_consultee, niveau, officine_cherche) NULLS NOT DISTINCT;

CREATE TABLE IF NOT EXISTS reseau_recherche_jour (
    officine_cherche    uuid NOT NULL CONSTRAINT fk_reseau_recherche_jour_cherche REFERENCES officine (id),
    jour                date NOT NULL,
    recherches          integer NOT NULL,
    recherches_comptees integer NOT NULL,
    refus_limite        integer NOT NULL,
    refus_rafale        integer NOT NULL,
    refus_essais        integer NOT NULL,
    officines_lues      integer NOT NULL,
    PRIMARY KEY (jour, officine_cherche)
);
COMMENT ON TABLE reseau_recherche_jour IS 'Réseau d''officines (script 069) : recherches de chaque officine par jour d''Algérie (toutes, celles comptées par la limite de recherches par jour, refus limite / rafale / essais, stocks lus), pour calibrer les limites ; gardé 6 ans civils (jusqu''au 31/12 de l''année + 6) ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS reseau_journal_jour_resume (
    jour      date PRIMARY KEY,
    lignes    bigint NOT NULL,
    resume_le timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE reseau_journal_jour_resume IS 'Réseau d''officines (script 069) : jours du journal déjà résumés (nombre de lignes du détail) ; un jour n''est résumé qu''une fois, terminé depuis une heure au moins ; aucun droit direct.';

-- ---- 4. Gardes d'ajout seul ----
-- Conservation des résumés (décision du 2026-11-30) : 6 ans comptés jusqu'à la fin de l'année civile ; un résumé de l'année A est gardé
-- jusqu'au 31/12 de A + 6. Premier jour encore gardé : 1er janvier de (année courante - 6), jour d'Algérie.
CREATE OR REPLACE FUNCTION cloud_reseau_journal_resume_limite() RETURNS date
LANGUAGE sql STABLE SET search_path = public, pg_temp AS $$
    SELECT make_date(extract(year FROM (now() AT TIME ZONE 'Africa/Algiers'))::int - 6, 1, 1)
$$;
CREATE OR REPLACE FUNCTION cloud_reseau_journal_ajout_seul() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION '% : journal en ajout seul (script 069)', TG_TABLE_NAME;
END $$;
-- Résumés : seule la purge de cloud_reseau_journal_entretenir (années civiles terminées depuis plus de 6 ans) supprime des lignes
CREATE OR REPLACE FUNCTION cloud_reseau_journal_resume_garde() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' AND current_setting('pharma.reseau_journal_purge', true) = 'oui'
       AND OLD.jour < cloud_reseau_journal_resume_limite() THEN
        RETURN OLD;
    END IF;
    RAISE EXCEPTION '% : résumé en ajout seul (purge des années civiles terminées depuis plus de 6 ans par cloud_reseau_journal_entretenir seulement)', TG_TABLE_NAME;
END $$;
DO $gardes$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['reseau_journal_niveau', 'reseau_journal_resultat', 'reseau_journal_produit', 'reseau_consultation_detail'] LOOP
        EXECUTE format('DROP TRIGGER IF EXISTS trg_%s_ajout_seul ON %I', t, t);
    END LOOP;
    FOREACH t IN ARRAY ARRAY['reseau_consultation_jour', 'reseau_recherche_jour', 'reseau_journal_jour_resume'] LOOP
        EXECUTE format('DROP TRIGGER IF EXISTS trg_%s_garde ON %I', t, t);
        EXECUTE format('CREATE TRIGGER trg_%s_garde BEFORE UPDATE OR DELETE ON %I FOR EACH ROW EXECUTE FUNCTION cloud_reseau_journal_resume_garde()', t, t);
    END LOOP;
END $gardes$;
CREATE TRIGGER trg_reseau_journal_niveau_ajout_seul BEFORE UPDATE OR DELETE ON reseau_journal_niveau FOR EACH ROW EXECUTE FUNCTION cloud_reseau_journal_ajout_seul();
CREATE TRIGGER trg_reseau_journal_resultat_ajout_seul BEFORE UPDATE OR DELETE ON reseau_journal_resultat FOR EACH ROW EXECUTE FUNCTION cloud_reseau_journal_ajout_seul();
CREATE TRIGGER trg_reseau_journal_produit_ajout_seul BEFORE UPDATE OR DELETE ON reseau_journal_produit FOR EACH ROW EXECUTE FUNCTION cloud_reseau_journal_ajout_seul();
-- Même nom qu'avant le 069 (046) : le détail est en ajout seul
DROP TRIGGER IF EXISTS trg_reseau_consultation_ajout_seul ON reseau_consultation_detail;
CREATE TRIGGER trg_reseau_consultation_ajout_seul BEFORE UPDATE OR DELETE ON reseau_consultation_detail
    FOR EACH ROW EXECUTE FUNCTION cloud_reseau_journal_ajout_seul();

-- ---- 5. Fonctions internes (jamais accordées) ----
-- Conversions pures (aucune table lue) : sans « SET search_path », pour rester légères (appelées pour chaque ligne écrite ; la fonction en
-- SQL est intégrée à la requête par le planificateur)
-- Réseau en texte (« groupe », « entraide:<uuid> », « defaut:<niveau> » ; vide = ligne « recherche » de la cascade) → niveau et réseau
-- d'entraide ; le cercle, s'il est donné, doit correspondre. Refus clair sinon.
CREATE OR REPLACE FUNCTION cloud_reseau_journal_niveau(p_reseau text, p_cercle text DEFAULT NULL, OUT niveau smallint, OUT entraide uuid)
LANGUAGE plpgsql IMMUTABLE AS $$
BEGIN
    IF p_reseau = 'groupe' OR (p_reseau IS NULL AND p_cercle = 'groupe') THEN
        niveau := 1;
    ELSIF p_reseau ~ '^entraide:[0-9a-f-]{36}$' THEN
        niveau := 2; entraide := substr(p_reseau, 10)::uuid;
    ELSIF p_reseau ~ '^defaut:(commune|daira|wilaya|region|national)$' THEN
        niveau := CASE substr(p_reseau, 8) WHEN 'commune' THEN 3 WHEN 'daira' THEN 4 WHEN 'wilaya' THEN 5 WHEN 'region' THEN 6 ELSE 7 END;
    ELSIF p_reseau IS NULL AND p_cercle = 'zone' THEN
        niveau := 8;
    ELSE
        RAISE EXCEPTION 'journal des consultations : réseau non reconnu (%, cercle %)', coalesce(p_reseau, 'vide'), coalesce(p_cercle, 'vide');
    END IF;
    IF p_cercle IS NOT NULL AND p_cercle <> (CASE niveau WHEN 1 THEN 'groupe' WHEN 2 THEN 'sous_reseaux' ELSE 'zone' END) THEN
        RAISE EXCEPTION 'journal des consultations : cercle % incompatible avec le réseau %', p_cercle, coalesce(p_reseau, 'vide');
    END IF;
END $$;

-- Niveau et réseau d'entraide → réseau en texte (vide pour la ligne « recherche » de la cascade)
CREATE OR REPLACE FUNCTION cloud_reseau_journal_reseau(p_niveau smallint, p_entraide uuid) RETURNS text
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_niveau WHEN 1 THEN 'groupe' WHEN 2 THEN 'entraide:' || p_entraide::text WHEN 3 THEN 'defaut:commune' WHEN 4 THEN 'defaut:daira'
                         WHEN 5 THEN 'defaut:wilaya' WHEN 6 THEN 'defaut:region' WHEN 7 THEN 'defaut:national' END
$$;

-- Réponse en texte → identifiant
-- Garde de rejeu (script 130) : fonction redéfinie par le script 130 (réponse « majorite ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_journal_resultat' AND prosrc LIKE '%Script 130%') THEN
        RAISE NOTICE 'cloud_reseau_journal_resultat : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_journal_resultat(p_code text) RETURNS smallint
LANGUAGE plpgsql IMMUTABLE AS $$
BEGIN
    RETURN CASE p_code WHEN 'quantite' THEN 1 WHEN 'disponible' THEN 2 WHEN 'indisponible' THEN 3 WHEN 'limite' THEN 4 WHEN 'plafond' THEN 5
                       WHEN 'exclu' THEN 6 WHEN 'recherche' THEN 7 WHEN 'rafale' THEN 8 WHEN 'essais' THEN 9
                       ELSE cloud_reseau_journal_refus('réponse non reconnue : ' || coalesce(p_code, 'vide')) END;
END $$;
$def$;
    END IF;
END $rejeu$;
CREATE OR REPLACE FUNCTION cloud_reseau_journal_refus(p_message text) RETURNS smallint
LANGUAGE plpgsql IMMUTABLE AS $$
BEGIN
    RAISE EXCEPTION 'journal des consultations : %', p_message;
END $$;

-- Clé produit → identifiant (créé à la volée ; deux recherches simultanées du même produit nouveau : une seule ligne)
CREATE OR REPLACE FUNCTION cloud_reseau_journal_produit(p_cle text) RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v integer;
BEGIN
    SELECT p.id INTO v FROM reseau_journal_produit p WHERE p.cle = p_cle;
    IF v IS NULL THEN
        INSERT INTO reseau_journal_produit (cle) VALUES (p_cle) ON CONFLICT (cle) DO NOTHING RETURNING id INTO v;
        IF v IS NULL THEN
            SELECT p.id INTO v FROM reseau_journal_produit p WHERE p.cle = p_cle;
        END IF;
    END IF;
    RETURN v;
END $$;

-- Partition d'un jour d'Algérie ; rien si elle existe ou si la partition par défaut a déjà des lignes de ce jour (rangées par l'entretien)
CREATE OR REPLACE FUNCTION cloud_reseau_journal_partition(p_jour date) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_nom text := 'reseau_consultation_detail_j' || to_char(p_jour, 'YYYYMMDD');
        v_de timestamptz := p_jour::timestamp AT TIME ZONE 'Africa/Algiers';
        v_a timestamptz := (p_jour + 1)::timestamp AT TIME ZONE 'Africa/Algiers';
BEGIN
    IF to_regclass('public.' || v_nom) IS NOT NULL THEN
        RETURN false;
    END IF;
    IF EXISTS (SELECT 1 FROM reseau_consultation_detail_defaut x WHERE x.le >= v_de AND x.le < v_a) THEN
        RETURN false;
    END IF;
    EXECUTE format('CREATE TABLE %I PARTITION OF reseau_consultation_detail FOR VALUES FROM (%L) TO (%L)', v_nom, v_de, v_a);
    RETURN true;
END $$;

-- Lignes tombées dans la partition par défaut (entretien arrêté plus de 7 jours) : la partition par défaut est DÉTACHÉE, une partition
-- neuve la remplace, les lignes sont copiées dans la partition de leur jour, puis l'ancienne est supprimée (aucun effacement ligne à
-- ligne ; détection des abus non relancée : copie directe dans les partitions)
CREATE OR REPLACE FUNCTION cloud_reseau_journal_reclasser() RETURNS bigint
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d date; n bigint := 0; m bigint; v_total bigint;
BEGIN
    SELECT count(*) INTO v_total FROM reseau_consultation_detail_defaut;
    IF v_total = 0 THEN
        RETURN 0;
    END IF;
    ALTER TABLE reseau_consultation_detail DETACH PARTITION reseau_consultation_detail_defaut;
    ALTER TABLE reseau_consultation_detail_defaut RENAME TO reseau_consultation_detail_a_ranger;
    CREATE TABLE reseau_consultation_detail_defaut PARTITION OF reseau_consultation_detail DEFAULT;
    FOR d IN SELECT DISTINCT (x.le AT TIME ZONE 'Africa/Algiers')::date FROM reseau_consultation_detail_a_ranger x ORDER BY 1 LOOP
        PERFORM cloud_reseau_journal_partition(d);
        EXECUTE format('INSERT INTO %I SELECT * FROM reseau_consultation_detail_a_ranger x WHERE x.le >= %L AND x.le < %L',
                       'reseau_consultation_detail_j' || to_char(d, 'YYYYMMDD'),
                       d::timestamp AT TIME ZONE 'Africa/Algiers', (d + 1)::timestamp AT TIME ZONE 'Africa/Algiers');
        GET DIAGNOSTICS m = ROW_COUNT;
        n := n + m;
    END LOOP;
    IF n <> v_total THEN
        RAISE EXCEPTION 'journal des consultations : % ligne(s) rangée(s) sur % ; rien n''a été modifié', n, v_total;
    END IF;
    DROP TABLE reseau_consultation_detail_a_ranger;
    PERFORM cloud_journaliser(NULL, NULL, 'reseau_journal_reclasse',
        format('journal des consultations : %s ligne(s) de la partition par défaut rangée(s) dans leur jour', n));
    RETURN n;
END $$;

-- Résumé d'un jour (une seule fois) ; rend le nombre de lignes du détail de ce jour
-- Garde de rejeu (script 130) : fonction redéfinie par le script 130 (réponse « majorite ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_journal_resumer' AND prosrc LIKE '%Script 130%') THEN
        RAISE NOTICE 'cloud_reseau_journal_resumer : définition plus récente gardée';
    ELSE
        EXECUTE $def$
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
    -- Consultations reçues : l'officine qui cherche n'est gardée que dans le groupe du titulaire
    INSERT INTO reseau_consultation_jour (officine_consultee, officine_cherche, jour, niveau, quantite, disponible, indisponible, limite, plafond, exclu)
    SELECT c.officine_consultee, CASE WHEN c.niveau = 1 THEN c.officine_cherche END, p_jour, c.niveau,
           count(*) FILTER (WHERE c.resultat = 1), count(*) FILTER (WHERE c.resultat = 2), count(*) FILTER (WHERE c.resultat = 3),
           count(*) FILTER (WHERE c.resultat = 4), count(*) FILTER (WHERE c.resultat = 5), count(*) FILTER (WHERE c.resultat = 6)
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
$def$;
    END IF;
END $rejeu$;

-- ---- 6. Entretien quotidien (service d'arrière-plan de l'API centrale, au démarrage puis toutes les 24 h) ----
-- Rangement de la partition par défaut, partitions des 7 prochains jours, résumé des jours terminés (depuis une heure au moins), suppression
-- des partitions de plus de 92 jours (jour résumé d'abord) et des résumés des années civiles terminées depuis plus de 6 ans, chaque purge notée au journal de sécurité.
-- Un seul entretien à la fois ; verrou attendu 10 s au plus (une étape bloquée est reprise le lendemain : statut « partiel »).
CREATE OR REPLACE FUNCTION cloud_reseau_journal_entretenir(OUT statut text, OUT partitions_creees integer, OUT jours_resumes integer,
    OUT partitions_supprimees integer, OUT resumes_supprimes bigint, OUT lignes_rangees bigint)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date; d date; r record; n bigint; v_lignes bigint;
BEGIN
    statut := 'ok'; partitions_creees := 0; jours_resumes := 0; partitions_supprimees := 0; resumes_supprimes := 0; lignes_rangees := 0;
    IF NOT pg_try_advisory_xact_lock(hashtextextended('reseau_journal_entretien', 0)) THEN
        statut := 'deja_en_cours';
        RETURN;
    END IF;
    PERFORM set_config('lock_timeout', '10s', true);
    -- 1. Lignes tombées dans la partition par défaut
    BEGIN
        lignes_rangees := cloud_reseau_journal_reclasser();
    EXCEPTION WHEN lock_not_available THEN
        statut := 'partiel';
    END;
    -- 2. Partitions d'aujourd'hui et des 7 prochains jours
    FOR d IN SELECT g::date FROM generate_series(v_jour::timestamp, (v_jour + 7)::timestamp, interval '1 day') g LOOP
        BEGIN
            IF cloud_reseau_journal_partition(d) THEN
                partitions_creees := partitions_creees + 1;
            END IF;
        EXCEPTION WHEN lock_not_available THEN
            statut := 'partiel';
        END;
    END LOOP;
    -- 3. Résumé des jours terminés depuis une heure au moins, encore dans le détail
    FOR d IN SELECT x.jour FROM (
                 SELECT to_date(substr(c.relname, 29), 'YYYYMMDD') AS jour FROM pg_inherits i JOIN pg_class c ON c.oid = i.inhrelid
                 WHERE i.inhparent = 'reseau_consultation_detail'::regclass AND c.relname ~ '^reseau_consultation_detail_j[0-9]{8}$') x
             WHERE x.jour < v_jour AND ((x.jour + 1)::timestamp AT TIME ZONE 'Africa/Algiers') + interval '1 hour' <= now()
               AND NOT EXISTS (SELECT 1 FROM reseau_journal_jour_resume s WHERE s.jour = x.jour)
             ORDER BY 1 LOOP
        PERFORM cloud_reseau_journal_resumer(d);
        jours_resumes := jours_resumes + 1;
    END LOOP;
    -- 4. Détail de plus de 92 jours : partition supprimée (jamais d'effacement ligne à ligne)
    FOR r IN SELECT c.relname, to_date(substr(c.relname, 29), 'YYYYMMDD') AS jour FROM pg_inherits i JOIN pg_class c ON c.oid = i.inhrelid
             WHERE i.inhparent = 'reseau_consultation_detail'::regclass AND c.relname ~ '^reseau_consultation_detail_j[0-9]{8}$'
               AND to_date(substr(c.relname, 29), 'YYYYMMDD') < v_jour - 92
             ORDER BY 2 LOOP
        BEGIN
            v_lignes := cloud_reseau_journal_resumer(r.jour);
            EXECUTE format('DROP TABLE %I', r.relname);
            PERFORM cloud_journaliser(NULL, NULL, 'reseau_journal_purge',
                format('journal des consultations : détail du %s supprimé (%s ligne(s) ; conservation 92 jours, résumé gardé 6 ans civils)', to_char(r.jour, 'DD/MM/YYYY'), v_lignes));
            partitions_supprimees := partitions_supprimees + 1;
        EXCEPTION WHEN lock_not_available THEN
            statut := 'partiel';
        END;
    END LOOP;
    -- 5. Résumés des années civiles terminées depuis plus de 6 ans (année A gardée jusqu'au 31/12 de A + 6)
    PERFORM set_config('pharma.reseau_journal_purge', 'oui', true);
    DELETE FROM reseau_consultation_jour s WHERE s.jour < cloud_reseau_journal_resume_limite();
    GET DIAGNOSTICS n = ROW_COUNT;
    resumes_supprimes := n;
    DELETE FROM reseau_recherche_jour s WHERE s.jour < cloud_reseau_journal_resume_limite();
    GET DIAGNOSTICS n = ROW_COUNT;
    resumes_supprimes := resumes_supprimes + n;
    DELETE FROM reseau_journal_jour_resume s WHERE s.jour < cloud_reseau_journal_resume_limite();
    PERFORM set_config('pharma.reseau_journal_purge', '', true);
    IF resumes_supprimes > 0 THEN
        PERFORM cloud_journaliser(NULL, NULL, 'reseau_journal_purge',
            format('journal des consultations : %s ligne(s) de résumé d''années civiles terminées depuis plus de 6 ans supprimée(s)', resumes_supprimes));
    END IF;
END $$;

-- ---- 7. Reprise des lignes existantes (une fois ; contrôle avant toute écriture ; même nombre de lignes) ----
DO $reprise$
DECLARE n_avant bigint; n_apres bigint; n_ko bigint; d date;
BEGIN
    IF (SELECT c.relkind FROM pg_class c WHERE c.oid = to_regclass('public.reseau_consultation')) IS DISTINCT FROM 'r' THEN
        RAISE NOTICE 'reseau_consultation : journal déjà converti (script 069), rien à reprendre';
        RETURN;
    END IF;
    LOCK TABLE reseau_consultation IN ACCESS EXCLUSIVE MODE;
    SELECT count(*) INTO n_avant FROM reseau_consultation;
    SELECT count(*) INTO n_ko FROM reseau_consultation c
    WHERE c.quantite_demandee IS NULL OR c.quantite_demandee NOT BETWEEN 1 AND 999 OR c.cle !~ '^[NC]:.+$'
       OR c.resultat NOT IN ('quantite', 'disponible', 'indisponible', 'limite', 'plafond', 'exclu', 'recherche', 'rafale', 'essais')
       OR NOT ((c.reseau = 'groupe' AND c.cercle = 'groupe') OR (c.reseau IS NULL AND c.cercle = 'groupe')
            OR (c.reseau ~ '^entraide:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$' AND c.cercle = 'sous_reseaux')
            OR (c.reseau ~ '^defaut:(commune|daira|wilaya|region|national)$' AND c.cercle = 'zone')
            OR (c.reseau IS NULL AND c.cercle = 'zone' AND c.resultat = 'recherche'));
    IF n_ko > 0 THEN
        RAISE EXCEPTION 'Reprise du journal refusée : % ligne(s) non convertible(s) (réseau, cercle, réponse, clé ou quantité inattendus). Rien n''a été modifié.', n_ko;
    END IF;
    -- Détection des abus non relancée sur les lignes reprises (déjà vues à leur écriture) : déclencheur posé après la reprise
    DROP TRIGGER IF EXISTS trg_reseau_consultation_detecter ON reseau_consultation_detail;
    FOR d IN SELECT DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date FROM reseau_consultation c ORDER BY 1 LOOP
        PERFORM cloud_reseau_journal_partition(d);
    END LOOP;
    INSERT INTO reseau_journal_produit (cle) SELECT DISTINCT c.cle FROM reseau_consultation c ORDER BY 1 ON CONFLICT (cle) DO NOTHING;
    INSERT INTO reseau_consultation_detail (le, officine_cherche, officine_consultee, recherche_id, entraide, produit, quantite, niveau, resultat)
    SELECT c.le, c.officine_cherche, c.officine_consultee, c.recherche_id, n.entraide, p.id, c.quantite_demandee, n.niveau, cloud_reseau_journal_resultat(c.resultat)
    FROM reseau_consultation c
    CROSS JOIN LATERAL cloud_reseau_journal_niveau(c.reseau, c.cercle) n
    JOIN reseau_journal_produit p ON p.cle = c.cle
    ORDER BY c.id;
    GET DIAGNOSTICS n_apres = ROW_COUNT;
    IF n_apres <> n_avant THEN
        RAISE EXCEPTION 'Reprise du journal : % ligne(s) reprise(s) sur %. Rien n''a été modifié.', n_apres, n_avant;
    END IF;
    DROP TABLE reseau_consultation;
    PERFORM cloud_journaliser(NULL, NULL, 'reseau_journal_reprise',
        format('journal des consultations converti (script 069) : %s ligne(s) reprise(s) dans reseau_consultation_detail', n_avant));
END $reprise$;

-- ---- 8. Vue de compatibilité (anciennes colonnes ; lecture par le propriétaire seulement) ----
-- id : ordre d'écriture (date, puis ordre physique dans la partition), recalculé à chaque lecture : la vue sert aux anciens tests et au
-- retour arrière, jamais aux fonctions des postes (elles lisent le détail et ses index).
CREATE OR REPLACE VIEW reseau_consultation AS
SELECT row_number() OVER (ORDER BY c.le, c.tableoid, c.ctid) AS id, c.officine_cherche, c.officine_consultee, n.cercle, p.cle,
       c.quantite::integer AS quantite_demandee, r.code AS resultat, c.le,
       CASE c.niveau WHEN 1 THEN 'groupe' WHEN 2 THEN 'entraide:' || c.entraide::text WHEN 8 THEN NULL ELSE 'defaut:' || n.code END AS reseau,
       c.recherche_id
FROM reseau_consultation_detail c
JOIN reseau_journal_niveau n ON n.id = c.niveau
JOIN reseau_journal_resultat r ON r.id = c.resultat
JOIN reseau_journal_produit p ON p.id = c.produit;
COMMENT ON VIEW reseau_consultation IS 'Réseau d''officines (script 069) : vue de compatibilité du journal des consultations (colonnes d''avant le 069, textes reconstitués depuis reseau_consultation_detail) ; ajout par INSTEAD OF, aucune modification ; aucun droit direct.';

CREATE OR REPLACE FUNCTION cloud_reseau_consultation_vue_ajout() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE n record;
BEGIN
    SELECT * INTO n FROM cloud_reseau_journal_niveau(NEW.reseau, NEW.cercle);
    INSERT INTO reseau_consultation_detail (le, officine_cherche, officine_consultee, recherche_id, entraide, produit, quantite, niveau, resultat)
    VALUES (coalesce(NEW.le, now()), NEW.officine_cherche, NEW.officine_consultee, NEW.recherche_id, n.entraide, cloud_reseau_journal_produit(NEW.cle),
            NEW.quantite_demandee, n.niveau, cloud_reseau_journal_resultat(NEW.resultat));
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_reseau_consultation_vue_ajout ON reseau_consultation;
CREATE TRIGGER trg_reseau_consultation_vue_ajout INSTEAD OF INSERT ON reseau_consultation
    FOR EACH ROW EXECUTE FUNCTION cloud_reseau_consultation_vue_ajout();
DROP TRIGGER IF EXISTS trg_reseau_consultation_vue_ajout_seul ON reseau_consultation;
CREATE TRIGGER trg_reseau_consultation_vue_ajout_seul INSTEAD OF UPDATE OR DELETE ON reseau_consultation
    FOR EACH ROW EXECUTE FUNCTION cloud_reseau_journal_ajout_seul();

-- ---- 9. Détection des abus (059) : une fois par instruction, donc par recherche ----
-- Garde de rejeu : les scripts 053 et 059 ne recréent plus ce déclencheur ni l'ancienne fonction après le 069.
-- Garde de rejeu (script 077) : fonction redéfinie par le script 077 (« sans réciprocité » retirée) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_detecter' AND prosrc LIKE '%Script 077%') THEN
        RAISE NOTICE 'cloud_reseau_detecter : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_detecter() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE c record; f record; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    -- Script 069 : lignes du détail (niveau et réseau d'entraide) ; la ligne « recherche » de la cascade (niveau 8, sans réseau) est ignorée
    FOR c IN SELECT DISTINCT n.officine_cherche AS officine, cloud_reseau_journal_reseau(n.niveau, n.entraide) AS reseau FROM nouvelles n WHERE n.niveau <> 8 LOOP
        BEGIN
            SELECT * INTO f FROM cloud_reseau_faits(c.officine, c.reseau);
            IF f.jours_limite >= 3 AND NOT EXISTS (SELECT 1 FROM reseau_signalement s WHERE s.officine_id = c.officine AND s.reseau = c.reseau
                                                     AND s.regle = 'limites' AND s.jour > v_jour - 7) THEN
                PERFORM cloud_reseau_signaler(c.reseau, c.officine, 'limites', format('limite de recherches atteinte %s jours depuis le dernier signalement', f.jours_limite),
                                              f.jours_limite, v_jour, NULL);
            END IF;
            IF f.essais_max >= 4 THEN
                PERFORM cloud_reseau_signaler(c.reseau, c.officine, 'essais_quantites',
                    format('%s quantités différentes demandées le même jour pour un même produit chez une même officine', f.essais_max), f.essais_max, v_jour, NULL);
            END IF;
            IF f.sans_reciprocite >= 1 THEN
                PERFORM cloud_reseau_signaler(c.reseau, c.officine, 'sans_reciprocite',
                    format('%s recherche(s) du jour faite(s) sans être soi-même consultable dans ce cercle', f.sans_reciprocite), f.sans_reciprocite, v_jour, NULL);
            END IF;
        EXCEPTION WHEN others THEN
            -- Aucun message d'erreur SQL au journal du titulaire : code seul (F8)
            PERFORM cloud_journaliser(c.officine, NULL, 'reseau_detection_erreur', 'signalements non calculés (erreur interne, code ' || SQLSTATE || ')');
        END;
    END LOOP;
    RETURN NULL;
END $$;
$def$;
    END IF;
END $rejeu$;
DROP TRIGGER IF EXISTS trg_reseau_consultation_detecter ON reseau_consultation_detail;
CREATE TRIGGER trg_reseau_consultation_detecter AFTER INSERT ON reseau_consultation_detail REFERENCING NEW TABLE AS nouvelles
    FOR EACH STATEMENT EXECUTE FUNCTION cloud_reseau_detecter();

-- Faits vérifiables (066) : même règle, lus dans le détail (niveau et réseau d'entraide au lieu du réseau en texte)
-- Garde de rejeu (script 077) : fonction redéfinie par le script 077 (« sans réciprocité » retirée) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_faits' AND prosrc LIKE '%Script 077%') THEN
        RAISE NOTICE 'cloud_reseau_faits : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_faits(p_officine uuid, p_reseau text, OUT jours_limite integer, OUT essais_max integer, OUT sans_reciprocite integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
        v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
        v_l date; v_e date; v_s date; v_niv smallint; v_ent uuid;
BEGIN
    -- Script 069 : journal reseau_consultation_detail
    jours_limite := 0; essais_max := 0; sans_reciprocite := 0;
    IF p_reseau IS NULL OR p_reseau !~ '^(groupe|entraide:[0-9a-f-]{36}|defaut:(commune|daira|wilaya|region|national))$' THEN
        RETURN;
    END IF;
    SELECT x.niveau, x.entraide INTO v_niv, v_ent FROM cloud_reseau_journal_niveau(p_reseau) x;
    SELECT max(r.jusqu_au) FILTER (WHERE r.regle = 'limites'), max(r.jusqu_au) FILTER (WHERE r.regle = 'essais_quantites'),
           max(r.jusqu_au) FILTER (WHERE r.regle = 'sans_reciprocite')
    INTO v_l, v_e, v_s FROM reseau_fait_retenu r WHERE r.reseau = p_reseau AND r.officine_id = p_officine;
    SELECT count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date) INTO jours_limite FROM reseau_consultation_detail c
    WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.resultat = 4
      AND c.le > now() - interval '30 days' AND (c.le AT TIME ZONE 'Africa/Algiers')::date > coalesce(v_l, date '0001-01-01');
    IF v_e IS NULL OR v_e < v_jour THEN
        SELECT coalesce(max(q), 0) INTO essais_max FROM (
            SELECT count(DISTINCT c.quantite) q FROM reseau_consultation_detail c
            WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.le >= v_debut
            GROUP BY c.officine_consultee, c.produit) x;
    END IF;
    IF (v_s IS NULL OR v_s < v_jour) AND NOT cloud_reseau_actif(p_officine, p_reseau) THEN
        SELECT count(*) INTO sans_reciprocite FROM reseau_consultation_detail c
        WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.le >= v_debut;
    END IF;
END $$;
$def$;
    END IF;
END $rejeu$;

-- V1 (plaintes, 066) : faits RÉELS et NEUFS, lus dans le détail
-- Garde de rejeu (script 077) : fonction redéfinie par le script 077 (« sans réciprocité » retirée) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_faits_plainte' AND prosrc LIKE '%Script 077%') THEN
        RAISE NOTICE 'cloud_reseau_faits_plainte : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_faits_plainte(p_officine uuid, p_reseau text, OUT reel_limites integer, OUT neuf_limites integer,
    OUT reel_essais integer, OUT neuf_essais integer, OUT reel_sans integer, OUT neuf_sans integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_l date; v_e date; v_s date; v_ouvert boolean; v_niv smallint; v_ent uuid;
BEGIN
    -- Script 069 : journal reseau_consultation_detail
    reel_limites := 0; neuf_limites := 0; reel_essais := 0; neuf_essais := 0; reel_sans := 0; neuf_sans := 0;
    IF p_reseau IS NULL OR p_reseau !~ '^(groupe|entraide:[0-9a-f-]{36}|defaut:(commune|daira|wilaya|region|national))$' THEN
        RETURN;
    END IF;
    SELECT x.niveau, x.entraide INTO v_niv, v_ent FROM cloud_reseau_journal_niveau(p_reseau) x;
    SELECT max(r.jusqu_au) FILTER (WHERE r.regle = 'limites'), max(r.jusqu_au) FILTER (WHERE r.regle = 'essais_quantites'),
           max(r.jusqu_au) FILTER (WHERE r.regle = 'sans_reciprocite')
    INTO v_l, v_e, v_s FROM reseau_fait_retenu r WHERE r.reseau = p_reseau AND r.officine_id = p_officine;
    v_l := coalesce(v_l, date '0001-01-01'); v_e := coalesce(v_e, date '0001-01-01'); v_s := coalesce(v_s, date '0001-01-01');
    SELECT count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date),
           count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date) FILTER (WHERE (c.le AT TIME ZONE 'Africa/Algiers')::date > v_l)
    INTO reel_limites, neuf_limites FROM reseau_consultation_detail c
    WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.resultat = 4 AND c.le > now() - interval '30 days';
    SELECT coalesce(max(q), 0), coalesce(max(qn), 0) INTO reel_essais, neuf_essais FROM (
        SELECT count(DISTINCT c.quantite) q,
               CASE WHEN (c.le AT TIME ZONE 'Africa/Algiers')::date > v_e THEN count(DISTINCT c.quantite) ELSE 0 END qn
        FROM reseau_consultation_detail c
        WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.le > now() - interval '30 days'
        GROUP BY c.officine_consultee, c.produit, (c.le AT TIME ZONE 'Africa/Algiers')::date) x;
    v_ouvert := cloud_reseau_actif(p_officine, p_reseau);
    IF NOT v_ouvert THEN
        SELECT count(*), count(*) FILTER (WHERE (c.le AT TIME ZONE 'Africa/Algiers')::date > v_s) INTO reel_sans, neuf_sans FROM reseau_consultation_detail c
        WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.le > now() - interval '30 days';
    END IF;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Consultations du jour d'une officine qui cherche, par officine consultée : clé « <officine>|<cercle> » (limite d'une officine sur tout
-- son cercle) et « <officine>|<réseau> » (limite propre à un réseau) ; lues UNE fois par recherche au lieu d'une requête par officine.
-- Seules les réponses qui lisent le stock comptent (quantite, disponible, indisponible), comme avant le 069.
-- Garde de rejeu (script 130) : fonction redéfinie par le script 130 (réponse « majorite ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_journal_lus_du_jour' AND prosrc LIKE '%Script 130%') THEN
        RAISE NOTICE 'cloud_reseau_journal_lus_du_jour : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_journal_lus_du_jour(p_cherche uuid, p_debut timestamptz) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    -- Une lecture des lignes du jour (index officine_cherche, le), regroupées d'abord ; les clés ne sont formées que pour les groupes
    WITH g AS (
        SELECT c.officine_consultee, c.niveau, c.entraide, count(*) AS n
        FROM reseau_consultation_detail c
        WHERE c.officine_cherche = p_cherche AND c.le >= p_debut AND c.resultat IN (1, 2, 3)
        GROUP BY c.officine_consultee, c.niveau, c.entraide)
    SELECT coalesce(jsonb_object_agg(x.k, x.n), '{}'::jsonb) FROM (
        SELECT g.officine_consultee::text || '|' || CASE g.niveau WHEN 1 THEN 'groupe' WHEN 2 THEN 'sous_reseaux' ELSE 'zone' END AS k, sum(g.n) AS n
        FROM g GROUP BY 1
        UNION ALL
        SELECT g.officine_consultee::text || '|' || cloud_reseau_journal_reseau(g.niveau, g.entraide), g.n
        FROM g WHERE g.niveau NOT IN (1, 8)) x
$$;
$def$;
    END IF;
END $rejeu$;

-- ---- 10. Recherche dans le groupe (062) : journal dans le détail, une instruction ----
-- Garde de rejeu (script 076) : fonction redéfinie par le script 076 (appartenance au réseau seule) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_groupe' AND prosrc LIKE '%Script 076%') THEN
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
        v_psy boolean := false; v_sens boolean := false; v_rech uuid := gen_random_uuid(); v_rows jsonb; v_lus jsonb; v_prod integer;
BEGIN
    -- Script 069 : journal reseau_consultation_detail (identifiants), consultations du jour lues une fois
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
$def$;
    END IF;
END $rejeu$;

-- Qui a consulté mon stock (062) : trié par date (index officine_consultee, le) ; les lignes de l'officine qui cherche (recherche, refus)
-- ne sont jamais montrées aux autres ; l'officine qui cherche n'est nommée que dans le groupe du titulaire
CREATE OR REPLACE FUNCTION cloud_poste_reseau_consultations(p_certificat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, le timestamptz, officine text, cercle text, cle text, quantite_demandee integer, resultat text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    -- Script 069 : journal reseau_consultation_detail
    RETURN QUERY
        SELECT count(*) OVER (), c.le,
               CASE WHEN c.niveau = 1 THEN coalesce(o.nom, f.libelle) ELSE NULL END,
               n.cercle, p.cle, c.quantite::integer, r.code
        FROM reseau_consultation_detail c
        JOIN reseau_journal_niveau n ON n.id = c.niveau
        JOIN reseau_journal_resultat r ON r.id = c.resultat
        JOIN reseau_journal_produit p ON p.id = c.produit
        JOIN officine f ON f.id = c.officine_cherche
        LEFT JOIN reseau_officine o ON o.officine_id = c.officine_cherche
        WHERE c.officine_consultee = v_off AND c.officine_cherche <> c.officine_consultee
        ORDER BY c.le DESC, c.recherche_id, c.officine_cherche OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- ---- 11. Recherche dans UN réseau (068) : journal dans le détail, une instruction ----
-- Garde de rejeu (script 076) : fonction redéfinie par le script 076 (appartenance au réseau seule) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_zone' AND prosrc LIKE '%Script 076%') THEN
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

-- ---- 12. Recherche en cascade (068) : journal dans le détail, une instruction ; « Élargir » sur une recherche de moins de 24 heures ----
-- Garde de rejeu (script 076) : fonction redéfinie par le script 076 (appartenance au réseau seule) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_cascade' AND prosrc LIKE '%Script 076%') THEN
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

-- ---- 13. Droits : rien pour PUBLIC ; aucune table ni la vue pour personne ; l'API garde ses fonctions et reçoit l'entretien ----
DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['reseau_journal_niveau', 'reseau_journal_resultat', 'reseau_journal_produit', 'reseau_consultation_detail',
                             'reseau_consultation_jour', 'reseau_recherche_jour', 'reseau_journal_jour_resume'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r);
    END LOOP;
    FOREACH r IN ARRAY ARRAY['reseau_journal_niveau', 'reseau_journal_resultat', 'reseau_journal_produit', 'reseau_consultation_detail',
                             'reseau_consultation_jour', 'reseau_recherche_jour', 'reseau_journal_jour_resume', 'reseau_consultation'] LOOP
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', r);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', r); END IF;
    END LOOP;
END $droits$;
REVOKE ALL ON FUNCTION cloud_reseau_journal_ajout_seul(), cloud_reseau_journal_resume_garde(), cloud_reseau_journal_resume_limite(), cloud_reseau_journal_niveau(text, text),
    cloud_reseau_journal_reseau(smallint, uuid), cloud_reseau_journal_resultat(text), cloud_reseau_journal_refus(text), cloud_reseau_journal_produit(text),
    cloud_reseau_journal_partition(date), cloud_reseau_journal_reclasser(), cloud_reseau_journal_resumer(date), cloud_reseau_journal_entretenir(),
    cloud_reseau_consultation_vue_ajout(), cloud_reseau_detecter(), cloud_reseau_faits(uuid, text), cloud_reseau_faits_plainte(uuid, text),
    cloud_reseau_journal_lus_du_jour(uuid, timestamptz), cloud_poste_reseau_groupe(text, text, text, integer), cloud_poste_reseau_consultations(text, integer, integer),
    cloud_poste_reseau_zone(text, text, text, text, integer), cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_reseau_groupe(text, text, text, integer), cloud_poste_reseau_consultations(text, integer, integer),
    cloud_poste_reseau_zone(text, text, text, text, integer), cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid),
    cloud_reseau_journal_entretenir() TO pharma_cloud_api;

-- ---- 14. Partitions d'aujourd'hui et des 7 prochains jours (résumés et purge : entretien quotidien de l'API centrale) ----
DO $partitions$
DECLARE d date;
BEGIN
    FOR d IN SELECT g::date FROM generate_series(((now() AT TIME ZONE 'Africa/Algiers')::date)::timestamp,
                                                 ((now() AT TIME ZONE 'Africa/Algiers')::date + 7)::timestamp, interval '1 day') g LOOP
        PERFORM cloud_reseau_journal_partition(d);
    END LOOP;
END $partitions$;

COMMIT;
