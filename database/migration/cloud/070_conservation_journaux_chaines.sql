-- =====================================================================
-- 070 -- Conservation au central des journaux chaînés et purge automatique des lots bruts (décisions du titulaire du 2026-11-30)
--   Objet : copies centrales de journal_vente, journal_registre_psychotrope et journal_audit (tables miroir, script 002). Les bases des
--   officines ne changent pas (aucun script database/ hors cloud). Les tables miroir (vente, ligne_vente…) ne sont pas traitées ici (071).
--   Décisions :
--   1. Durée : 6 ans comptés jusqu'à la fin de l'année civile (une ligne du 15/03/2026 est gardée jusqu'au 31/12/2032) ; sont purgées les
--      lignes datées avant le 1er janvier de (année courante - 6), année et jour d'Algérie (Africa/Algiers).
--      Date de référence : colonne enregistrée par la base de l'officine au chaînage, jamais vide, croissante avec le rang, déjà
--      colonne_date du référentiel cloud_chaine_reference (012) : journal_vente.enregistre_le (survenu_le peut être antérieur pour un
--      événement saisi après coup : une purge sur survenu_le pourrait couper la chaîne au milieu), journal_registre_psychotrope.cree_le
--      (inscrit_le peut être vide), journal_audit.cree_le. Au central ces colonnes peuvent être vides : une ligne sans date n'est jamais
--      purgée.
--   2. Mécanisme : PAS de partition (synchro générique jsonb_populate_record + ON CONFLICT (officine_id, id)) ; suppression par lots de
--      taille bornée, une transaction courte par lot (la fonction traite UN lot par appel ; le service ou la console rappelle) ; index
--      BRIN sur la colonne date de chaque journal.
--   3. Chaînes (journal_vente, registre) : on ne purge qu'un DÉBUT de chaîne, sans trou, déjà vérifié par le central
--      (cloud_integrite_etat.dernier_rang), jamais au-delà d'une restauration (bifurcation, version divergente, deux lignes d'un même
--      rang). Une ancre par chaîne (officine, journal, cle_chaine) garde le rang, le n°, la date et l'empreinte de la DERNIÈRE ligne
--      purgée : la vérification d'intégrité (012, 023) repart de là au lieu de signaler un trou ; sceaux, vérification croisée et
--      tickets tiennent compte des lignes purgées. journal_audit (non chaîné) : ancre avec la seule limite de purge.
--   4. Ajout seul : les déclencheurs restent actifs ; la purge passe par une autorisation locale à la transaction (réglage
--      cloud.journal_purge = officine|journal|chaîne|rang maximal, posé par la purge seulement, même principe que
--      cloud.lot_recu_operation du 004), contrôlée ligne par ligne (journal, chaîne, rang, date, verrou ouvert).
--   5. Verrou : purge des journaux FERMÉE par défaut (cloud_parametre.purge_journaux_active), ouverte par la console
--      (--purge-journaux activer) ; simulation (--purger-journaux --simulation) ; chaque purge au journal de sécurité (journal_purge :
--      officine, journal, chaîne, nombre de lignes, période).
--   6. Service de fond de l'API centrale (PurgeConservation, chaque jour) : cloud_purger_lots_auto() (lots bruts, verrou purge_lots_active
--      du 004 respecté : rien s'il est fermé) puis cloud_purger_journaux_auto() en janvier seulement ; un seul à la fois (verrous
--      consultatifs), jamais bloquant, reprise après échec (chaque lot validé ; l'ancre dit où reprendre).
--   7. Renvoi : une ligne reçue (synchro ou chargement complet) plus ancienne que la limite d'une purge déjà faite et absente du central
--      est ignorée sans erreur (déclencheur BEFORE INSERT) ; compte par jour (cloud_journal_renvoi_ignore) et trace au journal de sécurité
--      (journal_renvoi_ignore, une par jour, officine et journal). Une ligne encore présente suit le chemin habituel (ajout seul, anomalie
--      si contenu différent) ; les lignes absentes (sync_absente_le) ne sont marquées que parmi les lignes présentes : inchangé.
--   Redéfinitions (gardes de rejeu ajoutées aux scripts 012, 022, 023 et 027 ; marqueur : table cloud_journal_ancre) :
--   cloud_integrite_ajout_seul (022), cloud_integrite_verifier_chaine_lineaire, cloud_integrite_verifier_branches,
--   cloud_integrite_verifier_sceaux, cloud_integrite_verifier_croisee (023), cloud_integrite_verifier_tickets (012),
--   cloud_effacement_tables_techniques (027 : ancres et comptes des renvois effacés avec une officine partie).
--   Prérequis : 069. Retour : retour/070_…_retour.sql. Idempotent. Durée légale propre au registre des psychotropes : À VÉRIFIER
--   (docs/regles-metier.md, docs/mise-en-production.md § 7.3) ; depuis le script 073, journal_registre_psychotrope n'est plus purgé
--   (cloud_journal_purge_borne redéfinie par le 073, garde de rejeu ici).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_reseau_journal_entretenir()') IS NULL THEN
        RAISE EXCEPTION 'Script 069 absent : le passer avant 070. Rien n''a été modifié.';
    END IF;
    IF current_setting('server_version_num')::int < 180000 THEN
        RAISE EXCEPTION 'PostgreSQL 18 exigé. Rien n''a été modifié.';
    END IF;
    IF to_regclass('public.journal_vente') IS NULL OR to_regclass('public.journal_registre_psychotrope') IS NULL OR to_regclass('public.journal_audit') IS NULL THEN
        RAISE EXCEPTION 'Tables miroir des journaux absentes (script 002). Rien n''a été modifié.';
    END IF;
END $prerequis$;

BEGIN;

-- ---- 1. Verrou (fermé par défaut) ----
ALTER TABLE cloud_parametre ADD COLUMN IF NOT EXISTS purge_journaux_active boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN cloud_parametre.purge_journaux_active IS 'Purge de conservation des journaux (6 ans civils) ouverte ; fermée par défaut, ouverte par --purge-journaux activer (script 070).';

-- ---- 2. Règle de conservation (fonctions pures) ----
-- Premier instant encore gardé : 1er janvier de (année courante - 6), heure d'Algérie. Ligne du 15/03/2026 : gardée jusqu'au 31/12/2032.
-- Garde de rejeu (2026-12-13, lot « petits correctifs ») : durée portée à 10 ans par le script 135 ; rejouer ce script après 135 ne la
-- ramène pas à 6 ans (marqueur : table cloud_reglage_editeur, posée par 135).
DO $rejeu$ BEGIN
    IF to_regclass('public.cloud_reglage_editeur') IS NOT NULL THEN
        RAISE NOTICE 'cloud_journal_conservation_limite : définition plus récente (script 135, 10 ans) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_journal_conservation_limite(p_maintenant timestamptz DEFAULT now()) RETURNS timestamptz
LANGUAGE sql STABLE AS $f$
    SELECT make_date(extract(year FROM (p_maintenant AT TIME ZONE 'Africa/Algiers'))::int - 6, 1, 1)::timestamp AT TIME ZONE 'Africa/Algiers'
$f$;
$def$;
    END IF;
END $rejeu$;
-- Période de la purge automatique : janvier (heure d'Algérie)
CREATE OR REPLACE FUNCTION cloud_journal_purge_periode(p_maintenant timestamptz DEFAULT now()) RETURNS boolean
LANGUAGE sql STABLE AS $$
    SELECT extract(month FROM (p_maintenant AT TIME ZONE 'Africa/Algiers')) = 1
$$;
-- Colonne date de référence de chaque journal (même colonne que cloud_chaine_reference.colonne_date pour les journaux chaînés)
CREATE OR REPLACE FUNCTION cloud_journal_colonne_date(p_journal text) RETURNS text
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_journal WHEN 'journal_vente' THEN 'enregistre_le' WHEN 'journal_registre_psychotrope' THEN 'cree_le'
                          WHEN 'journal_audit' THEN 'cree_le' END
$$;

-- ---- 3. Ancres et comptes des renvois ignorés (aucun droit direct ; cloisonnés par officine) ----
CREATE TABLE IF NOT EXISTS cloud_journal_ancre (
    officine_id      uuid        NOT NULL,
    journal          text        NOT NULL CONSTRAINT ck_cloud_journal_ancre_journal
                                 CHECK (journal IN ('journal_vente', 'journal_registre_psychotrope', 'journal_audit')),
    cle_chaine       text        NOT NULL,
    rang             bigint      CONSTRAINT ck_cloud_journal_ancre_rang CHECK (rang >= 1),
    ligne_id         bigint,
    hash             bytea,
    date_ligne       timestamptz,
    purge_avant      timestamptz NOT NULL,
    lignes_purgees   bigint      NOT NULL DEFAULT 0 CONSTRAINT ck_cloud_journal_ancre_lignes CHECK (lignes_purgees >= 0),
    campagne_lignes  bigint      NOT NULL DEFAULT 0 CONSTRAINT ck_cloud_journal_ancre_campagne CHECK (campagne_lignes >= 0),
    campagne_du      timestamptz,
    campagne_au      timestamptz,
    purge_le         timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (officine_id, journal, cle_chaine),
    CONSTRAINT ck_cloud_journal_ancre_forme CHECK (CASE WHEN journal = 'journal_audit' THEN cle_chaine = '' AND rang IS NULL AND hash IS NULL
                                                        ELSE rang IS NOT NULL AND hash IS NOT NULL END)
);
COMMENT ON TABLE cloud_journal_ancre IS 'Conservation des journaux (script 070) : par chaîne, rang, n°, date et empreinte de la dernière ligne purgée (la vérification d''intégrité repart de là) ; limite de la dernière purge ; cumul ; modifiée par la purge seulement ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS cloud_journal_renvoi_ignore (
    officine_id  uuid        NOT NULL,
    journal      text        NOT NULL,
    jour         date        NOT NULL,
    lignes       bigint      NOT NULL CHECK (lignes >= 0),
    dernier_le   timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (officine_id, journal, jour)
);
COMMENT ON TABLE cloud_journal_renvoi_ignore IS 'Conservation des journaux (script 070) : lignes reçues plus anciennes qu''une purge déjà faite, ignorées, par officine, journal et jour d''Algérie ; aucun droit direct.';

DO $tables$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['cloud_journal_ancre', 'cloud_journal_renvoi_ignore'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('ALTER TABLE %I FORCE ROW LEVEL SECURITY', t);
        EXECUTE format('DROP POLICY IF EXISTS cloisonnement ON %I', t);
        EXECUTE format('CREATE POLICY cloisonnement ON %I USING (officine_id = cloud_officine_courante()) WITH CHECK (officine_id = cloud_officine_courante())', t);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', t);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', t); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', t); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', t); END IF;
    END LOOP;
