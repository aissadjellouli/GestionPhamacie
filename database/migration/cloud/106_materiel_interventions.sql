-- =====================================================================
-- 106 -- Service matériel et installation, lot 4 : interventions et compte « technicien »
--   (étude docs/service-materiel-etude.md § 6, « go lot 4 » du titulaire du 2026-12-08 ; décisions du même jour :
--    * le technicien voit SEULEMENT les interventions que l'éditeur lui affecte ; il renseigne le rapport, sans prix, marges ni autres officines ;
--    * remplacement d'un ordinateur : l'intervention ne se termine que si nos composants sont installés sur le nouvel ordinateur ET retirés de
--      l'ancien, l'ancien passé « retiré » au parc et le nouveau ajouté au parc ;
--    * renvoi au fournisseur alors que sa garantie est finie : permis, avec un avertissement gardé dans le suivi.)
--   Compte « technicien » : troisième rôle des comptes distants (créé par l'éditeur sur l'écran « Comptes », mêmes règles de connexion et
--   de second facteur que les autres rôles). Il n'ouvre AUCUNE fonction cloud_ecran_* de l'éditeur ni du titulaire (elles vérifient le rôle) ;
--   seulement les fonctions cloud_ecran_techinter_* ci-dessous, limitées à ses interventions. Son rapport ne demande pas de code de
--   confirmation (la session a déjà le second facteur) ; il ne termine pas l'intervention (l'éditeur la termine, contrôles compris).
--   Tables (données du central seulement ; aucun droit direct) :
--     * materiel_intervention        : demande (panne, remplacement d'un ordinateur, réinstallation du logiciel) d'une officine, matériel du parc
--                                      concerné, statut (ouverte, prise en charge, chez le fournisseur, terminée, annulée), technicien affecté,
--                                      renvoi au fournisseur (fin de sa garantie notée), rapport, étapes du remplacement d'un ordinateur ;
--     * materiel_intervention_suivi  : historique de chaque intervention (ouverture, affectation, renvoi, retour, rapport, fin, annulation).
--   Fonctions cloud_ecran_matinter_* : session de l'ÉDITEUR, code de confirmation pour toute écriture, contrôles de forme AVANT le code.
--   Fonctions cloud_ecran_techinter_* : session du TECHNICIEN, ses seules interventions.
--   Journal des accès à chaque décision et chaque refus (sans texte saisi).
--   Retour : retour/106_materiel_interventions_retour.sql (données perdues ; refusé s'il reste un compte technicien). Prérequis : 105. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.materiel_parc') IS NULL THEN
        RAISE EXCEPTION 'Script 105 exigé avant 106. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Rôle « technicien » des comptes distants ----
DO $role$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'compte_distant'::regclass AND conname = 'compte_distant_role_check') THEN
        ALTER TABLE compte_distant DROP CONSTRAINT compte_distant_role_check;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'compte_distant'::regclass AND conname = 'ck_compte_distant_role') THEN
        ALTER TABLE compte_distant ADD CONSTRAINT ck_compte_distant_role CHECK (role IN ('editeur', 'titulaire', 'technicien'));
    END IF;
END $role$;

