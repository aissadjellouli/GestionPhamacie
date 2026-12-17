-- =====================================================================
-- 262 -- Paie et avances du personnel (décisions du titulaire du 2026-12-17 ; docs/regles-metier.md « Paie et avances du personnel ») :
--   * parametre_personnel : plafond général des avances d'un mois, en % du salaire net (une ligne, id = 1 ; vide : aucun plafond).
--   * personnel_membre : membre du personnel, avec ou sans compte de connexion ; salaire net saisi par le titulaire (pas de paie légale :
--     ni cotisations, ni IRG, ni bulletin) ; plafond propre (l'emporte sur le pourcentage).
--   * personnel_avance : avance sortie du tiroir de la caisse ouverte (mouvement_tiroir, dépense « salaires ») ou d'un compte de
--     trésorerie (mouvement_tresorerie, dépense « salaires »).
--   * personnel_versement : salaire d'un mois versé ; toutes les avances pas encore retenues le sont (au plus le salaire), le reste passe
--     au mois suivant. Un seul versement actif par membre et par mois.
--   Rien n'est supprimé : une avance ou un versement s'annule par une écriture inverse (tiroir : correction du bon ; trésorerie : entrée
--   sur le même compte). Les quatre tables restent dans l'officine (données personnelles) ; les sorties du tiroir et de la trésorerie
--   ne portent ni le nom ni la note du membre.
--   Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/262_personnel_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 261.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.vente_traitement_chifa') IS NULL OR to_regclass('public.mouvement_tiroir') IS NULL
       OR to_regclass('public.mouvement_tresorerie') IS NULL OR to_regprocedure('public.sync_installer_declencheurs()') IS NULL THEN
        RAISE EXCEPTION 'Passer 261_traitement_chifa.sql avant 262. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Plafond général des avances
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS parametre_personnel (
    id              integer       PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    plafond_pct     numeric(5,2)  CHECK (plafond_pct IS NULL OR plafond_pct BETWEEN 1 AND 100),
    modifie_le      timestamptz   NOT NULL DEFAULT now(),
    modifie_par     bigint        REFERENCES utilisateur (id)
);
COMMENT ON TABLE parametre_personnel IS 'Script 262 : plafond général des avances d''un mois en % du salaire net (une ligne, id = 1 ; vide : aucun plafond)';

-- ---------------------------------------------------------------------
-- 2. Membres du personnel
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS personnel_membre (
    id               bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    nom              text          NOT NULL CHECK (char_length(btrim(nom)) BETWEEN 1 AND 120),
    fonction         text          CHECK (fonction IS NULL OR char_length(btrim(fonction)) BETWEEN 1 AND 80),
    utilisateur_id   bigint        UNIQUE REFERENCES utilisateur (id),
    salaire_net      numeric(12,2) NOT NULL DEFAULT 0 CHECK (salaire_net >= 0),
    plafond_avance   numeric(12,2) CHECK (plafond_avance IS NULL OR plafond_avance >= 0),
    date_entree      date,
    actif            boolean       NOT NULL DEFAULT true,
    cree_le          timestamptz   NOT NULL DEFAULT now(),
    cree_par         bigint        NOT NULL REFERENCES utilisateur (id),
    modifie_le       timestamptz   NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_personnel_membre_nom ON personnel_membre (lower(btrim(nom)));
COMMENT ON TABLE personnel_membre IS 'Script 262 : membre du personnel (avec ou sans compte de connexion), salaire net saisi par le titulaire, plafond propre des avances';

-- ---------------------------------------------------------------------
-- 3. Avances
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS personnel_avance (
    id                        bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    membre_id                 bigint        NOT NULL REFERENCES personnel_membre (id),
    date_avance               date          NOT NULL,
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
    CONSTRAINT ck_personnel_avance_source CHECK ((source = 'tiroir') = (mouvement_tiroir_id IS NOT NULL)
                                                 AND (source = 'tresorerie') = (mouvement_tresorerie_id IS NOT NULL)),
    CONSTRAINT ck_personnel_avance_annulation CHECK ((annulee_le IS NULL) = (motif_annulation IS NULL)
                                                     AND (annulee_le IS NULL) = (annulee_par IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_personnel_avance_membre ON personnel_avance (membre_id, date_avance);
COMMENT ON TABLE personnel_avance IS 'Script 262 : avance au personnel, sortie du tiroir (mouvement_tiroir) ou d''un compte de trésorerie (mouvement_tresorerie) ; annulée par écriture inverse';

-- ---------------------------------------------------------------------
-- 4. Versements du salaire
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS personnel_versement (
    id                        bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    membre_id                 bigint        NOT NULL REFERENCES personnel_membre (id),
    mois                      date          NOT NULL CHECK (extract(day FROM mois) = 1),
    date_versement            date          NOT NULL,
    salaire                   numeric(12,2) NOT NULL CHECK (salaire >= 0),
    retenue                   numeric(12,2) NOT NULL CHECK (retenue >= 0),
    verse                     numeric(12,2) NOT NULL CHECK (verse >= 0),
    report                    numeric(12,2) NOT NULL CHECK (report >= 0),
    source                    text          CHECK (source IS NULL OR source IN ('tiroir', 'tresorerie')),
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
    CONSTRAINT ck_personnel_versement_calcul CHECK (verse = salaire - retenue),
    CONSTRAINT ck_personnel_versement_source CHECK ((verse = 0) = (source IS NULL)
                                                    AND (source IS NOT DISTINCT FROM 'tiroir') = (mouvement_tiroir_id IS NOT NULL)
                                                    AND (source IS NOT DISTINCT FROM 'tresorerie') = (mouvement_tresorerie_id IS NOT NULL)),
    CONSTRAINT ck_personnel_versement_annulation CHECK ((annulee_le IS NULL) = (motif_annulation IS NULL)
                                                        AND (annulee_le IS NULL) = (annulee_par IS NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_personnel_versement_mois ON personnel_versement (membre_id, mois) WHERE annulee_le IS NULL;
COMMENT ON TABLE personnel_versement IS 'Script 262 : salaire d''un mois versé, avances retenues (au plus le salaire) et reportées ; un seul versement actif par membre et par mois';

-- ---------------------------------------------------------------------
-- 5. Synchronisation : gardées dans l'officine
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('parametre_personnel', 'jamais', '{id}', '{}', '{}', false, 'Plafond des avances du personnel (réglage local), script 262'),
    ('personnel_membre', 'jamais', '{id}', '{}', '{}', false, 'Membres du personnel et salaires (données personnelles, locales), script 262'),
    ('personnel_avance', 'jamais', '{id}', '{}', '{}', false, 'Avances au personnel (données personnelles, locales), script 262'),
    ('personnel_versement', 'jamais', '{id}', '{}', '{}', false, 'Salaires versés (données personnelles, locales), script 262')
ON CONFLICT (nom_table) DO NOTHING;

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
