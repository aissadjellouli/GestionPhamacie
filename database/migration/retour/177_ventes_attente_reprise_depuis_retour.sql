-- =====================================================================
-- Retour arrière du script 177 (ventes en attente : heure de la reprise)
--   Retire panier_attente.reprise_depuis. Aucune vente en attente n'est perdue ni modifiée par ailleurs ; avec une version de l'API
--   d'avant 177, les ventes reprises ne sont plus affichées sur les autres postes (règle du script 176).
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

ALTER TABLE panier_attente DROP COLUMN IF EXISTS reprise_depuis;
