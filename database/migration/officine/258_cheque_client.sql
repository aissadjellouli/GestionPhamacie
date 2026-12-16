-- =====================================================================
-- 258 -- Chèque client (« go » du titulaire du 2026-12-16 ; docs/regles-metier.md « Chèque client ») :
--   * paiement : n° du chèque, banque, date du chèque et tireur (titulaire du compte). Obligatoires, avec le patient, pour tout
--     nouveau paiement par chèque (contrainte NOT VALID : les paiements déjà enregistrés ne sont pas contrôlés ni modifiés).
--   * cheque_impaye : chèque remis en banque puis revenu impayé (une fois par chèque) ; le montant redevient une dette du patient
--     (credit_mouvement de type « cheque_impaye ») et sort du compte bancaire de la remise à la date du rejet, frais bancaires compris.
--   * cheque_impaye_vente : la dette rattachée aux ventes que le chèque payait (la vente payée, ou les ventes à crédit soldées par un
--     encaissement de dette) ; v_credit_accorde la compte dans le crédit de ces ventes.
--   * v_mouvement_tresorerie : sortie « cheque_impaye » sur le compte bancaire.
--   Aucune donnée existante modifiée ni supprimée (listes de valeurs élargies sans en perdre).
--   Retour : retour/258_cheque_client_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 257.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.mouvement_detail') IS NULL OR to_regclass('public.remise_cheques') IS NULL
       OR NOT EXISTS (SELECT 1 FROM permission WHERE code = 'catalogue.vente_detail') THEN
        RAISE EXCEPTION 'Passer 257_vente_au_detail_suite.sql avant 258. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Chèque reçu : n°, banque, date, tireur
-- ---------------------------------------------------------------------
ALTER TABLE paiement ADD COLUMN IF NOT EXISTS cheque_numero text;
ALTER TABLE paiement ADD COLUMN IF NOT EXISTS cheque_banque text;
ALTER TABLE paiement ADD COLUMN IF NOT EXISTS cheque_date date;
ALTER TABLE paiement ADD COLUMN IF NOT EXISTS cheque_tireur text;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_paiement_cheque_champs') THEN
        ALTER TABLE paiement ADD CONSTRAINT ck_paiement_cheque_champs CHECK (
            (mode = 'cheque' OR (cheque_numero IS NULL AND cheque_banque IS NULL AND cheque_date IS NULL AND cheque_tireur IS NULL))
            AND (cheque_numero IS NULL OR char_length(cheque_numero) BETWEEN 1 AND 30)
            AND (cheque_banque IS NULL OR char_length(cheque_banque) BETWEEN 1 AND 80)
            AND (cheque_tireur IS NULL OR char_length(cheque_tireur) BETWEEN 1 AND 120));
    END IF;
    -- Nouveaux chèques seulement (NOT VALID) : rien n'est en production, les essais déjà enregistrés restent tels quels
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_paiement_cheque_complet') THEN
        ALTER TABLE paiement ADD CONSTRAINT ck_paiement_cheque_complet CHECK (mode <> 'cheque' OR (cheque_numero IS NOT NULL
            AND cheque_banque IS NOT NULL AND cheque_date IS NOT NULL AND cheque_tireur IS NOT NULL AND patient_id IS NOT NULL)) NOT VALID;
    END IF;
END $garde$;
COMMENT ON COLUMN paiement.cheque_numero IS 'Script 258 : n° du chèque reçu (mode cheque)';
COMMENT ON COLUMN paiement.cheque_banque IS 'Script 258 : banque du chèque reçu';
COMMENT ON COLUMN paiement.cheque_date IS 'Script 258 : date portée sur le chèque';
COMMENT ON COLUMN paiement.cheque_tireur IS 'Script 258 : titulaire du compte qui a signé le chèque (tireur)';

-- ---------------------------------------------------------------------
-- 2. Dette « chèque impayé »
-- ---------------------------------------------------------------------
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'credit_mouvement_type_check' AND pg_get_constraintdef(oid) LIKE '%''cheque_impaye''%') THEN
        ALTER TABLE credit_mouvement DROP CONSTRAINT IF EXISTS credit_mouvement_type_check;
        ALTER TABLE credit_mouvement ADD CONSTRAINT credit_mouvement_type_check CHECK (type = ANY (ARRAY['ouverture', 'reprise',
            'vente_credit', 'remboursement', 'retour', 'annulation', 'correction', 'cheque_impaye']));
    END IF;
