-- =====================================================================
-- 125 -- Lot 6 H2-0 : référentiel des produits au central (« go all H2 » du titulaire du 2026-12-11 ; plan
--        docs/plan-confreres-hors-tracodex.md, sous-lot H2-0 ; Q15 validée : construit à partir du fichier de la nomenclature déjà gardé
--        au central, avec le MÊME classement psychotrope que le poste).
-- Prérequis : 001 à 124 (015 : referentiel_fichier ; 031 : cloud_ecran_editeur).
--   * referentiel_substance_surveillee : substances surveillées reconnues dans la DCI, mêmes motifs et même source que la table
--     substance_surveillee du poste (script officine 023 : arrêté interministériel du 11 août 2021, JO n° 61 ; test de comparaison).
--   * cloud_referentiel_classe(dci, liste) : même règle que la vue v_nomenclature du poste (023) : substance surveillée trouvée dans la DCI
--     (majuscules sans accents), sinon LISTE I, LISTE II, sinon libre.
--   * referentiel_produit_version et referentiel_produit : produits lus dans un fichier de nomenclature gardé (referentiel_fichier) ;
--     SEULE la dernière version chargée est gardée (comme au poste), l'historique des chargements reste dans referentiel_produit_version.
--     Référentiel commun à toutes les officines (pas de cloisonnement, comme referentiel_fichier) ; aucun droit direct.
--   * Écran de l'éditeur « Référentiel des produits » : fichiers de nomenclature gardés, chargement de l'un d'eux (le serveur des écrans
--     lit le classeur avec le MÊME lecteur que le poste, puis envoie les lignes ; code « editeur », journal de sécurité), état du
--     référentiel (version, comptes par situation et par classe) et recherche paginée filtrée.
--   Le référentiel sert à l'envoi de demandes par une officine légère (H2-5) : produits choisis dans la liste, psychotropes refusés.
-- Idempotent. Aucune donnée existante modifiée. Retour : retour/125_referentiel_produits_central_retour.sql (référentiel perdu, à
-- recharger depuis le fichier gardé par l'écran de l'éditeur).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.referentiel_fichier') IS NULL OR to_regprocedure('public.cloud_ecran_editeur(text)') IS NULL
       OR to_regclass('public.reglement_legere') IS NULL THEN
        RAISE EXCEPTION 'Passer les scripts centraux 001 à 124 avant 125. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Substances surveillées (même liste que le poste, script officine 023) ----
CREATE TABLE IF NOT EXISTS referentiel_substance_surveillee (
    motif   text PRIMARY KEY,
    classe  text NOT NULL,
    source  text NOT NULL
);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_referentiel_substance_classe' AND conrelid = 'referentiel_substance_surveillee'::regclass) THEN
        ALTER TABLE referentiel_substance_surveillee ADD CONSTRAINT ck_referentiel_substance_classe CHECK (classe IN ('psychotrope', 'stupefiant'));
    END IF;
END $garde$;
INSERT INTO referentiel_substance_surveillee (motif, classe, source)
SELECT m, 'psychotrope', 'Arrêté interministériel du 11 août 2021 (JO n° 61) : psychotropes à risque avéré d''abus'
FROM unnest(ARRAY['BUPRENORPHINE', 'TRAMADOL', 'CLONAZEPAM', 'PREGABALINE', 'TRIHEXYPHENIDYLE',
                  'CLORAZEPATE', 'MIDAZOLAM', 'ZOLPIDEM']) AS m
ON CONFLICT (motif) DO NOTHING;
COMMENT ON TABLE referentiel_substance_surveillee IS 'Substances surveillées reconnues dans la DCI (script 125, lot 6 H2-0) : même liste que substance_surveillee du poste (script officine 023)';

-- ---- 2. Classement (même règle que v_nomenclature du poste) ----
CREATE OR REPLACE FUNCTION cloud_majuscule_sans_accent(t text) RETURNS text
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT translate(upper(coalesce(t, '')), 'ÀÂÄÁÃÇÉÈÊËÍÎÏÌÑÓÔÖÒÕÚÛÜÙÝŸ', 'AAAAACEEEEIIIINOOOOOUUUUYY')
$$;

