-- =====================================================================
-- 064 -- Pharmacies de garde : import d'une liste officielle, contrôlée par l'éditeur avant publication (lot RSG, décisions Q11 et Q15)
--   * Dépôt d'une liste (CSV ou tableau de la DSP ou du conseil de l'Ordre, lu par l'écran) par l'éditeur ou par un responsable de zone :
--     un LOT « à contrôler », avec ses lignes. Chaque ligne est jugée par la base : pharmacie reconnue (nom et commune, formes normalisées,
--     comme les noms de réseaux), zone, type, période, localisation, zone couverte par le déposant, doublon. RIEN n'est publié au dépôt.
--   * L'ÉDITEUR seul décide : « publier » inscrit au tableau les lignes encore valides (elles sont rejugées à cet instant), « rejeter »
--     écarte le lot avec un motif. Une garde importée est ensuite confirmée par l'officine comme les autres (script 063).
--   * Une ligne refusée n'est jamais devinée ni corrigée : elle reste au lot avec son motif (pharmacie, ambigue, zone, type, periode,
--     passee, localisation, hors_zone, existe, format). Le rapprochement d'un nom officiel avec une officine inscrite se fait donc sur le
--     nom et la commune ; le format réel des listes officielles reste à confirmer (question Q15 du plan).
--   Tables sans aucun droit direct ; fonctions pour les écrans seulement. Prérequis : 063. Idempotent (aucune fonction existante redéfinie).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.garde') IS NULL OR to_regprocedure('public.cloud_garde_verifier(uuid,text,text,timestamptz,timestamptz,uuid,boolean)') IS NULL THEN
        RAISE EXCEPTION 'Script 064 : passer d''abord le script 063. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Tables ----
CREATE TABLE IF NOT EXISTS garde_import_lot (
    id         bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    organisme  text NOT NULL CHECK (length(organisme) BETWEEN 2 AND 200),
    fichier    text,
    depose_par uuid NOT NULL REFERENCES compte_distant (id),
    depose_le  timestamptz NOT NULL DEFAULT now(),
    statut     text NOT NULL DEFAULT 'a_controler' CHECK (statut IN ('a_controler', 'publie', 'rejete')),
    decide_par uuid REFERENCES compte_distant (id),
    decide_le  timestamptz,
    motif      text,
    lignes     integer NOT NULL CHECK (lignes >= 1),
    valides    integer NOT NULL CHECK (valides >= 0),
    publiees   integer
);
COMMENT ON TABLE garde_import_lot IS 'Pharmacies de garde (script 064) : listes officielles déposées, à contrôler puis publiées ou rejetées par l''éditeur.';

CREATE TABLE IF NOT EXISTS garde_import_ligne (
    lot_id      bigint NOT NULL REFERENCES garde_import_lot (id),
    numero      integer NOT NULL CHECK (numero >= 1),
    pharmacie   text,
    commune     text,
    zone_niveau text,
    type        text,
    debut       timestamptz,
    fin         timestamptz,
    officine_id uuid REFERENCES officine (id),
    statut      text NOT NULL,
    PRIMARY KEY (lot_id, numero)
);
COMMENT ON TABLE garde_import_ligne IS 'Pharmacies de garde (script 064) : lignes d''un lot déposé, avec le jugement de la base (ok ou motif du refus).';

DO $fk$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_garde_lot') THEN
        ALTER TABLE garde ADD CONSTRAINT fk_garde_lot FOREIGN KEY (lot_id) REFERENCES garde_import_lot (id);
    END IF;
END $fk$;

DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['garde_import_lot', 'garde_import_ligne'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', r);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', r); END IF;
    END LOOP;
END $droits$;

-- ---- 2. Fonctions internes ----
-- Date et heure « AAAA-MM-JJTHH:MM » (heure d'Algérie) lue sans lever d'erreur : NULL si le texte n'est pas une date valide
CREATE OR REPLACE FUNCTION cloud_garde_horodatage(p_texte text) RETURNS timestamptz
LANGUAGE plpgsql IMMUTABLE SET search_path = public, pg_temp AS $$
BEGIN
    IF p_texte IS NULL OR p_texte !~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}[T ][0-9]{2}:[0-9]{2}$' THEN RETURN NULL; END IF;
    RETURN replace(p_texte, 'T', ' ')::timestamp AT TIME ZONE 'Africa/Algiers';
