-- Tests du 215 (transaction annulée) : une quantité réservée active diminue le stock libre ; échue, retirée ou annulée, elle ne compte plus.
BEGIN;
\ir ../215_qarib_stock_reserve.sql
DO $t$
DECLARE p bigint; avant int;
BEGIN
    SELECT l.produit_id INTO p FROM lot l WHERE l.quantite_disponible > 0 AND l.date_peremption > current_date AND NOT l.bloque LIMIT 1;
    IF p IS NULL THEN RAISE NOTICE 'Aucun lot vendable : tests du stock libre sautés'; RETURN; END IF;
    avant := qarib_stock_libre(p);

    INSERT INTO patient_stock_reserve (dossier_id, produit_id, quantite, expire_le) VALUES ('essai-215-a', p, 2, now() + interval '1 day');
    IF qarib_quantite_reservee(p) < 2 OR qarib_stock_libre(p) <> avant - 2 THEN RAISE EXCEPTION '215 : la réservation active doit diminuer le stock libre'; END IF;

    INSERT INTO patient_stock_reserve (dossier_id, produit_id, quantite, expire_le) VALUES ('essai-215-b', p, 3, now() - interval '1 minute');
    IF qarib_stock_libre(p) <> avant - 2 THEN RAISE EXCEPTION '215 : une réservation échue ne doit plus compter'; END IF;

    UPDATE patient_stock_reserve SET etat = 'retiree' WHERE dossier_id = 'essai-215-a';
    IF qarib_stock_libre(p) <> avant THEN RAISE EXCEPTION '215 : une réservation retirée ne doit plus compter'; END IF;

    BEGIN
        INSERT INTO patient_stock_reserve (dossier_id, produit_id, quantite, expire_le) VALUES ('essai-215-c', p, 0, now());
        RAISE EXCEPTION '215 : quantité nulle acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $t$;
DO $s$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'patient_stock_reserve' AND sens = 'jamais') THEN
        RAISE EXCEPTION '215 : patient_stock_reserve doit être classée « jamais » dans sync_table';
    END IF;
END $s$;

\echo 'Tests 215 : OK (transaction annulée)'
ROLLBACK;