END $garde$;

-- ---------------------------------------------------------------------
-- 3. Chèques revenus impayés
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS cheque_impaye (
    id                   bigint         GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    paiement_id          bigint         NOT NULL UNIQUE REFERENCES paiement (id),
    remise_id            bigint         NOT NULL REFERENCES remise_cheques (id),
    patient_id           bigint         NOT NULL REFERENCES patient (id),
    date_rejet           date           NOT NULL,
    montant              numeric(12,2)  NOT NULL CHECK (montant > 0),
    frais                numeric(12,2)  NOT NULL DEFAULT 0 CHECK (frais >= 0),
    motif                text           NOT NULL CHECK (char_length(motif) BETWEEN 1 AND 300),
    credit_mouvement_id  bigint         NOT NULL REFERENCES credit_mouvement (id),
    utilisateur_id       bigint         NOT NULL REFERENCES utilisateur (id),
    cree_le              timestamptz    NOT NULL DEFAULT now(),
    officine_id          uuid           NOT NULL DEFAULT officine_courante()
);
COMMENT ON TABLE cheque_impaye IS 'Script 258 : chèque remis en banque puis revenu impayé (une fois par chèque) ; montant redevenu dette du patient, montant et frais sortis du compte de la remise';
CREATE INDEX IF NOT EXISTS ix_cheque_impaye_patient ON cheque_impaye (patient_id);

CREATE TABLE IF NOT EXISTS cheque_impaye_vente (
    id                bigint         GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    cheque_impaye_id  bigint         NOT NULL REFERENCES cheque_impaye (id),
    vente_id          bigint         NOT NULL REFERENCES vente (id),
    montant           numeric(12,2)  NOT NULL CHECK (montant > 0),
    officine_id       uuid           NOT NULL DEFAULT officine_courante(),
    UNIQUE (cheque_impaye_id, vente_id)
);
COMMENT ON TABLE cheque_impaye_vente IS 'Script 258 : part de la dette d''un chèque impayé rattachée à une vente (comptée par v_credit_accorde dans le crédit de la vente)';
CREATE INDEX IF NOT EXISTS ix_cheque_impaye_vente_vente ON cheque_impaye_vente (vente_id);

-- ---------------------------------------------------------------------
-- 4. Crédit des ventes : la part d'un chèque impayé s'ajoute (définition du dernier script reprise, une somme de plus)
-- ---------------------------------------------------------------------
CREATE OR REPLACE VIEW v_credit_accorde AS
SELECT v.id AS vente_id,
    v.patient_id,
    v.numero,
    v.date_vente,
        CASE
            WHEN v.statut = 'validee'::text THEN x.montant -
            CASE
                WHEN (EXISTS ( SELECT 1
                   FROM paiement p
                  WHERE p.vente_id = v.id AND p.mode = 'credit'::text)) THEN COALESCE(( SELECT sum(rc.montant_rembourse) AS sum
                   FROM retour_client rc
                  WHERE rc.vente_id = v.id), 0::numeric)
                ELSE COALESCE(( SELECT sum(rl.montant_regularisation) AS sum
                   FROM retour_client_ligne rl
                     JOIN ligne_vente lr ON lr.id = rl.ligne_vente_id
                  WHERE lr.vente_id = v.id), 0::numeric)
            END
            ELSE x.dette_retenue
        END AS montant
   FROM vente v
     JOIN LATERAL ( SELECT COALESCE(( SELECT sum(p.montant) AS sum
                   FROM paiement p
                  WHERE p.vente_id = v.id AND p.mode = 'credit'::text), 0::numeric) + COALESCE(( SELECT sum(r.montant_patient) AS sum
                   FROM regularisation_part_organisme r
                  WHERE r.vente_id = v.id AND r.sort = 'charge_patient'::text AND r.statut = 'active'::text), 0::numeric) + COALESCE(( SELECT sum(bv.montant_rejete) AS sum
                   FROM bordereau_vente bv
                  WHERE bv.vente_id = v.id AND bv.suite = 'patient'::text), 0::numeric) + COALESCE(( SELECT sum(ci.montant) AS sum
                   FROM cheque_impaye_vente ci
                  WHERE ci.vente_id = v.id), 0::numeric) + COALESCE(( SELECT sum(rc.dette_avoir_retenu) AS sum
                   FROM retour_client rc
                  WHERE rc.vente_id = v.id), 0::numeric) AS montant,
            COALESCE(( SELECT sum(rc.dette_avoir_retenu) AS sum
                   FROM retour_client rc
                  WHERE rc.vente_id = v.id), 0::numeric) AS dette_retenue) x ON v.statut = 'validee'::text AND x.montant > 0::numeric OR v.statut = 'annulee'::text AND x.dette_retenue > 0::numeric
  WHERE v.patient_id IS NOT NULL;

