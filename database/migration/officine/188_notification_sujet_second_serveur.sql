-- =====================================================================
-- 188 -- Sujet de notification dédié « second_serveur » (décision du titulaire, 2026-11-29)
--   Les alertes du 2e serveur (panne, égalité, API muette, réplication synchrone, serveur remplacé, rapport de bascule...) passaient par
--   le sujet « synchronisation ». Elles ont désormais leur sujet : destinataires, canaux et activation se règlent comme les autres sujets.
--   * destinataire_notification.types et message_sortant.type admettent 'second_serveur' (contraintes à liste, gardées, rejouables) ;
--   * par défaut, tout destinataire abonné à « synchronisation » l'est aussi à « second_serveur » : aucune alerte perdue à la mise à jour
--     (posé une seule fois, au passage de la contrainte).
--   Retour arrière : database/migration/officine/retour/188_notification_sujet_second_serveur_retour.sql.
-- Idempotent et rejouable sur une base plus récente. A exécuter après 141_mutualisation_reglages.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'destinataire_notification_types_check' AND pg_get_constraintdef(oid) LIKE '%''second_serveur''%') THEN
        ALTER TABLE destinataire_notification DROP CONSTRAINT IF EXISTS destinataire_notification_types_check;
        ALTER TABLE destinataire_notification ADD CONSTRAINT destinataire_notification_types_check
            CHECK (types <@ ARRAY['rapport_quotidien', 'ecart_caisse', 'lot_bloque', 'sauvegarde', 'ecart_inventaire', 'lot_delaisse', 'surveillance', 'synchronisation', 'reglages_centraux', 'second_serveur']);
        UPDATE destinataire_notification SET types = types || 'second_serveur'::text
        WHERE 'synchronisation' = ANY (types) AND NOT 'second_serveur' = ANY (types);
    END IF;
END $garde$;

DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'message_sortant_type_check' AND pg_get_constraintdef(oid) LIKE '%''second_serveur''%') THEN
        ALTER TABLE message_sortant DROP CONSTRAINT IF EXISTS message_sortant_type_check;
        ALTER TABLE message_sortant ADD CONSTRAINT message_sortant_type_check
            CHECK (type = ANY (ARRAY['rapport_quotidien', 'ecart_caisse', 'lot_bloque', 'sauvegarde', 'ecart_inventaire', 'lot_delaisse', 'surveillance', 'synchronisation', 'reglages_centraux', 'second_serveur', 'test']));
    END IF;
END $garde$;
