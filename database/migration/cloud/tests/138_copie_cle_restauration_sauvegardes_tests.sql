-- =====================================================================
-- Tests du script central 138 (copie chiffrée de la clé de restauration des sauvegardes) et de son retour, en transaction ANNULÉE, sur une
-- base où les scripts centraux jusqu'au 138 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/138_copie_cle_restauration_sauvegardes_tests.sql
-- Retour ×2 puis aller ×2 ; dépôt par le poste (rôle de l'API), même empreinte : rien de changé ; lecture limitée à l'officine du certificat ;
-- certificat d'une autre officine refusé ; ajout seul ; aucun droit direct ; journal de sécurité sans contenu.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

SET client_min_messages = warning;
\ir ../retour/138_copie_cle_restauration_sauvegardes_retour.sql
\ir ../retour/138_copie_cle_restauration_sauvegardes_retour.sql
DO $$ BEGIN ASSERT to_regclass('public.cle_restauration_officine') IS NULL, 'retour : table retirée'; END $$;
\ir ../138_copie_cle_restauration_sauvegardes.sql
\ir ../138_copie_cle_restauration_sauvegardes.sql
RESET client_min_messages;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000138', 'Essai 138 A'), ('bbbbbbbb-0000-0000-0000-000000000138', 'Essai 138 B');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES ('138a' || repeat('a', 60), 'aaaaaaaa-0000-0000-0000-000000000138', 'principal', '1381', now() + interval '1 year'),
       ('138b' || repeat('b', 60), 'bbbbbbbb-0000-0000-0000-000000000138', 'principal', '1382', now() + interval '1 year');

SET LOCAL ROLE pharma_cloud_api;
DO $$
DECLARE v_n integer;
BEGIN
    PERFORM set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000138', true);
    ASSERT cloud_poste_cle_restauration_deposer('138a' || repeat('a', 60), repeat('1', 64), decode(repeat('7b', 300), 'hex')) = 'deposee', 'dépôt';
    ASSERT cloud_poste_cle_restauration_deposer('138a' || repeat('a', 60), repeat('1', 64), decode(repeat('7c', 300), 'hex')) = 'deja_deposee', 'même empreinte';
    SELECT count(*) INTO v_n FROM cloud_poste_cle_restauration_lire('138a' || repeat('a', 60));
    ASSERT v_n = 1, 'une copie lue';
    ASSERT (SELECT get_byte(fichier, 0) FROM cloud_poste_cle_restauration_lire('138a' || repeat('a', 60))) = 123, 'première copie gardée, jamais remplacée';
    BEGIN
        PERFORM cloud_poste_cle_restauration_deposer('138a' || repeat('a', 60), 'pas-hexa', decode(repeat('7b', 300), 'hex'));
        ASSERT false, 'empreinte contrôlée';
    EXCEPTION WHEN invalid_parameter_value THEN NULL;
    END;
    -- Certificat d'une autre officine que celle posée par l'API : refusé
    BEGIN
        PERFORM cloud_poste_cle_restauration_lire('138b' || repeat('b', 60));
        ASSERT false, 'certificat d''une autre officine refusé';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    PERFORM set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000000138', true);
    SELECT count(*) INTO v_n FROM cloud_poste_cle_restauration_lire('138b' || repeat('b', 60));
    ASSERT v_n = 0, 'officine B ne voit pas la copie de A';
    BEGIN
        PERFORM 1 FROM cle_restauration_officine;
        ASSERT false, 'aucun droit direct';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
END $$;
RESET ROLE;

DO $$
BEGIN
    BEGIN
        UPDATE cle_restauration_officine SET fichier = decode(repeat('00', 300), 'hex');
        ASSERT false, 'ajout seul';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    ASSERT (SELECT count(*) FROM journal_securite WHERE officine_id = 'aaaaaaaa-0000-0000-0000-000000000138' AND evenement = 'cle_restauration_deposee') = 1, 'dépôt journalisé une fois';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE detail LIKE '%7b7b%'), 'contenu jamais journalisé';
END $$;

ROLLBACK;
\echo 'Tests du script central 138 : tous réussis (transaction annulée)'
