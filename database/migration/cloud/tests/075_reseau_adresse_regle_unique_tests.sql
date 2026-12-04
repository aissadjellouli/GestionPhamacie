-- =====================================================================
-- Tests du script 075 (adresse de l'officine au central : une seule règle, jamais tronquée), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/075_reseau_adresse_regle_unique_tests.sql
-- Droits ; les deux déclencheurs appliquent la même règle ; espaces mis en forme ; plus de 300 caractères gardés ; au-delà de 1 000
-- caractères : envoi accepté, adresse gardée entière et événement noté au journal (longueur seule) ; vide = NULL ; rejeu du script.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

\ir ../075_reseau_adresse_regle_unique.sql
\ir ../075_reseau_adresse_regle_unique.sql

DO $$ BEGIN
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_adresse_appliquer(uuid, text)', 'EXECUTE'), 'application : interne';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_reseau_adresse_declencheurs()', 'EXECUTE'), 'écriture des déclencheurs : interne';
    ASSERT NOT has_function_privilege('public', 'cloud_reseau_adresse_normalisee(text)', 'EXECUTE'), 'règle : fermée à PUBLIC';
    ASSERT pg_get_functiondef('cloud_reseau_pharmacie_adresse_change()'::regprocedure) LIKE '%cloud_reseau_adresse_appliquer%', 'déclencheur du 062 : règle unique';
    ASSERT pg_get_functiondef('cloud_garde_pharmacie_change()'::regprocedure) LIKE '%cloud_reseau_adresse_appliquer%', 'déclencheur du 063 : règle unique';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND prosrc LIKE '%adresse), ''''), 300)%'), 'plus aucune troncature à 300';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'pharmacie'::regclass AND pg_get_constraintdef(oid) LIKE '%adresse%'), 'aucune contrainte sur la copie centrale de pharmacie';
    ASSERT cloud_reseau_adresse_normalisee(E'  12   rue\n des\tEssais  ') = '12 rue des Essais', 'espaces mis en forme';
    ASSERT cloud_reseau_adresse_normalisee(E' \n ') IS NULL AND cloud_reseau_adresse_normalisee(NULL) IS NULL, 'vide : NULL';
END $$;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000751', 'Essai 0751 A');
INSERT INTO reseau_officine (officine_id, nom, wilaya_code) VALUES ('aaaaaaaa-0000-0000-0000-000000000751', 'Pharmacie Aube 0751', '16')
ON CONFLICT (officine_id) DO NOTHING;

DO $$
DECLARE a uuid := 'aaaaaaaa-0000-0000-0000-000000000751'; v_400 text := repeat('Rue des Essais ', 30); v_1200 text := repeat('Résidence des Essais ', 60);
        n_journal int;
BEGIN
    PERFORM set_config('app.officine_id', a::text, true);
    -- Envoi d'une adresse mal mise en forme : mise en forme, jamais refusée
    INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, adresse)
    VALUES (a, 1, 1, 1, 'Pharmacie Aube 0751', E'  12   rue des Essais,\r\n  Bab El Oued  ');
    ASSERT (SELECT adresse FROM reseau_officine WHERE officine_id = a) = '12 rue des Essais, Bab El Oued', 'adresse mise en forme';
    ASSERT (SELECT adresse FROM pharmacie WHERE officine_id = a) = E'  12   rue des Essais,\r\n  Bab El Oued  ', 'copie centrale de pharmacie gardée telle que reçue';
    -- Plus de 300 caractères : gardée entière (le 062 la tronquait)
    UPDATE pharmacie SET adresse = v_400 WHERE officine_id = a AND id = 1;
    ASSERT (SELECT adresse FROM reseau_officine WHERE officine_id = a) = btrim(v_400) AND char_length(btrim(v_400)) > 300, 'plus de 300 caractères : jamais tronquée';
    -- Plus de 1 000 caractères : envoi accepté, gardée entière, noté au journal (longueur seule)
    SELECT count(*) INTO n_journal FROM journal_securite WHERE officine_id = a AND evenement = 'reseau_adresse_longue';
    UPDATE pharmacie SET adresse = v_1200 WHERE officine_id = a AND id = 1;
    ASSERT (SELECT adresse FROM reseau_officine WHERE officine_id = a) = btrim(v_1200) AND char_length(btrim(v_1200)) > 1000, 'plus de 1 000 caractères : gardée entière';
    ASSERT (SELECT count(*) FROM journal_securite WHERE officine_id = a AND evenement = 'reseau_adresse_longue') = n_journal + 1, 'noté une fois au journal';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE officine_id = a AND evenement = 'reseau_adresse_longue' AND detail LIKE '%Résidence%'), 'jamais le texte de l''adresse au journal';
    -- Même adresse renvoyée : aucun nouvel événement
    UPDATE pharmacie SET nom = 'Pharmacie Aube 0751 bis' WHERE officine_id = a AND id = 1;
    ASSERT (SELECT count(*) FROM journal_securite WHERE officine_id = a AND evenement = 'reseau_adresse_longue') = n_journal + 1, 'adresse inchangée : rien de plus au journal';
    -- Vide : aucune adresse
    UPDATE pharmacie SET adresse = '   ' WHERE officine_id = a AND id = 1;
    ASSERT (SELECT adresse FROM reseau_officine WHERE officine_id = a) IS NULL, 'vide : NULL';
    PERFORM set_config('app.officine_id', '', true);
END $$;

\echo 'Tests 075 : tous réussis (transaction annulée)'
ROLLBACK;
