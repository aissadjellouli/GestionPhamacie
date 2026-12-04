-- =====================================================================
-- Tests du script 082 (Tracodex Qarib, lot C2 : publication par l'API centrale), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/082_vitrine_publication_central_tests.sql
-- Droits (purge du journal des envois pour l'API, nouvelle fonction pour l'API seulement) ; date de visibilité d'une officine
-- (la plus récente entre l'accord et l'ouverture du service ; NULL si non publiable) ; certificat d'une autre officine refusé ;
-- purge appelée par l'API (bornes, dernier appliqué gardé) ; officine posée rendue telle quelle.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

INSERT INTO officine (id, libelle) VALUES ('00000001-0000-0000-0000-000000000821', 'Essai 0821 A'), ('00000002-0000-0000-0000-000000000821', 'Essai 0821 B');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '2', '00000001-0000-0000-0000-000000000821', 'principal', '8211', now() + interval '1 year'),
       (repeat('b', 63) || '2', '00000002-0000-0000-0000-000000000821', 'principal', '8212', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse)
VALUES ('00000001-0000-0000-0000-000000000821', 'Pharmacie 0821 A', '021000001', '16', 'Bab El Oued', 557, '5 rue des Oliviers'),
       ('00000002-0000-0000-0000-000000000821', 'Pharmacie 0821 B', '021000002', '16', 'Bab El Oued', 557, '6 rue des Oliviers');

DO $$
DECLARE a uuid := '00000001-0000-0000-0000-000000000821'; b uuid := '00000002-0000-0000-0000-000000000821'; ca text := repeat('a', 63) || '2'; cb text := repeat('b', 63) || '2';
        d timestamptz; refuse boolean := false; n bigint; n1 bigint; n2 bigint;
BEGIN
    -- Droits
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_vitrine_publiee_depuis(text)', 'EXECUTE'), 'API : date de visibilité';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_vitrine_publiee_depuis(text)', 'EXECUTE'), 'écrans : pas la date de visibilité';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_vitrine_publiee_depuis(text)', 'EXECUTE'), 'PUBLIC : rien';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_envoi_purger(integer)', 'EXECUTE'), 'API : purge du journal des envois';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_vitrine_envoi_purger(integer)', 'EXECUTE'), 'écrans : pas la purge';
    ASSERT NOT has_function_privilege('public', 'cloud_vitrine_envoi_purger(integer)', 'EXECUTE'), 'PUBLIC : pas la purge';
    ASSERT (SELECT prosecdef AND proconfig::text LIKE '%search_path=public, pg_temp%' FROM pg_proc WHERE oid = 'cloud_poste_vitrine_publiee_depuis(text)'::regprocedure),
           'SECURITY DEFINER, search_path fixé';

    -- A : tout bon (accord de la charte 1, fiche, horaires, commune, synchro récente) ; interrupteur ouvert hier
    PERFORM set_config('app.officine_id', a::text, true);
    INSERT INTO vitrine_publication (officine_id, id, sync_epoque, sync_numero, sync_recu_le, nom_public, adresse_publique, telephone_1, feries,
                                     accord, charte_version, charte_empreinte, accord_le, accord_par, modifie_le)
    SELECT a, 1, 1, 1, now(), 'Pharmacie 0821 A', '5 rue des Oliviers', '0210000821', 'ferme', true, 1, c.empreinte_fr, now() - interval '3 days', 1, now()
    FROM vitrine_charte c WHERE c.version = 1;
    INSERT INTO vitrine_horaire (officine_id, jour, plage, sync_epoque, sync_numero, sync_recu_le, debut_min, fin_min, modifie_le) VALUES (a, 1, 1, 1, 2, now(), 480, 1020, now());
    INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES (a, 1, 3, now());
    PERFORM set_config('app.officine_id', '', true);
    UPDATE vitrine_reglage SET active = true, conditions_levees = true, active_le = now() - interval '1 day' WHERE id = 1;

    PERFORM set_config('app.officine_id', a::text, true);
    SET LOCAL ROLE pharma_cloud_api;
    d := cloud_poste_vitrine_publiee_depuis(ca);
    RESET ROLE;
    ASSERT d IS NOT NULL AND d > now() - interval '2 days' AND d < now() - interval '23 hours', 'visible depuis l''ouverture du service (plus récente que l''accord de J-3)';
    ASSERT current_setting('app.officine_id') = a::text, 'officine posée rendue telle quelle';

    -- Accord plus récent que l'ouverture du service : la date de l'accord
    PERFORM set_config('app.officine_id', a::text, true);
    UPDATE vitrine_publication SET accord_le = now() - interval '1 hour' WHERE officine_id = a;
    SET LOCAL ROLE pharma_cloud_api;
    d := cloud_poste_vitrine_publiee_depuis(ca);
    RESET ROLE;
    ASSERT d > now() - interval '2 hours', 'visible depuis l''accord quand il est plus récent';

    -- Certificat d'une autre officine ou absent : refusé
    SET LOCAL ROLE pharma_cloud_api;
    BEGIN PERFORM cloud_poste_vitrine_publiee_depuis(cb); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'certificat d''une autre officine refusé'; refuse := false;
    BEGIN PERFORM cloud_poste_vitrine_publiee_depuis(NULL); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'certificat absent refusé'; refuse := false;
    RESET ROLE;

    -- Service coupé : non publiable pour l'instant => la date reste celle des conditions (motif ok), mais le poste lit « service_ouvert = faux »
    -- B : sans accord => NULL
    PERFORM set_config('app.officine_id', b::text, true);
    SET LOCAL ROLE pharma_cloud_api;
    d := cloud_poste_vitrine_publiee_depuis(cb);
    RESET ROLE;
    ASSERT d IS NULL, 'sans accord : NULL';
    PERFORM set_config('app.officine_id', '', true);

    -- Purge appelée par l'API : bornes et dernier appliqué gardé
    n1 := cloud_vitrine_numero_suivant();
    PERFORM cloud_vitrine_envoi_noter(n1, now() - interval '100 days', repeat('1', 64), 'fermee', 0, 0, 10, 'applique', 200, 5);
    n2 := cloud_vitrine_numero_suivant();
    PERFORM cloud_vitrine_envoi_noter(n2, now() - interval '200 days', repeat('2', 64), 'fermee', 0, 0, 10, 'refuse', 403, 5);
    SET LOCAL ROLE pharma_cloud_api;
    BEGIN PERFORM cloud_vitrine_envoi_purger(10); EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'purge par l''API : 30 jours au moins'; refuse := false;
    n := cloud_vitrine_envoi_purger(92);
    RESET ROLE;
    ASSERT n >= 1, 'purge par l''API : le vieux refus est effacé';
    ASSERT EXISTS (SELECT 1 FROM vitrine_envoi WHERE numero = n1), 'le dernier appliqué (même ancien) reste';
    ASSERT NOT EXISTS (SELECT 1 FROM vitrine_envoi WHERE numero = n2), 'l''ancien refus est purgé';
END $$;

\echo 'Tests 082 : tous réussis (transaction annulée)'
ROLLBACK;
