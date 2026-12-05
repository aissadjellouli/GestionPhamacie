-- Retour du 097 : remet cloud_patient_choix_suivant dans sa définition du 091 (sans ordre d'effacement pour le choix qui expire).
-- Les ordres d'effacement déjà notés par le 097 sont gardés : ils ne font qu'effacer des photos chiffrées (aucune perte).
CREATE OR REPLACE FUNCTION cloud_patient_choix_suivant(p_dossier uuid) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d patient_dossier; v_next smallint;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    UPDATE patient_dossier_choix SET etat = 'sans_reponse' WHERE dossier_id = p_dossier AND rang = d.choix_courant AND etat IN ('ouvert', 'accuse', 'jugee');
    SELECT min(c.rang) INTO v_next FROM patient_dossier_choix c WHERE c.dossier_id = p_dossier AND c.etat = 'en_attente' AND c.rang > coalesce(d.choix_courant, 0);
    IF v_next IS NOT NULL THEN
        PERFORM cloud_patient_choix_ouvrir(p_dossier, v_next);
        RETURN 'suivant';
    END IF;
    PERFORM cloud_patient_effacer_dossier(p_dossier, 'sans_reponse');
    UPDATE patient_dossier SET etat = 'sans_reponse', echeance = NULL, clos_le = now(), motif_fin = 'sans_reponse' WHERE id = p_dossier;
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'message', jsonb_build_object('code', 'sans_reponse', 'dossier', p_dossier));
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
    RETURN 'sans_reponse';
END $$;
REVOKE EXECUTE ON FUNCTION cloud_patient_choix_suivant(uuid) FROM PUBLIC;
