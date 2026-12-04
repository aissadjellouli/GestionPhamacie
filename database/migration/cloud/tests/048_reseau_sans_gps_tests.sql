-- =====================================================================
-- Tests du script 048 (coordonnées GPS retirées du serveur central), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/048_reseau_sans_gps_tests.sql
-- Plus aucune colonne latitude ni longitude (résumé et miroir), colonnes reçues du miroir sans elles ; le déclencheur du miroir
-- pharmacie tient toujours le résumé (nom, commune).
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name IN ('reseau_officine', 'pharmacie')
                       AND column_name IN ('latitude', 'longitude')), 'aucune coordonnée au central';
    ASSERT NOT (SELECT colonnes FROM cloud_table_miroir WHERE nom_table = 'pharmacie') && ARRAY['latitude', 'longitude'], 'colonnes reçues sans coordonnées';
END $$;

INSERT INTO officine (id, libelle) VALUES ('11111111-0000-0000-0000-000000000481', 'Essai 0481');
DO $$ BEGIN
    PERFORM set_config('app.officine_id', '11111111-0000-0000-0000-000000000481', true);
    INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, wilaya_code, commune) VALUES ('11111111-0000-0000-0000-000000000481', 1, 1, 1, 'Pharmacie 481', '16', 'Kouba');
    UPDATE pharmacie SET nom = 'Pharmacie 481 bis', sync_numero = 2 WHERE officine_id = '11111111-0000-0000-0000-000000000481';
    PERFORM set_config('app.officine_id', '', true);
    ASSERT (SELECT nom || '/' || commune FROM reseau_officine WHERE officine_id = '11111111-0000-0000-0000-000000000481') = 'Pharmacie 481 bis/Kouba',
        'résumé tenu par le déclencheur du miroir';
END $$;

\echo 'Tests 048 : tous réussis (transaction annulée)'
ROLLBACK;
