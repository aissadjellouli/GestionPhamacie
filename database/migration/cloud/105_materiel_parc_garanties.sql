-- =====================================================================
-- 105 -- Service matériel et installation, lot 3 : parc installé et garanties (écrans de l'ÉDITEUR)
--   (étude docs/service-materiel-etude.md § 6, « go lot 3 » du titulaire du 2026-12-08, choix proposés retenus : emplacement saisi en texte, le
--   central ne tenant aucune liste des postes ; garant dû au pharmacien = le fournisseur par défaut, « éditeur » réservé au mode C ; garanties
--   comptées à partir de la date de pose.)
--   Table (données du central seulement ; aucun droit direct, lue et écrite par les seules fonctions ci-dessous) :
--     * materiel_parc : matériel posé dans une officine ; emplacement (texte libre, ex. « Caisse 1 ») ; modèle du référentiel (script 104, donne
--                       le type et la marque) ; numéro de série (unique par modèle, sans casse) ; date de pose ; état (en service | en panne |
--                       retiré, avec sa date) ; article du catalogue et commande d'origine (lot 2) s'ils existent ;
--                       DEUX garanties prévues dès la conception (mode C sans refonte) : celle DUE AU PHARMACIEN (garant : fournisseur ou
--                       éditeur, durée en mois) et celle REÇUE DU FOURNISSEUR (durée en mois) ; fins calculées, jamais saisies ;
--                       fiche de mise en service : date, technicien, essais faits (liste fermée), accord du pharmacien, note courte.
--   Alerte : garanties (l'une ou l'autre) qui finissent dans les 30 jours, matériel non retiré.
--   Lien avec le lot 2 : les lignes des commandes livrées ou installées pas encore toutes posées sont proposées pour entrer dans le parc.
--   Fonctions cloud_ecran_matparc_* : session de l'ÉDITEUR exigée, droit aux écrans seulement, jamais PUBLIC. Contrôles de forme AVANT le code
--   de confirmation ; code exigé pour toute écriture. Journal des accès à chaque décision et chaque refus, sans numéro de série.
--   Retour : retour/105_materiel_parc_garanties_retour.sql (données perdues). Prérequis : 103 et 104. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.materiel_commande') IS NULL OR to_regclass('public.materiel_modele') IS NULL THEN
        RAISE EXCEPTION 'Scripts 103 et 104 exigés avant 105. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Table ----
CREATE TABLE IF NOT EXISTS materiel_parc (
    id                        bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    officine_id               uuid        NOT NULL REFERENCES officine (id),
    emplacement               text        CONSTRAINT ck_materiel_parc_emplacement CHECK (length(emplacement) BETWEEN 1 AND 60 AND emplacement = btrim(emplacement)
                                              AND emplacement !~ '[[:cntrl:]<>]'),
    modele_id                 bigint      NOT NULL REFERENCES materiel_modele (id),
    article_id                bigint      REFERENCES materiel_article (id),
    commande_id               bigint      REFERENCES materiel_commande (id),
    numero_serie              text        NOT NULL CONSTRAINT ck_materiel_parc_serie CHECK (length(numero_serie) BETWEEN 1 AND 60 AND numero_serie = btrim(numero_serie)
                                              AND numero_serie !~ '[[:cntrl:]<>]'),
    pose_le                   date        NOT NULL,
    etat                      text        NOT NULL DEFAULT 'en_service' CONSTRAINT ck_materiel_parc_etat CHECK (etat IN ('en_service', 'en_panne', 'retire')),
    retire_le                 date,
    garant_pharmacien         text        NOT NULL DEFAULT 'fournisseur' CONSTRAINT ck_materiel_parc_garant CHECK (garant_pharmacien IN ('fournisseur', 'editeur')),
    garantie_pharmacien_mois  integer     NOT NULL CONSTRAINT ck_materiel_parc_garantie_pharmacien CHECK (garantie_pharmacien_mois BETWEEN 0 AND 120),
    fournisseur_id            bigint      REFERENCES materiel_fournisseur (id),
    garantie_fournisseur_mois integer     NOT NULL CONSTRAINT ck_materiel_parc_garantie_fournisseur CHECK (garantie_fournisseur_mois BETWEEN 0 AND 120),
    service_le                date,
    service_technicien        text        CONSTRAINT ck_materiel_parc_technicien CHECK (length(service_technicien) BETWEEN 2 AND 80
                                              AND service_technicien = btrim(service_technicien) AND service_technicien !~ '[[:cntrl:]<>]'),
    service_essais            text[]      NOT NULL DEFAULT '{}' CONSTRAINT ck_materiel_parc_essais
                                              CHECK (service_essais <@ ARRAY['logiciel', 'impression', 'tiroir', 'lecteur', 'reseau', 'onduleur']::text[]),
    service_accord            boolean     NOT NULL DEFAULT false,
    service_note              text        CONSTRAINT ck_materiel_parc_note CHECK (length(service_note) BETWEEN 1 AND 300 AND service_note !~ '[[:cntrl:]<>]'),
    cree_le                   timestamptz NOT NULL DEFAULT now(),
    cree_par                  uuid        REFERENCES compte_distant (id),
    modifie_le                timestamptz,
    modifie_par               uuid        REFERENCES compte_distant (id),
    CONSTRAINT ck_materiel_parc_retire CHECK ((etat = 'retire') = (retire_le IS NOT NULL)),
    CONSTRAINT ck_materiel_parc_garant_fournisseur CHECK (garant_pharmacien <> 'fournisseur' OR fournisseur_id IS NOT NULL),
    CONSTRAINT ck_materiel_parc_service CHECK ((service_le IS NULL) = (service_technicien IS NULL)
                                               AND (service_le IS NOT NULL OR (service_essais = '{}' AND NOT service_accord AND service_note IS NULL)))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_materiel_parc_serie ON materiel_parc (modele_id, lower(numero_serie));
CREATE INDEX IF NOT EXISTS ix_materiel_parc_officine ON materiel_parc (officine_id, id DESC);
CREATE INDEX IF NOT EXISTS ix_materiel_parc_commande ON materiel_parc (commande_id) WHERE commande_id IS NOT NULL;
COMMENT ON TABLE materiel_parc IS 'Service matériel (script 105) : matériel posé dans une officine, deux garanties (due au pharmacien, reçue du fournisseur), fiche de mise en service ; aucun droit direct.';

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE materiel_parc ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON materiel_parc FROM PUBLIC;
    REVOKE ALL ON SEQUENCE materiel_parc_id_seq FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON materiel_parc FROM %I', r);
            EXECUTE format('REVOKE ALL ON SEQUENCE materiel_parc_id_seq FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- ---- 2. Fonction interne (jamais accordée) : fin d'une garantie, comptée à partir de la pose ----
CREATE OR REPLACE FUNCTION cloud_materiel_fin_garantie(p_pose date, p_mois integer) RETURNS date
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT CASE WHEN p_pose IS NULL OR coalesce(p_mois, 0) <= 0 THEN NULL ELSE (p_pose + make_interval(months => p_mois))::date END
$$;

-- ---- 3. Lectures ----
-- Liste filtrée et paginée. p_garantie : '30j' (une garantie finit dans les 30 jours), 'echue' (les deux sont finies ou absentes), sinon toutes.
CREATE OR REPLACE FUNCTION cloud_ecran_matparc_liste(p_empreinte_jeton text, p_texte text, p_type text, p_etat text, p_garantie text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, officine text, emplacement text, type_materiel text, marque text, modele text, numero_serie text, pose_le date,
               etat text, fin_pharmacien date, fin_fournisseur date, mis_en_service boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_motif text := cloud_ecran_motif_contient(p_texte);
        v_etat text := CASE WHEN p_etat IN ('en_service', 'en_panne', 'retire') THEN p_etat END;
        v_garantie text := CASE WHEN p_garantie IN ('30j', 'echue') THEN p_garantie END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        WITH p AS (
            SELECT x.*, o.libelle AS officine_libelle, mo.type_materiel AS type_m, ma.nom AS marque_nom, mo.nom AS modele_nom,
                   cloud_materiel_fin_garantie(x.pose_le, x.garantie_pharmacien_mois) AS fin_p,
                   cloud_materiel_fin_garantie(x.pose_le, x.garantie_fournisseur_mois) AS fin_f
            FROM materiel_parc x JOIN officine o ON o.id = x.officine_id
                 JOIN materiel_modele mo ON mo.id = x.modele_id JOIN materiel_marque ma ON ma.id = mo.marque_id)
        SELECT count(*) OVER (), p.id, p.officine_libelle, p.emplacement, p.type_m, p.marque_nom, p.modele_nom, p.numero_serie, p.pose_le, p.etat,
               p.fin_p, p.fin_f, p.service_le IS NOT NULL
        FROM p
        WHERE (v_motif IS NULL OR p.officine_libelle ILIKE v_motif ESCAPE '\' OR p.numero_serie ILIKE v_motif ESCAPE '\' OR p.marque_nom ILIKE v_motif ESCAPE '\'
               OR p.modele_nom ILIKE v_motif ESCAPE '\' OR p.emplacement ILIKE v_motif ESCAPE '\')
          AND (p_type IS NULL OR p.type_m = p_type)
          AND (v_etat IS NULL OR p.etat = v_etat)
          AND (v_garantie IS NULL
               OR (v_garantie = '30j' AND p.etat <> 'retire' AND (p.fin_p BETWEEN current_date AND current_date + 30 OR p.fin_f BETWEEN current_date AND current_date + 30))
               OR (v_garantie = 'echue' AND coalesce(p.fin_p, current_date - 1) < current_date AND coalesce(p.fin_f, current_date - 1) < current_date))
        ORDER BY p.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Alerte : matériel non retiré dont une garantie finit dans les 30 jours
CREATE OR REPLACE FUNCTION cloud_ecran_matparc_alerte(p_empreinte_jeton text)
RETURNS TABLE (garanties_30j bigint)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT count(*) FROM materiel_parc x
                 WHERE x.etat <> 'retire'
                   AND (cloud_materiel_fin_garantie(x.pose_le, x.garantie_pharmacien_mois) BETWEEN current_date AND current_date + 30
                        OR cloud_materiel_fin_garantie(x.pose_le, x.garantie_fournisseur_mois) BETWEEN current_date AND current_date + 30);
END $$;

-- Fiche d'un matériel posé
CREATE OR REPLACE FUNCTION cloud_ecran_matparc_fiche(p_empreinte_jeton text, p_parc bigint)
RETURNS TABLE (id bigint, officine_id uuid, officine text, emplacement text, modele_id bigint, type_materiel text, marque text, modele text, numero_serie text,
               pose_le date, etat text, retire_le date, garant_pharmacien text, garantie_pharmacien_mois integer, fin_pharmacien date, fournisseur_id bigint,
               fournisseur text, garantie_fournisseur_mois integer, fin_fournisseur date, article_id bigint, commande_id bigint, commande text,
               service_le date, service_technicien text, service_essais text[], service_accord boolean, service_note text, cree_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_parc_fiche', 'ok', 'parc:' || coalesce(p_parc, 0));
    RETURN QUERY
        SELECT x.id, x.officine_id, o.libelle, x.emplacement, x.modele_id, mo.type_materiel, ma.nom, mo.nom, x.numero_serie, x.pose_le, x.etat, x.retire_le,
               x.garant_pharmacien, x.garantie_pharmacien_mois, cloud_materiel_fin_garantie(x.pose_le, x.garantie_pharmacien_mois), x.fournisseur_id,
               f.raison_sociale, x.garantie_fournisseur_mois, cloud_materiel_fin_garantie(x.pose_le, x.garantie_fournisseur_mois), x.article_id,
               x.commande_id, c.numero, x.service_le, x.service_technicien, x.service_essais, x.service_accord, x.service_note, x.cree_le
        FROM materiel_parc x JOIN officine o ON o.id = x.officine_id
             JOIN materiel_modele mo ON mo.id = x.modele_id JOIN materiel_marque ma ON ma.id = mo.marque_id
             LEFT JOIN materiel_fournisseur f ON f.id = x.fournisseur_id LEFT JOIN materiel_commande c ON c.id = x.commande_id
        WHERE x.id = p_parc;
END $$;

-- Lignes des commandes livrées ou installées pas encore toutes posées (lot 2) : à proposer pour entrer dans le parc
CREATE OR REPLACE FUNCTION cloud_ecran_matparc_a_poser(p_empreinte_jeton text)
RETURNS TABLE (commande_id bigint, commande text, officine_id uuid, officine text, article_id bigint, modele_id bigint, type_materiel text, marque text,
               modele text, quantite integer, poses bigint, fournisseur_id bigint, garantie_mois integer, livre_le date)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT c.id, c.numero, c.officine_id, o.libelle, l.article_id, a.modele_id, a.type_materiel, a.marque, a.modele, l.quantite,
               (SELECT count(*) FROM materiel_parc x WHERE x.commande_id = c.id AND x.article_id = l.article_id), l.fournisseur_id, l.garantie_mois, c.livre_le
        FROM materiel_commande c JOIN officine o ON o.id = c.officine_id
             JOIN materiel_commande_ligne l ON l.commande_id = c.id JOIN materiel_article a ON a.id = l.article_id
        WHERE c.etape IN ('livre', 'installe')
          AND (SELECT count(*) FROM materiel_parc x WHERE x.commande_id = c.id AND x.article_id = l.article_id) < l.quantite
        ORDER BY c.livre_le DESC NULLS LAST, c.id DESC, lower(a.marque), lower(a.modele) LIMIT 200;
END $$;

-- ---- 4. Écritures ----
-- Création (p_parc NULL) ou modification d'un matériel posé. Statuts : ok, inconnu, officine (inconnue ou résiliée), modele, serie (forme),
-- doublon (même numéro de série pour ce modèle), emplacement, date (pose absente, future ou à plus de 20 ans), garant, garantie (hors 0 à 120 mois),
-- fournisseur (inconnu, ou absent quand il est le garant), article (inconnu ou d'un autre modèle), commande (inconnue, d'une autre officine ou pas
-- encore livrée), puis ceux du code. Une commande d'origine ne change plus une fois posée.
CREATE OR REPLACE FUNCTION cloud_ecran_matparc_enregistrer(p_empreinte_jeton text, p_parc bigint, p_officine uuid, p_emplacement text, p_modele bigint,
    p_numero_serie text, p_pose_le date, p_garant text, p_garantie_pharmacien_mois integer, p_fournisseur bigint, p_garantie_fournisseur_mois integer,
    p_article bigint, p_commande bigint, p_empreinte_code text)
RETURNS TABLE (statut text, id bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; v_existe bigint; v_commande bigint; v_id bigint;
        v_serie text := btrim(coalesce(p_numero_serie, ''));
        v_emplacement text := nullif(btrim(coalesce(p_emplacement, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_parc IS NOT NULL THEN SELECT m.id, m.commande_id INTO v_existe, v_commande FROM materiel_parc m WHERE m.id = p_parc FOR UPDATE; END IF;
    r := CASE WHEN p_parc IS NOT NULL AND v_existe IS NULL THEN 'inconnu'
              WHEN p_officine IS NULL OR NOT EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NULL) THEN 'officine'
              WHEN p_modele IS NULL OR NOT EXISTS (SELECT 1 FROM materiel_modele mo WHERE mo.id = p_modele) THEN 'modele'
              WHEN length(v_serie) NOT BETWEEN 1 AND 60 OR v_serie ~ '[[:cntrl:]<>]' THEN 'serie'
              WHEN EXISTS (SELECT 1 FROM materiel_parc m WHERE m.modele_id = p_modele AND lower(m.numero_serie) = lower(v_serie)
                           AND m.id IS DISTINCT FROM p_parc) THEN 'doublon'
              WHEN v_emplacement IS NOT NULL AND (length(v_emplacement) > 60 OR v_emplacement ~ '[[:cntrl:]<>]') THEN 'emplacement'
              WHEN p_pose_le IS NULL OR p_pose_le > current_date OR p_pose_le < current_date - 7305 THEN 'date'
              WHEN p_garant IS NULL OR p_garant NOT IN ('fournisseur', 'editeur') THEN 'garant'
              WHEN p_garantie_pharmacien_mois IS NULL OR p_garantie_pharmacien_mois NOT BETWEEN 0 AND 120
                   OR p_garantie_fournisseur_mois IS NULL OR p_garantie_fournisseur_mois NOT BETWEEN 0 AND 120 THEN 'garantie'
              WHEN (p_fournisseur IS NOT NULL AND NOT EXISTS (SELECT 1 FROM materiel_fournisseur f WHERE f.id = p_fournisseur))
                   OR (p_garant = 'fournisseur' AND p_fournisseur IS NULL) THEN 'fournisseur'
              WHEN p_article IS NOT NULL AND NOT EXISTS (SELECT 1 FROM materiel_article a WHERE a.id = p_article AND a.modele_id = p_modele) THEN 'article'
              WHEN p_parc IS NOT NULL AND p_commande IS DISTINCT FROM v_commande THEN 'commande'
              WHEN p_commande IS NOT NULL AND p_parc IS NULL AND NOT EXISTS (SELECT 1 FROM materiel_commande c WHERE c.id = p_commande
                   AND c.officine_id = p_officine AND c.etape IN ('livre', 'installe')) THEN 'commande' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_parc', 'refus', CASE WHEN p_parc IS NULL THEN 'creer:' ELSE 'modifier:' END || r);
        RETURN QUERY SELECT r, NULL::bigint; RETURN;
    END IF;
    IF p_parc IS NULL THEN
        INSERT INTO materiel_parc (officine_id, emplacement, modele_id, article_id, commande_id, numero_serie, pose_le, garant_pharmacien,
                                   garantie_pharmacien_mois, fournisseur_id, garantie_fournisseur_mois, cree_par)
        VALUES (p_officine, v_emplacement, p_modele, p_article, p_commande, v_serie, p_pose_le, p_garant, p_garantie_pharmacien_mois, p_fournisseur,
                p_garantie_fournisseur_mois, v.compte_id)
        RETURNING materiel_parc.id INTO v_id;
    ELSE
        UPDATE materiel_parc m SET officine_id = p_officine, emplacement = v_emplacement, modele_id = p_modele, article_id = p_article, numero_serie = v_serie,
               pose_le = p_pose_le, garant_pharmacien = p_garant, garantie_pharmacien_mois = p_garantie_pharmacien_mois, fournisseur_id = p_fournisseur,
               garantie_fournisseur_mois = p_garantie_fournisseur_mois, modifie_le = now(), modifie_par = v.compte_id
        WHERE m.id = p_parc;
        v_id := p_parc;
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'materiel_parc', 'ok', CASE WHEN p_parc IS NULL THEN 'cree:' ELSE 'modifie:' END || v_id);
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Fiche de mise en service. Statuts : ok, inconnu, retire (matériel retiré), date (absente, future ou avant la pose), technicien, essais
-- (inconnus), note, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_matparc_service(p_empreinte_jeton text, p_parc bigint, p_le date, p_technicien text, p_essais text[], p_accord boolean,
    p_note text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record;
        v_technicien text := btrim(coalesce(p_technicien, ''));
        v_note text := nullif(btrim(coalesce(p_note, '')), '');
        v_essais text[] := ARRAY(SELECT DISTINCT e FROM unnest(coalesce(p_essais, '{}'::text[])) e ORDER BY e);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT m.id, m.etat, m.pose_le, m.officine_id INTO x FROM materiel_parc m WHERE m.id = p_parc FOR UPDATE;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.etat = 'retire' THEN 'retire'
              WHEN p_le IS NULL OR p_le > current_date OR p_le < x.pose_le THEN 'date'
              WHEN length(v_technicien) NOT BETWEEN 2 AND 80 OR v_technicien ~ '[[:cntrl:]<>]' THEN 'technicien'
              WHEN NOT (v_essais <@ ARRAY['logiciel', 'impression', 'tiroir', 'lecteur', 'reseau', 'onduleur']::text[]) THEN 'essais'
              WHEN v_note IS NOT NULL AND (length(v_note) > 300 OR v_note ~ '[[:cntrl:]<>]') THEN 'note' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_parc', 'refus', 'service:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_parc m SET service_le = p_le, service_technicien = v_technicien, service_essais = v_essais, service_accord = coalesce(p_accord, false),
           service_note = v_note, modifie_le = now(), modifie_par = v.compte_id
    WHERE m.id = p_parc;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'materiel_parc', 'ok', 'service:' || p_parc);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Changement d'état : en service, en panne, retiré (avec sa date, définitif). Statuts : ok, inconnu, etat, fige (déjà retiré), date (retrait sans date,
-- futur ou avant la pose), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_matparc_etat(p_empreinte_jeton text, p_parc bigint, p_etat text, p_retire_le date, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT m.id, m.etat, m.pose_le, m.officine_id INTO x FROM materiel_parc m WHERE m.id = p_parc FOR UPDATE;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN p_etat IS NULL OR p_etat NOT IN ('en_service', 'en_panne', 'retire') OR p_etat = x.etat THEN 'etat'
              WHEN x.etat = 'retire' THEN 'fige'
              WHEN p_etat = 'retire' AND (p_retire_le IS NULL OR p_retire_le > current_date OR p_retire_le < x.pose_le) THEN 'date' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_parc', 'refus', 'etat:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_parc m SET etat = p_etat, retire_le = CASE WHEN p_etat = 'retire' THEN p_retire_le END, modifie_le = now(), modifie_par = v.compte_id
    WHERE m.id = p_parc;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'materiel_parc', 'ok', 'etat:' || p_etat || ':' || p_parc);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 5. Droits : rien pour PUBLIC ; fonction interne à personne ; écrans seulement pour cloud_ecran_matparc_* ----
REVOKE ALL ON FUNCTION cloud_materiel_fin_garantie(date, integer) FROM PUBLIC;
DO $droits_fonctions$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matparc\_%' LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_ecran_matparc_enregistrer(text, bigint, uuid, text, bigint, text, date, text, integer, bigint, integer, bigint, bigint, text) IS
    'Service matériel (script 105) : matériel posé dans une officine (modèle du référentiel, numéro de série unique par modèle, deux garanties) ; éditeur, code de confirmation.';
COMMENT ON FUNCTION cloud_ecran_matparc_service(text, bigint, date, text, text[], boolean, text, text) IS
    'Service matériel (script 105) : fiche de mise en service (date, technicien, essais faits, accord du pharmacien) ; éditeur, code de confirmation.';
COMMENT ON FUNCTION cloud_ecran_matparc_etat(text, bigint, text, date, text) IS
    'Service matériel (script 105) : état d''un matériel posé (en service, en panne, retiré avec sa date, définitif) ; éditeur, code de confirmation.';
