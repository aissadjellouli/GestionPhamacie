-- =====================================================================
-- 236 -- Lot 6 H2-4 : règlements et échanges hors demande avec une officine LÉGÈRE reliée, vus du poste (« go all H2 » du titulaire du
--        2026-12-11 ; script central 124 ; Q4 : déclaré par l'un, confirmé par l'autre, seuls les mouvements confirmés comptent).
--   * legere_mouvement : lien entre un règlement ou un échange LOCAL et son mouvement au central (central_id), ou mouvement déclaré par la
--     légère (règlement à confirmer, remise dont la valeur peut être contestée pendant 30 jours) ; état relu à chaque relève (annonce,
--     confirme, conteste, annule) ; refuse : le central n'a pas pris l'annonce (relation retirée, service fermé…), avec la raison ;
--     annule sans id du central : annulation locale d'un règlement encore sans réponse (retiré au central, rien à confirmer).
--     decision : contestation décidée au poste, transmise à la relève suivante (puis effacée).
--   * Règlements et échanges locaux : inchangés (ajout seul, script 222) ; le solde LOCAL reste celui du poste. Seuls les règlements et
--     échanges d'une fiche reliée à une légère (relation acceptée), enregistrés après l'acceptation, sont annoncés ; un échange lié à une
--     demande (Tracodex) ne l'est pas (la demande passe déjà par le central).
--   * confrere_releve.legere_depuis : curseur de la relève des mouvements (dernière modification relevée au central).
--   Tables et colonnes locales, jamais envoyées au central par la synchronisation (sync_table « jamais »). Aucune donnée existante modifiée.
--   Retour : retour/236_mouvements_officine_legere_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 235.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'confrere' AND column_name = 'relation_legere')
       OR to_regclass('public.confrere_releve') IS NULL OR to_regclass('public.echange_reglement') IS NULL THEN
        RAISE EXCEPTION 'Passer 235_confrere_relie_officine_legere.sql (et 222, 225) avant 236. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE confrere_releve ADD COLUMN IF NOT EXISTS legere_depuis timestamptz;
COMMENT ON COLUMN confrere_releve.legere_depuis IS 'Script 236 : dernière modification relevée au central des règlements et échanges avec les officines légères';

CREATE TABLE IF NOT EXISTS legere_mouvement (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    central_id      uuid          UNIQUE,
    nature          text          NOT NULL,
    confrere_id     bigint        NOT NULL REFERENCES confrere (id),
    reglement_id    bigint        UNIQUE REFERENCES echange_reglement (id),
    echange_id      bigint        UNIQUE REFERENCES echange_officine (id),
    declare_par     text          NOT NULL,
    sens            text          NOT NULL,
    mode            text,
    montant         numeric(12,2) NOT NULL,
    reference       text,
    demande_numero  text,
    etat            text          NOT NULL,
    raison          text,
    decision        text,
    decision_raison text,
    decision_par    bigint        REFERENCES utilisateur (id),
    declare_le      timestamptz   NOT NULL,
    central_maj     timestamptz,
    cree_le         timestamptz   NOT NULL DEFAULT now()
);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_legere_mouvement_nature' AND conrelid = 'legere_mouvement'::regclass) THEN
        ALTER TABLE legere_mouvement ADD CONSTRAINT ck_legere_mouvement_nature CHECK (
            (nature = 'reglement' AND sens IN ('recu', 'verse') AND echange_id IS NULL)
            OR (nature = 'echange' AND sens IN ('donne', 'recu') AND reglement_id IS NULL));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_legere_mouvement_declare_par' AND conrelid = 'legere_mouvement'::regclass) THEN
        ALTER TABLE legere_mouvement ADD CONSTRAINT ck_legere_mouvement_declare_par CHECK (declare_par IN ('poste', 'legere'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_legere_mouvement_etat' AND conrelid = 'legere_mouvement'::regclass) THEN
        ALTER TABLE legere_mouvement ADD CONSTRAINT ck_legere_mouvement_etat CHECK (
            etat IN ('annonce', 'confirme', 'conteste', 'annule', 'refuse') AND (etat IN ('refuse', 'annule') OR central_id IS NOT NULL));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_legere_mouvement_textes' AND conrelid = 'legere_mouvement'::regclass) THEN
        ALTER TABLE legere_mouvement ADD CONSTRAINT ck_legere_mouvement_textes CHECK (
            montant >= 0 AND (mode IS NULL OR mode IN ('especes', 'cheque', 'virement', 'autre'))
            AND (reference IS NULL OR char_length(reference) <= 100) AND (demande_numero IS NULL OR char_length(demande_numero) <= 30)
            AND (raison IS NULL OR char_length(raison) <= 300));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_legere_mouvement_decision' AND conrelid = 'legere_mouvement'::regclass) THEN
        ALTER TABLE legere_mouvement ADD CONSTRAINT ck_legere_mouvement_decision CHECK (
            (decision IS NULL AND decision_raison IS NULL AND decision_par IS NULL)
            OR (decision = 'contester' AND char_length(btrim(decision_raison)) BETWEEN 3 AND 300 AND decision_par IS NOT NULL));
    END IF;
END $garde$;
CREATE INDEX IF NOT EXISTS ix_legere_mouvement_confrere ON legere_mouvement (confrere_id, declare_le DESC);
CREATE INDEX IF NOT EXISTS ix_legere_mouvement_decision ON legere_mouvement (id) WHERE decision IS NOT NULL;
COMMENT ON TABLE legere_mouvement IS 'Règlements et échanges avec une officine légère reliée, vus du central (script 236, lot 6 H2-4) : lien avec le règlement ou l''échange local, état relu à la relève ; jamais supprimé';

INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('legere_mouvement', 'jamais', '{}', '{}', false, 'Règlements et échanges avec les officines légères vus du central, script 236')
ON CONFLICT (nom_table) DO NOTHING;
