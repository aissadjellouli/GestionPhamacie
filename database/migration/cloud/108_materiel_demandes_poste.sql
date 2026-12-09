-- =====================================================================
-- 108 -- Service matériel et installation, lot 5 : écran « Matériel et service » du poste de l'officine
--   (étude docs/service-materiel-etude.md § 6, « go lot 5 » du titulaire du 2026-12-08 ; décisions du même jour :
--    * l'écran est sur le POSTE (titulaire seulement) ; l'API du poste appelle le central avec le certificat de l'officine, rien n'est
--      gardé au poste ;
--    * « Demander un devis » : le titulaire choisit des formules ou des articles de l'offre, avec les quantités, et peut ajouter un message ;
--      la demande est rangée dans une nouvelle table ; l'éditeur en fait un devis (lot 2) qui lui est relié, ou la classe sans suite ;
--    * « Signaler une panne » : crée directement une intervention (lot 4) « ouverte », non affectée, marquée « demandée par l'officine » ;
--    * devis en LECTURE SEULE au poste : l'acceptation reste saisie par l'éditeur.)
--   Offre montrée au poste (choix par défaut, à confirmer) : articles ACTIFS, ESSAYÉS avec le logiciel, d'un fournisseur ACTIF ; formules
--   actives dont tous les articles remplissent ces conditions. Prix de VENTE seulement : jamais le prix d'achat, la marge ni le fournisseur
--   d'un article (le fournisseur garant d'un matériel posé est montré : c'est lui qui répare sous garantie).
--   Limites (choix par défaut, à confirmer) : 3 demandes de devis non traitées et 5 pannes signalées non affectées par officine ; 20 lignes
--   par demande, 1 à 20 de chaque ligne.
--   Tables (données du central seulement ; aucun droit direct) :
--     * materiel_demande        : demande de devis d'une officine (numéro DM-AAAA-NNNN, message, employé du poste, statut nouvelle / devis /
--                                 sans suite, devis créé, motif) ;
--     * materiel_demande_ligne  : formule ou article demandé, quantité, libellé et prix de vente indicatif copiés à la demande ;
--     * materiel_intervention   : deux colonnes (origine « editeur » ou « officine », n° de l'employé du poste).
--   Fonctions cloud_poste_materiel_* : API des postes seulement, officine du CERTIFICAT (jamais un champ de la demande).
--   Fonctions cloud_ecran_matdemande_* : session de l'ÉDITEUR ; code de confirmation pour toute écriture, contrôles de forme AVANT le code.
--   Retour : retour/108_materiel_demandes_poste_retour.sql (demandes perdues). Prérequis : 107. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('cloud_materiel_voit_prix(uuid)') IS NULL OR to_regclass('public.materiel_intervention') IS NULL THEN
        RAISE EXCEPTION 'Scripts 106 et 107 exigés avant 108. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Tables ----
CREATE TABLE IF NOT EXISTS materiel_demande (
    id                  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    numero              text        NOT NULL UNIQUE CONSTRAINT ck_materiel_demande_numero CHECK (numero ~ '^DM-[0-9]{4}-[0-9]{4,}$'),
    officine_id         uuid        NOT NULL REFERENCES officine (id),
    message             text        CONSTRAINT ck_materiel_demande_message CHECK (length(message) BETWEEN 3 AND 500 AND message = btrim(message)
                                        AND message !~ '[[:cntrl:]<>]'),
    demande_par_employe bigint      NOT NULL CONSTRAINT ck_materiel_demande_employe CHECK (demande_par_employe > 0),
    statut              text        NOT NULL DEFAULT 'nouvelle' CONSTRAINT ck_materiel_demande_statut CHECK (statut IN ('nouvelle', 'devis', 'sans_suite')),
    commande_id         bigint      REFERENCES materiel_commande (id),
    motif               text        CONSTRAINT ck_materiel_demande_motif CHECK (length(motif) BETWEEN 3 AND 300 AND motif = btrim(motif) AND motif !~ '[[:cntrl:]<>]'),
    traitee_le          timestamptz,
    traitee_par         uuid        REFERENCES compte_distant (id),
    cree_le             timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_materiel_demande_devis CHECK ((statut = 'devis') = (commande_id IS NOT NULL)),
    CONSTRAINT ck_materiel_demande_sans_suite CHECK ((statut = 'sans_suite') = (motif IS NOT NULL)),
    CONSTRAINT ck_materiel_demande_traitee CHECK ((statut = 'nouvelle') = (traitee_le IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_materiel_demande_officine ON materiel_demande (officine_id, id DESC);
CREATE INDEX IF NOT EXISTS ix_materiel_demande_nouvelle ON materiel_demande (id DESC) WHERE statut = 'nouvelle';
COMMENT ON TABLE materiel_demande IS 'Service matériel (script 108) : demandes de devis envoyées par le poste d''une officine ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS materiel_demande_ligne (
    id                   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    demande_id           bigint        NOT NULL REFERENCES materiel_demande (id) ON DELETE CASCADE,
    formule_id           bigint        REFERENCES materiel_formule (id),
    article_id           bigint        REFERENCES materiel_article (id),
    libelle              text          NOT NULL CONSTRAINT ck_materiel_demande_ligne_libelle CHECK (length(libelle) BETWEEN 1 AND 200),
    quantite             integer       NOT NULL CONSTRAINT ck_materiel_demande_ligne_quantite CHECK (quantite BETWEEN 1 AND 20),
    prix_vente_indicatif numeric(12,2) NOT NULL CONSTRAINT ck_materiel_demande_ligne_prix CHECK (prix_vente_indicatif >= 0),
    CONSTRAINT ck_materiel_demande_ligne_objet CHECK ((formule_id IS NULL) <> (article_id IS NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_materiel_demande_ligne_formule ON materiel_demande_ligne (demande_id, formule_id) WHERE formule_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_materiel_demande_ligne_article ON materiel_demande_ligne (demande_id, article_id) WHERE article_id IS NOT NULL;
COMMENT ON TABLE materiel_demande_ligne IS 'Service matériel (script 108) : formules et articles d''une demande de devis (libellé et prix de vente copiés) ; aucun droit direct.';

ALTER TABLE materiel_intervention ADD COLUMN IF NOT EXISTS origine text NOT NULL DEFAULT 'editeur';
ALTER TABLE materiel_intervention ADD COLUMN IF NOT EXISTS demande_par_employe bigint;
DO $contraintes$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'materiel_intervention'::regclass AND conname = 'ck_materiel_intervention_origine') THEN
        ALTER TABLE materiel_intervention ADD CONSTRAINT ck_materiel_intervention_origine CHECK (origine IN ('editeur', 'officine')
            AND (origine = 'officine') = (demande_par_employe IS NOT NULL) AND (demande_par_employe IS NULL OR demande_par_employe > 0));
    END IF;
END $contraintes$;
CREATE INDEX IF NOT EXISTS ix_materiel_intervention_signalee ON materiel_intervention (id DESC) WHERE origine = 'officine';
COMMENT ON COLUMN materiel_intervention.origine IS 'Script 108 : editeur (ouverte à l''écran du central) ou officine (signalée depuis le poste).';
COMMENT ON COLUMN materiel_intervention.demande_par_employe IS 'Script 108 : n° de l''employé du poste qui a signalé la panne (origine officine).';

DO $droits$
DECLARE r text; t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['materiel_demande', 'materiel_demande_ligne'] LOOP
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

-- ---- 2. Fonctions internes (jamais accordées) ----
-- Article proposé aux officines : actif, essayé avec le logiciel, fournisseur actif
CREATE OR REPLACE FUNCTION cloud_materiel_article_propose(p_article bigint) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce((SELECT a.actif AND a.essaye_le IS NOT NULL AND f.statut = 'actif'
                     FROM materiel_article a JOIN materiel_fournisseur f ON f.id = a.fournisseur_id WHERE a.id = p_article), false)
$$;

-- Formule proposée : active, au moins un article, tous proposés
CREATE OR REPLACE FUNCTION cloud_materiel_formule_proposee(p_formule bigint) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM materiel_formule m WHERE m.id = p_formule AND m.active)
       AND EXISTS (SELECT 1 FROM materiel_formule_ligne l WHERE l.formule_id = p_formule)
       AND NOT EXISTS (SELECT 1 FROM materiel_formule_ligne l WHERE l.formule_id = p_formule AND NOT cloud_materiel_article_propose(l.article_id))
$$;

-- Prix de vente d'une formule au catalogue du moment
CREATE OR REPLACE FUNCTION cloud_materiel_formule_prix(p_formule bigint) RETURNS numeric
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce(sum(l.quantite * cloud_materiel_prix_vente(a.prix_achat, a.marge_type, a.marge_valeur)), 0)
    FROM materiel_formule_ligne l JOIN materiel_article a ON a.id = l.article_id WHERE l.formule_id = p_formule
$$;

-- ---- 3. Poste : lectures (officine du certificat) ----
-- Offre : formules puis articles proposés, prix de vente seulement. composition : « 2 × Marque Modèle ; 1 × … » pour une formule.
CREATE OR REPLACE FUNCTION cloud_poste_materiel_offre(p_certificat text)
RETURNS TABLE (genre text, id bigint, type text, libelle text, composition text, prix_vente numeric, garantie_mois integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
        (SELECT 'formule'::text, m.id, m.type_formule, m.libelle,
                (SELECT string_agg(l.quantite || ' × ' || a.marque || ' ' || a.modele, ' ; ' ORDER BY a.type_materiel, lower(a.marque), lower(a.modele))
                 FROM materiel_formule_ligne l JOIN materiel_article a ON a.id = l.article_id WHERE l.formule_id = m.id),
                cloud_materiel_formule_prix(m.id), NULL::integer
         FROM materiel_formule m WHERE cloud_materiel_formule_proposee(m.id)
         ORDER BY m.type_formule, lower(m.libelle), m.id LIMIT 100)
        UNION ALL
        (SELECT 'article'::text, a.id, a.type_materiel, a.marque || ' ' || a.modele, NULL::text,
                cloud_materiel_prix_vente(a.prix_achat, a.marge_type, a.marge_valeur), a.garantie_mois
         FROM materiel_article a WHERE cloud_materiel_article_propose(a.id)
         ORDER BY a.type_materiel, lower(a.marque), lower(a.modele), a.id LIMIT 300);
END $$;

-- Parc de l'officine (matériel non retiré) : garantie due au pharmacien, garant, intervention en cours
CREATE OR REPLACE FUNCTION cloud_poste_materiel_parc(p_certificat text)
RETURNS TABLE (id bigint, type_materiel text, materiel text, numero_serie text, emplacement text, pose_le date, etat text, fin_garantie date,
               garant text, garant_nom text, intervention text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
        SELECT x.id, mo.type_materiel, ma.nom || ' ' || mo.nom, x.numero_serie, x.emplacement, x.pose_le, x.etat,
               cloud_materiel_fin_garantie(x.pose_le, x.garantie_pharmacien_mois), x.garant_pharmacien,
               CASE WHEN x.garant_pharmacien = 'fournisseur' THEN f.raison_sociale END,
               (SELECT i.numero FROM materiel_intervention i WHERE (i.parc_id = x.id OR i.nouveau_parc_id = x.id)
                  AND i.statut NOT IN ('terminee', 'annulee') ORDER BY i.id DESC LIMIT 1)
        FROM materiel_parc x JOIN materiel_modele mo ON mo.id = x.modele_id JOIN materiel_marque ma ON ma.id = mo.marque_id
             LEFT JOIN materiel_fournisseur f ON f.id = x.fournisseur_id
        WHERE x.officine_id = v_off AND x.etat <> 'retire'
        ORDER BY mo.type_materiel, x.emplacement NULLS LAST, x.id LIMIT 200;
END $$;

-- Suivi : demandes de devis, devis (envoyés au moins : jamais un brouillon) et interventions de l'officine, 100 de chaque au plus.
-- etat : statut de la demande, étape du devis ou statut de l'intervention ; objet : nombre de lignes ou nature ; date_cle : validité d'un devis,
-- date du dernier changement sinon ; detail : n° du devis créé ou motif (demande), matériel (intervention).
CREATE OR REPLACE FUNCTION cloud_poste_materiel_suivi(p_certificat text)
RETURNS TABLE (genre text, id bigint, numero text, etat text, objet text, montant numeric, cree_le timestamptz, date_cle date, detail text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
        (SELECT 'demande'::text, d.id, d.numero, d.statut,
                (SELECT count(*) FROM materiel_demande_ligne l WHERE l.demande_id = d.id)::text,
                (SELECT coalesce(sum(l.quantite * l.prix_vente_indicatif), 0) FROM materiel_demande_ligne l WHERE l.demande_id = d.id),
                d.cree_le, coalesce(d.traitee_le, d.cree_le)::date,
                CASE d.statut WHEN 'devis' THEN (SELECT c.numero FROM materiel_commande c WHERE c.id = d.commande_id) WHEN 'sans_suite' THEN d.motif END
         FROM materiel_demande d WHERE d.officine_id = v_off ORDER BY d.id DESC LIMIT 100)
        UNION ALL
        (SELECT 'devis'::text, c.id, c.numero, c.etape,
                (SELECT count(*) FROM materiel_commande_ligne l WHERE l.commande_id = c.id)::text,
                (SELECT coalesce(sum(l.quantite * cloud_materiel_prix_vente(l.prix_achat, l.marge_type, l.marge_valeur)), 0)
                 FROM materiel_commande_ligne l WHERE l.commande_id = c.id),
                c.cree_le, CASE WHEN c.etape = 'envoye' THEN c.valide_jusqu_au ELSE coalesce(c.annule_le::date, cloud_materiel_commande_date_etape(c.id)) END,
                CASE WHEN c.etape = 'annule' THEN c.annule_motif END
         FROM materiel_commande c WHERE c.officine_id = v_off AND c.etape <> 'brouillon' ORDER BY c.id DESC LIMIT 100)
        UNION ALL
        (SELECT 'intervention'::text, i.id, i.numero, i.statut, i.nature, NULL::numeric, i.cree_le,
                coalesce(i.terminee_le, i.annulee_le, i.modifie_le, i.cree_le)::date,
                cloud_materiel_parc_libelle(i.parc_id)
         FROM materiel_intervention i WHERE i.officine_id = v_off ORDER BY i.id DESC LIMIT 100);
END $$;

-- Lignes d'une demande de devis de l'officine (vide si la demande est d'une autre officine)
CREATE OR REPLACE FUNCTION cloud_poste_materiel_demande_lignes(p_certificat text, p_demande bigint)
RETURNS TABLE (genre text, libelle text, quantite integer, prix_vente numeric)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY SELECT CASE WHEN l.formule_id IS NOT NULL THEN 'formule' ELSE 'article' END, l.libelle, l.quantite, l.prix_vente_indicatif
                 FROM materiel_demande_ligne l JOIN materiel_demande d ON d.id = l.demande_id
                 WHERE d.id = p_demande AND d.officine_id = v_off ORDER BY l.id;
END $$;

-- Lignes d'un devis de l'officine, prix de vente seulement (vide pour un brouillon ou le devis d'une autre officine)
CREATE OR REPLACE FUNCTION cloud_poste_materiel_devis_lignes(p_certificat text, p_commande bigint)
RETURNS TABLE (designation text, quantite integer, prix_vente numeric, total_vente numeric, garantie_mois integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY SELECT l.designation, l.quantite, cloud_materiel_prix_vente(l.prix_achat, l.marge_type, l.marge_valeur),
                        l.quantite * cloud_materiel_prix_vente(l.prix_achat, l.marge_type, l.marge_valeur), l.garantie_mois
                 FROM materiel_commande_ligne l JOIN materiel_commande c ON c.id = l.commande_id
                 WHERE c.id = p_commande AND c.officine_id = v_off AND c.etape <> 'brouillon' ORDER BY l.id;
END $$;

-- ---- 4. Poste : écritures (officine du certificat ; le poste a vérifié que l'employé est le titulaire) ----
-- Demande de devis. p_lignes : tableau JSON [{"genre": "formule"|"article", "id": n, "quantite": n}]. Statuts : ok, auteur, lignes (pas un
-- tableau, plus de 20, élément mal formé ou en double), quantite (1 à 20), offre (formule ou article plus proposé), message (3 à 500 caractères,
-- sans balise), vide (ni ligne ni message), limite (3 demandes non traitées).
CREATE OR REPLACE FUNCTION cloud_poste_materiel_demander_devis(p_certificat text, p_auteur bigint, p_message text, p_lignes jsonb)
RETURNS TABLE (statut text, numero text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_message text := cloud_materiel_texte(p_message); v_lignes jsonb := coalesce(p_lignes, '[]'::jsonb);
        e jsonb; r text; v_id bigint; v_numero text; v_annee text := to_char(current_date, 'YYYY'); v_rang int; v_nb int;
BEGIN
    IF p_auteur IS NULL OR p_auteur < 1 THEN r := 'auteur';
    ELSIF jsonb_typeof(v_lignes) <> 'array' OR jsonb_array_length(v_lignes) > 20 THEN r := 'lignes';
    END IF;
    IF r IS NULL THEN
        FOR e IN SELECT x FROM jsonb_array_elements(v_lignes) x LOOP
            IF jsonb_typeof(e) <> 'object' OR e->>'genre' IS NULL OR e->>'genre' NOT IN ('formule', 'article')
               OR jsonb_typeof(e->'id') <> 'number' OR jsonb_typeof(e->'quantite') <> 'number'
               OR (e->>'id') !~ '^[0-9]{1,18}$' OR (e->>'quantite') !~ '^-?[0-9]{1,9}$' THEN
                r := 'lignes'; EXIT;
            ELSIF (e->>'quantite')::int NOT BETWEEN 1 AND 20 THEN
                r := 'quantite'; EXIT;
            ELSIF (e->>'genre' = 'formule' AND NOT cloud_materiel_formule_proposee((e->>'id')::bigint))
               OR (e->>'genre' = 'article' AND NOT cloud_materiel_article_propose((e->>'id')::bigint)) THEN
                r := 'offre'; EXIT;
            END IF;
        END LOOP;
    END IF;
    IF r IS NULL AND (SELECT count(*) FROM jsonb_array_elements(v_lignes) x) <> (SELECT count(DISTINCT (x->>'genre') || ':' || (x->>'id')) FROM jsonb_array_elements(v_lignes) x) THEN
        r := 'lignes';
    END IF;
    IF r IS NULL AND v_message IS NOT NULL AND (length(v_message) NOT BETWEEN 3 AND 500 OR v_message ~ '[[:cntrl:]<>]') THEN r := 'message'; END IF;
    IF r IS NULL AND v_message IS NULL AND jsonb_array_length(v_lignes) = 0 THEN r := 'vide'; END IF;
    IF r IS NULL THEN
        PERFORM pg_advisory_xact_lock(hashtextextended('materiel_demande:' || v_off::text, 0));
        SELECT count(*) INTO v_nb FROM materiel_demande d WHERE d.officine_id = v_off AND d.statut = 'nouvelle';
        IF v_nb >= 3 THEN r := 'limite'; END IF;
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_journaliser(v_off, NULL, 'materiel_devis_demande_refusee', format('demande de devis refusée (%s), employé n° %s', r, coalesce(p_auteur, 0)));
        RETURN QUERY SELECT r, NULL::text; RETURN;
    END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('materiel_demande_numero', 0));
    SELECT coalesce(max(substring(d.numero FROM 9)::int), 0) + 1 INTO v_rang FROM materiel_demande d WHERE d.numero LIKE 'DM-' || v_annee || '-%';
    v_numero := 'DM-' || v_annee || '-' || lpad(v_rang::text, 4, '0');
    INSERT INTO materiel_demande (numero, officine_id, message, demande_par_employe) VALUES (v_numero, v_off, v_message, p_auteur)
    RETURNING materiel_demande.id INTO v_id;
    INSERT INTO materiel_demande_ligne (demande_id, formule_id, article_id, libelle, quantite, prix_vente_indicatif)
    SELECT v_id,
           CASE WHEN x->>'genre' = 'formule' THEN (x->>'id')::bigint END,
           CASE WHEN x->>'genre' = 'article' THEN (x->>'id')::bigint END,
           CASE WHEN x->>'genre' = 'formule' THEN (SELECT left(m.libelle, 200) FROM materiel_formule m WHERE m.id = (x->>'id')::bigint)
                ELSE (SELECT left(a.marque || ' ' || a.modele, 200) FROM materiel_article a WHERE a.id = (x->>'id')::bigint) END,
           (x->>'quantite')::int,
           CASE WHEN x->>'genre' = 'formule' THEN cloud_materiel_formule_prix((x->>'id')::bigint)
                ELSE (SELECT cloud_materiel_prix_vente(a.prix_achat, a.marge_type, a.marge_valeur) FROM materiel_article a WHERE a.id = (x->>'id')::bigint) END
    FROM jsonb_array_elements(v_lignes) WITH ORDINALITY t(x, n) ORDER BY t.n;
    PERFORM cloud_journaliser(v_off, NULL, 'materiel_devis_demande', format('demande de devis %s depuis le poste, employé n° %s', v_numero, p_auteur));
    RETURN QUERY SELECT 'ok'::text, v_numero;
END $$;

-- Panne signalée : intervention « ouverte », non affectée, origine « officine ». Statuts : ok, auteur, nature, parc (inconnu, d'une autre
-- officine ou retiré ; absent ou pas un ordinateur pour un remplacement), description (3 à 500), contact (2 à 120), limite (5 pannes
-- signalées pas encore affectées).
CREATE OR REPLACE FUNCTION cloud_poste_materiel_signaler(p_certificat text, p_auteur bigint, p_parc bigint, p_nature text, p_description text, p_contact text)
RETURNS TABLE (statut text, numero text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
        v_description text := btrim(coalesce(p_description, '')); v_contact text := nullif(btrim(coalesce(p_contact, '')), '');
        x record; r text; v_id bigint; v_numero text; v_annee text := to_char(current_date, 'YYYY'); v_rang int;
BEGIN
    -- Toujours lu (aucune ligne sans matériel choisi : enregistrement à valeurs nulles), sinon « x » n'est pas affecté quand p_parc est nul
    SELECT m.id, m.officine_id, m.etat, mo.type_materiel INTO x FROM materiel_parc m JOIN materiel_modele mo ON mo.id = m.modele_id WHERE m.id = p_parc;
    r := CASE WHEN p_auteur IS NULL OR p_auteur < 1 THEN 'auteur'
              WHEN p_nature IS NULL OR p_nature NOT IN ('panne', 'remplacement_poste', 'reinstallation') THEN 'nature'
              WHEN p_parc IS NOT NULL AND (x.id IS NULL OR x.officine_id <> v_off OR x.etat = 'retire') THEN 'parc'
              WHEN p_nature = 'remplacement_poste' AND (p_parc IS NULL OR x.type_materiel <> 'ordinateur') THEN 'parc'
              WHEN length(v_description) NOT BETWEEN 3 AND 500 OR v_description ~ '[[:cntrl:]<>]' THEN 'description'
              WHEN v_contact IS NOT NULL AND (length(v_contact) NOT BETWEEN 2 AND 120 OR v_contact ~ '[[:cntrl:]<>]') THEN 'contact' END;
    IF r IS NULL THEN
        PERFORM pg_advisory_xact_lock(hashtextextended('materiel_signalement:' || v_off::text, 0));
        IF (SELECT count(*) FROM materiel_intervention i WHERE i.officine_id = v_off AND i.origine = 'officine' AND i.statut = 'ouverte') >= 5 THEN
            r := 'limite';
        END IF;
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_journaliser(v_off, NULL, 'materiel_panne_refusee', format('panne signalée refusée (%s), employé n° %s', r, coalesce(p_auteur, 0)));
        RETURN QUERY SELECT r, NULL::text; RETURN;
    END IF;
    -- Même verrou et même numérotation que l'ouverture à l'écran de l'éditeur (106)
    PERFORM pg_advisory_xact_lock(hashtext('materiel_intervention_numero'));
    SELECT coalesce(max(substring(i.numero FROM 8)::int), 0) + 1 INTO v_rang FROM materiel_intervention i WHERE i.numero LIKE 'I-' || v_annee || '-%';
    v_numero := 'I-' || v_annee || '-' || lpad(v_rang::text, 4, '0');
    INSERT INTO materiel_intervention (numero, officine_id, parc_id, nature, description, contact, origine, demande_par_employe)
    VALUES (v_numero, v_off, p_parc, p_nature, v_description, v_contact, 'officine', p_auteur)
    RETURNING materiel_intervention.id INTO v_id;
    PERFORM cloud_materiel_intervention_suivre(v_id, NULL, 'ouverte', format('signalée depuis le poste de l''officine, employé n° %s', p_auteur));
    PERFORM cloud_journaliser(v_off, NULL, 'materiel_panne_signalee', format('intervention %s signalée depuis le poste, employé n° %s', v_numero, p_auteur));
    RETURN QUERY SELECT 'ok'::text, v_numero;
END $$;

-- ---- 5. Écrans de l'éditeur : demandes des officines ----
-- Compteurs : demandes de devis non traitées, pannes signalées par les officines pas encore affectées
CREATE OR REPLACE FUNCTION cloud_ecran_matdemande_alerte(p_empreinte_jeton text)
RETURNS TABLE (demandes_nouvelles bigint, pannes_a_affecter bigint)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT (SELECT count(*) FROM materiel_demande d WHERE d.statut = 'nouvelle'),
                        (SELECT count(*) FROM materiel_intervention i WHERE i.origine = 'officine' AND i.statut = 'ouverte' AND i.technicien_id IS NULL);
END $$;

-- Demandes de devis, filtrées (texte : numéro ou officine ; statut) et paginées, la plus récente d'abord
CREATE OR REPLACE FUNCTION cloud_ecran_matdemande_liste(p_empreinte_jeton text, p_texte text, p_statut text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, numero text, officine_id uuid, officine text, statut text, nb_lignes bigint, montant_indicatif numeric,
               message text, demande_par_employe bigint, commande_id bigint, commande text, motif text, cree_le timestamptz, traitee_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_motif text := cloud_ecran_motif_contient(p_texte);
        v_statut text := CASE WHEN p_statut IN ('nouvelle', 'devis', 'sans_suite') THEN p_statut END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), d.id, d.numero, d.officine_id, o.libelle, d.statut,
               (SELECT count(*) FROM materiel_demande_ligne l WHERE l.demande_id = d.id),
               (SELECT coalesce(sum(l.quantite * l.prix_vente_indicatif), 0) FROM materiel_demande_ligne l WHERE l.demande_id = d.id),
               d.message, d.demande_par_employe, d.commande_id, c.numero, d.motif, d.cree_le, d.traitee_le
        FROM materiel_demande d JOIN officine o ON o.id = d.officine_id LEFT JOIN materiel_commande c ON c.id = d.commande_id
        WHERE (v_motif IS NULL OR d.numero ILIKE v_motif ESCAPE '\' OR o.libelle ILIKE v_motif ESCAPE '\')
          AND (v_statut IS NULL OR d.statut = v_statut)
        ORDER BY d.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Lignes d'une demande ; proposee : la formule ou l'article est encore proposé aux officines (sinon le devis automatique est refusé)
CREATE OR REPLACE FUNCTION cloud_ecran_matdemande_lignes(p_empreinte_jeton text, p_demande bigint)
RETURNS TABLE (genre text, objet_id bigint, libelle text, quantite integer, prix_vente_indicatif numeric, proposee boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_demande_fiche', 'ok', 'demande:' || coalesce(p_demande, 0));
    RETURN QUERY SELECT CASE WHEN l.formule_id IS NOT NULL THEN 'formule' ELSE 'article' END, coalesce(l.formule_id, l.article_id), l.libelle, l.quantite,
                        l.prix_vente_indicatif,
                        CASE WHEN l.formule_id IS NOT NULL THEN cloud_materiel_formule_proposee(l.formule_id) ELSE cloud_materiel_article_propose(l.article_id) END
                 FROM materiel_demande_ligne l WHERE l.demande_id = p_demande ORDER BY l.id;
END $$;

-- Pannes signalées par les officines (origine « officine »), filtrées (p_statut : 'en_cours' ou un statut) et paginées
CREATE OR REPLACE FUNCTION cloud_ecran_matdemande_pannes(p_empreinte_jeton text, p_statut text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, numero text, officine text, nature text, statut text, materiel text, description text, demande_par_employe bigint,
               technicien text, cree_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_statut text := CASE WHEN p_statut IN ('en_cours', 'ouverte', 'prise_en_charge', 'chez_fournisseur', 'terminee', 'annulee') THEN p_statut END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), i.id, i.numero, o.libelle, i.nature, i.statut, cloud_materiel_parc_libelle(i.parc_id), i.description, i.demande_par_employe,
               t.nom, i.cree_le
        FROM materiel_intervention i JOIN officine o ON o.id = i.officine_id LEFT JOIN compte_distant t ON t.id = i.technicien_id
        WHERE i.origine = 'officine'
          AND (v_statut IS NULL OR (v_statut = 'en_cours' AND i.statut NOT IN ('terminee', 'annulee')) OR i.statut = v_statut)
        ORDER BY i.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Devis créé depuis une demande : brouillon (numérotation du 103) avec une ligne par article ; une formule est dépliée en ses articles
-- (quantité de la formule × quantité demandée), prix, marge et garantie du catalogue du moment. Statuts : ok, inconnu, fige (déjà traitée),
-- mode, validite, offre (une formule ou un article n'est plus proposé), quantite (une ligne dépasserait 99), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_matdemande_devis(p_empreinte_jeton text, p_demande bigint, p_mode_vente text, p_valide_jusqu_au date, p_empreinte_code text)
RETURNS TABLE (statut text, commande bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; d record; v_id bigint; v_annee text := to_char(current_date, 'YYYY'); v_rang int;
        v_articles bigint[] := '{}'; v_quantites int[] := '{}';
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('materiel_commande', 0));
    SELECT m.id, m.statut, m.officine_id, m.numero INTO d FROM materiel_demande m WHERE m.id = p_demande FOR UPDATE;
    -- Articles à mettre au devis : articles demandés et articles des formules demandées, quantités additionnées
    SELECT coalesce(array_agg(s.article_id ORDER BY s.article_id), '{}'), coalesce(array_agg(s.quantite ORDER BY s.article_id), '{}')
    INTO v_articles, v_quantites
    FROM (SELECT u.article_id, sum(u.quantite)::int AS quantite FROM (
              SELECT l.article_id, l.quantite FROM materiel_demande_ligne l WHERE l.demande_id = p_demande AND l.article_id IS NOT NULL
              UNION ALL
              SELECT fl.article_id, fl.quantite * l.quantite FROM materiel_demande_ligne l JOIN materiel_formule_ligne fl ON fl.formule_id = l.formule_id
              WHERE l.demande_id = p_demande) u
          GROUP BY u.article_id) s;
    r := CASE WHEN d.id IS NULL THEN 'inconnu'
              WHEN d.statut <> 'nouvelle' THEN 'fige'
              WHEN p_mode_vente IS NULL OR p_mode_vente NOT IN ('revente', 'mise_en_relation') THEN 'mode'
              WHEN p_valide_jusqu_au IS NULL OR p_valide_jusqu_au < current_date OR p_valide_jusqu_au > current_date + 366 THEN 'validite'
              WHEN cardinality(v_articles) = 0
                   OR EXISTS (SELECT 1 FROM materiel_demande_ligne l WHERE l.demande_id = p_demande
                              AND NOT CASE WHEN l.formule_id IS NOT NULL THEN cloud_materiel_formule_proposee(l.formule_id) ELSE cloud_materiel_article_propose(l.article_id) END)
                   THEN 'offre'
              WHEN EXISTS (SELECT 1 FROM unnest(v_quantites) q WHERE q > 99) THEN 'quantite' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_demande', 'refus', 'devis:' || r);
        RETURN QUERY SELECT r, NULL::bigint; RETURN;
    END IF;
    SELECT coalesce(max(substring(c.numero FROM 8)::int), 0) + 1 INTO v_rang FROM materiel_commande c WHERE c.numero LIKE 'D-' || v_annee || '-%';
    INSERT INTO materiel_commande (numero, officine_id, mode_vente, valide_jusqu_au, cree_par)
    VALUES ('D-' || v_annee || '-' || lpad(v_rang::text, 4, '0'), d.officine_id, p_mode_vente, p_valide_jusqu_au, v.compte_id)
    RETURNING materiel_commande.id INTO v_id;
    INSERT INTO materiel_commande_ligne (commande_id, article_id, fournisseur_id, designation, quantite, prix_achat, marge_type, marge_valeur, garantie_mois)
    SELECT v_id, a.id, a.fournisseur_id, left(a.marque || ' ' || a.modele, 200), t.quantite, a.prix_achat, a.marge_type, a.marge_valeur, a.garantie_mois
    FROM unnest(v_articles, v_quantites) t(article_id, quantite) JOIN materiel_article a ON a.id = t.article_id
    ORDER BY a.type_materiel, lower(a.marque), lower(a.modele), a.id;
    UPDATE materiel_demande m SET statut = 'devis', commande_id = v_id, traitee_le = now(), traitee_par = v.compte_id WHERE m.id = p_demande;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, d.officine_id, 'materiel_demande', 'ok', 'devis:' || p_demande || '.' || v_id);
    PERFORM cloud_journaliser(d.officine_id, NULL, 'materiel_commande_creee', format('devis de matériel n° %s créé depuis la demande %s, mode %s', v_id, d.numero, p_mode_vente));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Demande classée sans suite, avec un motif que l'officine voit. Statuts : ok, inconnu, fige, motif (3 à 300 caractères, sans balise), puis le code.
CREATE OR REPLACE FUNCTION cloud_ecran_matdemande_classer(p_empreinte_jeton text, p_demande bigint, p_motif text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; d record; v_motif text := cloud_materiel_texte(p_motif);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT m.id, m.statut, m.officine_id INTO d FROM materiel_demande m WHERE m.id = p_demande FOR UPDATE;
    r := CASE WHEN d.id IS NULL THEN 'inconnu'
              WHEN d.statut <> 'nouvelle' THEN 'fige'
              WHEN v_motif IS NULL OR length(v_motif) NOT BETWEEN 3 AND 300 OR v_motif ~ '[[:cntrl:]<>]' THEN 'motif' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_demande', 'refus', 'classer:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_demande m SET statut = 'sans_suite', motif = v_motif, traitee_le = now(), traitee_par = v.compte_id WHERE m.id = p_demande;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, d.officine_id, 'materiel_demande', 'ok', 'classee:' || p_demande);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 6. Droits : rien pour PUBLIC ; internes à personne ; poste à l'API des postes ; écrans aux écrans ----
DO $droits_fonctions$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
             AND p.proname IN ('cloud_materiel_article_propose', 'cloud_materiel_formule_proposee', 'cloud_materiel_formule_prix') LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
    END LOOP;
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_poste\_materiel\_%' LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f);
    END LOOP;
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matdemande\_%' LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_poste_materiel_offre(text) IS 'Service matériel (script 108) : offre proposée au poste (formules et articles validés, prix de vente seulement).';
COMMENT ON FUNCTION cloud_poste_materiel_parc(text) IS 'Service matériel (script 108) : parc de l''officine du certificat, garantie due au pharmacien et garant.';
COMMENT ON FUNCTION cloud_poste_materiel_suivi(text) IS 'Service matériel (script 108) : demandes de devis, devis envoyés et interventions de l''officine du certificat.';
COMMENT ON FUNCTION cloud_poste_materiel_demander_devis(text, bigint, text, jsonb) IS 'Service matériel (script 108) : demande de devis depuis le poste (titulaire), 3 non traitées au plus.';
COMMENT ON FUNCTION cloud_poste_materiel_signaler(text, bigint, bigint, text, text, text) IS 'Service matériel (script 108) : panne signalée depuis le poste, intervention ouverte non affectée, 5 au plus.';
COMMENT ON FUNCTION cloud_ecran_matdemande_devis(text, bigint, text, date, text) IS 'Service matériel (script 108) : devis brouillon créé depuis une demande d''officine (formules dépliées), code de confirmation.';
