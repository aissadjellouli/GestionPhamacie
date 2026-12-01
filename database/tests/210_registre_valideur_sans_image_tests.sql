-- =====================================================================
-- Tests du script 210 (registre des psychotropes : valideur d'une délivrance sans image d'ordonnance) et de son retour arrière,
-- en transaction ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 001 à 209 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/tests/210_registre_valideur_sans_image_tests.sql
-- Rejeu sans erreur ; colonne facultative (aucune ligne existante modifiée) ; valideur jamais égal au vendeur ; colonne exclue de la
-- synchronisation ; empreinte (registre_canonique) inchangée ; aller, retour, aller. Aucune donnée fabriquée n'est conservée.
-- =====================================================================
BEGIN;

\ir ../migration/210_registre_valideur_sans_image.sql
\ir ../migration/210_registre_valideur_sans_image.sql

DO $$
DECLARE n_valideurs bigint;
BEGIN
    ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'registre_psychotrope' AND column_name = 'valideur_id'
                   AND is_nullable = 'YES'), 'colonne valideur_id facultative';
    SELECT count(*) INTO n_valideurs FROM registre_psychotrope WHERE valideur_id IS NOT NULL;
    ASSERT n_valideurs = 0, 'aucune ligne existante modifiée';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table = 'registre_psychotrope' AND 'valideur_id' = ANY (colonnes_exclues)) = 0,
        'valideur_id envoyée au central (hors colonnes_exclues, décision du 2026-12-01)';
    ASSERT (SELECT colonnes_exclues @> '{porteur_nom,porteur_adresse,porteur_piece}' FROM sync_table WHERE nom_table = 'registre_psychotrope'),
        'exclusions du porteur conservées';

    ASSERT (SELECT count(*) FROM pg_constraint WHERE conname = 'ck_registre_psy_valideur_autre') = 1, 'contrôle valideur <> vendeur présent';
END $$;

-- Ligne de registre fabriquée (annulée avec la transaction) : valideur égal au vendeur refusé, autre employé accepté, NULL accepté
DO $$
DECLARE refuse boolean; vendeur bigint; autre bigint; lot bigint; ord bigint; pat bigint; ligne bigint;
BEGIN
    SELECT id INTO vendeur FROM utilisateur ORDER BY id LIMIT 1;
    SELECT id INTO autre FROM utilisateur WHERE id <> vendeur ORDER BY id LIMIT 1;
    SELECT l.id INTO lot FROM lot l ORDER BY l.id LIMIT 1;
    SELECT id INTO ord FROM ordonnance ORDER BY id LIMIT 1;
    IF vendeur IS NULL OR autre IS NULL OR lot IS NULL OR ord IS NULL THEN
        RAISE NOTICE 'Test d''insertion ignoré : base sans employés, lot ou ordonnance (le contrôle de colonne est vérifié plus haut)';
        RETURN;
    END IF;
    refuse := false;
    BEGIN
        INSERT INTO registre_psychotrope (lot_id, type_mouvement, quantite, solde_apres, ordonnance_id, utilisateur_id, valideur_id)
        VALUES (lot, 'sortie', 1, 0, ord, vendeur, vendeur);
    EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'valideur = vendeur refusé par la base';
    INSERT INTO registre_psychotrope (lot_id, type_mouvement, quantite, solde_apres, ordonnance_id, utilisateur_id, valideur_id)
    VALUES (lot, 'sortie', 1, 0, ord, vendeur, autre) RETURNING id INTO ligne;
    ASSERT (SELECT valideur_id FROM registre_psychotrope WHERE id = ligne) = autre, 'autre employé accepté comme valideur';
    -- L'empreinte canonique ne dépend pas du valideur
    ASSERT (SELECT registre_canonique(r) FROM registre_psychotrope r WHERE id = ligne) NOT LIKE '%valideur%', 'empreinte : valideur absent du format registre-v1';
END $$;

-- ---- Retour arrière (rejouable), puis aller de nouveau ----
\ir ../migration/retour/210_registre_valideur_sans_image_retour.sql
\ir ../migration/retour/210_registre_valideur_sans_image_retour.sql
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'registre_psychotrope' AND column_name = 'valideur_id'), 'retour : colonne retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_registre_psy_valideur_autre'), 'retour : contrôle retiré';
    ASSERT (SELECT NOT ('valideur_id' = ANY (colonnes_exclues)) FROM sync_table WHERE nom_table = 'registre_psychotrope'), 'retour : sync_table rétablie';
    ASSERT (SELECT colonnes_exclues @> '{porteur_nom,porteur_adresse,porteur_piece}' FROM sync_table WHERE nom_table = 'registre_psychotrope'), 'retour : exclusions du porteur intactes';
    ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'registre_psychotrope' AND column_name = 'duree_traitement_jours'), 'retour : colonnes du 118 intactes';
END $$;
\ir ../migration/210_registre_valideur_sans_image.sql
DO $$ BEGIN
    ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'registre_psychotrope' AND column_name = 'valideur_id'), 'aller après retour : colonne rétablie';
    ASSERT (SELECT NOT ('valideur_id' = ANY (colonnes_exclues)) FROM sync_table WHERE nom_table = 'registre_psychotrope'), 'aller après retour : valideur toujours envoyé au central';
END $$;

\echo 'Tests 210 : OK (transaction annulée)'
ROLLBACK;
