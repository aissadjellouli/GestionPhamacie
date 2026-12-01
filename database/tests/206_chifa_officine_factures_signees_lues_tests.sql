-- =====================================================================
-- Tests du script 206 (factures signées de CHIFA-Officine lues dans une copie de STOCK.mdb) et de son retour arrière, en transaction
-- ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 001 à 206 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/tests/206_chifa_officine_factures_signees_lues_tests.sql
-- Données fabriquées (aucune donnée réelle) : n° 99999126 et 99998126.
-- =====================================================================
BEGIN;

-- Aller, retour, aller, rejeu : même structure, classement sync_table « jamais »
\ir ../migration/206_chifa_officine_factures_signees_lues.sql
\ir ../migration/retour/206_chifa_officine_factures_signees_lues_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('chifa_officine_facture') IS NULL AND to_regclass('chifa_officine_ligne') IS NULL
           AND to_regclass('chifa_officine_lecture') IS NULL, 'retour : tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table LIKE 'chifa_officine_%'), 'retour : sync_table nettoyée';
END $$;
\ir ../migration/206_chifa_officine_factures_signees_lues.sql
\ir ../migration/206_chifa_officine_factures_signees_lues.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table LIKE 'chifa_officine_%' AND sens = 'jamais') = 3, 'trois tables « jamais »';
    ASSERT (SELECT cle_colonnes FROM sync_table WHERE nom_table = 'chifa_officine_ligne') = '{num_facture,rang}', 'clé des lignes';
END $$;

-- Une lecture, deux factures, une ligne
INSERT INTO chifa_officine_lecture (lu_par, fichier, octets, copie_du, sha256, factures, lignes, nouvelles)
SELECT min(id), 'STOCK.mdb', 1024, now(), repeat('a', 64), 2, 1, 2 FROM utilisateur;
INSERT INTO chifa_officine_facture (num_facture, date_facture, caisse, total_organisme, empreinte, premiere_lecture_id, derniere_lecture_id)
SELECT n, current_date, 'CNAS', 105, repeat('b', 64), l.id, l.id
FROM (VALUES ('99999126'), ('99998126')) v(n), (SELECT max(id) AS id FROM chifa_officine_lecture) l;
INSERT INTO chifa_officine_ligne (num_facture, rang, code_cnas, prix, quantite, montant, part_organisme) VALUES ('99999126', 1, '07607', 100, 1, 100, 100);

-- Contraintes : n° à 8 chiffres, code CNAS en chiffres, exclusion complète
DO $$ BEGIN
    BEGIN
        INSERT INTO chifa_officine_facture (num_facture, date_facture, empreinte, premiere_lecture_id, derniere_lecture_id)
        SELECT 'ESSAI', current_date, repeat('c', 64), max(id), max(id) FROM chifa_officine_lecture;
        RAISE EXCEPTION 'n° invalide accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO chifa_officine_ligne (num_facture, rang, code_cnas, quantite) VALUES ('99999126', 2, 'X1', 1);
        RAISE EXCEPTION 'code CNAS invalide accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE chifa_officine_facture SET exclue_le = now() WHERE num_facture = '99999126';
        RAISE EXCEPTION 'exclusion sans auteur ni motif acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE chifa_officine_facture SET exclue_le = now(), exclue_par = (SELECT min(id) FROM utilisateur), exclusion_motif_code = 'autre',
               exclusion_texte = '   ' WHERE num_facture = '99999126';
        RAISE EXCEPTION 'texte vide accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Exclusion valide puis rétablissement
UPDATE chifa_officine_facture SET exclue_le = now(), exclue_par = (SELECT min(id) FROM utilisateur), exclusion_motif_code = 'autre',
       exclusion_texte = 'Essai' WHERE num_facture = '99998126';
UPDATE chifa_officine_facture SET exclue_le = NULL, exclue_par = NULL, exclusion_motif_code = NULL, exclusion_texte = NULL WHERE num_facture = '99998126';
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM chifa_officine_facture WHERE exclue_le IS NULL) = 2, 'rétablie';
END $$;

-- Le retour arrière retire aussi les données (relues depuis la copie)
\ir ../migration/retour/206_chifa_officine_factures_signees_lues_retour.sql
DO $$ BEGIN ASSERT to_regclass('chifa_officine_facture') IS NULL, 'retour avec données'; END $$;
\ir ../migration/206_chifa_officine_factures_signees_lues.sql

ROLLBACK;
\echo '206 : tous réussis'
