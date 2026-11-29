-- =====================================================================
-- Tests du script 193 (horizon des commandes saisonnières, sujet de notification « commandes_gardes ») et de son retour arrière,
-- en transaction ANNULÉE, depuis la racine du dépôt, sur une base JETABLE (jamais sur une base de travail) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/193_saisons_horizon_sujet_commandes_gardes_tests.sql
-- =====================================================================
BEGIN;

-- Départ : état d'avant le script (retour arrière), avec un destinataire abonné à la synchronisation et un autre non
\ir ../migration/retour/193_saisons_horizon_sujet_commandes_gardes_retour.sql
INSERT INTO destinataire_notification (nom, email, canal_email, canal_sms, types, valide, actif)
VALUES ('Essai abonné', 'abonne@essai.invalid', true, false, ARRAY['synchronisation', 'second_serveur'], true, true),
       ('Essai autre', 'autre@essai.invalid', true, false, ARRAY['sauvegarde'], true, true);

\ir ../migration/193_saisons_horizon_sujet_commandes_gardes.sql
\ir ../migration/193_saisons_horizon_sujet_commandes_gardes.sql

DO $$
BEGIN
    -- Horizon : 30 jours par défaut, de 7 à 90
    ASSERT (SELECT horizon_jours FROM parametre_saison WHERE id = 1) = 30, 'horizon de départ : 30 jours';
    UPDATE parametre_saison SET horizon_jours = 7 WHERE id = 1;
    UPDATE parametre_saison SET horizon_jours = 90 WHERE id = 1;
    BEGIN
        UPDATE parametre_saison SET horizon_jours = 6 WHERE id = 1;
        RAISE EXCEPTION 'un horizon de 6 jours aurait dû être refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE parametre_saison SET horizon_jours = 91 WHERE id = 1;
        RAISE EXCEPTION 'un horizon de 91 jours aurait dû être refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    UPDATE parametre_saison SET horizon_jours = 30 WHERE id = 1;

    -- Sujet : admis par les deux contraintes, second_serveur conservé
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'destinataire_notification_types_check') LIKE '%commandes_gardes%', 'sujet des destinataires admis';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'message_sortant_type_check') LIKE '%commandes_gardes%', 'sujet des messages admis';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'message_sortant_type_check') LIKE '%second_serveur%', 'sujet du 2e serveur conservé (messages)';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'destinataire_notification_types_check') LIKE '%second_serveur%', 'sujet du 2e serveur conservé (destinataires)';
    ASSERT (SELECT types FROM destinataire_notification WHERE nom = 'Essai abonné') @> ARRAY['synchronisation', 'second_serveur', 'commandes_gardes'], 'abonné à la synchronisation : aussi abonné au nouveau sujet';
    ASSERT NOT (SELECT 'commandes_gardes' = ANY (types) FROM destinataire_notification WHERE nom = 'Essai autre'), 'un destinataire non abonné à la synchronisation ne reçoit pas le nouveau sujet';
    -- Rejeu : l'abonnement n'est pas reposé (un destinataire qui l'a retiré ne le retrouve pas)
    UPDATE destinataire_notification SET types = array_remove(types, 'commandes_gardes') WHERE nom = 'Essai abonné';
END $$;
\ir ../migration/193_saisons_horizon_sujet_commandes_gardes.sql
DO $$
BEGIN
    ASSERT NOT (SELECT 'commandes_gardes' = ANY (types) FROM destinataire_notification WHERE nom = 'Essai abonné'), 'le rejeu ne repose pas l''abonnement';
    UPDATE destinataire_notification SET types = types || 'commandes_gardes'::text WHERE nom = 'Essai abonné';
END $$;

-- Un message du sujet est accepté, puis le retour le repasse sous « synchronisation » sans rien supprimer
INSERT INTO message_sortant (canal, destinataire_id, adresse, type, objet, corps)
SELECT 'email', id, email, 'commandes_gardes', 'Essai 193', 'Essai' FROM destinataire_notification WHERE nom = 'Essai abonné';
UPDATE parametre_saison SET horizon_jours = 45 WHERE id = 1;
\ir ../migration/retour/193_saisons_horizon_sujet_commandes_gardes_retour.sql
\ir ../migration/retour/193_saisons_horizon_sujet_commandes_gardes_retour.sql
DO $$
BEGIN
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'message_sortant_type_check') NOT LIKE '%commandes_gardes%', 'sujet retiré des messages';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'destinataire_notification_types_check') NOT LIKE '%commandes_gardes%', 'sujet retiré des destinataires';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'message_sortant_type_check') LIKE '%second_serveur%', 'sujet du 2e serveur conservé après le retour';
    ASSERT (SELECT count(*) FROM message_sortant WHERE objet = 'Essai 193' AND type = 'synchronisation') = 1, 'le message est conservé sous « synchronisation »';
    ASSERT (SELECT types FROM destinataire_notification WHERE nom = 'Essai abonné') @> ARRAY['synchronisation', 'second_serveur'], 'abonnements d''avant conservés';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'parametre_saison' AND column_name = 'horizon_jours'), 'colonne horizon retirée';
END $$;

-- Remise : le script se rejoue après le retour, avec l'horizon de départ
\ir ../migration/193_saisons_horizon_sujet_commandes_gardes.sql
DO $$
BEGIN
    ASSERT (SELECT horizon_jours FROM parametre_saison WHERE id = 1) = 30, 'horizon de départ après remise';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'message_sortant_type_check') LIKE '%commandes_gardes%', 'sujet admis après remise';
END $$;

\echo 'Tests 193 : OK (transaction annulée)'
ROLLBACK;