EXCEPTION WHEN others THEN
    RETURN NULL;
END $$;

-- Officine inscrite correspondant à un nom officiel (et à sa commune si elle est donnée) : nombre de candidates et la candidate unique
CREATE OR REPLACE FUNCTION cloud_garde_trouver_officine(p_pharmacie text, p_commune text) RETURNS TABLE (n integer, officine uuid)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT count(*)::integer, (array_agg(o.id))[1]
    FROM officine o LEFT JOIN reseau_officine r ON r.officine_id = o.id LEFT JOIN ref_commune c ON c.id = r.commune_id AND c.wilaya_code = r.wilaya_code
    WHERE o.resiliee_le IS NULL AND length(cloud_entraide_cle(p_pharmacie)) >= 2
      AND cloud_entraide_cle(coalesce(nullif(btrim(r.nom), ''), o.libelle)) = cloud_entraide_cle(p_pharmacie)
      AND (cloud_entraide_cle(p_commune) = '' OR cloud_entraide_cle(coalesce(c.nom, r.commune, '')) = cloud_entraide_cle(p_commune));
$$;

-- ---- 3. Dépôt (éditeur ou responsable de zone), lecture, décision (éditeur) ----
-- Statuts : ok, organisme (2 à 200 caractères sans balise ni caractère de contrôle), format (liste JSON attendue), vide, trop (2000 lignes au plus)
CREATE OR REPLACE FUNCTION cloud_ecran_garde_import_deposer(p_empreinte_jeton text, p_organisme text, p_fichier text, p_lignes jsonb)
RETURNS TABLE (statut text, lot bigint, lignes integer, valides integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; v_org text := btrim(regexp_replace(coalesce(p_organisme, ''), '\s+', ' ', 'g')); v_lot bigint; v_n int; v_ok int := 0;
        e record; v_off uuid; v_cnt int; v_st text; v_debut timestamptz; v_fin timestamptz; v_zone text; v_type text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_garde_acteur(p_empreinte_jeton);
    r := CASE WHEN length(v_org) NOT BETWEEN 2 AND 200 OR v_org ~ '[<>[:cntrl:]]' THEN 'organisme'
              WHEN p_lignes IS NULL OR jsonb_typeof(p_lignes) <> 'array' THEN 'format'
              WHEN jsonb_array_length(p_lignes) = 0 THEN 'vide'
              WHEN jsonb_array_length(p_lignes) > 2000 THEN 'trop' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde_import', 'refus', 'depot:' || r);
        RETURN QUERY SELECT r, NULL::bigint, NULL::integer, NULL::integer; RETURN;
    END IF;
    v_n := jsonb_array_length(p_lignes);
    INSERT INTO garde_import_lot (organisme, fichier, depose_par, lignes, valides)
    VALUES (v_org, left(regexp_replace(coalesce(p_fichier, ''), '[<>[:cntrl:]]', '', 'g'), 200), v.compte_id, v_n, 0) RETURNING id INTO v_lot;
    FOR e IN SELECT x.ord::int AS numero, x.val AS val FROM jsonb_array_elements(p_lignes) WITH ORDINALITY AS x(val, ord) LOOP
        v_zone := CASE WHEN jsonb_typeof(e.val) = 'object' THEN lower(btrim(e.val ->> 'zone')) END;
        v_type := CASE WHEN jsonb_typeof(e.val) = 'object' THEN lower(btrim(e.val ->> 'type')) END;
        v_debut := CASE WHEN jsonb_typeof(e.val) = 'object' THEN cloud_garde_horodatage(e.val ->> 'debut') END;
        v_fin := CASE WHEN jsonb_typeof(e.val) = 'object' THEN cloud_garde_horodatage(e.val ->> 'fin') END;
        v_off := NULL; v_cnt := 0;
        IF jsonb_typeof(e.val) = 'object' THEN
            SELECT t.n, t.officine INTO v_cnt, v_off FROM cloud_garde_trouver_officine(left(e.val ->> 'pharmacie', 200), left(e.val ->> 'commune', 200)) t;
        END IF;
        v_st := CASE WHEN jsonb_typeof(e.val) <> 'object' THEN 'format'
                     WHEN v_cnt = 0 THEN 'pharmacie'
                     WHEN v_cnt > 1 THEN 'ambigue'
                     ELSE coalesce(cloud_garde_verifier(v_off, v_zone, v_type, v_debut, v_fin, v.compte_id, v.editeur), 'ok') END;
        IF v_st = 'ok' THEN v_ok := v_ok + 1; END IF;
        INSERT INTO garde_import_ligne (lot_id, numero, pharmacie, commune, zone_niveau, type, debut, fin, officine_id, statut)
        VALUES (v_lot, e.numero, CASE WHEN jsonb_typeof(e.val) = 'object' THEN left(regexp_replace(coalesce(e.val ->> 'pharmacie', ''), '[<>[:cntrl:]]', '', 'g'), 200) END,
                CASE WHEN jsonb_typeof(e.val) = 'object' THEN left(regexp_replace(coalesce(e.val ->> 'commune', ''), '[<>[:cntrl:]]', '', 'g'), 200) END,
                left(v_zone, 20), left(v_type, 20), v_debut, v_fin, CASE WHEN v_cnt = 1 THEN v_off END, v_st);
    END LOOP;
    UPDATE garde_import_lot l SET valides = v_ok WHERE l.id = v_lot;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde_import', 'ok', 'depot');
    PERFORM cloud_journaliser(NULL, NULL, 'garde_import_depose', left(format('liste de gardes déposée (%s lignes, %s valides) : à contrôler par l''éditeur', v_n, v_ok), 500));
    RETURN QUERY SELECT 'ok'::text, v_lot, v_n, v_ok;
END $$;

-- Lots : l'éditeur voit tous les lots, un responsable seulement les siens
CREATE OR REPLACE FUNCTION cloud_ecran_garde_import_lots(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, organisme text, fichier text, depose_le timestamptz, par text, statut text, lignes integer, valides integer,
               publiees integer, decide_le timestamptz, motif text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 10), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_garde_acteur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), l.id, l.organisme, l.fichier, l.depose_le, c.nom, l.statut, l.lignes, l.valides, l.publiees, l.decide_le, l.motif
        FROM garde_import_lot l JOIN compte_distant c ON c.id = l.depose_par
        WHERE v.editeur OR l.depose_par = v.compte_id
        ORDER BY l.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Lignes d'un lot (refusées d'abord) ; rien si le lot n'est pas visible par l'acteur
