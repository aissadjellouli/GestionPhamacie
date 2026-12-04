-- =====================================================================
-- 183 -- Référentiels proposés par le serveur central, lot RS3d (besoin du titulaire du 2026-11-29, décisions R1 à R5 « R ok »)
--   Première version : référentiels géographiques (région, wilaya, daïra, commune), dont le central garde la référence (script central 047).
--   * referentiel_colonnes(table) : colonnes de référence d'un référentiel, clé naturelle en premier ; une colonne facultative
--     (latitude, longitude du centre de la commune, script 182) n'est prise que si elle existe dans la base.
--   * referentiel_empreintes() : empreinte de chaque ligne (16 premiers caractères du md5 des colonnes de référence jointes par « | ») et
--     indicateur « utilisée » (ligne désignée par une clé étrangère : pharmacie, commune, daïra, wilaya d'origine…). Données publiques
--     seulement ; envoyées une fois par jour au central, qui calcule les écarts.
--   * referentiel_appliquer(données, appliquer) : ordre « referentiel » du central (format referentiel-v1), confirmé par le titulaire :
--     AJOUTS et CORRECTIONS seulement (R2), colonnes reçues seulement (une colonne absente de l'ordre garde la valeur de l'officine) ;
--     retrait seulement d'une ligne inutilisée, sinon gardée et signalée. Sans « appliquer » : aperçu, rien n'est écrit.
--   Aucune table ; le journal (« referentiels_mis_a_jour ») est écrit par l'API avec l'application.
--   Retour arrière : database/migration/officine/retour/183_referentiels_empreintes_retour.sql.
-- Idempotent et rejouable sur une base plus récente.
-- A exécuter après 182 (ou 181 si 182 n'est pas encore là : les colonnes facultatives sont lues dans la base).
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.commune') IS NULL OR to_regclass('public.region') IS NULL THEN
        RAISE EXCEPTION 'Référentiel des communes absent : passer le script 180 avant 183.';
    END IF;
END $prerequis$;

-- Colonnes de référence (clé naturelle en premier), présentes dans la base
CREATE OR REPLACE FUNCTION referentiel_colonnes(p_table text) RETURNS text[]
LANGUAGE sql STABLE SET search_path = public, pg_temp AS $$
    SELECT array_agg(x.c ORDER BY x.n)
    FROM unnest(CASE p_table
                    WHEN 'region' THEN ARRAY['code', 'nom']
                    WHEN 'wilaya' THEN ARRAY['code', 'nom', 'wilaya_origine', 'region_code']
                    WHEN 'daira' THEN ARRAY['id', 'wilaya_code', 'nom', 'nom_ar']
                    WHEN 'commune' THEN ARRAY['id', 'wilaya_code', 'daira_id', 'nom', 'nom_ar', 'daira_a_confirmer', 'source', 'latitude', 'longitude']
                END) WITH ORDINALITY x(c, n)
    WHERE EXISTS (SELECT 1 FROM information_schema.columns k WHERE k.table_schema = 'public' AND k.table_name = p_table AND k.column_name = x.c)
$$;

-- Clés d'un référentiel désignées par une clé étrangère à une colonne (toute table, la table elle-même comprise)
CREATE OR REPLACE FUNCTION referentiel_utilisees(p_table text) RETURNS text[]
LANGUAGE plpgsql STABLE SET search_path = public, pg_temp AS $$
DECLARE f record; v text[]; res text[] := '{}';
BEGIN
    FOR f IN SELECT c.conrelid::regclass AS enfant, a.attname AS col
             FROM pg_constraint c JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = c.conkey[1]
             WHERE c.contype = 'f' AND c.confrelid = to_regclass('public.' || p_table) AND array_length(c.conkey, 1) = 1 LOOP
        EXECUTE format('SELECT coalesce(array_agg(DISTINCT %I::text), ''{}'') FROM %s WHERE %I IS NOT NULL', f.col, f.enfant, f.col) INTO v;
        res := res || v;
    END LOOP;
    RETURN res;
END $$;

-- Empreintes des référentiels géographiques (format empreintes-v1), dans l'ordre région, wilaya, daïra, commune
CREATE OR REPLACE FUNCTION referentiel_empreintes() RETURNS jsonb
LANGUAGE plpgsql STABLE SET search_path = public, pg_temp AS $$
DECLARE t text; cols text[]; cle text; expr text; lignes jsonb; res jsonb := '[]'::jsonb;
BEGIN
    FOREACH t IN ARRAY ARRAY['region', 'wilaya', 'daira', 'commune'] LOOP
        cols := referentiel_colonnes(t);
        cle := cols[1];
        SELECT string_agg(format('coalesce(%I::text, '''')', c), ', ' ORDER BY n) INTO expr FROM unnest(cols) WITH ORDINALITY x(c, n);
        EXECUTE format('SELECT coalesce(jsonb_agg(jsonb_build_object(''c'', %1$I::text, ''e'', left(md5(concat_ws(''|'', %2$s)), 16), '
                       || '''u'', %1$I::text = ANY ($1)) ORDER BY %1$I), ''[]''::jsonb) FROM %3$I', cle, expr, t)
            INTO lignes USING referentiel_utilisees(t);
        res := res || jsonb_build_array(jsonb_build_object('nom', t, 'colonnes', to_jsonb(cols), 'lignes', lignes));
    END LOOP;
    RETURN jsonb_build_object('format', 'empreintes-v1', 'referentiels', res);
END $$;

-- Ordre « referentiel » (referentiel-v1) : {"format", "version", "source", "tables": {"region": [lignes]…}, "retraits": {"commune": [clés]…}}.
-- Rend, par référentiel : libellés ajoutés, corrigés, retirés, et lignes en trop gardées (utilisées). Format faux : exception.
CREATE OR REPLACE FUNCTION referentiel_appliquer(p_donnees jsonb, p_appliquer boolean)
RETURNS TABLE (referentiel text, ajouts text[], corrections text[], retraits text[], gardees text[])
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE t text; cols text[]; cle text; maj text[]; lignes jsonb; recues text[]; v_set text; v_diff text; k text;
        a text[]; c text[]; r text[]; g text[]; v_nom text;
BEGIN
    IF p_donnees IS NULL OR p_donnees ->> 'format' IS DISTINCT FROM 'referentiel-v1' OR jsonb_typeof(p_donnees -> 'tables') IS DISTINCT FROM 'object' THEN
        RAISE EXCEPTION 'Ordre de référentiel illisible (format referentiel-v1 attendu).' USING ERRCODE = '22023';
    END IF;
    IF p_appliquer THEN PERFORM pg_advisory_xact_lock(hashtextextended('referentiel_appliquer', 0)); END IF;
    CREATE TEMP TABLE IF NOT EXISTS referentiel_resultat (n int, referentiel text, ajouts text[], corrections text[], retraits text[], gardees text[]) ON COMMIT DROP;
    DELETE FROM referentiel_resultat;
    -- Ajouts et corrections, dans l'ordre des clés étrangères
    FOREACH t IN ARRAY ARRAY['region', 'wilaya', 'daira', 'commune'] LOOP
        lignes := p_donnees -> 'tables' -> t;
        a := '{}'; c := '{}';
        IF jsonb_typeof(lignes) = 'array' AND jsonb_array_length(lignes) > 0 THEN
            IF jsonb_array_length(lignes) > 5000 THEN RAISE EXCEPTION 'Ordre de référentiel trop long (%).', t USING ERRCODE = '22023'; END IF;
            cols := referentiel_colonnes(t);
            cle := cols[1];
            -- Colonnes reçues seulement : une colonne absente de l'ordre garde la valeur de l'officine
            SELECT array_agg(DISTINCT x) INTO recues FROM jsonb_array_elements(lignes) e, jsonb_object_keys(e) x;
            IF NOT cle = ANY (recues) THEN RAISE EXCEPTION 'Ordre de référentiel sans clé (%).', t USING ERRCODE = '22023'; END IF;
            SELECT array_agg(x.c ORDER BY x.n) INTO maj FROM unnest(cols) WITH ORDINALITY x(c, n) WHERE x.n > 1 AND x.c = ANY (recues);
            maj := coalesce(maj, '{}');
            EXECUTE format('SELECT coalesce(array_agg(coalesce(r.nom::text, r.%1$I::text) ORDER BY r.%1$I), ''{}'') FROM jsonb_populate_recordset(NULL::%2$I, $1) r '
                           || 'WHERE NOT EXISTS (SELECT 1 FROM %2$I x WHERE x.%1$I = r.%1$I)', cle, t) INTO a USING lignes;
            IF cardinality(maj) > 0 THEN
                -- Ligne par ligne : une colonne absente de la ligne reçue garde la valeur de l'officine
                SELECT string_agg(format('(e ? %1$L AND x.%2$I IS DISTINCT FROM r.%2$I)', m, m), ' OR '),
                       string_agg(format('%1$I = CASE WHEN e ? %2$L THEN r.%1$I ELSE x.%1$I END', m, m), ', ')
                INTO v_diff, v_set FROM unnest(maj) m;
                EXECUTE format('SELECT coalesce(array_agg(coalesce(r.nom::text, x.nom::text, r.%1$I::text) ORDER BY r.%1$I), ''{}'') '
                               || 'FROM jsonb_array_elements($1) e CROSS JOIN LATERAL jsonb_populate_record(NULL::%2$I, e) r '
                               || 'JOIN %2$I x ON x.%1$I = r.%1$I WHERE %3$s', cle, t, v_diff) INTO c USING lignes;
            END IF;
            IF p_appliquer THEN
                EXECUTE format('INSERT INTO %2$I (%1$I%3$s) SELECT r.%1$I%4$s FROM jsonb_populate_recordset(NULL::%2$I, $1) r '
                               || 'WHERE NOT EXISTS (SELECT 1 FROM %2$I x WHERE x.%1$I = r.%1$I) ORDER BY r.%1$I', cle, t,
                               (SELECT coalesce(string_agg(', ' || quote_ident(m), ''), '') FROM unnest(maj) m),
                               (SELECT coalesce(string_agg(', r.' || quote_ident(m), ''), '') FROM unnest(maj) m)) USING lignes;
                IF cardinality(maj) > 0 THEN
                    EXECUTE format('UPDATE %2$I x SET %3$s FROM jsonb_array_elements($1) e CROSS JOIN LATERAL jsonb_populate_record(NULL::%2$I, e) r '
                                   || 'WHERE x.%1$I = r.%1$I AND (%4$s)', cle, t, v_set, v_diff) USING lignes;
                END IF;
            END IF;
        END IF;
        INSERT INTO referentiel_resultat VALUES (array_position(ARRAY['region', 'wilaya', 'daira', 'commune'], t), t, a, c, '{}', '{}');
    END LOOP;
    -- Retraits (R2) : seulement les lignes inutilisées, dans l'ordre inverse des clés étrangères
    FOREACH t IN ARRAY ARRAY['commune', 'daira', 'wilaya', 'region'] LOOP
        r := '{}'; g := '{}';
        IF jsonb_typeof(p_donnees -> 'retraits' -> t) = 'array' THEN
            cle := (referentiel_colonnes(t))[1];
            FOR k IN SELECT jsonb_array_elements_text(p_donnees -> 'retraits' -> t) LOOP
                EXECUTE format('SELECT coalesce(nom::text, %1$I::text) FROM %2$I WHERE %1$I::text = $1', cle, t) INTO v_nom USING k;
                CONTINUE WHEN v_nom IS NULL;
                IF k = ANY (referentiel_utilisees(t)) THEN
                    g := g || v_nom;
                ELSE
                    IF p_appliquer THEN EXECUTE format('DELETE FROM %2$I WHERE %1$I::text = $1', cle, t) USING k; END IF;
                    r := r || v_nom;
                END IF;
            END LOOP;
        END IF;
        UPDATE referentiel_resultat x SET retraits = r, gardees = g WHERE x.referentiel = t;
    END LOOP;
    RETURN QUERY SELECT x.referentiel, x.ajouts, x.corrections, x.retraits, x.gardees FROM referentiel_resultat x ORDER BY x.n;
END $$;

COMMENT ON FUNCTION referentiel_empreintes() IS 'Empreintes des référentiels géographiques envoyées au serveur central (lot RS3d, script 183) : données publiques seulement.';
COMMENT ON FUNCTION referentiel_appliquer(jsonb, boolean) IS 'Ordre « referentiel » du serveur central (script 183) : ajouts et corrections, retrait seulement d''une ligne inutilisée.';
