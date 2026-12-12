-- =====================================================================
-- Tests du script 237 (reprise des échanges de la version légère) et de son retour arrière, en transaction ANNULÉE, depuis la racine du
-- dépôt, sur une base où les scripts 001 à 236 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/237_reprise_officine_legere_tests.sql
-- Aller, retour, aller (deux fois chacun) ; tables jamais synchronisées ; état de la reprise (une ligne, liste fermée, faite exige date
-- et employé) ; historique en lecture (natures, sens, états, modes hors liste refusés ; modification et suppression refusées) ; règlement
-- « reprise » sans caisse ni annulation ; solde d'ouverture compté dans echange_solde ; retour refusé après une reprise.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../237_reprise_officine_legere.sql
\ir ../retour/237_reprise_officine_legere_retour.sql
\ir ../retour/237_reprise_officine_legere_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.legere_historique') IS NULL AND to_regclass('public.legere_reprise') IS NULL, 'retour : tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table IN ('legere_reprise', 'legere_historique')), 'retour : synchronisation retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'echange_reglement_mode_check' AND pg_get_constraintdef(oid) LIKE '%reprise%')
       AND EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'echange_reglement_mode_check'), 'retour : modes d''avant le 237';
END $$;
\ir ../237_reprise_officine_legere.sql
\ir ../237_reprise_officine_legere.sql

DO $$
DECLARE c1 bigint; u bigint := (SELECT min(id) FROM utilisateur); r1 bigint; g uuid := gen_random_uuid();
BEGIN
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'legere_reprise') = 'jamais'
       AND (SELECT sens FROM sync_table WHERE nom_table = 'legere_historique') = 'jamais', 'jamais envoyées par la synchronisation';
    ASSERT (SELECT count(*) FROM pg_constraint WHERE conrelid = 'echange_reglement'::regclass AND conname IN ('echange_reglement_mode_check', 'ck_echange_reglement_reprise')) = 2,
        'contraintes posées une fois';

    -- État : une ligne, liste fermée, « faite » exige date et employé
    INSERT INTO legere_reprise (etat) VALUES ('aucune');
    BEGIN INSERT INTO legere_reprise (id, etat) VALUES (2, 'aucune'); RAISE EXCEPTION 'deuxième ligne acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN UPDATE legere_reprise SET etat = 'faite'; RAISE EXCEPTION 'faite sans date'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN UPDATE legere_reprise SET etat = 'autre'; RAISE EXCEPTION 'état hors liste'; EXCEPTION WHEN check_violation THEN NULL; END;
    UPDATE legere_reprise SET etat = 'faite', faite_le = now(), faite_par = u, confreres = 1, lignes = 2, notee_le = now();

    -- Solde d'ouverture : règlement « reprise », sans caisse ; compté dans le solde
    INSERT INTO confrere (nom, cree_par, officine_reseau, equipe_tracodex) VALUES ('Pharmacie Essai 237', u, gen_random_uuid(), true) RETURNING id INTO c1;
    INSERT INTO echange_reglement (confrere_id, sens, mode, montant, commentaire, utilisateur_id)
    VALUES (c1, 'verse', 'reprise', 200, 'Solde repris de la version légère', u) RETURNING id INTO r1;
    ASSERT echange_solde(c1, now() + interval '1 second') = 200, 'solde d''ouverture compté : ' || echange_solde(c1, now() + interval '1 second');
    BEGIN
        INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id, source) VALUES (c1, 'verse', 'reprise', 10, u, 'tiroir');
        RAISE EXCEPTION 'reprise depuis une caisse acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id, annule_id, motif_annulation) VALUES (c1, 'recu', 'reprise', 200, u, r1, 'annulation');
        RAISE EXCEPTION 'annulation d''une reprise acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;

    -- Historique en lecture
    INSERT INTO legere_historique (central_id, confrere_id, nature, sens, le, numero, montant, etat, detail)
    VALUES (g, c1, 'echange', 'donne', now() - interval '3 days', 'DEM-2026-00001', 500, 'confirme', 'SPASFON CPR B/30 (2)');
    INSERT INTO legere_historique (central_id, confrere_id, nature, sens, le, montant, etat, mode)
    VALUES (gen_random_uuid(), c1, 'reglement', 'recu', now() - interval '2 days', 100, 'annonce', 'especes');
    BEGIN
        INSERT INTO legere_historique (central_id, confrere_id, nature, sens, le, montant, etat) VALUES (g, c1, 'echange', 'donne', now(), 1, 'confirme');
        RAISE EXCEPTION 'même ligne reprise deux fois';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO legere_historique (central_id, confrere_id, nature, sens, le, montant, etat) VALUES (gen_random_uuid(), c1, 'reglement', 'donne', now(), 1, 'confirme');
        RAISE EXCEPTION 'sens d''échange pour un règlement accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO legere_historique (central_id, confrere_id, nature, sens, le, montant, etat, mode) VALUES (gen_random_uuid(), c1, 'reglement', 'recu', now(), 1, 'confirme', 'reprise');
        RAISE EXCEPTION 'mode reprise dans l''historique accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO legere_historique (central_id, confrere_id, nature, sens, le, montant, etat) VALUES (gen_random_uuid(), c1, 'echange', 'donne', now(), 1, 'valide');
        RAISE EXCEPTION 'état hors liste accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN UPDATE legere_historique SET montant = 1; RAISE EXCEPTION 'historique modifié'; EXCEPTION WHEN raise_exception THEN
        IF SQLERRM NOT LIKE 'Historique de la version légère%' THEN RAISE; END IF; END;
    BEGIN DELETE FROM legere_historique; RAISE EXCEPTION 'historique supprimé'; EXCEPTION WHEN raise_exception THEN
        IF SQLERRM NOT LIKE 'Historique de la version légère%' THEN RAISE; END IF; END;
    ASSERT (SELECT count(*) FROM legere_historique) = 2, 'historique intact';
END $$;

-- Retour refusé après une reprise
SAVEPOINT avant_retour;
\set ON_ERROR_STOP 0
\ir ../retour/237_reprise_officine_legere_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour;
DO $$
BEGIN
    ASSERT to_regclass('public.legere_historique') IS NOT NULL AND (SELECT count(*) FROM legere_historique) = 2, 'retour refusé : historique gardé';
END $$;

\echo 'Tests 237 : tous réussis'
ROLLBACK;
