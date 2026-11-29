-- =====================================================================
-- Tests du script 190 (rapport de reprise des données) et de son retour arrière, en transaction ANNULÉE, depuis la racine du dépôt,
-- après 190 (ou 185) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/190_rapport_reprise_tests.sql
-- Rejouable ; journal chaîné inscrit ; un rapport par reprise ; ajout seul (ni modification, ni suppression, ni vidage) ; chaîne vérifiable ;
-- relevé de lecture (fichiers, catégories, lignes rejetées) ; le retour arrière retire le relevé et garde le journal des rapports.
-- =====================================================================
BEGIN;

\ir ../migration/190_rapport_reprise.sql
\ir ../migration/190_rapport_reprise.sql

-- Inscrit comme journal chaîné et classé « jamais » pour la synchronisation
SELECT EXISTS (SELECT 1 FROM chaine_integrite WHERE journal = 'rapport_reprise')
       AND EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'rapport_reprise' AND sens = 'jamais') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'rapport_reprise doit être un journal chaîné classé jamais'; END $$;
\endif

-- Une reprise, son relevé de lecture et son rapport
INSERT INTO import.session (logiciel_source, lance_par) VALUES ('Essai 1.0', 'super admin essai') RETURNING id AS session \gset
INSERT INTO import.session_fichier (session_id, cible, table_source, nom_fichier, octets, sha256)
VALUES (:session, 'produits', 'produits.csv', 'produits.csv', 1234, repeat('ab', 32));
INSERT INTO import.session_lecture (session_id, cible, lues, importees, rejetees) VALUES (:session, 'produits', 10, 8, 2);
INSERT INTO import.ligne_rejetee (session_id, cible, ligne, raison) VALUES (:session, 'produits', 3, 'Donnée obligatoire vide : Nom'), (:session, 'produits', 7, 'Identifiant déjà lu');

-- Empreinte mal formée refusée
DO $$
BEGIN
    BEGIN
        INSERT INTO import.session_fichier (session_id, cible, table_source, sha256) VALUES ((SELECT max(id) FROM import.session), 'stock', 'stock.csv', 'XYZ');
        RAISE EXCEPTION 'une empreinte SHA-256 mal formée doit être refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

INSERT INTO rapport_reprise (session_id, issue, logiciel, lance_par, debut, termine_le, termine_par, lues, importees, rejetees, fusionnees, avertissements, contenu, rejets_total, rejets_csv)
VALUES (:session, 'charge', 'Essai 1.0', 'super admin essai', now() - interval '1 hour', now(), 'super admin essai', 10, 8, 2, 0, 1, '{"fichiers":[]}', 2, 'categorie;ligne;raison');

SELECT (SELECT rang FROM rapport_reprise WHERE session_id = :session) = 1 AND (SELECT hash FROM rapport_reprise WHERE session_id = :session) IS NOT NULL AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le rapport doit être chaîné (rang 1, empreinte posée)'; END $$;
\endif

-- Un seul rapport par reprise
DO $$
BEGIN
    BEGIN
        INSERT INTO rapport_reprise (session_id, issue, logiciel, debut, termine_le, contenu) VALUES ((SELECT max(session_id) FROM rapport_reprise), 'annule', 'Essai 1.0', now(), now(), '{}');
        RAISE EXCEPTION 'un second rapport pour la même reprise doit être refusé';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
END $$;

-- Issue inconnue refusée
DO $$
BEGIN
    BEGIN
        INSERT INTO import.session (logiciel_source) VALUES ('Essai 2.0');
        INSERT INTO rapport_reprise (session_id, issue, logiciel, debut, termine_le, contenu) VALUES ((SELECT max(id) FROM import.session), 'autre', 'Essai 2.0', now(), now(), '{}');
        RAISE EXCEPTION 'une issue inconnue doit être refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Ajout seul : ni modification, ni suppression, ni vidage
DO $$
BEGIN
    BEGIN
        UPDATE rapport_reprise SET lues = 0;
        RAISE EXCEPTION 'un rapport ne doit pas pouvoir être modifié';
    EXCEPTION WHEN raise_exception THEN
        IF SQLERRM NOT LIKE '%chaîné%' THEN RAISE; END IF;
    END;
    BEGIN
        DELETE FROM rapport_reprise;
        RAISE EXCEPTION 'un rapport ne doit pas pouvoir être supprimé';
    EXCEPTION WHEN raise_exception THEN
        IF SQLERRM NOT LIKE '%chaîné%' THEN RAISE; END IF;
    END;
    BEGIN
        TRUNCATE rapport_reprise;
        RAISE EXCEPTION 'le journal des rapports ne doit pas pouvoir être vidé';
    EXCEPTION WHEN raise_exception THEN
        IF SQLERRM NOT LIKE '%chaîné%' THEN RAISE; END IF;
    END;
END $$;

-- La chaîne se vérifie sans rupture
SELECT NOT EXISTS (SELECT 1 FROM integrite_verifier('rapport_reprise') WHERE rang_rupture IS NOT NULL)
       AND EXISTS (SELECT 1 FROM integrite_verifier('rapport_reprise') WHERE lignes = 1) AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'la chaîne des rapports de reprise doit se vérifier sans rupture'; END $$;
\endif

-- Retour arrière : le relevé de lecture est retiré, le journal et ses rapports restent (aucune perte) ; rejouable
\ir ../migration/retour/190_rapport_reprise_retour.sql
\ir ../migration/retour/190_rapport_reprise_retour.sql
SELECT to_regclass('import.session_fichier') IS NULL AND to_regclass('import.session_lecture') IS NULL AND to_regclass('import.ligne_rejetee') IS NULL
       AND EXISTS (SELECT 1 FROM rapport_reprise WHERE session_id = :session)
       AND EXISTS (SELECT 1 FROM chaine_integrite WHERE journal = 'rapport_reprise') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour arrière retire le relevé de lecture et garde le journal des rapports'; END $$;
\endif

-- Aller après retour : le relevé est recréé, le rapport est intact
\ir ../migration/190_rapport_reprise.sql
SELECT to_regclass('import.session_fichier') IS NOT NULL AND to_regclass('import.session_lecture') IS NOT NULL AND to_regclass('import.ligne_rejetee') IS NOT NULL
       AND (SELECT count(*) FROM rapport_reprise) = 1 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour'; END $$;
\endif

\echo 'Tests 190 : OK (transaction annulée)'
ROLLBACK;
