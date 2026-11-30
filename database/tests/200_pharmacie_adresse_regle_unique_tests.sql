-- =====================================================================
-- Tests du script 200 (adresse de la pharmacie : règle unique en base) et de son retour arrière, en transaction ANNULÉE, depuis la
-- racine du dépôt, sur une base JETABLE (jamais sur une base de travail) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/200_pharmacie_adresse_regle_unique_tests.sql
-- =====================================================================
BEGIN;

-- Départ sans la contrainte, adresse à mettre en forme
\ir ../migration/retour/200_pharmacie_adresse_regle_unique_retour.sql
UPDATE pharmacie SET adresse = E'  12   rue  des Essais \n  Alger  ' WHERE id = (SELECT min(id) FROM pharmacie);
\ir ../migration/200_pharmacie_adresse_regle_unique.sql
\ir ../migration/200_pharmacie_adresse_regle_unique.sql

DO $$ BEGIN
    ASSERT (SELECT adresse FROM pharmacie WHERE id = (SELECT min(id) FROM pharmacie)) = '12 rue des Essais Alger', 'adresse existante mise en forme';
    ASSERT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_pharmacie_adresse'), 'contrainte posée';
END $$;

-- Refus en base : espaces en trop, vide, plus de 1 000 caractères ; permis : NULL, 1 000 caractères
DO $$
DECLARE v text; refus int := 0;
BEGIN
    FOREACH v IN ARRAY ARRAY[' rue', 'rue ', 'rue  des Essais', '', E'rue\ndes Essais', repeat('a', 1001)] LOOP
        BEGIN
            UPDATE pharmacie SET adresse = v WHERE id = (SELECT min(id) FROM pharmacie);
        EXCEPTION WHEN check_violation THEN
            refus := refus + 1;
        END;
    END LOOP;
    ASSERT refus = 6, format('6 adresses refusées attendues, %s', refus);
    UPDATE pharmacie SET adresse = NULL WHERE id = (SELECT min(id) FROM pharmacie);
    UPDATE pharmacie SET adresse = repeat('a', 1000) WHERE id = (SELECT min(id) FROM pharmacie);
END $$;

-- Adresse de plus de 1 000 caractères avant le script : arrêt, jamais de troncature
\ir ../migration/retour/200_pharmacie_adresse_regle_unique_retour.sql
\ir ../migration/retour/200_pharmacie_adresse_regle_unique_retour.sql
UPDATE pharmacie SET adresse = repeat('b', 1001) WHERE id = (SELECT min(id) FROM pharmacie);
SAVEPOINT trop_longue;
\set ON_ERROR_STOP off
\ir ../migration/200_pharmacie_adresse_regle_unique.sql
\set arret :ERROR
\set ON_ERROR_STOP on
ROLLBACK TO SAVEPOINT trop_longue;
\if :arret
\else
    DO $$ BEGIN RAISE EXCEPTION 'une adresse de plus de 1 000 caractères aurait dû arrêter le script'; END $$;
\endif
DO $$ BEGIN
    ASSERT (SELECT char_length(adresse) FROM pharmacie WHERE id = (SELECT min(id) FROM pharmacie)) = 1001, 'jamais tronquée';
END $$;

ROLLBACK;
\echo '200 : tous réussis'
