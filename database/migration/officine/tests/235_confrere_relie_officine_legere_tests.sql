-- =====================================================================
-- Tests du script 235 (fiche confrère reliée à une officine légère) et de son retour arrière, en transaction ANNULÉE, depuis la racine du
-- dépôt, sur une base où les scripts 001 à 234 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/235_confrere_relie_officine_legere_tests.sql
-- Aller, retour, aller (deux fois chacun) ; colonnes et contrainte ; états hors liste refusés ; relation sans état refusée ; fiche « légère »
-- sans relation acceptée refusée ; une relation par fiche ; retour refusé quand une fiche a une relation.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../235_confrere_relie_officine_legere.sql
\ir ../retour/235_confrere_relie_officine_legere_retour.sql
\ir ../retour/235_confrere_relie_officine_legere_retour.sql
DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'confrere'
                       AND column_name IN ('officine_legere', 'relation_legere', 'relation_etat', 'relation_maj')), 'retour : colonnes retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_confrere_relation_legere'), 'retour : contrainte retirée';
END $$;
\ir ../235_confrere_relie_officine_legere.sql
\ir ../235_confrere_relie_officine_legere.sql

DO $$
DECLARE c1 bigint; c2 bigint; u uuid := gen_random_uuid();
BEGIN
    ASSERT (SELECT count(*) FROM information_schema.columns WHERE table_name = 'confrere'
            AND column_name IN ('officine_legere', 'relation_legere', 'relation_etat', 'relation_maj')) = 4, 'quatre colonnes';
    ASSERT (SELECT count(*) FROM pg_constraint WHERE conname = 'ck_confrere_relation_legere') = 1, 'contrainte posée une fois';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'confrere') = 'jamais', 'fiches des confrères jamais envoyées';

    INSERT INTO confrere (nom, cree_par) VALUES ('Pharmacie Essai 235 A', (SELECT min(id) FROM utilisateur)) RETURNING id INTO c1;
    INSERT INTO confrere (nom, cree_par) VALUES ('Pharmacie Essai 235 B', (SELECT min(id) FROM utilisateur)) RETURNING id INTO c2;
    ASSERT (SELECT NOT officine_legere AND relation_legere IS NULL FROM confrere WHERE id = c1), 'défaut : non reliée';

    -- Demande en attente, puis acceptée (fiche reliée à la légère)
    UPDATE confrere SET relation_legere = u, relation_etat = 'demandee', relation_maj = now() WHERE id = c1;
    UPDATE confrere SET relation_etat = 'acceptee', officine_reseau = gen_random_uuid(), officine_legere = true WHERE id = c1;
    ASSERT (SELECT officine_legere FROM confrere WHERE id = c1), 'fiche reliée à une légère';

    BEGIN
        UPDATE confrere SET relation_etat = 'bloquee' WHERE id = c1;
        RAISE EXCEPTION 'état hors liste accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE confrere SET relation_etat = NULL WHERE id = c1;
        RAISE EXCEPTION 'relation sans état acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE confrere SET officine_legere = true, officine_reseau = gen_random_uuid() WHERE id = c2;
        RAISE EXCEPTION 'fiche légère sans relation acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE confrere SET relation_legere = u, relation_etat = 'demandee' WHERE id = c2;
        RAISE EXCEPTION 'même relation sur deux fiches';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    BEGIN
        UPDATE confrere SET relation_etat = 'retiree' WHERE id = c1;
        RAISE EXCEPTION 'fiche légère avec une relation retirée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    UPDATE confrere SET relation_etat = 'retiree', officine_legere = false, officine_reseau = NULL WHERE id = c1;
    ASSERT (SELECT relation_etat = 'retiree' AND NOT officine_legere AND officine_reseau IS NULL FROM confrere WHERE id = c1), 'retrait : fiche déliée';
END $$;

-- Retour refusé tant qu'une fiche a une relation (erreur attendue ci-dessous)
\set ON_ERROR_STOP 0
SAVEPOINT avant_retour_refuse;
\ir ../retour/235_confrere_relie_officine_legere_retour.sql
ROLLBACK TO SAVEPOINT avant_retour_refuse;
\set ON_ERROR_STOP 1
DO $$ BEGIN
    ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'confrere' AND column_name = 'relation_legere'), 'retour refusé : rien de retiré';
END $$;

\echo 'Tests 235 : tous réussis'
ROLLBACK;
