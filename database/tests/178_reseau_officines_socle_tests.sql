-- =====================================================================
-- Tests du script 178 (réseau d'officines, socle) et de son retour arrière, en transaction ANNULÉE, depuis la racine du dépôt,
-- après 177 :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/178_reseau_officines_socle_tests.sql
-- Rejeu sans erreur ; trois cercles inactifs, groupe sans restriction, réseaux d'entraide et zone en oui/non avec contrôles ; contraintes
-- (niveau, plafond, coordonnées) ; table classée montante avec son déclencheur ; droit du titulaire ; aller, retour, aller.
-- =====================================================================
BEGIN;

\ir ../migration/178_reseau_officines_socle.sql
\ir ../migration/178_reseau_officines_socle.sql

SELECT count(*) = 3 AND bool_and(NOT actif) AS ok FROM reseau_adhesion \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'trois cercles inactifs attendus'; END $$;
\endif
SELECT niveau = 'quantite' AND NOT exclure_psychotropes AND plafond_boites IS NULL AND reserve_boites = 0 AND recherches_jour IS NULL AS ok
FROM reseau_adhesion WHERE cercle = 'groupe' \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'groupe du titulaire : aucune restriction par défaut'; END $$;
\endif
SELECT bool_and(niveau = 'oui_non' AND exclure_psychotropes AND exclure_sensibles AND plafond_boites = 5 AND reserve_boites IS NULL
                AND recherches_jour = 50) AS ok
FROM reseau_adhesion WHERE cercle IN ('sous_reseaux', 'zone') \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'réseaux d'entraide et zone : oui/non, plafond 5, réserve stock minimum, 50 recherches, exclusions'; END $$;
\endif

-- Contraintes : quantité exacte hors groupe, plafond levé hors groupe, plafond hors bornes, coordonnées à moitié
DO $$
BEGIN
    BEGIN UPDATE reseau_adhesion SET niveau = 'quantite' WHERE cercle = 'zone';
          RAISE EXCEPTION 'quantité exacte acceptée hors groupe'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN UPDATE reseau_adhesion SET plafond_boites = NULL WHERE cercle = 'sous_reseaux';
          RAISE EXCEPTION 'plafond levé hors groupe'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN UPDATE reseau_adhesion SET plafond_boites = 21 WHERE cercle = 'groupe';
          RAISE EXCEPTION 'plafond de 21 accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN UPDATE pharmacie SET latitude = 36.7 WHERE id = 1;
          RAISE EXCEPTION 'latitude sans longitude acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN UPDATE pharmacie SET wilaya_code = '99' WHERE id = 1;
          RAISE EXCEPTION 'wilaya inconnue acceptée'; EXCEPTION WHEN foreign_key_violation THEN NULL; END;
END $$;
UPDATE pharmacie SET latitude = 36.752887, longitude = 3.042048, commune = 'Alger-Centre' WHERE id = 1;
UPDATE reseau_adhesion SET plafond_boites = 3, actif = true WHERE cercle = 'groupe';

-- Synchronisation : table montante, déclencheur posé ; droit du titulaire
SELECT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'reseau_adhesion' AND sens = 'montante' AND cle_colonnes = '{cercle}')
   AND EXISTS (SELECT 1 FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid WHERE c.relname = 'reseau_adhesion' AND NOT t.tgisinternal) AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'reseau_adhesion doit être montante avec son déclencheur de synchronisation'; END $$;
\endif
SELECT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id WHERE r.code = 'titulaire' AND rp.permission_code = 'reseau.regler') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'droit reseau.regler attendu pour le titulaire'; END $$;
\endif

-- Retour arrière (rejouable), puis aller de nouveau
\ir ../migration/retour/178_reseau_officines_socle_retour.sql
\ir ../migration/retour/178_reseau_officines_socle_retour.sql
SELECT NOT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_name = 'reseau_adhesion')
   AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'pharmacie' AND column_name IN ('wilaya_code', 'commune', 'latitude', 'longitude'))
   AND NOT EXISTS (SELECT 1 FROM permission WHERE code = 'reseau.regler')
   AND NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'reseau_adhesion') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour doit tout retirer'; END $$;
\endif
\ir ../migration/178_reseau_officines_socle.sql
SELECT count(*) = 3 AS ok FROM reseau_adhesion \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour : trois cercles attendus'; END $$;
\endif

\echo 'Tests 178 : OK (transaction annulée)'
ROLLBACK;
