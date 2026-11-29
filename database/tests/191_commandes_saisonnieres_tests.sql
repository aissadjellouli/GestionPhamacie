-- =====================================================================
-- Tests du script 191 (commandes intelligentes selon les saisons) et de son retour arrière, en transaction ANNULÉE, depuis la racine du
-- dépôt, après 191 (ou 190) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/191_commandes_saisonnieres_tests.sql
-- Rejouable ; huit saisons proposées, seules Ramadan, été et hiver actives ; réglages de départ (bornes 0,50 et 3,00, avance 30 jours) ;
-- contraintes de dates (fixe ou mobile), de bornes et de coefficients par famille ; un coefficient par saison et famille ; correction
-- d'un événement mobile ; classement sync_table « jamais » ; le retour arrière retire les tables et le script, rejoué, les recrée.
-- =====================================================================
BEGIN;

\ir ../migration/191_commandes_saisonnieres.sql
\ir ../migration/191_commandes_saisonnieres.sql

-- Saisons proposées : huit, trois actives seulement (Ramadan, été, hiver)
SELECT (SELECT count(*) FROM saison) = 8
       AND (SELECT string_agg(code, ',' ORDER BY code) FROM saison WHERE actif) = 'ete,hiver,ramadan'
       AND (SELECT type_dates FROM saison WHERE code = 'ramadan') = 'mobile'
       AND (SELECT evenement FROM saison WHERE code = 'ramadan') = 'ramadan'
       AND (SELECT ARRAY[debut_mois, debut_jour, fin_mois, fin_jour]::int[] FROM saison WHERE code = 'ete') = ARRAY[6, 1, 8, 31]
       AND (SELECT ARRAY[debut_mois, fin_mois]::int[] FROM saison WHERE code = 'hiver') = ARRAY[12, 2] AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'huit saisons proposées, Ramadan, été et hiver actives seulement'; END $$;
\endif

-- Une modification du titulaire n'est pas écrasée par le rejeu du script
UPDATE saison SET actif = true, avance_jours = 45 WHERE code = 'printemps';
UPDATE saison SET actif = false WHERE code = 'hiver';
\ir ../migration/191_commandes_saisonnieres.sql
SELECT (SELECT actif AND avance_jours = 45 FROM saison WHERE code = 'printemps') AND NOT (SELECT actif FROM saison WHERE code = 'hiver') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le rejeu du script ne doit pas écraser les réglages du titulaire'; END $$;
\endif

-- Réglages de départ
SELECT (SELECT (coefficient_min, coefficient_max, avance_defaut_jours, annees_historique) FROM parametre_saison) = ROW(0.50, 3.00, 30, 3)
       AND (SELECT count(*) FROM parametre_saison) = 1 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'réglages de départ : bornes 0,50 et 3,00, avance 30 jours, 3 années, une seule ligne'; END $$;
\endif

-- Une seule ligne de réglage, bornes autour de 1
DO $$
BEGIN
    BEGIN
        INSERT INTO parametre_saison (id) VALUES (2);
        RAISE EXCEPTION 'une deuxième ligne de réglage doit être refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE parametre_saison SET coefficient_min = 1.50;
        RAISE EXCEPTION 'une borne basse au-dessus de 1 doit être refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE parametre_saison SET coefficient_max = 0.90;
        RAISE EXCEPTION 'une borne haute sous 1 doit être refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE parametre_saison SET avance_defaut_jours = 200;
        RAISE EXCEPTION 'une avance de plus de 120 jours doit être refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Dates : une saison fixe exige mois et jour de début et de fin ; une saison mobile exige un événement connu, un décalage et une durée
DO $$
BEGIN
    BEGIN
        INSERT INTO saison (code, libelle, type_dates) VALUES ('essai_fixe', 'Essai', 'fixe');
        RAISE EXCEPTION 'une saison fixe sans dates doit être refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison (code, libelle, type_dates, debut_mois, debut_jour, fin_mois, fin_jour) VALUES ('essai_fixe', 'Essai', 'fixe', 13, 1, 2, 1);
        RAISE EXCEPTION 'un mois 13 doit être refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison (code, libelle, type_dates, evenement, decalage_jours, duree_jours) VALUES ('essai_mobile', 'Essai', 'mobile', 'noel', 0, 10);
        RAISE EXCEPTION 'un événement inconnu doit être refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison (code, libelle, type_dates, evenement) VALUES ('essai_mobile', 'Essai', 'mobile', 'ramadan');
        RAISE EXCEPTION 'une saison mobile sans décalage ni durée doit être refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison (code, libelle, type_dates, evenement, decalage_jours, duree_jours, debut_mois, debut_jour, fin_mois, fin_jour)
        VALUES ('essai_mixte', 'Essai', 'mobile', 'ramadan', 0, 10, 1, 1, 2, 2);
        RAISE EXCEPTION 'une saison mobile avec des dates fixes doit être refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison (code, libelle, type_dates, debut_mois, debut_jour, fin_mois, fin_jour) VALUES ('Mauvais Code', 'Essai', 'fixe', 1, 1, 2, 2);
        RAISE EXCEPTION 'un code mal formé doit être refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE saison SET avance_jours = 500 WHERE code = 'ete';
        RAISE EXCEPTION 'une avance de plus de 120 jours doit être refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Correction de l'événement d'une saison mobile : une par saison et par année hégirienne ; la saison supprimée l'emporte avec elle
