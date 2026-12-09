-- =====================================================================
-- 224 -- Nombre de ventes en attente par poste réglable (décision du titulaire du 2026-12-09)
--   * parametre_caisse.attente_max_par_poste : au-delà, une nouvelle mise en attente est refusée sur le poste ; 50 par défaut
--     (20 figé dans le code avant), de 5 à 200, réglé dans Administration › Caisse (droit admin.parametres, journal avant → après).
--     Baisser sous le nombre déjà en attente est permis : seules les nouvelles mises en attente sont refusées.
--   Aucune donnée existante modifiée (la ligne existante prend 50). Retour : retour/224_attente_max_par_poste_retour.sql.
--   Idempotent et rejouable. A exécuter après 223.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.demande_confrere') IS NULL OR to_regclass('public.parametre_caisse') IS NULL THEN
        RAISE EXCEPTION 'Passer 223_demandes_confrere.sql avant 224. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE parametre_caisse ADD COLUMN IF NOT EXISTS attente_max_par_poste int NOT NULL DEFAULT 50;

DO $contrainte$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_parametre_caisse_attente_max') THEN
        ALTER TABLE parametre_caisse ADD CONSTRAINT ck_parametre_caisse_attente_max CHECK (attente_max_par_poste BETWEEN 5 AND 200);
    END IF;
END $contrainte$;

COMMENT ON COLUMN parametre_caisse.attente_max_par_poste IS 'Ventes en attente au plus par poste (5 à 200, 50 par défaut), script 224';
