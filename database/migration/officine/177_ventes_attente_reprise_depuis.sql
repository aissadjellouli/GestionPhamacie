-- =====================================================================
-- 177 -- Ventes en attente : heure de la reprise, pour l'afficher sur les autres postes
--   Décision du titulaire du 2026-11-29 : une vente reprise reste dans la liste des autres postes, grisée, « En cours sur <poste>
--   depuis hh:mm », sans « Reprendre » ni annulation (la 2e ouverture est bloquée par la réservation du script 176).
--   * panier_attente.reprise_depuis : heure de la reprise (posée à la reprise, jamais repoussée par la prolongation) ; NULL : pas reprise.
--   Données : les ventes réservées à ce moment prennent comme heure la fin de leur réservation moins 15 minutes (heure approchée,
--   aucune autre source) ; les autres restent vides.
--   Retour arrière : database/migration/officine/retour/177_ventes_attente_reprise_depuis_retour.sql.
-- Idempotent et rejouable sur une base plus récente.
-- A exécuter après 176_ventes_attente_reprise_reservee.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

ALTER TABLE panier_attente ADD COLUMN IF NOT EXISTS reprise_depuis timestamp with time zone;
COMMENT ON COLUMN panier_attente.reprise_depuis IS 'Heure de la reprise (script 177), affichée sur les autres postes ; NULL : pas reprise.';

UPDATE panier_attente SET reprise_depuis = reprise_jusqua - interval '15 minutes'
WHERE reprise_poste IS NOT NULL AND reprise_jusqua IS NOT NULL AND reprise_depuis IS NULL;
