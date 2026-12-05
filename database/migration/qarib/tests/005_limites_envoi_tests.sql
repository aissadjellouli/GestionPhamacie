-- Tests du 005 (transaction annulée) : une seule ligne, bornes contrôlées, droits du rôle applicatif.
BEGIN;
\ir ../005_limites_envoi.sql
DO $t$
BEGIN
    INSERT INTO reglage_limites (id, ordonnances_actives_max, ordonnances_jour_max, recu_le) VALUES (1, 3, 10, now())
        ON CONFLICT (id) DO UPDATE SET ordonnances_actives_max = 3;
    BEGIN
        INSERT INTO reglage_limites (id, ordonnances_actives_max, ordonnances_jour_max, recu_le) VALUES (2, 3, 10, now());
        RAISE EXCEPTION '005 : une seule ligne permise';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE reglage_limites SET ordonnances_jour_max = 51 WHERE id = 1;
        RAISE EXCEPTION '005 : borne des envois par 24 heures non contrôlée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    IF NOT has_table_privilege('qarib_patient_app', 'reglage_limites', 'UPDATE') OR has_table_privilege('qarib_patient_app', 'reglage_limites', 'TRUNCATE') THEN
        RAISE EXCEPTION '005 : droits du rôle applicatif incorrects';
    END IF;
END $t$;
\echo 'Tests 005 : tous réussis (transaction annulée)'
ROLLBACK;