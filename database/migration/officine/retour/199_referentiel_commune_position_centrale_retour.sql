-- =====================================================================
-- Retour arrière du script 199 (ordre « référentiel » : position d'une commune reçue du central)
--   Remet referentiel_appliquer du script 183 et la contrainte ck_commune_position du script 182.
--   REFUSÉ si une commune a déjà une position d'origine « serveur central » (la contrainte du script 182 la refuserait).
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $refus$ BEGIN
    IF EXISTS (SELECT 1 FROM commune WHERE position_source = 'serveur central') THEN
        RAISE EXCEPTION 'Retour du script 199 refusé : des communes ont une position reçue du serveur central';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_commune_position' AND conrelid = 'commune'::regclass
               AND pg_get_constraintdef(oid) LIKE '%serveur central%') THEN
        ALTER TABLE commune DROP CONSTRAINT ck_commune_position;
        ALTER TABLE commune ADD CONSTRAINT ck_commune_position CHECK (
            (latitude IS NULL) = (longitude IS NULL) AND (latitude IS NULL) = (position_source IS NULL)
            AND (latitude IS NULL OR (latitude BETWEEN 18 AND 38 AND longitude BETWEEN -9 AND 12))
            AND (position_source IS NULL OR position_source IN ('GeoNames', 'GeoNames (nom proche)', 'daïra (approché)', 'wilaya (approché)')));
    END IF;
END $refus$;
COMMENT ON COLUMN commune.position_source IS 'Origine de la position : GeoNames, GeoNames (nom proche), daïra (approché), wilaya (approché).';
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

COMMENT ON FUNCTION referentiel_appliquer(jsonb, boolean) IS 'Ordre « referentiel » du serveur central (script 183) : ajouts et corrections, retrait seulement d''une ligne inutilisée.';
