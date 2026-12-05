-- =====================================================================
-- Tests du script qarib 004 (réservations non retirées) et de son retour, en transaction ANNULÉE, sur une base du service patient où les scripts 001 à 004 sont passés :
--   psql -U <propriétaire> -d <base qarib de test> -v ON_ERROR_STOP=1 -f database/migration/qarib/tests/004_reservations_non_retirees_tests.sql
-- Messages des trois nouveaux types acceptés (anciens types gardés, type inconnu refusé), suspension des réservations (empreinte du numéro, fin postérieure au
-- début, effacée avec rien d'autre), droits du rôle applicatif, idempotence, retour arrière puis aller de nouveau. Aucune donnée existante n'est touchée.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

INSERT INTO compte (id, pseudonyme, telephone_chiffre, telephone_hmac, prenom, etat)
VALUES ('c0000000-0000-0000-0000-000000000004', repeat('4a', 16), decode(repeat('ab', 40), 'hex'), decode(repeat('04', 32), 'hex'), 'Essai', 'actif');

DO $$
DECLARE refus boolean := false; t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['non_retiree', 'rappel_non_retiree', 'reservations_suspendues', 'refus', 'inactivite'] LOOP
        INSERT INTO message_patient (compte_id, type, restant, fin_le) VALUES ('c0000000-0000-0000-0000-000000000004', t, CASE WHEN t = 'rappel_non_retiree' THEN 2 END,
            CASE WHEN t = 'reservations_suspendues' THEN now() + interval '30 days' END);
    END LOOP;
    ASSERT (SELECT count(*) FROM message_patient WHERE compte_id = 'c0000000-0000-0000-0000-000000000004') = 5, 'trois nouveaux types et deux anciens acceptés';
    BEGIN INSERT INTO message_patient (compte_id, type) VALUES ('c0000000-0000-0000-0000-000000000004', 'inconnu'); EXCEPTION WHEN check_violation THEN refus := true; END;
    ASSERT refus, 'type inconnu refusé';
END $$;

DO $$
DECLARE refus boolean := false;
BEGIN
    INSERT INTO suspension_reservation (telephone_hmac, debut_le, fin_le) VALUES (decode(repeat('04', 32), 'hex'), now(), now() + interval '30 days');
    ASSERT (SELECT count(*) FROM suspension_reservation WHERE telephone_hmac = decode(repeat('04', 32), 'hex') AND fin_le > now()) = 1, 'suspension gardée sous l''empreinte du numéro';
    BEGIN INSERT INTO suspension_reservation (telephone_hmac, debut_le, fin_le) VALUES (decode(repeat('04', 32), 'hex'), now(), now() - interval '1 day'); EXCEPTION WHEN check_violation THEN refus := true; END;
    ASSERT refus, 'la fin doit suivre le début';
    refus := false;
    BEGIN INSERT INTO suspension_reservation (telephone_hmac, debut_le, fin_le) VALUES (decode('abcd', 'hex'), now(), now() + interval '1 day'); EXCEPTION WHEN check_violation THEN refus := true; END;
    ASSERT refus, 'empreinte de 32 octets exigée';
    -- La suspension survit à la suppression du compte (elle tient au numéro, pas au compte)
    DELETE FROM compte WHERE id = 'c0000000-0000-0000-0000-000000000004';
    ASSERT (SELECT count(*) FROM suspension_reservation WHERE telephone_hmac = decode(repeat('04', 32), 'hex')) = 1, 'la suspension survit à la suppression du compte';
    ASSERT (SELECT count(*) FROM message_patient WHERE compte_id = 'c0000000-0000-0000-0000-000000000004') = 0, 'les messages partent avec le compte';
END $$;

DO $$ BEGIN
    ASSERT has_table_privilege('qarib_patient_app', 'suspension_reservation', 'SELECT') AND has_table_privilege('qarib_patient_app', 'suspension_reservation', 'INSERT')
           AND has_table_privilege('qarib_patient_app', 'suspension_reservation', 'DELETE') AND NOT has_table_privilege('public', 'suspension_reservation', 'SELECT'), 'droits du rôle applicatif';
    ASSERT NOT has_schema_privilege('qarib_patient_app', 'public', 'CREATE'), 'le rôle applicatif ne définit rien';
END $$;

-- Motif de vue « non_retiree » accepté (un autre motif reste refusé)
DO $$
DECLARE refus boolean := false;
BEGIN
    INSERT INTO compte (id, pseudonyme, telephone_chiffre, telephone_hmac, prenom, etat)
    VALUES ('c0000000-0000-0000-0000-000000000006', repeat('6a', 16), decode(repeat('ab', 40), 'hex'), decode(repeat('06', 32), 'hex'), 'Essai', 'actif');
    INSERT INTO ordonnance (id, compte_id, statut, version_ordonnance, version_avertissement, cree_le, efface_avant)
    VALUES ('d0000000-0000-0000-0000-000000000004', 'c0000000-0000-0000-0000-000000000006', 'complete', '1', '1', now(), now() + interval '7 days');
    INSERT INTO dossier_vue (ordonnance_id, etat, motif, version) VALUES ('d0000000-0000-0000-0000-000000000004', 'annule', 'non_retiree', 1);
    BEGIN UPDATE dossier_vue SET motif = 'au_hasard' WHERE ordonnance_id = 'd0000000-0000-0000-0000-000000000004'; EXCEPTION WHEN check_violation THEN refus := true; END;
    ASSERT refus, 'motif de vue inconnu refusé';
END $$;

-- Idempotence, retour arrière puis aller de nouveau
\ir ../004_reservations_non_retirees.sql
\ir ../004_reservations_non_retirees.sql
INSERT INTO compte (id, pseudonyme, telephone_chiffre, telephone_hmac, prenom, etat)
VALUES ('c0000000-0000-0000-0000-000000000005', repeat('5a', 16), decode(repeat('ab', 40), 'hex'), decode(repeat('05', 32), 'hex'), 'Essai', 'actif');
INSERT INTO message_patient (compte_id, type) VALUES ('c0000000-0000-0000-0000-000000000005', 'non_retiree'), ('c0000000-0000-0000-0000-000000000005', 'refus');
\ir ../retour/004_reservations_non_retirees_retour.sql
\ir ../retour/004_reservations_non_retirees_retour.sql
DO $$
DECLARE refus boolean := false;
BEGIN
    ASSERT to_regclass('public.suspension_reservation') IS NULL, 'retour : table retirée';
    ASSERT (SELECT count(*) FROM message_patient WHERE compte_id = 'c0000000-0000-0000-0000-000000000005') = 1, 'retour : messages des nouveaux types effacés, les autres gardés';
    BEGIN INSERT INTO message_patient (compte_id, type) VALUES ('c0000000-0000-0000-0000-000000000005', 'non_retiree'); EXCEPTION WHEN check_violation THEN refus := true; END;
    ASSERT refus, 'retour : nouveaux types refusés de nouveau';
    ASSERT (SELECT motif FROM dossier_vue WHERE ordonnance_id = 'd0000000-0000-0000-0000-000000000004') IS NULL, 'retour : motif de vue retiré';
    refus := false;
    BEGIN UPDATE dossier_vue SET motif = 'non_retiree'; EXCEPTION WHEN check_violation THEN refus := true; END;
    ASSERT refus, 'retour : motif « non_retiree » refusé de nouveau';
END $$;
\ir ../004_reservations_non_retirees.sql
DO $$ BEGIN
    ASSERT to_regclass('public.suspension_reservation') IS NOT NULL, 'aller de nouveau : table présente';
    INSERT INTO message_patient (compte_id, type) VALUES ('c0000000-0000-0000-0000-000000000005', 'reservations_suspendues');
END $$;

\echo 'Tests qarib 004 : tous réussis (transaction annulée)'
ROLLBACK;
