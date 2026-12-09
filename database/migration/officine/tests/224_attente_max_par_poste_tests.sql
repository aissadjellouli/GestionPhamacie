-- Tests du script 224 (à passer après 224, dans une transaction annulée).
SET client_encoding = 'UTF8';
BEGIN;
DO $t$
DECLARE v int; refuse boolean;
BEGIN
    SELECT attente_max_par_poste INTO v FROM parametre_caisse WHERE id = 1;
    IF v IS NULL OR v NOT BETWEEN 5 AND 200 THEN RAISE EXCEPTION '224 : valeur absente ou hors bornes (%)', v; END IF;
    UPDATE parametre_caisse SET attente_max_par_poste = 5 WHERE id = 1;
    UPDATE parametre_caisse SET attente_max_par_poste = 200 WHERE id = 1;
    refuse := false;
    BEGIN UPDATE parametre_caisse SET attente_max_par_poste = 4 WHERE id = 1; EXCEPTION WHEN check_violation THEN refuse := true; END;
    IF NOT refuse THEN RAISE EXCEPTION '224 : 4 aurait dû être refusé'; END IF;
    refuse := false;
    BEGIN UPDATE parametre_caisse SET attente_max_par_poste = 201 WHERE id = 1; EXCEPTION WHEN check_violation THEN refuse := true; END;
    IF NOT refuse THEN RAISE EXCEPTION '224 : 201 aurait dû être refusé'; END IF;
    RAISE NOTICE 'Tests 224 : OK';
END $t$;
ROLLBACK;