INSERT INTO saison_correction (saison_code, annee_hegirienne, jour_evenement) VALUES ('ramadan', 1448, DATE '2027-02-09');
DO $$
BEGIN
    BEGIN
        INSERT INTO saison_correction (saison_code, annee_hegirienne, jour_evenement) VALUES ('ramadan', 1448, DATE '2027-02-10');
        RAISE EXCEPTION 'une seule correction par saison et par année hégirienne';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison_correction (saison_code, annee_hegirienne, jour_evenement) VALUES ('inconnue', 1448, DATE '2027-02-09');
        RAISE EXCEPTION 'une correction exige une saison existante';
    EXCEPTION WHEN foreign_key_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison_correction (saison_code, annee_hegirienne, jour_evenement) VALUES ('ramadan', 1, DATE '2027-02-09');
        RAISE EXCEPTION 'une année hégirienne hors de 1300 à 1600 doit être refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Coefficients par famille : catégorie de produit ou classe suivie (l'une ou l'autre), unique par saison, borné
INSERT INTO classe_suivie (code, libelle) VALUES ('essai_saison', 'Classe d''essai') ON CONFLICT (code) DO NOTHING;
INSERT INTO saison_famille_coefficient (saison_code, categorie_code, coefficient) VALUES ('ramadan', 'dermo_cosmetique', 1.80);
INSERT INTO saison_famille_coefficient (saison_code, classe_code, coefficient) VALUES ('ramadan', 'essai_saison', 2.50);
DO $$
BEGIN
    BEGIN
        INSERT INTO saison_famille_coefficient (saison_code, categorie_code, coefficient) VALUES ('ramadan', 'dermo_cosmetique', 1.20);
        RAISE EXCEPTION 'un seul coefficient par saison et par catégorie';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison_famille_coefficient (saison_code, classe_code, coefficient) VALUES ('ramadan', 'essai_saison', 1.20);
        RAISE EXCEPTION 'un seul coefficient par saison et par classe';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison_famille_coefficient (saison_code, coefficient) VALUES ('ete', 1.20);
        RAISE EXCEPTION 'une famille (catégorie ou classe) est obligatoire';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison_famille_coefficient (saison_code, categorie_code, classe_code, coefficient) VALUES ('ete', 'hygiene', 'essai_saison', 1.20);
        RAISE EXCEPTION 'une catégorie et une classe ensemble doivent être refusées';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison_famille_coefficient (saison_code, categorie_code, coefficient) VALUES ('ete', 'hygiene', 0);
        RAISE EXCEPTION 'un coefficient nul doit être refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison_famille_coefficient (saison_code, categorie_code, coefficient) VALUES ('ete', 'hygiene', 25);
        RAISE EXCEPTION 'un coefficient de plus de 20 doit être refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO saison_famille_coefficient (saison_code, categorie_code, coefficient) VALUES ('ete', 'famille_inconnue', 1.5);
        RAISE EXCEPTION 'une catégorie inconnue doit être refusée';
    EXCEPTION WHEN foreign_key_violation THEN NULL;
    END;
END $$;

-- Supprimer une saison emporte sa correction et ses coefficients
DELETE FROM saison WHERE code = 'ramadan';
SELECT NOT EXISTS (SELECT 1 FROM saison_correction WHERE saison_code = 'ramadan')
       AND NOT EXISTS (SELECT 1 FROM saison_famille_coefficient WHERE saison_code = 'ramadan') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'supprimer une saison emporte ses corrections et ses coefficients'; END $$;
\endif
\ir ../migration/191_commandes_saisonnieres.sql
SELECT EXISTS (SELECT 1 FROM saison WHERE code = 'ramadan' AND actif) AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le rejeu du script recrée la saison supprimée'; END $$;
\endif

-- Classement de la synchronisation : jamais, pour les quatre tables
SELECT (SELECT count(*) FROM sync_table WHERE sens = 'jamais'
          AND nom_table IN ('parametre_saison', 'saison', 'saison_correction', 'saison_famille_coefficient')) = 4 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'les quatre tables de la saison doivent être classées jamais'; END $$;
\endif

-- La vue de l'état du stock ne change pas : aucune colonne ajoutée
SELECT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'v_etat_stock' AND column_name ILIKE '%saison%') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'v_etat_stock ne doit pas changer'; END $$;
\endif

-- Retour arrière : les quatre tables et leur classement disparaissent ; rejouable
\ir ../migration/retour/191_commandes_saisonnieres_retour.sql
\ir ../migration/retour/191_commandes_saisonnieres_retour.sql
SELECT to_regclass('saison') IS NULL AND to_regclass('saison_correction') IS NULL AND to_regclass('saison_famille_coefficient') IS NULL
       AND to_regclass('parametre_saison') IS NULL
       AND NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table IN ('saison', 'saison_correction', 'saison_famille_coefficient', 'parametre_saison')) AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour arrière retire les quatre tables et leur classement'; END $$;
\endif

-- Aller après retour : tables et saisons proposées recréées
\ir ../migration/191_commandes_saisonnieres.sql
SELECT (SELECT count(*) FROM saison) = 8 AND (SELECT count(*) FROM parametre_saison) = 1 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour'; END $$;
\endif

\echo 'Tests 191 : OK (transaction annulée)'
ROLLBACK;