END $tables$;

-- Gardes : ancre écrite par la purge seulement ; comptes mis à jour par le déclencheur de renvoi ; effacement d'une officine partie (021) seul
CREATE OR REPLACE FUNCTION cloud_journal_ancre_garde() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF cloud_effacement_officine_en_cours(OLD.officine_id) THEN RETURN OLD; END IF;
    ELSIF TG_TABLE_NAME = 'cloud_journal_renvoi_ignore' OR coalesce(current_setting('cloud.journal_purge', true), '') <> '' THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION '% : modifiée par la purge de conservation seulement (script 070)', TG_TABLE_NAME;
END $$;
DO $gardes$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['cloud_journal_ancre', 'cloud_journal_renvoi_ignore'] LOOP
        EXECUTE format('DROP TRIGGER IF EXISTS trg_%s_garde ON %I', t, t);
        EXECUTE format('CREATE TRIGGER trg_%s_garde BEFORE INSERT OR UPDATE OR DELETE ON %I FOR EACH ROW EXECUTE FUNCTION cloud_journal_ancre_garde()', t, t);
        EXECUTE format('DROP TRIGGER IF EXISTS trg_%s_non_vidable ON %I', t, t);
        EXECUTE format('CREATE TRIGGER trg_%s_non_vidable BEFORE TRUNCATE ON %I FOR EACH STATEMENT EXECUTE FUNCTION cloud_ajout_seul()', t, t);
    END LOOP;
END $gardes$;

-- Ancre d'une chaîne pour l'officine courante (ligne vide si aucune purge)
CREATE OR REPLACE FUNCTION cloud_journal_ancre_de(p_journal text, p_cle text) RETURNS cloud_journal_ancre
LANGUAGE sql STABLE AS $$
    SELECT * FROM cloud_journal_ancre x WHERE x.officine_id = cloud_officine_courante() AND x.journal = p_journal AND x.cle_chaine = coalesce(p_cle, '')
$$;

