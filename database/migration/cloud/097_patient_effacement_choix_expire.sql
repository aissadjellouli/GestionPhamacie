-- =====================================================================
-- 097 : Tracodex Qarib, ordre d'effacement envoyé à l'officine dont le choix expire (2026-12-05)
-- Défaut constaté pendant l'essai réel de bout en bout : cloud_patient_choix_suivant (091) marquait le choix courant
-- « sans_reponse » AVANT d'appeler cloud_patient_effacer_dossier, qui ne retient que les choix ouverts, accusés ou jugés :
-- l'officine qui n'avait pas répondu ne recevait jamais l'ordre d'effacement (photo chiffrée gardée jusqu'à 7 jours,
-- ordonnance restée « à juger » à son poste). Correction : l'ordre d'effacement de l'officine courante est noté AVANT de
-- passer au choix suivant ou de clore le dossier ; rattrapage des dossiers déjà concernés.
-- Idempotent. Retour : retour/097_patient_effacement_choix_expire_retour.sql (remet la définition du 091 ; les ordres déjà
-- notés restent, ils ne font qu'effacer des photos).
-- =====================================================================

CREATE OR REPLACE FUNCTION cloud_patient_choix_suivant(p_dossier uuid) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d patient_dossier; v_next smallint;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    -- 097 : l'officine du choix courant efface la photo et retire l'ordonnance de sa file (ordre relevé par son poste)
    INSERT INTO patient_effacement_officine (dossier_id, officine_id)
    SELECT c.dossier_id, c.officine_id FROM patient_dossier_choix c
    WHERE c.dossier_id = p_dossier AND c.rang = d.choix_courant AND c.etat IN ('ouvert', 'accuse', 'jugee')
    ON CONFLICT (dossier_id, officine_id) DO NOTHING;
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

-- Rattrapage : choix passés « sans_reponse » sans ordre d'effacement (dossiers déjà touchés par le défaut)
INSERT INTO patient_effacement_officine (dossier_id, officine_id)
SELECT c.dossier_id, c.officine_id FROM patient_dossier_choix c
WHERE c.etat = 'sans_reponse'
  AND NOT EXISTS (SELECT 1 FROM patient_effacement_officine f WHERE f.dossier_id = c.dossier_id AND f.officine_id = c.officine_id)
ON CONFLICT (dossier_id, officine_id) DO NOTHING;
