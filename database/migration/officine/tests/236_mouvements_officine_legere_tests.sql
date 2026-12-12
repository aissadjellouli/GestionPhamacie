-- =====================================================================
-- Tests du script 236 (règlements et échanges avec une officine légère, suivis au central) et de son retour arrière, en transaction
-- ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 001 à 235 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/236_mouvements_officine_legere_tests.sql
-- Aller, retour, aller (deux fois chacun) ; table et curseur ; jamais synchronisée ; natures, sens, états et décisions hors liste refusés ;
-- annonce sans id du central refusée (sauf refusée ou annulée) ; un règlement local relié une seule fois ; retour refusé quand un
-- mouvement est suivi.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../236_mouvements_officine_legere.sql
\ir ../retour/236_mouvements_officine_legere_retour.sql
\ir ../retour/236_mouvements_officine_legere_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.legere_mouvement') IS NULL, 'retour : table retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'confrere_releve' AND column_name = 'legere_depuis'), 'retour : curseur retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'legere_mouvement'), 'retour : synchronisation retirée';
END $$;
\ir ../236_mouvements_officine_legere.sql
\ir ../236_mouvements_officine_legere.sql

DO $$
DECLARE c1 bigint; u bigint := (SELECT min(id) FROM utilisateur); r1 bigint; m1 bigint;
BEGIN
    ASSERT to_regclass('public.legere_mouvement') IS NOT NULL, 'table';
    ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'confrere_releve' AND column_name = 'legere_depuis'), 'curseur';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'legere_mouvement') = 'jamais', 'jamais envoyée par la synchronisation';
    ASSERT (SELECT count(*) FROM pg_constraint WHERE conrelid = 'legere_mouvement'::regclass AND contype = 'c' AND conname LIKE 'ck_legere_mouvement_%') = 5,
        'contraintes posées une fois';

    INSERT INTO confrere (nom, cree_par) VALUES ('Pharmacie Essai 236', u) RETURNING id INTO c1;
    INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id) VALUES (c1, 'recu', 'cheque', 120, u) RETURNING id INTO r1;

    -- Annonce du poste reliée au règlement local
    INSERT INTO legere_mouvement (central_id, nature, confrere_id, reglement_id, declare_par, sens, mode, montant, etat, declare_le)
    VALUES (gen_random_uuid(), 'reglement', c1, r1, 'poste', 'recu', 'cheque', 120, 'annonce', now()) RETURNING id INTO m1;
    BEGIN
        INSERT INTO legere_mouvement (central_id, nature, confrere_id, reglement_id, declare_par, sens, montant, etat, declare_le)
        VALUES (gen_random_uuid(), 'reglement', c1, r1, 'poste', 'recu', 120, 'annonce', now());
        RAISE EXCEPTION 'règlement local relié deux fois';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    -- Refusée ou annulée : sans id du central ; les autres états l'exigent
    INSERT INTO legere_mouvement (nature, confrere_id, declare_par, sens, montant, etat, raison, declare_le)
    VALUES ('reglement', c1, 'poste', 'verse', 10, 'refuse', 'Mise en relation retirée', now());
    BEGIN
        INSERT INTO legere_mouvement (nature, confrere_id, declare_par, sens, montant, etat, declare_le) VALUES ('reglement', c1, 'poste', 'verse', 10, 'annonce', now());
        RAISE EXCEPTION 'annonce sans id du central acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO legere_mouvement (central_id, nature, confrere_id, declare_par, sens, montant, etat, declare_le)
        VALUES (gen_random_uuid(), 'reglement', c1, 'legere', 'donne', 10, 'annonce', now());
        RAISE EXCEPTION 'sens d''échange pour un règlement accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO legere_mouvement (central_id, nature, confrere_id, declare_par, sens, montant, etat, declare_le)
        VALUES (gen_random_uuid(), 'pret', c1, 'legere', 'recu', 10, 'annonce', now());
        RAISE EXCEPTION 'nature inconnue acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO legere_mouvement (central_id, nature, confrere_id, declare_par, sens, montant, etat, declare_le)
        VALUES (gen_random_uuid(), 'echange', c1, 'editeur', 'recu', 10, 'annonce', now());
        RAISE EXCEPTION 'déclarant inconnu accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO legere_mouvement (central_id, nature, confrere_id, declare_par, sens, montant, etat, declare_le)
        VALUES (gen_random_uuid(), 'echange', c1, 'legere', 'recu', 10, 'valide', now());
        RAISE EXCEPTION 'état inconnu accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    -- Décision : contester avec une raison de 3 à 300 caractères et son auteur
    UPDATE legere_mouvement SET decision = 'contester', decision_raison = 'Montant faux', decision_par = u WHERE id = m1;
    BEGIN
        UPDATE legere_mouvement SET decision = 'contester', decision_raison = 'x', decision_par = u WHERE id = m1;
        RAISE EXCEPTION 'raison trop courte acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE legere_mouvement SET decision = 'confirmer', decision_raison = NULL, decision_par = NULL WHERE id = m1;
        RAISE EXCEPTION 'décision inconnue acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Retour refusé quand un mouvement est suivi (l'erreur attendue est affichée)
SAVEPOINT avant_retour;
\set ON_ERROR_STOP 0
\ir ../retour/236_mouvements_officine_legere_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour;
DO $$ BEGIN ASSERT to_regclass('public.legere_mouvement') IS NOT NULL AND (SELECT count(*) FROM legere_mouvement) = 2, 'retour refusé : rien retiré'; END $$;

\echo 'Tests 236 : tous réussis'
ROLLBACK;
