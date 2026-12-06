-- =====================================================================
-- 085 -- Tracodex Qarib, chantier « Mentions légales » : mentions de l'éditeur, de l'hébergeur, contact des droits (loi 18-07) et durée du journal
--   d'accès du proxy, tenues au central et transmises à l'application dans l'instantané signé (demande du titulaire du 2026-12-01).
--   * vitrine_mentions (UNE ligne, id = 1) : 13 textes d'une ligne et un nombre de jours, TOUS facultatifs (NULL = « À COMPLÉTER » dans l'application).
--     Éditeur : raison sociale, forme juridique, adresse, n° RC, NIF, directeur de la publication, téléphone, courriel. Hébergeur : nom, adresse,
--     téléphone. Droits : adresse postale et courriel. Journal du proxy : 1 à 3650 jours. Aucun droit direct (comme vitrine_diffusion).
--     CE SCRIPT NE POSE AUCUNE VALEUR : jamais de donnée fictive dans un script de mise en production ; l'éditeur remplit l'écran « Mentions légales ».
--   * cloud_ecran_vitrine_mentions(jeton) : lecture (éditeur seulement).
--   * cloud_ecran_vitrine_mentions_regler(jeton, valeurs jsonb, empreinte_code) : réglage avec code de confirmation ; les contrôles de forme passent
--     AVANT le code. Statuts : ok, format (valeurs absentes ou clé inconnue), editeur, hebergeur, droits (texte d'une ligne, longueur bornée, sans
--     balise ni caractère de contrôle), courriel (avec « @ »), journal (1 à 3650), inchange (rien n'a changé : aucun code consommé), puis ceux du
--     code (faux, expire, epuise, aucun).
--   * cloud_vitrine_instantane() : l'instantané « vitrine-v1 » reçoit l'objet « mentions » (liste fermée de clés, null si vide). Aucune vitrine
--     n'étant déployée, le format évolue sans « vitrine-v2 » (décision du titulaire). La fonction reprend celle du script 080 telle quelle, plus cet objet.
--   Aucune donnée existante modifiée ; une ligne vide créée. Retour arrière : database/migration/cloud/retour/085_vitrine_mentions_retour.sql (remet la
--   fonction du 080). Prérequis : 080 et 084. Idempotent et rejouable.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.vitrine_reglage') IS NULL OR to_regprocedure('public.cloud_ecran_editeur(text)') IS NULL
       OR to_regprocedure('public.cloud_vitrine_instantane()') IS NULL OR to_regprocedure('public.cloud_vitrine_texte_valide(text,integer,integer)') IS NULL
       OR to_regclass('public.vitrine_diffusion') IS NULL THEN
        RAISE EXCEPTION 'Scripts 080 et 084 exigés avant 085. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Table (une ligne, aucune valeur) ----
CREATE TABLE IF NOT EXISTS vitrine_mentions (
    id                  smallint    PRIMARY KEY CONSTRAINT ck_vitrine_mentions_id CHECK (id = 1),
    ed_raison_sociale   text        CONSTRAINT ck_vitrine_mentions_ed_raison_sociale CHECK (ed_raison_sociale IS NULL OR (cloud_vitrine_texte_valide(ed_raison_sociale, 1, 120))),
    ed_forme_juridique  text        CONSTRAINT ck_vitrine_mentions_ed_forme_juridique CHECK (ed_forme_juridique IS NULL OR (cloud_vitrine_texte_valide(ed_forme_juridique, 1, 60))),
    ed_adresse          text        CONSTRAINT ck_vitrine_mentions_ed_adresse CHECK (ed_adresse IS NULL OR (cloud_vitrine_texte_valide(ed_adresse, 1, 300))),
    ed_rc               text        CONSTRAINT ck_vitrine_mentions_ed_rc CHECK (ed_rc IS NULL OR (cloud_vitrine_texte_valide(ed_rc, 1, 60))),
    ed_nif              text        CONSTRAINT ck_vitrine_mentions_ed_nif CHECK (ed_nif IS NULL OR (cloud_vitrine_texte_valide(ed_nif, 1, 60))),
    ed_directeur        text        CONSTRAINT ck_vitrine_mentions_ed_directeur CHECK (ed_directeur IS NULL OR (cloud_vitrine_texte_valide(ed_directeur, 1, 120))),
    ed_telephone        text        CONSTRAINT ck_vitrine_mentions_ed_telephone CHECK (ed_telephone IS NULL OR (cloud_vitrine_texte_valide(ed_telephone, 1, 60))),
    ed_courriel         text        CONSTRAINT ck_vitrine_mentions_ed_courriel CHECK (ed_courriel IS NULL OR (cloud_vitrine_texte_valide(ed_courriel, 1, 120) AND position('@' in ed_courriel) > 1 AND right(ed_courriel, 1) <> '@')),
    heb_nom             text        CONSTRAINT ck_vitrine_mentions_heb_nom CHECK (heb_nom IS NULL OR (cloud_vitrine_texte_valide(heb_nom, 1, 120))),
    heb_adresse         text        CONSTRAINT ck_vitrine_mentions_heb_adresse CHECK (heb_adresse IS NULL OR (cloud_vitrine_texte_valide(heb_adresse, 1, 300))),
    heb_telephone       text        CONSTRAINT ck_vitrine_mentions_heb_telephone CHECK (heb_telephone IS NULL OR (cloud_vitrine_texte_valide(heb_telephone, 1, 60))),
    droits_adresse      text        CONSTRAINT ck_vitrine_mentions_droits_adresse CHECK (droits_adresse IS NULL OR (cloud_vitrine_texte_valide(droits_adresse, 1, 300))),
    droits_courriel     text        CONSTRAINT ck_vitrine_mentions_droits_courriel CHECK (droits_courriel IS NULL OR (cloud_vitrine_texte_valide(droits_courriel, 1, 120) AND position('@' in droits_courriel) > 1 AND right(droits_courriel, 1) <> '@')),
    journal_proxy_jours integer     CONSTRAINT ck_vitrine_mentions_journal CHECK (journal_proxy_jours IS NULL OR journal_proxy_jours BETWEEN 1 AND 3650),
    modifie_le          timestamptz NOT NULL DEFAULT now(),
    modifie_par         uuid        REFERENCES compte_distant (id)
);
CREATE INDEX IF NOT EXISTS ix_vitrine_mentions_modifie_par ON vitrine_mentions (modifie_par) WHERE modifie_par IS NOT NULL;
COMMENT ON TABLE vitrine_mentions IS 'Tracodex Qarib (script 085) : mentions légales (éditeur, hébergeur, contact des droits, durée du journal du proxy) ; une seule ligne ; tout est facultatif (NULL = À COMPLÉTER) ; aucune valeur posée par le script ; aucun droit direct.';
INSERT INTO vitrine_mentions (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE vitrine_mentions ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON vitrine_mentions FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON vitrine_mentions FROM %I', r); END IF;
    END LOOP;
END $droits$;

-- ---- 2. Écrans de l'éditeur ----
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_mentions(p_empreinte_jeton text)
RETURNS TABLE (ed_raison_sociale text, ed_forme_juridique text, ed_adresse text, ed_rc text, ed_nif text, ed_directeur text, ed_telephone text, ed_courriel text,
               heb_nom text, heb_adresse text, heb_telephone text, droits_adresse text, droits_courriel text, journal_proxy_jours integer,
               modifie_le timestamptz, modifie_par text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT m.ed_raison_sociale, m.ed_forme_juridique, m.ed_adresse, m.ed_rc, m.ed_nif, m.ed_directeur, m.ed_telephone, m.ed_courriel,
                        m.heb_nom, m.heb_adresse, m.heb_telephone, m.droits_adresse, m.droits_courriel, m.journal_proxy_jours, m.modifie_le, c.nom
        FROM vitrine_mentions m LEFT JOIN compte_distant c ON c.id = m.modifie_par WHERE m.id = 1;
END $$;

-- Texte saisi : espaces réduites et de bord retirées ; vide = NULL (non renseigné)
CREATE OR REPLACE FUNCTION cloud_vitrine_mention_normaliser(p text) RETURNS text
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT nullif(btrim(regexp_replace(coalesce(p, ''), '\s+', ' ', 'g')), '')
$$;

-- Valeur facultative valide : NULL (non renseignée) ou texte d'une ligne de 1 à p_max caractères (mêmes règles que le contrôle de la vitrine) ; courriel : « @ » entouré de texte
CREATE OR REPLACE FUNCTION cloud_vitrine_mention_valide(p text, p_max int, p_courriel boolean DEFAULT false) RETURNS boolean
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT p IS NULL OR (cloud_vitrine_texte_valide(p, 1, p_max) AND (NOT p_courriel OR (position('@' in p) > 1 AND right(p, 1) <> '@')))
$$;

-- Valeurs : objet JSON à clés FERMÉES (ed_raison_sociale, ed_forme_juridique, ed_adresse, ed_rc, ed_nif, ed_directeur, ed_telephone, ed_courriel,
-- heb_nom, heb_adresse, heb_telephone, droits_adresse, droits_courriel, journal_jours) ; une clé absente vaut « vide ».
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_mentions_regler(p_empreinte_jeton text, p_valeurs jsonb, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE
    v record; r text; d vitrine_mentions;
    n_rs text; n_fj text; n_ad text; n_rc text; n_nif text; n_dir text; n_tel text; n_mel text;
    h_nom text; h_ad text; h_tel text; q_ad text; q_mel text; j_txt text; j int; v_remplis int;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_mentions', 0));
    SELECT * INTO d FROM vitrine_mentions x WHERE x.id = 1;
    IF p_valeurs IS NOT NULL AND jsonb_typeof(p_valeurs) = 'object' THEN
        n_rs := cloud_vitrine_mention_normaliser(p_valeurs ->> 'ed_raison_sociale');   n_fj := cloud_vitrine_mention_normaliser(p_valeurs ->> 'ed_forme_juridique');
        n_ad := cloud_vitrine_mention_normaliser(p_valeurs ->> 'ed_adresse');          n_rc := cloud_vitrine_mention_normaliser(p_valeurs ->> 'ed_rc');
        n_nif := cloud_vitrine_mention_normaliser(p_valeurs ->> 'ed_nif');             n_dir := cloud_vitrine_mention_normaliser(p_valeurs ->> 'ed_directeur');
        n_tel := cloud_vitrine_mention_normaliser(p_valeurs ->> 'ed_telephone');       n_mel := cloud_vitrine_mention_normaliser(p_valeurs ->> 'ed_courriel');
        h_nom := cloud_vitrine_mention_normaliser(p_valeurs ->> 'heb_nom');            h_ad := cloud_vitrine_mention_normaliser(p_valeurs ->> 'heb_adresse');
        h_tel := cloud_vitrine_mention_normaliser(p_valeurs ->> 'heb_telephone');      q_ad := cloud_vitrine_mention_normaliser(p_valeurs ->> 'droits_adresse');
        q_mel := cloud_vitrine_mention_normaliser(p_valeurs ->> 'droits_courriel');    j_txt := cloud_vitrine_mention_normaliser(p_valeurs ->> 'journal_jours');
        j := CASE WHEN j_txt ~ '^[0-9]{1,4}$' THEN j_txt::int END;
    END IF;
    r := CASE WHEN p_valeurs IS NULL OR jsonb_typeof(p_valeurs) <> 'object'
                   OR (p_valeurs - ARRAY['ed_raison_sociale', 'ed_forme_juridique', 'ed_adresse', 'ed_rc', 'ed_nif', 'ed_directeur', 'ed_telephone', 'ed_courriel',
                                         'heb_nom', 'heb_adresse', 'heb_telephone', 'droits_adresse', 'droits_courriel', 'journal_jours']) <> '{}'::jsonb THEN 'format'
              WHEN NOT (cloud_vitrine_mention_valide(n_rs, 120) AND cloud_vitrine_mention_valide(n_fj, 60) AND cloud_vitrine_mention_valide(n_ad, 300)
                        AND cloud_vitrine_mention_valide(n_rc, 60) AND cloud_vitrine_mention_valide(n_nif, 60) AND cloud_vitrine_mention_valide(n_dir, 120)
                        AND cloud_vitrine_mention_valide(n_tel, 60)) THEN 'editeur'
              WHEN NOT (cloud_vitrine_mention_valide(h_nom, 120) AND cloud_vitrine_mention_valide(h_ad, 300) AND cloud_vitrine_mention_valide(h_tel, 60)) THEN 'hebergeur'
              WHEN NOT cloud_vitrine_mention_valide(q_ad, 300) THEN 'droits'
              WHEN NOT (cloud_vitrine_mention_valide(n_mel, 120, true) AND cloud_vitrine_mention_valide(q_mel, 120, true)) THEN 'courriel'
              WHEN j_txt IS NOT NULL AND (j IS NULL OR j NOT BETWEEN 1 AND 3650) THEN 'journal'
              WHEN n_rs IS NOT DISTINCT FROM d.ed_raison_sociale AND n_fj IS NOT DISTINCT FROM d.ed_forme_juridique AND n_ad IS NOT DISTINCT FROM d.ed_adresse
                   AND n_rc IS NOT DISTINCT FROM d.ed_rc AND n_nif IS NOT DISTINCT FROM d.ed_nif AND n_dir IS NOT DISTINCT FROM d.ed_directeur
                   AND n_tel IS NOT DISTINCT FROM d.ed_telephone AND n_mel IS NOT DISTINCT FROM d.ed_courriel AND h_nom IS NOT DISTINCT FROM d.heb_nom
                   AND h_ad IS NOT DISTINCT FROM d.heb_adresse AND h_tel IS NOT DISTINCT FROM d.heb_telephone AND q_ad IS NOT DISTINCT FROM d.droits_adresse
                   AND q_mel IS NOT DISTINCT FROM d.droits_courriel AND j IS NOT DISTINCT FROM d.journal_proxy_jours THEN 'inchange' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_mentions', 'refus', 'reglage:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE vitrine_mentions SET ed_raison_sociale = n_rs, ed_forme_juridique = n_fj, ed_adresse = n_ad, ed_rc = n_rc, ed_nif = n_nif, ed_directeur = n_dir,
           ed_telephone = n_tel, ed_courriel = n_mel, heb_nom = h_nom, heb_adresse = h_ad, heb_telephone = h_tel, droits_adresse = q_ad, droits_courriel = q_mel,
           journal_proxy_jours = j, modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    v_remplis := (SELECT count(*) FROM unnest(ARRAY[n_rs, n_fj, n_ad, n_rc, n_nif, n_dir, n_tel, n_mel, h_nom, h_ad, h_tel, q_ad, q_mel, j_txt]) x WHERE x IS NOT NULL);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_mentions', 'ok', 'reglage');
    -- Jamais les valeurs au journal (raison sociale, adresses, courriels) : seulement le nombre de champs renseignés
    PERFORM cloud_journaliser(NULL, NULL, 'vitrine_mentions', left(format('mentions légales de Tracodex Qarib changées par l''éditeur : %s champs renseignés sur 14', v_remplis), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 3. Instantané « vitrine-v1 » : objet « mentions » (reprise de la fonction du script 080, plus cet objet) ----
-- Rejeu protégé : le script 087 redéfinit cette fonction (nom arabe des wilayas) : rejouer le 085 seul ne doit jamais l'écraser (version en place reconnue à son commentaire, qui nomme les scripts qui l'ont définie)
DO $garde$
BEGIN
    IF coalesce(obj_description(to_regprocedure('cloud_vitrine_instantane()'), 'pg_proc'), '') LIKE '%087%' THEN
        RAISE NOTICE '085 : cloud_vitrine_instantane déjà redéfinie par un script plus récent, gardée telle quelle';
    ELSE
        EXECUTE $fn$CREATE OR REPLACE FUNCTION cloud_vitrine_instantane() RETURNS jsonb
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE
    v_active boolean; v_officines jsonb := '[]'::jsonb; v_gardes jsonb := '[]'::jsonb; v_referentiel jsonb; v_feries jsonb; v_version int;
    v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date; v_mentions jsonb;
BEGIN
    SELECT g.active INTO v_active FROM vitrine_reglage g WHERE g.id = 1;
    -- Mentions légales (script 085) : liste fermée de clés ; valeur non renseignée = null (« À COMPLÉTER » dans l'application)
    SELECT jsonb_build_object(
        'editeur', jsonb_build_object('raisonSociale', m.ed_raison_sociale, 'formeJuridique', m.ed_forme_juridique, 'adresse', m.ed_adresse, 'rc', m.ed_rc, 'nif', m.ed_nif,
                                      'directeur', m.ed_directeur, 'telephone', m.ed_telephone, 'courriel', m.ed_courriel),
        'hebergeur', jsonb_build_object('nom', m.heb_nom, 'adresse', m.heb_adresse, 'telephone', m.heb_telephone),
        'droits', jsonb_build_object('adresse', m.droits_adresse, 'courriel', m.droits_courriel),
        'journalProxyJours', m.journal_proxy_jours) INTO v_mentions FROM vitrine_mentions m WHERE m.id = 1;
    IF v_mentions IS NULL THEN
        v_mentions := jsonb_build_object('editeur', jsonb_build_object('raisonSociale', NULL::text, 'formeJuridique', NULL::text, 'adresse', NULL::text, 'rc', NULL::text, 'nif', NULL::text,
                                                                       'directeur', NULL::text, 'telephone', NULL::text, 'courriel', NULL::text),
                                         'hebergeur', jsonb_build_object('nom', NULL::text, 'adresse', NULL::text, 'telephone', NULL::text),
                                         'droits', jsonb_build_object('adresse', NULL::text, 'courriel', NULL::text), 'journalProxyJours', NULL::int);
    END IF;
    SELECT x.version INTO v_version FROM referentiel_version x WHERE x.id = 1;
    SELECT jsonb_build_object(
        'version', 'ref-' || coalesce(v_version, 0),
        'wilayas', (SELECT coalesce(jsonb_agg(jsonb_build_object('code', w.code, 'nom', coalesce(cloud_vitrine_texte_propre(w.nom, 1, 100), 'Wilaya ' || w.code), 'nomAr', NULL::text) ORDER BY w.code), '[]'::jsonb) FROM ref_wilaya w),
        'communes', (SELECT coalesce(jsonb_agg(jsonb_build_object('id', c.id, 'wilaya', c.wilaya_code, 'daira', c.daira_id, 'nom', coalesce(cloud_vitrine_texte_propre(c.nom, 1, 100), 'Commune ' || c.id),
                                                                  'nomAr', cloud_vitrine_texte_propre(c.nom_ar, 1, 100),
                                                                  'lat', c.latitude::float8, 'lon', c.longitude::float8,
                                                                  'approchee', coalesce(c.position_source, '') ILIKE '%approch%') ORDER BY c.id), '[]'::jsonb)
                     FROM ref_commune c)) INTO v_referentiel;
    SELECT coalesce(jsonb_agg(jsonb_build_object('jour', to_char(f.jour, 'YYYY-MM-DD'), 'fr', f.libelle_fr, 'ar', f.libelle_ar, 'en', f.libelle_en) ORDER BY f.jour), '[]'::jsonb)
    INTO v_feries FROM vitrine_jour_ferie f WHERE f.retire_le IS NULL AND f.jour >= v_jour - 1;

    IF coalesce(v_active, false) THEN
        WITH ev AS MATERIALIZED (
            SELECT t.officine_id, t.id_public, t.fiche, row_number() OVER (PARTITION BY t.id_public ORDER BY t.officine_id) AS rang
            FROM cloud_vitrine_evaluer_toutes() t WHERE t.motif = 'ok'),
        pub AS (SELECT e.officine_id, e.id_public, e.fiche FROM ev e WHERE e.rang = 1),
        gar AS (
            SELECT g.id AS garde_id, g.type, g.zone_niveau, g.debut, g.fin, c.id AS commune, u.id_public,
                   coalesce(u.fiche ->> 'nom', cloud_vitrine_texte_propre(r.nom, 2, 120), cloud_vitrine_texte_propre(o.libelle, 2, 120)) AS nom,
                   CASE WHEN u.id_public IS NOT NULL THEN u.fiche ->> 'adresse' ELSE cloud_vitrine_texte_propre(r.adresse, 1, 300) END AS adresse,
                   CASE WHEN u.id_public IS NOT NULL THEN u.fiche -> 'telephones' ->> 0 ELSE cloud_vitrine_telephone(r.telephone) END AS telephone
            FROM garde g
            JOIN officine o ON o.id = g.officine_id AND o.resiliee_le IS NULL
            JOIN reseau_officine r ON r.officine_id = g.officine_id
            JOIN ref_commune c ON c.id = r.commune_id AND c.wilaya_code = r.wilaya_code
            LEFT JOIN pub u ON u.officine_id = g.officine_id
            WHERE g.retiree_le IS NULL AND g.fin > now() - interval '1 day' AND g.debut < now() + interval '8 days')
        SELECT (SELECT coalesce(jsonb_agg(u.fiche ORDER BY u.id_public), '[]'::jsonb) FROM pub u),
               (SELECT coalesce(jsonb_agg(jsonb_build_object('officine', x.id_public, 'nom', x.nom, 'adresse', x.adresse, 'telephone', x.telephone, 'commune', x.commune,
                                                             'type', x.type, 'zone', x.zone_niveau,
                                                             'debut', to_char(x.debut AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'),
                                                             'fin', to_char(x.fin AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"')) ORDER BY x.debut, x.fin, x.garde_id), '[]'::jsonb)
                FROM gar x WHERE x.nom IS NOT NULL)
        INTO v_officines, v_gardes;
    END IF;

    RETURN jsonb_build_object('format', 'vitrine-v1', 'numero', 0, 'genereLe', to_char(now() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'),
                              'etat', CASE WHEN coalesce(v_active, false) THEN 'ouverte' ELSE 'fermee' END, 'fuseau', 'Africa/Algiers',
                              'referentiel', v_referentiel, 'feries', v_feries, 'officines', v_officines, 'gardes', v_gardes,
                              'mentions', v_mentions);
END $$$fn$;
    END IF;
END $garde$;

REVOKE ALL ON FUNCTION cloud_vitrine_mention_normaliser(text), cloud_vitrine_mention_valide(text, int, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION cloud_ecran_vitrine_mentions(text), cloud_ecran_vitrine_mentions_regler(text, jsonb, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_vitrine_mentions(text), cloud_ecran_vitrine_mentions_regler(text, jsonb, text) TO pharma_cloud_ecrans;

COMMENT ON FUNCTION cloud_ecran_vitrine_mentions(text) IS 'Tracodex Qarib (script 085) : mentions légales (une ligne) ; éditeur seulement.';
COMMENT ON FUNCTION cloud_ecran_vitrine_mentions_regler(text, jsonb, text) IS 'Tracodex Qarib (script 085) : règle les mentions légales (valeurs JSON à clés fermées, toutes facultatives) ; contrôles de forme avant le code de confirmation ; éditeur seulement.';
DO $garde$ BEGIN IF NOT (coalesce(obj_description(to_regprocedure('cloud_vitrine_instantane()'), 'pg_proc'), '') LIKE '%087%') THEN EXECUTE $c$COMMENT ON FUNCTION cloud_vitrine_instantane() IS 'Tracodex Qarib (scripts 080 et 085) : instantané vitrine-v1 en jsonb à liste fermée de colonnes, avec l''objet mentions ; numero = 0 (C2 le pose) ; interrupteur coupé : etat fermee sans officine ni garde ; lecture seule.'$c$; END IF; END $garde$;