CREATE OR REPLACE FUNCTION cloud_referentiel_classe(p_dci text, p_liste text) RETURNS text
LANGUAGE sql STABLE SET search_path = public, pg_temp AS $$
    SELECT COALESCE(
        (SELECT s.classe FROM referentiel_substance_surveillee s
         WHERE cloud_majuscule_sans_accent(p_dci) LIKE '%' || s.motif || '%'
         ORDER BY s.classe DESC LIMIT 1),
        CASE WHEN upper(btrim(p_liste)) IN ('LISTE I', 'LISTE 1') THEN 'liste_i'
             WHEN upper(btrim(p_liste)) IN ('LISTE II', 'LISTE 2') THEN 'liste_ii'
             ELSE 'libre' END)
$$;

-- ---- 3. Référentiel des produits (dernière version chargée seulement) ----
CREATE TABLE IF NOT EXISTS referentiel_produit_version (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    fichier_id      bigint      NOT NULL REFERENCES referentiel_fichier (id),
    libelle         text        NOT NULL,
    en_vigueur      integer     NOT NULL,
    non_renouveles  integer     NOT NULL,
    retraits        integer     NOT NULL,
    psychotropes    integer     NOT NULL,
    auteur          text        NOT NULL,
    charge_le       timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS referentiel_produit (
    id                  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    version_id          bigint NOT NULL REFERENCES referentiel_produit_version (id),
    situation           text   NOT NULL,
    num_enregistrement  text,
    code                text,
    dci                 text,
    marque              text,
    forme               text,
    dosage              text,
    conditionnement     text,
    liste               text,
    classe              text   NOT NULL,
    recherche           text   NOT NULL
);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_referentiel_produit_situation' AND conrelid = 'referentiel_produit'::regclass) THEN
        ALTER TABLE referentiel_produit ADD CONSTRAINT ck_referentiel_produit_situation CHECK (situation IN ('en_vigueur', 'non_renouvele', 'retire'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_referentiel_produit_classe' AND conrelid = 'referentiel_produit'::regclass) THEN
        ALTER TABLE referentiel_produit ADD CONSTRAINT ck_referentiel_produit_classe CHECK (classe IN ('psychotrope', 'stupefiant', 'liste_i', 'liste_ii', 'libre'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_referentiel_produit_version_textes' AND conrelid = 'referentiel_produit_version'::regclass) THEN
        ALTER TABLE referentiel_produit_version ADD CONSTRAINT ck_referentiel_produit_version_textes CHECK (
            char_length(btrim(libelle)) BETWEEN 1 AND 120 AND char_length(btrim(auteur)) BETWEEN 1 AND 100
            AND en_vigueur >= 0 AND non_renouveles >= 0 AND retraits >= 0 AND psychotropes >= 0);
    END IF;
END $garde$;
CREATE INDEX IF NOT EXISTS ix_referentiel_produit_num ON referentiel_produit (num_enregistrement);
CREATE INDEX IF NOT EXISTS ix_referentiel_produit_version ON referentiel_produit (version_id);
CREATE INDEX IF NOT EXISTS ix_referentiel_produit_version_fichier ON referentiel_produit_version (fichier_id);
COMMENT ON TABLE referentiel_produit_version IS 'Chargements du référentiel des produits au central depuis un fichier de nomenclature gardé (script 125, lot 6 H2-0)';
COMMENT ON TABLE referentiel_produit IS 'Produits de la dernière nomenclature chargée au central, avec la classe du poste (script 125, lot 6 H2-0) ; recherche : marque, DCI et n° en majuscules sans accents';

REVOKE ALL ON referentiel_substance_surveillee, referentiel_produit_version, referentiel_produit FROM PUBLIC;
DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON referentiel_substance_surveillee, referentiel_produit_version, referentiel_produit FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- ---- 4. Chargement par l'éditeur (écran « Référentiel des produits », code « editeur ») ----
-- Fichiers de nomenclature gardés (015), les plus récents d'abord, paginés ; « charge » : fichier de la dernière version chargée.
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_referentiel_fichiers(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, libelle text, fichier text, octets integer, auteur text, importe_le timestamptz, charge boolean)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 5), 5), 50); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT count(*) OVER (), f.id, f.libelle, f.fichier, f.octets, f.auteur, f.importe_le,
           f.id IS NOT DISTINCT FROM (SELECT r.fichier_id FROM referentiel_produit_version r WHERE r.id = (SELECT max(p.version_id) FROM referentiel_produit p))
    FROM referentiel_fichier f WHERE f.nature = 'nomenclature'
    ORDER BY f.importe_le DESC, f.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Contenu d'un fichier gardé, lu par le serveur des écrans (même lecteur de classeur que le poste) avant le chargement ; éditeur seul.
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_referentiel_fichier_contenu(p_empreinte_jeton text, p_fichier bigint)
RETURNS TABLE (libelle text, contenu bytea)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT f.libelle, f.contenu FROM referentiel_fichier f WHERE f.id = p_fichier AND f.nature = 'nomenclature';
END $$;

-- Chargement : p_lignes = [{situation, num_enregistrement, code, dci, marque, forme, dosage, conditionnement, liste}] lues dans le fichier
-- p_fichier. Remplace les produits (dernière version seulement). Statuts : ok, inconnu (fichier), vide (aucune ligne ou plus de
-- 100 000), situation (inconnue), puis ceux du code. Journal de sécurité : fichier, nombre de produits et de psychotropes.
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_referentiel_produits_charger(p_empreinte_jeton text, p_empreinte_code text, p_fichier bigint,
    p_lignes jsonb) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; f referentiel_fichier%ROWTYPE; v_id bigint; v_total int; v_psy int;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO f FROM referentiel_fichier x WHERE x.id = p_fichier AND x.nature = 'nomenclature';
    r := CASE WHEN f.id IS NULL THEN 'inconnu'
              WHEN p_lignes IS NULL OR jsonb_typeof(p_lignes) <> 'array' OR jsonb_array_length(p_lignes) = 0
                   OR jsonb_array_length(p_lignes) > 100000 THEN 'vide'
              WHEN EXISTS (SELECT 1 FROM jsonb_array_elements(p_lignes) e
                           WHERE jsonb_typeof(e) <> 'object' OR e ->> 'situation' IS NULL
                              OR e ->> 'situation' NOT IN ('en_vigueur', 'non_renouvele', 'retire')) THEN 'situation' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'referentiel_produits_charge', 'refus', r);
        RETURN r;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'referentiel_produits_charge', 'refus', r, NULL);
        RETURN r;
    END IF;
    INSERT INTO referentiel_produit_version (fichier_id, libelle, en_vigueur, non_renouveles, retraits, psychotropes, auteur)
    VALUES (f.id, left(btrim(f.libelle), 120), 0, 0, 0, 0,
            left(coalesce((SELECT c.identifiant FROM compte_distant c WHERE c.id = v.compte_id), 'éditeur'), 100))
    RETURNING id INTO v_id;
    DELETE FROM referentiel_produit;
    INSERT INTO referentiel_produit (version_id, situation, num_enregistrement, code, dci, marque, forme, dosage, conditionnement, liste, classe, recherche)
    -- Textes gardés tels que lus (comme au poste) : leur taille est bornée par celle du fichier gardé (20 Mo)
    SELECT v_id, x.situation, nullif(btrim(x.num_enregistrement), ''), nullif(btrim(x.code), ''), nullif(btrim(x.dci), ''),
           nullif(btrim(x.marque), ''), nullif(btrim(x.forme), ''), nullif(btrim(x.dosage), ''),
           nullif(btrim(x.conditionnement), ''), nullif(btrim(x.liste), ''),
           cloud_referentiel_classe(x.dci, x.liste),
           cloud_majuscule_sans_accent(concat_ws(' ', x.marque, x.dci, x.num_enregistrement, x.dosage, x.forme))
    FROM jsonb_to_recordset(p_lignes) AS x(situation text, num_enregistrement text, code text, dci text, marque text, forme text, dosage text,
                                           conditionnement text, liste text);
    SELECT count(*), count(*) FILTER (WHERE p.classe IN ('psychotrope', 'stupefiant')) INTO v_total, v_psy FROM referentiel_produit p;
    UPDATE referentiel_produit_version x SET
        en_vigueur = (SELECT count(*) FROM referentiel_produit p WHERE p.situation = 'en_vigueur'),
        non_renouveles = (SELECT count(*) FROM referentiel_produit p WHERE p.situation = 'non_renouvele'),
        retraits = (SELECT count(*) FROM referentiel_produit p WHERE p.situation = 'retire'),
        psychotropes = v_psy
    WHERE x.id = v_id;
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'referentiel_produits_charge', 'ok', 'fichier:' || f.id,
        format('référentiel des produits chargé depuis le fichier n° %s (%s) : %s produits dont %s psychotropes ou stupéfiants', f.id, f.libelle, v_total, v_psy));
    RETURN 'ok';
