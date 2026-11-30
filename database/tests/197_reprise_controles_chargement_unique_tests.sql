-- =====================================================================
-- Tests du script 197 (contrôles avant chargement et chargement unique de la reprise) et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, sur une base JETABLE (jamais sur une base de travail) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/197_reprise_controles_chargement_unique_tests.sql
-- =====================================================================
BEGIN;

-- Aller, retour, aller
\ir ../migration/197_reprise_controles_chargement_unique.sql
\ir ../migration/retour/197_reprise_controles_chargement_unique_retour.sql
DO $$ BEGIN
    ASSERT pg_get_functiondef('import.charger(bigint, bigint)'::regprocedure) NOT LIKE '%FOR UPDATE%', 'retour : chargement sans verrou de session';
    ASSERT pg_get_functiondef('import.controler(bigint)'::regprocedure) NOT LIKE '%Revue n° 71%', 'retour : contrôles d''avant';
END $$;
\ir ../migration/197_reprise_controles_chargement_unique.sql
\ir ../migration/197_reprise_controles_chargement_unique.sql

-- Produit du catalogue (code-barres et n° d'enregistrement pris)
INSERT INTO produit (nom_commercial, code_barre, num_enregistrement) VALUES ('ESSAI 197 CATALOGUE', '9990001970001', 'ESSAI-197/01');

INSERT INTO import.session (logiciel_source) VALUES ('Essai 197') RETURNING id AS session \gset
INSERT INTO import.produit_src (session_id, ref_source, code_barre, num_enregistrement, nom, prix_vente, prix_achat) VALUES
    (:session, 'P1', '9990001970002', NULL, 'ESSAI 197 UN', '120', '80'),          -- même code-barres que P2 (export)
    (:session, 'P2', '9990001970002', NULL, 'ESSAI 197 DEUX', '120', '80'),
    (:session, 'P3', '9990001970001', NULL, 'ESSAI 197 TROIS', '120', '80'),       -- code-barres du catalogue
    (:session, 'P4', NULL, 'ESSAI-197/01', 'ESSAI 197 QUATRE', '120', '80'),       -- n° d'enregistrement du catalogue
    (:session, 'P5', NULL, 'ESSAI-197/05', 'ESSAI 197 CINQ', '12x', '80'),         -- prix de vente illisible
    (:session, 'P6', NULL, NULL, 'ESSAI 197 SIX', '-3', '80'),                     -- prix de vente négatif
    (:session, 'P7', NULL, NULL, 'ESSAI 197 SEPT', '', 'abc'),                     -- prix d'achat illisible (prix de vente vide : permis)
    (:session, 'P8', '9990001970008', 'ESSAI-197/08', 'ESSAI 197 HUIT', '15', '9'); -- rien à redire
INSERT INTO import.correspondance_produit (session_id, ref_source, methode, valide)
SELECT :session, ref_source, 'nouveau', true FROM import.produit_src WHERE session_id = :session;

SELECT import.controler(:session) AS bloquants \gset
SELECT set_config('essai.session', :'session', true) \g /dev/null
DO $$
DECLARE s bigint := current_setting('essai.session')::bigint;
        t text;
BEGIN
    SELECT string_agg(ref_source, ',' ORDER BY ref_source) INTO t FROM (SELECT DISTINCT ref_source FROM import.anomalie WHERE session_id = s AND gravite = 'bloquant') x;
    ASSERT t = 'P1,P2,P3,P4,P5,P6,P7', 'produits bloqués (revue n° 71) : ' || coalesce(t, 'aucun');
    ASSERT EXISTS (SELECT 1 FROM import.anomalie WHERE session_id = s AND ref_source = 'P1' AND message LIKE '%code-barres « 9990001970002 » déjà pris (autre ligne de l''export)%'), 'P1 : doublon dans l''export';
    ASSERT EXISTS (SELECT 1 FROM import.anomalie WHERE session_id = s AND ref_source = 'P3' AND message LIKE '%déjà pris (catalogue)%'), 'P3 : code-barres du catalogue';
    ASSERT EXISTS (SELECT 1 FROM import.anomalie WHERE session_id = s AND ref_source = 'P4' AND message LIKE '%n° d''enregistrement « ESSAI-197/01 » déjà pris (catalogue)%'), 'P4 : n° du catalogue';
    ASSERT EXISTS (SELECT 1 FROM import.anomalie WHERE session_id = s AND ref_source = 'P5' AND message LIKE '%prix de vente illisible ou négatif « 12x »%'), 'P5 : prix illisible';
    ASSERT EXISTS (SELECT 1 FROM import.anomalie WHERE session_id = s AND ref_source = 'P6' AND message LIKE '%prix de vente illisible ou négatif « -3 »%'), 'P6 : prix négatif';
    ASSERT EXISTS (SELECT 1 FROM import.anomalie WHERE session_id = s AND ref_source = 'P7' AND message LIKE '%prix d''achat illisible ou négatif « abc »%'), 'P7 : prix d''achat illisible';
END $$;

-- Chargement refusé tant qu'il reste des anomalies bloquantes ; corrigées, il passe une fois, jamais deux (revue n° 73)
SAVEPOINT avant_chargement;
\set ON_ERROR_STOP off
SELECT import.charger(:session, NULL);
\set refuse :ERROR
\set ON_ERROR_STOP on
ROLLBACK TO SAVEPOINT avant_chargement;
\if :refuse
\else
    DO $$ BEGIN RAISE EXCEPTION 'chargement accepté malgré des anomalies bloquantes'; END $$;
\endif

DELETE FROM import.correspondance_produit WHERE session_id = :session AND ref_source <> 'P8';
DELETE FROM import.produit_src WHERE session_id = :session AND ref_source <> 'P8';
SELECT import.charger(:session, NULL) \g /dev/null
DO $$
DECLARE s bigint := current_setting('essai.session')::bigint;
BEGIN
    ASSERT (SELECT statut FROM import.session WHERE id = s) = 'charge', 'session chargée';
    ASSERT (SELECT count(*) FROM produit WHERE code_barre = '9990001970008') = 1, 'produit créé une fois';
    ASSERT (SELECT prix_public FROM produit WHERE code_barre = '9990001970008') = 15, 'prix de vente repris';
END $$;
SAVEPOINT second_chargement;
\set ON_ERROR_STOP off
SELECT import.charger(:session, NULL);
\set deuxieme :ERROR
\set ON_ERROR_STOP on
ROLLBACK TO SAVEPOINT second_chargement;
\if :deuxieme
\else
    DO $$ BEGIN RAISE EXCEPTION 'second chargement de la même session accepté'; END $$;
\endif
DO $$ BEGIN
    ASSERT pg_get_functiondef('import.charger(bigint, bigint)'::regprocedure) LIKE '%FOR UPDATE%', 'session lue sous verrou';
    ASSERT (SELECT count(*) FROM produit WHERE code_barre = '9990001970008') = 1, 'toujours un seul produit';
END $$;

ROLLBACK;
\echo '197 : tous réussis'
