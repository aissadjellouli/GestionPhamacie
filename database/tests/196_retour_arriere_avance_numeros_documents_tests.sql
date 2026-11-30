-- =====================================================================
-- Tests du script 196 (n° des documents avancés au-delà de ceux du serveur central après un retour en arrière) et de son retour
-- arrière, en transaction ANNULÉE, depuis la racine du dépôt, sur une base JETABLE (jamais sur une base de travail) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/196_retour_arriere_avance_numeros_documents_tests.sql
-- Un setval de séquence n'est pas annulé par ROLLBACK : la base jetable en garde la trace (sans effet sur les tests).
-- =====================================================================
BEGIN;

-- Aller, retour, aller
\ir ../migration/196_retour_arriere_avance_numeros_documents.sql
\ir ../migration/retour/196_retour_arriere_avance_numeros_documents_retour.sql
\ir ../migration/retour/196_retour_arriere_avance_numeros_documents_retour.sql
DO $$ BEGIN ASSERT to_regprocedure('sync_avancer_numeros(jsonb)') IS NULL, 'retour : fonction retirée'; END $$;
\ir ../migration/196_retour_arriere_avance_numeros_documents.sql
\ir ../migration/196_retour_arriere_avance_numeros_documents.sql

-- Départ connu : facture 2091 à 10, avoir 2091 à 50 ; séquences des C- à 40, des RC- à 9 000
INSERT INTO facture_compteur (type, annee, dernier) VALUES ('facture', 2091, 10), ('avoir', 2091, 50);
SELECT setval('seq_numero_commande', 40, true), setval('seq_numero_recu', 9000, true) \gset
CREATE TEMP TABLE essai_journal AS SELECT count(*) AS n FROM journal_audit WHERE action = 'saut_compteur_restauration';

DO $$
DECLARE t text;
BEGIN
    -- Central : facture 2091 jusqu'à 135, avoir 2091 jusqu'à 7 (plus petit : rien), facture 2092 jusqu'à 4 (année absente : créée),
    -- C- jusqu'à 5 000, RC- jusqu'à 12 (plus petit : rien) ; entrées inconnues, noms de table et valeurs invalides ignorés
    SELECT string_agg(compteur || coalesce(':' || detail, '') || '=' || avant || '>' || apres, ' ' ORDER BY compteur, detail) INTO t
    FROM sync_avancer_numeros('{"#facture-2091": 135, "#avoir-2091": 7, "#facture-2092": 4, "#commande": 5000, "#recu": 12,
                                "#inconnu": 5, "produit": 99, "#retour": "x", "#bon_sortie": -1, "#ticket": 77, "#facture-20xx": 3}'::jsonb);
    ASSERT t = 'avoir:2091=50>50 commande=40>5000 facture:2091=10>135 facture:2092=0>4 recu=9000>9000', 'lignes rendues : ' || coalesce(t, 'null');
    ASSERT (SELECT dernier FROM facture_compteur WHERE type = 'facture' AND annee = 2091) = 135, 'facture : prochain n° = maximum du central + 1';
    ASSERT (SELECT dernier FROM facture_compteur WHERE type = 'avoir' AND annee = 2091) = 50, 'avoir : jamais en arrière';
    ASSERT (SELECT dernier FROM facture_compteur WHERE type = 'facture' AND annee = 2092) = 4, 'année absente : compteur créé au maximum';
    ASSERT (SELECT last_value FROM seq_numero_commande) = 5000, 'C- : séquence au maximum du central';
    ASSERT prochain_numero_commande() = 'C-005001', 'le prochain bon de commande suit le maximum du central';
    ASSERT (SELECT last_value FROM seq_numero_recu) = 9000, 'RC- : jamais en arrière';
    ASSERT (SELECT count(*) FROM journal_audit WHERE action = 'saut_compteur_restauration') - (SELECT n FROM essai_journal) = 3,
        'trois avances journalisées (facture 2091, facture 2092, C-)';
    ASSERT (SELECT details ->> 'nouvelle_valeur' FROM journal_audit WHERE action = 'saut_compteur_restauration' AND details ->> 'compteur' = 'commande'
            ORDER BY id DESC LIMIT 1) = '5000', 'ancienne et nouvelle valeur au journal';

    -- Second appel : rien ne bouge, rien n'est journalisé
    PERFORM sync_avancer_numeros('{"#facture-2091": 135, "#commande": 5000}'::jsonb);
    ASSERT (SELECT count(*) FROM journal_audit WHERE action = 'saut_compteur_restauration') - (SELECT n FROM essai_journal) = 3, 'second appel : aucun saut';
    ASSERT (SELECT last_value FROM seq_numero_commande) = 5001, 'second appel : séquence inchangée (C-005001 déjà pris ci-dessus, jamais en arrière)';
END $$;

-- Format refusé
DO $$
BEGIN
    PERFORM sync_avancer_numeros('[1, 2]'::jsonb);
    RAISE EXCEPTION 'un tableau aurait dû être refusé';
EXCEPTION WHEN raise_exception THEN
    IF SQLERRM NOT LIKE '%maximums attendus%' THEN RAISE; END IF;
END $$;

ROLLBACK;
\echo '196 : tous réussis'
