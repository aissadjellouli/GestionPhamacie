-- =====================================================================
-- 229 -- Vente en instance d'ordonnance (décisions du titulaire du 2026-12-09, V1 à V4, et réponses Q1 à Q6 ; « go lot 3 »)
--   Un patient connu (fiche obligatoire, créée sur place si besoin) prend un médicament de liste I ou II sans ordonnance ; il revient
--   plus tard avec l'ordonnance : la vente est reprise à la Caisse (tiers payant ou libre, prix du jour de la reprise) et le reste de
--   l'ordonnance lui est délivré.
--   * vente_instance       : une instance = un patient bénéficiaire (l'ayant droit lui-même, pas seulement le porteur de la carte),
--                            un numéro INS-AAAA-NNNNN sans trou par année, une date limite, un état (ouverte, régularisée, vendue sans
--                            ordonnance, rendue, perdue, annulée). Rien n'est payé à la prise (V1). Jamais supprimée : une instance
--                            saisie par erreur est annulée avec un motif.
--   * vente_instance_ligne : lot, boîtes, valeur d'une boîte à la prise (PPA + SHP, pour les limites ; le prix appliqué à la reprise est
--                            celui du jour, Q3), mouvement de sortie du stock (les boîtes sortent du stock à la prise, lot tracé). Ajout
--                            seul ; seul le sort de la ligne (régularisée, vendue, rendue, perdue, annulée) se renseigne une fois, avec
--                            le mouvement de remise en stock s'il y en a un.
--   * parametre_instance   : réglages du titulaire : instances ouvertes par patient (1 par défaut), montant par patient (5 000 DA par
--                            défaut), durée maximale (30 jours par défaut, de 1 à 90), tiers payant des boîtes prises avant la date de
--                            l'ordonnance (Q2, NON par défaut).
--   * Types de mouvement de stock « instance_sortie » (−, à la prise) et « instance_retour » (+, remise en stock : reprise, médicament
--     rendu intact, annulation). Les psychotropes et stupéfiants sont exclus (V3) : le registre des psychotropes refuse ces deux types.
--   * Droit « caisse.vente_instance » (V4) : titulaire et pharmacien assistant au départ ; un autre employé fait valider par le code d'un
--     ayant droit.
--   Tables locales, jamais envoyées au serveur central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/229_vente_en_instance_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 228.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.demande_confrere_recue') IS NULL OR to_regclass('public.sync_table') IS NULL
       OR to_regclass('public.vente') IS NULL OR to_regclass('public.patient') IS NULL THEN
        RAISE EXCEPTION 'Passer 228_synchronisation_perimetre_reseau.sql avant 229. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Types de mouvement de stock (liste refaite seulement si la valeur du script manque)
-- ---------------------------------------------------------------------
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'mouvement_stock_type_check' AND pg_get_constraintdef(oid) LIKE '%''instance_retour''%') THEN
        ALTER TABLE mouvement_stock DROP CONSTRAINT IF EXISTS mouvement_stock_type_check;
        ALTER TABLE mouvement_stock ADD CONSTRAINT mouvement_stock_type_check CHECK (type = ANY (ARRAY['entree', 'vente', 'retour_client',
            'retour_fournisseur', 'perime', 'casse', 'ajustement_inventaire', 'destruction', 'echantillon', 'manquant_reception',
            'echange_donne', 'echange_recu', 'instance_sortie', 'instance_retour']));
    END IF;
END $garde$;

