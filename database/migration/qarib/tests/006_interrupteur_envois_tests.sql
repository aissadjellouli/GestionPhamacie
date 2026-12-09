-- Tests du 006 (transaction annulée) : une seule ligne, valeur obligatoire, droits du rôle applicatif, retour puis aller rejoués.
BEGIN;
\ir ../006_interrupteur_envois.sql
\ir ../006_interrupteur_envois.sql
DO $t$
BEGIN
    INSERT INTO reglage_interrupteur (id, envois_ouverts, recu_le) VALUES (1, false, now())
        ON CONFLICT (id) DO UPDATE SET envois_ouverts = EXCLUDED.envois_ouverts;
    IF (SELECT envois_ouverts FROM reglage_interrupteur) THEN RAISE EXCEPTION '006 : état non enregistré'; END IF;
    BEGIN
        INSERT INTO reglage_interrupteur (id, envois_ouverts, recu_le) VALUES (2, true, now());
        RAISE EXCEPTION '006 : une seule ligne permise';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE reglage_interrupteur SET envois_ouverts = NULL WHERE id = 1;
        RAISE EXCEPTION '006 : état obligatoire non contrôlé';
    EXCEPTION WHEN not_null_violation THEN NULL;
    END;
    IF NOT has_table_privilege('qarib_patient_app', 'reglage_interrupteur', 'UPDATE') OR has_table_privilege('qarib_patient_app', 'reglage_interrupteur', 'DELETE')
       OR has_table_privilege('qarib_patient_app', 'reglage_interrupteur', 'TRUNCATE') THEN
        RAISE EXCEPTION '006 : droits du rôle applicatif incorrects';
    END IF;
END $t$;
\ir ../retour/006_interrupteur_envois_retour.sql
\ir ../retour/006_interrupteur_envois_retour.sql
DO $t$ BEGIN IF to_regclass('reglage_interrupteur') IS NOT NULL THEN RAISE EXCEPTION '006 : retour incomplet'; END IF; END $t$;
\ir ../006_interrupteur_envois.sql
DO $t$ BEGIN IF to_regclass('reglage_interrupteur') IS NULL THEN RAISE EXCEPTION '006 : aller après retour incomplet'; END IF; END $t$;
\echo 'Tests 006 : tous réussis (transaction annulée)'
ROLLBACK;
