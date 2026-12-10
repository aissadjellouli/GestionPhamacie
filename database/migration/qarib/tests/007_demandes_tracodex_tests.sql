-- Tests du 007 (transaction annulée) : contraintes des liens, des demandes et des morceaux, usage unique, cascades, types de la file du relais,
-- droits du rôle applicatif, retour puis aller rejoués.
BEGIN;
\set ON_ERROR_STOP 1
\ir ../007_demandes_tracodex.sql
\ir ../007_demandes_tracodex.sql
DO $t$
DECLARE l uuid := gen_random_uuid(); d uuid := gen_random_uuid();
BEGIN
    INSERT INTO lien_demande (id, jeton_sha256, code_empreinte, indice, cle_id, cle_publique, expire_le)
    VALUES (l, sha256('j'::bytea), repeat('a', 64), 'p***@exemple.dz', repeat('b', 16), repeat('C', 87), now() + interval '7 days');
    IF (SELECT etat FROM lien_demande WHERE id = l) <> 'actif' OR (SELECT essais FROM lien_demande WHERE id = l) <> 0 THEN
        RAISE EXCEPTION '007 : valeurs par défaut du lien';
    END IF;
    BEGIN  -- même jeton : refusé
        INSERT INTO lien_demande (id, jeton_sha256, code_empreinte, indice, cle_id, cle_publique, expire_le)
        VALUES (gen_random_uuid(), sha256('j'::bytea), repeat('a', 64), 'x', repeat('b', 16), repeat('C', 87), now());
        RAISE EXCEPTION '007 : jeton en double accepté';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    BEGIN  -- code en clair : refusé (empreinte de 64 hexadécimaux exigée)
        UPDATE lien_demande SET code_empreinte = '123456' WHERE id = l;
        RAISE EXCEPTION '007 : code en clair accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE lien_demande SET essais = 6 WHERE id = l;
        RAISE EXCEPTION '007 : plus de 5 essais acceptés';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE lien_demande SET etat = 'autre' WHERE id = l;
        RAISE EXCEPTION '007 : état hors liste accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;

    INSERT INTO demande_depot (id, lien_id, secret_sha256, formule, champs, version_consentement, taille, morceaux)
    VALUES (d, l, sha256('s'::bytea), 'legere', '{"officineNom":"x"}', 'v1', 200, 1);
    BEGIN  -- une seule demande par lien
        INSERT INTO demande_depot (id, lien_id, secret_sha256, formule, champs, version_consentement, taille, morceaux)
        VALUES (gen_random_uuid(), l, sha256('s'::bytea), 'legere', '{}', 'v1', 200, 1);
        RAISE EXCEPTION '007 : deux demandes pour un lien';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    BEGIN
        UPDATE demande_depot SET taille = 5243005 WHERE id = d;
        RAISE EXCEPTION '007 : plus de 5 Mo accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE demande_depot SET formule = 'autre' WHERE id = d;
        RAISE EXCEPTION '007 : formule hors liste acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    INSERT INTO demande_morceau (depot_id, n, contenu) VALUES (d, 0, '\x01'::bytea);
    BEGIN
        INSERT INTO demande_morceau (depot_id, n, contenu) VALUES (d, 16, '\x01'::bytea);
        RAISE EXCEPTION '007 : 17e morceau accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    INSERT INTO relais_sortant (type, demande_id, contenu) VALUES ('demande_tracodex', d, '{}');
    INSERT INTO relais_sortant (type, contenu) VALUES ('lien_bloque', '{}');
    BEGIN
        INSERT INTO relais_sortant (type, contenu) VALUES ('inconnu', '{}');
        RAISE EXCEPTION '007 : type de file hors liste accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    -- Annulation du lien : la demande non relevée, ses morceaux et son élément de file disparaissent (cascade)
    DELETE FROM demande_depot WHERE id = d;
    IF EXISTS (SELECT 1 FROM demande_morceau WHERE depot_id = d) OR EXISTS (SELECT 1 FROM relais_sortant WHERE demande_id = d) THEN
        RAISE EXCEPTION '007 : effacement en cascade';
    END IF;
    -- Droits : le rôle applicatif lit et écrit, sans être propriétaire
    IF NOT has_table_privilege('qarib_patient_app', 'lien_demande', 'SELECT, INSERT, UPDATE, DELETE')
       OR NOT has_table_privilege('qarib_patient_app', 'demande_morceau', 'SELECT, INSERT, UPDATE, DELETE')
       OR has_table_privilege('public', 'demande_depot', 'SELECT') THEN
        RAISE EXCEPTION '007 : droits';
    END IF;
END $t$;

\ir ../retour/007_demandes_tracodex_retour.sql
\ir ../retour/007_demandes_tracodex_retour.sql
DO $t$
BEGIN
    IF to_regclass('public.lien_demande') IS NOT NULL OR EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'relais_sortant' AND column_name = 'demande_id') THEN
        RAISE EXCEPTION '007 : retour incomplet';
    END IF;
END $t$;
\ir ../007_demandes_tracodex.sql
DO $t$ BEGIN IF to_regclass('public.demande_morceau') IS NULL THEN RAISE EXCEPTION '007 : aller rejoué'; END IF; END $t$;
\echo 'Tests 007 : tous réussis (transaction annulée)'
ROLLBACK;
