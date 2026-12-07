-- =====================================================================
-- 103 -- Service matériel et installation, lot 2 : commandes des officines (écrans de l'ÉDITEUR)
--   (étude docs/service-materiel-etude.md, « go plan lot 2 » du titulaire du 2026-12-07 : références des pièces seulement, étapes en ordre
--   strict, envoi du devis seulement suivi.)
--   Tables (données du central seulement ; aucun droit direct, lues et écrites par les seules fonctions ci-dessous) :
--     * materiel_commande        : devis puis commande d'une officine ; numéro D-AAAA-NNNN ; mode de vente (revente | mise_en_relation) ; date de
--                                  validité du devis ; étape (brouillon | envoye | accepte | paye | commande | livre | installe | annule) et la
--                                  date de chacune ; règlement comptant unique (mode, date) ; installation (qui monte, date prévue) ;
--     * materiel_commande_ligne  : articles du devis ; désignation, fournisseur, prix d'achat, marge et garantie COPIÉS du catalogue à l'ajout
--                                  (un changement du catalogue ne modifie plus le devis) ; marge ajustable ligne par ligne, jusqu'à zéro ;
--                                  le prix de vente n'est pas enregistré : cloud_materiel_prix_vente (script 102) ;
--     * materiel_commande_piece  : pièces SUIVIES, non produites (type, numéro, date, montant) ; revente : facture au pharmacien, facture
--                                  d'achat du fournisseur ; mise en relation : facture du fournisseur au pharmacien (référence), facture de
--                                  marge, reversement (dû | reçu). Aucun fichier joint.
--   Étapes en ordre strict : brouillon → envoyé → accepté → payé → commandé au fournisseur → livré → installé ; annulation possible avant la
--   livraison, avec son motif. Lignes, mode et validité modifiables tant que le devis n'est pas accepté. Chaque date d'étape : ni dans le
--   futur, ni avant celle de l'étape précédente.
--   Montants en DA, numeric(12,2), sans mention de taxe (point ouvert du comptable).
--   Fonctions cloud_ecran_matcommande_* : session de l'ÉDITEUR exigée, droit aux écrans seulement, jamais PUBLIC. Contrôles de forme AVANT le
--   code de confirmation ; code exigé pour toute écriture. Journal des accès à chaque décision et chaque refus ; journal de sécurité aux
--   créations, changements d'étape et annulations, sans aucun prix.
--   Retour : retour/103_materiel_commandes_retour.sql (données perdues). Prérequis : 102. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.materiel_article') IS NULL OR to_regprocedure('public.cloud_materiel_prix_vente(numeric,text,numeric)') IS NULL
       OR to_regclass('public.officine') IS NULL THEN
        RAISE EXCEPTION 'Script 102 exigé avant 103. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Tables ----
CREATE TABLE IF NOT EXISTS materiel_commande (
    id                     bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    numero                 text        NOT NULL CONSTRAINT ck_materiel_commande_numero CHECK (numero ~ '^D-[0-9]{4}-[0-9]{4,6}$'),
    officine_id            uuid        NOT NULL REFERENCES officine (id),
    mode_vente             text        NOT NULL CONSTRAINT ck_materiel_commande_mode CHECK (mode_vente IN ('revente', 'mise_en_relation')),
    valide_jusqu_au        date        NOT NULL,
    etape                  text        NOT NULL DEFAULT 'brouillon' CONSTRAINT ck_materiel_commande_etape
                                           CHECK (etape IN ('brouillon', 'envoye', 'accepte', 'paye', 'commande', 'livre', 'installe', 'annule')),
    envoye_le              date,
    accepte_le             date,
    paye_le                date,
    reglement_mode         text        CONSTRAINT ck_materiel_commande_reglement CHECK (reglement_mode IN ('especes', 'cheque', 'virement')),
    commande_le            date,
    livre_le               date,
    installe_le            date,
    monteur                text        CONSTRAINT ck_materiel_commande_monteur CHECK (monteur IN ('fournisseur', 'technicien')),
    installation_prevue_le date,
    annule_le              timestamptz,
    annule_motif           text        CONSTRAINT ck_materiel_commande_annule_motif CHECK (length(annule_motif) BETWEEN 3 AND 300),
    cree_le                timestamptz NOT NULL DEFAULT now(),
    cree_par               uuid        REFERENCES compte_distant (id),
    modifie_le             timestamptz,
    modifie_par            uuid        REFERENCES compte_distant (id),
    CONSTRAINT ck_materiel_commande_paye CHECK ((paye_le IS NULL) = (reglement_mode IS NULL)),
    CONSTRAINT ck_materiel_commande_annule CHECK ((etape = 'annule') = (annule_le IS NOT NULL) AND (annule_le IS NULL) = (annule_motif IS NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_materiel_commande_numero ON materiel_commande (numero);
CREATE INDEX IF NOT EXISTS ix_materiel_commande_officine ON materiel_commande (officine_id, id DESC);
COMMENT ON TABLE materiel_commande IS 'Service matériel (script 103) : devis puis commande de matériel d''une officine, étapes en ordre strict, règlement comptant unique ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS materiel_commande_ligne (
    id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    commande_id    bigint        NOT NULL REFERENCES materiel_commande (id) ON DELETE CASCADE,
    article_id     bigint        NOT NULL REFERENCES materiel_article (id),
    fournisseur_id bigint        NOT NULL REFERENCES materiel_fournisseur (id),
    designation    text          NOT NULL CONSTRAINT ck_materiel_commande_ligne_designation CHECK (length(designation) BETWEEN 1 AND 200),
    quantite       integer       NOT NULL CONSTRAINT ck_materiel_commande_ligne_quantite CHECK (quantite BETWEEN 1 AND 99),
    prix_achat     numeric(12,2) NOT NULL CONSTRAINT ck_materiel_commande_ligne_prix_achat CHECK (prix_achat >= 0),
    marge_type     text          NOT NULL CONSTRAINT ck_materiel_commande_ligne_marge_type CHECK (marge_type IN ('montant', 'pourcentage')),
    marge_valeur   numeric(12,2) NOT NULL CONSTRAINT ck_materiel_commande_ligne_marge_valeur CHECK (marge_valeur >= 0 AND (marge_type = 'montant' OR marge_valeur <= 1000)),
    garantie_mois  integer       NOT NULL DEFAULT 0 CONSTRAINT ck_materiel_commande_ligne_garantie CHECK (garantie_mois BETWEEN 0 AND 120),
    CONSTRAINT ux_materiel_commande_ligne_article UNIQUE (commande_id, article_id)
);
COMMENT ON TABLE materiel_commande_ligne IS 'Service matériel (script 103) : lignes d''un devis ; désignation, prix d''achat, marge et garantie copiés du catalogue à l''ajout ; le prix de vente est calculé ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS materiel_commande_piece (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    commande_id bigint        NOT NULL REFERENCES materiel_commande (id) ON DELETE CASCADE,
    type_piece  text          NOT NULL CONSTRAINT ck_materiel_commande_piece_type
                                  CHECK (type_piece IN ('facture_pharmacien', 'facture_achat', 'facture_fournisseur', 'facture_marge', 'reversement')),
    numero      text          NOT NULL CONSTRAINT ck_materiel_commande_piece_numero CHECK (length(numero) BETWEEN 1 AND 60),
    date_piece  date          NOT NULL,
    montant     numeric(12,2) NOT NULL CONSTRAINT ck_materiel_commande_piece_montant CHECK (montant >= 0),
    etat        text          CONSTRAINT ck_materiel_commande_piece_etat CHECK (etat IN ('du', 'recu')),
    cree_le     timestamptz   NOT NULL DEFAULT now(),
    cree_par    uuid          REFERENCES compte_distant (id),
    modifie_le  timestamptz,
    modifie_par uuid          REFERENCES compte_distant (id),
    CONSTRAINT ck_materiel_commande_piece_reversement CHECK ((type_piece = 'reversement') = (etat IS NOT NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_materiel_commande_piece_numero ON materiel_commande_piece (commande_id, type_piece, lower(numero));
COMMENT ON TABLE materiel_commande_piece IS 'Service matériel (script 103) : pièces suivies d''une commande (référence, date, montant ; reversement dû ou reçu), jamais produites ni jointes ; aucun droit direct.';

DO $droits$
DECLARE t text; r text;
BEGIN
    FOREACH t IN ARRAY ARRAY['materiel_commande', 'materiel_commande_ligne', 'materiel_commande_piece'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', t);
        EXECUTE format('REVOKE ALL ON SEQUENCE %I FROM PUBLIC', t || '_id_seq');
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
                EXECUTE format('REVOKE ALL ON %I FROM %I', t, r);
                EXECUTE format('REVOKE ALL ON SEQUENCE %I FROM %I', t || '_id_seq', r);
            END IF;
        END LOOP;
    END LOOP;
END $droits$;

-- ---- 2. Fonction interne (jamais accordée) ----
-- Date de l'étape en cours d'une commande : aucune date d'étape suivante ne peut la précéder
CREATE OR REPLACE FUNCTION cloud_materiel_commande_date_etape(p_commande bigint) RETURNS date
LANGUAGE sql STABLE SET search_path = public, pg_temp AS $$
    SELECT CASE c.etape WHEN 'envoye' THEN c.envoye_le WHEN 'accepte' THEN c.accepte_le WHEN 'paye' THEN c.paye_le WHEN 'commande' THEN c.commande_le
                        WHEN 'livre' THEN c.livre_le WHEN 'installe' THEN c.installe_le ELSE c.cree_le::date END
    FROM materiel_commande c WHERE c.id = p_commande
$$;

-- ---- 3. Lectures ----
-- Liste filtrée (texte : numéro ou officine ; étape ; mode) et paginée, la plus récente d'abord
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_liste(p_empreinte_jeton text, p_texte text, p_etape text, p_mode text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, numero text, officine text, mode_vente text, etape text, valide_jusqu_au date, nb_lignes bigint,
               total_achat numeric, total_vente numeric, cree_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_motif text := cloud_ecran_motif_contient(p_texte);
        v_etape text := CASE WHEN p_etape IN ('brouillon', 'envoye', 'accepte', 'paye', 'commande', 'livre', 'installe', 'annule') THEN p_etape END;
        v_mode text := CASE WHEN p_mode IN ('revente', 'mise_en_relation') THEN p_mode END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), c.id, c.numero, o.libelle, c.mode_vente, c.etape, c.valide_jusqu_au,
               (SELECT count(*) FROM materiel_commande_ligne l WHERE l.commande_id = c.id),
               (SELECT coalesce(sum(l.quantite * l.prix_achat), 0) FROM materiel_commande_ligne l WHERE l.commande_id = c.id),
               (SELECT coalesce(sum(l.quantite * cloud_materiel_prix_vente(l.prix_achat, l.marge_type, l.marge_valeur)), 0)
                FROM materiel_commande_ligne l WHERE l.commande_id = c.id),
               c.cree_le
        FROM materiel_commande c JOIN officine o ON o.id = c.officine_id
        WHERE (v_motif IS NULL OR c.numero ILIKE v_motif ESCAPE '\' OR o.libelle ILIKE v_motif ESCAPE '\')
          AND (v_etape IS NULL OR c.etape = v_etape)
          AND (v_mode IS NULL OR c.mode_vente = v_mode)
        ORDER BY c.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Fiche d'une commande, avec ses totaux
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_fiche(p_empreinte_jeton text, p_commande bigint)
RETURNS TABLE (id bigint, numero text, officine text, mode_vente text, valide_jusqu_au date, etape text, envoye_le date, accepte_le date, paye_le date,
               reglement_mode text, commande_le date, livre_le date, installe_le date, monteur text, installation_prevue_le date,
               annule_le timestamptz, annule_motif text, nb_lignes bigint, total_achat numeric, total_vente numeric, cree_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_commande_fiche', 'ok', 'commande:' || coalesce(p_commande, 0));
    RETURN QUERY
        SELECT c.id, c.numero, o.libelle, c.mode_vente, c.valide_jusqu_au, c.etape, c.envoye_le, c.accepte_le, c.paye_le, c.reglement_mode,
               c.commande_le, c.livre_le, c.installe_le, c.monteur, c.installation_prevue_le, c.annule_le, c.annule_motif,
               (SELECT count(*) FROM materiel_commande_ligne l WHERE l.commande_id = c.id),
               (SELECT coalesce(sum(l.quantite * l.prix_achat), 0) FROM materiel_commande_ligne l WHERE l.commande_id = c.id),
               (SELECT coalesce(sum(l.quantite * cloud_materiel_prix_vente(l.prix_achat, l.marge_type, l.marge_valeur)), 0)
                FROM materiel_commande_ligne l WHERE l.commande_id = c.id),
               c.cree_le
        FROM materiel_commande c JOIN officine o ON o.id = c.officine_id WHERE c.id = p_commande;
END $$;

-- Lignes d'une commande (prix copiés à l'ajout ; prix de vente calculé)
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_lignes(p_empreinte_jeton text, p_commande bigint)
RETURNS TABLE (article_id bigint, designation text, fournisseur text, quantite integer, prix_achat numeric, marge_type text, marge_valeur numeric,
               prix_vente numeric, total_vente numeric, garantie_mois integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT l.article_id, l.designation, f.raison_sociale, l.quantite, l.prix_achat, l.marge_type, l.marge_valeur,
               cloud_materiel_prix_vente(l.prix_achat, l.marge_type, l.marge_valeur),
               l.quantite * cloud_materiel_prix_vente(l.prix_achat, l.marge_type, l.marge_valeur), l.garantie_mois
        FROM materiel_commande_ligne l JOIN materiel_fournisseur f ON f.id = l.fournisseur_id
        WHERE l.commande_id = p_commande ORDER BY l.id;
END $$;

-- Pièces suivies d'une commande
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_pieces(p_empreinte_jeton text, p_commande bigint)
RETURNS TABLE (id bigint, type_piece text, numero text, date_piece date, montant numeric, etat text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT p.id, p.type_piece, p.numero, p.date_piece, p.montant, p.etat
                 FROM materiel_commande_piece p WHERE p.commande_id = p_commande ORDER BY p.date_piece, p.id;
END $$;

-- Officines proposées à la création d'un devis : non résiliées, filtrées par leur libellé (20 au plus ; texte vide : aucune)
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_officines(p_empreinte_jeton text, p_texte text)
RETURNS TABLE (id uuid, libelle text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_motif text := cloud_ecran_motif_contient(p_texte);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF v_motif IS NULL THEN RETURN; END IF;
    RETURN QUERY SELECT o.id, o.libelle FROM officine o
                 WHERE o.resiliee_le IS NULL AND o.libelle ILIKE v_motif ESCAPE '\' ORDER BY lower(o.libelle), o.id LIMIT 20;
END $$;

-- ---- 4. Écritures ----
-- Création d'un devis (brouillon). Statuts : ok, officine (inconnue ou résiliée), mode, validite (date absente, passée ou à plus d'un an),
-- puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_creer(p_empreinte_jeton text, p_officine uuid, p_mode_vente text, p_valide_jusqu_au date,
    p_empreinte_code text)
RETURNS TABLE (statut text, commande bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; v_id bigint; v_annee text := to_char(current_date, 'YYYY'); v_rang int;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('materiel_commande', 0));
    r := CASE WHEN p_officine IS NULL OR NOT EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NULL) THEN 'officine'
              WHEN p_mode_vente IS NULL OR p_mode_vente NOT IN ('revente', 'mise_en_relation') THEN 'mode'
              WHEN p_valide_jusqu_au IS NULL OR p_valide_jusqu_au < current_date OR p_valide_jusqu_au > current_date + 366 THEN 'validite' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_commande', 'refus', 'creer:' || r);
        RETURN QUERY SELECT r, NULL::bigint; RETURN;
    END IF;
    SELECT coalesce(max(substring(c.numero FROM 8)::int), 0) + 1 INTO v_rang FROM materiel_commande c WHERE c.numero LIKE 'D-' || v_annee || '-%';
    INSERT INTO materiel_commande (numero, officine_id, mode_vente, valide_jusqu_au, cree_par)
    VALUES ('D-' || v_annee || '-' || lpad(v_rang::text, 4, '0'), p_officine, p_mode_vente, p_valide_jusqu_au, v.compte_id)
    RETURNING materiel_commande.id INTO v_id;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'materiel_commande', 'ok', 'cree:' || v_id);
    PERFORM cloud_journaliser(p_officine, NULL, 'materiel_commande_creee', format('devis de matériel n° %s créé, mode %s', v_id, p_mode_vente));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Mode de vente et validité d'un devis pas encore accepté. Statuts : ok, inconnu, fige (devis accepté ou annulé), mode, validite, puis le code.
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_entete(p_empreinte_jeton text, p_commande bigint, p_mode_vente text, p_valide_jusqu_au date,
    p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; c record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT m.id, m.etape, m.officine_id INTO c FROM materiel_commande m WHERE m.id = p_commande FOR UPDATE;
    r := CASE WHEN c.id IS NULL THEN 'inconnu'
              WHEN c.etape NOT IN ('brouillon', 'envoye') THEN 'fige'
              WHEN p_mode_vente IS NULL OR p_mode_vente NOT IN ('revente', 'mise_en_relation') THEN 'mode'
              WHEN p_valide_jusqu_au IS NULL OR p_valide_jusqu_au < current_date OR p_valide_jusqu_au > current_date + 366 THEN 'validite' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_commande', 'refus', 'entete:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_commande m SET mode_vente = p_mode_vente, valide_jusqu_au = p_valide_jusqu_au, modifie_le = now(), modifie_par = v.compte_id
    WHERE m.id = p_commande;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, c.officine_id, 'materiel_commande', 'ok', 'entete:' || p_commande);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Ligne d'un devis pas encore accepté : ajout d'un article du catalogue (prix, marge et garantie copiés), changement de la quantité ou de la
-- marge, retrait (quantité 0). Marge absente : celle du catalogue à l'ajout, inchangée ensuite. Statuts : ok, inconnu, fige, article (inconnu, ou
-- retiré du catalogue pour un ajout), quantite (0 à 99), marge (type inconnu, valeur négative, pourcentage au-delà de 1 000), absent (retrait
-- d'une ligne qui n'existe pas), puis le code.
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_ligne(p_empreinte_jeton text, p_commande bigint, p_article bigint, p_quantite integer,
    p_marge_type text, p_marge_valeur numeric, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; c record; a record; v_existe boolean;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT m.id, m.etape, m.officine_id INTO c FROM materiel_commande m WHERE m.id = p_commande FOR UPDATE;
    SELECT x.id, x.actif, x.fournisseur_id, x.type_materiel, x.marque, x.modele, x.prix_achat, x.marge_type, x.marge_valeur, x.garantie_mois
    INTO a FROM materiel_article x WHERE x.id = p_article;
    v_existe := EXISTS (SELECT 1 FROM materiel_commande_ligne l WHERE l.commande_id = p_commande AND l.article_id = p_article);
    r := CASE WHEN c.id IS NULL THEN 'inconnu'
              WHEN c.etape NOT IN ('brouillon', 'envoye') THEN 'fige'
              WHEN a.id IS NULL OR (NOT v_existe AND NOT a.actif) THEN 'article'
              WHEN p_quantite IS NULL OR p_quantite NOT BETWEEN 0 AND 99 THEN 'quantite'
              WHEN p_quantite = 0 AND NOT v_existe THEN 'absent'
              WHEN (p_marge_type IS NULL) <> (p_marge_valeur IS NULL) THEN 'marge'
              WHEN p_marge_type IS NOT NULL AND (p_marge_type NOT IN ('montant', 'pourcentage') OR p_marge_valeur < 0 OR p_marge_valeur > 9999999999.99
                   OR (p_marge_type = 'pourcentage' AND p_marge_valeur > 1000)) THEN 'marge' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_commande', 'refus', 'ligne:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    IF p_quantite = 0 THEN
        DELETE FROM materiel_commande_ligne l WHERE l.commande_id = p_commande AND l.article_id = p_article;
    ELSIF v_existe THEN
        UPDATE materiel_commande_ligne l SET quantite = p_quantite, marge_type = coalesce(p_marge_type, l.marge_type),
            marge_valeur = coalesce(p_marge_valeur, l.marge_valeur)
        WHERE l.commande_id = p_commande AND l.article_id = p_article;
    ELSE
        INSERT INTO materiel_commande_ligne (commande_id, article_id, fournisseur_id, designation, quantite, prix_achat, marge_type, marge_valeur, garantie_mois)
        VALUES (p_commande, p_article, a.fournisseur_id, left(a.marque || ' ' || a.modele, 200), p_quantite, a.prix_achat,
                coalesce(p_marge_type, a.marge_type), coalesce(p_marge_valeur, a.marge_valeur), a.garantie_mois);
    END IF;
    UPDATE materiel_commande m SET modifie_le = now(), modifie_par = v.compte_id WHERE m.id = p_commande;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, c.officine_id, 'materiel_commande', 'ok',
        CASE WHEN p_quantite = 0 THEN 'ligne-retiree:' ELSE 'ligne:' END || p_commande || '.' || p_article);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Formule dépliée dans un devis pas encore accepté : une ligne par article de la formule (quantité ajoutée à la ligne si elle existe déjà),
-- aux prix du catalogue du moment. Statuts : ok, inconnu, fige, formule (inconnue, retirée, vide, ou un de ses articles est retiré du
-- catalogue), quantite (une ligne dépasserait 99), puis le code.
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_formule(p_empreinte_jeton text, p_commande bigint, p_formule bigint, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; c record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT m.id, m.etape, m.officine_id INTO c FROM materiel_commande m WHERE m.id = p_commande FOR UPDATE;
    r := CASE WHEN c.id IS NULL THEN 'inconnu'
              WHEN c.etape NOT IN ('brouillon', 'envoye') THEN 'fige'
              WHEN NOT EXISTS (SELECT 1 FROM materiel_formule f WHERE f.id = p_formule AND f.active)
                   OR NOT EXISTS (SELECT 1 FROM materiel_formule_ligne fl WHERE fl.formule_id = p_formule)
                   OR EXISTS (SELECT 1 FROM materiel_formule_ligne fl JOIN materiel_article x ON x.id = fl.article_id
                              WHERE fl.formule_id = p_formule AND NOT x.actif) THEN 'formule'
              WHEN EXISTS (SELECT 1 FROM materiel_formule_ligne fl JOIN materiel_commande_ligne l ON l.commande_id = p_commande AND l.article_id = fl.article_id
                           WHERE fl.formule_id = p_formule AND l.quantite + fl.quantite > 99) THEN 'quantite' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_commande', 'refus', 'formule:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO materiel_commande_ligne (commande_id, article_id, fournisseur_id, designation, quantite, prix_achat, marge_type, marge_valeur, garantie_mois)
    SELECT p_commande, x.id, x.fournisseur_id, left(x.marque || ' ' || x.modele, 200), fl.quantite, x.prix_achat, x.marge_type, x.marge_valeur, x.garantie_mois
    FROM materiel_formule_ligne fl JOIN materiel_article x ON x.id = fl.article_id WHERE fl.formule_id = p_formule
    ON CONFLICT ON CONSTRAINT ux_materiel_commande_ligne_article DO UPDATE SET quantite = materiel_commande_ligne.quantite + EXCLUDED.quantite;
    UPDATE materiel_commande m SET modifie_le = now(), modifie_par = v.compte_id WHERE m.id = p_commande;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, c.officine_id, 'materiel_commande', 'ok', 'formule:' || p_commande || '.' || p_formule);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Installation : qui monte et date prévue, tant que la commande n'est ni installée ni annulée. Statuts : ok, inconnu, fige, monteur, date
-- (date prévue à plus de deux ans, ou avant la création du devis), puis le code.
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_installation(p_empreinte_jeton text, p_commande bigint, p_monteur text, p_prevue_le date,
    p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; c record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT m.id, m.etape, m.officine_id, m.cree_le INTO c FROM materiel_commande m WHERE m.id = p_commande FOR UPDATE;
    r := CASE WHEN c.id IS NULL THEN 'inconnu'
              WHEN c.etape IN ('installe', 'annule') THEN 'fige'
              WHEN p_monteur IS NULL OR p_monteur NOT IN ('fournisseur', 'technicien') THEN 'monteur'
              WHEN p_prevue_le IS NOT NULL AND (p_prevue_le < c.cree_le::date OR p_prevue_le > current_date + 731) THEN 'date' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_commande', 'refus', 'installation:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_commande m SET monteur = p_monteur, installation_prevue_le = p_prevue_le, modifie_le = now(), modifie_par = v.compte_id
    WHERE m.id = p_commande;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, c.officine_id, 'materiel_commande', 'ok', 'installation:' || p_commande);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Passage à l'étape suivante, en ordre strict. p_etape : l'étape visée (envoye, accepte, paye, commande, livre, installe).
-- Statuts : ok, inconnu, etape (ce n'est pas l'étape suivante, ou étape inconnue), date (absente, future, ou avant l'étape précédente),
-- vide (devis sans ligne : envoi refusé), perime (acceptation après la date de validité), reglement (mode de règlement absent ou inconnu,
-- pour « paye »), monteur (qui monte n'est pas renseigné, pour « installe »), puis le code.
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_avancer(p_empreinte_jeton text, p_commande bigint, p_etape text, p_date date,
    p_reglement_mode text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; c record; v_suivante text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT m.id, m.etape, m.officine_id, m.valide_jusqu_au, m.monteur INTO c FROM materiel_commande m WHERE m.id = p_commande FOR UPDATE;
    v_suivante := CASE c.etape WHEN 'brouillon' THEN 'envoye' WHEN 'envoye' THEN 'accepte' WHEN 'accepte' THEN 'paye' WHEN 'paye' THEN 'commande'
                               WHEN 'commande' THEN 'livre' WHEN 'livre' THEN 'installe' END;
    r := CASE WHEN c.id IS NULL THEN 'inconnu'
              WHEN v_suivante IS NULL OR p_etape IS DISTINCT FROM v_suivante THEN 'etape'
              WHEN p_date IS NULL OR p_date > current_date OR p_date < cloud_materiel_commande_date_etape(p_commande) THEN 'date'
              WHEN p_etape = 'envoye' AND NOT EXISTS (SELECT 1 FROM materiel_commande_ligne l WHERE l.commande_id = p_commande) THEN 'vide'
              WHEN p_etape = 'accepte' AND p_date > c.valide_jusqu_au THEN 'perime'
              WHEN p_etape = 'paye' AND (p_reglement_mode IS NULL OR p_reglement_mode NOT IN ('especes', 'cheque', 'virement')) THEN 'reglement'
              WHEN p_etape = 'installe' AND c.monteur IS NULL THEN 'monteur' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_commande', 'refus', 'avancer:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_commande m SET etape = p_etape,
        envoye_le = CASE WHEN p_etape = 'envoye' THEN p_date ELSE m.envoye_le END,
        accepte_le = CASE WHEN p_etape = 'accepte' THEN p_date ELSE m.accepte_le END,
        paye_le = CASE WHEN p_etape = 'paye' THEN p_date ELSE m.paye_le END,
        reglement_mode = CASE WHEN p_etape = 'paye' THEN p_reglement_mode ELSE m.reglement_mode END,
        commande_le = CASE WHEN p_etape = 'commande' THEN p_date ELSE m.commande_le END,
        livre_le = CASE WHEN p_etape = 'livre' THEN p_date ELSE m.livre_le END,
        installe_le = CASE WHEN p_etape = 'installe' THEN p_date ELSE m.installe_le END,
        modifie_le = now(), modifie_par = v.compte_id
    WHERE m.id = p_commande;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, c.officine_id, 'materiel_commande', 'ok', p_etape || ':' || p_commande);
    PERFORM cloud_journaliser(c.officine_id, NULL, 'materiel_commande_etape', format('commande de matériel n° %s : étape %s', p_commande, p_etape));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Annulation, possible avant la livraison. Statuts : ok, inconnu, etape (livrée, installée ou déjà annulée), motif (3 à 300 caractères,
-- sans balise), puis le code.
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_annuler(p_empreinte_jeton text, p_commande bigint, p_motif text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; c record; v_motif text := cloud_materiel_texte(p_motif);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT m.id, m.etape, m.officine_id INTO c FROM materiel_commande m WHERE m.id = p_commande FOR UPDATE;
    r := CASE WHEN c.id IS NULL THEN 'inconnu'
              WHEN c.etape IN ('livre', 'installe', 'annule') THEN 'etape'
              WHEN v_motif IS NULL OR length(v_motif) NOT BETWEEN 3 AND 300 OR v_motif ~ '[<>[:cntrl:]]' THEN 'motif' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_commande', 'refus', 'annuler:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_commande m SET etape = 'annule', annule_le = now(), annule_motif = v_motif, modifie_le = now(), modifie_par = v.compte_id
    WHERE m.id = p_commande;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, c.officine_id, 'materiel_commande', 'ok', 'annule:' || p_commande);
    PERFORM cloud_journaliser(c.officine_id, NULL, 'materiel_commande_annulee', format('commande de matériel n° %s annulée à l''étape %s', p_commande, c.etape));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Pièce suivie : ajout (p_piece NULL) ou correction. Possible dès le devis accepté, jamais sur une commande annulée. Types admis selon le mode :
-- revente : facture_pharmacien, facture_achat ; mise en relation : facture_fournisseur, facture_marge, reversement (état dû ou reçu exigé).
-- Statuts : ok, inconnu, etape (devis pas encore accepté, ou commande annulée), type (inconnu, ou pas celui du mode), numero (1 à 60
-- caractères, sans balise), date (absente, future, ou antérieure de plus de deux ans), montant (absent ou négatif), etat (reversement sans
-- état, ou état sur une autre pièce), absent (pièce à corriger introuvable), existe (même type et même numéro déjà saisis), puis le code.
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_piece(p_empreinte_jeton text, p_commande bigint, p_piece bigint, p_type text, p_numero text,
    p_date date, p_montant numeric, p_etat text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; c record; v_numero text := cloud_materiel_texte(p_numero); v_etat text := nullif(p_etat, '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT m.id, m.etape, m.officine_id, m.mode_vente INTO c FROM materiel_commande m WHERE m.id = p_commande FOR UPDATE;
    r := CASE WHEN c.id IS NULL THEN 'inconnu'
              WHEN c.etape IN ('brouillon', 'envoye', 'annule') THEN 'etape'
              WHEN p_type IS NULL OR NOT (CASE c.mode_vente WHEN 'revente' THEN p_type IN ('facture_pharmacien', 'facture_achat')
                                          ELSE p_type IN ('facture_fournisseur', 'facture_marge', 'reversement') END) THEN 'type'
              WHEN v_numero IS NULL OR length(v_numero) > 60 OR v_numero ~ '[<>[:cntrl:]]' THEN 'numero'
              WHEN p_date IS NULL OR p_date > current_date OR p_date < current_date - 731 THEN 'date'
              WHEN p_montant IS NULL OR p_montant < 0 OR p_montant > 9999999999.99 THEN 'montant'
              WHEN (p_type = 'reversement') <> (v_etat IS NOT NULL) OR (v_etat IS NOT NULL AND v_etat NOT IN ('du', 'recu')) THEN 'etat'
              WHEN p_piece IS NOT NULL AND NOT EXISTS (SELECT 1 FROM materiel_commande_piece p WHERE p.id = p_piece AND p.commande_id = p_commande) THEN 'absent'
              WHEN EXISTS (SELECT 1 FROM materiel_commande_piece p WHERE p.commande_id = p_commande AND p.type_piece = p_type
                           AND lower(p.numero) = lower(v_numero) AND p.id IS DISTINCT FROM p_piece) THEN 'existe' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_commande', 'refus', 'piece:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    IF p_piece IS NULL THEN
        INSERT INTO materiel_commande_piece (commande_id, type_piece, numero, date_piece, montant, etat, cree_par)
        VALUES (p_commande, p_type, v_numero, p_date, round(p_montant, 2), v_etat, v.compte_id);
    ELSE
        UPDATE materiel_commande_piece p SET type_piece = p_type, numero = v_numero, date_piece = p_date, montant = round(p_montant, 2), etat = v_etat,
            modifie_le = now(), modifie_par = v.compte_id
        WHERE p.id = p_piece;
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, c.officine_id, 'materiel_commande', 'ok',
        CASE WHEN p_piece IS NULL THEN 'piece:' ELSE 'piece-corrigee:' END || p_commande);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 5. Droits : rien pour PUBLIC ; fonction interne à personne ; écrans seulement pour cloud_ecran_matcommande_* ----
REVOKE ALL ON FUNCTION cloud_materiel_commande_date_etape(bigint) FROM PUBLIC;
DO $droits_fonctions$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matcommande\_%' LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_ecran_matcommande_creer(text, uuid, text, date, text) IS
    'Service matériel (script 103) : création d''un devis de matériel pour une officine (numéro D-AAAA-NNNN) ; éditeur, code de confirmation.';
COMMENT ON FUNCTION cloud_ecran_matcommande_ligne(text, bigint, bigint, integer, text, numeric, text) IS
    'Service matériel (script 103) : ligne d''un devis pas encore accepté (prix copiés du catalogue à l''ajout, marge ajustable, quantité 0 = retirer) ; éditeur, code de confirmation.';
COMMENT ON FUNCTION cloud_ecran_matcommande_avancer(text, bigint, text, date, text, text) IS
    'Service matériel (script 103) : passage à l''étape suivante d''une commande, en ordre strict, avec sa date ; éditeur, code de confirmation, journalisée sans prix.';
COMMENT ON FUNCTION cloud_ecran_matcommande_piece(text, bigint, bigint, text, text, date, numeric, text, text) IS
    'Service matériel (script 103) : pièce suivie d''une commande (référence, date, montant ; types admis selon le mode de vente) ; éditeur, code de confirmation.';
