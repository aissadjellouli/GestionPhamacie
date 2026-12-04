-- =====================================================================
-- Pharma Officine : COMPLÉMENTS PROPRES À CHAQUE INSTALLATION DU CENTRAL (après 02_schema_central.sql)
--
-- Ce qui ne peut pas être figé dans 02_schema_central.sql, et que 00_creer_base_centrale.ps1 passe juste après lui :
--   1. clé secrète des identifiants publics de Tracodex Qarib (vitrine_cle_id_public, script 080) : tirée au sort ICI, une fois par
--      serveur central ; jamais dans le dépôt (sinon tous les centraux partageraient la même) ;
--   2. clé secrète des codes de retrait de Tracodex Qarib « ordonnance et réservation » (patient_cle_code, script 091) : tirée au sort ICI,
--      une fois par serveur central ; jamais dans le dépôt (la changer rendrait tous les codes en cours inutilisables) ;
--   3. partitions mensuelles de lot_recu (mois précédent à mois + 2, script 001) : elles dépendent de la date d'installation.
-- Idempotent : une clé déjà tirée n'est jamais remplacée (la changer changerait tous les identifiants publics).
-- =====================================================================

INSERT INTO vitrine_cle_id_public (id, cle) VALUES (1, gen_random_bytes(32)) ON CONFLICT (id) DO NOTHING;
INSERT INTO patient_cle_code (id, cle) VALUES (1, gen_random_bytes(32)) ON CONFLICT (id) DO NOTHING;

DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM lot_recu_defaut) THEN PERFORM cloud_creer_partitions(1, 2); END IF;
END $$;
