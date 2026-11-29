-- =====================================================================
-- 052 -- Écrans de l'ÉDITEUR pour le réseau d'officines (2026-11-29) :
--   * Noms refusés des réseaux d'entraide (décision N1 : « nom d'une marque, d'un laboratoire, d'un grossiste, mots injurieux ; liste
--     tenue par l'éditeur ») : reseau_nom_refuse (049) complétée du libellé saisi, de la catégorie et du compte qui l'a ajouté ; liste
--     paginée et filtrée, ajout (forme normalisée comme le 049 : cloud_entraide_cle), retrait ; code de confirmation à chaque action ;
--     journal. Aucun effet sur les réseaux déjà créés : la liste montre combien d'intitulés existants contiennent chaque nom.
--   * Publication d'une nouvelle version de la référence des référentiels (décision R5 : l'éditeur seul, avec sa source) :
--     historique des versions (referentiel_version_historique), version courante et publication depuis l'écran (source de 5 à 300
--     caractères, code de confirmation) ; cloud_referentiel_publier (051, propriétaire) passe par la même fonction interne. Les données
--     ref_* restent mises à jour par script.
--   Fonctions cloud_ecran_nomrefuse_* et cloud_ecran_reference_* : session de l'éditeur exigée (cloud_ecran_editeur), contrôles AVANT
--   le code (une erreur ne consomme pas le code), chaque refus et chaque décision au journal des accès. Tables sans aucun droit direct.
--   Prérequis : 049 et 051. Idempotent. À passer après 051.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_nom_refuse') IS NULL OR to_regclass('public.referentiel_version') IS NULL THEN
        RAISE EXCEPTION 'Scripts 049 et 051 exigés avant 052. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Noms refusés : libellé, catégorie, auteur ----
ALTER TABLE reseau_nom_refuse ADD COLUMN IF NOT EXISTS libelle text;
ALTER TABLE reseau_nom_refuse ADD COLUMN IF NOT EXISTS categorie text NOT NULL DEFAULT 'autre';
ALTER TABLE reseau_nom_refuse ADD COLUMN IF NOT EXISTS compte_id uuid REFERENCES compte_distant (id);
UPDATE reseau_nom_refuse SET libelle = nom_cle WHERE libelle IS NULL;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reseau_nom_refuse_categorie') THEN
        ALTER TABLE reseau_nom_refuse ADD CONSTRAINT ck_reseau_nom_refuse_categorie
            CHECK (categorie IN ('marque', 'laboratoire', 'grossiste', 'injurieux', 'autre'));
    END IF;
END $$;
COMMENT ON COLUMN reseau_nom_refuse.libelle IS 'Nom tel que saisi par l''éditeur (script 052) ; nom_cle : forme normalisée comparée aux intitulés.';

-- ---- 2. Historique des versions de la référence ----
CREATE TABLE IF NOT EXISTS referentiel_version_historique (
    version    integer PRIMARY KEY CHECK (version >= 1),
    source     text NOT NULL,
    publiee_le timestamptz NOT NULL,
    compte_id  uuid REFERENCES compte_distant (id)
);
COMMENT ON TABLE referentiel_version_historique IS 'Versions publiées de la référence des référentiels (script 052) : source, date, compte de l''éditeur (vide : propriétaire de la base).';
INSERT INTO referentiel_version_historique (version, source, publiee_le)
SELECT v.version, v.source, v.publiee_le FROM referentiel_version v WHERE v.id = 1
ON CONFLICT (version) DO NOTHING;

DO $droits$
BEGIN
    ALTER TABLE referentiel_version_historique ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON referentiel_version_historique FROM PUBLIC;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN REVOKE ALL ON referentiel_version_historique FROM pharma_cloud_api; END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN REVOKE ALL ON referentiel_version_historique FROM pharma_cloud_ecrans; END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN REVOKE ALL ON referentiel_version_historique FROM pharma_cloud_etat; END IF;
END $droits$;

-- Nouvelle version (interne, jamais accordée) : version + 1, source, historique, journal de sécurité
CREATE OR REPLACE FUNCTION cloud_referentiel_nouvelle_version(p_source text, p_compte uuid) RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v integer;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('referentiel_version', 0));
    UPDATE referentiel_version SET version = version + 1, source = btrim(p_source), publiee_le = now() WHERE id = 1 RETURNING version INTO v;
    INSERT INTO referentiel_version_historique (version, source, publiee_le, compte_id) VALUES (v, btrim(p_source), now(), p_compte)
    ON CONFLICT (version) DO NOTHING;
    PERFORM cloud_journaliser(NULL, NULL, 'referentiel_publie', left(format('référence des référentiels publiée : version %s (%s)', v, btrim(p_source)), 500));
    RETURN v;
END $$;

-- Publication par le propriétaire de la base (051) : même chemin, historique compris
CREATE OR REPLACE FUNCTION cloud_referentiel_publier(p_source text) RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF p_source IS NULL OR length(btrim(p_source)) NOT BETWEEN 3 AND 300 THEN
        RAISE EXCEPTION 'Source de la référence obligatoire (texte, décret, JO : 3 à 300 caractères).';
    END IF;
    RETURN cloud_referentiel_nouvelle_version(p_source, NULL);
END $$;

-- ---- 3. Écrans de l'éditeur : noms refusés ----
-- Liste (filtre sur la forme normalisée, catégorie facultative) ; reseaux_concernes : intitulés de réseaux non dissous qui contiennent
-- déjà ce nom (aucun changement automatique)
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 058 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_nomrefuse_liste') THEN
        RAISE NOTICE 'cloud_ecran_nomrefuse_liste : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_nomrefuse_liste(p_empreinte_jeton text, p_recherche text, p_categorie text, p_page int, p_taille int)