CREATE OR REPLACE FUNCTION cloud_ecran_garde_import_lignes(p_empreinte_jeton text, p_lot bigint, p_page int, p_taille int)
RETURNS TABLE (total bigint, numero integer, pharmacie text, commune text, zone_niveau text, type text, debut timestamptz, fin timestamptz, statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 10), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_garde_acteur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), g.numero, g.pharmacie, g.commune, g.zone_niveau, g.type, g.debut, g.fin, g.statut
        FROM garde_import_ligne g JOIN garde_import_lot l ON l.id = g.lot_id
        WHERE g.lot_id = p_lot AND (v.editeur OR l.depose_par = v.compte_id)
        ORDER BY (g.statut = 'ok'), g.numero OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Publication (éditeur) : les lignes encore valides sont inscrites au tableau. Statuts : ok (publiees, ignorees), inconnu, decide, vide (aucune ligne
-- valide), puis ceux du code
CREATE OR REPLACE FUNCTION cloud_ecran_garde_import_publier(p_empreinte_jeton text, p_lot bigint, p_empreinte_code text)
RETURNS TABLE (statut text, publiees integer, ignorees integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; l garde_import_lot; g record; v_ok int := 0; v_total int; v_st text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('garde', 0));
    SELECT * INTO l FROM garde_import_lot x WHERE x.id = p_lot FOR UPDATE;
    r := CASE WHEN l.id IS NULL THEN 'inconnu' WHEN l.statut <> 'a_controler' THEN 'decide'
              WHEN NOT EXISTS (SELECT 1 FROM garde_import_ligne y WHERE y.lot_id = l.id AND y.statut = 'ok') THEN 'vide' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde_import', 'refus', 'publication:' || r);
        RETURN QUERY SELECT r, NULL::integer, NULL::integer; RETURN;
    END IF;
    SELECT count(*) INTO v_total FROM garde_import_ligne y WHERE y.lot_id = l.id;
    FOR g IN SELECT * FROM garde_import_ligne y WHERE y.lot_id = l.id AND y.statut = 'ok' ORDER BY y.numero LOOP
        -- Rejugée à cet instant : une garde passée ou déjà inscrite entre-temps n'est pas publiée
        v_st := cloud_garde_verifier(g.officine_id, g.zone_niveau, g.type, g.debut, g.fin, l.depose_par, true);
        IF v_st IS NULL THEN
            INSERT INTO garde (officine_id, zone_niveau, zone_code, type, debut, fin, source, lot_id, saisie_par)
            VALUES (g.officine_id, g.zone_niveau, cloud_garde_zone_officine(g.officine_id, g.zone_niveau), g.type, g.debut, g.fin, 'import', l.id, l.depose_par);
            v_ok := v_ok + 1;
        ELSE
            UPDATE garde_import_ligne y SET statut = v_st WHERE y.lot_id = g.lot_id AND y.numero = g.numero;
        END IF;
    END LOOP;
    UPDATE garde_import_lot x SET statut = 'publie', decide_par = v.compte_id, decide_le = now(), publiees = v_ok WHERE x.id = l.id;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde_import', 'ok', 'publication');
    PERFORM cloud_journaliser(NULL, NULL, 'garde_import_publie', left(format('liste de gardes publiée par l''éditeur : %s gardes sur %s lignes (%s)', v_ok, v_total, l.organisme), 500));
    RETURN QUERY SELECT 'ok'::text, v_ok, v_total - v_ok;