-- ---- 4. Index BRIN sur la date de référence (lignes écrites à peu près dans l'ordre des dates) ----
CREATE INDEX IF NOT EXISTS ix_journal_vente_conservation ON journal_vente USING brin (enregistre_le);
CREATE INDEX IF NOT EXISTS ix_journal_registre_psychotrope_conservation ON journal_registre_psychotrope USING brin (cree_le);
CREATE INDEX IF NOT EXISTS ix_journal_audit_conservation ON journal_audit USING brin (cree_le);

-- ---- 5. Autorisation de purge locale à la transaction (contrôlée ligne par ligne) ----
-- Réglage cloud.journal_purge = « officine|journal|chaîne|rang maximal », posé par cloud_journal_purger_chaine seulement.
CREATE OR REPLACE FUNCTION cloud_journal_purge_permise(p_journal text, p_ligne jsonb) RETURNS boolean
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v text[] := string_to_array(coalesce(current_setting('cloud.journal_purge', true), ''), '|'); v_date timestamptz;
BEGIN
    IF cardinality(v) IS DISTINCT FROM 4 OR v[4] !~ '^[0-9]+$' THEN RETURN false; END IF;
    IF v[1] IS DISTINCT FROM p_ligne ->> 'officine_id' OR v[2] IS DISTINCT FROM p_journal OR v[3] IS DISTINCT FROM coalesce(p_ligne ->> 'cle_chaine', '') THEN
        RETURN false;
    END IF;
    IF (p_ligne ->> 'rang') IS NULL OR (p_ligne ->> 'rang')::bigint > v[4]::bigint THEN RETURN false; END IF;
    v_date := (p_ligne ->> cloud_journal_colonne_date(p_journal))::timestamptz;
    IF v_date IS NULL OR v_date >= cloud_journal_conservation_limite() THEN RETURN false; END IF;
    RETURN coalesce((SELECT p.purge_journaux_active FROM cloud_parametre p WHERE p.id = 1), false);
END $$;

-- Ajout seul des journaux chaînés (remplace la version de 022, identique sauf la première condition : purge de conservation autorisée)
CREATE OR REPLACE FUNCTION cloud_integrite_ajout_seul() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE
    v_sync    text[] := ARRAY['sync_epoque', 'sync_numero', 'sync_recu_le', 'sync_chargement', 'sync_absente_le'];
    v_avant   jsonb;
    v_apres   jsonb;
    v_diff    text[];
    v_filtres text[];
    v_chgt    bigint;
BEGIN
    IF TG_OP = 'DELETE' AND coalesce(current_setting('cloud.journal_purge', true), '') <> ''
       AND cloud_journal_purge_permise(TG_TABLE_NAME, to_jsonb(OLD)) THEN
        RETURN OLD;   -- purge de conservation (script 070) : début de chaîne vérifié, daté avant la limite, verrou ouvert
    END IF;
    IF TG_OP = 'DELETE' AND cloud_effacement_officine_en_cours(OLD.officine_id) THEN
        RETURN OLD;   -- effacement d'une officine partie, durée de conservation écoulée (script 021)
    END IF;
    IF TG_OP = 'UPDATE' THEN
        v_avant := to_jsonb(OLD) - v_sync;
        v_apres := to_jsonb(NEW) - v_sync;
        IF v_avant = v_apres THEN RETURN NEW; END IF;   -- renvoi identique (chargement complet), marques du chargement
        SELECT array_agg(k ORDER BY k) INTO v_diff FROM jsonb_object_keys(v_avant || v_apres) k
        WHERE v_avant -> k IS DISTINCT FROM v_apres -> k;
        SELECT colonnes_filtrees INTO v_filtres FROM cloud_chaine_reference WHERE journal = TG_TABLE_NAME;
        IF v_filtres IS NOT NULL AND v_diff <@ v_filtres THEN
            RETURN NULL;   -- seul un texte filtré diffère (listes de l'officine changées) : l'original est gardé, sans anomalie
        END IF;
        IF (to_jsonb(NEW) ->> 'sync_epoque')::int > (to_jsonb(OLD) ->> 'sync_epoque')::int THEN
            v_chgt := cloud_changement_epoque_pour(OLD.officine_id, (to_jsonb(NEW) ->> 'sync_epoque')::int);
            IF v_chgt IS NOT NULL THEN
                -- Restauration déclarée (S6.5-D2 a) : original en place, version reçue gardée à part
                INSERT INTO cloud_ligne_divergente (officine_id, nom_table, cle, cle_chaine, rang, ligne, epoque, numero, epoque_existante, changement_id)
                VALUES (OLD.officine_id, TG_TABLE_NAME, jsonb_build_object('id', v_avant -> 'id'), v_apres ->> 'cle_chaine',
                        (v_apres ->> 'rang')::bigint, v_apres, (to_jsonb(NEW) ->> 'sync_epoque')::int, (to_jsonb(NEW) ->> 'sync_numero')::bigint,
                        (to_jsonb(OLD) ->> 'sync_epoque')::int, v_chgt)
                ON CONFLICT DO NOTHING;
                RETURN NULL;
            END IF;
        END IF;
        PERFORM cloud_integrite_noter(TG_TABLE_NAME, v_avant ->> 'cle_chaine', (v_avant ->> 'rang')::bigint,
            (v_avant ->> 'id') || '@' || NEW.sync_epoque || '/' || NEW.sync_numero, 'modification_refusee',
            format('ligne %s reçue avec un autre contenu (colonnes : %s) : version d''origine gardée', v_avant ->> 'id', array_to_string(v_diff, ', ')));
        RETURN NULL;
    END IF;
    -- DELETE
    v_avant := to_jsonb(OLD);
    PERFORM cloud_integrite_noter(TG_TABLE_NAME, v_avant ->> 'cle_chaine', (v_avant ->> 'rang')::bigint, v_avant ->> 'id', 'suppression_refusee',
        format('suppression de la ligne %s reçue : ligne gardée', v_avant ->> 'id'));
    RETURN NULL;
END $$;

-- ---- 6. Renvoi d'une ligne déjà purgée : ignorée (jamais remise), comptée ----
-- Chemin courant (ligne datée après la limite de conservation, ou sans date) : aucune lecture de table.
CREATE OR REPLACE FUNCTION cloud_journal_renvoi_filtre() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_date timestamptz; v_cle text := ''; v_rang bigint; a cloud_journal_ancre; v_existe boolean; n bigint;
BEGIN
    IF TG_TABLE_NAME = 'journal_vente' THEN
        v_date := NEW.enregistre_le;
    ELSE
        v_date := NEW.cree_le;
    END IF;
    IF v_date IS NULL OR v_date >= cloud_journal_conservation_limite() THEN
        RETURN NEW;
    END IF;
    IF TG_TABLE_NAME <> 'journal_audit' THEN
        v_cle := coalesce(NEW.cle_chaine, ''); v_rang := NEW.rang;
    END IF;
    -- Ligne d'une autre officine que l'officine courante : chemin habituel (le cloisonnement la refusera)
    IF NEW.officine_id IS DISTINCT FROM cloud_officine_courante() THEN RETURN NEW; END IF;
    SELECT * INTO a FROM cloud_journal_ancre x WHERE x.officine_id = NEW.officine_id AND x.journal = TG_TABLE_NAME AND x.cle_chaine = v_cle;
    IF NOT FOUND OR v_date >= a.purge_avant THEN RETURN NEW; END IF;
    -- Chaîne : seulement dans le début déjà purgé (rang au plus celui de l'ancre)
    IF TG_TABLE_NAME <> 'journal_audit' AND (v_rang IS NULL OR v_rang > a.rang) THEN RETURN NEW; END IF;
    -- Ligne encore présente (purge interrompue) : chemin habituel (ajout seul, anomalie si le contenu diffère)
    EXECUTE format('SELECT EXISTS (SELECT 1 FROM public.%I x WHERE x.officine_id = $1 AND x.id = $2)', TG_TABLE_NAME) INTO v_existe USING NEW.officine_id, NEW.id;
    IF v_existe THEN RETURN NEW; END IF;
    n := coalesce(nullif(current_setting('cloud.renvoi_ignore_' || TG_TABLE_NAME, true), ''), '0')::bigint;
    PERFORM set_config('cloud.renvoi_ignore_' || TG_TABLE_NAME, (n + 1)::text, true);
    RETURN NULL;
END $$;

-- Fin de l'instruction : compte du jour et trace au journal de sécurité (une par jour, officine et journal)
CREATE OR REPLACE FUNCTION cloud_journal_renvoi_compter() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE n bigint := coalesce(nullif(current_setting('cloud.renvoi_ignore_' || TG_TABLE_NAME, true), ''), '0')::bigint;
        v_off uuid := cloud_officine_courante();
BEGIN
    IF n = 0 OR v_off IS NULL THEN RETURN NULL; END IF;
    PERFORM set_config('cloud.renvoi_ignore_' || TG_TABLE_NAME, '0', true);
    INSERT INTO cloud_journal_renvoi_ignore AS x (officine_id, journal, jour, lignes)
    VALUES (v_off, TG_TABLE_NAME, (now() AT TIME ZONE 'Africa/Algiers')::date, n)
    ON CONFLICT (officine_id, journal, jour) DO UPDATE SET lignes = x.lignes + EXCLUDED.lignes, dernier_le = now();
    IF NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = v_off AND j.le > now() - interval '1 day'
                   AND j.evenement = 'journal_renvoi_ignore' AND j.detail LIKE TG_TABLE_NAME || ' :%') THEN
        INSERT INTO journal_securite (officine_id, evenement, detail)
        VALUES (v_off, 'journal_renvoi_ignore', format('%s : %s ligne(s) reçue(s), plus ancienne(s) qu''une purge de conservation déjà faite, ignorée(s) (compte par jour : cloud_journal_renvoi_ignore)',
                                                     TG_TABLE_NAME, n));
    END IF;
    RETURN NULL;
END $$;

DO $declencheurs$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['journal_vente', 'journal_registre_psychotrope', 'journal_audit'] LOOP
        EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_journal_renvoi_filtre ON public.%I', t);
        EXECUTE format('CREATE TRIGGER trg_cloud_journal_renvoi_filtre BEFORE INSERT ON public.%I FOR EACH ROW EXECUTE FUNCTION cloud_journal_renvoi_filtre()', t);
        EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_journal_renvoi_compter ON public.%I', t);
        EXECUTE format('CREATE TRIGGER trg_cloud_journal_renvoi_compter AFTER INSERT ON public.%I FOR EACH STATEMENT EXECUTE FUNCTION cloud_journal_renvoi_compter()', t);
    END LOOP;
END $declencheurs$;

-- ---- 7. Purge (un lot par appel ; transaction courte) ----
-- Borne d'une chaîne : jamais au-delà du point vérifié par le central, ni d'une restauration (rang commun d'une bifurcation, version divergente)
-- Garde de rejeu (2026-11-30) : définition remplacée par le script 073 (journal gardé selon le catalogue) ; rejouer ce script après 073
-- ne la ramène pas en arrière (marqueur : colonne cloud_conservation_miroir.ordre_sans_mere, posée par 073).
DO $rejeu073$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = to_regclass('public.cloud_conservation_miroir') AND attname = 'ordre_sans_mere' AND NOT attisdropped) THEN
        RAISE NOTICE 'cloud_journal_purge_borne : définition plus récente (script 073) gardée';
    ELSE
        EXECUTE $def073$
CREATE OR REPLACE FUNCTION cloud_journal_purge_borne(p_off uuid, p_journal text, p_cle text, p_verifie bigint) RETURNS bigint
LANGUAGE sql STABLE AS $$
    SELECT least(coalesce(p_verifie, 0),
                 (SELECT min(b.rang_commun) FROM cloud_integrite_bifurcation b WHERE b.officine_id = p_off AND b.journal = p_journal AND b.cle_chaine = p_cle),
                 (SELECT min(d.rang) - 1 FROM cloud_ligne_divergente d WHERE d.officine_id = p_off AND d.nom_table = p_journal AND d.cle_chaine = p_cle))
$$;
$def073$;
    END IF;
END $rejeu073$;

-- Fin d'une campagne de purge d'une chaîne (ou de journal_audit) : une ligne au journal de sécurité, cumul remis à zéro
CREATE OR REPLACE FUNCTION cloud_journal_purge_clore(p_off uuid, p_journal text, p_cle text, p_limite timestamptz) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE a cloud_journal_ancre;
BEGIN
    SELECT * INTO a FROM cloud_journal_ancre x WHERE x.officine_id = p_off AND x.journal = p_journal AND x.cle_chaine = p_cle;
    IF NOT FOUND OR a.campagne_lignes = 0 THEN RETURN; END IF;
    INSERT INTO journal_securite (officine_id, evenement, detail)
    VALUES (p_off, 'journal_purge', left(format('%s%s : %s ligne(s) purgée(s), datées du %s au %s (conservation 6 ans civils : lignes datées avant le %s)%s',
        p_journal, CASE WHEN p_cle = '' THEN '' ELSE ' (chaîne ' || p_cle || ')' END, a.campagne_lignes,
        to_char(a.campagne_du AT TIME ZONE 'Africa/Algiers', 'DD/MM/YYYY'), to_char(a.campagne_au AT TIME ZONE 'Africa/Algiers', 'DD/MM/YYYY'),
        to_char(p_limite AT TIME ZONE 'Africa/Algiers', 'DD/MM/YYYY'),
        CASE WHEN a.rang IS NULL THEN '' ELSE format(' ; ancre : rang %s', a.rang) END), 500));
    PERFORM set_config('cloud.journal_purge', format('%s|%s|%s|0', p_off, p_journal, p_cle), true);
    UPDATE cloud_journal_ancre x SET campagne_lignes = 0, campagne_du = NULL, campagne_au = NULL
    WHERE x.officine_id = p_off AND x.journal = p_journal AND x.cle_chaine = p_cle;
    PERFORM set_config('cloud.journal_purge', '', true);
END $$;

-- Un lot d'une chaîne : rangs suivant l'ancre, contigus, datés avant la limite, au plus p_taille ; l'ancre avance dans la même transaction
CREATE OR REPLACE FUNCTION cloud_journal_purger_chaine(p_off uuid, p_journal text, p_cle text, p_verifie bigint, p_limite timestamptz, p_taille integer,
    OUT lignes bigint, OUT du timestamptz, OUT au timestamptz, OUT termine boolean)
LANGUAGE plpgsql AS $$
DECLARE
    v_col   text := cloud_journal_colonne_date(p_journal);
    a       cloud_journal_ancre;
    v_a     bigint;
    v_borne bigint;
    v_hi    bigint;
    v_stop  bigint;
    v_k     bigint;
    v_dist  bigint;
    v_id    bigint;
    v_hash  bytea;
    v_date  timestamptz;
    v_reste boolean;
BEGIN
    lignes := 0; termine := true;
    SELECT * INTO a FROM cloud_journal_ancre x WHERE x.officine_id = p_off AND x.journal = p_journal AND x.cle_chaine = p_cle FOR UPDATE;
    v_a := coalesce(a.rang, 0);
    v_borne := coalesce(cloud_journal_purge_borne(p_off, p_journal, p_cle, p_verifie), 0);
    v_hi := least(v_a + p_taille, v_borne);
    IF v_hi > v_a THEN
        -- Premier rang à garder dans la fenêtre (daté après la limite, ou sans date)
        EXECUTE format('SELECT min(r.rang) FROM public.%1$I r WHERE r.officine_id = $1 AND r.cle_chaine = $2 AND r.rang > $3 AND r.rang <= $4
                        AND (r.%2$I IS NULL OR r.%2$I >= $5)', p_journal, v_col)
            INTO v_stop USING p_off, p_cle, v_a, v_hi, p_limite;
        v_k := coalesce(v_stop - 1, v_hi);
        -- Deux lignes d'un même rang (restauration) : jamais purgées, ni ce qui suit
        EXECUTE format('SELECT min(x.rang) FROM (SELECT r.rang FROM public.%I r WHERE r.officine_id = $1 AND r.cle_chaine = $2 AND r.rang > $3 AND r.rang <= $4
                        GROUP BY r.rang HAVING count(*) > 1) x', p_journal)
            INTO v_stop USING p_off, p_cle, v_a, v_k;
        v_k := least(v_k, v_stop - 1);
    END IF;
    IF v_k IS NOT NULL AND v_k > v_a THEN
        PERFORM set_config('cloud.journal_purge', format('%s|%s|%s|%s', p_off, p_journal, p_cle, v_k), true);
        EXECUTE format('WITH d AS (DELETE FROM public.%1$I r WHERE r.officine_id = $1 AND r.cle_chaine = $2 AND r.rang > $3 AND r.rang <= $4
                                   RETURNING r.rang, r.id, r.hash, r.%2$I AS le)
                        SELECT count(*), count(DISTINCT d.rang), min(d.le), max(d.le), (array_agg(d.id ORDER BY d.rang DESC))[1],
                               (array_agg(d.hash ORDER BY d.rang DESC))[1], (array_agg(d.le ORDER BY d.rang DESC))[1] FROM d', p_journal, v_col)
            INTO lignes, v_dist, du, au, v_id, v_hash, v_date USING p_off, p_cle, v_a, v_k;
        -- Garde : chaque rang de la fenêtre purgé une fois, sans trou, ligne d'ancrage avec empreinte (sinon tout le lot est annulé)
        IF lignes <> v_k - v_a OR v_dist <> lignes OR v_hash IS NULL THEN
            RAISE EXCEPTION 'Purge de conservation refusée : % (chaîne %), % ligne(s) purgeable(s) trouvée(s) pour les rangs % à % : rien n''est purgé',
                p_journal, p_cle, lignes, v_a + 1, v_k USING ERRCODE = 'P0001';
        END IF;
        INSERT INTO cloud_journal_ancre AS x (officine_id, journal, cle_chaine, rang, ligne_id, hash, date_ligne, purge_avant, lignes_purgees,
                                              campagne_lignes, campagne_du, campagne_au, purge_le)
        VALUES (p_off, p_journal, p_cle, v_k, v_id, v_hash, v_date, p_limite, lignes, lignes, du, au, now())
        ON CONFLICT (officine_id, journal, cle_chaine) DO UPDATE SET rang = EXCLUDED.rang, ligne_id = EXCLUDED.ligne_id, hash = EXCLUDED.hash,
            date_ligne = EXCLUDED.date_ligne, purge_avant = greatest(x.purge_avant, EXCLUDED.purge_avant),
            lignes_purgees = x.lignes_purgees + EXCLUDED.lignes_purgees, campagne_lignes = x.campagne_lignes + EXCLUDED.campagne_lignes,
            campagne_du = least(x.campagne_du, EXCLUDED.campagne_du), campagne_au = greatest(x.campagne_au, EXCLUDED.campagne_au), purge_le = now();
        PERFORM set_config('cloud.journal_purge', '', true);
        -- Reste-t-il un rang purgeable juste après ?
        EXECUTE format('SELECT EXISTS (SELECT 1 FROM public.%1$I r WHERE r.officine_id = $1 AND r.cle_chaine = $2 AND r.rang = $3 AND r.%2$I < $4)', p_journal, v_col)
            INTO v_reste USING p_off, p_cle, v_k + 1, p_limite;
        termine := NOT (v_reste AND v_k + 1 <= v_borne);
    END IF;
    IF termine THEN
        PERFORM cloud_journal_purge_clore(p_off, p_journal, p_cle, p_limite);
    END IF;
END $$;

-- Un lot de journal_audit (non chaîné) d'une officine : lignes datées avant la limite, au plus p_taille
-- Garde de rejeu (2026-11-30) : définition remplacée par le script 071 ; rejouer ce script après 071 ne la ramène pas en arrière
-- (marqueur : table cloud_miroir_ancre, posée par 071).
DO $rejeu071$ BEGIN
    IF to_regclass('public.cloud_miroir_ancre') IS NOT NULL THEN
        RAISE NOTICE 'cloud_journal_purger_audit : définition plus récente (script 071) gardée';
    ELSE
        EXECUTE $def071$
CREATE OR REPLACE FUNCTION cloud_journal_purger_audit(p_off uuid, p_limite timestamptz, p_taille integer,
    OUT lignes bigint, OUT du timestamptz, OUT au timestamptz, OUT termine boolean)
LANGUAGE plpgsql AS $$
BEGIN
    PERFORM 1 FROM cloud_journal_ancre x WHERE x.officine_id = p_off AND x.journal = 'journal_audit' AND x.cle_chaine = '' FOR UPDATE;
    WITH d AS (DELETE FROM journal_audit r
               WHERE r.ctid = ANY (ARRAY(SELECT j.ctid FROM journal_audit j WHERE j.officine_id = p_off AND j.cree_le < p_limite LIMIT p_taille))
                 AND r.officine_id = p_off AND r.cree_le < p_limite
               RETURNING r.cree_le)
    SELECT count(*), min(d.cree_le), max(d.cree_le) INTO lignes, du, au FROM d;
    IF lignes > 0 THEN
        PERFORM set_config('cloud.journal_purge', format('%s|journal_audit||0', p_off), true);
        INSERT INTO cloud_journal_ancre AS x (officine_id, journal, cle_chaine, date_ligne, purge_avant, lignes_purgees, campagne_lignes, campagne_du, campagne_au, purge_le)
        VALUES (p_off, 'journal_audit', '', au, p_limite, lignes, lignes, du, au, now())
        ON CONFLICT (officine_id, journal, cle_chaine) DO UPDATE SET date_ligne = greatest(x.date_ligne, EXCLUDED.date_ligne),
            purge_avant = greatest(x.purge_avant, EXCLUDED.purge_avant), lignes_purgees = x.lignes_purgees + EXCLUDED.lignes_purgees,
            campagne_lignes = x.campagne_lignes + EXCLUDED.campagne_lignes, campagne_du = least(x.campagne_du, EXCLUDED.campagne_du),
            campagne_au = greatest(x.campagne_au, EXCLUDED.campagne_au), purge_le = now();
        PERFORM set_config('cloud.journal_purge', '', true);
    END IF;
    termine := lignes < p_taille;
    IF termine THEN
        PERFORM cloud_journal_purge_clore(p_off, 'journal_audit', '', p_limite);
    END IF;
END $$;
$def071$;
    END IF;
END $rejeu071$;

-- Un lot de purge, toutes officines : le premier lot trouvé est purgé (une chaîne ou journal_audit d'une officine), puis retour.
-- Statuts : « ferme » (verrou fermé, rien), « deja_en_cours », « lot » (un lot purgé : rappeler), « termine » (plus rien), « partiel »
-- (verrou de ligne attendu plus de 10 s : reprise au prochain appel). Rappeler tant que le statut est « lot ».
CREATE OR REPLACE FUNCTION cloud_purger_journaux_lot(p_taille integer DEFAULT 50000)
RETURNS TABLE (statut text, officine_id uuid, journal text, cle_chaine text, lignes bigint, du timestamptz, au timestamptz, termine boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_lim timestamptz := cloud_journal_conservation_limite(); o record; c record; r record;
BEGIN
    IF p_taille IS NULL OR p_taille NOT BETWEEN 1 AND 1000000 THEN
        RAISE EXCEPTION 'Taille de lot attendue entre 1 et 1 000 000 (demandé : %)', p_taille USING ERRCODE = '22023';
    END IF;
    IF NOT coalesce((SELECT p.purge_journaux_active FROM cloud_parametre p WHERE p.id = 1), false) THEN
        RETURN QUERY SELECT 'ferme'::text, NULL::uuid, NULL::text, NULL::text, 0::bigint, NULL::timestamptz, NULL::timestamptz, true;
        RETURN;
    END IF;
    IF NOT pg_try_advisory_xact_lock(hashtextextended('cloud_journaux_conservation', 0)) THEN
        RETURN QUERY SELECT 'deja_en_cours'::text, NULL::uuid, NULL::text, NULL::text, 0::bigint, NULL::timestamptz, NULL::timestamptz, false;
        RETURN;
    END IF;
    PERFORM set_config('lock_timeout', '10s', true);
    BEGIN
        FOR o IN SELECT f.id FROM officine f ORDER BY f.id LOOP
            PERFORM set_config('app.officine_id', o.id::text, true);
            -- Chaînes déjà vérifiées par le central (une chaîne jamais vérifiée n'est jamais purgée)
            FOR c IN SELECT e.journal AS j, e.cle_chaine AS k, e.dernier_rang AS v FROM cloud_integrite_etat e
                     WHERE e.officine_id = o.id AND e.journal IN ('journal_vente', 'journal_registre_psychotrope') ORDER BY e.journal, e.cle_chaine LOOP
                SELECT * INTO r FROM cloud_journal_purger_chaine(o.id, c.j, c.k, c.v, v_lim, p_taille);
                IF r.lignes > 0 THEN
                    PERFORM set_config('app.officine_id', '', true);
                    RETURN QUERY SELECT 'lot'::text, o.id, c.j, c.k, r.lignes, r.du, r.au, r.termine;
                    RETURN;
                END IF;
            END LOOP;
            SELECT * INTO r FROM cloud_journal_purger_audit(o.id, v_lim, p_taille);
            IF r.lignes > 0 THEN
                PERFORM set_config('app.officine_id', '', true);
                RETURN QUERY SELECT 'lot'::text, o.id, 'journal_audit'::text, ''::text, r.lignes, r.du, r.au, r.termine;
                RETURN;
            END IF;
        END LOOP;
    EXCEPTION WHEN lock_not_available THEN
        RETURN QUERY SELECT 'partiel'::text, NULL::uuid, NULL::text, NULL::text, 0::bigint, NULL::timestamptz, NULL::timestamptz, false;
        RETURN;
    END;
    PERFORM set_config('app.officine_id', '', true);
    RETURN QUERY SELECT 'termine'::text, NULL::uuid, NULL::text, NULL::text, 0::bigint, NULL::timestamptz, NULL::timestamptz, true;
END $$;

-- Service de fond de l'API centrale : en janvier seulement (heure d'Algérie) ; hors période : « hors_periode », rien n'est lu
CREATE OR REPLACE FUNCTION cloud_purger_journaux_auto(p_taille integer DEFAULT 50000)
RETURNS TABLE (statut text, officine_id uuid, journal text, cle_chaine text, lignes bigint, du timestamptz, au timestamptz, termine boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF NOT coalesce((SELECT p.purge_journaux_active FROM cloud_parametre p WHERE p.id = 1), false) THEN
        RETURN QUERY SELECT 'ferme'::text, NULL::uuid, NULL::text, NULL::text, 0::bigint, NULL::timestamptz, NULL::timestamptz, true;
        RETURN;
    END IF;
    IF NOT cloud_journal_purge_periode() THEN
        RETURN QUERY SELECT 'hors_periode'::text, NULL::uuid, NULL::text, NULL::text, 0::bigint, NULL::timestamptz, NULL::timestamptz, true;
        RETURN;
    END IF;
    RETURN QUERY SELECT * FROM cloud_purger_journaux_lot(p_taille);
END $$;

-- Simulation (console) : par officine, journal et chaîne, lignes que la purge retirerait (toutes les passes) et lignes datées avant la
-- limite mais gardées (chaîne non vérifiée, restauration, rang suivant manquant) ; rien n'est supprimé, rien n'est écrit
CREATE OR REPLACE FUNCTION cloud_purger_journaux_simulation()
RETURNS TABLE (officine_id uuid, journal text, cle_chaine text, lignes bigint, du timestamptz, au timestamptz, gardees bigint)
LANGUAGE plpgsql AS $$
DECLARE v_lim timestamptz := cloud_journal_conservation_limite(); o record; t text; c record; v_col text; v_a bigint; v_borne bigint;
        v_stop bigint; v_k bigint; v_n bigint; v_du timestamptz; v_au timestamptz; v_vieilles bigint;
BEGIN
    FOR o IN SELECT f.id FROM officine f ORDER BY f.id LOOP
        PERFORM set_config('app.officine_id', o.id::text, true);
        FOREACH t IN ARRAY ARRAY['journal_vente', 'journal_registre_psychotrope'] LOOP
            v_col := cloud_journal_colonne_date(t);
            FOR c IN EXECUTE format('SELECT r.cle_chaine AS k, count(*) AS n FROM public.%1$I r WHERE r.officine_id = $1 AND r.%2$I < $2 GROUP BY r.cle_chaine ORDER BY 1', t, v_col)
                     USING o.id, v_lim LOOP
                v_a := coalesce((SELECT x.rang FROM cloud_journal_ancre x WHERE x.officine_id = o.id AND x.journal = t AND x.cle_chaine = coalesce(c.k, '')), 0);
                v_borne := coalesce(cloud_journal_purge_borne(o.id, t, c.k,
                    (SELECT e.dernier_rang FROM cloud_integrite_etat e WHERE e.officine_id = o.id AND e.journal = t AND e.cle_chaine = c.k)), 0);
                v_n := 0; v_du := NULL; v_au := NULL;
                IF c.k IS NOT NULL AND v_borne > v_a THEN
                    EXECUTE format('SELECT min(r.rang) FROM public.%1$I r WHERE r.officine_id = $1 AND r.cle_chaine = $2 AND r.rang > $3 AND r.rang <= $4
                                    AND (r.%2$I IS NULL OR r.%2$I >= $5)', t, v_col) INTO v_stop USING o.id, c.k, v_a, v_borne, v_lim;
                    v_k := coalesce(v_stop - 1, v_borne);
                    EXECUTE format('SELECT min(x.rang) FROM (SELECT r.rang FROM public.%I r WHERE r.officine_id = $1 AND r.cle_chaine = $2 AND r.rang > $3 AND r.rang <= $4
                                    GROUP BY r.rang HAVING count(*) > 1) x', t) INTO v_stop USING o.id, c.k, v_a, v_k;
                    v_k := least(v_k, v_stop - 1);
                    EXECUTE format('SELECT count(*), min(r.%2$I), max(r.%2$I) FROM public.%1$I r WHERE r.officine_id = $1 AND r.cle_chaine = $2 AND r.rang > $3 AND r.rang <= $4', t, v_col)
                        INTO v_n, v_du, v_au USING o.id, c.k, v_a, v_k;
                    -- Fenêtre avec un trou (rang manquant) : la purge s'arrêterait au trou ; rien n'est annoncé
                    IF v_n <> v_k - v_a THEN v_n := 0; v_du := NULL; v_au := NULL; END IF;
                END IF;
                v_vieilles := c.n;
                IF v_n > 0 OR v_vieilles > 0 THEN
                    officine_id := o.id; journal := t; cle_chaine := coalesce(c.k, ''); lignes := v_n; du := v_du; au := v_au; gardees := v_vieilles - v_n;
                    RETURN NEXT;
                END IF;
            END LOOP;
        END LOOP;
        SELECT count(*), min(j.cree_le), max(j.cree_le) INTO v_n, v_du, v_au FROM journal_audit j WHERE j.officine_id = o.id AND j.cree_le < v_lim;
        IF v_n > 0 THEN
            officine_id := o.id; journal := 'journal_audit'; cle_chaine := ''; lignes := v_n; du := v_du; au := v_au; gardees := 0;
            RETURN NEXT;
        END IF;
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- Ouverture / fermeture du verrou (console, propriétaire de la base)
CREATE OR REPLACE FUNCTION cloud_regler_purge_journaux(p_active boolean) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    UPDATE cloud_parametre SET purge_journaux_active = coalesce(p_active, false) WHERE id = 1;
    INSERT INTO journal_securite (evenement, detail)
    VALUES ('reglage_purge_journaux', CASE WHEN p_active THEN 'purge de conservation des journaux (6 ans civils) OUVERTE'
                                           ELSE 'purge de conservation des journaux fermée' END);
END $$;

-- ---- 8. Lots bruts : purge automatique quotidienne (service de l'API centrale), sous le verrou purge_lots_active du script 004 ----
-- Verrou fermé : rien n'est lu ni effacé (statut « ferme »). Un seul à la fois. Verrou de ligne attendu 10 s au plus (« partiel »).
CREATE OR REPLACE FUNCTION cloud_purger_lots_auto(OUT statut text, OUT officines integer, OUT lots_effaces bigint)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE r record;
BEGIN
    statut := 'ferme'; officines := 0; lots_effaces := 0;
    IF NOT coalesce((SELECT p.purge_lots_active FROM cloud_parametre p WHERE p.id = 1), false) THEN
        RETURN;
    END IF;
    IF NOT pg_try_advisory_xact_lock(hashtextextended('cloud_lots_conservation', 0)) THEN
        statut := 'deja_en_cours';
        RETURN;
    END IF;
    PERFORM set_config('lock_timeout', '10s', true);
    BEGIN
        FOR r IN SELECT x.lots FROM cloud_purger_lots(false) x LOOP
            officines := officines + 1;
            lots_effaces := lots_effaces + r.lots;
        END LOOP;
        statut := 'ok';
    EXCEPTION WHEN lock_not_available THEN
        statut := 'partiel'; officines := 0; lots_effaces := 0;
    END;
END $$;

-- ---- 9. Vérification d'intégrité : reprise à l'ancre (remplace les définitions du script 023 et, pour les tickets, du script 012) ----
-- Vérification d'origine, par rang (script 023) : la vérification complète, ou une reprise derrière l'ancre, repart de l'ancre
CREATE OR REPLACE FUNCTION cloud_integrite_verifier_chaine_lineaire(p_journal text, p_cle text, p_complete boolean, p_delai interval) RETURNS text
LANGUAGE plpgsql AS $$
DECLARE
    v_off     uuid := cloud_officine_courante();
    ref       cloud_chaine_reference;
    e         cloud_integrite_etat;
    v_rang    bigint := 0;
    v_prec    bytea;
    v_algo    text;
    v_nv      bigint := 0;
    v_statut  text := 'ok';
    v_rupture bigint;
    v_marque  text;
    l         record;
    v_calc    bytea;
    a         cloud_journal_ancre;
BEGIN
    SELECT * INTO ref FROM cloud_chaine_reference WHERE journal = p_journal;
    SELECT * INTO e FROM cloud_integrite_etat WHERE officine_id = v_off AND journal = p_journal AND cle_chaine = p_cle FOR UPDATE;
    IF FOUND AND NOT p_complete THEN
        IF e.statut = 'rupture' THEN RETURN 'rupture'; END IF;   -- la vérification complète repart du rang 1
        v_rang := e.dernier_rang; v_prec := e.dernier_hash; v_algo := e.algorithme; v_nv := e.non_verifiables;
    END IF;
    -- Script 070 : début de chaîne purgé (conservation) : reprise à l'ancre (rang et empreinte de la dernière ligne purgée)
    a := cloud_journal_ancre_de(p_journal, p_cle);
    IF a.rang IS NOT NULL AND a.rang > v_rang THEN
        v_rang := a.rang; v_prec := a.hash; v_algo := CASE length(a.hash) WHEN 32 THEN 'sha256' WHEN 64 THEN 'sha512' END;
    END IF;
    SELECT coalesce(string_agg(format('coalesce(r.%I::text, '''') ~ %L', c, cloud_integrite_marqueurs()), ' OR '), 'false')
      INTO v_marque FROM unnest(ref.colonnes_filtrees) c;
    FOR l IN EXECUTE format(
        'SELECT r.id::text AS id, r.rang, r.hash, r.hash_precedent, r.sync_recu_le, %s AS canonique, (%s) AS marque
         FROM public.%I r WHERE r.officine_id = $1 AND r.cle_chaine = $2 AND r.rang > $3 ORDER BY r.rang',
        CASE WHEN ref.mode = 'complet' THEN cloud_integrite_expression(p_journal) ELSE 'NULL::text' END, v_marque, p_journal)
        USING v_off, p_cle, v_rang
    LOOP
        IF l.rang IS DISTINCT FROM v_rang + 1 THEN
            -- Trou : les lignes suivantes sont arrivées ; anomalie seulement si le manque dure plus que le délai
            IF l.sync_recu_le < now() - p_delai THEN
                PERFORM cloud_integrite_noter(p_journal, p_cle, v_rang + 1, NULL, 'ligne_manquante',
                    format('rang %s jamais reçu (rang %s reçu le %s)', v_rang + 1, l.rang, to_char(l.sync_recu_le AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI "UTC"')));
                v_statut := 'rupture'; v_rupture := v_rang + 1;
            ELSE
                v_statut := 'attente';
            END IF;
            EXIT;
        END IF;
        IF v_rang = 0 THEN
            v_algo := CASE length(l.hash) WHEN 32 THEN 'sha256' WHEN 64 THEN 'sha512' END;
            IF v_algo IS NULL THEN
                PERFORM cloud_integrite_noter(p_journal, p_cle, l.rang, l.id, 'algorithme_inconnu',
                    format('empreinte de %s octets : algorithme inconnu', coalesce(length(l.hash), 0)));
                v_statut := 'rupture'; v_rupture := l.rang; EXIT;
            END IF;
            v_prec := decode(repeat('00', length(l.hash)), 'hex');
        END IF;
        IF l.hash_precedent IS DISTINCT FROM v_prec OR length(l.hash) IS DISTINCT FROM length(v_prec) THEN
            PERFORM cloud_integrite_noter(p_journal, p_cle, l.rang, l.id, 'chainage_rompu', 'empreinte précédente différente de celle de la ligne d''avant',
                encode(v_prec, 'hex'), coalesce(encode(l.hash_precedent, 'hex'), 'vide'));
            v_statut := 'rupture'; v_rupture := l.rang; EXIT;
        END IF;
        IF ref.mode = 'complet' THEN
            v_calc := CASE v_algo WHEN 'sha512' THEN sha512(convert_to(l.canonique, 'UTF8') || v_prec)
                                  ELSE sha256(convert_to(l.canonique, 'UTF8') || v_prec) END;
            IF v_calc IS DISTINCT FROM l.hash THEN
                IF l.marque THEN
                    v_nv := v_nv + 1;   -- texte filtré avant l'envoi : contenu non recalculable, chaînage vérifié
                ELSE
                    PERFORM cloud_integrite_noter(p_journal, p_cle, l.rang, l.id, 'ligne_modifiee', 'empreinte recalculée différente de l''empreinte reçue',
                        encode(v_calc, 'hex'), coalesce(encode(l.hash, 'hex'), 'vide'));
                    v_statut := 'rupture'; v_rupture := l.rang; EXIT;
                END IF;
            END IF;
        END IF;
        v_prec := l.hash;
        v_rang := l.rang;
    END LOOP;
    INSERT INTO cloud_integrite_etat AS x (officine_id, journal, cle_chaine, algorithme, dernier_rang, dernier_hash, statut, rang_rupture,
                                          non_verifiables, verifie_le, verification_complete_le)
    VALUES (v_off, p_journal, p_cle, v_algo, v_rang, v_prec, v_statut, v_rupture, v_nv, now(), CASE WHEN p_complete THEN now() END)
    ON CONFLICT (officine_id, journal, cle_chaine) DO UPDATE SET algorithme = EXCLUDED.algorithme, dernier_rang = EXCLUDED.dernier_rang,
        dernier_hash = EXCLUDED.dernier_hash, statut = EXCLUDED.statut, rang_rupture = EXCLUDED.rang_rupture,
        non_verifiables = EXCLUDED.non_verifiables, verifie_le = EXCLUDED.verifie_le,
        verification_complete_le = coalesce(EXCLUDED.verification_complete_le, x.verification_complete_le);
    RETURN v_statut;
END $$;

-- Vérification par liens d'empreinte (script 023) : départ à l'ancre au lieu du rang 1 quand le début de chaîne est purgé
CREATE OR REPLACE FUNCTION cloud_integrite_verifier_branches(p_journal text, p_cle text, p_delai interval) RETURNS text
LANGUAGE plpgsql AS $$
DECLARE
    v_off     uuid := cloud_officine_courante();
    ref       cloud_chaine_reference;
    v_rang    bigint := 0;
    v_prec    bytea;
    v_algo    text;
    v_nv      bigint := 0;
    v_statut  text := 'ok';
    v_rupture bigint;
    v_ep      int;
    v_cands   int;
    n         record;
    l         record;
    v_res     jsonb;
    v_calc    bytea;
    a         cloud_journal_ancre;
BEGIN
    SELECT * INTO ref FROM cloud_chaine_reference WHERE journal = p_journal;
    PERFORM cloud_integrite_charger_noeuds(p_journal, p_cle);
    -- Script 070 : début de chaîne purgé (conservation) : départ à l'ancre
    a := cloud_journal_ancre_de(p_journal, p_cle);
    IF a.rang IS NOT NULL THEN
        v_rang := a.rang; v_prec := a.hash; v_algo := CASE length(a.hash) WHEN 32 THEN 'sha256' WHEN 64 THEN 'sha512' END;
    ELSE
        SELECT * INTO l FROM cloud_noeud WHERE rang = 1 ORDER BY epoque LIMIT 1;
        IF FOUND THEN
            v_algo := CASE length(l.hash) WHEN 32 THEN 'sha256' WHEN 64 THEN 'sha512' END;
            IF v_algo IS NULL THEN
                PERFORM cloud_integrite_noter(p_journal, p_cle, 1, l.id, 'algorithme_inconnu', format('empreinte de %s octets : algorithme inconnu', coalesce(length(l.hash), 0)));
                v_statut := 'rupture'; v_rupture := 1;
            ELSE
                v_prec := decode(repeat('00', length(l.hash)), 'hex');
            END IF;
        END IF;
    END IF;
    WHILE v_statut = 'ok' LOOP
        SELECT count(*) INTO v_cands FROM cloud_noeud WHERE rang = v_rang + 1 AND hash_precedent = v_prec;
        IF v_cands = 0 THEN
            SELECT * INTO l FROM cloud_noeud x WHERE x.rang = v_rang + 1
                AND NOT cloud_integrite_ancienne_branche(p_journal, p_cle, x.rang, x.epoque, v_ep) ORDER BY x.epoque DESC LIMIT 1;
            IF FOUND THEN
                PERFORM cloud_integrite_noter(p_journal, p_cle, l.rang, l.id, 'chainage_rompu', 'empreinte précédente différente de celle de la ligne d''avant',
                    encode(v_prec, 'hex'), coalesce(encode(l.hash_precedent, 'hex'), 'vide'));
                v_statut := 'rupture'; v_rupture := l.rang;
            ELSE
                SELECT * INTO l FROM cloud_noeud x WHERE x.rang > v_rang + 1
                    AND NOT cloud_integrite_ancienne_branche(p_journal, p_cle, x.rang, x.epoque, v_ep) ORDER BY x.rang, x.recu_le LIMIT 1;
                IF FOUND THEN
                    IF l.recu_le < now() - p_delai THEN
                        PERFORM cloud_integrite_noter(p_journal, p_cle, v_rang + 1, NULL, 'ligne_manquante',
                            format('rang %s jamais reçu (rang %s reçu le %s)', v_rang + 1, l.rang, to_char(l.recu_le AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI "UTC"')));
                        v_statut := 'rupture'; v_rupture := v_rang + 1;
                    ELSE
                        v_statut := 'attente';
                    END IF;
                END IF;
            END IF;
            EXIT;
        END IF;
        IF v_cands > 1 THEN
            v_res := cloud_integrite_constater_bifurcation(p_journal, p_cle, v_rang, v_prec, v_algo);
            IF v_res ->> 'etat' = 'attente' THEN v_statut := 'attente'; EXIT; END IF;
            IF v_res ->> 'etat' = 'refusee' THEN
                SELECT * INTO l FROM cloud_noeud WHERE rang = v_rang + 1 AND hash_precedent = v_prec ORDER BY epoque DESC LIMIT 1;
                PERFORM cloud_integrite_noter(p_journal, p_cle, v_rang + 1, l.id || '@' || l.epoque, 'chainage_rompu',
                    left('deux suites au rang ' || (v_rang + 1) || ', non reconnues comme une restauration : ' || (v_res ->> 'detail'), 500));
                v_statut := 'rupture'; v_rupture := v_rang + 1;
                EXIT;
            END IF;
            -- Restauration reconnue : la vérification continue sur la suite vivante (version d'époque la plus récente)
            SELECT * INTO n FROM cloud_noeud WHERE rang = v_rang + 1 AND hash_precedent = v_prec ORDER BY epoque DESC, (source = 'divergente') DESC LIMIT 1;
        ELSE
            SELECT * INTO n FROM cloud_noeud WHERE rang = v_rang + 1 AND hash_precedent = v_prec;
        END IF;
        IF ref.mode = 'complet' THEN
            v_calc := cloud_integrite_empreinte(n.canonique, v_prec, v_algo);
            IF v_calc IS DISTINCT FROM n.hash THEN
                IF n.marque THEN
                    v_nv := v_nv + 1;
                ELSE
                    PERFORM cloud_integrite_noter(p_journal, p_cle, n.rang, n.id, 'ligne_modifiee', 'empreinte recalculée différente de l''empreinte reçue',
                        encode(v_calc, 'hex'), coalesce(encode(n.hash, 'hex'), 'vide'));
                    v_statut := 'rupture'; v_rupture := n.rang; EXIT;
                END IF;
            END IF;
        END IF;
        v_prec := n.hash; v_rang := n.rang; v_ep := n.epoque;
    END LOOP;
    INSERT INTO cloud_integrite_etat AS x (officine_id, journal, cle_chaine, algorithme, dernier_rang, dernier_hash, statut, rang_rupture,
                                          non_verifiables, verifie_le, verification_complete_le, epoque_branche)
    VALUES (v_off, p_journal, p_cle, v_algo, v_rang, v_prec, v_statut, v_rupture, v_nv, now(), now(), v_ep)
    ON CONFLICT (officine_id, journal, cle_chaine) DO UPDATE SET algorithme = EXCLUDED.algorithme, dernier_rang = EXCLUDED.dernier_rang,
        dernier_hash = EXCLUDED.dernier_hash, statut = EXCLUDED.statut, rang_rupture = EXCLUDED.rang_rupture,
        non_verifiables = EXCLUDED.non_verifiables, verifie_le = EXCLUDED.verifie_le,
        verification_complete_le = EXCLUDED.verification_complete_le, epoque_branche = EXCLUDED.epoque_branche;
    RETURN v_statut;
END $$;

-- Ancrages des sceaux (script 023) : ligne scellée purgée comparée à l'ancre (dernière ligne purgée) ; plus ancienne : statut déjà
-- établi gardé, « non_verifiable » si le sceau n'avait jamais été vérifié
CREATE OR REPLACE FUNCTION cloud_integrite_verifier_sceaux(p_complete boolean, p_delai interval) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    v_off    uuid := cloud_officine_courante();
    s        record;
    v_statut text;
    v_vivant record;
    a        cloud_journal_ancre;
BEGIN
    FOR s IN SELECT x.id, x.journal, x.cle_chaine, x.dernier_rang, x.dernier_id, x.dernier_hash, x.sync_recu_le FROM sceau_integrite x
             WHERE x.officine_id = v_off
               AND (p_complete OR NOT EXISTS (SELECT 1 FROM cloud_integrite_sceau c WHERE c.officine_id = v_off AND c.sceau_id = x.id AND c.statut <> 'attente'))
             ORDER BY x.id LOOP
        a := cloud_journal_ancre_de(s.journal, s.cle_chaine);
        IF NOT EXISTS (SELECT 1 FROM cloud_chaine_reference WHERE journal = s.journal) THEN
            v_statut := 'non_verifiable';
        ELSIF s.dernier_rang = 0 THEN
            v_statut := 'ok';   -- journal vide au moment du sceau
        ELSIF a.rang IS NOT NULL AND s.dernier_rang <= a.rang THEN
            -- Script 070 : ligne scellée purgée (conservation)
            IF s.dernier_rang = a.rang THEN
                IF a.hash IS DISTINCT FROM s.dernier_hash OR (s.dernier_id IS NOT NULL AND a.ligne_id IS DISTINCT FROM s.dernier_id) THEN
                    PERFORM cloud_integrite_noter(s.journal, s.cle_chaine, s.dernier_rang, 'sceau ' || s.id, 'sceau_incoherent',
                        format('sceau n° %s : la dernière ligne purgée (ancre de conservation) ne correspond pas au sceau', s.id),
                        encode(s.dernier_hash, 'hex'), encode(a.hash, 'hex'));
                    v_statut := 'incoherent';
                ELSE
                    v_statut := 'ok';
                END IF;
            ELSE
                v_statut := coalesce((SELECT c.statut FROM cloud_integrite_sceau c WHERE c.officine_id = v_off AND c.sceau_id = s.id AND c.statut <> 'attente'),
                                     'non_verifiable');
            END IF;
        ELSIF cloud_integrite_ligne_existe(s.journal, s.cle_chaine, s.dernier_rang, s.dernier_id, s.dernier_hash) THEN
            v_statut := 'ok';   -- ligne scellée reçue telle quelle (suite vivante ou suite remplacée après restauration)
        ELSE
            SELECT * INTO v_vivant FROM cloud_integrite_ligne_vivante(s.journal, s.cle_chaine, s.dernier_rang);
            IF v_vivant.hash IS NULL THEN
                IF s.sync_recu_le < now() - p_delai THEN
                    PERFORM cloud_integrite_noter(s.journal, s.cle_chaine, s.dernier_rang, 'sceau ' || s.id, 'sceau_sans_ligne',
                        format('sceau n° %s : ligne scellée (rang %s) jamais reçue', s.id, s.dernier_rang));
                    v_statut := 'incoherent';
                ELSE
                    v_statut := 'attente';
                END IF;
            ELSE
                PERFORM cloud_integrite_noter(s.journal, s.cle_chaine, s.dernier_rang, 'sceau ' || s.id, 'sceau_incoherent',
                    format('sceau n° %s : la ligne scellée reçue ne correspond pas au sceau', s.id),
                    encode(s.dernier_hash, 'hex'), encode(v_vivant.hash, 'hex'));
                v_statut := 'incoherent';
            END IF;
        END IF;
        INSERT INTO cloud_integrite_sceau (officine_id, sceau_id, statut) VALUES (v_off, s.id, v_statut)
        ON CONFLICT (officine_id, sceau_id) DO UPDATE SET statut = EXCLUDED.statut, verifie_le = now();
        v_vivant := NULL;
    END LOOP;
END $$;

-- Vérification croisée (script 023) : fin de chaîne de l'officine dans le début purgé : comparée à l'ancre si c'est la dernière ligne
-- purgée, sinon passée (la ligne n'existe plus au central)
CREATE OR REPLACE FUNCTION cloud_integrite_verifier_croisee(p_complete boolean, p_delai interval) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    v_off   uuid := cloud_officine_courante();
    o       cloud_integrite_officine;
    v       record;
    ref     cloud_chaine_reference;
    w       record;
    x       record;
    v_point bigint;
    a       cloud_journal_ancre;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = to_regclass('public.verification_integrite') AND attname = 'dernier_hash' AND NOT attisdropped) THEN
        RETURN;   -- tables miroir pas encore régénérées après le script officine 144
    END IF;
    SELECT * INTO o FROM cloud_integrite_officine WHERE officine_id = v_off FOR UPDATE;
    v_point := CASE WHEN p_complete THEN 0 ELSE coalesce(o.derniere_verification_id, 0) END;
    FOR v IN EXECUTE
        'SELECT x.id, x.journal, x.cle_chaine, x.statut, x.verifie_le, x.dernier_rang, x.dernier_hash, x.sync_recu_le FROM public.verification_integrite x
         WHERE x.officine_id = $1 AND x.id > $2 ORDER BY x.id'
        USING v_off, v_point
    LOOP
        SELECT * INTO ref FROM cloud_chaine_reference WHERE journal = v.journal;
        IF NOT FOUND OR v.cle_chaine IS NULL OR v.statut IS DISTINCT FROM 'ok' OR v.dernier_rang IS NULL THEN v_point := v.id; CONTINUE; END IF;
        -- Script 070 : fin de chaîne dans le début purgé (conservation)
        a := cloud_journal_ancre_de(v.journal, v.cle_chaine);
        IF a.rang IS NOT NULL AND v.dernier_rang <= a.rang THEN
            IF v.dernier_rang = a.rang AND a.hash IS DISTINCT FROM v.dernier_hash THEN
                PERFORM cloud_integrite_noter(v.journal, v.cle_chaine, v.dernier_rang, NULL, 'reecriture_apres_envoi',
                    format('empreinte du rang %s dans l''officine (vérification du %s) différente de celle de la dernière ligne purgée (ancre de conservation)',
                           v.dernier_rang, to_char(v.verifie_le AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI "UTC"')),
                    encode(a.hash, 'hex'), encode(v.dernier_hash, 'hex'));
            END IF;
        ELSIF v.dernier_rang > 0 AND NOT cloud_integrite_ligne_existe(v.journal, v.cle_chaine, v.dernier_rang, NULL, v.dernier_hash) THEN
            SELECT * INTO w FROM cloud_integrite_ligne_vivante(v.journal, v.cle_chaine, v.dernier_rang);
            IF w.hash IS NULL THEN
                IF v.sync_recu_le < now() - p_delai THEN
                    PERFORM cloud_integrite_noter(v.journal, v.cle_chaine, v.dernier_rang, NULL, 'ligne_manquante',
                        format('rang %s vérifié par l''officine le %s, jamais reçu', v.dernier_rang, to_char(v.verifie_le AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI "UTC"')));
                ELSE
                    EXIT;
                END IF;
            ELSE
                PERFORM cloud_integrite_noter(v.journal, v.cle_chaine, v.dernier_rang, NULL, 'reecriture_apres_envoi',
                    format('empreinte du rang %s dans l''officine (vérification du %s) différente de celle reçue', v.dernier_rang,
                           to_char(v.verifie_le AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI "UTC"')),
                    encode(w.hash, 'hex'), encode(v.dernier_hash, 'hex'));
            END IF;
        END IF;
        -- Ligne de la suite VIVANTE au-delà de la fin de chaîne de l'officine, enregistrée avant sa vérification : lignes perdues
        -- (une ligne de la suite remplacée après restauration, absente du dernier chargement, n'est pas prise ici)
        SELECT * INTO x FROM cloud_integrite_ligne_vivante(v.journal, v.cle_chaine, v.dernier_rang + 1);
        IF x.id IS NOT NULL AND x.date_ligne < v.verifie_le - interval '1 minute'
           AND NOT EXISTS (SELECT 1 FROM cloud_integrite_bifurcation b WHERE b.officine_id = v_off AND b.journal = v.journal
                           AND b.cle_chaine = v.cle_chaine AND v.dernier_rang + 1 BETWEEN b.rang_commun + 1 AND coalesce(b.fin_ancienne_rang, b.rang_commun)) THEN
            PERFORM cloud_integrite_noter(v.journal, v.cle_chaine, v.dernier_rang + 1, NULL, 'chaine_officine_plus_courte',
                format('l''officine s''arrête au rang %s le %s alors que le rang %s, enregistré avant, a été reçu', v.dernier_rang,
                       to_char(v.verifie_le AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI "UTC"'), v.dernier_rang + 1));
        END IF;
        w := NULL; x := NULL;
        v_point := v.id;
    END LOOP;
    INSERT INTO cloud_integrite_officine AS z (officine_id, derniere_verification_id) VALUES (v_off, v_point)
    ON CONFLICT (officine_id) DO UPDATE SET derniere_verification_id = EXCLUDED.derniere_verification_id;
END $$;

-- Continuité des tickets (script 012) : une vente dont la ligne du journal fiscal a pu être purgée (vente datée au plus tard à la date de
-- la dernière ligne purgée) n'est plus contrôlée « sans ligne » ; même chose pour une annulation
-- Garde de rejeu (2026-11-30) : définition remplacée par le script 071 ; rejouer ce script après 071 ne la ramène pas en arrière
-- (marqueur : table cloud_miroir_ancre, posée par 071).
DO $rejeu071$ BEGIN
    IF to_regclass('public.cloud_miroir_ancre') IS NOT NULL THEN
        RAISE NOTICE 'cloud_integrite_verifier_tickets : définition plus récente (script 071) gardée';
    ELSE
        EXECUTE $def071$
CREATE OR REPLACE FUNCTION cloud_integrite_verifier_tickets(p_complete boolean, p_delai interval) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    v_off    uuid := cloud_officine_courante();
    o        cloud_integrite_officine;
    c        record;
    v_debut  bigint;
    v_point  bigint;
    m        record;
    v_depuis timestamptz;
    v_limite timestamptz := now() - p_delai;
    v_purge  timestamptz;
BEGIN
    IF to_regclass('public.compteur_ticket') IS NULL THEN RETURN; END IF;
    EXECUTE 'SELECT prefixe, dernier_numero, premier_numero_continu, mis_en_service_le FROM public.compteur_ticket WHERE officine_id = $1 AND id = 1'
        INTO c USING v_off;
    IF c IS NULL OR c.prefixe IS NULL THEN RETURN; END IF;   -- compteur pas encore reçu
    SELECT * INTO o FROM cloud_integrite_officine WHERE officine_id = v_off FOR UPDATE;
    -- Script 070 : date de la dernière ligne purgée du journal fiscal (toutes chaînes), conservation
    SELECT max(x.date_ligne) INTO v_purge FROM cloud_journal_ancre x WHERE x.officine_id = v_off AND x.journal = 'journal_vente';
    v_debut := CASE WHEN p_complete THEN c.premier_numero_continu ELSE greatest(c.premier_numero_continu, coalesce(o.tickets_jusqu_a, 0) + 1) END;
    v_point := c.dernier_numero;
    -- Numéros manquants : anomalie si un numéro plus grand est arrivé il y a plus que le délai ; sinon on attend (le point de reprise s'arrête là)
    FOR m IN
        WITH v AS (SELECT substring(x.numero FROM '^' || c.prefixe || '([0-9]+)$')::bigint AS n, x.sync_recu_le FROM vente x WHERE x.officine_id = v_off)
        SELECT s.n, (SELECT min(v.sync_recu_le) FROM v WHERE v.n > s.n) AS suivant_recu_le
        FROM generate_series(v_debut, c.dernier_numero) AS s(n)
        WHERE NOT EXISTS (SELECT 1 FROM v WHERE v.n = s.n) ORDER BY s.n
    LOOP
        IF m.suivant_recu_le IS NOT NULL AND m.suivant_recu_le < v_limite THEN
            PERFORM cloud_integrite_noter('journal_vente', 'numerotation', NULL, c.prefixe || lpad(m.n::text, greatest(6, char_length(m.n::text)), '0'),
                'ticket_manquant', format('ticket %s%s jamais reçu', c.prefixe, lpad(m.n::text, greatest(6, char_length(m.n::text)), '0')));
        ELSE
            v_point := m.n - 1;
            EXIT;
        END IF;
    END LOOP;
    -- Ventes reçues depuis le dernier contrôle (toutes si complet), plus anciennes que le délai
    v_depuis := CASE WHEN p_complete THEN '-infinity'::timestamptz ELSE coalesce(o.ventes_controlees_jusqu_au, '-infinity'::timestamptz) END;
    FOR m IN
        SELECT x.id, x.numero, x.statut, x.date_vente, substring(x.numero FROM '^' || c.prefixe || '([0-9]+)$')::bigint AS n FROM vente x
        WHERE x.officine_id = v_off AND x.sync_recu_le > v_depuis AND x.sync_recu_le <= v_limite
    LOOP
        IF m.n IS NULL THEN CONTINUE; END IF;
        IF m.n > c.dernier_numero THEN
            PERFORM cloud_integrite_noter('journal_vente', 'numerotation', NULL, m.numero, 'ticket_hors_compteur',
                format('ticket %s au-delà du compteur (%s)', m.numero, c.dernier_numero));
        END IF;
        IF m.n >= c.premier_numero_continu AND m.statut IN ('validee', 'annulee')
           AND (v_purge IS NULL OR m.date_vente IS NULL OR m.date_vente > v_purge)
           AND NOT EXISTS (SELECT 1 FROM journal_vente j WHERE j.officine_id = v_off AND j.vente_id = m.id AND j.evenement = 'vente') THEN
            PERFORM cloud_integrite_noter('journal_vente', 'numerotation', NULL, m.numero, 'vente_sans_ligne',
                format('vente %s sans ligne « vente » au journal fiscal', m.numero));
        END IF;
        IF m.statut = 'annulee'
           AND EXISTS (SELECT 1 FROM annulation_vente a WHERE a.officine_id = v_off AND a.vente_id = m.id AND a.cree_le >= c.mis_en_service_le
                       AND (v_purge IS NULL OR a.cree_le > v_purge))
           AND NOT EXISTS (SELECT 1 FROM journal_vente j WHERE j.officine_id = v_off AND j.vente_id = m.id AND j.evenement = 'annulation') THEN
            PERFORM cloud_integrite_noter('journal_vente', 'numerotation', NULL, m.numero, 'annulation_sans_ligne',
                format('vente %s annulée sans ligne « annulation » au journal fiscal', m.numero));
        END IF;
    END LOOP;
    INSERT INTO cloud_integrite_officine AS x (officine_id, tickets_jusqu_a, ventes_controlees_jusqu_au) VALUES (v_off, greatest(v_point, 0), v_limite)
    ON CONFLICT (officine_id) DO UPDATE SET tickets_jusqu_a = EXCLUDED.tickets_jusqu_a, ventes_controlees_jusqu_au = EXCLUDED.ventes_controlees_jusqu_au;
END $$;
$def071$;
    END IF;
END $rejeu071$;

-- ---- 10. Effacement d'une officine partie (remplace la liste du script 027) : ancres et comptes des renvois compris ----
-- Garde de rejeu (2026-11-30) : définition remplacée par le script 071 ; rejouer ce script après 071 ne la ramène pas en arrière
-- (marqueur : table cloud_miroir_ancre, posée par 071).
DO $rejeu071$ BEGIN
    IF to_regclass('public.cloud_miroir_ancre') IS NOT NULL THEN
        RAISE NOTICE 'cloud_effacement_tables_techniques : définition plus récente (script 071) gardée';
    ELSE
        EXECUTE $def071$
CREATE OR REPLACE FUNCTION cloud_effacement_tables_techniques() RETURNS text[]
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT ARRAY['cloud_anomalie_integrite', 'cloud_integrite_sceau', 'cloud_integrite_etat', 'cloud_integrite_officine',
                 'ordre_central', 'descendant', 'officine_descendant', 'chargement', 'officine_volume_jour',
                 'cloud_journal_ancre', 'cloud_journal_renvoi_ignore', 'officine_epoque']
$$;
$def071$;
    END IF;
END $rejeu071$;

-- ---- 11. Droits : rien pour PUBLIC ; l'API reçoit les deux purges automatiques seulement ----
REVOKE ALL ON FUNCTION cloud_journal_conservation_limite(timestamptz), cloud_journal_purge_periode(timestamptz), cloud_journal_colonne_date(text),
    cloud_journal_ancre_garde(), cloud_journal_ancre_de(text, text), cloud_journal_purge_permise(text, jsonb), cloud_journal_renvoi_filtre(),
    cloud_journal_renvoi_compter(), cloud_journal_purge_borne(uuid, text, text, bigint), cloud_journal_purge_clore(uuid, text, text, timestamptz),
    cloud_journal_purger_chaine(uuid, text, text, bigint, timestamptz, integer), cloud_journal_purger_audit(uuid, timestamptz, integer),
    cloud_purger_journaux_lot(integer), cloud_purger_journaux_auto(integer), cloud_purger_journaux_simulation(), cloud_regler_purge_journaux(boolean),
    cloud_purger_lots_auto(), cloud_integrite_verifier_chaine_lineaire(text, text, boolean, interval), cloud_integrite_verifier_branches(text, text, interval),
    cloud_integrite_verifier_sceaux(boolean, interval), cloud_integrite_verifier_croisee(boolean, interval), cloud_integrite_verifier_tickets(boolean, interval),
    cloud_effacement_tables_techniques() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_purger_journaux_auto(integer), cloud_purger_lots_auto() TO pharma_cloud_api;

COMMENT ON FUNCTION cloud_purger_journaux_lot(integer) IS 'Conservation des journaux (script 070) : un lot de purge (6 ans civils), verrou purge_journaux_active ; rappeler tant que le statut est « lot ».';
COMMENT ON FUNCTION cloud_purger_journaux_auto(integer) IS 'Conservation des journaux (script 070) : purge automatique, janvier seulement, appelée par le service PurgeConservation de l''API centrale.';
COMMENT ON FUNCTION cloud_purger_lots_auto() IS 'Lots bruts (scripts 004 et 070) : purge automatique quotidienne sous le verrou purge_lots_active, appelée par le service PurgeConservation de l''API centrale.';

-- Rejeu après le script 135 (conservation 10 ans) : les libellés « 6 ans civils » redéfinis ci-dessus redeviennent « 10 ans civils »,
-- comme le 135 les a écrits (même transformation : texte seul, logique inchangée). Marqueur : table cloud_reglage_editeur (135).
DO $rejeu135$
DECLARE f regprocedure; d text;
BEGIN
    IF to_regclass('public.cloud_reglage_editeur') IS NULL THEN RETURN; END IF;
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
             WHERE n.nspname = 'public' AND p.prokind = 'f' AND p.proname LIKE 'cloud\_%' AND p.prosrc LIKE '%6 ans civils%'
               AND p.prosrc NOT LIKE '%résumé gardé 6 ans civils%'
    LOOP
        d := pg_get_functiondef(f);
        IF d LIKE '%6 ans civils%' THEN EXECUTE replace(d, '6 ans civils', '10 ans civils'); END IF;
    END LOOP;
    RAISE NOTICE 'rejeu après le script 135 : libellés « 10 ans civils » gardés';
END $rejeu135$;

COMMIT;
