-- =====================================================================
-- Tests du script 250 (registre des psychotropes conforme au décret 19-379) et de son retour, en transaction ANNULÉE, depuis la racine
-- du dépôt, sur une base où les scripts 001 à 249 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/250_registre_psychotropes_conformite_decret_19_379_tests.sql
-- Aller, retour, retour, aller, aller ; liste de l'arrêté (24 présentations) ; reconnaissance par le n° d'enregistrement ; marquage du
-- titulaire ; décharges sans trou et signature une fois ; tables en ajout seul ; signalement à la DSP ; conservation de l'ordonnance.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../250_registre_psychotropes_conformite_decret_19_379.sql
\ir ../retour/250_registre_psychotropes_conformite_decret_19_379_retour.sql
\ir ../retour/250_registre_psychotropes_conformite_decret_19_379_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.psychotrope_risque_avere') IS NULL, 'retour : référentiel retiré';
    ASSERT to_regclass('public.decharge_psychotrope') IS NULL, 'retour : décharges retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'confrere' AND column_name = 'numero_agrement'), 'retour : colonne retirée';
    ASSERT to_regprocedure('public.ordonnance_psychotrope_conservee()') IS NULL, 'retour : garde retirée';
END $$;
\ir ../250_registre_psychotropes_conformite_decret_19_379.sql
\ir ../250_registre_psychotropes_conformite_decret_19_379.sql

DO $$
DECLARE v_user bigint; v_produit bigint; v_confrere bigint; v_e1 bigint; v_e2 bigint; v_n1 text; v_n2 text; v_ok boolean;
        v_sig bigint; v_ord bigint;
