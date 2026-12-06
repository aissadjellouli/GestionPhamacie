-- Tests du 216 (transaction annulée) : motif fermé, commentaire obligatoire pour « autre », seuils par défaut et bornes, classement « jamais ».
BEGIN;
\ir ../216_qarib_refus_reception.sql
DO $t$
DECLARE u bigint;
BEGIN
    SELECT id INTO u FROM utilisateur ORDER BY id LIMIT 1;
    INSERT INTO patient_refus_reception_locale (dossier_id, utilisateur_id, motif) VALUES ('essai-216-a', u, 'surcharge');
    BEGIN
        INSERT INTO patient_refus_reception_locale (dossier_id, utilisateur_id, motif) VALUES ('essai-216-b', u, 'autre');
        RAISE EXCEPTION '216 : « autre » sans commentaire accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO patient_refus_reception_locale (dossier_id, utilisateur_id, motif) VALUES ('essai-216-c', u, 'motif_libre');
        RAISE EXCEPTION '216 : motif hors liste accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    INSERT INTO patient_refus_reception_locale (dossier_id, utilisateur_id, motif, commentaire) VALUES ('essai-216-d', u, 'autre', 'Rupture générale du réseau');
    IF EXISTS (SELECT 1 FROM parametre_caisse WHERE seuil_refus_qarib_jour <> 2 OR seuil_refus_qarib_semaine <> 5) THEN
        RAISE NOTICE '216 : seuils déjà réglés par le titulaire (valeurs gardées)';
    END IF;
    BEGIN
        UPDATE parametre_caisse SET seuil_refus_qarib_jour = 51;
        RAISE EXCEPTION '216 : borne du seuil par jour non contrôlée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    IF NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'patient_refus_reception_locale' AND sens = 'jamais') THEN
        RAISE EXCEPTION '216 : table à classer « jamais » dans sync_table';
    END IF;
END $t$;
\echo 'Tests 216 : OK (transaction annulée)'
ROLLBACK;
