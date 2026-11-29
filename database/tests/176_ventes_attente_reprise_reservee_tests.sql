-- =====================================================================
-- Tests du script 176 (ventes en attente : la reprise réserve la vente au lieu de la supprimer) et de son retour arrière, en transaction
-- ANNULÉE, depuis la racine du dépôt, après 175 :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/176_ventes_attente_reprise_reservee_tests.sql
-- Colonnes reprise_poste et reprise_jusqua présentes (vides pour les ventes existantes) ; rejeu sans erreur ; aller, retour, aller.
-- Réservation : une vente réservée n'est plus visible (reprise_jusqua future), visible de nouveau une fois la réservation passée.
-- =====================================================================
BEGIN;

\ir ../migration/176_ventes_attente_reprise_reservee.sql
\ir ../migration/176_ventes_attente_reprise_reservee.sql

SELECT count(*) = 2 AS ok FROM information_schema.columns
WHERE table_name = 'panier_attente' AND column_name IN ('reprise_poste', 'reprise_jusqua') \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'colonnes reprise_poste et reprise_jusqua attendues sur panier_attente'; END $$;
\endif
-- Ventes existantes : aucune réservée (toutes restent visibles de tous les postes)
SELECT count(*) = 0 AS ok FROM panier_attente WHERE reprise_poste IS NOT NULL OR reprise_jusqua IS NOT NULL \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le script ne doit réserver aucune vente existante'; END $$;
\endif

-- Réservation en cours, puis passée (même condition que l'API : reprise_jusqua IS NULL OR reprise_jusqua < now())
INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu)
SELECT 'POSTE-TEST-176', id, 'Essai 176', 1, 10, '{}'::jsonb FROM utilisateur ORDER BY id LIMIT 1;
UPDATE panier_attente SET reprise_poste = 'POSTE-TEST-176-B', reprise_jusqua = now() + interval '15 minutes' WHERE poste = 'POSTE-TEST-176';
SELECT count(*) = 0 AS ok FROM panier_attente a WHERE a.poste = 'POSTE-TEST-176' AND (a.reprise_jusqua IS NULL OR a.reprise_jusqua < now()) \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'une vente réservée ne doit pas être visible'; END $$;
\endif
UPDATE panier_attente SET reprise_jusqua = now() - interval '1 minute' WHERE poste = 'POSTE-TEST-176';
SELECT count(*) = 1 AS ok FROM panier_attente a WHERE a.poste = 'POSTE-TEST-176' AND (a.reprise_jusqua IS NULL OR a.reprise_jusqua < now()) \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'une réservation passée doit rendre la vente visible'; END $$;
\endif

-- Retour arrière : colonnes retirées (rejouable), puis aller de nouveau
\ir ../migration/retour/176_ventes_attente_reprise_reservee_retour.sql
\ir ../migration/retour/176_ventes_attente_reprise_reservee_retour.sql
SELECT count(*) = 0 AS ok FROM information_schema.columns
WHERE table_name = 'panier_attente' AND column_name IN ('reprise_poste', 'reprise_jusqua') \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour doit retirer reprise_poste et reprise_jusqua'; END $$;
\endif
\ir ../migration/176_ventes_attente_reprise_reservee.sql
SELECT count(*) = 2 AS ok FROM information_schema.columns
WHERE table_name = 'panier_attente' AND column_name IN ('reprise_poste', 'reprise_jusqua') \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour : colonnes attendues'; END $$;
\endif

\echo 'Tests 176 : OK (transaction annulée)'
ROLLBACK;
