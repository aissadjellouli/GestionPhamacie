-- Tests du 008 (transaction annulée) : empreinte SHA-256 calculée par la base, texte en ajout seul, consentement lié au texte (langue
-- obligatoire, texte inconnu refusé, empreinte jamais changée), consentements antérieurs gardés vides, droits, retour puis aller rejoués.
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;
\ir ../008_consentements_empreinte_texte.sql
\ir ../008_consentements_empreinte_texte.sql
DO $t$
DECLARE c uuid := gen_random_uuid(); e text;
BEGIN
    INSERT INTO compte (id, pseudonyme, telephone_chiffre, telephone_hmac, prenom, langue, etat, cree_le, derniere_activite_le)
    VALUES (c, md5(c::text), decode(repeat('00', 40), 'hex'), decode(repeat('ab', 32), 'hex'), 'Essai', 'fr', 'a_activer', now(), now());
    INSERT INTO texte_consentement (type, version, langue, texte, empreinte) VALUES ('compte', 'essai-008', 'fr', 'Texte d''essai', repeat('0', 64));
    SELECT empreinte INTO e FROM texte_consentement WHERE version = 'essai-008';
    IF e <> encode(sha256(convert_to('Texte d''essai', 'UTF8')), 'hex') THEN RAISE EXCEPTION '008 : empreinte non calculée par la base'; END IF;
    BEGIN
        UPDATE texte_consentement SET texte = 'Autre' WHERE version = 'essai-008';
        RAISE EXCEPTION '008 : texte modifiable';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM NOT LIKE 'Script 008%' THEN RAISE; END IF;
    END;
    BEGIN
        DELETE FROM texte_consentement WHERE version = 'essai-008';
        RAISE EXCEPTION '008 : texte supprimable';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM NOT LIKE 'Script 008%' THEN RAISE; END IF;
    END;
    INSERT INTO consentement (compte_id, type, version, langue) VALUES (c, 'compte', 'essai-008', 'fr');
    IF (SELECT texte_empreinte FROM consentement WHERE compte_id = c) <> e THEN RAISE EXCEPTION '008 : consentement non lié au texte'; END IF;
    UPDATE consentement SET texte_empreinte = repeat('1', 64), langue = 'ar', retire_le = now() WHERE compte_id = c;
    IF (SELECT texte_empreinte FROM consentement WHERE compte_id = c) <> e OR (SELECT langue FROM consentement WHERE compte_id = c) <> 'fr'
       OR (SELECT retire_le FROM consentement WHERE compte_id = c) IS NULL THEN
        RAISE EXCEPTION '008 : empreinte ou langue changée, ou retrait empêché';
    END IF;
    BEGIN
        INSERT INTO consentement (compte_id, type, version, langue) VALUES (c, 'compte', 'essai-008', 'ar');
        RAISE EXCEPTION '008 : texte inconnu accepté';
    EXCEPTION WHEN foreign_key_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO consentement (compte_id, type, version) VALUES (c, 'compte', 'essai-008');
        RAISE EXCEPTION '008 : langue absente acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO texte_consentement (type, version, langue, texte, empreinte) VALUES ('autre', 'essai-008', 'fr', 'x', repeat('0', 64));
        RAISE EXCEPTION '008 : type hors liste accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    IF NOT has_table_privilege('qarib_patient_app', 'texte_consentement', 'INSERT') OR has_table_privilege('qarib_patient_app', 'texte_consentement', 'UPDATE')
       OR has_table_privilege('qarib_patient_app', 'texte_consentement', 'DELETE') OR has_table_privilege('qarib_patient_app', 'texte_consentement', 'TRUNCATE') THEN
        RAISE EXCEPTION '008 : droits du rôle applicatif incorrects';
    END IF;
    IF obj_description('reglage_interrupteur'::regclass) NOT LIKE '%FERMÉS%' THEN RAISE EXCEPTION '008 : commentaire de l''interrupteur'; END IF;
END $t$;
\ir ../retour/008_consentements_empreinte_texte_retour.sql
\ir ../retour/008_consentements_empreinte_texte_retour.sql
DO $t$ BEGIN
    IF to_regclass('texte_consentement') IS NOT NULL OR EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'consentement' AND column_name IN ('langue', 'texte_empreinte')) THEN
        RAISE EXCEPTION '008 : retour incomplet';
    END IF;
END $t$;
\ir ../008_consentements_empreinte_texte.sql
DO $t$ BEGIN IF to_regclass('texte_consentement') IS NULL THEN RAISE EXCEPTION '008 : aller après retour incomplet'; END IF; END $t$;
ROLLBACK;
\echo 'Tests 008 : tous réussis (transaction annulée)'