END $$;

-- ---- 5. Écrans de l'éditeur (lecture) ----
-- État : dernière version chargée (fichier, date, auteur, comptes par situation et par classe) ; rien si aucun chargement.
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_referentiel_produits_etat(p_empreinte_jeton text)
RETURNS TABLE (version_id bigint, libelle text, fichier text, charge_le timestamptz, auteur text, en_vigueur integer, non_renouveles integer,
               retraits integer, psychotropes bigint, stupefiants bigint, liste_i bigint, liste_ii bigint, libres bigint)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT r.id, r.libelle, f.fichier, r.charge_le, r.auteur, r.en_vigueur, r.non_renouveles, r.retraits,
           (SELECT count(*) FROM referentiel_produit p WHERE p.classe = 'psychotrope'),
           (SELECT count(*) FROM referentiel_produit p WHERE p.classe = 'stupefiant'),
           (SELECT count(*) FROM referentiel_produit p WHERE p.classe = 'liste_i'),
           (SELECT count(*) FROM referentiel_produit p WHERE p.classe = 'liste_ii'),
           (SELECT count(*) FROM referentiel_produit p WHERE p.classe = 'libre')
    FROM referentiel_produit_version r JOIN referentiel_fichier f ON f.id = r.fichier_id
    WHERE r.id = (SELECT max(p.version_id) FROM referentiel_produit p);