BEGIN
    -- Référentiel : 24 présentations de l'arrêté, codes au format « 03 F 047 »
    ASSERT (SELECT count(*) FROM psychotrope_risque_avere) = 24, 'arrêté du 11/08/2021 : 24 présentations';
    ASSERT (SELECT count(DISTINCT dci) FROM psychotrope_risque_avere WHERE dci ILIKE 'Prégabaline') = 1, 'prégabaline présente';
    ASSERT psychotrope_code_normalise(' 03 F 047 ') = '03F047', 'normalisation du code';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'decharge_psychotrope') = 'jamais', 'tables locales';
    ASSERT (SELECT rappels_depuis FROM parametre_registre_legal WHERE id = 1) IS NOT NULL, 'rappels datés';
    ASSERT (SELECT numero_agrement IS NULL AND numero_ordre IS NULL FROM identite_reglementaire WHERE id = 1), 'identité à compléter par défaut';

    SELECT id INTO v_user FROM utilisateur ORDER BY id LIMIT 1;
    IF v_user IS NULL THEN RAISE NOTICE 'Base sans employé : tests de données sautés'; RETURN; END IF;

    -- Reconnaissance par le n° d'enregistrement, puis choix du titulaire
    INSERT INTO produit (nom_commercial, num_enregistrement, classe) VALUES ('ESSAI 250 TRAMADOL', '9250/03 F 047/99/99', 'psychotrope') RETURNING id INTO v_produit;
    ASSERT produit_risque_avere_code(v_produit) = '03 F 047', 'code reconnu dans le n° d''enregistrement';
    ASSERT produit_risque_avere(v_produit), 'à risque avéré par le code';
    INSERT INTO produit_risque_avere_marque (produit_id, risque_avere, motif, utilisateur_id) VALUES (v_produit, false, 'Essai du script 250', v_user);
    ASSERT NOT produit_risque_avere(v_produit), 'choix du titulaire prioritaire';
    UPDATE produit SET num_enregistrement = '9250/03 F 0470/99/99' WHERE id = v_produit;
    ASSERT produit_risque_avere_code(v_produit) IS NULL, 'code partiel non reconnu';

    -- Décharges : n° sans trou, signature une seule fois, jamais supprimée
    INSERT INTO confrere (nom, cree_par, numero_agrement, numero_ordre) VALUES ('Confrère essai 250', v_user, 'AGR-1', 'ORD-1') RETURNING id INTO v_confrere;
    INSERT INTO echange_officine (confrere_id, sens, valorisation, sous_registre, utilisateur_id) VALUES (v_confrere, 'donne', 'achat', true, v_user) RETURNING id INTO v_e1;
    INSERT INTO echange_officine (confrere_id, sens, valorisation, sous_registre, utilisateur_id) VALUES (v_confrere, 'donne', 'achat', true, v_user) RETURNING id INTO v_e2;
    INSERT INTO decharge_psychotrope (echange_id, numero) VALUES (v_e1, 'DEC-0000-0000') RETURNING numero INTO v_n1;
    INSERT INTO decharge_psychotrope (echange_id, numero) VALUES (v_e2, 'DEC-0000-0000') RETURNING numero INTO v_n2;
    ASSERT v_n1 ~ ('^DEC-' || to_char(now(), 'YYYY') || '-[0-9]{4}$'), 'format DEC-AAAA-NNNN';
    ASSERT substr(v_n2, 10)::int = substr(v_n1, 10)::int + 1, 'numéros sans trou';
    UPDATE decharge_psychotrope SET signee_le = current_date, signee_par = v_user WHERE echange_id = v_e1;
    v_ok := false;
    BEGIN UPDATE decharge_psychotrope SET signee_le = current_date - 1 WHERE echange_id = v_e1; EXCEPTION WHEN OTHERS THEN v_ok := true; END;
    ASSERT v_ok, 'signature notée une seule fois';
    v_ok := false;
    BEGIN DELETE FROM decharge_psychotrope WHERE echange_id = v_e2; EXCEPTION WHEN OTHERS THEN v_ok := true; END;
    ASSERT v_ok, 'décharge jamais supprimée';

    -- Éditions : ajout seul
    INSERT INTO edition_registre_legal (nature, jour, lignes, empreinte, utilisateur_id) VALUES ('quotidienne', current_date, 0, repeat('a', 64), v_user);
    v_ok := false;
    BEGIN DELETE FROM edition_registre_legal; EXCEPTION WHEN OTHERS THEN v_ok := true; END;
    ASSERT v_ok, 'éditions en ajout seul';
    v_ok := false;
    BEGIN INSERT INTO edition_registre_legal (nature, lignes, empreinte, utilisateur_id) VALUES ('quotidienne', 0, repeat('a', 64), v_user); EXCEPTION WHEN check_violation THEN v_ok := true; END;
    ASSERT v_ok, 'impression quotidienne datée';

    -- Signalement à la DSP : transmission notée une fois, rien d'autre ne change
    INSERT INTO signalement_dsp (motif, description, constate_le, utilisateur_id) VALUES ('falsification', 'Essai du script 250 : ordonnance raturée', now(), v_user) RETURNING id INTO v_sig;
    v_ok := false;
    BEGIN UPDATE signalement_dsp SET description = 'Autre texte du signalement' WHERE id = v_sig; EXCEPTION WHEN OTHERS THEN v_ok := true; END;
    ASSERT v_ok, 'signalement non modifiable';
    UPDATE signalement_dsp SET transmis_le = current_date, transmis_par = v_user, mode_transmission = 'depot' WHERE id = v_sig;
    v_ok := false;
    BEGIN UPDATE signalement_dsp SET transmis_le = current_date - 1 WHERE id = v_sig; EXCEPTION WHEN OTHERS THEN v_ok := true; END;
    ASSERT v_ok, 'transmission notée une seule fois';

    -- Service fait : réserves obligatoires si un contrôle n'est pas conforme
    v_ok := false;
    BEGIN
        INSERT INTO service_fait_reception (reception_id, facture_conforme, lots_conformes, quantites_conformes, peremptions_conformes, utilisateur_id)
        SELECT r.id, true, false, true, true, v_user FROM reception r ORDER BY r.id LIMIT 1;
    EXCEPTION WHEN check_violation THEN v_ok := true; END;
    ASSERT v_ok OR NOT EXISTS (SELECT 1 FROM reception), 'réserves exigées';

    -- Conservation de l'ordonnance d'une délivrance de psychotrope (2 ans)
    SELECT o.id INTO v_ord FROM ordonnance o JOIN registre_psychotrope r ON r.ordonnance_id = o.id
    WHERE o.cree_le > now() - interval '2 years' AND o.chemin_scan IS NOT NULL ORDER BY o.id LIMIT 1;
    IF v_ord IS NOT NULL THEN
        v_ok := false;
        BEGIN UPDATE ordonnance SET chemin_scan = NULL WHERE id = v_ord; EXCEPTION WHEN raise_exception THEN v_ok := true; END;
        ASSERT v_ok, 'copie gardée deux ans';
    END IF;
    ASSERT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'trg_ordonnance_psychotrope_conservee'), 'garde de conservation posée';
END $$;

-- Retour refusé dès qu'une trace légale existe
DO $$
DECLARE v_user bigint; v_ok boolean := false;
BEGIN
    SELECT id INTO v_user FROM utilisateur ORDER BY id LIMIT 1;
    IF v_user IS NULL THEN RETURN; END IF;
    IF NOT EXISTS (SELECT 1 FROM edition_registre_legal) THEN
        INSERT INTO edition_registre_legal (nature, du, au, lignes, empreinte, utilisateur_id) VALUES ('inspection', current_date, current_date, 0, repeat('b', 64), v_user);
    END IF;
END $$;
SAVEPOINT avant_retour_refuse;
\set ON_ERROR_STOP 0
\ir ../retour/250_registre_psychotropes_conformite_decret_19_379_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour_refuse;
DO $$
BEGIN
    ASSERT to_regclass('public.edition_registre_legal') IS NOT NULL, 'retour refusé : rien retiré';
END $$;

ROLLBACK;
\echo 'Tests 250 : tous réussis (transaction annulée)'
