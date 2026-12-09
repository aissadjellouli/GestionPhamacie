-- Tests du script 225 (à passer après 225, dans une transaction annulée).
SET client_encoding = 'UTF8';
BEGIN;
DO $t$
DECLARE refuse boolean;
BEGIN
    ASSERT (SELECT count(*) FROM confrere_releve) = 1, '225 : curseur de relève posé';
    ASSERT (SELECT count(*) FROM motif_reglable WHERE liste = 'refus_demande_confrere') >= 6
       AND (SELECT systeme FROM motif_reglable WHERE liste = 'refus_demande_confrere' AND code = 'autre'), '225 : raisons de refus, Autre système';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'demande_confrere_recue') = 'jamais'
       AND (SELECT sens FROM sync_table WHERE nom_table = 'confrere_releve') = 'jamais', '225 : jamais synchronisées';
    ASSERT NOT EXISTS (SELECT 1 FROM demande_confrere WHERE canal <> 'local' AND central_etat IS NULL), '225 : demandes existantes locales';
    -- Canal réseau sans état au central : refusé
    refuse := false;
    BEGIN
        UPDATE demande_confrere SET canal = 'reseau' WHERE id = (SELECT min(id) FROM demande_confrere);
        IF NOT FOUND THEN refuse := true; END IF;
    EXCEPTION WHEN check_violation OR raise_exception THEN refuse := true; END;   -- contrainte, ou canal fixe (protection)
    IF NOT refuse THEN RAISE EXCEPTION '225 : canal réseau sans état refusé'; END IF;
    -- Demande close : l'état au central change encore (relève), le reste non
    IF EXISTS (SELECT 1 FROM demande_confrere WHERE statut <> 'ouverte') THEN
        UPDATE demande_confrere SET central_maj = now() WHERE id = (SELECT min(id) FROM demande_confrere WHERE statut <> 'ouverte');
        refuse := false;
        BEGIN UPDATE demande_confrere SET raison_annulation = 'xyz' WHERE id = (SELECT min(id) FROM demande_confrere WHERE statut <> 'ouverte');
        EXCEPTION WHEN raise_exception OR check_violation THEN refuse := true; END;
        IF NOT refuse THEN RAISE EXCEPTION '225 : demande close figée hors état central'; END IF;
    END IF;
    -- Demande reçue : état hors liste refusé
    refuse := false;
    BEGIN
        INSERT INTO demande_confrere_recue (central_id, numero, officine_reseau, officine_nom, employe, patient_attend, lignes, etat, echeance, envoyee_le, central_maj)
        VALUES (gen_random_uuid(), 'DEM-2026-00001', gen_random_uuid(), 'Officine', 'Amina', true, '[]', 'inconnu', now() + interval '1 day', now(), now());
    EXCEPTION WHEN check_violation THEN refuse := true; END;
    IF NOT refuse THEN RAISE EXCEPTION '225 : état inconnu refusé'; END IF;
    INSERT INTO demande_confrere_recue (central_id, numero, officine_reseau, officine_nom, employe, patient_attend, lignes, etat, echeance, envoyee_le, central_maj)
    VALUES (gen_random_uuid(), 'DEM-2026-00001', gen_random_uuid(), 'Officine', 'Amina', true, '[]', 'envoyee', now() + interval '1 day', now(), now());
    RAISE NOTICE 'Tests 225 : OK';
END $t$;
ROLLBACK;