END $$;

-- Recherche (texte : marque, DCI, n° d'enregistrement, dosage ou forme, 2 à 60 caractères, sans tenir compte des majuscules ni des
-- accents ; filtres classe et situation ; page de 10 à 100), par marque.
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_referentiel_produits(p_empreinte_jeton text, p_texte text, p_classe text, p_situation text,
    p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, situation text, num_enregistrement text, dci text, marque text, forme text, dosage text,
               conditionnement text, liste text, classe text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
        v_texte text := cloud_majuscule_sans_accent(btrim(left(coalesce(p_texte, ''), 60)));
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT count(*) OVER (), p.id, p.situation, p.num_enregistrement, p.dci, p.marque, p.forme, p.dosage, p.conditionnement, p.liste, p.classe
    FROM referentiel_produit p
    WHERE (char_length(v_texte) < 2 OR p.recherche LIKE '%' || replace(replace(replace(v_texte, '\', '\\'), '%', '\%'), '_', '\_') || '%')
      AND (p_classe IS NULL OR p.classe = p_classe)
      AND (p_situation IS NULL OR p.situation = p_situation)
    ORDER BY p.marque NULLS LAST, p.dosage NULLS LAST, p.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- ---- 6. Droits : rien pour PUBLIC ni pour l'API ; écrans de l'éditeur au rôle des écrans ----
DO $droits$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_majuscule_sans_accent(text)', 'cloud_referentiel_classe(text,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_ecran_editeur_referentiel_produits_etat(text)', 'cloud_ecran_editeur_referentiel_fichiers(text,integer,integer)',
                             'cloud_ecran_editeur_referentiel_fichier_contenu(text,bigint)',
                             'cloud_ecran_editeur_referentiel_produits_charger(text,text,bigint,jsonb)',
                             'cloud_ecran_editeur_referentiel_produits(text,text,text,text,integer,integer)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f); END IF;
    END LOOP;
END $droits$;
COMMENT ON FUNCTION cloud_referentiel_classe(text, text) IS 'Lot 6 H2-0 (script 125) : classe d''un produit, même règle que v_nomenclature du poste (script officine 023)';
COMMENT ON FUNCTION cloud_ecran_editeur_referentiel_produits_charger(text, text, bigint, jsonb) IS 'Lot 6 H2-0 (script 125) : chargement du référentiel des produits par l''éditeur (code « editeur »)';
COMMENT ON FUNCTION cloud_ecran_editeur_referentiel_produits_etat(text) IS 'Lot 6 H2-0 (script 125) : état du référentiel des produits (éditeur)';
COMMENT ON FUNCTION cloud_ecran_editeur_referentiel_produits(text, text, text, text, integer, integer) IS 'Lot 6 H2-0 (script 125) : recherche dans le référentiel des produits (éditeur)';
