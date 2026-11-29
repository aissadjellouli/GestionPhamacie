-- =====================================================================
-- Retour arrière du script 193 (horizon des commandes saisonnières et sujet de notification « commandes_gardes »)
--   * Les messages déjà en file ou envoyés sous « commandes_gardes » repassent sous « synchronisation » (rien n'est supprimé) ; les
--     abonnements au sujet sont retirés (le destinataire reste abonné à « synchronisation », où le script 193 l'avait copié) ; les deux
--     contraintes reviennent à la liste d'avant (avec « second_serveur » du script 188).
--   * La colonne parametre_saison.horizon_jours est supprimée : seul ce réglage est perdu.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'message_sortant_type_check' AND pg_get_constraintdef(oid) LIKE '%''commandes_gardes''%') THEN
        ALTER TABLE message_sortant DROP CONSTRAINT message_sortant_type_check;
        UPDATE message_sortant SET type = 'synchronisation' WHERE type = 'commandes_gardes';
        ALTER TABLE message_sortant ADD CONSTRAINT message_sortant_type_check
            CHECK (type = ANY (ARRAY['rapport_quotidien', 'ecart_caisse', 'lot_bloque', 'sauvegarde', 'ecart_inventaire', 'lot_delaisse', 'surveillance', 'synchronisation', 'reglages_centraux', 'second_serveur', 'test']));
    END IF;
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'destinataire_notification_types_check' AND pg_get_constraintdef(oid) LIKE '%''commandes_gardes''%') THEN
        ALTER TABLE destinataire_notification DROP CONSTRAINT destinataire_notification_types_check;
        UPDATE destinataire_notification SET types = array_remove(types, 'commandes_gardes') WHERE 'commandes_gardes' = ANY (types);
        ALTER TABLE destinataire_notification ADD CONSTRAINT destinataire_notification_types_check
            CHECK (types <@ ARRAY['rapport_quotidien', 'ecart_caisse', 'lot_bloque', 'sauvegarde', 'ecart_inventaire', 'lot_delaisse', 'surveillance', 'synchronisation', 'reglages_centraux', 'second_serveur']);
    END IF;
END $retour$;

ALTER TABLE IF EXISTS parametre_saison DROP CONSTRAINT IF EXISTS ck_parametre_saison_horizon;
ALTER TABLE IF EXISTS parametre_saison DROP COLUMN IF EXISTS horizon_jours;
