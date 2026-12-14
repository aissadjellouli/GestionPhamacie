-- =====================================================================
-- 240 -- Code d'activation obligatoire (décision du titulaire du 2026-12-12, « go 1 » ; docs/offre-et-options.md)
--   Sans code d'activation signé par l'éditeur ET lié à ce serveur (code version 2), l'API compte 30 jours d'essai depuis l'installation,
--   puis passe en lecture seule (consultation et export ; plus de vente ni d'écriture). Le début de l'essai est gardé :
--     * ici, dans offre_essai (une seule ligne, posée à la création de la base par 03_seed_referentiel.sql, ou au passage de ce script sur
--       une base existante), jamais modifiée ni effacée (déclencheurs) ;
--     * hors base, dans le fichier de la date plancher du serveur (C:\ProgramData\Tracodex\Offre\date-plancher.json) : une base recréée sur
--       le même serveur ne rouvre pas l'essai. L'API retient le plus ancien des deux et compte au jour effectif (date plancher).
--   Table locale, jamais envoyée au central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/240_offre_debut_essai_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 239.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.activation_offre') IS NULL OR to_regclass('public.sync_table') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'reseau_adhesion' AND column_name = 'voir_tout_stock') THEN
        RAISE EXCEPTION 'Passer 239_reseau_voir_tout_stock_groupe.sql (et 172) avant 240. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS offre_essai (
    id        smallint    PRIMARY KEY DEFAULT 1,
    debut_le  timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_offre_essai_une_ligne CHECK (id = 1)
);
COMMENT ON TABLE offre_essai IS 'Script 240 : début de la période d''essai de 30 jours sans code d''activation lié au serveur (une ligne, posée à l''installation, jamais modifiée)';

-- Jamais modifiée ni effacée (le compte de l'API n'est pas propriétaire de la table : il ne peut pas retirer ces déclencheurs)
CREATE OR REPLACE FUNCTION offre_essai_refuser_modification() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    RAISE EXCEPTION 'offre_essai : le début de l''essai ne se modifie ni ne s''efface (script 240)';
END $$;
DROP TRIGGER IF EXISTS trg_offre_essai_ajout_seul ON offre_essai;
CREATE TRIGGER trg_offre_essai_ajout_seul BEFORE UPDATE OR DELETE ON offre_essai
    FOR EACH ROW EXECUTE FUNCTION offre_essai_refuser_modification();
DROP TRIGGER IF EXISTS trg_offre_essai_vidage ON offre_essai;
CREATE TRIGGER trg_offre_essai_vidage BEFORE TRUNCATE ON offre_essai
    FOR EACH STATEMENT EXECUTE FUNCTION offre_essai_refuser_modification();

-- Base existante : l'essai commence au passage de ce script (rien n'est en production : aucune base de client à reprendre)
INSERT INTO offre_essai DEFAULT VALUES ON CONFLICT (id) DO NOTHING;

-- Synchronisation : table locale, jamais envoyée au central
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('offre_essai', 'jamais', '{id}', '{}', '{}', false, 'Offre : début de la période d''essai sans code lié au serveur, script 240')
ON CONFLICT (nom_table) DO NOTHING;
