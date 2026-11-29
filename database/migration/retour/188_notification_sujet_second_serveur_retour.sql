-- =====================================================================
-- Retour arrière du script 188 (sujet de notification « second_serveur »)
--   Les messages déjà en file ou envoyés sous ce sujet repassent sous « synchronisation » (rien n'est supprimé) ; les abonnements au
--   sujet sont retirés (le destinataire reste abonné à « synchronisation », où le script 188 l'avait copié) ; les deux contraintes
--   reviennent à la liste d'avant. Rejouable sans erreur. A lancer seul, hors de la suite numérotée.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'message_sortant_type_check' AND pg_get_constraintdef(oid) LIKE '%''second_serveur''%') THEN
        ALTER TABLE message_sortant DROP CONSTRAINT message_sortant_type_check;
        UPDATE message_sortant SET type = 'synchronisation' WHERE type = 'second_serveur';
        ALTER TABLE message_sortant ADD CONSTRAINT message_sortant_type_check
            CHECK (type = ANY (ARRAY['rapport_quotidien', 'ecart_caisse', 'lot_bloque', 'sauvegarde', 'ecart_inventaire', 'lot_delaisse', 'surveillance', 'synchronisation', 'reglages_centraux', 'test']));
    END IF;
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'destinataire_notification_types_check' AND pg_get_constraintdef(oid) LIKE '%''second_serveur''%') THEN
        ALTER TABLE destinataire_notification DROP CONSTRAINT destinataire_notification_types_check;
        UPDATE destinataire_notification SET types = array_remove(types, 'second_serveur') WHERE 'second_serveur' = ANY (types);
        ALTER TABLE destinataire_notification ADD CONSTRAINT destinataire_notification_types_check
            CHECK (types <@ ARRAY['rapport_quotidien', 'ecart_caisse', 'lot_bloque', 'sauvegarde', 'ecart_inventaire', 'lot_delaisse', 'surveillance', 'synchronisation', 'reglages_centraux']);
    END IF;
END $retour$;