END $$;

-- Rejet (éditeur). Statuts : ok, inconnu, decide, motif (3 à 300 caractères sans balise), puis ceux du code
CREATE OR REPLACE FUNCTION cloud_ecran_garde_import_rejeter(p_empreinte_jeton text, p_lot bigint, p_motif text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; l garde_import_lot; v_motif text := btrim(regexp_replace(coalesce(p_motif, ''), '\s+', ' ', 'g'));
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('garde', 0));
    SELECT * INTO l FROM garde_import_lot x WHERE x.id = p_lot FOR UPDATE;
    r := CASE WHEN l.id IS NULL THEN 'inconnu' WHEN l.statut <> 'a_controler' THEN 'decide'
              WHEN length(v_motif) NOT BETWEEN 3 AND 300 OR v_motif ~ '[<>[:cntrl:]]' THEN 'motif' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde_import', 'refus', 'rejet:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE garde_import_lot x SET statut = 'rejete', decide_par = v.compte_id, decide_le = now(), motif = v_motif, publiees = 0 WHERE x.id = l.id;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde_import', 'ok', 'rejet');
    PERFORM cloud_journaliser(NULL, NULL, 'garde_import_rejete', left(format('liste de gardes rejetée par l''éditeur (%s)', l.organisme), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 4. Droits ----
REVOKE ALL ON FUNCTION cloud_garde_horodatage(text), cloud_garde_trouver_officine(text, text),
    cloud_ecran_garde_import_deposer(text, text, text, jsonb), cloud_ecran_garde_import_lots(text, int, int), cloud_ecran_garde_import_lignes(text, bigint, int, int),
    cloud_ecran_garde_import_publier(text, bigint, text), cloud_ecran_garde_import_rejeter(text, bigint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_garde_import_deposer(text, text, text, jsonb), cloud_ecran_garde_import_lots(text, int, int),
    cloud_ecran_garde_import_lignes(text, bigint, int, int), cloud_ecran_garde_import_publier(text, bigint, text),
    cloud_ecran_garde_import_rejeter(text, bigint, text, text) TO pharma_cloud_ecrans;