RETURNS TABLE (total bigint, forme text, libelle text, categorie text, ajoute_le timestamptz, par text, reseaux_concernes bigint)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_cle text := cloud_entraide_cle(left(p_recherche, 60));
        v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), n.nom_cle, n.libelle, n.categorie, n.ajoute_le, coalesce(c.nom, 'propriétaire de la base'),
               (SELECT count(*) FROM reseau_entraide e WHERE e.dissous_le IS NULL AND position(n.nom_cle IN e.intitule_cle) > 0)
        FROM reseau_nom_refuse n LEFT JOIN compte_distant c ON c.id = n.compte_id
        WHERE (v_cle = '' OR position(v_cle IN n.nom_cle) > 0) AND (p_categorie IS NULL OR p_categorie = '' OR n.categorie = p_categorie)
        ORDER BY n.libelle, n.nom_cle OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Ajout. Statuts : ok, libelle (2 à 60 caractères, sans balise, forme normalisée de 2 caractères au moins), categorie, existe,
-- puis ceux du code (faux, expire, epuise, aucun)
CREATE OR REPLACE FUNCTION cloud_ecran_nomrefuse_ajouter(p_empreinte_jeton text, p_libelle text, p_categorie text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_libelle text := btrim(regexp_replace(coalesce(p_libelle, ''), '\s+', ' ', 'g')); v_cle text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    v_cle := cloud_entraide_cle(v_libelle);
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_nom_refuse', 0));
    r := CASE WHEN length(v_libelle) NOT BETWEEN 2 AND 60 OR v_libelle ~ '[<>[:cntrl:]]' OR length(v_cle) < 2 THEN 'libelle'
              WHEN p_categorie IS NULL OR p_categorie NOT IN ('marque', 'laboratoire', 'grossiste', 'injurieux', 'autre') THEN 'categorie'
              WHEN EXISTS (SELECT 1 FROM reseau_nom_refuse n WHERE n.nom_cle = v_cle) THEN 'existe' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'nom_refuse', 'refus', 'ajout:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO reseau_nom_refuse (nom_cle, libelle, categorie, compte_id) VALUES (v_cle, v_libelle, p_categorie, v.compte_id);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'nom_refuse', 'ok', 'ajout:' || p_categorie);
    PERFORM cloud_journaliser(NULL, NULL, 'nom_refuse_ajoute', left(format('nom refusé ajouté par l''éditeur (%s) : %s', p_categorie, v_libelle), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Retrait (désigné par sa forme normalisée). Statuts : ok, inconnu, puis ceux du code
CREATE OR REPLACE FUNCTION cloud_ecran_nomrefuse_retirer(p_empreinte_jeton text, p_forme text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; n reseau_nom_refuse;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_nom_refuse', 0));
    SELECT * INTO n FROM reseau_nom_refuse x WHERE x.nom_cle = p_forme;
    r := CASE WHEN n.nom_cle IS NULL THEN 'inconnu' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'nom_refuse', 'refus', 'retrait:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    DELETE FROM reseau_nom_refuse x WHERE x.nom_cle = n.nom_cle;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'nom_refuse', 'ok', 'retrait:' || n.categorie);
    PERFORM cloud_journaliser(NULL, NULL, 'nom_refuse_retire', left(format('nom refusé retiré par l''éditeur (%s) : %s', n.categorie, n.libelle), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 4. Écrans de l'éditeur : référence des référentiels ----
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 058 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_reference_versions') THEN
        RAISE NOTICE 'cloud_ecran_reference_versions : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_reference_versions(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, version integer, source text, publiee_le timestamptz, par text, courante boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), h.version, h.source, h.publiee_le, coalesce(c.nom, 'propriétaire de la base'),
               h.version = (SELECT x.version FROM referentiel_version x WHERE x.id = 1)
        FROM referentiel_version_historique h LEFT JOIN compte_distant c ON c.id = h.compte_id
        ORDER BY h.version DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Publication. Statuts : ok (avec la nouvelle version), source (5 à 300 caractères, sans balise), puis ceux du code
CREATE OR REPLACE FUNCTION cloud_ecran_reference_publier(p_empreinte_jeton text, p_source text, p_empreinte_code text)
RETURNS TABLE (statut text, version integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_source text := btrim(regexp_replace(coalesce(p_source, ''), '\s+', ' ', 'g')); n integer;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    r := CASE WHEN length(v_source) NOT BETWEEN 5 AND 300 OR v_source ~ '[<>[:cntrl:]]' THEN 'source' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'reference_publiee', 'refus', 'publication:' || r);
        RETURN QUERY SELECT r, NULL::integer; RETURN;
    END IF;
    n := cloud_referentiel_nouvelle_version(v_source, v.compte_id);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'reference_publiee', 'ok', 'version:' || n);
    RETURN QUERY SELECT 'ok'::text, n;
END $$;

-- ---- 5. Droits : rien pour PUBLIC ; les écrans n'exécutent que les cinq fonctions de l'éditeur ----
REVOKE ALL ON FUNCTION cloud_referentiel_nouvelle_version(text, uuid), cloud_referentiel_publier(text),
    cloud_ecran_nomrefuse_liste(text, text, text, int, int), cloud_ecran_nomrefuse_ajouter(text, text, text, text),
    cloud_ecran_nomrefuse_retirer(text, text, text), cloud_ecran_reference_versions(text, int, int),
    cloud_ecran_reference_publier(text, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_nomrefuse_liste(text, text, text, int, int), cloud_ecran_nomrefuse_ajouter(text, text, text, text),
    cloud_ecran_nomrefuse_retirer(text, text, text), cloud_ecran_reference_versions(text, int, int),
    cloud_ecran_reference_publier(text, text, text) TO pharma_cloud_ecrans;
