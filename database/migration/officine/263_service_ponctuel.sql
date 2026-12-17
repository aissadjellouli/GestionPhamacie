-- =====================================================================
-- 263 -- Paiement d'un service ponctuel (décision du titulaire du 2026-12-17 ; docs/regles-metier.md « Paie et avances du personnel ») :
--   ménage, livraison, serrurerie… payés à une personne qui n'est pas salariée de l'officine : ni salaire, ni avance, ni retenue.
--   * motif_reglable : catégorie de charge « services » (liste « charge »), réservée (système) car le logiciel l'écrit lui-même.
--   * paiement_service : qui est payé, quel service, montant ; argent sorti du tiroir de la caisse ouverte (mouvement_tiroir, dépense
--     « services ») ou d'un compte de trésorerie (mouvement_tresorerie, dépense « services »). Annulé par écriture inverse, jamais supprimé.
--   La table reste dans l'officine (nom de la personne payée) ; les sorties du tiroir et de la trésorerie ne portent ni nom ni note.
--   Aucune donnée existante supprimée ; une catégorie « services » déjà créée par le titulaire devient réservée (libellé conservé).
--   Retour : retour/263_service_ponctuel_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 262.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.personnel_avance') IS NULL OR to_regclass('public.motif_reglable') IS NULL
       OR to_regprocedure('public.sync_installer_declencheurs()') IS NULL THEN
        RAISE EXCEPTION 'Passer 262_personnel.sql avant 263. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Catégorie de charge « services »
-- ---------------------------------------------------------------------
INSERT INTO motif_reglable (liste, code, libelle, systeme, ordre) VALUES
    ('charge', 'services', 'Services ponctuels (ménage, livraison, dépannage)', true, 65)
-- Déjà là (créée par le titulaire, ou laissée par le retour) : redevient réservée et active, libellé du titulaire conservé
ON CONFLICT (liste, code) DO UPDATE SET systeme = true, actif = true, modifie_le = now()
    WHERE NOT motif_reglable.systeme OR NOT motif_reglable.actif;

-- ---------------------------------------------------------------------
-- 2. Paiements de services ponctuels
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS paiement_service (
    id                        bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    date_paiement             date          NOT NULL,
    beneficiaire              text          NOT NULL CHECK (char_length(btrim(beneficiaire)) BETWEEN 1 AND 120),
    service                   text          NOT NULL CHECK (service IN ('menage', 'livraison', 'serrurerie', 'plomberie', 'electricite', 'autre')),
    precision_service         text          CHECK (precision_service IS NULL OR char_length(precision_service) <= 120),
    montant                   numeric(12,2) NOT NULL CHECK (montant > 0),
    source                    text          NOT NULL CHECK (source IN ('tiroir', 'tresorerie')),
    mouvement_tiroir_id       bigint        UNIQUE REFERENCES mouvement_tiroir (id),
    mouvement_tresorerie_id   bigint        UNIQUE REFERENCES mouvement_tresorerie (id),
    note                      text          CHECK (note IS NULL OR char_length(note) <= 200),
    utilisateur_id            bigint        NOT NULL REFERENCES utilisateur (id),
    cree_le                   timestamptz   NOT NULL DEFAULT now(),
    annulee_le                timestamptz,
    annulee_par               bigint        REFERENCES utilisateur (id),
    motif_annulation          text,
    annulation_tiroir_id      bigint        UNIQUE REFERENCES mouvement_tiroir (id),
    annulation_tresorerie_id  bigint        UNIQUE REFERENCES mouvement_tresorerie (id),
    CONSTRAINT ck_paiement_service_autre CHECK (service <> 'autre' OR precision_service IS NOT NULL),
    CONSTRAINT ck_paiement_service_source CHECK ((source = 'tiroir') = (mouvement_tiroir_id IS NOT NULL)
                                                 AND (source = 'tresorerie') = (mouvement_tresorerie_id IS NOT NULL)),
    CONSTRAINT ck_paiement_service_annulation CHECK ((annulee_le IS NULL) = (motif_annulation IS NULL)
                                                     AND (annulee_le IS NULL) = (annulee_par IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_paiement_service_date ON paiement_service (date_paiement DESC, id DESC);
COMMENT ON TABLE paiement_service IS 'Script 263 : paiement d''un service ponctuel (ménage, livraison…), sorti du tiroir ou d''un compte en dépense « services » ; annulé par écriture inverse';

-- ---------------------------------------------------------------------
-- 3. Synchronisation : gardée dans l'officine
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('paiement_service', 'jamais', '{id}', '{}', '{}', false, 'Paiements de services ponctuels (nom de la personne payée, local), script 263')
ON CONFLICT (nom_table) DO NOTHING;

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
