-- =====================================================================
-- 051 -- Référentiels proposés par le serveur central, lot RS3d (besoin du titulaire du 2026-11-29 ; décisions R1 à R5 « R ok » ;
--   remplace la décision R-D1 du 2026-11-18 « pas d'envoi par le central » pour les référentiels géographiques)
--   Première version : région, wilaya, daïra, commune (référence du central : ref_* du script 047).
--   * referentiel_version : version de la référence (une ligne), publiée par l'éditeur seul (R5) avec sa source :
--     cloud_referentiel_publier(source), réservée au propriétaire (aucun droit accordé).
--   * cloud_poste_referentiels_empreintes(certificat, empreintes) : l'officine envoie une fois par jour l'empreinte de chaque ligne
--     de ses référentiels (script local 183 : 16 premiers caractères du md5 des colonnes de référence) et l'indicateur « utilisée » ;
--     le central calcule les écarts avec SES colonnes de même nom (une colonne inconnue du central : référentiel non comparable) :
--     ajout (absente de l'officine), correction (empreinte différente), en trop (absente de la référence ; retrait proposé seulement
--     si l'officine la déclare inutilisée, sinon seulement signalée : R2). Données publiques seulement.
--   * Écrans du titulaire (droit « ordres », R4) : cloud_ecran_titulaire_referentiels (écarts par référentiel) et
--     cloud_ecran_titulaire_proposer_referentiel (code de confirmation) : ordre(s) « referentiel » (format referentiel-v1, découpés en
--     parties de 50 000 octets au plus), confirmés par le titulaire sur le poste (R3). Refus mémorisé : pas de nouvelle proposition
--     tant que la version de référence ne change pas.
--   * Type d'ordre « referentiel » : ajouté à la contrainte des types (liste ACTUELLE relue, garde de rejeu), origine titulaire
--     seulement, données contrôlées par cloud_referentiel_ordre_controle (contrainte ck_ordre_central_titulaire redéfinie).
--   Tables sans aucun droit direct. pharma_cloud_api : cloud_poste_referentiels_empreintes ; pharma_cloud_ecrans : les deux fonctions
--   des écrans. Prérequis : 047. Idempotent. À passer après 050 (ou 048 : ne dépend ni de 049 ni de 050).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.ref_commune') IS NULL OR to_regprocedure('public.cloud_reseau_exiger_certificat(text)') IS NULL
       OR to_regprocedure('public.cloud_ordre_publier(uuid)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 047 et précédents absents : passer 047 avant 051. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Version de la référence, réception des empreintes, écarts ----
CREATE TABLE IF NOT EXISTS referentiel_version (
    id         smallint PRIMARY KEY CHECK (id = 1),
    version    integer NOT NULL CHECK (version >= 1),
    source     text NOT NULL CHECK (length(btrim(source)) BETWEEN 3 AND 300),
    publiee_le timestamptz NOT NULL DEFAULT now()
);
INSERT INTO referentiel_version (id, version, source)
VALUES (1, 1, 'Script central 047 : loi 26-06 (JO 2026), loi 19-12 (JO 2019), fichier public algeria-cities')
ON CONFLICT (id) DO NOTHING;
COMMENT ON TABLE referentiel_version IS 'Version de la référence des référentiels (script 051), publiée par l''éditeur seul avec sa source.';

CREATE TABLE IF NOT EXISTS referentiel_reception (
    officine_id  uuid NOT NULL REFERENCES officine (id),
    referentiel  text NOT NULL CHECK (referentiel IN ('region', 'wilaya', 'daira', 'commune')),
    recue_le     timestamptz NOT NULL DEFAULT now(),
    colonnes     text[] NOT NULL,
    comparable   boolean NOT NULL,
    version      integer NOT NULL,
    lignes       integer NOT NULL,
    PRIMARY KEY (officine_id, referentiel)
);
COMMENT ON TABLE referentiel_reception IS 'Dernières empreintes reçues de chaque officine, par référentiel (script 051) ; aucune donnée personnelle.';

CREATE TABLE IF NOT EXISTS referentiel_ecart (
    officine_id  uuid NOT NULL REFERENCES officine (id),
    referentiel  text NOT NULL CHECK (referentiel IN ('region', 'wilaya', 'daira', 'commune')),
    cle          text NOT NULL CHECK (length(cle) BETWEEN 1 AND 20),
    nature       text NOT NULL CHECK (nature IN ('ajout', 'correction', 'en_trop')),
    utilisee     boolean NOT NULL DEFAULT false,
    PRIMARY KEY (officine_id, referentiel, cle)
);
COMMENT ON TABLE referentiel_ecart IS 'Écarts entre les référentiels d''une officine et la référence du central (script 051), recalculés à chaque réception.';

DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['referentiel_version', 'referentiel_reception', 'referentiel_ecart'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', r);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', r); END IF;
    END LOOP;
END $droits$;

-- ---- 2. Colonnes de référence permises (clé naturelle en premier ; même liste que le script local 183) ----
-- Garde de rejeu (script 087) : fonction redéfinie par le script 087 (nom_ar de la wilaya) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'ref_wilaya' AND column_name = 'nom_ar') THEN
        RAISE NOTICE 'cloud_referentiel_colonnes_permises : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_referentiel_colonnes_permises(p_referentiel text) RETURNS text[]
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT CASE p_referentiel
               WHEN 'region' THEN ARRAY['code', 'nom']
               WHEN 'wilaya' THEN ARRAY['code', 'nom', 'wilaya_origine', 'region_code']
               WHEN 'daira' THEN ARRAY['id', 'wilaya_code', 'nom', 'nom_ar']
               WHEN 'commune' THEN ARRAY['id', 'wilaya_code', 'daira_id', 'nom', 'nom_ar', 'daira_a_confirmer', 'source', 'latitude', 'longitude']
           END
$$;
$def$;
    END IF;
END $rejeu$;

-- Contrôle d'un ordre « referentiel » (contrainte ck_ordre_central_titulaire) : NULL si correct, sinon le motif
CREATE OR REPLACE FUNCTION cloud_referentiel_ordre_controle(p jsonb) RETURNS text
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT CASE
        WHEN p ->> 'format' IS DISTINCT FROM 'referentiel-v1' OR jsonb_typeof(p -> 'tables') IS DISTINCT FROM 'object' THEN 'format'
        WHEN octet_length(p::text) > 60000 THEN 'taille'
        WHEN EXISTS (SELECT 1 FROM jsonb_object_keys(p -> 'tables') k WHERE k NOT IN ('region', 'wilaya', 'daira', 'commune')) THEN 'table'
        WHEN jsonb_typeof(p -> 'retraits') IS NOT NULL AND (jsonb_typeof(p -> 'retraits') <> 'object'
             OR EXISTS (SELECT 1 FROM jsonb_object_keys(p -> 'retraits') k WHERE k NOT IN ('region', 'wilaya', 'daira', 'commune'))) THEN 'table'
    END
$$;

-- Type « referentiel » ajouté à la liste ACTUELLE des types (lue dans la contrainte : un type ajouté par un autre script est gardé)
DO $type$
DECLARE v_def text; v_types text[];
BEGIN
    SELECT pg_get_constraintdef(oid) INTO v_def FROM pg_constraint WHERE conname = 'ck_ordre_central_type' AND conrelid = 'ordre_central'::regclass;
    IF v_def IS NOT NULL AND v_def NOT LIKE '%''referentiel''%' THEN
        SELECT array_agg(m[1] ORDER BY n) INTO v_types FROM regexp_matches(v_def, '''([a-z_]+)''', 'g') WITH ORDINALITY x(m, n);
        ALTER TABLE ordre_central DROP CONSTRAINT ck_ordre_central_type;
        EXECUTE format('ALTER TABLE ordre_central ADD CONSTRAINT ck_ordre_central_type CHECK (type IN (%s))',
                       (SELECT string_agg(quote_literal(t), ', ') FROM unnest(v_types || ARRAY['referentiel']) t));
    END IF;
    -- Origine titulaire seulement, sans cible, 24 h, données contrôlées (définition du 038 + « referentiel »)
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_ordre_central_titulaire' AND conrelid = 'ordre_central'::regclass
                   AND pg_get_constraintdef(oid) LIKE '%cloud_referentiel_ordre_controle%') THEN
        ALTER TABLE ordre_central DROP CONSTRAINT IF EXISTS ck_ordre_central_titulaire;
        ALTER TABLE ordre_central ADD CONSTRAINT ck_ordre_central_titulaire
            CHECK ((type <> 'reglages' OR (origine = 'titulaire' AND envoi_id IS NOT NULL))
                   AND (type <> 'message' OR origine = 'titulaire')
                   AND (type <> 'referentiel' OR origine = 'titulaire')
                   AND (envoi_id IS NULL OR type = 'reglages')
                   AND (origine <> 'titulaire' OR (cible IS NULL AND expire_le <= cree_le + interval '24 hours'
                        AND ((type IN ('essai', 'sauvegarde', 'verification_integrite') AND donnees = '{}'::jsonb)
                             OR (type = 'reglages' AND cloud_reglages_communs_controle(donnees) IS NULL)
                             OR (type = 'message' AND cloud_message_poste_controle(donnees, cree_le) IS NULL)
                             OR (type = 'referentiel' AND cloud_referentiel_ordre_controle(donnees) IS NULL)))));
    END IF;
END $type$;

-- ---- 3. Réception des empreintes (API des postes) ----
-- Statuts : ok (écarts recalculés), format (empreintes illisibles ou hors bornes), trop_tot (déjà reçues il y a moins d'une heure).
CREATE OR REPLACE FUNCTION cloud_poste_referentiels_empreintes(p_certificat text, p_empreintes jsonb)
RETURNS TABLE (statut text, ecarts integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); r jsonb; t text; cols text[]; permis text[]; expr text;
        v_comparable boolean; v_version integer; n integer := 0; v_lignes jsonb;
BEGIN
    IF p_empreintes ->> 'format' IS DISTINCT FROM 'empreintes-v1' OR jsonb_typeof(p_empreintes -> 'referentiels') IS DISTINCT FROM 'array'
       OR jsonb_array_length(p_empreintes -> 'referentiels') NOT BETWEEN 1 AND 4 THEN
        RETURN QUERY SELECT 'format'::text, 0; RETURN;
    END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('referentiel_reception:' || v_off::text, 0));
    IF EXISTS (SELECT 1 FROM referentiel_reception x WHERE x.officine_id = v_off AND x.recue_le > now() - interval '1 hour') THEN
        RETURN QUERY SELECT 'trop_tot'::text, 0; RETURN;
    END IF;
    -- Contrôle complet avant toute écriture
    FOR r IN SELECT * FROM jsonb_array_elements(p_empreintes -> 'referentiels') LOOP
        t := r ->> 'nom';
        permis := cloud_referentiel_colonnes_permises(t);
        IF permis IS NULL OR jsonb_typeof(r -> 'colonnes') <> 'array' OR jsonb_typeof(r -> 'lignes') <> 'array'
           OR jsonb_array_length(r -> 'lignes') > 5000 OR r -> 'colonnes' ->> 0 IS DISTINCT FROM permis[1]
           OR EXISTS (SELECT 1 FROM jsonb_array_elements_text(r -> 'colonnes') c WHERE NOT c = ANY (permis))
           OR EXISTS (SELECT 1 FROM jsonb_array_elements(r -> 'lignes') l
                      WHERE jsonb_typeof(l -> 'c') <> 'string' OR length(l ->> 'c') NOT BETWEEN 1 AND 20
                         OR coalesce(l ->> 'e', '') !~ '^[0-9a-f]{16}$' OR jsonb_typeof(l -> 'u') IS DISTINCT FROM 'boolean') THEN
            RETURN QUERY SELECT 'format'::text, 0; RETURN;
        END IF;
    END LOOP;
    SELECT x.version INTO v_version FROM referentiel_version x WHERE x.id = 1;
    FOR r IN SELECT * FROM jsonb_array_elements(p_empreintes -> 'referentiels') LOOP
        t := r ->> 'nom';
        SELECT array_agg(c ORDER BY o) INTO cols FROM jsonb_array_elements_text(r -> 'colonnes') WITH ORDINALITY x(c, o);
        -- Comparable seulement si le central a chacune des colonnes de l'officine (même empreinte : mêmes colonnes, même ordre)
        v_comparable := NOT EXISTS (SELECT 1 FROM unnest(cols) c WHERE NOT EXISTS (
            SELECT 1 FROM information_schema.columns k WHERE k.table_schema = 'public' AND k.table_name = 'ref_' || t AND k.column_name = c));
        DELETE FROM referentiel_ecart x WHERE x.officine_id = v_off AND x.referentiel = t;
        v_lignes := r -> 'lignes';
        IF v_comparable THEN
            SELECT string_agg(format('coalesce(%I::text, '''')', c), ', ' ORDER BY o) INTO expr FROM unnest(cols) WITH ORDINALITY x(c, o);
            EXECUTE format($q$
                WITH o AS (SELECT * FROM jsonb_to_recordset($1) AS y(c text, e text, u boolean)),
                     ref AS (SELECT %1$I::text AS c, left(md5(concat_ws('|', %2$s)), 16) AS e FROM %3$I)
                INSERT INTO referentiel_ecart (officine_id, referentiel, cle, nature, utilisee)
                SELECT $2, $3, ref.c, 'ajout', false FROM ref WHERE NOT EXISTS (SELECT 1 FROM o WHERE o.c = ref.c)
                UNION ALL
                SELECT $2, $3, ref.c, 'correction', coalesce(o.u, false) FROM ref JOIN o ON o.c = ref.c WHERE o.e <> ref.e
                UNION ALL
                SELECT $2, $3, o.c, 'en_trop', coalesce(o.u, false) FROM o WHERE NOT EXISTS (SELECT 1 FROM ref WHERE ref.c = o.c)
                ON CONFLICT DO NOTHING
                $q$, cols[1], expr, 'ref_' || t) USING v_lignes, v_off, t;
        END IF;
        INSERT INTO referentiel_reception (officine_id, referentiel, recue_le, colonnes, comparable, version, lignes)
        VALUES (v_off, t, now(), cols, v_comparable, v_version, jsonb_array_length(v_lignes))
        ON CONFLICT (officine_id, referentiel) DO UPDATE SET recue_le = EXCLUDED.recue_le, colonnes = EXCLUDED.colonnes,
            comparable = EXCLUDED.comparable, version = EXCLUDED.version, lignes = EXCLUDED.lignes;
    END LOOP;
    SELECT count(*) INTO n FROM referentiel_ecart x WHERE x.officine_id = v_off;
    PERFORM cloud_journaliser(v_off, p_certificat, 'referentiels_empreintes', format('empreintes des référentiels reçues : %s écart(s)', n));
    RETURN QUERY SELECT 'ok'::text, n;
END $$;

-- ---- 4. Écrans du titulaire ----
-- Écarts par référentiel (une ligne par référentiel, reçu ou non) ; aucune ligne si l'ouverture est refusée (droit « ordres »)
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_referentiels(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (rang integer, referentiel text, recue_le timestamptz, comparable boolean, ajouts integer, corrections integer,
               en_trop integer, retirables integer, version_reference integer, proposition text, proposition_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_version integer; p record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'referentiels_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    SELECT x.version INTO v_version FROM referentiel_version x WHERE x.id = 1;
    -- Dernière proposition faite à cette officine (statut de sa dernière partie)
    SELECT CASE WHEN o.statut IN ('en_attente', 'a_confirmer') AND o.expire_le <= now() THEN 'expire' ELSE o.statut END AS statut, o.cree_le
    INTO p FROM ordre_central o WHERE o.officine_id = p_officine AND o.type = 'referentiel' ORDER BY o.cree_le DESC, o.id DESC LIMIT 1;
    RETURN QUERY
        SELECT l.n::integer, l.t, rc.recue_le, rc.comparable,
               (SELECT count(*)::integer FROM referentiel_ecart e WHERE e.officine_id = p_officine AND e.referentiel = l.t AND e.nature = 'ajout'),
               (SELECT count(*)::integer FROM referentiel_ecart e WHERE e.officine_id = p_officine AND e.referentiel = l.t AND e.nature = 'correction'),
               (SELECT count(*)::integer FROM referentiel_ecart e WHERE e.officine_id = p_officine AND e.referentiel = l.t AND e.nature = 'en_trop'),
               (SELECT count(*)::integer FROM referentiel_ecart e WHERE e.officine_id = p_officine AND e.referentiel = l.t AND e.nature = 'en_trop' AND NOT e.utilisee),
               v_version, p.statut, p.cree_le
        FROM unnest(ARRAY['region', 'wilaya', 'daira', 'commune']) WITH ORDINALITY l(t, n)
        LEFT JOIN referentiel_reception rc ON rc.officine_id = p_officine AND rc.referentiel = l.t
        ORDER BY l.n;
END $$;

-- Proposition de mise à jour. Statuts : ok, refuse (officine non rattachée ou droit « ordres » absent), partie, sans_empreinte (rien
-- reçu de l'officine), aucun_ecart, deja_en_cours (une proposition encore ouverte), refus_memorise (refusée pour cette version de la
-- référence), trop_d_ordres (3 propositions par heure et par compte), puis ceux du code. Contrôles AVANT le code ; refus au journal.
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 058 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_proposer_referentiel') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_proposer_referentiel : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_proposer_referentiel(p_empreinte_jeton text, p_officine uuid, p_empreinte_code text)
RETURNS TABLE (statut text, ordres integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; c compte_distant; r text; vv referentiel_version; t text; cols text[]; v_auteur text; v_id uuid; n integer := 0;
        v_lignes jsonb; v_parts jsonb := '[]'::jsonb; v_courant jsonb := '{}'::jsonb; v_taille integer := 0; v_ligne jsonb; v_retraits jsonb := '{}'::jsonb;
        v_total integer; i integer;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'referentiel_titulaire');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text, 0; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('ordre_officine:' || p_officine::text, 0));
    SELECT * INTO vv FROM referentiel_version x WHERE x.id = 1;
    r := CASE WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NOT NULL) THEN 'partie'
              WHEN (SELECT count(*) FROM journal_acces_distant j WHERE j.compte_id = v.compte_id AND j.evenement = 'referentiel_titulaire'
                    AND j.resultat = 'ok' AND j.le > now() - interval '1 hour') >= 3 THEN 'trop_d_ordres'
              WHEN NOT EXISTS (SELECT 1 FROM referentiel_reception x WHERE x.officine_id = p_officine) THEN 'sans_empreinte'
              WHEN NOT EXISTS (SELECT 1 FROM referentiel_ecart e WHERE e.officine_id = p_officine AND (e.nature <> 'en_trop' OR NOT e.utilisee)) THEN 'aucun_ecart'
              WHEN EXISTS (SELECT 1 FROM ordre_central o WHERE o.officine_id = p_officine AND o.type = 'referentiel'
                           AND o.statut IN ('en_attente', 'a_confirmer') AND o.expire_le > now()) THEN 'deja_en_cours'
              WHEN EXISTS (SELECT 1 FROM ordre_central o WHERE o.officine_id = p_officine AND o.type = 'referentiel' AND o.statut = 'refuse'
                           AND (o.donnees ->> 'version')::integer = vv.version) THEN 'refus_memorise' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'referentiel_titulaire', 'refus', 'proposition:' || r);
        RETURN QUERY SELECT r, 0; RETURN;
    END IF;
    -- Lignes de la référence à ajouter ou corriger, avec les colonnes connues de l'officine ; parties de 50 000 octets au plus
    FOREACH t IN ARRAY ARRAY['region', 'wilaya', 'daira', 'commune'] LOOP
        SELECT x.colonnes INTO cols FROM referentiel_reception x WHERE x.officine_id = p_officine AND x.referentiel = t AND x.comparable;
        CONTINUE WHEN cols IS NULL;
        EXECUTE format('SELECT coalesce(jsonb_agg(to_jsonb(s) ORDER BY s.%1$I), ''[]''::jsonb) FROM (SELECT %2$s FROM %3$I '
                       || 'WHERE %1$I::text IN (SELECT e.cle FROM referentiel_ecart e WHERE e.officine_id = $1 AND e.referentiel = $2 AND e.nature <> ''en_trop'')) s',
                       cols[1], (SELECT string_agg(quote_ident(x.col), ', ') FROM unnest(cols) x(col)), 'ref_' || t)
            INTO v_lignes USING p_officine, t;
        FOR v_ligne IN SELECT * FROM jsonb_array_elements(v_lignes) LOOP
            IF v_taille + octet_length(v_ligne::text) > 50000 AND v_taille > 0 THEN
                v_parts := v_parts || jsonb_build_array(v_courant); v_courant := '{}'::jsonb; v_taille := 0;
            END IF;
            v_courant := jsonb_set(v_courant, ARRAY[t], coalesce(v_courant -> t, '[]'::jsonb) || jsonb_build_array(v_ligne));
            v_taille := v_taille + octet_length(v_ligne::text) + 2;
        END LOOP;
        v_retraits := v_retraits || jsonb_build_object(t, (SELECT coalesce(jsonb_agg(e.cle ORDER BY e.cle), '[]'::jsonb) FROM referentiel_ecart e
            WHERE e.officine_id = p_officine AND e.referentiel = t AND e.nature = 'en_trop' AND NOT e.utilisee));
    END LOOP;
    v_parts := v_parts || jsonb_build_array(v_courant);
    v_total := jsonb_array_length(v_parts);
    SELECT * INTO c FROM compte_distant x WHERE x.id = v.compte_id;
    v_auteur := left('titulaire à distance (' || c.identifiant || ')', 100);
    FOR i IN 0 .. v_total - 1 LOOP
        INSERT INTO ordre_central (officine_id, type, cible, attendu, donnees, auteur, expire_le, origine, compte_id)
        VALUES (p_officine, 'referentiel', NULL, '{}'::jsonb,
                jsonb_build_object('format', 'referentiel-v1', 'version', vv.version, 'source', vv.source, 'partie', i + 1, 'parties', v_total,
                                   'tables', v_parts -> i, 'retraits', CASE WHEN i = v_total - 1 THEN v_retraits ELSE '{}'::jsonb END),
                v_auteur, now() + interval '24 hours', 'titulaire', v.compte_id)
        RETURNING id INTO v_id;
        INSERT INTO ordre_central_journal (officine_id, ordre_id, statut, par) VALUES (p_officine, v_id, 'en_attente', v_auteur);
        PERFORM cloud_ordre_publier(v_id);
        n := n + 1;
    END LOOP;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'referentiel_titulaire', 'ok', 'proposition:v' || vv.version);
    PERFORM cloud_journaliser(p_officine, NULL, 'ordre_cree',
        left(format('référentiels géographiques, version %s : %s ordre(s) « referentiel » par l''écran du titulaire, compte n° %s, échéance 24 h',
                    vv.version, n, left(v.compte_id::text, 8)), 500));
    RETURN QUERY SELECT 'ok'::text, n;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 5. Publication d'une nouvelle version de la référence (éditeur, propriétaire de la base seulement : aucun droit accordé) ----
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 052 (historique des versions) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regclass('public.referentiel_version_historique') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_referentiel_publier') THEN
        RAISE NOTICE 'cloud_referentiel_publier : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_referentiel_publier(p_source text) RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v integer;
BEGIN
    IF p_source IS NULL OR length(btrim(p_source)) NOT BETWEEN 3 AND 300 THEN
        RAISE EXCEPTION 'Source de la référence obligatoire (texte, décret, JO : 3 à 300 caractères).';
    END IF;
    UPDATE referentiel_version SET version = version + 1, source = btrim(p_source), publiee_le = now() WHERE id = 1 RETURNING version INTO v;
    PERFORM cloud_journaliser(NULL, NULL, 'referentiel_publie', left(format('référence des référentiels publiée : version %s (%s)', v, btrim(p_source)), 500));
    RETURN v;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 6. Droits ----
REVOKE ALL ON FUNCTION cloud_referentiel_colonnes_permises(text), cloud_poste_referentiels_empreintes(text, jsonb),
    cloud_ecran_titulaire_referentiels(text, uuid), cloud_ecran_titulaire_proposer_referentiel(text, uuid, text),
    cloud_referentiel_publier(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_referentiels_empreintes(text, jsonb) TO pharma_cloud_api;
GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_referentiels(text, uuid), cloud_ecran_titulaire_proposer_referentiel(text, uuid, text) TO pharma_cloud_ecrans;
