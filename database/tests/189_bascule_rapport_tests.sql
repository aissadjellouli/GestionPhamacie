-- =====================================================================
-- Tests du script 189 (rapport de bascule) et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, après les scripts 164, 166 et 187, sur une base JETABLE (jamais sur une base de travail) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/189_bascule_rapport_tests.sql
-- Un setval de séquence n'est pas annulé par ROLLBACK : la base jetable en garde la trace (sans effet sur les tests).
-- =====================================================================
BEGIN;

\ir ../migration/189_bascule_rapport.sql
\ir ../migration/189_bascule_rapport.sql

DO $$
BEGIN
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table = 'bascule_rapport' AND sens = 'jamais') = 1, 'la table doit être classée « jamais »';
END $$;

-- Une promotion (timeline 2) avec ses sauts, puis une décision : cas 1, panne à 12:00:00, dernière donnée reçue 4 s avant
SELECT * FROM bascule_saut_promotion(1);
SELECT * FROM bascule_saut_promotion(2);
INSERT INTO bascule_decision (decidee_le, cas, timeline_avant, timeline_apres, lsn_final, derniere_donnee_recue, rapports, sondes, motif)
VALUES ('2026-11-29 12:02:00+00', 'promotion', 1, 2, NULL, '2026-11-29 11:59:56+00',
        '[{"poste":"P1","serveur1Joint":false,"recuLeUtc":"2026-11-29T12:01:50Z","perteDepuisUtc":"2026-11-29T12:00:10Z","authentifie":true},
          {"poste":"P2","serveur1Joint":false,"recuLeUtc":"2026-11-29T12:01:52Z","perteDepuisUtc":"2026-11-29T12:00:20Z","authentifie":false}]'::jsonb,
        '{"baseJointe":false,"apiJointe":false,"baseMuetteDepuisUtc":"2026-11-29T12:00:00Z","apiMuetteDepuisUtc":"2026-11-29T12:00:05Z"}'::jsonb,
        'Promotion : cas_1_injoignable_majorite');

DO $$
DECLARE v_id bigint; r bascule_rapport%ROWTYPE;
BEGIN
    v_id := bascule_rapport_creer((SELECT id FROM bascule_decision ORDER BY id DESC LIMIT 1), 4, 2, 1);
    ASSERT v_id IS NOT NULL, 'le rapport doit être créé';
    SELECT * INTO r FROM bascule_rapport WHERE id = v_id;
    ASSERT r.cas = 'promotion' AND r.promu_le = '2026-11-29 12:02:00+00', 'cas et heure de promotion';
    ASSERT r.panne_le = '2026-11-29 12:00:00+00', 'panne = constat le plus ancien (sonde de la base)';
    ASSERT r.ecart_secondes = 4, format('écart de 4 s entre la dernière donnée et la panne, obtenu %s', r.ecart_secondes);
    ASSERT (r.postes_connus, r.postes_signalants, r.signalements_authentifies) = (4, 2, 1), 'postes connus, signalants, authentifiés';
    ASSERT r.timeline_avant = 1 AND r.timeline_apres = 2, 'timelines';
    -- Numéros sautés : tickets, factures, avoirs, commandes + les quatre séquences, du 1er au dernier n° sauté
    ASSERT jsonb_array_length(r.sauts) >= 8, format('au moins 8 sauts attendus, obtenu %s', jsonb_array_length(r.sauts));
    ASSERT (SELECT (s ->> 'au')::bigint - (s ->> 'du')::bigint + 1 FROM jsonb_array_elements(r.sauts) s WHERE s ->> 'compteur' = 'recu') = 1000, 'reçus : 1 000 numéros sautés';
    ASSERT (SELECT (s ->> 'au')::bigint - (s ->> 'du')::bigint + 1 FROM jsonb_array_elements(r.sauts) s WHERE s ->> 'compteur' = 'ticket') = 100000, 'tickets : 100 000 numéros sautés';
    ASSERT jsonb_array_length(r.a_faire) >= 7 AND r.a_faire::text LIKE '%F4%' AND r.a_faire::text LIKE '%caisse du jour%', 'à faire : retour F4 et caisse du jour';
    ASSERT r.a_faire::text LIKE '%reprendre%', 'cas 1 : ce que le serveur 1 a pu écrire est à reprendre';
    -- Un seul rapport par décision
    ASSERT bascule_rapport_creer((SELECT id FROM bascule_decision ORDER BY id DESC LIMIT 1), 4, 2, 1) IS NULL, 'second appel : aucun nouveau rapport';
    ASSERT bascule_rapport_creer(-1, 1, 1, 1) IS NULL, 'décision inconnue : aucun rapport';
    ASSERT (SELECT count(*) FROM bascule_rapport) = 1, 'un seul rapport';
