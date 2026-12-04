-- =====================================================================
-- 201 -- Clés d'idempotence du règlement de dette et de la mise en attente (revue de code du 2026-11-30, n° 17)
--   Après un délai dépassé ou une panne, un nouvel essai pouvait régler deux fois la dette d'un patient ou créer deux ventes en attente
--   identiques. Comme l'encaissement (vente.cle_encaissement, script 073), le poste envoie désormais une clé par règlement et par mise en
--   attente, gardée pour tout nouvel essai du même envoi ; le serveur ne l'enregistre qu'une fois et rend l'enregistrement existant.
--   * paiement.cle_idempotence (uuid, facultative) et index unique ux_paiement_cle_idempotence (clés renseignées seulement) ;
--     colonne technique jamais envoyée au serveur central (sync_table.colonnes_exclues de paiement) ;
--   * panier_attente.cle_idempotence (uuid, facultative) et index unique ux_panier_attente_cle_idempotence.
--   Aucune donnée existante modifiée (colonnes ajoutées vides).
--   Retour arrière : database/migration/officine/retour/201_cles_idempotence_dette_attente_retour.sql.
-- Idempotent et rejouable sur une base plus récente. A exécuter après 200_pharmacie_adresse_regle_unique.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

ALTER TABLE paiement ADD COLUMN IF NOT EXISTS cle_idempotence uuid;
CREATE UNIQUE INDEX IF NOT EXISTS ux_paiement_cle_idempotence ON paiement (cle_idempotence) WHERE cle_idempotence IS NOT NULL;
COMMENT ON COLUMN paiement.cle_idempotence IS 'Clé du règlement créée par le poste, gardée pour tout nouvel essai : un même règlement n''est enregistré qu''une fois (script 201, revue n° 17) ; jamais envoyée au serveur central.';

ALTER TABLE panier_attente ADD COLUMN IF NOT EXISTS cle_idempotence uuid;
CREATE UNIQUE INDEX IF NOT EXISTS ux_panier_attente_cle_idempotence ON panier_attente (cle_idempotence) WHERE cle_idempotence IS NOT NULL;
COMMENT ON COLUMN panier_attente.cle_idempotence IS 'Clé de la mise en attente créée par le poste, gardée pour tout nouvel essai du même panier : une seule vente en attente (script 201, revue n° 17).';

-- Colonne technique : jamais envoyée au serveur central (la table miroir paiement ne change pas)
UPDATE sync_table SET colonnes_exclues = '{cle_idempotence}' WHERE nom_table = 'paiement' AND colonnes_exclues = '{}';
