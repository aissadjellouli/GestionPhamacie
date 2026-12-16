-- =====================================================================
-- Retour arrière du script 255 (durée minimale de péremption à la réception)
--   PERDU : le réglage peremption_min_mois et les motifs de la liste « reception_peremption_courte » (y compris ceux ajoutés par le
--   titulaire). Les réceptions déjà faites et leurs lignes du journal (action reception_peremption_courte) restent.
--   Idempotent. A lancer seul, hors de la suite numérotée.
-- =====================================================================
SET client_encoding = 'UTF8';

DELETE FROM sync_table WHERE nom_table = 'parametre_reception';
DROP TABLE IF EXISTS parametre_reception;

DELETE FROM motif_reglable WHERE liste = 'reception_peremption_courte';

-- Liste de valeurs de motif_reglable.liste remise sans la valeur du script
DO $retour$
DECLARE
    def      text;
    valeurs  text[];
BEGIN
    SELECT pg_get_constraintdef(oid) INTO def FROM pg_constraint
    WHERE conrelid = 'motif_reglable'::regclass AND contype = 'c' AND conname = 'ck_motif_reglable_liste';
    IF def IS NULL OR def !~ '[''{,]reception_peremption_courte[''},]' THEN
        RETURN;
    END IF;
    SELECT array_agg(DISTINCT v ORDER BY v) INTO valeurs FROM (
        SELECT (regexp_matches(def, '[''{,]([a-z0-9_]+)(?=[''},])', 'g'))[1] AS v
    ) x WHERE v <> 'reception_peremption_courte';
    ALTER TABLE motif_reglable DROP CONSTRAINT ck_motif_reglable_liste;
    EXECUTE format('ALTER TABLE motif_reglable ADD CONSTRAINT ck_motif_reglable_liste CHECK (liste = ANY (%L::text[]))', valeurs);
END $retour$;