-- ---------------------------------------------------------------------
-- 2. Réglages du titulaire
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS parametre_instance (
    id                              integer       PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    instances_max_par_patient       integer       NOT NULL DEFAULT 1 CHECK (instances_max_par_patient BETWEEN 1 AND 10),
    montant_max_par_patient         numeric(12,2) NOT NULL DEFAULT 5000 CHECK (montant_max_par_patient > 0 AND montant_max_par_patient <= 10000000),
    duree_max_jours                 integer       NOT NULL DEFAULT 30 CHECK (duree_max_jours BETWEEN 1 AND 90),
    tiers_payant_avant_ordonnance   boolean       NOT NULL DEFAULT false,
    modifie_le                      timestamptz,
    modifie_par                     bigint        REFERENCES utilisateur (id)
);
COMMENT ON TABLE parametre_instance IS 'Vente en instance d''ordonnance (script 229) : limites par patient, durée maximale, tiers payant des boîtes prises avant la date de l''ordonnance (non par défaut)';
INSERT INTO parametre_instance (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

-- ---------------------------------------------------------------------
-- 3. Instances et lignes
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS vente_instance (
    id                  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    numero              text        NOT NULL UNIQUE,
    patient_id          bigint      NOT NULL REFERENCES patient (id),
    statut              text        NOT NULL DEFAULT 'ouverte'
                        CHECK (statut IN ('ouverte', 'regularisee', 'vendue_sans_ordonnance', 'rendue', 'perdue', 'annulee')),
    date_limite         date        NOT NULL,
    prolongations       integer     NOT NULL DEFAULT 0 CHECK (prolongations BETWEEN 0 AND 100),
    commentaire         text        CHECK (commentaire IS NULL OR length(commentaire) <= 300),
    vente_id            bigint      REFERENCES vente (id),
    motif_cloture       text        CHECK (motif_cloture IS NULL OR length(motif_cloture) <= 300),
    cloture_le          timestamptz,
    cloture_par         bigint      REFERENCES utilisateur (id),
    utilisateur_id      bigint      NOT NULL REFERENCES utilisateur (id),
    cree_le             timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_instance_cloture CHECK ((statut = 'ouverte') = (cloture_le IS NULL) AND (cloture_le IS NULL) = (cloture_par IS NULL)),
    CONSTRAINT ck_instance_vente CHECK ((statut IN ('regularisee', 'vendue_sans_ordonnance')) = (vente_id IS NOT NULL)),
    CONSTRAINT ck_instance_motif CHECK (statut NOT IN ('perdue', 'annulee') OR motif_cloture IS NOT NULL)
);
COMMENT ON TABLE vente_instance IS 'Vente en instance d''ordonnance (script 229) : boîtes prises sans ordonnance, rien payé ; reprise à la Caisse avec l''ordonnance ; jamais supprimée';
CREATE INDEX IF NOT EXISTS ix_instance_patient_statut ON vente_instance (patient_id, statut);
CREATE INDEX IF NOT EXISTS ix_instance_statut_limite ON vente_instance (statut, date_limite);
CREATE INDEX IF NOT EXISTS ix_instance_vente ON vente_instance (vente_id);
CREATE INDEX IF NOT EXISTS ix_instance_utilisateur ON vente_instance (utilisateur_id);
CREATE INDEX IF NOT EXISTS ix_instance_cloture_par ON vente_instance (cloture_par);

CREATE TABLE IF NOT EXISTS vente_instance_ligne (
    id                   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    instance_id          bigint        NOT NULL REFERENCES vente_instance (id),
    lot_id               bigint        NOT NULL REFERENCES lot (id),
    produit_id           bigint        NOT NULL REFERENCES produit (id),
    quantite             integer       NOT NULL CHECK (quantite BETWEEN 1 AND 1000),
    prix_unitaire        numeric(12,2) NOT NULL CHECK (prix_unitaire >= 0 AND prix_unitaire <= 10000000),
    mouvement_id         bigint        NOT NULL UNIQUE REFERENCES mouvement_stock (id),
    utilisateur_id       bigint        NOT NULL REFERENCES utilisateur (id),
    cree_le              timestamptz   NOT NULL DEFAULT now(),
    sort                 text          CHECK (sort IS NULL OR sort IN ('regularisee', 'vendue', 'rendue', 'perdue', 'annulee')),
    mouvement_retour_id  bigint        UNIQUE REFERENCES mouvement_stock (id),
    motif_sort           text          CHECK (motif_sort IS NULL OR length(motif_sort) <= 300),
    sort_le              timestamptz,
    sort_par             bigint        REFERENCES utilisateur (id),
    CONSTRAINT ck_instance_ligne_sort CHECK ((sort IS NULL) = (sort_le IS NULL) AND (sort_le IS NULL) = (sort_par IS NULL)),
    -- Remise en stock : reprise (la vente sort ensuite les boîtes), médicament rendu intact, annulation ; jamais pour une perte
    CONSTRAINT ck_instance_ligne_retour CHECK (mouvement_retour_id IS NULL OR sort IN ('regularisee', 'vendue', 'rendue', 'annulee')),
    CONSTRAINT ck_instance_ligne_perte CHECK (sort IS DISTINCT FROM 'perdue' OR (motif_sort IS NOT NULL AND mouvement_retour_id IS NULL))
);
COMMENT ON TABLE vente_instance_ligne IS 'Boîtes d''une vente en instance (script 229) : sorties du stock à la prise ; ajout seul, sort renseigné une fois';
CREATE INDEX IF NOT EXISTS ix_instance_ligne_instance ON vente_instance_ligne (instance_id);
CREATE INDEX IF NOT EXISTS ix_instance_ligne_lot ON vente_instance_ligne (lot_id);
CREATE INDEX IF NOT EXISTS ix_instance_ligne_produit ON vente_instance_ligne (produit_id);
CREATE INDEX IF NOT EXISTS ix_instance_ligne_utilisateur ON vente_instance_ligne (utilisateur_id);
CREATE INDEX IF NOT EXISTS ix_instance_ligne_sort_par ON vente_instance_ligne (sort_par);

-- Numéro INS-AAAA-NNNNN sans trou par année (sous verrou)
CREATE OR REPLACE FUNCTION numeroter_vente_instance() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE v_annee text := to_char(NEW.cree_le, 'YYYY');
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('vente_instance_numero'));
    SELECT 'INS-' || v_annee || '-' || lpad((coalesce(max(substr(numero, 10)::int), 0) + 1)::text, 5, '0')
      INTO NEW.numero FROM vente_instance WHERE numero LIKE 'INS-' || v_annee || '-%';
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_vente_instance_numero ON vente_instance;
CREATE TRIGGER trg_vente_instance_numero BEFORE INSERT ON vente_instance FOR EACH ROW EXECUTE FUNCTION numeroter_vente_instance();

