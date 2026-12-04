-- =====================================================================
-- 193 -- Commandes saisonnières : horizon réglable, et sujet de notification « Commandes et gardes » (décisions du titulaire, 2026-11-29)
--   1. Horizon de la commande saisonnière : pour un produit en saison, la quantité suggérée couvre N jours de besoin prévu (30 par défaut,
--      réglable de 7 à 90) au lieu de « délai + sécurité » ; hors saison rien ne change. Le besoin part de la consommation moyenne des
--      365 derniers jours (calcul dans l'application, aucune donnée supplémentaire en base) :
--      * parametre_saison.horizon_jours, 30 par défaut, contrainte ck_parametre_saison_horizon (7 à 90) ;
--   2. Sujet de notification dédié « commandes_gardes » (« Commandes et gardes ») pour l'alerte avant saison et le rappel de la veille d'une
--      garde, qui passaient par « synchronisation » :
--      * destinataire_notification.types et message_sortant.type admettent 'commandes_gardes' (contraintes à liste, gardées, rejouables) ;
--      * par défaut, tout destinataire abonné à « synchronisation » l'est aussi à « commandes_gardes » : aucune alerte perdue à la mise à
--        jour (posé une seule fois, au passage de la contrainte).
--   Retour arrière : database/migration/officine/retour/193_saisons_horizon_sujet_commandes_gardes_retour.sql.
-- Idempotent et rejouable sur une base plus récente. A exécuter après 191_commandes_saisonnieres.sql (le 192 est réservé à un autre lot).
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

-- ---- 1. Horizon de la commande saisonnière ---------------------------------------------------------------------------
ALTER TABLE parametre_saison ADD COLUMN IF NOT EXISTS horizon_jours integer NOT NULL DEFAULT 30;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_parametre_saison_horizon') THEN
        ALTER TABLE parametre_saison ADD CONSTRAINT ck_parametre_saison_horizon CHECK (horizon_jours BETWEEN 7 AND 90);
    END IF;
END $garde$;
COMMENT ON COLUMN parametre_saison.horizon_jours IS 'Jours de besoin prévu que la quantité suggérée couvre pour un produit en saison (30 jours par défaut, de 7 à 90) ; la consommation de départ est la moyenne des 365 derniers jours';

-- ---- 2. Sujet de notification « commandes_gardes » -------------------------------------------------------------------
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'destinataire_notification_types_check' AND pg_get_constraintdef(oid) LIKE '%''commandes_gardes''%') THEN
        ALTER TABLE destinataire_notification DROP CONSTRAINT IF EXISTS destinataire_notification_types_check;
        ALTER TABLE destinataire_notification ADD CONSTRAINT destinataire_notification_types_check
            CHECK (types <@ ARRAY['rapport_quotidien', 'ecart_caisse', 'lot_bloque', 'sauvegarde', 'ecart_inventaire', 'lot_delaisse', 'surveillance', 'synchronisation', 'reglages_centraux', 'second_serveur', 'commandes_gardes']);
        UPDATE destinataire_notification SET types = types || 'commandes_gardes'::text
        WHERE 'synchronisation' = ANY (types) AND NOT 'commandes_gardes' = ANY (types);
    END IF;
END $garde$;

DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'message_sortant_type_check' AND pg_get_constraintdef(oid) LIKE '%''commandes_gardes''%') THEN
        ALTER TABLE message_sortant DROP CONSTRAINT IF EXISTS message_sortant_type_check;
        ALTER TABLE message_sortant ADD CONSTRAINT message_sortant_type_check
            CHECK (type = ANY (ARRAY['rapport_quotidien', 'ecart_caisse', 'lot_bloque', 'sauvegarde', 'ecart_inventaire', 'lot_delaisse', 'surveillance', 'synchronisation', 'reglages_centraux', 'second_serveur', 'commandes_gardes', 'test']));
    END IF;
END $garde$;
