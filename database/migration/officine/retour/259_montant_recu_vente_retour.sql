-- =====================================================================
-- Retour du script 259 : la colonne paiement.montant_recu est retirée avec ses valeurs (sommes reçues en espèces depuis le 259) :
-- confirmer avec le titulaire avant de le passer. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

UPDATE sync_table SET colonnes_exclues = array_remove(colonnes_exclues, 'montant_recu') WHERE nom_table = 'paiement';
ALTER TABLE paiement DROP CONSTRAINT IF EXISTS ck_paiement_montant_recu;
ALTER TABLE paiement DROP COLUMN IF EXISTS montant_recu;

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