-- Jamais de suppression. Instance : modifiable seulement tant qu'elle est ouverte (date limite prolongée, clôture), jamais son numéro,
-- son patient, son auteur ni sa date. Ligne : seul son sort se renseigne, une fois.
CREATE OR REPLACE FUNCTION proteger_vente_instance() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    a jsonb;
    n jsonb;
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'Vente en instance : % ne se supprime pas (annuler l''instance avec un motif)', TG_TABLE_NAME;
    END IF;
    a := to_jsonb(OLD);
    n := to_jsonb(NEW);
    IF TG_TABLE_NAME = 'vente_instance' THEN
        IF a ->> 'statut' = 'ouverte'
           AND (n - ARRAY['statut', 'date_limite', 'prolongations', 'vente_id', 'motif_cloture', 'cloture_le', 'cloture_par'])
             = (a - ARRAY['statut', 'date_limite', 'prolongations', 'vente_id', 'motif_cloture', 'cloture_le', 'cloture_par']) THEN
            RETURN NEW;
        END IF;
        RAISE EXCEPTION 'Vente en instance % : une instance close ne se modifie plus', OLD.numero;
    END IF;
    IF a ->> 'sort' IS NULL
       AND (n - ARRAY['sort', 'mouvement_retour_id', 'motif_sort', 'sort_le', 'sort_par'])
         = (a - ARRAY['sort', 'mouvement_retour_id', 'motif_sort', 'sort_le', 'sort_par']) THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'Vente en instance : une ligne ne se modifie pas (seul son sort se renseigne, une fois)';
END $$;
DROP TRIGGER IF EXISTS trg_vente_instance_protege ON vente_instance;
CREATE TRIGGER trg_vente_instance_protege BEFORE UPDATE OR DELETE ON vente_instance FOR EACH ROW EXECUTE FUNCTION proteger_vente_instance();
DROP TRIGGER IF EXISTS trg_vente_instance_ligne_protege ON vente_instance_ligne;
CREATE TRIGGER trg_vente_instance_ligne_protege BEFORE UPDATE OR DELETE ON vente_instance_ligne FOR EACH ROW EXECUTE FUNCTION proteger_vente_instance();

-- ---------------------------------------------------------------------
-- 4. Droit « caisse.vente_instance » (titulaire et pharmacien assistant au départ, créé une seule fois)
-- ---------------------------------------------------------------------
DO $droit$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM permission WHERE code = 'caisse.vente_instance') THEN
        INSERT INTO permission (code, module, libelle, sensible)
        VALUES ('caisse.vente_instance', 'Caisse', 'Vendre en instance d''ordonnance (médicament pris sans ordonnance, rien payé, ordonnance apportée plus tard) et décider de la couverture à la reprise', true)
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'caisse.vente_instance' FROM role r WHERE r.code IN ('titulaire', 'assistant')
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
    -- Le titulaire l'a toujours (cas d'un retour arrière qui a gardé le droit parce que le journal le cite)
    IF NOT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id
                   WHERE r.code = 'titulaire' AND rp.permission_code = 'caisse.vente_instance') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'caisse.vente_instance' FROM role r WHERE r.code = 'titulaire' ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
END $droit$;

-- ---------------------------------------------------------------------
-- 5. Synchronisation : tables locales, jamais envoyées au central
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('parametre_instance', 'jamais', '{}', '{}', false, 'Vente en instance d''ordonnance : réglages du titulaire, script 229'),
    ('vente_instance', 'jamais', '{}', '{}', false, 'Vente en instance d''ordonnance : instances, script 229'),
    ('vente_instance_ligne', 'jamais', '{}', '{}', false, 'Vente en instance d''ordonnance : boîtes prises, script 229')
ON CONFLICT (nom_table) DO NOTHING;
