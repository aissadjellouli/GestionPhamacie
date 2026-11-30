-- =====================================================================
-- Tests du script 201 (clés d'idempotence du règlement de dette et de la mise en attente) et de son retour arrière, en transaction
-- ANNULÉE, depuis la racine du dépôt, sur une base JETABLE (jamais sur une base de travail) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/201_cles_idempotence_dette_attente_tests.sql
-- =====================================================================
BEGIN;

-- Aller, retour, aller
\ir ../migration/201_cles_idempotence_dette_attente.sql
\ir ../migration/retour/201_cles_idempotence_dette_attente_retour.sql
\ir ../migration/retour/201_cles_idempotence_dette_attente_retour.sql
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name IN ('paiement', 'panier_attente') AND column_name = 'cle_idempotence'),
        'retour : colonnes retirées';
    ASSERT (SELECT colonnes_exclues FROM sync_table WHERE nom_table = 'paiement') = '{}', 'retour : colonnes exclues de paiement remises';
END $$;
\ir ../migration/201_cles_idempotence_dette_attente.sql
\ir ../migration/201_cles_idempotence_dette_attente.sql

DO $$ BEGIN
    ASSERT (SELECT colonnes_exclues FROM sync_table WHERE nom_table = 'paiement') = '{cle_idempotence}', 'clé jamais envoyée au central';
    ASSERT (SELECT indexdef FROM pg_indexes WHERE indexname = 'ux_paiement_cle_idempotence') LIKE '%UNIQUE%WHERE (cle_idempotence IS NOT NULL)%', 'index unique partiel (paiement)';
    ASSERT (SELECT indexdef FROM pg_indexes WHERE indexname = 'ux_panier_attente_cle_idempotence') LIKE '%UNIQUE%WHERE (cle_idempotence IS NOT NULL)%', 'index unique partiel (attente)';
END $$;

-- Deux ventes en attente sans clé : permises ; même clé deux fois : refusée
INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu)
SELECT 'ESSAI201', min(id), 'Essai 201', 1, 10, '{}'::jsonb FROM utilisateur;
INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu)
SELECT 'ESSAI201', min(id), 'Essai 201', 1, 10, '{}'::jsonb FROM utilisateur;
INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu, cle_idempotence)
SELECT 'ESSAI201', min(id), 'Essai 201 clé', 1, 10, '{}'::jsonb, '00000000-0000-0000-0000-000000000201' FROM utilisateur;
DO $$
BEGIN
    INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu, cle_idempotence)
    SELECT 'ESSAI201', min(id), 'Essai 201 clé', 1, 10, '{}'::jsonb, '00000000-0000-0000-0000-000000000201' FROM utilisateur;
    RAISE EXCEPTION 'même clé acceptée deux fois';
EXCEPTION WHEN unique_violation THEN
    NULL;
END $$;

ROLLBACK;
\echo '201 : tous réussis'
