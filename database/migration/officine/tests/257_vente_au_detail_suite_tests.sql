-- =====================================================================
-- Tests du script 257 (vente au détail, suite) et de son retour, en transaction ANNULÉE, depuis la racine du dépôt, sur une base où
-- les scripts 001 à 256 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/257_vente_au_detail_suite_tests.sql
-- Aller, aller ; droit du titulaire ; colonnes et contraintes ; boîtes équivalentes ; contrôle de traçabilité ; sérialisation ;
-- retour, retour, aller.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../257_vente_au_detail_suite.sql
\ir ../257_vente_au_detail_suite.sql

DO $$
DECLARE v_ok boolean;
BEGIN
    ASSERT EXISTS (SELECT 1 FROM permission WHERE code = 'catalogue.vente_detail' AND sensible), 'droit créé, sensible';
    ASSERT (SELECT array_agg(r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'catalogue.vente_detail') = ARRAY['titulaire'], 'donné au titulaire seul';
    ASSERT (SELECT count(*) FROM information_schema.columns WHERE table_name = 'ligne_inventaire'
            AND column_name IN ('compte_unites', 'theorique_unites', 'ecart_unites', 'valeur_ecart_unites')) = 4, 'colonnes de l''inventaire';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'mouvement_detail_type_check') ~ 'perime',
        'type « perime » des mouvements d''unités';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'boite_statut_check') ~ 'entamee', 'statut « entamee »';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'boite_statut_check') ~ 'perdue', 'les autres statuts restent';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'boite_evenement_type_check') ~ 'vente_detail',
        'événement « vente_detail »';
    ASSERT boites_vendues(7, 30) BETWEEN 0.233 AND 0.234, '7 unités d''une boîte de 30';
    ASSERT boites_vendues(3, NULL) = 3, 'ligne à la boîte inchangée';
    ASSERT pg_get_functiondef('verifier_tracabilite_vente'::regproc) ~ 'unites_par_boite IS NULL', 'traçabilité : lignes au détail exclues';
    ASSERT pg_get_functiondef('mettre_en_file_serialisation'::regproc) ~ 'entamee', 'sérialisation : boîte épuisée déclarée';
    ASSERT (SELECT count(*) FROM v_etat_stock) >= 0, 'vue du stock lisible';
    BEGIN
        UPDATE boite SET statut = 'entamee', unites_par_boite = 10, unites_restantes = 0 WHERE id = (SELECT min(id) FROM boite);
        v_ok := NOT FOUND;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'boîte entamée vide refusée';
    BEGIN
        UPDATE boite SET unites_par_boite = 10, unites_restantes = 11 WHERE id = (SELECT min(id) FROM boite);
        v_ok := NOT FOUND;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'plus d''unités restantes que la contenance refusé';
    BEGIN
        UPDATE ligne_inventaire SET compte_unites = -1 WHERE id = (SELECT min(id) FROM ligne_inventaire);
        v_ok := NOT FOUND;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'unités comptées négatives refusées';
END $$;

\ir ../retour/257_vente_au_detail_suite_retour.sql
\ir ../retour/257_vente_au_detail_suite_retour.sql

DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM role_permission WHERE permission_code = 'catalogue.vente_detail'), 'droit retiré des rôles';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'boite' AND column_name = 'unites_restantes'), 'colonne retirée';
    ASSERT to_regprocedure('boites_vendues(integer, integer)') IS NULL, 'fonction retirée';
    ASSERT pg_get_functiondef('verifier_tracabilite_vente'::regproc) !~ 'unites_par_boite', 'traçabilité d''avant';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'boite_statut_check') !~ 'entamee', 'statuts d''avant';
END $$;

\ir ../257_vente_au_detail_suite.sql

DO $$
BEGIN
    ASSERT to_regprocedure('boites_vendues(integer, integer)') IS NOT NULL, 'aller après retour';
    RAISE NOTICE 'Tests 257 : OK';
END $$;

ROLLBACK;
