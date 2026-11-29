-- =====================================================================
-- Retour arrière du script 176 (ventes en attente : la reprise réserve la vente au lieu de la supprimer)
--   Retire panier_attente.reprise_poste et panier_attente.reprise_jusqua. Les ventes en attente réservées à ce moment (reprises et
--   ouvertes sur un poste) redeviennent visibles de tous les postes : à lancer caisses fermées, après avoir encaissé ou remis en
--   attente les ventes reprises, avec une version de l'API d'avant 176 (qui supprime la vente à la reprise).
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

ALTER TABLE panier_attente DROP COLUMN IF EXISTS reprise_jusqua;
ALTER TABLE panier_attente DROP COLUMN IF EXISTS reprise_poste;
