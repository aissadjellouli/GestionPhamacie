-- =====================================================================
-- Tests du script 072 (plus grands n° de documents reçus d'une officine), en transaction ANNULÉE :
--   psql -U <propriétaire> -d pharmacie_cloud_dev -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/072_derniers_numeros_officine_tests.sql
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

\ir ../072_derniers_numeros_officine.sql
\ir ../072_derniers_numeros_officine.sql

DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_derniers_numeros()', 'EXECUTE'), 'droit du compte de l''API';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_derniers_numeros()', 'EXECUTE'), 'aucun droit des écrans';
END $$;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000072', 'Essai 072 A'), ('bbbbbbbb-0000-0000-0000-000000000072', 'Essai 072 B');
SET LOCAL ROLE pharma_cloud_api;

SELECT set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000072', true) \g /dev/null
DO $$ BEGIN ASSERT NOT EXISTS (SELECT 1 FROM cloud_derniers_numeros()), 'aucun document : rien'; END $$;

-- Officine A : factures 2025 et 2026, un avoir, des n° C-, R-, RC-, RG-, BS- ; un n° illisible ignoré ; officine B : n° plus grands
SELECT cloud_appliquer_lot(1, 1, repeat('a', 64), 'sync-v1', convert_to(
    '{"lignes":[{"n":1,"table":"facture_client","id":"1","op":"creation","donnees":{"id":1,"type":"facture","numero":"F-2025-0099"}},'
    '{"n":2,"table":"facture_client","id":"2","op":"creation","donnees":{"id":2,"type":"facture","numero":"F-2026-0012"}},'
    '{"n":3,"table":"facture_client","id":"3","op":"creation","donnees":{"id":3,"type":"facture","numero":"F-2026-0135"}},'
    '{"n":4,"table":"facture_client","id":"4","op":"creation","donnees":{"id":4,"type":"avoir","numero":"AV-2026-0007"}},'
    '{"n":5,"table":"facture_client","id":"5","op":"creation","donnees":{"id":5,"type":"facture","numero":"F-ESSAI"}},'
    '{"n":6,"table":"commande_fournisseur","id":"1","op":"creation","donnees":{"id":1,"numero":"C-000041"}},'
    '{"n":7,"table":"retour_fournisseur","id":"1","op":"creation","donnees":{"id":1,"numero":"R-000005"}},'
    '{"n":8,"table":"paiement","id":"1","op":"creation","donnees":{"id":1,"numero_recu":"RC-000077"}},'
    '{"n":9,"table":"reglement_fournisseur","id":"1","op":"creation","donnees":{"id":1,"numero":"RG-000008"}},'
    '{"n":10,"table":"mouvement_tiroir","id":"1","op":"creation","donnees":{"id":1,"numero":"BS-000003"}}]}', 'UTF8')) \g /dev/null
SELECT set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000000072', true) \g /dev/null
SELECT cloud_appliquer_lot(1, 1, repeat('b', 64), 'sync-v1', convert_to(
    '{"lignes":[{"n":1,"table":"facture_client","id":"1","op":"creation","donnees":{"id":1,"type":"facture","numero":"F-2026-0999"}},'
    '{"n":2,"table":"commande_fournisseur","id":"1","op":"creation","donnees":{"id":1,"numero":"C-000999"}}]}', 'UTF8')) \g /dev/null

SELECT set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000072', true) \g /dev/null
DO $$
DECLARE t text;
BEGIN
    SELECT string_agg(compteur || coalesce(':' || annee, '') || '=' || maximum, ' ' ORDER BY compteur, annee) INTO t FROM cloud_derniers_numeros();
    ASSERT t = 'avoir:2026=7 bon_sortie=3 commande=41 facture:2025=99 facture:2026=135 recu=77 reglement=8 retour=5',
        'maximums de A (jamais ceux de B, jamais un n° illisible) : ' || coalesce(t, 'null');
END $$;
SELECT set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000000072', true) \g /dev/null
DO $$
DECLARE t text;
BEGIN
    SELECT string_agg(compteur || coalesce(':' || annee, '') || '=' || maximum, ' ' ORDER BY compteur, annee) INTO t FROM cloud_derniers_numeros();
    ASSERT t = 'commande=999 facture:2026=999', 'maximums de B : ' || coalesce(t, 'null');
END $$;

-- Officine courante non posée : refus
SELECT set_config('app.officine_id', '', true) \g /dev/null
DO $$
BEGIN
    PERFORM cloud_derniers_numeros();
    RAISE EXCEPTION 'refus attendu sans officine courante';
EXCEPTION WHEN raise_exception THEN
    IF SQLERRM NOT LIKE '%Officine courante%' THEN RAISE; END IF;
END $$;

ROLLBACK;
\echo '072 : tous réussis'