-- ---------------------------------------------------------------------
-- 5. Trésorerie : sortie du compte bancaire de la remise (définition reprise, une branche de plus)
-- ---------------------------------------------------------------------
CREATE OR REPLACE VIEW v_mouvement_tresorerie AS
SELECT m.compte_id,
    m.date_mouvement AS date,
    m.sens,
    m.montant,
    m.nature,
    m.categorie,
    m.libelle,
    m.reference,
    u.nom_complet AS employe,
    'saisi'::text AS origine,
    m.id AS source_id,
    m.cree_le
   FROM mouvement_tresorerie m
     JOIN utilisateur u ON u.id = m.utilisateur_id
UNION ALL
 SELECT h.compte_id,
    p.cree_le::date AS date,
    'entree'::text AS sens,
    sum(p.montant) AS montant,
    'carte'::text AS nature,
    NULL::text AS categorie,
    'Paiements par carte du jour'::text AS libelle,
    NULL::text AS reference,
    NULL::text AS employe,
    'calcule'::text AS origine,
    NULL::bigint AS source_id,
    max(p.cree_le) AS cree_le
   FROM paiement p
     JOIN compte_carte_periode h ON p.cree_le::date >= h.du AND (h.au IS NULL OR p.cree_le::date <= h.au)
     LEFT JOIN vente v ON v.id = p.vente_id
  WHERE p.mode = 'carte'::text AND (p.vente_id IS NULL OR (v.statut = ANY (ARRAY['validee'::text, 'annulee'::text])))
  GROUP BY h.compte_id, (p.cree_le::date)
UNION ALL
 SELECT r.compte_id,
    r.date_remise AS date,
    'entree'::text AS sens,
    sum(p.montant) AS montant,
    'remise_cheques'::text AS nature,
    NULL::text AS categorie,
    format('Remise de %s chèque(s)'::text, count(*)) AS libelle,
    r.reference,
    u.nom_complet AS employe,
    'calcule'::text AS origine,
    r.id AS source_id,
    r.cree_le
   FROM remise_cheques r
     JOIN remise_cheque_paiement rp ON rp.remise_id = r.id
     JOIN paiement p ON p.id = rp.paiement_id
     JOIN utilisateur u ON u.id = r.utilisateur_id
  GROUP BY r.id, u.nom_complet
UNION ALL
 SELECT
        CASE
            WHEN g.moyen = 'especes'::text THEN ( SELECT compte_tresorerie.id
               FROM compte_tresorerie
              WHERE compte_tresorerie.type = 'coffre'::text)
            ELSE g.compte_id
        END AS compte_id,
        CASE
            WHEN g.moyen = 'effet'::text THEN g.echeance
            ELSE g.date_reglement
        END AS date,
    'sortie'::text AS sens,
        CASE
            WHEN g.moyen = 'especes'::text THEN g.montant - g.part_tiroir
            ELSE g.montant
        END AS montant,
    'reglement_grossiste'::text AS nature,
    NULL::text AS categorie,
    'Règlement '::text || f.raison_sociale AS libelle,
    g.reference,
    u.nom_complet AS employe,
    'calcule'::text AS origine,
    g.id AS source_id,
    g.cree_le
   FROM reglement_fournisseur g
     JOIN fournisseur f ON f.id = g.fournisseur_id
     JOIN utilisateur u ON u.id = g.utilisateur_id
  WHERE g.montant > g.part_tiroir AND (g.moyen = 'especes'::text OR g.compte_id IS NOT NULL)
