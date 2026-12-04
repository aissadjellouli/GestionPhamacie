-- =====================================================================
-- 176 -- Ventes en attente : la reprise réserve la vente au lieu de la supprimer
--   Décision du titulaire du 2026-11-29 : une vente en attente se reprend depuis n'importe quel poste ; reprise, elle disparaît de tous
--   les postes ; non finalisée (remise en attente, sortie de la Caisse, changement d'utilisateur, poste fermé ou planté), elle revient
--   partout avec son nom et son heure d'origine ; encaissée ou annulée (tous les produits retirés du panier), elle disparaît pour de bon.
--   * panier_attente.reprise_poste : poste qui a repris la vente (NULL : en attente, visible de tous les postes).
--   * panier_attente.reprise_jusqua : fin de la réservation, prolongée par le poste tant que la vente est ouverte ; passée, la vente
--     revient dans la liste de tous les postes (poste fermé ou planté pendant la reprise).
--   Données : aucune ligne modifiée (colonnes ajoutées vides : toutes les ventes en attente restent visibles).
--   Retour arrière : database/migration/officine/retour/176_ventes_attente_reprise_reservee_retour.sql.
-- Idempotent et rejouable sur une base plus récente.
-- A exécuter après 175_remise_medicament_au_controle.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

ALTER TABLE panier_attente ADD COLUMN IF NOT EXISTS reprise_poste text;
ALTER TABLE panier_attente ADD COLUMN IF NOT EXISTS reprise_jusqua timestamp with time zone;
COMMENT ON COLUMN panier_attente.reprise_poste IS 'Poste qui a repris la vente (script 176) ; NULL : en attente, visible de tous les postes.';
COMMENT ON COLUMN panier_attente.reprise_jusqua IS 'Fin de la réservation de la reprise (script 176), prolongée par le poste ; passée, la vente revient dans la liste de tous les postes.';
