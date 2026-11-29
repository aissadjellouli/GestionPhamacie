-- =====================================================================
-- Tests du script 188 (sujet de notification « second_serveur ») et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, sur une base JETABLE (jamais sur une base de travail) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/188_notification_sujet_second_serveur_tests.sql
-- =====================================================================
BEGIN;

-- Un destinataire abonné à la synchronisation, un autre non : seul le premier reçoit le nouveau sujet par défaut
\ir ../migration/retour/188_notification_sujet_second_serveur_retour.sql
INSERT INTO destinataire_notification (nom, email, canal_email, canal_sms, types, valide, actif)
VALUES ('Essai abonné', 'abonne@essai.invalid', true, false, ARRAY['synchronisation'], true, true),
       ('Essai autre', 'autre@essai.invalid', true, false, ARRAY['sauvegarde'], true, true);

\ir ../migration/188_notification_sujet_second_serveur.sql
\ir ../migration/188_notification_sujet_second_serveur.sql

DO $$
BEGIN
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'destinataire_notification_types_check') LIKE '%second_serveur%', 'sujet des destinataires admis';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'message_sortant_type_check') LIKE '%second_serveur%', 'sujet des messages admis';
    ASSERT (SELECT types FROM destinataire_notification WHERE nom = 'Essai abonné') @> ARRAY['synchronisation', 'second_serveur'], 'même destinataires que la synchronisation par défaut';
    ASSERT NOT (SELECT 'second_serveur' = ANY (types) FROM destinataire_notification WHERE nom = 'Essai autre'), 'un destinataire non abonné à la synchronisation ne reçoit pas le nouveau sujet';
    -- Rejeu : l'abonnement n'est pas reposé (un destinataire qui l'a retiré ne le retrouve pas)
    UPDATE destinataire_notification SET types = array_remove(types, 'second_serveur') WHERE nom = 'Essai abonné';
END $$;
\ir ../migration/188_notification_sujet_second_serveur.sql
DO $$
BEGIN
    ASSERT NOT (SELECT 'second_serveur' = ANY (types) FROM destinataire_notification WHERE nom = 'Essai abonné'), 'le rejeu ne repose pas l''abonnement';
    UPDATE destinataire_notification SET types = types || 'second_serveur'::text WHERE nom = 'Essai abonné';
END $$;

-- Un message du sujet est accepté, puis le retour le repasse sous « synchronisation » sans rien supprimer
INSERT INTO message_sortant (canal, destinataire_id, adresse, type, objet, corps)
SELECT 'email', id, email, 'second_serveur', 'Essai', 'Essai' FROM destinataire_notification WHERE nom = 'Essai abonné';
\ir ../migration/retour/188_notification_sujet_second_serveur_retour.sql
\ir ../migration/retour/188_notification_sujet_second_serveur_retour.sql
DO $$
BEGIN
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'message_sortant_type_check') NOT LIKE '%second_serveur%', 'sujet retiré des messages';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'destinataire_notification_types_check') NOT LIKE '%second_serveur%', 'sujet retiré des destinataires';
    ASSERT (SELECT count(*) FROM message_sortant WHERE objet = 'Essai' AND type = 'synchronisation') = 1, 'le message est conservé sous « synchronisation »';
    ASSERT (SELECT types FROM destinataire_notification WHERE nom = 'Essai abonné') = ARRAY['synchronisation'], 'abonnement à la synchronisation conservé';
END $$;

ROLLBACK;
