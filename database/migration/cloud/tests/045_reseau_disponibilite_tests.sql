-- =====================================================================
-- Tests du script 045 (réseau d'officines : résumé du stock partageable), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/045_reseau_disponibilite_tests.sql
-- Clé commune (n° d'enregistrement normalisé, sinon code-barres, sinon rien) ; somme des lots utilisables par clé (bloqués, périmés,
-- vides, absents, produits inactifs ou bloqués à la vente exclus) ; plusieurs produits locaux sous une même clé ; recalcul à chaque
-- lot et produit reçus ; changement de clé ; psychotrope, sensible, stock minimum ; cloisonnement : aucun droit pour l'API, les écrans
-- ni PUBLIC, recalcul refusé pour une autre officine que celle posée.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT cloud_reseau_cle(' 12/a 345 ', '0123') = 'N:12A345', 'n° d''enregistrement normalisé, prioritaire';
    ASSERT cloud_reseau_cle(NULL, ' 613-0001 ') = 'C:6130001', 'code-barres sinon';
    ASSERT cloud_reseau_cle('  ', NULL) IS NULL, 'ni l''un ni l''autre : non partagé';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'reseau_disponibilite', 'SELECT'), 'aucune lecture directe pour l''API';
    ASSERT NOT has_table_privilege('public', 'reseau_disponibilite', 'SELECT'), 'aucune lecture pour PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_recalculer_cle(uuid, text)', 'EXECUTE'), 'recalcul interne';
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN
        ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_disponibilite', 'SELECT'), 'aucune lecture pour les écrans';
    END IF;
END $$;

INSERT INTO officine (id, libelle) VALUES ('11111111-0000-0000-0000-000000000451', 'Essai 0451'), ('11111111-0000-0000-0000-000000000452', 'Essai 0452');

-- Officine A : deux produits locaux sous la même clé (même n° d'enregistrement), un produit au code-barres seul, un sans clé
DO $$ BEGIN PERFORM set_config('app.officine_id', '11111111-0000-0000-0000-000000000451', true); END $$;
INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement, code_barre, actif, bloque_vente, liste_psychotrope, sensible, stock_minimum) VALUES
    ('11111111-0000-0000-0000-000000000451', 1, 1, 1, '12/A345', NULL, true, false, NULL, false, 3),
    ('11111111-0000-0000-0000-000000000451', 2, 1, 2, '12 a 345', '6130001', true, false, 'II', false, 1),
    ('11111111-0000-0000-0000-000000000451', 3, 1, 3, NULL, '6130009', true, false, NULL, true, NULL),
    ('11111111-0000-0000-0000-000000000451', 4, 1, 4, NULL, NULL, true, false, NULL, false, NULL);
INSERT INTO lot (officine_id, id, sync_epoque, sync_numero, produit_id, quantite_disponible, bloque, date_peremption) VALUES
    ('11111111-0000-0000-0000-000000000451', 10, 1, 10, 1, 4, false, current_date + 200),
    ('11111111-0000-0000-0000-000000000451', 11, 1, 11, 2, 6, false, current_date + 30),
    ('11111111-0000-0000-0000-000000000451', 12, 1, 12, 1, 9, true, current_date + 300),      -- bloqué
    ('11111111-0000-0000-0000-000000000451', 13, 1, 13, 1, 7, false, current_date - 1),       -- périmé
    ('11111111-0000-0000-0000-000000000451', 14, 1, 14, 1, 0, false, current_date + 90),      -- vide
    ('11111111-0000-0000-0000-000000000451', 15, 1, 15, 3, 2, false, NULL),
    ('11111111-0000-0000-0000-000000000451', 16, 1, 16, 4, 5, false, current_date + 90);      -- produit sans clé

DO $$
DECLARE d reseau_disponibilite;
BEGIN
    SELECT * INTO d FROM reseau_disponibilite WHERE officine_id = '11111111-0000-0000-0000-000000000451' AND cle = 'N:12A345';
    ASSERT d.quantite = 10 AND d.peremption_proche = current_date + 30 AND d.stock_minimum = 3 AND d.psychotrope AND NOT d.sensible,
        'deux produits sous une clé : 4 + 6 boîtes utilisables, péremption la plus proche, stock minimum, psychotrope';
    SELECT * INTO d FROM reseau_disponibilite WHERE officine_id = '11111111-0000-0000-0000-000000000451' AND cle = 'C:6130009';
    ASSERT d.quantite = 2 AND d.sensible AND d.peremption_proche IS NULL, 'code-barres seul, sensible, sans péremption';
    ASSERT (SELECT count(*) FROM reseau_disponibilite WHERE officine_id = '11111111-0000-0000-0000-000000000451') = 2, 'produit sans clé jamais partagé';
