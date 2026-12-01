-- =====================================================================
-- 086 -- Dernier n° émis par officine et par série, gardé au central SANS limite de durée
--   (décision du titulaire du 2026-12-01 ; suite de la revue de code du 2026-11-30, n° 38 : script 072)
--   Problème : après la purge de conservation (6 ans civils, scripts 070, 071, 073), le central peut ne plus connaître le plus grand n°
--   émis d'une série ; la règle « plus grand n° du central + 1 » (route GET /api/v1/maximums) pourrait alors réémettre un n° déjà utilisé.
--   Script de la base CENTRALE, à passer par le propriétaire, après le 085 (et le 072). Aucun changement côté officine (aucun script local) :
--   la route et ses entrées réservées (« #ticket », « #facture-AAAA », « #avoir-AAAA », « #commande », « #retour », « #recu »,
--   « #reglement », « #bon_sortie ») sont inchangées ; seul le calcul du central change.
--   1. Table cloud_numero_emis : une ligne par officine et par série (ticket ; facture et avoir PAR ANNÉE ; commande « C- » ; retour « R- » ;
--      recu « RC- » ; reglement « RG- » ; bon_sortie « BS- »), le DERNIER N° ÉMIS (nombre seul : aucune donnée de patient, aucun montant,
--      aucun texte). JAMAIS purgée : elle n'est pas une table miroir, donc absente du catalogue cloud_conservation_miroir (script 071)
--      dont les purges ne lisent que les tables classées ; seul l'effacement d'une officine partie (script 021) la vide, comme les ancres.
--      « Jamais en baisse » : une mise à jour qui baisse le n° est refusée ; suppression et TRUNCATE refusés (sauf effacement d'une
--      officine partie). Cloisonnement par officine (RLS forcée) et aucun droit direct (même modèle que les ancres du 070 et du 071).
--   2. Mise à jour à CHAQUE réception : déclencheurs sur INSERT (instruction, table de transition) et sur UPDATE du n° seulement (ligne) sur vente, facture_client,
--      commande_fournisseur, retour_fournisseur, paiement, reglement_fournisseur et mouvement_tiroir : un seul calcul par instruction, un
--      seule écriture par officine et série, uniquement si le n° monte. Couvre la synchro et le chargement complet (mêmes instructions).
--      Mêmes formes de n° que le script 072 (facture « F-AAAA-N », avoir « AV-AAAA-N », préfixe suivi de 1 à 18 chiffres) ; ticket :
--      préfixe du compteur de l'officine (« T- » par défaut), comme cloud_dernier_ticket (024).
--   3. Remplissage initial : depuis les copies encore présentes (lignes présentes, lignes archivées et plus grand ticket purgé du 071).
--      Les n° déjà purgés AVANT ce script ne peuvent plus être retrouvés : seul le plus grand n° encore connu est gardé (À VÉRIFIER :
--      sur une base où une purge a déjà eu lieu, le n° le plus grand purgé est perdu ; le 071 ne gardait que le ticket).
--   4. Calcul « plus grand n° du central » adapté : cloud_derniers_numeros() (072) rend le maximum entre cette table et les copies
--      présentes ; cloud_dernier_ticket() (024, 071) de même ; les définitions de 072 et de 071 reçoivent une garde de rejeu
--      (marqueur : table cloud_numero_emis) et ne reviennent pas en arrière si on les rejoue.
--   5. cloud_effacement_tables_techniques() (071) : la table est effacée avec une officine partie (avant officine_epoque).
--   Prérequis : 071 et 072. Retour : retour/086_derniers_numeros_jamais_purges_retour.sql. Idempotent (le remplissage ne fait que monter).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_derniers_numeros()') IS NULL THEN
        RAISE EXCEPTION 'Script 072 absent : le passer avant 086. Rien n''a été modifié.';
    END IF;
    IF to_regclass('public.cloud_miroir_ancre') IS NULL THEN
        RAISE EXCEPTION 'Script 071 absent : le passer avant 086. Rien n''a été modifié.';
    END IF;
    IF current_setting('server_version_num')::int < 180000 THEN
        RAISE EXCEPTION 'PostgreSQL 18 exigé. Rien n''a été modifié.';
    END IF;
END $prerequis$;

BEGIN;

-- ---- 1. Table (jamais purgée) ----
CREATE TABLE IF NOT EXISTS cloud_numero_emis (
    officine_id    uuid        NOT NULL,
    serie          text        NOT NULL CONSTRAINT ck_cloud_numero_emis_serie
                               CHECK (serie IN ('ticket', 'facture', 'avoir', 'commande', 'retour', 'recu', 'reglement', 'bon_sortie')),
    annee          integer     NOT NULL DEFAULT 0,
    maximum        bigint      NOT NULL CONSTRAINT ck_cloud_numero_emis_maximum CHECK (maximum >= 0),
    mis_a_jour_le  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (officine_id, serie, annee),
    -- Année sur 4 chiffres pour les factures et les avoirs, 0 pour les autres séries
    CONSTRAINT ck_cloud_numero_emis_annee CHECK (CASE WHEN serie IN ('facture', 'avoir') THEN annee BETWEEN 1000 AND 9999 ELSE annee = 0 END)
);
COMMENT ON TABLE cloud_numero_emis IS 'Dernier n° émis par officine et par série (script 086) : ticket, facture et avoir par année, C-, R-, RC-, RG-, BS- ; JAMAIS purgée (hors catalogue de conservation) ; jamais en baisse ; aucune donnée de patient ; effacée avec une officine partie seulement ; aucun droit direct.';
COMMENT ON COLUMN cloud_numero_emis.annee IS 'Année du n° (factures et avoirs : « F-AAAA-N », « AV-AAAA-N ») ; 0 pour les autres séries.';

ALTER TABLE cloud_numero_emis ENABLE ROW LEVEL SECURITY;
ALTER TABLE cloud_numero_emis FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS cloisonnement ON cloud_numero_emis;
CREATE POLICY cloisonnement ON cloud_numero_emis USING (officine_id = cloud_officine_courante()) WITH CHECK (officine_id = cloud_officine_courante());
REVOKE ALL ON cloud_numero_emis FROM PUBLIC;
DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON cloud_numero_emis FROM %I', r); END IF;
    END LOOP;
END $droits$;

-- Garde : jamais en baisse ; clé inchangée ; suppression seulement avec l'effacement d'une officine partie (021) ; TRUNCATE refusé
CREATE OR REPLACE FUNCTION cloud_numero_emis_garde() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF cloud_effacement_officine_en_cours(OLD.officine_id) THEN RETURN OLD; END IF;
        RAISE EXCEPTION 'cloud_numero_emis : ligne jamais supprimée (script 086), sauf effacement d''une officine partie';
    END IF;
    IF TG_OP = 'UPDATE' THEN
        IF NEW.officine_id IS DISTINCT FROM OLD.officine_id OR NEW.serie IS DISTINCT FROM OLD.serie OR NEW.annee IS DISTINCT FROM OLD.annee THEN
            RAISE EXCEPTION 'cloud_numero_emis : clé (officine, série, année) non modifiable (script 086)';
        END IF;
        IF NEW.maximum < OLD.maximum THEN
            RAISE EXCEPTION 'cloud_numero_emis : le dernier n° émis ne baisse jamais (série %, % -> %, script 086)', OLD.serie, OLD.maximum, NEW.maximum;
        END IF;
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_cloud_numero_emis_garde ON cloud_numero_emis;
CREATE TRIGGER trg_cloud_numero_emis_garde BEFORE UPDATE OR DELETE ON cloud_numero_emis FOR EACH ROW EXECUTE FUNCTION cloud_numero_emis_garde();
DROP TRIGGER IF EXISTS trg_cloud_numero_emis_non_vidable ON cloud_numero_emis;
CREATE TRIGGER trg_cloud_numero_emis_non_vidable BEFORE TRUNCATE ON cloud_numero_emis FOR EACH STATEMENT EXECUTE FUNCTION cloud_ajout_seul();

-- ---- 2. Écriture (ne monte que si le n° est plus grand) ----
CREATE OR REPLACE FUNCTION cloud_numero_emis_noter(p_off uuid, p_serie text, p_annee integer, p_maximum bigint) RETURNS void
LANGUAGE sql AS $$
    INSERT INTO cloud_numero_emis AS x (officine_id, serie, annee, maximum) VALUES (p_off, p_serie, coalesce(p_annee, 0), p_maximum)
    ON CONFLICT (officine_id, serie, annee) DO UPDATE SET maximum = EXCLUDED.maximum, mis_a_jour_le = now() WHERE EXCLUDED.maximum > x.maximum
$$;

-- ---- 3. Lecture des copies présentes (corps de cloud_derniers_numeros du script 072, sans la table) ----
CREATE OR REPLACE FUNCTION cloud_numeros_lus()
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

-- Plus grand ticket des copies présentes et des ventes purgées (ancre du 071) ; corps de cloud_dernier_ticket du script 071
CREATE OR REPLACE FUNCTION cloud_ticket_lu() RETURNS bigint
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_officine_courante(); v_prefixe text; v bigint;
BEGIN
    IF v_off IS NULL THEN RAISE EXCEPTION 'Officine courante non posée (app.officine_id)'; END IF;
    IF to_regclass('public.vente') IS NULL THEN RETURN NULL; END IF;
    IF to_regclass('public.compteur_ticket') IS NOT NULL THEN
        EXECUTE 'SELECT prefixe FROM public.compteur_ticket WHERE officine_id = $1 AND id = 1' INTO v_prefixe USING v_off;
    END IF;
    v_prefixe := coalesce(nullif(v_prefixe, ''), 'T-');
    EXECUTE 'SELECT max(substr(numero, length($2) + 1)::bigint) FROM public.vente
             WHERE officine_id = $1 AND left(numero, length($2)) = $2 AND substr(numero, length($2) + 1) ~ ''^[0-9]{1,18}$'''
        INTO v USING v_off, v_prefixe;
    RETURN greatest(v, (SELECT a.ticket_max FROM cloud_miroir_ancre a WHERE a.officine_id = v_off AND a.nom_table = 'vente'));
END $$;

-- Remplissage (et rattrapage) pour l'officine courante : n'écrit que ce qui monte ; rend le nombre de séries lues
CREATE OR REPLACE FUNCTION cloud_numero_emis_recalculer() RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_officine_courante(); r record; v bigint; n integer := 0;
BEGIN
    IF v_off IS NULL THEN RAISE EXCEPTION 'Officine courante non posée (app.officine_id)'; END IF;
    FOR r IN SELECT l.compteur, l.annee, l.maximum FROM cloud_numeros_lus() l WHERE l.maximum > 0 LOOP
        PERFORM cloud_numero_emis_noter(v_off, r.compteur, r.annee, r.maximum);
        n := n + 1;
    END LOOP;
    v := cloud_ticket_lu();
    IF v IS NOT NULL AND v > 0 THEN
        PERFORM cloud_numero_emis_noter(v_off, 'ticket', 0, v);
        n := n + 1;
    END IF;
    RETURN n;
END $$;

-- ---- 4. Déclencheurs de réception (instruction ; tables de transition) ----
-- Arguments : série, colonne du n°, préfixe (séquences simples). Facture et ticket ont leur propre forme.
CREATE OR REPLACE FUNCTION cloud_numero_emis_declencheur() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_TABLE_NAME = 'facture_client' THEN
        INSERT INTO cloud_numero_emis AS x (officine_id, serie, annee, maximum)
        SELECT g.officine_id, g.serie, g.annee, max(g.n)
        FROM (SELECT f.officine_id, CASE WHEN r.m[1] = 'F' THEN 'facture' ELSE 'avoir' END AS serie, r.m[2]::int AS annee, r.m[3]::bigint AS n
              FROM nouvelles f CROSS JOIN LATERAL regexp_match(f.numero, '^(F|AV)-([0-9]{4})-([0-9]{1,9})$') AS r(m)
              WHERE r.m IS NOT NULL) g
        GROUP BY g.officine_id, g.serie, g.annee
        ON CONFLICT (officine_id, serie, annee) DO UPDATE SET maximum = EXCLUDED.maximum, mis_a_jour_le = now() WHERE EXCLUDED.maximum > x.maximum;
    ELSIF TG_TABLE_NAME = 'vente' THEN
        -- Préfixe du ticket : compteur de l'officine (« T- » par défaut), lu une fois par officine de l'instruction
        INSERT INTO cloud_numero_emis AS x (officine_id, serie, annee, maximum)
        SELECT o.officine_id, 'ticket', 0, max(substr(v.numero, length(o.pre) + 1)::bigint)
        FROM nouvelles v
        JOIN (SELECT d.officine_id, coalesce(nullif((SELECT c.prefixe FROM compteur_ticket c WHERE c.officine_id = d.officine_id AND c.id = 1), ''), 'T-') AS pre
              FROM (SELECT DISTINCT n.officine_id FROM nouvelles n) d) o ON o.officine_id = v.officine_id
        WHERE left(v.numero, length(o.pre)) = o.pre AND substr(v.numero, length(o.pre) + 1) ~ '^[0-9]{1,18}$'
        GROUP BY o.officine_id
        ON CONFLICT (officine_id, serie, annee) DO UPDATE SET maximum = EXCLUDED.maximum, mis_a_jour_le = now() WHERE EXCLUDED.maximum > x.maximum;
    ELSE
        INSERT INTO cloud_numero_emis AS x (officine_id, serie, annee, maximum)
        SELECT s.officine_id, TG_ARGV[0], 0, max(substr(s.v, length(TG_ARGV[2]) + 1)::bigint)
        FROM (SELECT n.officine_id, to_jsonb(n) ->> TG_ARGV[1] AS v FROM nouvelles n) s
        WHERE left(s.v, length(TG_ARGV[2])) = TG_ARGV[2] AND substr(s.v, length(TG_ARGV[2]) + 1) ~ '^[0-9]{1,18}$'
        GROUP BY s.officine_id
        ON CONFLICT (officine_id, serie, annee) DO UPDATE SET maximum = EXCLUDED.maximum, mis_a_jour_le = now() WHERE EXCLUDED.maximum > x.maximum;
    END IF;
    RETURN NULL;
END $$;

-- Modification d'un n° déjà reçu (ligne par ligne, seulement quand la colonne du n° change : un UPDATE de masse sans changement de n°, comme le
-- marquage des lignes absentes d'un chargement, ne coûte rien). Mêmes arguments et mêmes formes que ci-dessus.
CREATE OR REPLACE FUNCTION cloud_numero_emis_declencheur_ligne() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v text := to_jsonb(NEW) ->> TG_ARGV[1]; m text[]; pre text;
BEGIN
    IF v IS NULL THEN RETURN NULL; END IF;
    IF TG_TABLE_NAME = 'facture_client' THEN
        m := regexp_match(v, '^(F|AV)-([0-9]{4})-([0-9]{1,9})$');
        IF m IS NOT NULL THEN
            PERFORM cloud_numero_emis_noter(NEW.officine_id, CASE WHEN m[1] = 'F' THEN 'facture' ELSE 'avoir' END, m[2]::int, m[3]::bigint);
        END IF;
    ELSE
        IF TG_TABLE_NAME = 'vente' THEN
            pre := coalesce(nullif((SELECT c.prefixe FROM compteur_ticket c WHERE c.officine_id = NEW.officine_id AND c.id = 1), ''), 'T-');
        ELSE
            pre := TG_ARGV[2];
        END IF;
        IF left(v, length(pre)) = pre AND substr(v, length(pre) + 1) ~ '^[0-9]{1,18}$' THEN
            PERFORM cloud_numero_emis_noter(NEW.officine_id, TG_ARGV[0], 0, substr(v, length(pre) + 1)::bigint);
        END IF;
    END IF;
    RETURN NULL;
END $$;

DO $declencheurs$
DECLARE s record;
BEGIN
    FOR s IN SELECT * FROM (VALUES ('vente', 'ticket', 'numero', 'T-'), ('facture_client', 'facture', 'numero', 'F-'),
                                   ('commande_fournisseur', 'commande', 'numero', 'C-'), ('retour_fournisseur', 'retour', 'numero', 'R-'),
                                   ('paiement', 'recu', 'numero_recu', 'RC-'), ('reglement_fournisseur', 'reglement', 'numero', 'RG-'),
                                   ('mouvement_tiroir', 'bon_sortie', 'numero', 'BS-')) AS t (tbl, serie, col, prefixe) LOOP
        CONTINUE WHEN to_regclass('public.' || s.tbl) IS NULL;
        EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_numero_emis_ins ON public.%I', s.tbl);
        EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_numero_emis_maj ON public.%I', s.tbl);
        EXECUTE format('CREATE TRIGGER trg_cloud_numero_emis_ins AFTER INSERT ON public.%I REFERENCING NEW TABLE AS nouvelles FOR EACH STATEMENT '
                       || 'EXECUTE FUNCTION cloud_numero_emis_declencheur(%L, %L, %L)', s.tbl, s.serie, s.col, s.prefixe);
        EXECUTE format('CREATE TRIGGER trg_cloud_numero_emis_maj AFTER UPDATE ON public.%1$I FOR EACH ROW WHEN (OLD.%2$I IS DISTINCT FROM NEW.%2$I) '
                       || 'EXECUTE FUNCTION cloud_numero_emis_declencheur_ligne(%3$L, %2$L, %4$L)', s.tbl, s.col, s.serie, s.prefixe);
    END LOOP;
END $declencheurs$;

-- ---- 5. Calcul « plus grand n° du central » : maximum entre la table et les copies présentes ----
-- Dernière définition (070/072 : copies présentes seules). Garde de rejeu dans 072 (marqueur : table cloud_numero_emis).
CREATE OR REPLACE FUNCTION cloud_derniers_numeros()
RETURNS TABLE (compteur text, annee int, maximum bigint)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_officine_courante();
BEGIN
    IF v_off IS NULL THEN RAISE EXCEPTION 'Officine courante non posée (app.officine_id)'; END IF;
    RETURN QUERY
    SELECT u.c, nullif(u.a, 0), max(u.m)
    FROM (SELECT l.compteur AS c, coalesce(l.annee, 0) AS a, l.maximum AS m FROM cloud_numeros_lus() l
          UNION ALL
          SELECT e.serie, e.annee, e.maximum FROM cloud_numero_emis e WHERE e.officine_id = v_off AND e.serie <> 'ticket') u
    GROUP BY u.c, u.a;
END $$;

-- Plus grand n° de ticket : copies présentes, ventes purgées (071) et table des derniers n° émis. Garde de rejeu dans 071.
CREATE OR REPLACE FUNCTION cloud_dernier_ticket() RETURNS bigint
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_officine_courante();
BEGIN
    IF v_off IS NULL THEN RAISE EXCEPTION 'Officine courante non posée (app.officine_id)'; END IF;
    RETURN greatest(cloud_ticket_lu(), (SELECT e.maximum FROM cloud_numero_emis e WHERE e.officine_id = v_off AND e.serie = 'ticket' AND e.annee = 0));
END $$;

-- Effacement d'une officine partie (dernière liste : 071) : la table est effacée avant les époques
CREATE OR REPLACE FUNCTION cloud_effacement_tables_techniques() RETURNS text[]
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT ARRAY['cloud_anomalie_integrite', 'cloud_integrite_sceau', 'cloud_integrite_etat', 'cloud_integrite_officine',
                 'ordre_central', 'descendant', 'officine_descendant', 'chargement', 'officine_volume_jour',
                 'cloud_journal_ancre', 'cloud_journal_renvoi_ignore', 'cloud_miroir_ancre', 'cloud_numero_emis', 'officine_epoque']
$$;

-- ---- 6. Droits ----
REVOKE ALL ON FUNCTION cloud_numero_emis_garde(), cloud_numero_emis_noter(uuid, text, integer, bigint), cloud_numeros_lus(), cloud_ticket_lu(),
    cloud_numero_emis_recalculer(), cloud_numero_emis_declencheur(), cloud_numero_emis_declencheur_ligne(), cloud_derniers_numeros(), cloud_dernier_ticket(), cloud_effacement_tables_techniques() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_derniers_numeros(), cloud_dernier_ticket() TO pharma_cloud_api;
COMMENT ON FUNCTION cloud_derniers_numeros() IS 'Plus grands n° de factures, avoirs (par année), C-, R-, RC-, RG-, BS- de l''officine courante : maximum entre la table cloud_numero_emis (jamais purgée) et les copies présentes (route /maximums, entrées réservées) ; scripts 072 et 086.';
COMMENT ON FUNCTION cloud_dernier_ticket() IS 'Plus grand n° de ticket de l''officine courante : copies présentes, ventes purgées et table cloud_numero_emis (route /maximums, entrée « #ticket ») ; scripts 024, 071 et 086.';
COMMENT ON FUNCTION cloud_numero_emis_recalculer() IS 'Rattrapage de cloud_numero_emis pour l''officine courante depuis les copies présentes (ne fait que monter) ; propriétaire seulement ; script 086.';

-- ---- 7. Remplissage initial, officine par officine (réglage d'officine local à la transaction) ----
DO $remplissage$
DECLARE o record;
BEGIN
    FOR o IN SELECT f.id FROM officine f ORDER BY f.id LOOP
        PERFORM set_config('app.officine_id', o.id::text, true);
        PERFORM cloud_numero_emis_recalculer();
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
END $remplissage$;

COMMIT;
