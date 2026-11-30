-- =====================================================================
-- Tests du script 198 (alertes de péremption : seuls les lots vendables comptent dans l'écoulement) et de son retour arrière, en
-- transaction ANNULÉE, depuis la racine du dépôt, sur une base JETABLE copiée d'une base de travail (une réception existante sert de
-- support aux lots d'essai) :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/198_risque_peremption_lots_vendables_tests.sql
-- La consommation du produit d'essai est fixée à 1 boîte par jour en remplaçant v_consommation dans la transaction (annulée).
-- =====================================================================
BEGIN;

\ir ../migration/198_risque_peremption_lots_vendables.sql
\ir ../migration/198_risque_peremption_lots_vendables.sql

INSERT INTO produit (nom_commercial) VALUES ('ESSAI 198 PEREMPTION') RETURNING id AS produit \gset
SELECT r.id AS reception, r.fournisseur_id AS fournisseur FROM reception r ORDER BY r.id LIMIT 1 \gset
CREATE OR REPLACE VIEW v_consommation AS
SELECT p.id AS produit_id, CASE WHEN p.nom_commercial = 'ESSAI 198 PEREMPTION' THEN 1::numeric ELSE 0::numeric END AS conso_jour FROM produit p;

-- Exemple de la revue : A 30 boîtes périmées hier (non déclarées), B 60 boîtes à 80 jours ; C 20 boîtes bloquées à 10 jours ;
-- D 40 boîtes à 90 jours
INSERT INTO lot (produit_id, numero_lot, date_peremption, quantite_disponible, reception_id, fournisseur_id, bloque) VALUES
    (:produit, 'ESSAI198A', current_date - 1, 30, :reception, :fournisseur, false),
    (:produit, 'ESSAI198B', current_date + 80, 60, :reception, :fournisseur, false),
    (:produit, 'ESSAI198C', current_date + 10, 20, :reception, :fournisseur, true),
    (:produit, 'ESSAI198D', current_date + 90, 40, :reception, :fournisseur, false);
SELECT set_config('essai.produit', :'produit', true) \g /dev/null

DO $$
DECLARE p bigint := current_setting('essai.produit')::bigint;
BEGIN
    ASSERT (SELECT niveau FROM v_risque_peremption WHERE produit_id = p AND numero_lot = 'ESSAI198A') = 'perime', 'lot périmé : ligne « perime » gardée';
    ASSERT (SELECT qte_vendable || '/' || qte_a_risque FROM v_risque_peremption WHERE produit_id = p AND numero_lot = 'ESSAI198B') = '60/0',
        'B s''écoule entièrement : ni le lot périmé A ni le lot bloqué C ne comptent (avant 198 : 30 boîtes à risque)';
    ASSERT NOT EXISTS (SELECT 1 FROM v_risque_peremption WHERE produit_id = p AND numero_lot = 'ESSAI198C'), 'lot bloqué exclu de l''évaluation';
    ASSERT (SELECT qte_vendable || '/' || qte_a_risque FROM v_risque_peremption WHERE produit_id = p AND numero_lot = 'ESSAI198D') = '30/10',
        'D : seules les 60 boîtes vendables de B passent avant (ni A, ni C)';
END $$;

-- Retour : ancien calcul (tous les lots cumulés)
\ir ../migration/retour/198_risque_peremption_lots_vendables_retour.sql
DO $$
DECLARE p bigint := current_setting('essai.produit')::bigint;
BEGIN
    ASSERT (SELECT qte_a_risque FROM v_risque_peremption WHERE produit_id = p AND numero_lot = 'ESSAI198B') = 30, 'retour : ancien calcul (A et C cumulés avant B : 30 boîtes de B annoncées à risque)';
    ASSERT EXISTS (SELECT 1 FROM v_risque_peremption WHERE produit_id = p AND numero_lot = 'ESSAI198C'), 'retour : lot bloqué de nouveau évalué';
END $$;
\ir ../migration/198_risque_peremption_lots_vendables.sql
DO $$
DECLARE p bigint := current_setting('essai.produit')::bigint;
BEGIN
    ASSERT (SELECT qte_a_risque FROM v_risque_peremption WHERE produit_id = p AND numero_lot = 'ESSAI198B') = 0, 'aller après retour';
END $$;

ROLLBACK;
\echo '198 : tous réussis'