END $$;

-- Recalcul à chaque lot reçu : vente (quantité), blocage, lot absent au chargement complet, suppression
UPDATE lot SET quantite_disponible = 1 WHERE officine_id = '11111111-0000-0000-0000-000000000451' AND id = 11;
DO $$ BEGIN ASSERT (SELECT quantite FROM reseau_disponibilite WHERE cle = 'N:12A345' AND officine_id = '11111111-0000-0000-0000-000000000451') = 5, 'vente prise en compte'; END $$;
UPDATE lot SET bloque = true WHERE officine_id = '11111111-0000-0000-0000-000000000451' AND id = 10;
UPDATE lot SET sync_absente_le = now() WHERE officine_id = '11111111-0000-0000-0000-000000000451' AND id = 11;
DO $$ BEGIN ASSERT NOT EXISTS (SELECT 1 FROM reseau_disponibilite WHERE cle = 'N:12A345' AND officine_id = '11111111-0000-0000-0000-000000000451'), 'plus rien d''utilisable : ligne retirée'; END $$;
DELETE FROM lot WHERE officine_id = '11111111-0000-0000-0000-000000000451' AND id = 15;
DO $$ BEGIN ASSERT NOT EXISTS (SELECT 1 FROM reseau_disponibilite WHERE cle = 'C:6130009'), 'lot supprimé : ligne retirée'; END $$;

-- Produit reçu après ses lots, puis changement de clé, puis produit bloqué à la vente
INSERT INTO lot (officine_id, id, sync_epoque, sync_numero, produit_id, quantite_disponible, bloque, date_peremption) VALUES
    ('11111111-0000-0000-0000-000000000451', 20, 1, 20, 5, 3, false, current_date + 60);
INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement, code_barre, actif, bloque_vente) VALUES
    ('11111111-0000-0000-0000-000000000451', 5, 1, 21, 'X1', NULL, true, false);
DO $$ BEGIN ASSERT (SELECT quantite FROM reseau_disponibilite WHERE cle = 'N:X1') = 3, 'produit arrivé après ses lots'; END $$;
UPDATE produit SET num_enregistrement = 'X2' WHERE officine_id = '11111111-0000-0000-0000-000000000451' AND id = 5;
DO $$ BEGIN ASSERT NOT EXISTS (SELECT 1 FROM reseau_disponibilite WHERE cle = 'N:X1') AND (SELECT quantite FROM reseau_disponibilite WHERE cle = 'N:X2') = 3, 'clé changée'; END $$;
UPDATE produit SET bloque_vente = true WHERE officine_id = '11111111-0000-0000-0000-000000000451' AND id = 5;
DO $$ BEGIN ASSERT NOT EXISTS (SELECT 1 FROM reseau_disponibilite WHERE cle = 'N:X2'), 'produit bloqué à la vente : non partagé'; END $$;

-- Officine B : même clé, comptée à part ; recalcul refusé pour une autre officine que celle posée
DO $$ BEGIN PERFORM set_config('app.officine_id', '11111111-0000-0000-0000-000000000452', true); END $$;
INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement, actif, bloque_vente) VALUES
    ('11111111-0000-0000-0000-000000000452', 1, 1, 1, '12/A345', true, false);
INSERT INTO lot (officine_id, id, sync_epoque, sync_numero, produit_id, quantite_disponible, bloque, date_peremption) VALUES
    ('11111111-0000-0000-0000-000000000452', 1, 1, 2, 1, 8, false, current_date + 100);
DO $$
DECLARE refuse boolean := false;
BEGIN
    ASSERT (SELECT quantite FROM reseau_disponibilite WHERE officine_id = '11111111-0000-0000-0000-000000000452' AND cle = 'N:12A345') = 8, 'officine B comptée à part';
    BEGIN PERFORM cloud_reseau_recalculer_cle('11111111-0000-0000-0000-000000000451', 'N:12A345');
    EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'recalcul pour une autre officine que celle posée refusé';
END $$;

\echo 'Tests 045 : tous réussis (transaction annulée)'
ROLLBACK;
