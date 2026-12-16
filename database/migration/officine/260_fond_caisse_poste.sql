-- =====================================================================
-- 260 -- Fond de caisse par poste et comptage du fond à l'ouverture (décisions du titulaire du 2026-12-16 ;
--        docs/regles-metier.md « Fond de caisse à l'ouverture ») :
--   * fond_caisse_poste : fond de caisse réglé par le titulaire pour un poste de caisse ; il l'emporte sur le fond général
--     (parametre_caisse.fond_caisse_defaut). Un poste sans ligne garde le fond général. Réglage propre à l'officine.
--   * comptage_ouverture_caisse : détail par coupure du fond compté par le vendeur à l'ouverture (facultatif ; mêmes coupures que
--     comptage_caisse, qui reste celui de la clôture). Gardé dans l'officine.
--   * v_caisse_a_verser : le montant proposé au coffre laisse dans le tiroir le fond réglé pour le poste de la session, sinon le fond
--     général (avant : toujours le fond général). Mêmes colonnes, dans le même ordre.
--   Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/260_fond_caisse_poste_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 259.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'paiement' AND column_name = 'montant_recu')
       OR to_regclass('public.session_caisse') IS NULL OR to_regprocedure('public.sync_installer_declencheurs()') IS NULL THEN
        RAISE EXCEPTION 'Passer 259_montant_recu_vente.sql avant 260. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Fond de caisse par poste (réglage du titulaire)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS fond_caisse_poste (
    poste        text           PRIMARY KEY CHECK (length(btrim(poste)) BETWEEN 1 AND 100),
    fond         numeric(12,2)  NOT NULL CHECK (fond >= 0 AND fond <= 10000000),
    modifie_le   timestamptz    NOT NULL DEFAULT now(),
    modifie_par  bigint         REFERENCES utilisateur (id)
);
COMMENT ON TABLE fond_caisse_poste IS 'Script 260 : fond de caisse réglé par le titulaire pour un poste ; l''emporte sur parametre_caisse.fond_caisse_defaut';

-- ---------------------------------------------------------------------
-- 2. Comptage du fond à l'ouverture, par coupure (facultatif)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS comptage_ouverture_caisse (
    session_id  bigint         NOT NULL REFERENCES session_caisse (id),
    coupure     text           NOT NULL CHECK (coupure IN ('b2000', 'b1000', 'b500', 'b200', 'p100', 'autres')),
    nombre      integer        NOT NULL CHECK (nombre >= 0),
    montant     numeric(12,2)  NOT NULL CHECK (montant >= 0),
    PRIMARY KEY (session_id, coupure)
);
COMMENT ON TABLE comptage_ouverture_caisse IS 'Script 260 : fond compté par coupure par le vendeur à l''ouverture de la caisse (facultatif) ; la clôture reste dans comptage_caisse';

-- ---------------------------------------------------------------------
-- 3. Versement au coffre : le fond du poste reste dans le tiroir
-- ---------------------------------------------------------------------
CREATE OR REPLACE VIEW v_caisse_a_verser AS
SELECT s.id AS session_caisse_id, s.poste, s.fermee_le, u.nom_complet AS ouverte_par,
       COALESCE(s.montant_compte, s.montant_attendu) AS compte,
       GREATEST(COALESCE(s.montant_compte, s.montant_attendu)
                - COALESCE((SELECT f.fond FROM fond_caisse_poste f WHERE f.poste = s.poste),
                           (SELECT fond_caisse_defaut FROM parametre_caisse WHERE id = 1)), 0) AS propose
FROM session_caisse s
JOIN utilisateur u ON u.id = s.utilisateur_id
WHERE s.fermee_le IS NOT NULL
  AND s.fermee_le::date >= (SELECT date_initiale FROM compte_tresorerie WHERE type = 'coffre')
  AND NOT EXISTS (SELECT 1 FROM session_caisse n WHERE n.releve_de = s.id)
  AND NOT EXISTS (SELECT 1 FROM mouvement_tresorerie m WHERE m.session_caisse_id = s.id AND NOT m.pendant_session);

-- ---------------------------------------------------------------------
-- 4. Synchronisation : réglage et comptage gardés dans l'officine
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('fond_caisse_poste', 'jamais', '{poste}', '{}', '{}', false, 'Fond de caisse réglé par poste (local), script 260'),
    ('comptage_ouverture_caisse', 'jamais', '{session_id,coupure}', '{}', '{}', false, 'Fond compté par coupure à l''ouverture (local), script 260')
ON CONFLICT (nom_table) DO NOTHING;

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
