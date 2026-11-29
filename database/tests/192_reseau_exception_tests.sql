-- =====================================================================
-- Tests du script 192 (réseau d'officines : exceptions de réglage par réseau) et de son retour arrière, en transaction ANNULÉE,
-- depuis la racine du dépôt, après 190 :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/192_reseau_exception_tests.sql
-- Rejeu sans erreur ; table vide au départ ; contraintes (clé du réseau, bornes, ligne sans aucune valeur) ; valeurs vides acceptées
-- (comme la catégorie) ; table classée montante avec sa clé et son déclencheur ; suppression = retour au réglage de la catégorie ;
-- le réglage de la catégorie (reseau_adhesion) n'est jamais touché ; aller, retour, aller.
-- =====================================================================
BEGIN;

\ir ../migration/192_reseau_exception.sql
\ir ../migration/192_reseau_exception.sql

SELECT count(*) = 0 AS ok FROM reseau_exception \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aucune exception au départ : tous les réseaux suivent leur catégorie'; END $$;
\endif

-- Contraintes : clé du réseau, bornes, ligne sans aucune valeur
DO $$
BEGIN
    BEGIN INSERT INTO reseau_exception (reseau, actif) VALUES ('groupe', true);
          RAISE EXCEPTION 'le groupe du titulaire n''a pas d''exception'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO reseau_exception (reseau, actif) VALUES ('defaut:pays', true);
          RAISE EXCEPTION 'niveau inconnu accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO reseau_exception (reseau, actif) VALUES ('entraide:pas-un-identifiant', true);
          RAISE EXCEPTION 'identifiant de réseau d''entraide invalide accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO reseau_exception (reseau, plafond_boites) VALUES ('defaut:wilaya', 21);
          RAISE EXCEPTION 'plafond de 21 accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO reseau_exception (reseau, plafond_boites) VALUES ('defaut:wilaya', 0);
          RAISE EXCEPTION 'plafond de 0 accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO reseau_exception (reseau, reserve_boites) VALUES ('defaut:wilaya', 1000);
          RAISE EXCEPTION 'réserve de 1000 acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO reseau_exception (reseau, recherches_jour) VALUES ('defaut:wilaya', 501);
          RAISE EXCEPTION '501 recherches par jour acceptées'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO reseau_exception (reseau) VALUES ('defaut:wilaya');
          RAISE EXCEPTION 'exception sans aucune valeur acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO reseau_exception (reseau, actif, modifie_par) VALUES ('defaut:wilaya', true, -1);
          RAISE EXCEPTION 'auteur inconnu accepté'; EXCEPTION WHEN foreign_key_violation THEN NULL; END;
END $$;

-- Exceptions valides : une valeur seule (le reste suit la catégorie) ; la catégorie n'est pas modifiée
SELECT string_agg(cercle || ':' || actif::text || ':' || coalesce(plafond_boites::text, '-'), ',' ORDER BY cercle) AS avant FROM reseau_adhesion \gset
INSERT INTO reseau_exception (reseau, actif) VALUES ('defaut:commune', true);
INSERT INTO reseau_exception (reseau, plafond_boites, reserve_boites, recherches_jour, exclure_psychotropes, exclure_sensibles)
VALUES ('entraide:123e4567-e89b-42d3-a456-426614174000', 3, 0, 10, false, false);
SELECT count(*) = 2 AND count(*) FILTER (WHERE plafond_boites IS NULL AND reserve_boites IS NULL AND recherches_jour IS NULL
                                           AND exclure_psychotropes IS NULL AND exclure_sensibles IS NULL AND reseau = 'defaut:commune') = 1 AS ok
FROM reseau_exception \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'deux exceptions attendues, la première ne réglant que « actif »'; END $$;
\endif
SELECT string_agg(cercle || ':' || actif::text || ':' || coalesce(plafond_boites::text, '-'), ',' ORDER BY cercle) = :'avant' AS ok FROM reseau_adhesion \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le réglage de la catégorie ne doit pas changer'; END $$;
\endif

-- Retour au réglage de la catégorie : la ligne est supprimée
DELETE FROM reseau_exception WHERE reseau = 'defaut:commune';
SELECT count(*) = 1 AS ok FROM reseau_exception \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'la suppression doit rendre le réseau à sa catégorie'; END $$;
\endif

-- Synchronisation : table montante, clé « reseau », colonne du code officine ; déclencheur posé quand la synchronisation est activée
-- (activée le temps de la transaction : les déclencheurs ne sont posés que sur une base qui synchronise)
UPDATE sync_parametre SET active = true WHERE id = 1;
DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
SELECT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'reseau_exception' AND sens = 'montante' AND cle_colonnes = '{reseau}')
   AND EXISTS (SELECT 1 FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid WHERE c.relname = 'reseau_exception' AND NOT t.tgisinternal)
   AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'reseau_exception' AND column_name = 'officine_id' AND data_type = 'uuid') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'reseau_exception doit être montante (clé reseau) avec son déclencheur de synchronisation et officine_id'; END $$;
\endif

-- Retour arrière (rejouable), puis aller de nouveau
\ir ../migration/retour/192_reseau_exception_retour.sql
\ir ../migration/retour/192_reseau_exception_retour.sql
SELECT NOT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_name = 'reseau_exception')
   AND NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'reseau_exception')
   AND EXISTS (SELECT 1 FROM information_schema.tables WHERE table_name = 'reseau_adhesion') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour doit retirer la table et son classement, sans toucher reseau_adhesion'; END $$;
\endif
\ir ../migration/192_reseau_exception.sql
SELECT count(*) = 0 AS ok FROM reseau_exception \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour : table vide attendue'; END $$;
\endif

\echo 'Tests 192 : OK (transaction annulée)'
ROLLBACK;
