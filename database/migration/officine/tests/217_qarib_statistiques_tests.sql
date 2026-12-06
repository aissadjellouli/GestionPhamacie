-- Tests du 217 (transaction annulée) : contraintes, ajout seul, empreinte salée, purge 6 ans civils, reprise sans modification des sources, classement « jamais ».
BEGIN;
\ir ../217_qarib_statistiques.sql
-- Rejeu : le script rejoué ne duplique rien
\ir ../217_qarib_statistiques.sql
DO $t$
DECLARE
    u bigint; v bigint; id1 bigint; n0 integer; n1 integer; n2 integer;
    c1 bigint; c2 bigint; c3 bigint; c4 bigint; c5 bigint; c6 bigint; c7 bigint;
BEGIN
    SELECT id INTO u FROM utilisateur ORDER BY id LIMIT 1;
    IF u IS NULL THEN RAISE EXCEPTION '217 : aucun utilisateur pour les essais'; END IF;
    SELECT id INTO v FROM vente ORDER BY id LIMIT 1;

    -- Empreinte : stable, hexadécimale, différente de l'identifiant, sans l'identifiant en clair
    PERFORM patient_qarib_sel_assurer();
    IF patient_qarib_empreinte('dossier-217-a') <> patient_qarib_empreinte('dossier-217-a') THEN RAISE EXCEPTION '217 : empreinte instable'; END IF;
    IF patient_qarib_empreinte('dossier-217-a') = patient_qarib_empreinte('dossier-217-b') THEN RAISE EXCEPTION '217 : empreintes identiques'; END IF;
    IF patient_qarib_empreinte('dossier-217-a') !~ '^[0-9a-f]{64}$' THEN RAISE EXCEPTION '217 : empreinte non hexadécimale'; END IF;
    IF (SELECT count(*) FROM patient_qarib_sel) <> 1 THEN RAISE EXCEPTION '217 : le sel doit avoir une seule ligne'; END IF;
    BEGIN UPDATE patient_qarib_sel SET sel = repeat('x', 80); RAISE EXCEPTION '217 : sel modifié';
    EXCEPTION WHEN SQLSTATE 'P0001' THEN NULL; END;
    BEGIN DELETE FROM patient_qarib_sel; RAISE EXCEPTION '217 : sel supprimé';
    EXCEPTION WHEN SQLSTATE 'P0001' THEN NULL; END;

    -- Événements valides
    SELECT count(*) INTO n0 FROM patient_qarib_evenement;
    id1 := patient_qarib_evenement_noter('essai-217-a', NULL, 'recue');
    PERFORM patient_qarib_evenement_noter('essai-217-a', NULL, 'non_conforme', 'illisible', 'employe', u);
    PERFORM patient_qarib_evenement_noter('essai-217-b', NULL, 'declinee', 'surcharge', 'employe', u);
    PERFORM patient_qarib_evenement_noter('essai-217-c', 'res-217-c', 'reservee', NULL, NULL, NULL, NULL, 1500.00);
    PERFORM patient_qarib_evenement_noter('essai-217-c', 'res-217-c', 'annulee', NULL, 'patient', NULL, NULL, 1500.00);
    PERFORM patient_qarib_evenement_noter('essai-217-d', 'res-217-d', 'annulee', NULL, 'employe', u);
    PERFORM patient_qarib_evenement_noter('essai-217-e', 'res-217-e', 'annulee', NULL, 'inconnu');
    PERFORM patient_qarib_evenement_noter('essai-217-f', 'res-217-f', 'echue', NULL, 'echeance');
    IF v IS NOT NULL THEN PERFORM patient_qarib_evenement_noter('essai-217-g', 'res-217-g', 'retiree', NULL, 'employe', u, v); END IF;
    SELECT count(*) INTO n1 FROM patient_qarib_evenement;
    IF n1 - n0 < 8 THEN RAISE EXCEPTION '217 : événements valides non enregistrés'; END IF;
    IF EXISTS (SELECT 1 FROM patient_qarib_evenement WHERE dossier_cle LIKE '%essai-217%' OR reservation_cle LIKE '%res-217%') THEN
        RAISE EXCEPTION '217 : identifiant en clair dans le journal'; END IF;

    -- Contraintes refusées
    BEGIN PERFORM patient_qarib_evenement_noter('essai-217-x', NULL, 'effacee'); RAISE EXCEPTION '217 : événement hors liste accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-217-x', NULL, 'declinee', 'motif_libre', 'employe', u); RAISE EXCEPTION '217 : motif hors liste accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-217-x', NULL, 'recue', 'illisible'); RAISE EXCEPTION '217 : motif sur une réception accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-217-x', 'res-x', 'annulee'); RAISE EXCEPTION '217 : annulation sans auteur acceptée';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-217-x', 'res-x', 'annulee', NULL, 'patient', u); RAISE EXCEPTION '217 : employé avec auteur patient accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-217-x', 'res-x', 'annulee', NULL, 'employe'); RAISE EXCEPTION '217 : auteur employé sans employé accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-217-x', 'res-x', 'echue', NULL, 'patient'); RAISE EXCEPTION '217 : échéance par le patient acceptée';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-217-x', NULL, 'recue', NULL, NULL, NULL, NULL, 10); RAISE EXCEPTION '217 : montant sur une réception accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-217-x', NULL, 'conforme', NULL, 'employe'); RAISE EXCEPTION '217 : jugement sans employé accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('dossier invalide !', NULL, 'recue'); RAISE EXCEPTION '217 : identifiant invalide accepté';
    EXCEPTION WHEN SQLSTATE '22023' THEN NULL; END;
    BEGIN INSERT INTO patient_qarib_evenement (dossier_cle, evenement) VALUES ('pas-une-empreinte', 'recue'); RAISE EXCEPTION '217 : empreinte non hexadécimale acceptée';
    EXCEPTION WHEN check_violation THEN NULL; END;

    -- Ajout seul
    BEGIN UPDATE patient_qarib_evenement SET motif = NULL WHERE id = id1; RAISE EXCEPTION '217 : modification acceptée';
    EXCEPTION WHEN SQLSTATE 'P0001' THEN NULL; END;
    BEGIN DELETE FROM patient_qarib_evenement WHERE id = id1; RAISE EXCEPTION '217 : suppression directe acceptée';
    EXCEPTION WHEN SQLSTATE 'P0001' THEN NULL; END;
    BEGIN TRUNCATE patient_qarib_evenement; RAISE EXCEPTION '217 : vidage accepté';
    EXCEPTION WHEN SQLSTATE 'P0001' THEN NULL; END;

    -- Purge : fin d'année civile + 6 ans. Ligne de l'année courante - 7 : supprimable ; année courante - 6 : gardée
    c1 := patient_qarib_evenement_noter('essai-217-p1', NULL, 'recue', NULL, NULL, NULL, NULL, NULL, make_timestamptz(extract(year FROM now())::int - 7, 12, 31, 23, 0, 0, current_setting('TimeZone')));
    c2 := patient_qarib_evenement_noter('essai-217-p2', NULL, 'recue', NULL, NULL, NULL, NULL, NULL, make_timestamptz(extract(year FROM now())::int - 6, 1, 1, 1, 0, 0, current_setting('TimeZone')));
    c3 := patient_qarib_evenement_noter('essai-217-p3', NULL, 'recue', NULL, NULL, NULL, NULL, NULL, make_timestamptz(extract(year FROM now())::int - 6, 12, 31, 23, 0, 0, current_setting('TimeZone')));
    BEGIN PERFORM patient_qarib_evenement_purger(0); RAISE EXCEPTION '217 : lot invalide accepté';
    EXCEPTION WHEN SQLSTATE '22023' THEN NULL; END;
    IF patient_qarib_evenement_purger(1000) < 1 THEN RAISE EXCEPTION '217 : purge sans effet'; END IF;
    IF EXISTS (SELECT 1 FROM patient_qarib_evenement WHERE id = c1) THEN RAISE EXCEPTION '217 : ligne de plus de 6 ans civils non purgée'; END IF;
    IF NOT EXISTS (SELECT 1 FROM patient_qarib_evenement WHERE id = c2) OR NOT EXISTS (SELECT 1 FROM patient_qarib_evenement WHERE id = c3) THEN
        RAISE EXCEPTION '217 : ligne encore dans les 6 ans civils purgée'; END IF;
    IF NOT EXISTS (SELECT 1 FROM patient_qarib_evenement WHERE id = id1) THEN RAISE EXCEPTION '217 : ligne récente purgée'; END IF;
    -- Le réglage de purge est refermé après la purge
    BEGIN DELETE FROM patient_qarib_evenement WHERE id = c2; RAISE EXCEPTION '217 : suppression directe acceptée après purge';
    EXCEPTION WHEN SQLSTATE 'P0001' THEN NULL; END;

    -- Reprise : rejouer ne duplique rien
    SELECT count(*) INTO n1 FROM patient_qarib_evenement;
    SELECT count(*) INTO n2 FROM patient_qarib_evenement WHERE origine = 'reprise';
    IF EXISTS (SELECT 1 FROM patient_qarib_evenement WHERE origine = 'reprise' AND (source_table IS NULL OR source_id IS NULL)) THEN RAISE EXCEPTION '217 : reprise sans source'; END IF;

    IF NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'patient_qarib_evenement' AND sens = 'jamais')
       OR NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'patient_qarib_sel' AND sens = 'jamais') THEN
        RAISE EXCEPTION '217 : tables à classer « jamais » dans sync_table'; END IF;
    RAISE NOTICE 'Tests 217 : OK (événements repris présents : %)', n2;
