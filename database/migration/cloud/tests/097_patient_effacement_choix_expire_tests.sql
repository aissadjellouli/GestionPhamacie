-- Tests du 097 (transaction annulée) : la définition de cloud_patient_choix_suivant note l'ordre d'effacement AVANT de marquer le
-- choix « sans_reponse », et plus aucun choix « sans_reponse » n'est sans ordre d'effacement (rattrapage).
BEGIN;
\ir ../097_patient_effacement_choix_expire.sql
DO $t$
DECLARE src text := pg_get_functiondef('cloud_patient_choix_suivant(uuid)'::regprocedure);
BEGIN
    IF position('INSERT INTO patient_effacement_officine' IN src) = 0
       OR position('INSERT INTO patient_effacement_officine' IN src) > position('SET etat = ''sans_reponse'' WHERE dossier_id' IN src) THEN
        RAISE EXCEPTION '097 : l''ordre d''effacement doit être noté avant de marquer le choix sans réponse';
    END IF;
    IF EXISTS (SELECT 1 FROM patient_dossier_choix c WHERE c.etat = 'sans_reponse'
               AND NOT EXISTS (SELECT 1 FROM patient_effacement_officine f WHERE f.dossier_id = c.dossier_id AND f.officine_id = c.officine_id)) THEN
        RAISE EXCEPTION '097 : choix sans réponse sans ordre d''effacement';
    END IF;
END $t$;

\echo 'Tests 097 : tous réussis (transaction annulée)'
ROLLBACK;
