-- =====================================================================
-- 261 -- Durée et posologie par produit d'une vente Chifa (lot 2 du connecteur Chifa, décisions du titulaire du 2026-12-16 ;
--        docs/regles-metier.md « Durée et posologie Chifa ») :
--   * parametre_traitement_chifa : durée du traitement proposée par défaut pour tout produit (une seule ligne, id = 1 ; absente :
--     aucune durée générale).
--   * traitement_defaut_produit : durée et posologie proposées pour un produit ; l'emportent sur la durée générale.
--   * vente_traitement_chifa : durée et posologie retenues pour chaque produit d'une vente CNAS ou CASNOS (choix du vendeur, durée de
--     l'ordonnance d'un psychotrope, ou réglage) ; servent à la liste CHIFA, à la saisie dans CHIFA-Officine et au contrôle après signature.
--   Posologie : quantité par prise, unité, prises par jour (les trois ensemble, ou aucune). Durée de 1 à 3650 jours (même borne que la
--   durée du traitement d'un psychotrope). Les trois tables restent dans l'officine (données de prescription, réglage local).
--   Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/261_traitement_chifa_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 260.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.fond_caisse_poste') IS NULL OR to_regclass('public.vente') IS NULL OR to_regclass('public.produit') IS NULL
       OR to_regprocedure('public.sync_installer_declencheurs()') IS NULL THEN
        RAISE EXCEPTION 'Passer 260_fond_caisse_poste.sql avant 261. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Durée proposée par défaut pour tout produit
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS parametre_traitement_chifa (
    id            integer      PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    duree_defaut  integer      CHECK (duree_defaut IS NULL OR duree_defaut BETWEEN 1 AND 3650),
    modifie_le    timestamptz  NOT NULL DEFAULT now(),
    modifie_par   bigint       REFERENCES utilisateur (id)
);
COMMENT ON TABLE parametre_traitement_chifa IS 'Script 261 : durée du traitement proposée par défaut dans une vente Chifa (une ligne, id = 1)';

-- ---------------------------------------------------------------------
-- 2. Durée et posologie proposées pour un produit
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS traitement_defaut_produit (
    produit_id       bigint        PRIMARY KEY REFERENCES produit (id),
    duree_jours      integer       CHECK (duree_jours IS NULL OR duree_jours BETWEEN 1 AND 3650),
    par_prise        numeric(6,2)  CHECK (par_prise IS NULL OR (par_prise > 0 AND par_prise <= 100)),
    unite            text          CHECK (unite IS NULL OR char_length(btrim(unite)) BETWEEN 1 AND 30),
    prises_par_jour  integer       CHECK (prises_par_jour IS NULL OR prises_par_jour BETWEEN 1 AND 24),
    modifie_le       timestamptz   NOT NULL DEFAULT now(),
    modifie_par      bigint        REFERENCES utilisateur (id),
    CONSTRAINT ck_traitement_defaut_posologie CHECK ((par_prise IS NULL) = (unite IS NULL) AND (unite IS NULL) = (prises_par_jour IS NULL)),
    CONSTRAINT ck_traitement_defaut_renseigne CHECK (duree_jours IS NOT NULL OR par_prise IS NOT NULL)
);
COMMENT ON TABLE traitement_defaut_produit IS 'Script 261 : durée et posologie proposées pour un produit dans une vente Chifa ; l''emportent sur parametre_traitement_chifa';

-- ---------------------------------------------------------------------
-- 3. Durée et posologie retenues pour chaque produit d'une vente Chifa
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS vente_traitement_chifa (
    vente_id         bigint        NOT NULL REFERENCES vente (id),
    produit_id       bigint        NOT NULL REFERENCES produit (id),
    duree_jours      integer       CHECK (duree_jours IS NULL OR duree_jours BETWEEN 1 AND 3650),
    source_duree     text          CHECK (source_duree IS NULL OR source_duree IN ('vendeur', 'ordonnance', 'produit', 'general')),
    par_prise        numeric(6,2)  CHECK (par_prise IS NULL OR (par_prise > 0 AND par_prise <= 100)),
    unite            text          CHECK (unite IS NULL OR char_length(btrim(unite)) BETWEEN 1 AND 30),
    prises_par_jour  integer       CHECK (prises_par_jour IS NULL OR prises_par_jour BETWEEN 1 AND 24),
    PRIMARY KEY (vente_id, produit_id),
    CONSTRAINT ck_vente_traitement_posologie CHECK ((par_prise IS NULL) = (unite IS NULL) AND (unite IS NULL) = (prises_par_jour IS NULL)),
    CONSTRAINT ck_vente_traitement_source CHECK ((duree_jours IS NULL) = (source_duree IS NULL))
);
COMMENT ON TABLE vente_traitement_chifa IS 'Script 261 : durée et posologie retenues pour un produit d''une vente CNAS ou CASNOS (liste CHIFA, saisie dans CHIFA-Officine)';

-- ---------------------------------------------------------------------
-- 4. Synchronisation : gardées dans l'officine
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('parametre_traitement_chifa', 'jamais', '{id}', '{}', '{}', false, 'Durée Chifa proposée par défaut (réglage local), script 261'),
    ('traitement_defaut_produit', 'jamais', '{produit_id}', '{}', '{}', false, 'Durée et posologie Chifa proposées par produit (réglage local), script 261'),
    ('vente_traitement_chifa', 'jamais', '{vente_id,produit_id}', '{}', '{}', false, 'Durée et posologie d''une vente Chifa (prescription, locale), script 261')
ON CONFLICT (nom_table) DO NOTHING;

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
