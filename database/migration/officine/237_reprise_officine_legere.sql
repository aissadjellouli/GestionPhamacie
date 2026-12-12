-- =====================================================================
-- 237 -- Lot 6 H2-6 : reprise des échanges de la version légère au poste d'une officine passée au logiciel complet (MN3)
--        (« go all H2 » du titulaire du 2026-12-11 ; script central 127 ; Q12 : solde d'ouverture par confrère et historique en lecture,
--        AUCUN mouvement de stock).
--   * legere_reprise (une ligne) : état de la reprise vu du central (aucune : officine jamais légère, rien à reprendre ; disponible ;
--     faite : date, employé, nombres ; notee : reprise notée au central). Relue à la relève tant qu'elle n'est ni « aucune » ni « notée ».
--   * legere_historique : historique de la version légère, EN LECTURE (ajout seul, jamais modifié ni supprimé) : confrère, nature
--     (échange, règlement), sens vu de l'officine, date, n° (DEM ou ECH), montant, état au central (confirme, annonce, conteste, annule),
--     mode, référence, produits (texte), raison.
--   * echange_reglement.mode : « reprise » ajouté. Le SOLDE D'OUVERTURE de chaque confrère est une ligne de règlement « reprise » (sens
--     « verse » si le confrère doit à l'officine, « recu » sinon ; aucune ligne si le solde est nul) : il entre dans tous les soldes et
--     balances du poste sans toucher au stock ni à la trésorerie (ni tiroir ni coffre). Un règlement « reprise » ne s'annule pas.
--   Tables locales, jamais envoyées au central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/237_reprise_officine_legere_retour.sql (refusé si une reprise a été faite). Idempotent et rejouable sur une base plus
--   récente. A exécuter après 236.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.legere_mouvement') IS NULL OR to_regclass('public.echange_reglement') IS NULL THEN
        RAISE EXCEPTION 'Passer 236_mouvements_officine_legere.sql (et 222) avant 237. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Mode « reprise » des règlements (solde d'ouverture) ----
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'echange_reglement_mode_check' AND conrelid = 'echange_reglement'::regclass
                   AND pg_get_constraintdef(oid) LIKE '%reprise%') THEN
        ALTER TABLE echange_reglement DROP CONSTRAINT IF EXISTS echange_reglement_mode_check;
        ALTER TABLE echange_reglement ADD CONSTRAINT echange_reglement_mode_check CHECK (mode IN ('especes', 'cheque', 'virement', 'autre', 'reprise'));
    END IF;
    -- Un solde repris ne vient d'aucune caisse et ne s'annule pas
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_reglement_reprise' AND conrelid = 'echange_reglement'::regclass) THEN
        ALTER TABLE echange_reglement ADD CONSTRAINT ck_echange_reglement_reprise CHECK (
            mode <> 'reprise' OR (source IS NULL AND session_caisse_id IS NULL AND part_tiroir = 0 AND mouvement_tiroir_id IS NULL
                                  AND mouvement_tresorerie_id IS NULL AND annule_id IS NULL));
    END IF;
END $garde$;

-- ---- 2. État de la reprise ----
CREATE TABLE IF NOT EXISTS legere_reprise (
    id              smallint      PRIMARY KEY DEFAULT 1,
    etat            text          NOT NULL,
    confreres       integer,
    lignes          integer,
    verifie_le      timestamptz   NOT NULL DEFAULT now(),
    faite_le        timestamptz,
    faite_par       bigint        REFERENCES utilisateur (id),
    notee_le        timestamptz
);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_legere_reprise' AND conrelid = 'legere_reprise'::regclass) THEN
        ALTER TABLE legere_reprise ADD CONSTRAINT ck_legere_reprise CHECK (
            id = 1 AND etat IN ('aucune', 'disponible', 'faite')
            AND (confreres IS NULL OR confreres BETWEEN 0 AND 10000) AND (lignes IS NULL OR lignes BETWEEN 0 AND 5000)
            AND ((etat = 'faite') = (faite_le IS NOT NULL AND faite_par IS NOT NULL))
            AND (notee_le IS NULL OR etat = 'faite'));
    END IF;
END $garde$;
COMMENT ON TABLE legere_reprise IS 'Reprise des échanges de la version légère (script 237, lot 6 H2-6) : état vu du central, reprise faite (date, employé, nombres), notée au central ; une ligne';

-- ---- 3. Historique de la version légère, en lecture ----
CREATE TABLE IF NOT EXISTS legere_historique (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    central_id      uuid          NOT NULL UNIQUE,
    confrere_id     bigint        NOT NULL REFERENCES confrere (id),
    nature          text          NOT NULL,
    sens            text          NOT NULL,
    le              timestamptz   NOT NULL,
    numero          text,
    montant         numeric(12,2) NOT NULL,
    etat            text          NOT NULL,
    mode            text,
    reference       text,
    detail          text,
    raison          text,
    repris_le       timestamptz   NOT NULL DEFAULT now()
);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_legere_historique' AND conrelid = 'legere_historique'::regclass) THEN
        ALTER TABLE legere_historique ADD CONSTRAINT ck_legere_historique CHECK (
            ((nature = 'echange' AND sens IN ('donne', 'recu') AND mode IS NULL)
             OR (nature = 'reglement' AND sens IN ('recu', 'verse') AND mode IN ('especes', 'cheque', 'virement', 'autre')))
            AND etat IN ('confirme', 'annonce', 'conteste', 'annule') AND montant >= 0
            AND (numero IS NULL OR char_length(numero) <= 30) AND (reference IS NULL OR char_length(reference) <= 100)
            AND (detail IS NULL OR char_length(detail) <= 1000) AND (raison IS NULL OR char_length(raison) <= 300));
    END IF;
END $garde$;
CREATE INDEX IF NOT EXISTS ix_legere_historique_confrere ON legere_historique (confrere_id, le DESC);
COMMENT ON TABLE legere_historique IS 'Historique des échanges et règlements de la version légère repris du central (script 237, lot 6 H2-6) : en lecture, ajout seul ; aucun mouvement de stock';

-- Ajout seul
CREATE OR REPLACE FUNCTION legere_historique_ajout_seul() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    RAISE EXCEPTION 'Historique de la version légère : en lecture, jamais modifié ni supprimé (script 237).';
END $$;
DROP TRIGGER IF EXISTS trg_legere_historique_ajout_seul ON legere_historique;
CREATE TRIGGER trg_legere_historique_ajout_seul BEFORE UPDATE OR DELETE ON legere_historique FOR EACH ROW EXECUTE FUNCTION legere_historique_ajout_seul();

INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('legere_reprise', 'jamais', '{}', '{}', false, 'Reprise des échanges de la version légère, script 237'),
    ('legere_historique', 'jamais', '{}', '{}', false, 'Historique de la version légère en lecture, script 237')
ON CONFLICT (nom_table) DO NOTHING;
