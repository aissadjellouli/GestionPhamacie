-- Tests du 098 (transaction annulée) : colonnes, bornes, lecture par l'écran et par le relais.
BEGIN;
\ir ../098_patient_limites_envoi.sql
DO $t$
DECLARE a int; j int;
BEGIN
    SELECT * INTO a, j FROM cloud_patient_limites();
    IF a IS NULL OR j IS NULL THEN RAISE EXCEPTION '098 : cloud_patient_limites doit rendre les deux limites'; END IF;
    BEGIN
        UPDATE patient_reglage_editeur SET ordonnances_actives_max = 0 WHERE id = 1;
        RAISE EXCEPTION '098 : borne basse des ordonnances en cours non contrôlée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        UPDATE patient_reglage_editeur SET ordonnances_jour_max = 51 WHERE id = 1;
        RAISE EXCEPTION '098 : borne haute des envois par 24 heures non contrôlée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    UPDATE patient_reglage_editeur SET ordonnances_actives_max = 5, ordonnances_jour_max = 12 WHERE id = 1;
    SELECT * INTO a, j FROM cloud_patient_limites();
    IF (a, j) <> (5, 12) THEN RAISE EXCEPTION '098 : cloud_patient_limites ne suit pas le réglage'; END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.proname = 'cloud_ecran_patient_etat' AND 'ordonnances_jour_max' = ANY (p.proargnames)) THEN
        RAISE EXCEPTION '098 : cloud_ecran_patient_etat doit rendre les limites';
    END IF;
    IF position('ordonnances_jour_max' IN pg_get_functiondef('cloud_ecran_patient_delais(text,jsonb,text)'::regprocedure)) = 0 THEN
        RAISE EXCEPTION '098 : cloud_ecran_patient_delais doit accepter les limites';
    END IF;
END $t$;

\echo 'Tests 098 : tous réussis (transaction annulée)'
ROLLBACK;