-- Tests du 099 (transaction annulée) : motif contrôlé, table et droits ; le parcours complet (certificat d'officine) est vérifié par les tests C#.
BEGIN;
\ir ../099_patient_refus_reception.sql
DO $t$
BEGIN
    IF to_regprocedure('public.cloud_poste_patient_decliner(text,uuid,text,bigint)') IS NULL THEN RAISE EXCEPTION '099 : fonction absente'; END IF;
    IF NOT has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_decliner(text,uuid,text,bigint)', 'EXECUTE') THEN
        RAISE EXCEPTION '099 : pharma_cloud_api doit pouvoir décliner';
    END IF;
    IF position('pris_par IS NOT NULL' IN pg_get_functiondef('cloud_poste_patient_decliner(text,uuid,text,bigint)'::regprocedure)) = 0 THEN
        RAISE EXCEPTION '099 : une photo déjà ouverte ne doit plus pouvoir être déclinée';
    END IF;
    IF position('cloud_patient_choix_suivant' IN pg_get_functiondef('cloud_poste_patient_decliner(text,uuid,text,bigint)'::regprocedure)) = 0 THEN
        RAISE EXCEPTION '099 : la demande doit passer au choix suivant';
    END IF;
    BEGIN
        INSERT INTO patient_refus_reception (dossier_id, officine_id, rang, employe_id, motif)
        SELECT d.id, c.officine_id, c.rang, 1, 'motif_libre' FROM patient_dossier d JOIN patient_dossier_choix c ON c.dossier_id = d.id LIMIT 1;
        IF FOUND THEN RAISE EXCEPTION '099 : motif hors liste accepté'; END IF;
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $t$;
\echo 'Tests 099 : tous réussis (transaction annulée)'
ROLLBACK;
