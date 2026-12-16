-- =====================================================================
-- 255 -- Durée minimale de péremption à la réception (décision du titulaire du 2026-12-15 : « accepté avec motif, 6 mois par défaut » ;
--        docs/regles-metier.md « Réception : péremption trop courte »).
--   * parametre_reception : réglage du titulaire, peremption_min_mois (6 par défaut, 0 = contrôle désactivé, au plus 60).
--     Un lot reçu qui périme avant aujourd'hui + ce nombre de mois n'entre qu'avec un motif choisi, inscrit au journal
--     (action reception_peremption_courte). Un lot déjà périmé reste refusé, sans exception.
--   * Liste réglable « reception_peremption_courte » (motif_reglable) : motifs de départ, « Autre » avec un texte.
--   Table locale, jamais envoyée au serveur central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée
--   (la liste de valeurs de motif_reglable.liste est élargie, sans perdre de valeur).
--   Retour : retour/255_peremption_minimale_reception_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 254.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.motif_reglable') IS NULL OR to_regclass('public.sync_table') IS NULL OR to_regclass('public.utilisateur') IS NULL THEN
        RAISE EXCEPTION 'Passer 254_prevenir_patient_canaux_relais.sql avant 255. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Réglage du titulaire
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS parametre_reception (
    id                   integer     PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    peremption_min_mois  integer     NOT NULL DEFAULT 6 CHECK (peremption_min_mois BETWEEN 0 AND 60),
    modifie_le           timestamptz,
    modifie_par          bigint      REFERENCES utilisateur (id)
);
COMMENT ON TABLE parametre_reception IS 'Réception des livraisons (script 255) : durée minimale de péremption en mois (6 par défaut, 0 = contrôle désactivé) ; un lot plus court n''entre qu''avec un motif inscrit au journal';
INSERT INTO parametre_reception (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

-- ---------------------------------------------------------------------
-- 2. Liste réglable des motifs (liste de valeurs refaite seulement si la valeur du script manque)
-- ---------------------------------------------------------------------
DO $garde$
DECLARE
    c        text;
    def      text;
    valeurs  text[];
BEGIN
    SELECT conname, pg_get_constraintdef(oid) INTO c, def FROM pg_constraint
    WHERE conrelid = 'motif_reglable'::regclass AND contype = 'c' AND conname = 'ck_motif_reglable_liste';
    IF def ~ '[''{,]reception_peremption_courte[''},]' THEN
        RETURN;
    END IF;
    SELECT array_agg(DISTINCT v ORDER BY v) INTO valeurs FROM (
        SELECT (regexp_matches(COALESCE(def, ''), '[''{,]([a-z0-9_]+)(?=[''},])', 'g'))[1] AS v
        UNION SELECT liste FROM motif_reglable
        UNION SELECT 'reception_peremption_courte'
    ) x;
    IF c IS NOT NULL THEN
        EXECUTE format('ALTER TABLE motif_reglable DROP CONSTRAINT %I', c);
    END IF;
    EXECUTE format('ALTER TABLE motif_reglable ADD CONSTRAINT ck_motif_reglable_liste CHECK (liste = ANY (%L::text[]))', valeurs);
END $garde$;

INSERT INTO motif_reglable (liste, code, libelle, systeme, ordre) VALUES
    ('reception_peremption_courte', 'besoin_urgent',       'Besoin urgent (rupture, patient en attente)',   false, 10),
    ('reception_peremption_courte', 'seul_lot_disponible', 'Seul lot disponible chez le grossiste',         false, 20),
    ('reception_peremption_courte', 'reprise_garantie',    'Reprise des invendus garantie par le grossiste', false, 30),
    ('reception_peremption_courte', 'ecoulement_rapide',   'Écoulement rapide prévu',                       false, 40),
    ('reception_peremption_courte', 'autre',               'Autre (préciser)',                              true,  999)
ON CONFLICT (liste, code) DO NOTHING;

-- ---------------------------------------------------------------------
-- 3. Synchronisation : table locale
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('parametre_reception', 'jamais', '{}', '{}', false, 'Réception : durée minimale de péremption, réglage du titulaire, script 255')
ON CONFLICT (nom_table) DO NOTHING;