UNION ALL
 SELECT
        CASE
            WHEN pe.moyen = 'especes'::text THEN ( SELECT compte_tresorerie.id
               FROM compte_tresorerie
              WHERE compte_tresorerie.type = 'coffre'::text)
            ELSE pe.compte_id
        END AS compte_id,
    pe.date_paiement AS date,
    'sortie'::text AS sens,
    g.montant,
    'reglement_grossiste'::text AS nature,
    NULL::text AS categorie,
    (('Traite '::text || COALESCE(g.reference || ' '::text, ''::text)) || 'payée · '::text) || f.raison_sociale AS libelle,
    pe.reference,
    u.nom_complet AS employe,
    'calcule'::text AS origine,
    pe.id AS source_id,
    pe.cree_le
   FROM paiement_effet pe
     JOIN reglement_fournisseur g ON g.id = pe.reglement_id
     JOIN fournisseur f ON f.id = g.fournisseur_id
     JOIN utilisateur u ON u.id = pe.utilisateur_id
  WHERE g.compte_id IS NULL
UNION ALL
 SELECT h.compte_id,
    x.cree_le::date AS date,
    'sortie'::text AS sens,
    x.montant_rembourse AS montant,
    'remboursement_carte'::text AS nature,
    NULL::text AS categorie,
    x.libelle,
    NULL::text AS reference,
    NULL::text AS employe,
    'calcule'::text AS origine,
    NULL::bigint AS source_id,
    x.cree_le
   FROM ( SELECT annulation_vente.cree_le,
            annulation_vente.montant_rembourse,
            'Remboursement carte (annulation)'::text AS libelle
           FROM annulation_vente
          WHERE annulation_vente.mode = 'carte'::text AND annulation_vente.montant_rembourse > 0::numeric
        UNION ALL
         SELECT retour_client.cree_le,
            retour_client.montant_rembourse,
            'Remboursement carte (retour)'::text AS libelle
           FROM retour_client
          WHERE retour_client.mode = 'carte'::text AND retour_client.montant_rembourse > 0::numeric) x
     JOIN compte_carte_periode h ON x.cree_le::date >= h.du AND (h.au IS NULL OR x.cree_le::date <= h.au)
UNION ALL
 SELECT r.compte_id,
    c.date_rejet AS date,
    'sortie'::text AS sens,
    c.montant + c.frais AS montant,
    'cheque_impaye'::text AS nature,
    NULL::text AS categorie,
    format('Chèque n° %s impayé (%s)'::text, p.cheque_numero, p.cheque_tireur) ||
        CASE WHEN c.frais > 0::numeric THEN format(', frais %s DA'::text, c.frais) ELSE ''::text END AS libelle,
    p.cheque_banque AS reference,
    u.nom_complet AS employe,
    'calcule'::text AS origine,
    c.id AS source_id,
    c.cree_le
   FROM cheque_impaye c
     JOIN remise_cheques r ON r.id = c.remise_id
     JOIN paiement p ON p.id = c.paiement_id
     JOIN utilisateur u ON u.id = c.utilisateur_id;

-- ---------------------------------------------------------------------
-- 6. Synchronisation : montantes, comme paiement et credit_mouvement ; les coordonnées bancaires du chèque et le motif du rejet
--    restent à l'officine (données personnelles, inutiles au central)
-- ---------------------------------------------------------------------
UPDATE sync_table SET colonnes_exclues = '{cle_idempotence,cheque_numero,cheque_banque,cheque_date,cheque_tireur}'
WHERE nom_table = 'paiement' AND NOT ('cheque_tireur' = ANY (colonnes_exclues));
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('cheque_impaye', 'montante', '{motif}', '{patient_id}', false, 'Chèque client revenu impayé, script 258'),
    ('cheque_impaye_vente', 'montante', '{}', '{}', false, 'Dette d''un chèque impayé rattachée aux ventes, script 258')
ON CONFLICT (nom_table) DO NOTHING;

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
