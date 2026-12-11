-- =====================================================================
-- 233 -- Délivrance sur une ancienne ordonnance du patient (lot 4, décisions du titulaire du 2026-12-09, A1 à A4, « go lot4 »)
--   Pour un produit de liste I ou II (jamais un psychotrope ni un stupéfiant), le pharmacien reprend une ordonnance déjà enregistrée
--   avec une vente passée validée du patient (table ordonnance : médecin ou image, date, n°). La nouvelle vente ne crée pas d'ordonnance :
--   elle est rattachée à l'ancienne par une délivrance. Toujours en vente libre (A4, imposé par le serveur).
--   * parametre_ancienne_ordonnance : réglages du titulaire (Administration › Caisse), une ligne : âge maximal de l'ordonnance en mois
--     (A1, 12 par défaut, 1 à 24), délivrances au plus sur une même ancienne ordonnance (A2, vide = sans maximum, 1 à 50).
--   * delivrance_ancienne_ordonnance : une délivrance = une vente (unique par vente) sur une ancienne ordonnance ; patient, employé,
--     employé qui a autorisé par son code ; compteur affiché = nombre de délivrances. Ajout seul (ni modifiée ni supprimée).
--   * delivrance_ancienne_ordonnance_ligne : produits et boîtes délivrés sur l'ancienne ordonnance par cette vente. Ajout seul.
--   * Droit « caisse.ancienne_ordonnance » (A3) : titulaire et pharmacien assistant au départ ; un autre employé fait valider par le code
--     d'un ayant droit.
--   Tables locales, jamais envoyées au central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/233_delivrance_ancienne_ordonnance_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 232.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reste_ordonnance_remise') IS NULL OR to_regclass('public.ordonnance') IS NULL
       OR to_regclass('public.sync_table') IS NULL THEN
        RAISE EXCEPTION 'Passer 232_tiers_payant_reste_ordonnance.sql avant 233. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Réglages du titulaire
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS parametre_ancienne_ordonnance (
    id                  integer     PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    age_max_mois        integer     NOT NULL DEFAULT 12 CHECK (age_max_mois BETWEEN 1 AND 24),
    delivrances_max     integer     CHECK (delivrances_max IS NULL OR delivrances_max BETWEEN 1 AND 50),
    modifie_le          timestamptz,
    modifie_par         bigint      REFERENCES utilisateur (id)
);
COMMENT ON TABLE parametre_ancienne_ordonnance IS 'Délivrance sur une ancienne ordonnance (script 233) : âge maximal en mois (12 par défaut), délivrances au plus (vide : sans maximum)';
INSERT INTO parametre_ancienne_ordonnance (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

-- ---------------------------------------------------------------------
-- 2. Délivrances et leurs produits
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS delivrance_ancienne_ordonnance (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    ordonnance_id   bigint NOT NULL REFERENCES ordonnance (id),
    vente_id        bigint NOT NULL REFERENCES vente (id),
    patient_id      bigint NOT NULL REFERENCES patient (id),
    le              timestamptz NOT NULL DEFAULT now(),
    par             bigint REFERENCES utilisateur (id),
    autorise_par    bigint REFERENCES utilisateur (id)
);
COMMENT ON TABLE delivrance_ancienne_ordonnance IS 'Délivrance sur une ancienne ordonnance (script 233) : une vente rattachée à une ordonnance d''une vente passée du patient, toujours en vente libre';
CREATE UNIQUE INDEX IF NOT EXISTS uq_delivrance_ancienne_ordonnance_vente ON delivrance_ancienne_ordonnance (vente_id);
CREATE INDEX IF NOT EXISTS idx_delivrance_ancienne_ordonnance_ordonnance ON delivrance_ancienne_ordonnance (ordonnance_id);
CREATE INDEX IF NOT EXISTS idx_delivrance_ancienne_ordonnance_patient ON delivrance_ancienne_ordonnance (patient_id);

CREATE TABLE IF NOT EXISTS delivrance_ancienne_ordonnance_ligne (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    delivrance_id   bigint NOT NULL REFERENCES delivrance_ancienne_ordonnance (id),
    produit_id      bigint NOT NULL REFERENCES produit (id),
    quantite        integer NOT NULL CHECK (quantite BETWEEN 1 AND 1000)
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_delivrance_ancienne_ordonnance_ligne ON delivrance_ancienne_ordonnance_ligne (delivrance_id, produit_id);
CREATE INDEX IF NOT EXISTS idx_delivrance_ancienne_ordonnance_ligne_produit ON delivrance_ancienne_ordonnance_ligne (produit_id);

-- ---------------------------------------------------------------------
-- 3. Protection : ni modification ni suppression (le compteur ne baisse jamais)
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION proteger_delivrance_ancienne_ordonnance() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    RAISE EXCEPTION 'Délivrance sur une ancienne ordonnance : % ne se modifie ni ne se supprime', TG_TABLE_NAME;
END $$;
DROP TRIGGER IF EXISTS trg_delivrance_ancienne_ordonnance_protege ON delivrance_ancienne_ordonnance;
CREATE TRIGGER trg_delivrance_ancienne_ordonnance_protege BEFORE UPDATE OR DELETE ON delivrance_ancienne_ordonnance
    FOR EACH ROW EXECUTE FUNCTION proteger_delivrance_ancienne_ordonnance();
DROP TRIGGER IF EXISTS trg_delivrance_ancienne_ordonnance_ligne_protege ON delivrance_ancienne_ordonnance_ligne;
CREATE TRIGGER trg_delivrance_ancienne_ordonnance_ligne_protege BEFORE UPDATE OR DELETE ON delivrance_ancienne_ordonnance_ligne
    FOR EACH ROW EXECUTE FUNCTION proteger_delivrance_ancienne_ordonnance();

-- ---------------------------------------------------------------------
-- 4. Droit « caisse.ancienne_ordonnance » (titulaire et pharmacien assistant au départ, créé une seule fois)
-- ---------------------------------------------------------------------
DO $droit$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM permission WHERE code = 'caisse.ancienne_ordonnance') THEN
        INSERT INTO permission (code, module, libelle, sensible)
        VALUES ('caisse.ancienne_ordonnance', 'Caisse', 'Délivrer sur une ancienne ordonnance du patient (liste I ou II, jamais un psychotrope, toujours en vente libre)', true)
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'caisse.ancienne_ordonnance' FROM role r WHERE r.code IN ('titulaire', 'assistant')
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
    -- Le titulaire l'a toujours (cas d'un retour arrière qui a gardé le droit parce que le journal le cite)
    IF NOT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id
                   WHERE r.code = 'titulaire' AND rp.permission_code = 'caisse.ancienne_ordonnance') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'caisse.ancienne_ordonnance' FROM role r WHERE r.code = 'titulaire' ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
END $droit$;

-- ---------------------------------------------------------------------
-- 5. Synchronisation : tables locales, jamais envoyées au central
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('parametre_ancienne_ordonnance', 'jamais', '{}', '{}', false, 'Délivrance sur une ancienne ordonnance : réglages du titulaire, script 233'),
    ('delivrance_ancienne_ordonnance', 'jamais', '{}', '{}', false, 'Délivrance sur une ancienne ordonnance : délivrances, script 233'),
    ('delivrance_ancienne_ordonnance_ligne', 'jamais', '{}', '{}', false, 'Délivrance sur une ancienne ordonnance : produits délivrés, script 233')
ON CONFLICT (nom_table) DO NOTHING;
