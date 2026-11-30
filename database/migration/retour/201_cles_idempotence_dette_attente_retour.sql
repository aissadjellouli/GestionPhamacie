-- =====================================================================
-- Retour arrière du script 201 (clés d'idempotence du règlement de dette et de la mise en attente)
--   Retire les index uniques et les colonnes paiement.cle_idempotence et panier_attente.cle_idempotence (les clés déjà notées sont
--   perdues : un nouvel essai ne serait plus reconnu), et remet la liste vide des colonnes exclues de paiement. L'API d'avant 201 ne les
--   lit pas.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DROP INDEX IF EXISTS ux_paiement_cle_idempotence;
ALTER TABLE paiement DROP COLUMN IF EXISTS cle_idempotence;
DROP INDEX IF EXISTS ux_panier_attente_cle_idempotence;
ALTER TABLE panier_attente DROP COLUMN IF EXISTS cle_idempotence;
UPDATE sync_table SET colonnes_exclues = '{}' WHERE nom_table = 'paiement' AND colonnes_exclues = '{cle_idempotence}';
