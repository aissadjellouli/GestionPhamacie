-- =====================================================================
-- 102 -- Service matériel et installation, lot 1 : fournisseurs, catalogue et formules (écrans de l'ÉDITEUR)
--   (étude docs/service-materiel-etude.md, « go » du titulaire du 2026-12-07.)
--   Tables (données du central seulement, sans officine ; aucun droit direct, lues et écrites par les seules fonctions ci-dessous) :
--     * materiel_fournisseur          : raison sociale (unique sans casse), contact professionnel (nom, fonction, téléphone, e-mail : facultatifs),
--                                       délai de livraison en jours, montage assuré ou non, mode de vente par défaut (revente | mise_en_relation),
--                                       statut (discussion | actif | arrete) ;
--     * materiel_fournisseur_wilaya   : wilayas couvertes (ref_wilaya) ;
--     * materiel_fournisseur_note     : notes de suivi datées, avec leur auteur, en AJOUT SEUL ;
--     * materiel_article              : catalogue (type de matériel en liste fermée, marque, modèle, fournisseur, prix d'achat, marge par défaut en
--                                       montant ou en pourcentage, garantie du fournisseur en mois, date de l'essai avec le logiciel, actif) ;
--                                       le prix de vente n'est PAS enregistré : cloud_materiel_prix_vente(prix d'achat, type de marge, marge) ;
--     * materiel_formule, materiel_formule_ligne : formules (poste_caisse | poste_gestion | serveur) composées d'articles du catalogue avec
--                                       leur quantité ; le prix d'une formule est la somme de ses lignes.
--   Montants en DA, numeric(12,2), sans mention de taxe (point ouvert du comptable).
--   Fonctions cloud_ecran_materiel_* : session de l'ÉDITEUR exigée (cloud_ecran_editeur), droit aux écrans seulement, jamais PUBLIC. Contrôles de
--   forme AVANT le code de confirmation (un refus de forme ne consomme pas le code). Code exigé pour créer ou modifier un fournisseur, un article,
--   une formule ou une ligne de formule ; pas de code pour une note de suivi. Chaque décision et chaque refus au journal des accès ; créations et
--   modifications au journal de sécurité, sans le contact du fournisseur ni aucun prix.
--   Prix d'achat et marges : rendus aux comptes de l'éditeur seulement (aucune fonction pour le titulaire ni pour l'API des postes).
--   Retour : retour/102_materiel_fournisseurs_catalogue_retour.sql (données perdues). Prérequis : 089 et 090. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_ecran_motif_contient(text)') IS NULL OR to_regclass('public.ref_wilaya') IS NULL
       OR to_regprocedure('public.cloud_ecran_editeur(text)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 047 et 089 exigés avant 102. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Tables ----
CREATE TABLE IF NOT EXISTS materiel_fournisseur (
    id                    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    raison_sociale        text        NOT NULL CONSTRAINT ck_materiel_fournisseur_raison CHECK (length(raison_sociale) BETWEEN 2 AND 120),
    contact_nom           text        CONSTRAINT ck_materiel_fournisseur_contact_nom CHECK (length(contact_nom) BETWEEN 2 AND 120),
    contact_fonction      text        CONSTRAINT ck_materiel_fournisseur_contact_fonction CHECK (length(contact_fonction) BETWEEN 2 AND 80),
    contact_telephone     text        CONSTRAINT ck_materiel_fournisseur_contact_telephone CHECK (contact_telephone ~ '^\+?[0-9]{8,15}$'),
    contact_email         text        CONSTRAINT ck_materiel_fournisseur_contact_email CHECK (length(contact_email) <= 254 AND contact_email ~ '^[^@\s<>]+@[^@\s<>]+\.[^@\s<>]+$'),
    delai_livraison_jours integer     CONSTRAINT ck_materiel_fournisseur_delai CHECK (delai_livraison_jours BETWEEN 0 AND 365),
    montage               boolean     NOT NULL DEFAULT false,
    mode_vente            text        NOT NULL DEFAULT 'revente' CONSTRAINT ck_materiel_fournisseur_mode CHECK (mode_vente IN ('revente', 'mise_en_relation')),
    statut                text        NOT NULL DEFAULT 'discussion' CONSTRAINT ck_materiel_fournisseur_statut CHECK (statut IN ('discussion', 'actif', 'arrete')),
    cree_le               timestamptz NOT NULL DEFAULT now(),
    cree_par              uuid        REFERENCES compte_distant (id),
    modifie_le            timestamptz,
    modifie_par           uuid        REFERENCES compte_distant (id)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_materiel_fournisseur_raison ON materiel_fournisseur (lower(raison_sociale));
COMMENT ON TABLE materiel_fournisseur IS 'Service matériel (script 102) : fournisseurs de matériel suivis par l''éditeur ; contact professionnel facultatif ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS materiel_fournisseur_wilaya (
    fournisseur_id bigint NOT NULL REFERENCES materiel_fournisseur (id) ON DELETE CASCADE,
    wilaya_code    text   NOT NULL REFERENCES ref_wilaya (code),
    PRIMARY KEY (fournisseur_id, wilaya_code)
);
COMMENT ON TABLE materiel_fournisseur_wilaya IS 'Service matériel (script 102) : wilayas couvertes par un fournisseur ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS materiel_fournisseur_note (
    id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    fournisseur_id bigint      NOT NULL REFERENCES materiel_fournisseur (id),
    le             timestamptz NOT NULL DEFAULT now(),
    compte_id      uuid        REFERENCES compte_distant (id),
    texte          text        NOT NULL CONSTRAINT ck_materiel_fournisseur_note_texte CHECK (length(texte) BETWEEN 3 AND 500)
);
CREATE INDEX IF NOT EXISTS ix_materiel_fournisseur_note_fournisseur ON materiel_fournisseur_note (fournisseur_id, id DESC);
COMMENT ON TABLE materiel_fournisseur_note IS 'Service matériel (script 102) : notes de suivi datées d''un fournisseur, ajout seul ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS materiel_article (
    id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    type_materiel  text          NOT NULL CONSTRAINT ck_materiel_article_type CHECK (type_materiel IN ('ordinateur', 'imprimante_ticket', 'imprimante_etiquettes',
                                     'scanner_douchette', 'tiroir_caisse', 'afficheur_client', 'onduleur', 'monnayeur', 'lecteur_carte')),
    marque         text          NOT NULL CONSTRAINT ck_materiel_article_marque CHECK (length(marque) BETWEEN 1 AND 60),
    modele         text          NOT NULL CONSTRAINT ck_materiel_article_modele CHECK (length(modele) BETWEEN 1 AND 80),
    fournisseur_id bigint        NOT NULL REFERENCES materiel_fournisseur (id),
    prix_achat     numeric(12,2) NOT NULL CONSTRAINT ck_materiel_article_prix_achat CHECK (prix_achat >= 0),
    marge_type     text          NOT NULL DEFAULT 'pourcentage' CONSTRAINT ck_materiel_article_marge_type CHECK (marge_type IN ('montant', 'pourcentage')),
    marge_valeur   numeric(12,2) NOT NULL DEFAULT 0 CONSTRAINT ck_materiel_article_marge_valeur CHECK (marge_valeur >= 0 AND (marge_type = 'montant' OR marge_valeur <= 1000)),
    garantie_mois  integer       NOT NULL DEFAULT 0 CONSTRAINT ck_materiel_article_garantie CHECK (garantie_mois BETWEEN 0 AND 120),
    essaye_le      date,
    actif          boolean       NOT NULL DEFAULT true,
    cree_le        timestamptz   NOT NULL DEFAULT now(),
    cree_par       uuid          REFERENCES compte_distant (id),
    modifie_le     timestamptz,
    modifie_par    uuid          REFERENCES compte_distant (id)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_materiel_article_modele ON materiel_article (fournisseur_id, type_materiel, lower(marque), lower(modele));
COMMENT ON TABLE materiel_article IS 'Service matériel (script 102) : catalogue du matériel (prix d''achat et marge par défaut ; le prix de vente est calculé) ; essaye_le : date de l''essai avec le logiciel ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS materiel_formule (
    id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    type_formule text        NOT NULL CONSTRAINT ck_materiel_formule_type CHECK (type_formule IN ('poste_caisse', 'poste_gestion', 'serveur')),
    libelle      text        NOT NULL CONSTRAINT ck_materiel_formule_libelle CHECK (length(libelle) BETWEEN 2 AND 80),
    active       boolean     NOT NULL DEFAULT true,
    cree_le      timestamptz NOT NULL DEFAULT now(),
    cree_par     uuid        REFERENCES compte_distant (id),
    modifie_le   timestamptz,
    modifie_par  uuid        REFERENCES compte_distant (id)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_materiel_formule_libelle ON materiel_formule (lower(libelle));
COMMENT ON TABLE materiel_formule IS 'Service matériel (script 102) : formules proposées au pharmacien (poste de caisse, poste de gestion, serveur) ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS materiel_formule_ligne (
    formule_id bigint  NOT NULL REFERENCES materiel_formule (id) ON DELETE CASCADE,
    article_id bigint  NOT NULL REFERENCES materiel_article (id),
    quantite   integer NOT NULL CONSTRAINT ck_materiel_formule_ligne_quantite CHECK (quantite BETWEEN 1 AND 20),
    PRIMARY KEY (formule_id, article_id)
);
COMMENT ON TABLE materiel_formule_ligne IS 'Service matériel (script 102) : articles du catalogue qui composent une formule, avec leur quantité ; aucun droit direct.';

DO $droits$
DECLARE t text; r text;
BEGIN
    FOREACH t IN ARRAY ARRAY['materiel_fournisseur', 'materiel_fournisseur_wilaya', 'materiel_fournisseur_note', 'materiel_article', 'materiel_formule', 'materiel_formule_ligne'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', t);
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON %I FROM %I', t, r); END IF;
        END LOOP;
    END LOOP;
    FOREACH t IN ARRAY ARRAY['materiel_fournisseur_id_seq', 'materiel_fournisseur_note_id_seq', 'materiel_article_id_seq', 'materiel_formule_id_seq'] LOOP
        EXECUTE format('REVOKE ALL ON SEQUENCE %I FROM PUBLIC', t);
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON SEQUENCE %I FROM %I', t, r); END IF;
        END LOOP;
    END LOOP;
END $droits$;

-- Notes de suivi : ajout seul (ni modification ni suppression, quel que soit le rôle)
CREATE OR REPLACE FUNCTION cloud_materiel_note_ajout_seul() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    RAISE EXCEPTION 'materiel_fournisseur_note : ajout seul (% refusé).', TG_OP USING ERRCODE = 'insufficient_privilege';
END $$;
DROP TRIGGER IF EXISTS tg_materiel_fournisseur_note_ajout_seul ON materiel_fournisseur_note;
CREATE TRIGGER tg_materiel_fournisseur_note_ajout_seul BEFORE UPDATE OR DELETE ON materiel_fournisseur_note
    FOR EACH ROW EXECUTE FUNCTION cloud_materiel_note_ajout_seul();

-- ---- 2. Fonctions internes (jamais accordées) ----
-- Prix de vente calculé : prix d'achat + marge (montant) ou prix d'achat × (1 + marge / 100), arrondi à deux décimales
CREATE OR REPLACE FUNCTION cloud_materiel_prix_vente(p_prix_achat numeric, p_marge_type text, p_marge_valeur numeric) RETURNS numeric
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT round(CASE WHEN p_marge_type = 'montant' THEN p_prix_achat + p_marge_valeur ELSE p_prix_achat * (1 + p_marge_valeur / 100) END, 2)
$$;

-- Texte d'une ligne nettoyé : espaces regroupés, bords retirés ; NULL si vide
CREATE OR REPLACE FUNCTION cloud_materiel_texte(p_texte text) RETURNS text
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT nullif(btrim(regexp_replace(coalesce(p_texte, ''), '\s+', ' ', 'g')), '')
$$;

-- ---- 3. Fournisseurs ----
-- Liste filtrée (texte : raison sociale ; statut ; wilaya couverte) et paginée
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_fournisseurs(p_empreinte_jeton text, p_texte text, p_statut text, p_wilaya text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, raison_sociale text, statut text, mode_vente text, montage boolean, delai_livraison_jours integer,
               nb_wilayas bigint, nb_articles bigint)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_motif text := cloud_ecran_motif_contient(p_texte);
        v_statut text := CASE WHEN p_statut IN ('discussion', 'actif', 'arrete') THEN p_statut END;
        v_wilaya text := CASE WHEN p_wilaya ~ '^[0-9]{2}$' THEN p_wilaya END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), f.id, f.raison_sociale, f.statut, f.mode_vente, f.montage, f.delai_livraison_jours,
               (SELECT count(*) FROM materiel_fournisseur_wilaya w WHERE w.fournisseur_id = f.id),
               (SELECT count(*) FROM materiel_article a WHERE a.fournisseur_id = f.id)
        FROM materiel_fournisseur f
        WHERE (v_motif IS NULL OR f.raison_sociale ILIKE v_motif ESCAPE '\')
          AND (v_statut IS NULL OR f.statut = v_statut)
          AND (v_wilaya IS NULL OR EXISTS (SELECT 1 FROM materiel_fournisseur_wilaya w WHERE w.fournisseur_id = f.id AND w.wilaya_code = v_wilaya))
        ORDER BY lower(f.raison_sociale), f.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Fiche d'un fournisseur (contact compris : éditeur seulement) ; wilayas : codes séparés par des virgules
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_fournisseur(p_empreinte_jeton text, p_fournisseur bigint)
RETURNS TABLE (id bigint, raison_sociale text, contact_nom text, contact_fonction text, contact_telephone text, contact_email text,
               delai_livraison_jours integer, montage boolean, mode_vente text, statut text, wilayas text, cree_le timestamptz, modifie_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_fournisseur_fiche', 'ok', 'fournisseur:' || coalesce(p_fournisseur, 0));
    RETURN QUERY
        SELECT f.id, f.raison_sociale, f.contact_nom, f.contact_fonction, f.contact_telephone, f.contact_email, f.delai_livraison_jours, f.montage,
               f.mode_vente, f.statut,
               (SELECT string_agg(w.wilaya_code, ',' ORDER BY w.wilaya_code) FROM materiel_fournisseur_wilaya w WHERE w.fournisseur_id = f.id),
               f.cree_le, f.modifie_le
        FROM materiel_fournisseur f WHERE f.id = p_fournisseur;
END $$;

-- Création (p_fournisseur NULL) ou modification. Statuts : ok, raison (2 à 120 caractères, sans balise), contact (nom ou fonction : 2 à 120 / 80
-- caractères, sans balise), telephone (8 à 15 chiffres, « + » facultatif), email, delai (0 à 365 jours), mode, statut, wilaya (code inconnu),
-- existe (raison sociale déjà prise), inconnu (fournisseur à modifier introuvable), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_fournisseur_enregistrer(p_empreinte_jeton text, p_fournisseur bigint, p_raison_sociale text,
    p_contact_nom text, p_contact_fonction text, p_contact_telephone text, p_contact_email text, p_delai_livraison_jours integer, p_montage boolean,
    p_mode_vente text, p_statut text, p_wilayas text[], p_empreinte_code text)
RETURNS TABLE (statut text, fournisseur bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; v_id bigint := p_fournisseur;
        v_raison text := cloud_materiel_texte(p_raison_sociale); v_nom text := cloud_materiel_texte(p_contact_nom);
        v_fonction text := cloud_materiel_texte(p_contact_fonction);
        v_tel text := nullif(regexp_replace(coalesce(p_contact_telephone, ''), '[\s.-]', '', 'g'), '');
        v_email text := nullif(lower(btrim(coalesce(p_contact_email, ''))), '');
        v_wilayas text[] := ARRAY(SELECT DISTINCT x FROM unnest(coalesce(p_wilayas, '{}')) x WHERE x IS NOT NULL AND x <> '' ORDER BY x);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('materiel_fournisseur', 0));
    r := CASE WHEN v_raison IS NULL OR length(v_raison) NOT BETWEEN 2 AND 120 OR v_raison ~ '[<>[:cntrl:]]' THEN 'raison'
              WHEN v_nom IS NOT NULL AND (length(v_nom) NOT BETWEEN 2 AND 120 OR v_nom ~ '[<>[:cntrl:]]') THEN 'contact'
              WHEN v_fonction IS NOT NULL AND (length(v_fonction) NOT BETWEEN 2 AND 80 OR v_fonction ~ '[<>[:cntrl:]]') THEN 'contact'
              WHEN v_tel IS NOT NULL AND v_tel !~ '^\+?[0-9]{8,15}$' THEN 'telephone'
              WHEN v_email IS NOT NULL AND (length(v_email) > 254 OR v_email !~ '^[^@\s<>]+@[^@\s<>]+\.[^@\s<>]+$') THEN 'email'
              WHEN p_delai_livraison_jours IS NOT NULL AND p_delai_livraison_jours NOT BETWEEN 0 AND 365 THEN 'delai'
              WHEN p_mode_vente IS NULL OR p_mode_vente NOT IN ('revente', 'mise_en_relation') THEN 'mode'
              WHEN p_statut IS NULL OR p_statut NOT IN ('discussion', 'actif', 'arrete') THEN 'statut'
              WHEN EXISTS (SELECT 1 FROM unnest(v_wilayas) x WHERE NOT EXISTS (SELECT 1 FROM ref_wilaya w WHERE w.code = x)) THEN 'wilaya'
              WHEN p_fournisseur IS NOT NULL AND NOT EXISTS (SELECT 1 FROM materiel_fournisseur f WHERE f.id = p_fournisseur) THEN 'inconnu'
              WHEN EXISTS (SELECT 1 FROM materiel_fournisseur f WHERE lower(f.raison_sociale) = lower(v_raison) AND f.id IS DISTINCT FROM p_fournisseur) THEN 'existe' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_fournisseur', 'refus', 'enregistrer:' || r);
        RETURN QUERY SELECT r, NULL::bigint; RETURN;
    END IF;
    IF p_fournisseur IS NULL THEN
        INSERT INTO materiel_fournisseur (raison_sociale, contact_nom, contact_fonction, contact_telephone, contact_email, delai_livraison_jours,
                                          montage, mode_vente, statut, cree_par)
        VALUES (v_raison, v_nom, v_fonction, v_tel, v_email, p_delai_livraison_jours, coalesce(p_montage, false), p_mode_vente, p_statut, v.compte_id)
        RETURNING materiel_fournisseur.id INTO v_id;
    ELSE
        UPDATE materiel_fournisseur f SET raison_sociale = v_raison, contact_nom = v_nom, contact_fonction = v_fonction, contact_telephone = v_tel,
            contact_email = v_email, delai_livraison_jours = p_delai_livraison_jours, montage = coalesce(p_montage, false), mode_vente = p_mode_vente,
            statut = p_statut, modifie_le = now(), modifie_par = v.compte_id
        WHERE f.id = p_fournisseur;
    END IF;
    DELETE FROM materiel_fournisseur_wilaya w WHERE w.fournisseur_id = v_id AND NOT (w.wilaya_code = ANY (v_wilayas));
    INSERT INTO materiel_fournisseur_wilaya (fournisseur_id, wilaya_code) SELECT v_id, x FROM unnest(v_wilayas) x ON CONFLICT DO NOTHING;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_fournisseur', 'ok',
        CASE WHEN p_fournisseur IS NULL THEN 'cree:' ELSE 'modifie:' END || v_id);
    PERFORM cloud_journaliser(NULL, NULL, CASE WHEN p_fournisseur IS NULL THEN 'materiel_fournisseur_cree' ELSE 'materiel_fournisseur_modifie' END,
        format('fournisseur de matériel n° %s : statut %s, mode %s, %s wilaya(s)', v_id, p_statut, p_mode_vente, cardinality(v_wilayas)));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Notes de suivi d'un fournisseur, les plus récentes d'abord (50 au plus)
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_fournisseur_notes(p_empreinte_jeton text, p_fournisseur bigint)
RETURNS TABLE (le timestamptz, par text, texte text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT n.le, coalesce(c.nom, 'compte retiré'), n.texte
                 FROM materiel_fournisseur_note n LEFT JOIN compte_distant c ON c.id = n.compte_id
                 WHERE n.fournisseur_id = p_fournisseur ORDER BY n.id DESC LIMIT 50;
END $$;

-- Ajout d'une note de suivi (sans code). Statuts : ok, texte (3 à 500 caractères sur une ligne, sans balise), inconnu.
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_fournisseur_noter(p_empreinte_jeton text, p_fournisseur bigint, p_texte text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_texte text := cloud_materiel_texte(p_texte);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    r := CASE WHEN v_texte IS NULL OR length(v_texte) NOT BETWEEN 3 AND 500 OR v_texte ~ '[<>[:cntrl:]]' THEN 'texte'
              WHEN NOT EXISTS (SELECT 1 FROM materiel_fournisseur f WHERE f.id = p_fournisseur) THEN 'inconnu' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_fournisseur_note', 'refus', r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO materiel_fournisseur_note (fournisseur_id, compte_id, texte) VALUES (p_fournisseur, v.compte_id, v_texte);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_fournisseur_note', 'ok', 'fournisseur:' || p_fournisseur);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Fournisseurs proposés dans la fiche d'un article (tous sauf « arrêté », plus celui déjà choisi)
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_fournisseurs_choix(p_empreinte_jeton text)
RETURNS TABLE (id bigint, raison_sociale text, statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT f.id, f.raison_sociale, f.statut FROM materiel_fournisseur f ORDER BY lower(f.raison_sociale), f.id LIMIT 500;
END $$;

-- ---- 4. Catalogue ----
-- Liste filtrée (texte : marque ou modèle ; type ; fournisseur ; état : actif | inactif | essaye | non_essaye) et paginée
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_articles(p_empreinte_jeton text, p_texte text, p_type text, p_fournisseur bigint, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, type_materiel text, marque text, modele text, fournisseur_id bigint, fournisseur text, prix_achat numeric,
               marge_type text, marge_valeur numeric, prix_vente numeric, garantie_mois integer, essaye_le date, actif boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_motif text := cloud_ecran_motif_contient(p_texte);
        v_etat text := CASE WHEN p_etat IN ('actif', 'inactif', 'essaye', 'non_essaye') THEN p_etat END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_catalogue', 'ok', NULL);
    RETURN QUERY
        SELECT count(*) OVER (), a.id, a.type_materiel, a.marque, a.modele, a.fournisseur_id, f.raison_sociale, a.prix_achat, a.marge_type, a.marge_valeur,
               cloud_materiel_prix_vente(a.prix_achat, a.marge_type, a.marge_valeur), a.garantie_mois, a.essaye_le, a.actif
        FROM materiel_article a JOIN materiel_fournisseur f ON f.id = a.fournisseur_id
        WHERE (v_motif IS NULL OR a.marque ILIKE v_motif ESCAPE '\' OR a.modele ILIKE v_motif ESCAPE '\')
          AND (p_type IS NULL OR p_type = '' OR a.type_materiel = p_type)
          AND (p_fournisseur IS NULL OR a.fournisseur_id = p_fournisseur)
          AND (v_etat IS NULL OR (v_etat = 'actif' AND a.actif) OR (v_etat = 'inactif' AND NOT a.actif)
               OR (v_etat = 'essaye' AND a.essaye_le IS NOT NULL) OR (v_etat = 'non_essaye' AND a.essaye_le IS NULL))
        ORDER BY a.type_materiel, lower(a.marque), lower(a.modele), a.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Création (p_article NULL) ou modification. Statuts : ok, type, marque (1 à 60), modele (1 à 80), fournisseur (inconnu, ou « arrêté » pour un
-- nouvel article ou un changement de fournisseur), prix (0 à 9 999 999 999,99, deux décimales), marge (type inconnu, valeur négative, plus de
-- deux décimales, pourcentage au-dessus de 1 000), garantie (0 à 120 mois), essai (date future), existe, inconnu, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_article_enregistrer(p_empreinte_jeton text, p_article bigint, p_type text, p_marque text, p_modele text,
    p_fournisseur bigint, p_prix_achat numeric, p_marge_type text, p_marge_valeur numeric, p_garantie_mois integer, p_essaye_le date, p_actif boolean,
    p_empreinte_code text)
RETURNS TABLE (statut text, article bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; v_id bigint := p_article; v_marque text := cloud_materiel_texte(p_marque); v_modele text := cloud_materiel_texte(p_modele);
        v_ancien materiel_article;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('materiel_article', 0));
    SELECT * INTO v_ancien FROM materiel_article a WHERE a.id = p_article;
    r := CASE WHEN p_article IS NOT NULL AND v_ancien.id IS NULL THEN 'inconnu'
              WHEN p_type IS NULL OR p_type NOT IN ('ordinateur', 'imprimante_ticket', 'imprimante_etiquettes', 'scanner_douchette', 'tiroir_caisse',
                                                    'afficheur_client', 'onduleur', 'monnayeur', 'lecteur_carte') THEN 'type'
              WHEN v_marque IS NULL OR length(v_marque) > 60 OR v_marque ~ '[<>[:cntrl:]]' THEN 'marque'
              WHEN v_modele IS NULL OR length(v_modele) > 80 OR v_modele ~ '[<>[:cntrl:]]' THEN 'modele'
              WHEN p_fournisseur IS NULL OR NOT EXISTS (SELECT 1 FROM materiel_fournisseur f WHERE f.id = p_fournisseur) THEN 'fournisseur'
              WHEN p_fournisseur IS DISTINCT FROM v_ancien.fournisseur_id
                   AND EXISTS (SELECT 1 FROM materiel_fournisseur f WHERE f.id = p_fournisseur AND f.statut = 'arrete') THEN 'fournisseur'
              WHEN p_prix_achat IS NULL OR p_prix_achat < 0 OR p_prix_achat > 9999999999.99 OR p_prix_achat <> round(p_prix_achat, 2) THEN 'prix'
              WHEN p_marge_type IS NULL OR p_marge_type NOT IN ('montant', 'pourcentage') OR p_marge_valeur IS NULL OR p_marge_valeur < 0
                   OR p_marge_valeur > 9999999999.99 OR p_marge_valeur <> round(p_marge_valeur, 2)
                   OR (p_marge_type = 'pourcentage' AND p_marge_valeur > 1000) THEN 'marge'
              WHEN p_garantie_mois IS NULL OR p_garantie_mois NOT BETWEEN 0 AND 120 THEN 'garantie'
              WHEN p_essaye_le IS NOT NULL AND p_essaye_le > (now() AT TIME ZONE 'Africa/Algiers')::date THEN 'essai'
              WHEN EXISTS (SELECT 1 FROM materiel_article a WHERE a.fournisseur_id = p_fournisseur AND a.type_materiel = p_type
                           AND lower(a.marque) = lower(v_marque) AND lower(a.modele) = lower(v_modele) AND a.id IS DISTINCT FROM p_article) THEN 'existe' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_article', 'refus', 'enregistrer:' || r);
        RETURN QUERY SELECT r, NULL::bigint; RETURN;
    END IF;
    IF p_article IS NULL THEN
        INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois, essaye_le, actif, cree_par)
        VALUES (p_type, v_marque, v_modele, p_fournisseur, p_prix_achat, p_marge_type, p_marge_valeur, p_garantie_mois, p_essaye_le, coalesce(p_actif, true), v.compte_id)
        RETURNING materiel_article.id INTO v_id;
    ELSE
        UPDATE materiel_article a SET type_materiel = p_type, marque = v_marque, modele = v_modele, fournisseur_id = p_fournisseur, prix_achat = p_prix_achat,
            marge_type = p_marge_type, marge_valeur = p_marge_valeur, garantie_mois = p_garantie_mois, essaye_le = p_essaye_le,
            actif = coalesce(p_actif, true), modifie_le = now(), modifie_par = v.compte_id
        WHERE a.id = p_article;
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_article', 'ok', CASE WHEN p_article IS NULL THEN 'cree:' ELSE 'modifie:' END || v_id);
    -- Journal de sécurité : jamais un prix ni une marge, seulement le fait qu'ils ont changé
    PERFORM cloud_journaliser(NULL, NULL, CASE WHEN p_article IS NULL THEN 'materiel_article_cree' ELSE 'materiel_article_modifie' END,
        format('article du catalogue de matériel n° %s (%s)%s', v_id, p_type,
               CASE WHEN p_article IS NOT NULL AND (v_ancien.prix_achat, v_ancien.marge_type, v_ancien.marge_valeur) IS DISTINCT FROM (p_prix_achat, p_marge_type, p_marge_valeur)
                    THEN ' : prix d''achat ou marge modifié' ELSE '' END));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Articles actifs proposés dans une formule : désignation et prix de vente seulement (ni prix d'achat ni marge)
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_articles_choix(p_empreinte_jeton text)
RETURNS TABLE (id bigint, type_materiel text, marque text, modele text, prix_vente numeric)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT a.id, a.type_materiel, a.marque, a.modele, cloud_materiel_prix_vente(a.prix_achat, a.marge_type, a.marge_valeur)
                 FROM materiel_article a WHERE a.actif ORDER BY a.type_materiel, lower(a.marque), lower(a.modele), a.id LIMIT 500;
END $$;

-- ---- 5. Formules ----
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_formules(p_empreinte_jeton text, p_type text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, type_formule text, libelle text, active boolean, nb_articles bigint, prix_achat_total numeric, prix_vente_total numeric)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_type text := CASE WHEN p_type IN ('poste_caisse', 'poste_gestion', 'serveur') THEN p_type END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_formules', 'ok', NULL);
    RETURN QUERY
        SELECT count(*) OVER (), m.id, m.type_formule, m.libelle, m.active, coalesce(s.nb, 0), coalesce(s.achat, 0), coalesce(s.vente, 0)
        FROM materiel_formule m
        LEFT JOIN LATERAL (SELECT sum(l.quantite)::bigint AS nb, sum(l.quantite * a.prix_achat) AS achat,
                                  sum(l.quantite * cloud_materiel_prix_vente(a.prix_achat, a.marge_type, a.marge_valeur)) AS vente
                           FROM materiel_formule_ligne l JOIN materiel_article a ON a.id = l.article_id WHERE l.formule_id = m.id) s ON true
        WHERE v_type IS NULL OR m.type_formule = v_type
        ORDER BY m.type_formule, lower(m.libelle), m.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Lignes d'une formule : article, quantité, prix de vente unitaire et de la ligne ; article_actif faux : article retiré du catalogue depuis
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_formule_lignes(p_empreinte_jeton text, p_formule bigint)
RETURNS TABLE (article_id bigint, type_materiel text, marque text, modele text, quantite integer, prix_vente numeric, prix_vente_ligne numeric, article_actif boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT a.id, a.type_materiel, a.marque, a.modele, l.quantite, cloud_materiel_prix_vente(a.prix_achat, a.marge_type, a.marge_valeur),
                        l.quantite * cloud_materiel_prix_vente(a.prix_achat, a.marge_type, a.marge_valeur), a.actif
                 FROM materiel_formule_ligne l JOIN materiel_article a ON a.id = l.article_id
                 WHERE l.formule_id = p_formule ORDER BY a.type_materiel, lower(a.marque), lower(a.modele), a.id;
END $$;

-- Création (p_formule NULL) ou modification. Statuts : ok, type, libelle (2 à 80 caractères, sans balise), existe, inconnu, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_formule_enregistrer(p_empreinte_jeton text, p_formule bigint, p_type text, p_libelle text, p_active boolean,
    p_empreinte_code text)
RETURNS TABLE (statut text, formule bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; v_id bigint := p_formule; v_libelle text := cloud_materiel_texte(p_libelle);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('materiel_formule', 0));
    r := CASE WHEN p_formule IS NOT NULL AND NOT EXISTS (SELECT 1 FROM materiel_formule m WHERE m.id = p_formule) THEN 'inconnu'
              WHEN p_type IS NULL OR p_type NOT IN ('poste_caisse', 'poste_gestion', 'serveur') THEN 'type'
              WHEN v_libelle IS NULL OR length(v_libelle) NOT BETWEEN 2 AND 80 OR v_libelle ~ '[<>[:cntrl:]]' THEN 'libelle'
              WHEN EXISTS (SELECT 1 FROM materiel_formule m WHERE lower(m.libelle) = lower(v_libelle) AND m.id IS DISTINCT FROM p_formule) THEN 'existe' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_formule', 'refus', 'enregistrer:' || r);
        RETURN QUERY SELECT r, NULL::bigint; RETURN;
    END IF;
    IF p_formule IS NULL THEN
        INSERT INTO materiel_formule (type_formule, libelle, active, cree_par) VALUES (p_type, v_libelle, coalesce(p_active, true), v.compte_id)
        RETURNING materiel_formule.id INTO v_id;
    ELSE
        UPDATE materiel_formule m SET type_formule = p_type, libelle = v_libelle, active = coalesce(p_active, true), modifie_le = now(), modifie_par = v.compte_id
        WHERE m.id = p_formule;
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_formule', 'ok', CASE WHEN p_formule IS NULL THEN 'cree:' ELSE 'modifie:' END || v_id);
    PERFORM cloud_journaliser(NULL, NULL, CASE WHEN p_formule IS NULL THEN 'materiel_formule_cree' ELSE 'materiel_formule_modifiee' END,
        format('formule de matériel n° %s (%s)', v_id, p_type));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Ligne d'une formule : quantité de 1 à 20 (ajout ou remplacement), 0 = retirer la ligne. Statuts : ok, quantite, inconnu (formule), article
-- (inconnu, ou retiré du catalogue pour un ajout), absent (retrait d'une ligne qui n'existe pas), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_formule_ligne(p_empreinte_jeton text, p_formule bigint, p_article bigint, p_quantite integer, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_presente boolean;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('materiel_formule', 0));
    v_presente := EXISTS (SELECT 1 FROM materiel_formule_ligne l WHERE l.formule_id = p_formule AND l.article_id = p_article);
    r := CASE WHEN p_quantite IS NULL OR p_quantite NOT BETWEEN 0 AND 20 THEN 'quantite'
              WHEN NOT EXISTS (SELECT 1 FROM materiel_formule m WHERE m.id = p_formule) THEN 'inconnu'
              WHEN NOT EXISTS (SELECT 1 FROM materiel_article a WHERE a.id = p_article) THEN 'article'
              WHEN p_quantite = 0 AND NOT v_presente THEN 'absent'
              WHEN p_quantite > 0 AND NOT v_presente AND NOT (SELECT a.actif FROM materiel_article a WHERE a.id = p_article) THEN 'article' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_formule', 'refus', 'ligne:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    IF p_quantite = 0 THEN
        DELETE FROM materiel_formule_ligne l WHERE l.formule_id = p_formule AND l.article_id = p_article;
    ELSE
        INSERT INTO materiel_formule_ligne (formule_id, article_id, quantite) VALUES (p_formule, p_article, p_quantite)
        ON CONFLICT (formule_id, article_id) DO UPDATE SET quantite = EXCLUDED.quantite;
    END IF;
    UPDATE materiel_formule m SET modifie_le = now(), modifie_par = v.compte_id WHERE m.id = p_formule;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_formule', 'ok',
        CASE WHEN p_quantite = 0 THEN 'ligne-retiree:' ELSE 'ligne:' END || p_formule || '.' || p_article);
    PERFORM cloud_journaliser(NULL, NULL, 'materiel_formule_modifiee',
        format('formule de matériel n° %s : article n° %s %s', p_formule, p_article, CASE WHEN p_quantite = 0 THEN 'retiré' ELSE 'en quantité ' || p_quantite END));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 6. Droits : rien pour PUBLIC ; fonctions internes à personne ; écrans seulement pour cloud_ecran_materiel_* ----
REVOKE ALL ON FUNCTION cloud_materiel_note_ajout_seul(), cloud_materiel_prix_vente(numeric, text, numeric), cloud_materiel_texte(text) FROM PUBLIC;
DO $droits_fonctions$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_materiel\_%' LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_ecran_materiel_fournisseur_enregistrer(text, bigint, text, text, text, text, text, integer, boolean, text, text, text[], text) IS
    'Service matériel (script 102) : création ou modification d''un fournisseur et de ses wilayas couvertes ; éditeur, contrôles avant le code de confirmation, journalisée sans le contact.';
COMMENT ON FUNCTION cloud_ecran_materiel_article_enregistrer(text, bigint, text, text, text, bigint, numeric, text, numeric, integer, date, boolean, text) IS
    'Service matériel (script 102) : création ou modification d''un article du catalogue ; éditeur, contrôles avant le code de confirmation, journalisée sans prix ni marge.';
COMMENT ON FUNCTION cloud_ecran_materiel_formule_ligne(text, bigint, bigint, integer, text) IS
    'Service matériel (script 102) : ligne d''une formule (quantité 1 à 20 ; 0 = retirer) ; éditeur, code de confirmation.';
COMMENT ON FUNCTION cloud_materiel_prix_vente(numeric, text, numeric) IS
    'Service matériel (script 102) : prix de vente calculé (prix d''achat + marge en montant, ou majoré du pourcentage), deux décimales ; interne.';