END $$;

-- Cas 2 : le serveur 1 répondait encore, la panne se lit sur les postes ; rapport sans écart connu si aucune dernière donnée
INSERT INTO bascule_decision (decidee_le, cas, timeline_avant, timeline_apres, derniere_donnee_recue, rapports, sondes, motif)
VALUES ('2026-11-29 13:02:00+00', 'retrait_promotion', 2, 3, NULL,
        '[{"poste":"P1","serveur1Joint":false,"recuLeUtc":"2026-11-29T13:01:50Z","perteDepuisUtc":"2026-11-29T13:00:10Z","authentifie":true}]'::jsonb,
        '{"baseJointe":true,"apiJointe":true,"baseMuetteDepuisUtc":null,"apiMuetteDepuisUtc":null}'::jsonb, 'RetraitPuisPromotion : cas_2');
DO $$
DECLARE r bascule_rapport%ROWTYPE;
BEGIN
    PERFORM bascule_rapport_creer((SELECT id FROM bascule_decision ORDER BY id DESC LIMIT 1), 1, 1, 1);
    SELECT * INTO r FROM bascule_rapport WHERE cas = 'retrait_promotion';
    ASSERT r.panne_le = '2026-11-29 13:00:10+00', 'cas 2 : panne lue sur les postes';
    ASSERT r.ecart_secondes IS NULL, 'écart inconnu sans dernière donnée reçue';
    ASSERT r.a_faire::text LIKE '%retrait%', 'cas 2 : écart retrait gardé jusqu''au retour F4';
END $$;

-- Ajout seul : ni modification, ni suppression, ni vidage
DO $$
BEGIN
    BEGIN UPDATE bascule_rapport SET cas = 'promotion'; RAISE EXCEPTION 'REFUS_ATTENDU : modification acceptée';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM LIKE 'REFUS_ATTENDU%' THEN RAISE; END IF; END;
    BEGIN DELETE FROM bascule_rapport; RAISE EXCEPTION 'REFUS_ATTENDU : suppression acceptée';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM LIKE 'REFUS_ATTENDU%' THEN RAISE; END IF; END;
    BEGIN TRUNCATE bascule_rapport; RAISE EXCEPTION 'REFUS_ATTENDU : vidage accepté';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM LIKE 'REFUS_ATTENDU%' THEN RAISE; END IF; END;
END $$;

-- Retour refusé tant qu'un rapport existe
SAVEPOINT avant_retour;
\set ON_ERROR_STOP off
\ir ../migration/retour/189_bascule_rapport_retour.sql
\set retour_en_erreur :ERROR
\set ON_ERROR_STOP on
ROLLBACK TO SAVEPOINT avant_retour;
\if :retour_en_erreur
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour arrière aurait dû être refusé : un rapport existe'; END $$;
\endif

-- Sans rapport, le retour passe (deux fois) puis l'aller revient à l'identique
ALTER TABLE bascule_rapport DISABLE TRIGGER USER;
DELETE FROM bascule_rapport;
ALTER TABLE bascule_rapport ENABLE TRIGGER USER;
\ir ../migration/retour/189_bascule_rapport_retour.sql
\ir ../migration/retour/189_bascule_rapport_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('bascule_rapport') IS NULL, 'la table doit disparaître après le retour';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc WHERE proname = 'bascule_rapport_creer'), 'la fonction doit disparaître après le retour';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'bascule_rapport'), 'le classement doit disparaître après le retour';
END $$;
\ir ../migration/189_bascule_rapport.sql
DO $$ BEGIN ASSERT to_regclass('bascule_rapport') IS NOT NULL, 'aller de nouveau : la table revient'; END $$;

ROLLBACK;