END $t$;

-- Reprise sur des sources d'essai : sources inchangées, annulations avec et sans auteur, rejeu sans doublon
DO $r$
DECLARE
    u bigint;
BEGIN
    SELECT id INTO u FROM utilisateur ORDER BY id LIMIT 1;
    -- Les événements « direct » des tests précédents empêcheraient la reprise (elle ne se fait qu'au premier passage) : retirés ici (transaction annulée)
    ALTER TABLE patient_qarib_evenement DISABLE TRIGGER trg_patient_qarib_evenement_ajout_seul;
    DELETE FROM patient_qarib_evenement WHERE origine = 'direct';
    ALTER TABLE patient_qarib_evenement ENABLE TRIGGER trg_patient_qarib_evenement_ajout_seul;
    INSERT INTO patient_refus_reception_locale (dossier_id, utilisateur_id, motif) VALUES ('rep-217-a', u, 'fermeture');
    INSERT INTO patient_ordonnance_ouverture (dossier_id, utilisateur_id, action) VALUES ('rep-217-b', u, 'signalement');
    INSERT INTO patient_stock_reserve (dossier_id, reservation_id, produit_id, quantite, expire_le, etat)
        SELECT 'rep-217-c', 'rres-217-c', p.id, 1, now() + interval '1 day', 'annulee' FROM produit p ORDER BY p.id LIMIT 1;
    INSERT INTO patient_stock_reserve (dossier_id, reservation_id, produit_id, quantite, expire_le, etat)
        SELECT 'rep-217-d', 'rres-217-d', p.id, 1, now() + interval '1 day', 'annulee' FROM produit p ORDER BY p.id LIMIT 1;
    INSERT INTO journal_audit (utilisateur_id, action, table_cible, details) VALUES (u, 'patient_reservation_annulee', 'patient_reservation_locale', '{"reservation":"rres-217-d","suite":"aucune"}');
    INSERT INTO journal_audit (utilisateur_id, action, table_cible, details) VALUES (u, 'patient_reservation_annulee', 'patient_reservation_locale', '{"reservation":"rres-217-e","suite":"aucune"}');
    CREATE TEMP TABLE t217_avant ON COMMIT DROP AS SELECT
        (SELECT count(*) FROM patient_refus_reception_locale) AS refus, (SELECT count(*) FROM patient_stock_reserve) AS stock,
        (SELECT count(*) FROM patient_retrait_local) AS retrait, (SELECT count(*) FROM patient_ordonnance_ouverture) AS ouv,
        (SELECT count(*) FROM patient_ordonnance_locale) AS loc, (SELECT count(*) FROM journal_audit) AS aud;
END $r$;
\ir ../217_qarib_statistiques.sql
DO $r2$
DECLARE a t217_avant%ROWTYPE; n_decl integer; n_sign integer; n_res integer; n_inc integer; n_emp integer; n_jour integer;
BEGIN
    SELECT * INTO a FROM t217_avant;
    IF a.refus <> (SELECT count(*) FROM patient_refus_reception_locale) OR a.stock <> (SELECT count(*) FROM patient_stock_reserve)
       OR a.retrait <> (SELECT count(*) FROM patient_retrait_local) OR a.ouv <> (SELECT count(*) FROM patient_ordonnance_ouverture)
       OR a.loc <> (SELECT count(*) FROM patient_ordonnance_locale) OR a.aud <> (SELECT count(*) FROM journal_audit) THEN
        RAISE EXCEPTION '217 : une table source a été modifiée par la reprise'; END IF;
    SELECT count(*) INTO n_decl FROM patient_qarib_evenement WHERE origine = 'reprise' AND source_table = 'patient_refus_reception_locale' AND evenement = 'declinee' AND motif = 'fermeture';
    SELECT count(*) INTO n_sign FROM patient_qarib_evenement WHERE origine = 'reprise' AND source_table = 'patient_ordonnance_ouverture' AND evenement = 'signalee';
    SELECT count(*) INTO n_res FROM patient_qarib_evenement WHERE origine = 'reprise' AND source_table = 'patient_stock_reserve' AND evenement = 'reservee';
    SELECT count(*) INTO n_inc FROM patient_qarib_evenement WHERE origine = 'reprise' AND source_table = 'patient_stock_reserve' AND evenement = 'annulee' AND auteur = 'inconnu';
    SELECT count(*) INTO n_emp FROM patient_qarib_evenement WHERE origine = 'reprise' AND evenement = 'annulee' AND auteur = 'employe';
    SELECT count(*) INTO n_jour FROM patient_qarib_evenement WHERE origine = 'reprise' AND source_table = 'journal_audit';
    IF n_decl < 1 OR n_sign < 1 THEN RAISE EXCEPTION '217 : déclin ou signalement non repris (% / %)', n_decl, n_sign; END IF;
    IF n_res < 2 THEN RAISE EXCEPTION '217 : réservations non reprises (%)', n_res; END IF;
    IF n_inc < 1 THEN RAISE EXCEPTION '217 : annulation sans auteur non reprise avec l''auteur inconnu'; END IF;
    IF n_emp < 2 THEN RAISE EXCEPTION '217 : annulations par un employé non reprises (%)', n_emp; END IF;
    IF n_jour < 1 THEN RAISE EXCEPTION '217 : annulation du journal d''audit sans mise de côté non reprise'; END IF;
    IF EXISTS (SELECT 1 FROM (SELECT source_table, source_id, evenement FROM patient_qarib_evenement WHERE origine = 'reprise' GROUP BY 1, 2, 3 HAVING count(*) > 1) d) THEN
        RAISE EXCEPTION '217 : reprise en double'; END IF;
    RAISE NOTICE 'Tests 217 (reprise) : OK';
END $r2$;

-- Rejeu après une écriture directe : la reprise n'ajoute plus rien (une étape notée en direct ne doit jamais être comptée deux fois)
DO $r3$
DECLARE u bigint;
BEGIN
    SELECT id INTO u FROM utilisateur ORDER BY id LIMIT 1;
    PERFORM patient_qarib_evenement_noter('rep-217-f', NULL, 'recue');
    INSERT INTO patient_refus_reception_locale (dossier_id, utilisateur_id, motif) VALUES ('rep-217-g', u, 'fermeture');
    CREATE TEMP TABLE t217_rejeu ON COMMIT DROP AS SELECT count(*) AS n FROM patient_qarib_evenement;
END $r3$;
\ir ../217_qarib_statistiques.sql
DO $r4$
BEGIN
    IF (SELECT n FROM t217_rejeu) <> (SELECT count(*) FROM patient_qarib_evenement) THEN
        RAISE EXCEPTION '217 : le rejeu a repris des étapes alors que le poste écrit déjà en direct'; END IF;
    RAISE NOTICE 'Tests 217 (rejeu sans double compte) : OK';
END $r4$;
ROLLBACK;