-- Session ouverte d'un technicien ; sinon erreur 42501 (même forme que cloud_ecran_editeur)
-- Garde de rejeu (revue du 2026-12-13) : définition remplacée par le script 132 (contrôle de l'engagement de confidentialité) ;
-- rejouer ce script après 132 ne la ramène pas en arrière (marqueur : la définition en place appelle cloud_engagement_a_jour, du 132).
DO $rejeu$ BEGIN
    IF coalesce(pg_get_functiondef(to_regprocedure('public.cloud_ecran_technicien(text)')), '') LIKE '%cloud_engagement_a_jour%' THEN
        RAISE NOTICE 'cloud_ecran_technicien : définition plus récente (script 132) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_technicien(p_empreinte_jeton text, OUT session_id bigint, OUT compte_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_session_ouverte(p_empreinte_jeton);
    IF v.role <> 'technicien' THEN
        RAISE EXCEPTION 'écran réservé au technicien' USING ERRCODE = '42501';
    END IF;
    session_id := v.session_id; compte_id := v.compte_id;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Création d'un compte depuis l'écran « Comptes » (script 039) : le rôle « technicien » s'ajoute ; le reste est inchangé.
CREATE OR REPLACE FUNCTION cloud_ecran_compte_creer(p_empreinte_jeton text, p_empreinte_code text, p_identifiant text, p_nom text,
                                                    p_role text, p_telephone text, p_email text, p_empreinte_mdp text)
RETURNS TABLE (statut text, compte uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_id uuid;
        v_ident text := lower(btrim(coalesce(p_identifiant, '')));
        v_nom text := btrim(coalesce(p_nom, ''));
        v_tel text := nullif(replace(btrim(coalesce(p_telephone, '')), ' ', ''), '');
        v_email text := nullif(btrim(coalesce(p_email, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_empreinte_mdp IS NULL OR p_empreinte_mdp !~ '^\$2[aby]\$1[2-9]\$[./A-Za-z0-9]{53}$' THEN
        RAISE EXCEPTION 'empreinte BCrypt invalide (coût 12 au moins)' USING ERRCODE = '22023';
    END IF;
    r := CASE WHEN v_ident !~ '^[a-z0-9][a-z0-9._-]{2,59}$' THEN 'identifiant'
              WHEN EXISTS (SELECT 1 FROM compte_distant x WHERE x.identifiant = v_ident) THEN 'existe'
              WHEN length(v_nom) NOT BETWEEN 1 AND 120 THEN 'nom'
              WHEN p_role IS NULL OR p_role NOT IN ('editeur', 'titulaire', 'technicien') THEN 'role'
              WHEN v_tel IS NULL AND v_email IS NULL THEN 'contact'
              WHEN v_email IS NOT NULL AND (length(v_email) > 254 OR v_email !~ '^[^@[:space:]]+@[^@[:space:]]+\.[^@[:space:]]+$') THEN 'email'
              WHEN v_tel IS NOT NULL AND v_tel !~ '^\+?[0-9]{8,15}$' THEN 'telephone' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'compte_cree', 'refus', r);
        RETURN QUERY SELECT r, NULL::uuid; RETURN;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'compte_cree', 'refus', r, NULL);
        RETURN QUERY SELECT r, NULL::uuid; RETURN;
    END IF;
    BEGIN
        INSERT INTO compte_distant (identifiant, nom, role, empreinte_mot_de_passe, telephone, email, cree_par)
        VALUES (v_ident, v_nom, p_role, p_empreinte_mdp, v_tel, v_email, 'écran : éditeur n° ' || left(v.compte_id::text, 8))
        RETURNING id INTO v_id;
    EXCEPTION WHEN unique_violation THEN
        RETURN QUERY SELECT 'existe'::text, NULL::uuid; RETURN;
    END;
    PERFORM cloud_ecran_journaliser(v_id, NULL, NULL, 'compte_cree', 'ok', 'editeur:' || p_role);
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'compte_cree', 'ok', 'compte:' || left(v_id::text, 8),
        'compte ' || p_role || ' n° ' || left(v_id::text, 8) || ' créé depuis l''écran (mot de passe provisoire, à changer à la première connexion)');
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Liste filtrée des comptes (script 089) : le filtre de rôle accepte « technicien » ; le reste est inchangé.
CREATE OR REPLACE FUNCTION cloud_ecran_comptes_liste_filtre(p_empreinte_jeton text, p_texte text, p_role text, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, identifiant text, role text, actif boolean, email_masque text, telephone_masque text,
               derniere_connexion_le timestamptz, mot_de_passe_etat text, provisoire_expire_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_motif text := cloud_ecran_motif_contient(p_texte);
        v_role text := CASE WHEN p_role IN ('titulaire', 'editeur', 'technicien') THEN p_role END;
        v_etat text := CASE WHEN p_etat IN ('actif', 'inactif', 'provisoire', 'provisoire_expire') THEN p_etat END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'liste_comptes', 'ok', NULL);
    RETURN QUERY
        WITH c AS (
            SELECT x.*, CASE WHEN NOT x.mot_de_passe_provisoire THEN NULL
                             WHEN cloud_compte_provisoire_echeance(x.mot_de_passe_change_le, x.cree_le) < now() THEN 'provisoire_expire'
                             ELSE 'provisoire' END AS etat_mdp
            FROM compte_distant x
            WHERE (v_motif IS NULL OR x.identifiant ILIKE v_motif ESCAPE '\' OR x.nom ILIKE v_motif ESCAPE '\')
              AND (v_role IS NULL OR x.role = v_role))
        SELECT count(*) OVER (), c.id, c.identifiant, c.role, c.actif,
               CASE WHEN c.email IS NOT NULL THEN left(c.email, 1) || '***' || substr(c.email, strpos(c.email, '@')) END,
               CASE WHEN c.telephone IS NOT NULL THEN '***' || right(c.telephone, 2) END,
               c.derniere_connexion_le, c.etat_mdp,
               CASE WHEN c.mot_de_passe_provisoire THEN cloud_compte_provisoire_echeance(c.mot_de_passe_change_le, c.cree_le) END
        FROM c
        WHERE v_etat IS NULL
           OR (v_etat = 'actif' AND c.actif AND c.etat_mdp IS NULL)
           OR (v_etat = 'inactif' AND NOT c.actif)
           OR (v_etat = c.etat_mdp)
        ORDER BY c.role, c.identifiant OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- ---- 2. Tables ----
CREATE TABLE IF NOT EXISTS materiel_intervention (
    id                    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    numero                text        NOT NULL UNIQUE CONSTRAINT ck_materiel_intervention_numero CHECK (numero ~ '^I-[0-9]{4}-[0-9]{4,}$'),
    officine_id           uuid        NOT NULL REFERENCES officine (id),
    parc_id               bigint      REFERENCES materiel_parc (id),
    nature                text        NOT NULL CONSTRAINT ck_materiel_intervention_nature CHECK (nature IN ('panne', 'remplacement_poste', 'reinstallation')),
    description           text        NOT NULL CONSTRAINT ck_materiel_intervention_description CHECK (length(description) BETWEEN 3 AND 500
                                          AND description = btrim(description) AND description !~ '[[:cntrl:]<>]'),
    contact               text        CONSTRAINT ck_materiel_intervention_contact CHECK (length(contact) BETWEEN 2 AND 120 AND contact = btrim(contact)
                                          AND contact !~ '[[:cntrl:]<>]'),
    statut                text        NOT NULL DEFAULT 'ouverte' CONSTRAINT ck_materiel_intervention_statut
                                          CHECK (statut IN ('ouverte', 'prise_en_charge', 'chez_fournisseur', 'terminee', 'annulee')),
    technicien_id         uuid        REFERENCES compte_distant (id),
    pris_le               timestamptz,
    renvoye_le            timestamptz,
    renvoi_fin_garantie   date,
    renvoi_hors_garantie  boolean,
    rapport_constat       text        CONSTRAINT ck_materiel_intervention_constat CHECK (length(rapport_constat) BETWEEN 3 AND 500 AND rapport_constat !~ '[[:cntrl:]<>]'),
    rapport_travail       text        CONSTRAINT ck_materiel_intervention_travail CHECK (length(rapport_travail) BETWEEN 3 AND 500 AND rapport_travail !~ '[[:cntrl:]<>]'),
    rapport_piece         text        CONSTRAINT ck_materiel_intervention_piece CHECK (length(rapport_piece) BETWEEN 2 AND 120 AND rapport_piece !~ '[[:cntrl:]<>]'),
    rapport_duree_minutes integer     CONSTRAINT ck_materiel_intervention_duree CHECK (rapport_duree_minutes BETWEEN 1 AND 1440),
    rapport_essais        text[]      NOT NULL DEFAULT '{}' CONSTRAINT ck_materiel_intervention_essais
                                          CHECK (rapport_essais <@ ARRAY['logiciel', 'impression', 'tiroir', 'lecteur', 'reseau', 'onduleur']::text[]),
    rapport_fini          boolean     NOT NULL DEFAULT false,
    rapport_le            timestamptz,
    rapport_par           uuid        REFERENCES compte_distant (id),
    composants_installes  boolean     NOT NULL DEFAULT false,
    composants_retires    boolean     NOT NULL DEFAULT false,
    nouveau_parc_id       bigint      REFERENCES materiel_parc (id),
    terminee_le           timestamptz,
    annulee_le            timestamptz,
    annule_motif          text        CONSTRAINT ck_materiel_intervention_motif CHECK (length(annule_motif) BETWEEN 3 AND 300 AND annule_motif !~ '[[:cntrl:]<>]'),
    cree_le               timestamptz NOT NULL DEFAULT now(),
    cree_par              uuid        REFERENCES compte_distant (id),
    modifie_le            timestamptz,
    CONSTRAINT ck_materiel_intervention_poste CHECK (nature <> 'remplacement_poste' OR parc_id IS NOT NULL),
    CONSTRAINT ck_materiel_intervention_nouveau CHECK (nouveau_parc_id IS NULL OR nouveau_parc_id IS DISTINCT FROM parc_id),
    CONSTRAINT ck_materiel_intervention_terminee CHECK ((statut = 'terminee') = (terminee_le IS NOT NULL)),
    CONSTRAINT ck_materiel_intervention_annulee CHECK ((statut = 'annulee') = (annulee_le IS NOT NULL AND annule_motif IS NOT NULL)),
    CONSTRAINT ck_materiel_intervention_rapport CHECK ((rapport_le IS NULL) = (rapport_constat IS NULL) AND (rapport_le IS NULL) = (rapport_travail IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_materiel_intervention_officine ON materiel_intervention (officine_id, id DESC);
CREATE INDEX IF NOT EXISTS ix_materiel_intervention_parc ON materiel_intervention (parc_id) WHERE parc_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_materiel_intervention_technicien ON materiel_intervention (technicien_id, id DESC) WHERE technicien_id IS NOT NULL;
COMMENT ON TABLE materiel_intervention IS 'Service matériel (script 106) : interventions (panne, remplacement d''un ordinateur, réinstallation), rapport du technicien ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS materiel_intervention_suivi (
    id               bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    intervention_id  bigint      NOT NULL REFERENCES materiel_intervention (id),
    le               timestamptz NOT NULL DEFAULT now(),
    par              uuid        REFERENCES compte_distant (id),
    evenement        text        NOT NULL CONSTRAINT ck_materiel_intervention_suivi_evenement
                                     CHECK (evenement IN ('ouverte', 'affectee', 'renvoyee', 'retour', 'rapport', 'parc', 'terminee', 'annulee')),
    detail           text        CONSTRAINT ck_materiel_intervention_suivi_detail CHECK (length(detail) BETWEEN 1 AND 300 AND detail !~ '[[:cntrl:]<>]')
);
CREATE INDEX IF NOT EXISTS ix_materiel_intervention_suivi ON materiel_intervention_suivi (intervention_id, id);
COMMENT ON TABLE materiel_intervention_suivi IS 'Service matériel (script 106) : historique de chaque intervention ; aucun droit direct.';

DO $droits$
DECLARE r text; t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['materiel_intervention', 'materiel_intervention_suivi'] LOOP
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

-- ---- 3. Fonctions internes ----
-- Ligne de suivi (interne : appelée par les fonctions des écrans seulement)
CREATE OR REPLACE FUNCTION cloud_materiel_intervention_suivre(p_intervention bigint, p_par uuid, p_evenement text, p_detail text)
RETURNS void LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
    INSERT INTO materiel_intervention_suivi (intervention_id, par, evenement, detail) VALUES (p_intervention, p_par, p_evenement, left(p_detail, 300))
$$;

-- Texte court d'un matériel du parc : « Type · Marque Modèle · n° série » (pour les listes)
CREATE OR REPLACE FUNCTION cloud_materiel_parc_libelle(p_parc bigint)
RETURNS text LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT ma.nom || ' ' || mo.nom || ' · n° ' || x.numero_serie
    FROM materiel_parc x JOIN materiel_modele mo ON mo.id = x.modele_id JOIN materiel_marque ma ON ma.id = mo.marque_id WHERE x.id = p_parc
$$;

-- Rapport (commun à l'éditeur et au technicien) : contrôles de forme. Retourne NULL si tout va bien, sinon le statut du refus.
CREATE OR REPLACE FUNCTION cloud_materiel_rapport_refus(p_constat text, p_travail text, p_piece text, p_duree integer, p_essais text[])
RETURNS text LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT CASE WHEN length(btrim(coalesce(p_constat, ''))) NOT BETWEEN 3 AND 500 OR p_constat ~ '[[:cntrl:]<>]' THEN 'constat'
                WHEN length(btrim(coalesce(p_travail, ''))) NOT BETWEEN 3 AND 500 OR p_travail ~ '[[:cntrl:]<>]' THEN 'travail'
                WHEN nullif(btrim(coalesce(p_piece, '')), '') IS NOT NULL AND (length(btrim(p_piece)) NOT BETWEEN 2 AND 120 OR p_piece ~ '[[:cntrl:]<>]') THEN 'piece'
                WHEN p_duree IS NOT NULL AND p_duree NOT BETWEEN 1 AND 1440 THEN 'duree'
                WHEN NOT (coalesce(p_essais, '{}'::text[]) <@ ARRAY['logiciel', 'impression', 'tiroir', 'lecteur', 'reseau', 'onduleur']::text[]) THEN 'essais' END
$$;

-- Écriture du rapport (interne) : après les contrôles de l'appelant
CREATE OR REPLACE FUNCTION cloud_materiel_rapport_ecrire(p_intervention bigint, p_par uuid, p_constat text, p_travail text, p_piece text, p_duree integer,
    p_essais text[], p_fini boolean, p_installes boolean, p_retires boolean)
RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    UPDATE materiel_intervention i SET rapport_constat = btrim(p_constat), rapport_travail = btrim(p_travail), rapport_piece = nullif(btrim(coalesce(p_piece, '')), ''),
           rapport_duree_minutes = p_duree, rapport_essais = ARRAY(SELECT DISTINCT e FROM unnest(coalesce(p_essais, '{}'::text[])) e ORDER BY e),
           rapport_fini = coalesce(p_fini, false), rapport_le = now(), rapport_par = p_par,
           composants_installes = coalesce(p_installes, false), composants_retires = coalesce(p_retires, false), modifie_le = now()
    WHERE i.id = p_intervention;
    PERFORM cloud_materiel_intervention_suivre(p_intervention, p_par, 'rapport',
        CASE WHEN coalesce(p_fini, false) THEN 'rapport rempli, travail fini' ELSE 'rapport rempli, travail en cours' END);
END $$;

-- ---- 4. Écrans de l'éditeur : lectures ----
-- Liste filtrée et paginée. p_statut : 'en_cours' (ni terminée ni annulée) ou un statut ; p_parc : historique d'un matériel ; p_officine : d'une officine.
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_liste(p_empreinte_jeton text, p_texte text, p_statut text, p_nature text, p_officine uuid, p_parc bigint,
    p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, numero text, officine text, nature text, statut text, materiel text, technicien text, cree_le timestamptz,
               terminee_le timestamptz, rapport_fini boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_motif text := cloud_ecran_motif_contient(p_texte);
        v_statut text := CASE WHEN p_statut IN ('en_cours', 'ouverte', 'prise_en_charge', 'chez_fournisseur', 'terminee', 'annulee') THEN p_statut END;
        v_nature text := CASE WHEN p_nature IN ('panne', 'remplacement_poste', 'reinstallation') THEN p_nature END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), i.id, i.numero, o.libelle, i.nature, i.statut, cloud_materiel_parc_libelle(i.parc_id), t.nom, i.cree_le, i.terminee_le, i.rapport_fini
        FROM materiel_intervention i JOIN officine o ON o.id = i.officine_id LEFT JOIN compte_distant t ON t.id = i.technicien_id
        WHERE (v_motif IS NULL OR i.numero ILIKE v_motif ESCAPE '\' OR o.libelle ILIKE v_motif ESCAPE '\' OR t.nom ILIKE v_motif ESCAPE '\')
          AND (v_statut IS NULL OR (v_statut = 'en_cours' AND i.statut NOT IN ('terminee', 'annulee')) OR i.statut = v_statut)
          AND (v_nature IS NULL OR i.nature = v_nature)
          AND (p_officine IS NULL OR i.officine_id = p_officine)
          AND (p_parc IS NULL OR i.parc_id = p_parc OR i.nouveau_parc_id = p_parc)
        ORDER BY i.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Fiche d'une intervention (tout, pour l'éditeur)
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_fiche(p_empreinte_jeton text, p_intervention bigint)
RETURNS TABLE (id bigint, numero text, officine_id uuid, officine text, parc_id bigint, materiel text, type_materiel text, parc_etat text, nature text,
               description text, contact text, statut text, technicien_id uuid, technicien text, pris_le timestamptz, fournisseur text,
               fin_garantie_fournisseur date, renvoye_le timestamptz, renvoi_fin_garantie date, renvoi_hors_garantie boolean, rapport_constat text,
               rapport_travail text, rapport_piece text, rapport_duree_minutes integer, rapport_essais text[], rapport_fini boolean, rapport_le timestamptz,
               rapport_par text, composants_installes boolean, composants_retires boolean, nouveau_parc_id bigint, nouveau_materiel text,
               terminee_le timestamptz, annulee_le timestamptz, annule_motif text, cree_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_intervention_fiche', 'ok', 'intervention:' || coalesce(p_intervention, 0));
    RETURN QUERY
        SELECT i.id, i.numero, i.officine_id, o.libelle, i.parc_id, cloud_materiel_parc_libelle(i.parc_id), mo.type_materiel, x.etat, i.nature,
               i.description, i.contact, i.statut, i.technicien_id, t.nom, i.pris_le, f.raison_sociale,
               cloud_materiel_fin_garantie(x.pose_le, x.garantie_fournisseur_mois), i.renvoye_le, i.renvoi_fin_garantie, i.renvoi_hors_garantie,
               i.rapport_constat, i.rapport_travail, i.rapport_piece, i.rapport_duree_minutes, i.rapport_essais, i.rapport_fini, i.rapport_le, rp.nom,
               i.composants_installes, i.composants_retires, i.nouveau_parc_id, cloud_materiel_parc_libelle(i.nouveau_parc_id),
               i.terminee_le, i.annulee_le, i.annule_motif, i.cree_le
        FROM materiel_intervention i JOIN officine o ON o.id = i.officine_id
             LEFT JOIN materiel_parc x ON x.id = i.parc_id LEFT JOIN materiel_modele mo ON mo.id = x.modele_id
             LEFT JOIN materiel_fournisseur f ON f.id = x.fournisseur_id
             LEFT JOIN compte_distant t ON t.id = i.technicien_id LEFT JOIN compte_distant rp ON rp.id = i.rapport_par
        WHERE i.id = p_intervention;
END $$;

-- Historique d'une intervention (éditeur)
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_suivi(p_empreinte_jeton text, p_intervention bigint)
RETURNS TABLE (le timestamptz, par text, evenement text, detail text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT s.le, c.nom, s.evenement, s.detail FROM materiel_intervention_suivi s LEFT JOIN compte_distant c ON c.id = s.par
                 WHERE s.intervention_id = p_intervention ORDER BY s.id;
END $$;

-- Techniciens actifs (choix de l'affectation)
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_techniciens(p_empreinte_jeton text)
RETURNS TABLE (id uuid, nom text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT c.id, c.nom FROM compte_distant c WHERE c.role = 'technicien' AND c.actif ORDER BY lower(c.nom), c.id;
END $$;

-- Matériel non retiré d'une officine (choix du matériel concerné, et du nouvel ordinateur d'un remplacement)
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_parc_officine(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (id bigint, type_materiel text, materiel text, emplacement text, etat text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT x.id, mo.type_materiel, cloud_materiel_parc_libelle(x.id), x.emplacement, x.etat
                 FROM materiel_parc x JOIN materiel_modele mo ON mo.id = x.modele_id
                 WHERE x.officine_id = p_officine AND x.etat <> 'retire' ORDER BY mo.type_materiel, x.id LIMIT 200;
END $$;

-- ---- 5. Écrans de l'éditeur : écritures (code de confirmation exigé) ----
-- Ouverture. Statuts : ok, officine (inconnue ou résiliée), nature, parc (inconnu, d'une autre officine ou retiré ; absent pour un remplacement ;
-- pas un ordinateur pour un remplacement), description, contact, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_ouvrir(p_empreinte_jeton text, p_officine uuid, p_parc bigint, p_nature text, p_description text,
    p_contact text, p_empreinte_code text)
RETURNS TABLE (statut text, id bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record; v_id bigint; v_annee text := to_char(current_date, 'YYYY'); v_rang int;
        v_description text := btrim(coalesce(p_description, ''));
        v_contact text := nullif(btrim(coalesce(p_contact, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_parc IS NOT NULL THEN
        SELECT m.id, m.officine_id, m.etat, mo.type_materiel INTO x FROM materiel_parc m JOIN materiel_modele mo ON mo.id = m.modele_id WHERE m.id = p_parc;
    END IF;
    r := CASE WHEN p_officine IS NULL OR NOT EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NULL) THEN 'officine'
              WHEN p_nature IS NULL OR p_nature NOT IN ('panne', 'remplacement_poste', 'reinstallation') THEN 'nature'
              WHEN p_parc IS NOT NULL AND (x.id IS NULL OR x.officine_id <> p_officine OR x.etat = 'retire') THEN 'parc'
              WHEN p_nature = 'remplacement_poste' AND (p_parc IS NULL OR x.type_materiel <> 'ordinateur') THEN 'parc'
              WHEN length(v_description) NOT BETWEEN 3 AND 500 OR v_description ~ '[[:cntrl:]<>]' THEN 'description'
              WHEN v_contact IS NOT NULL AND (length(v_contact) NOT BETWEEN 2 AND 120 OR v_contact ~ '[[:cntrl:]<>]') THEN 'contact' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_intervention', 'refus', 'ouvrir:' || r);
        RETURN QUERY SELECT r, NULL::bigint; RETURN;
    END IF;
    PERFORM pg_advisory_xact_lock(hashtext('materiel_intervention_numero'));
    SELECT coalesce(max(substring(i.numero FROM 8)::int), 0) + 1 INTO v_rang FROM materiel_intervention i WHERE i.numero LIKE 'I-' || v_annee || '-%';
    INSERT INTO materiel_intervention (numero, officine_id, parc_id, nature, description, contact, cree_par)
    VALUES ('I-' || v_annee || '-' || lpad(v_rang::text, 4, '0'), p_officine, p_parc, p_nature, v_description, v_contact, v.compte_id)
    RETURNING materiel_intervention.id INTO v_id;
    PERFORM cloud_materiel_intervention_suivre(v_id, v.compte_id, 'ouverte', NULL);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'materiel_intervention', 'ok', 'ouverte:' || v_id);
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Affectation à un technicien (ou prise en charge par l'éditeur lui-même : p_technicien NULL). Statuts : ok, inconnu, fige (terminée ou annulée),
-- technicien (inconnu, inactif ou pas technicien), puis ceux du code. Une intervention ouverte passe « prise en charge ».
-- Garde de rejeu (revue du 2026-12-13) : définition remplacée par le script 132 (contrôle de l'engagement de confidentialité) ;
-- rejouer ce script après 132 ne la ramène pas en arrière (marqueur : la définition en place appelle cloud_engagement_a_jour, du 132).
DO $rejeu$ BEGIN
    IF coalesce(pg_get_functiondef(to_regprocedure('public.cloud_ecran_matinter_affecter(text,bigint,uuid,text)')), '') LIKE '%cloud_engagement_a_jour%' THEN
        RAISE NOTICE 'cloud_ecran_matinter_affecter : définition plus récente (script 132) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_affecter(p_empreinte_jeton text, p_intervention bigint, p_technicien uuid, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record; v_nom text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT i.id, i.statut, i.officine_id INTO x FROM materiel_intervention i WHERE i.id = p_intervention FOR UPDATE;
    IF p_technicien IS NOT NULL THEN SELECT c.nom INTO v_nom FROM compte_distant c WHERE c.id = p_technicien AND c.role = 'technicien' AND c.actif; END IF;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.statut IN ('terminee', 'annulee') THEN 'fige'
              WHEN p_technicien IS NOT NULL AND v_nom IS NULL THEN 'technicien' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_intervention', 'refus', 'affecter:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_intervention i SET technicien_id = p_technicien, statut = CASE WHEN i.statut = 'ouverte' THEN 'prise_en_charge' ELSE i.statut END,
           pris_le = coalesce(i.pris_le, now()), modifie_le = now()
    WHERE i.id = p_intervention;
    PERFORM cloud_materiel_intervention_suivre(p_intervention, v.compte_id, 'affectee',
        CASE WHEN v_nom IS NULL THEN 'prise en charge par l''éditeur' ELSE 'affectée à ' || v_nom END);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'materiel_intervention', 'ok', 'affectee:' || p_intervention);
    RETURN QUERY SELECT 'ok'::text;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Renvoi au fournisseur sous garantie. Statuts : ok, inconnu, etape (ni ouverte ni prise en charge), parc (aucun matériel), fournisseur (matériel sans
-- fournisseur), note, puis ceux du code. Garantie du fournisseur finie ou absente : PERMIS (décision du 2026-12-08), hors_garantie vrai, noté au suivi.
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_renvoyer(p_empreinte_jeton text, p_intervention bigint, p_note text, p_empreinte_code text)
RETURNS TABLE (statut text, hors_garantie boolean, fin_garantie date)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record; v_fin date; v_hors boolean;
        v_note text := nullif(btrim(coalesce(p_note, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT i.id, i.statut, i.officine_id, i.parc_id, m.fournisseur_id, m.pose_le, m.garantie_fournisseur_mois, f.raison_sociale INTO x
    FROM materiel_intervention i LEFT JOIN materiel_parc m ON m.id = i.parc_id LEFT JOIN materiel_fournisseur f ON f.id = m.fournisseur_id
    WHERE i.id = p_intervention FOR UPDATE OF i;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.statut NOT IN ('ouverte', 'prise_en_charge') THEN 'etape'
              WHEN x.parc_id IS NULL THEN 'parc'
              WHEN x.fournisseur_id IS NULL THEN 'fournisseur'
              WHEN v_note IS NOT NULL AND (length(v_note) > 300 OR v_note ~ '[[:cntrl:]<>]') THEN 'note' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_intervention', 'refus', 'renvoyer:' || r);
        RETURN QUERY SELECT r, NULL::boolean, NULL::date; RETURN;
    END IF;
    v_fin := cloud_materiel_fin_garantie(x.pose_le, x.garantie_fournisseur_mois);
    v_hors := v_fin IS NULL OR v_fin < current_date;
    UPDATE materiel_intervention i SET statut = 'chez_fournisseur', renvoye_le = now(), renvoi_fin_garantie = v_fin, renvoi_hors_garantie = v_hors,
           pris_le = coalesce(i.pris_le, now()), modifie_le = now()
    WHERE i.id = p_intervention;
    PERFORM cloud_materiel_intervention_suivre(p_intervention, v.compte_id, 'renvoyee',
        'renvoyée à ' || x.raison_sociale || CASE WHEN v_fin IS NULL THEN ' ; aucune garantie du fournisseur'
                                                   WHEN v_hors THEN ' ; garantie du fournisseur finie le ' || to_char(v_fin, 'DD/MM/YYYY')
                                                   ELSE ' ; sous garantie jusqu''au ' || to_char(v_fin, 'DD/MM/YYYY') END
        || coalesce(' ; ' || v_note, ''));
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'materiel_intervention', 'ok',
        'renvoyee:' || p_intervention || CASE WHEN v_hors THEN ':hors_garantie' ELSE '' END);
    RETURN QUERY SELECT 'ok'::text, v_hors, v_fin;
END $$;

-- Retour du fournisseur. Statuts : ok, inconnu, etape (pas chez le fournisseur), note, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_retour(p_empreinte_jeton text, p_intervention bigint, p_note text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record;
        v_note text := nullif(btrim(coalesce(p_note, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT i.id, i.statut, i.officine_id INTO x FROM materiel_intervention i WHERE i.id = p_intervention FOR UPDATE;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.statut <> 'chez_fournisseur' THEN 'etape'
              WHEN v_note IS NOT NULL AND (length(v_note) > 300 OR v_note ~ '[[:cntrl:]<>]') THEN 'note' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_intervention', 'refus', 'retour:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_intervention i SET statut = 'prise_en_charge', modifie_le = now() WHERE i.id = p_intervention;
    PERFORM cloud_materiel_intervention_suivre(p_intervention, v.compte_id, 'retour', coalesce('retour du fournisseur ; ' || v_note, 'retour du fournisseur'));
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'materiel_intervention', 'ok', 'retour:' || p_intervention);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Rapport rempli par l'éditeur (même contenu que celui du technicien). Statuts : ok, inconnu, etape (ni prise en charge ni chez le fournisseur),
-- constat, travail, piece, duree, essais, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_rapport(p_empreinte_jeton text, p_intervention bigint, p_constat text, p_travail text, p_piece text,
    p_duree integer, p_essais text[], p_fini boolean, p_installes boolean, p_retires boolean, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT i.id, i.statut, i.officine_id INTO x FROM materiel_intervention i WHERE i.id = p_intervention FOR UPDATE;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.statut NOT IN ('prise_en_charge', 'chez_fournisseur') THEN 'etape'
              ELSE cloud_materiel_rapport_refus(p_constat, p_travail, p_piece, p_duree, p_essais) END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_intervention', 'refus', 'rapport:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    PERFORM cloud_materiel_rapport_ecrire(p_intervention, v.compte_id, p_constat, p_travail, p_piece, p_duree, p_essais, p_fini, p_installes, p_retires);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'materiel_intervention', 'ok', 'rapport:' || p_intervention);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Remplacement d'un ordinateur : nouvel ordinateur posé au parc (p_nouveau NULL pour l'enlever). Statuts : ok, inconnu, nature (pas un remplacement),
-- fige (terminée ou annulée), parc (inconnu, d'une autre officine, retiré, l'ancien lui-même ou pas un ordinateur), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_nouveau_poste(p_empreinte_jeton text, p_intervention bigint, p_nouveau bigint, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record; n record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT i.id, i.statut, i.nature, i.officine_id, i.parc_id INTO x FROM materiel_intervention i WHERE i.id = p_intervention FOR UPDATE;
    IF p_nouveau IS NOT NULL THEN
        SELECT m.id, m.officine_id, m.etat, mo.type_materiel INTO n FROM materiel_parc m JOIN materiel_modele mo ON mo.id = m.modele_id WHERE m.id = p_nouveau;
    END IF;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.nature <> 'remplacement_poste' THEN 'nature'
              WHEN x.statut IN ('terminee', 'annulee') THEN 'fige'
              WHEN p_nouveau IS NOT NULL AND (n.id IS NULL OR n.officine_id <> x.officine_id OR n.etat = 'retire' OR n.id = x.parc_id
                                               OR n.type_materiel <> 'ordinateur') THEN 'parc' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_intervention', 'refus', 'nouveau_poste:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_intervention i SET nouveau_parc_id = p_nouveau, modifie_le = now() WHERE i.id = p_intervention;
    PERFORM cloud_materiel_intervention_suivre(p_intervention, v.compte_id, 'parc',
        CASE WHEN p_nouveau IS NULL THEN 'nouvel ordinateur retiré de l''intervention' ELSE 'nouvel ordinateur : ' || cloud_materiel_parc_libelle(p_nouveau) END);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'materiel_intervention', 'ok', 'nouveau_poste:' || p_intervention);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Fin de l'intervention. Statuts : ok, inconnu, etape (pas prise en charge : ouverte, chez le fournisseur, terminée ou annulée), rapport (absent ou
-- travail pas fini), installes (nos composants pas installés : remplacement ou réinstallation), retires (pas retirés de l'ancien ordinateur),
-- ancien (ancien ordinateur pas « retiré » au parc), nouveau (nouvel ordinateur pas ajouté au parc ou retiré), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_terminer(p_empreinte_jeton text, p_intervention bigint, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT i.*, a.etat AS ancien_etat, n.etat AS nouveau_etat INTO x
    FROM materiel_intervention i LEFT JOIN materiel_parc a ON a.id = i.parc_id LEFT JOIN materiel_parc n ON n.id = i.nouveau_parc_id
    WHERE i.id = p_intervention FOR UPDATE OF i;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.statut <> 'prise_en_charge' THEN 'etape'
              WHEN x.rapport_le IS NULL OR NOT x.rapport_fini THEN 'rapport'
              WHEN x.nature IN ('remplacement_poste', 'reinstallation') AND NOT x.composants_installes THEN 'installes'
              WHEN x.nature = 'remplacement_poste' AND NOT x.composants_retires THEN 'retires'
              WHEN x.nature = 'remplacement_poste' AND x.ancien_etat IS DISTINCT FROM 'retire' THEN 'ancien'
              WHEN x.nature = 'remplacement_poste' AND (x.nouveau_parc_id IS NULL OR x.nouveau_etat = 'retire') THEN 'nouveau' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_intervention', 'refus', 'terminer:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_intervention i SET statut = 'terminee', terminee_le = now(), modifie_le = now() WHERE i.id = p_intervention;
    PERFORM cloud_materiel_intervention_suivre(p_intervention, v.compte_id, 'terminee', NULL);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'materiel_intervention', 'ok', 'terminee:' || p_intervention);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Annulation (motif obligatoire). Statuts : ok, inconnu, fige (déjà terminée ou annulée), motif, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_annuler(p_empreinte_jeton text, p_intervention bigint, p_motif text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record;
        v_motif text := btrim(coalesce(p_motif, ''));
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT i.id, i.statut, i.officine_id INTO x FROM materiel_intervention i WHERE i.id = p_intervention FOR UPDATE;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.statut IN ('terminee', 'annulee') THEN 'fige'
              WHEN length(v_motif) NOT BETWEEN 3 AND 300 OR v_motif ~ '[[:cntrl:]<>]' THEN 'motif' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_intervention', 'refus', 'annuler:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_intervention i SET statut = 'annulee', annulee_le = now(), annule_motif = v_motif, modifie_le = now() WHERE i.id = p_intervention;
    PERFORM cloud_materiel_intervention_suivre(p_intervention, v.compte_id, 'annulee', v_motif);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'materiel_intervention', 'ok', 'annulee:' || p_intervention);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 6. Écrans du technicien : ses interventions seulement ----
-- Liste. p_statut : 'en_cours' (par défaut : ni terminée ni annulée) ou 'terminee'. Ni prix, ni fournisseur.
CREATE OR REPLACE FUNCTION cloud_ecran_techinter_liste(p_empreinte_jeton text, p_statut text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, numero text, officine text, nature text, statut text, materiel text, cree_le timestamptz, rapport_fini boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_finies boolean := p_statut = 'terminee';
BEGIN
    SELECT * INTO v FROM cloud_ecran_technicien(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'technicien_interventions', 'ok', NULL);
    RETURN QUERY
        SELECT count(*) OVER (), i.id, i.numero, o.libelle, i.nature, i.statut, cloud_materiel_parc_libelle(i.parc_id), i.cree_le, i.rapport_fini
        FROM materiel_intervention i JOIN officine o ON o.id = i.officine_id
        WHERE i.technicien_id = v.compte_id
          AND (CASE WHEN v_finies THEN i.statut IN ('terminee', 'annulee') ELSE i.statut NOT IN ('terminee', 'annulee') END)
        ORDER BY i.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Fiche d'une de SES interventions (aucune ligne sinon) : officine, matériel, demande, contact, rapport ; ni prix, ni marges, ni fournisseur.
CREATE OR REPLACE FUNCTION cloud_ecran_techinter_fiche(p_empreinte_jeton text, p_intervention bigint)
RETURNS TABLE (id bigint, numero text, officine text, materiel text, type_materiel text, emplacement text, nature text, description text, contact text,
               statut text, rapport_constat text, rapport_travail text, rapport_piece text, rapport_duree_minutes integer, rapport_essais text[],
               rapport_fini boolean, rapport_le timestamptz, composants_installes boolean, composants_retires boolean, cree_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_technicien(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'technicien_intervention_fiche', 'ok', 'intervention:' || coalesce(p_intervention, 0));
    RETURN QUERY
        SELECT i.id, i.numero, o.libelle, cloud_materiel_parc_libelle(i.parc_id), mo.type_materiel, x.emplacement, i.nature, i.description, i.contact,
               i.statut, i.rapport_constat, i.rapport_travail, i.rapport_piece, i.rapport_duree_minutes, i.rapport_essais, i.rapport_fini, i.rapport_le,
               i.composants_installes, i.composants_retires, i.cree_le
        FROM materiel_intervention i JOIN officine o ON o.id = i.officine_id
             LEFT JOIN materiel_parc x ON x.id = i.parc_id LEFT JOIN materiel_modele mo ON mo.id = x.modele_id
        WHERE i.id = p_intervention AND i.technicien_id = v.compte_id;
END $$;

-- Rapport du technicien (sans code de confirmation). Statuts : ok, inconnu (pas une de ses interventions), etape (pas prise en charge),
-- constat, travail, piece, duree, essais.
CREATE OR REPLACE FUNCTION cloud_ecran_techinter_rapport(p_empreinte_jeton text, p_intervention bigint, p_constat text, p_travail text, p_piece text,
    p_duree integer, p_essais text[], p_fini boolean, p_installes boolean, p_retires boolean)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_technicien(p_empreinte_jeton);
    SELECT i.id, i.statut, i.officine_id INTO x FROM materiel_intervention i WHERE i.id = p_intervention AND i.technicien_id = v.compte_id FOR UPDATE;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.statut <> 'prise_en_charge' THEN 'etape'
              ELSE cloud_materiel_rapport_refus(p_constat, p_travail, p_piece, p_duree, p_essais) END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'technicien_rapport', 'refus', r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    PERFORM cloud_materiel_rapport_ecrire(p_intervention, v.compte_id, p_constat, p_travail, p_piece, p_duree, p_essais, p_fini, p_installes, p_retires);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'technicien_rapport', 'ok', 'intervention:' || p_intervention);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 7. Droits : rien pour PUBLIC ; fonctions internes à personne ; écrans seulement pour les fonctions des écrans ----
REVOKE ALL ON FUNCTION cloud_materiel_intervention_suivre(bigint, uuid, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION cloud_materiel_parc_libelle(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION cloud_materiel_rapport_refus(text, text, text, integer, text[]) FROM PUBLIC;
REVOKE ALL ON FUNCTION cloud_materiel_rapport_ecrire(bigint, uuid, text, text, text, integer, text[], boolean, boolean, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION cloud_ecran_technicien(text) FROM PUBLIC;
DO $droits_fonctions$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
             AND (p.proname LIKE 'cloud\_ecran\_matinter\_%' OR p.proname LIKE 'cloud\_ecran\_techinter\_%') LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $droits_fonctions$;
REVOKE ALL ON FUNCTION cloud_ecran_compte_creer(text, text, text, text, text, text, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_compte_creer(text, text, text, text, text, text, text, text) TO pharma_cloud_ecrans;
REVOKE ALL ON FUNCTION cloud_ecran_comptes_liste_filtre(text, text, text, text, int, int) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_comptes_liste_filtre(text, text, text, text, int, int) TO pharma_cloud_ecrans;

DO $rejeu$ BEGIN
    IF coalesce(pg_get_functiondef(to_regprocedure('public.cloud_ecran_technicien(text)')), '') NOT LIKE '%cloud_engagement_a_jour%' THEN
        EXECUTE 'COMMENT ON FUNCTION cloud_ecran_technicien(text) IS ''Session ouverte d''''un compte technicien (script 106), sinon erreur 42501.'';';
    END IF;
END $rejeu$;
COMMENT ON FUNCTION cloud_ecran_compte_creer(text, text, text, text, text, text, text, text) IS 'Compte distant (éditeur, titulaire ou technicien) créé par l''éditeur depuis l''écran « Comptes » (mot de passe provisoire, code de confirmation), scripts 039 et 106.';
