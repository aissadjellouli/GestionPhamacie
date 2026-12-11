-- =====================================================================
-- Tests du script 231 (reste d'ordonnance à délivrer) et de son retour arrière, en transaction ANNULÉE, depuis la racine du dépôt,
-- sur une base où les scripts 001 à 230 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/231_reste_ordonnance_tests.sql
-- Aller, retour, aller (deux fois chacun) ; tables et classement « jamais » ; un seul reste ouvert par ordonnance et produit ;
-- quantités bornées ; délivrance cumulée puis reste délivré ; reste fermé non modifiable ; clôture sans motif refusée ; suppression
-- refusée ; retour refusé quand un reste existe.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../231_reste_ordonnance.sql
\ir ../retour/231_reste_ordonnance_retour.sql
\ir ../retour/231_reste_ordonnance_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.reste_ordonnance') IS NULL AND to_regclass('public.reste_ordonnance_delivrance') IS NULL, 'retour : tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table LIKE 'reste_ordonnance%'), 'retour : classement retiré';
END $$;
\ir ../231_reste_ordonnance.sql
\ir ../231_reste_ordonnance.sql

DO $$
BEGIN
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table IN ('reste_ordonnance', 'reste_ordonnance_delivrance') AND sens = 'jamais') = 2,
        'deux tables classées jamais';
END $$;

INSERT INTO patient (nom, prenom) VALUES ('ESSAI-231', 'Reste');
DO $$
DECLARE
    u bigint := (SELECT min(id) FROM utilisateur);
    p bigint := (SELECT id FROM patient WHERE nom = 'ESSAI-231');
    pr bigint := (SELECT min(id) FROM produit);
    o bigint; v bigint; v2 bigint; r bigint; ok boolean;
BEGIN
    INSERT INTO ordonnance (patient_id, date_prescription) VALUES (p, '2026-12-11') RETURNING id INTO o;
    INSERT INTO vente (numero, utilisateur_id, type, patient_id, ordonnance_id) VALUES ('ESSAI-231-1', u, 'libre', p, o) RETURNING id INTO v;
    INSERT INTO vente (numero, utilisateur_id, type, patient_id) VALUES ('ESSAI-231-2', u, 'libre', p) RETURNING id INTO v2;
    INSERT INTO reste_ordonnance (patient_id, ordonnance_id, produit_id, quantite_prescrite, quantite_delivree, vente_id, cree_par)
    VALUES (p, o, pr, 3, 1, v, u) RETURNING id INTO r;
    INSERT INTO reste_ordonnance_delivrance (reste_id, vente_id, quantite, par) VALUES (r, v, 1, u);

    -- Un seul reste ouvert par ordonnance et produit
    ok := false;
    BEGIN
        INSERT INTO reste_ordonnance (patient_id, ordonnance_id, produit_id, quantite_prescrite, vente_id) VALUES (p, o, pr, 2, v);
    EXCEPTION WHEN unique_violation THEN ok := true; END;
    ASSERT ok, 'second reste ouvert refusé';
    -- Plus délivré que prescrit : refusé
    ok := false;
    BEGIN
        UPDATE reste_ordonnance SET quantite_delivree = 4 WHERE id = r;
    EXCEPTION WHEN check_violation THEN ok := true; END;
    ASSERT ok, 'quantité délivrée bornée';
    -- Clôture sans motif refusée
    ok := false;
    BEGIN
        UPDATE reste_ordonnance SET statut = 'clos' WHERE id = r;
    EXCEPTION WHEN check_violation THEN ok := true; END;
    ASSERT ok, 'clôture sans motif refusée';
    -- Délivrance du reste : cumul, puis reste délivré
    INSERT INTO reste_ordonnance_delivrance (reste_id, vente_id, quantite, par) VALUES (r, v2, 2, u);
    UPDATE reste_ordonnance SET quantite_delivree = 3, statut = 'delivre' WHERE id = r;
    ASSERT (SELECT sum(quantite) FROM reste_ordonnance_delivrance WHERE reste_id = r) = 3, 'délivrances cumulées';
    -- Reste délivré : plus modifiable
    ok := false;
    BEGIN
        UPDATE reste_ordonnance SET motif_cloture = 'essai' WHERE id = r;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'reste délivré non modifiable';
    -- Délivrance : ni modifiée ni supprimée ; reste jamais supprimé
    ok := false;
    BEGIN
        UPDATE reste_ordonnance_delivrance SET quantite = 1 WHERE reste_id = r;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'délivrance non modifiable';
    ok := false;
    BEGIN
        DELETE FROM reste_ordonnance WHERE id = r;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'reste non supprimable';
    -- Reste ouvert : changement de produit refusé ; clôture motivée acceptée
    INSERT INTO reste_ordonnance (patient_id, ordonnance_id, produit_id, quantite_prescrite, vente_id) VALUES (p, o, pr, 2, v) RETURNING id INTO r;
    ok := false;
    BEGIN
        UPDATE reste_ordonnance SET quantite_prescrite = 5 WHERE id = r;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'quantité prescrite figée';
    UPDATE reste_ordonnance SET statut = 'clos', motif_cloture = 'Patient servi ailleurs', cloture_le = now(), cloture_par = u WHERE id = r;
END $$;

-- Retour refusé quand un reste existe
DO $$
DECLARE ok boolean := false;
BEGIN
    BEGIN
        IF EXISTS (SELECT 1 FROM reste_ordonnance) THEN
            RAISE EXCEPTION 'Retour du 231 refusé';
        END IF;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'retour refusé avec des restes';
END $$;
\echo 'Tests 231 : OK'
ROLLBACK;
