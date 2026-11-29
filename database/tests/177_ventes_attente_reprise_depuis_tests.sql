-- =====================================================================
-- Tests du script 177 (ventes en attente : heure de la reprise) et de son retour arrière, en transaction ANNULÉE, depuis la racine du
-- dépôt, après 176 :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/177_ventes_attente_reprise_depuis_tests.sql
-- Colonne reprise_depuis présente ; vente réservée avant 177 : heure approchée (fin de réservation moins 15 min) ; vente non reprise :
-- vide ; rejeu sans erreur ; aller, retour, aller.
-- =====================================================================
BEGIN;

\ir ../migration/retour/177_ventes_attente_reprise_depuis_retour.sql
INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu, reprise_poste, reprise_jusqua)
SELECT 'POSTE-TEST-177', id, 'Essai 177 reprise', 1, 10, '{}'::jsonb, 'POSTE-TEST-177-B', timestamptz '2026-11-29 10:15:00+01'
FROM utilisateur ORDER BY id LIMIT 1;
INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu)
SELECT 'POSTE-TEST-177', id, 'Essai 177 libre', 1, 10, '{}'::jsonb FROM utilisateur ORDER BY id LIMIT 1;

\ir ../migration/177_ventes_attente_reprise_depuis.sql
\ir ../migration/177_ventes_attente_reprise_depuis.sql

SELECT count(*) = 1 AS ok FROM information_schema.columns WHERE table_name = 'panier_attente' AND column_name = 'reprise_depuis' \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'colonne reprise_depuis attendue sur panier_attente'; END $$;
\endif
SELECT reprise_depuis = timestamptz '2026-11-29 10:00:00+01' AS ok FROM panier_attente WHERE libelle = 'Essai 177 reprise' \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'vente réservée : heure de reprise = fin de réservation moins 15 minutes'; END $$;
\endif
SELECT reprise_depuis IS NULL AS ok FROM panier_attente WHERE libelle = 'Essai 177 libre' \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'vente non reprise : heure de reprise vide'; END $$;
\endif

-- Retour arrière : colonne retirée (rejouable), puis aller de nouveau
\ir ../migration/retour/177_ventes_attente_reprise_depuis_retour.sql
\ir ../migration/retour/177_ventes_attente_reprise_depuis_retour.sql
SELECT count(*) = 0 AS ok FROM information_schema.columns WHERE table_name = 'panier_attente' AND column_name = 'reprise_depuis' \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour doit retirer reprise_depuis'; END $$;
\endif
\ir ../migration/177_ventes_attente_reprise_depuis.sql
SELECT count(*) = 1 AS ok FROM information_schema.columns WHERE table_name = 'panier_attente' AND column_name = 'reprise_depuis' \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour : colonne attendue'; END $$;
\endif

\echo 'Tests 177 : OK (transaction annulée)'
ROLLBACK;
