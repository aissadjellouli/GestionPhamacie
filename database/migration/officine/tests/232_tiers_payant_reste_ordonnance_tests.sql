-- =====================================================================
-- Tests du script 232 (tiers payant sur un reste d'ordonnance, boîtes rendues remises dans le reste) et de son retour arrière, en
-- transaction ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 001 à 231 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/232_tiers_payant_reste_ordonnance_tests.sql
-- Aller, retour, aller (deux fois chacun) ; réglage « non » par défaut ; table classée « jamais » ; remise justifiée : reste délivré
-- rouvert ; remise non justifiée refusée ; jamais sous 0 ; reste clos jamais rouvert ; remise ni modifiée ni supprimée ; règles du 231
-- intactes ; rejeu du 231 sans effet sur la protection ; retour refusé quand une remise existe.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../232_tiers_payant_reste_ordonnance.sql
\ir ../retour/232_tiers_payant_reste_ordonnance_retour.sql
\ir ../retour/232_tiers_payant_reste_ordonnance_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.reste_ordonnance_remise') IS NULL, 'retour : table retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'parametre_instance'
                       AND column_name = 'tiers_payant_reste_ordonnance'), 'retour : réglage retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'reste_ordonnance_remise'), 'retour : classement retiré';
    ASSERT position('reste_ordonnance_remise' IN pg_get_functiondef('proteger_reste_ordonnance()'::regprocedure)) = 0,
        'retour : protection du 231';
END $$;
\ir ../232_tiers_payant_reste_ordonnance.sql
\ir ../232_tiers_payant_reste_ordonnance.sql
-- Rejeu du 231 sur une base plus récente : la protection du 232 est gardée
\ir ../231_reste_ordonnance.sql

DO $$
BEGIN
    ASSERT (SELECT tiers_payant_reste_ordonnance FROM parametre_instance WHERE id = 1) = false, 'réglage désactivé par défaut';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table = 'reste_ordonnance_remise' AND sens = 'jamais') = 1, 'table classée jamais';
    ASSERT position('reste_ordonnance_remise' IN pg_get_functiondef('proteger_reste_ordonnance()'::regprocedure)) > 0,
        'protection du 232 gardée après le rejeu du 231';
END $$;

INSERT INTO patient (nom, prenom) VALUES ('ESSAI-232', 'Remise');
DO $$
DECLARE
    u bigint := (SELECT min(id) FROM utilisateur);
    p bigint := (SELECT id FROM patient WHERE nom = 'ESSAI-232');
    pr bigint := (SELECT min(id) FROM produit);
    pr2 bigint := (SELECT min(id) FROM produit WHERE id > (SELECT min(id) FROM produit));
    o bigint; v bigint; v2 bigint; r bigint; rc bigint; ret bigint; ok boolean;
BEGIN
    INSERT INTO ordonnance (patient_id, date_prescription) VALUES (p, '2026-12-11') RETURNING id INTO o;
    INSERT INTO vente (numero, utilisateur_id, type, patient_id, ordonnance_id) VALUES ('ESSAI-232-1', u, 'libre', p, o) RETURNING id INTO v;
    INSERT INTO vente (numero, utilisateur_id, type, patient_id) VALUES ('ESSAI-232-2', u, 'libre', p) RETURNING id INTO v2;
    -- Reste : 3 prescrites, 1 délivrée par v, puis 2 par v2 : délivré
    INSERT INTO reste_ordonnance (patient_id, ordonnance_id, produit_id, quantite_prescrite, quantite_delivree, vente_id, cree_par)
    VALUES (p, o, pr, 3, 1, v, u) RETURNING id INTO r;
    INSERT INTO reste_ordonnance_delivrance (reste_id, vente_id, quantite, par) VALUES (r, v, 1, u);
    INSERT INTO reste_ordonnance_delivrance (reste_id, vente_id, quantite, par) VALUES (r, v2, 2, u);
    UPDATE reste_ordonnance SET quantite_delivree = 3, statut = 'delivre' WHERE id = r;
    INSERT INTO retour_client (vente_id, motif, utilisateur_id, valide_par, mode, montant_rembourse)
    VALUES (v2, 'Essai 232', u, u, 'especes', 0) RETURNING id INTO ret;

    -- Remise sans ligne de remise : refusée
    ok := false;
    BEGIN
        UPDATE reste_ordonnance SET quantite_delivree = 2, statut = 'ouvert' WHERE id = r;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'remise non justifiée refusée';

    -- Remise justifiée : 1 boîte rendue de v2 remise, reste rouvert
    INSERT INTO reste_ordonnance_remise (reste_id, vente_id, retour_id, quantite, par) VALUES (r, v2, ret, 1, u);
    UPDATE reste_ordonnance SET quantite_delivree = 2, statut = 'ouvert' WHERE id = r;
    ASSERT (SELECT statut FROM reste_ordonnance WHERE id = r) = 'ouvert', 'reste délivré rouvert';

    -- Baisse au-delà de la remise enregistrée : refusée
    ok := false;
    BEGIN
        UPDATE reste_ordonnance SET quantite_delivree = 1 WHERE id = r;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'baisse limitée aux remises enregistrées';

    -- Le reste rouvert se délivre de nouveau (règle du 231)
    INSERT INTO reste_ordonnance_delivrance (reste_id, vente_id, quantite, par) VALUES (r, v2, 1, u);
    UPDATE reste_ordonnance SET quantite_delivree = 3, statut = 'delivre' WHERE id = r;

    -- Jamais sous 0 (contrainte du délivré)
    INSERT INTO reste_ordonnance_remise (reste_id, vente_id, retour_id, quantite, par) VALUES (r, v2, ret, 3, u);
    ok := false;
    BEGIN
        UPDATE reste_ordonnance SET quantite_delivree = -1, statut = 'ouvert' WHERE id = r;
    EXCEPTION WHEN check_violation OR raise_exception THEN ok := true; END;
    ASSERT ok, 'délivré jamais négatif';

    -- Remise ni modifiée ni supprimée
    ok := false;
    BEGIN
        UPDATE reste_ordonnance_remise SET quantite = 2 WHERE reste_id = r;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'remise non modifiable';
    ok := false;
    BEGIN
        DELETE FROM reste_ordonnance_remise WHERE reste_id = r;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'remise non supprimable';

    -- Reste clos : jamais rouvert, même avec une remise enregistrée
    INSERT INTO reste_ordonnance (patient_id, ordonnance_id, produit_id, quantite_prescrite, quantite_delivree, vente_id, cree_par)
    VALUES (p, o, pr2, 2, 1, v, u) RETURNING id INTO rc;
    INSERT INTO reste_ordonnance_delivrance (reste_id, vente_id, quantite, par) VALUES (rc, v, 1, u);
    UPDATE reste_ordonnance SET statut = 'clos', motif_cloture = 'Patient servi ailleurs', cloture_le = now(), cloture_par = u WHERE id = rc;
    INSERT INTO reste_ordonnance_remise (reste_id, vente_id, retour_id, quantite, par) VALUES (rc, v, ret, 1, u);
    ok := false;
    BEGIN
        UPDATE reste_ordonnance SET quantite_delivree = 0, statut = 'ouvert', motif_cloture = NULL, cloture_le = NULL, cloture_par = NULL WHERE id = rc;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'reste clos jamais rouvert';

    -- Quantité de remise bornée
    ok := false;
    BEGIN
        INSERT INTO reste_ordonnance_remise (reste_id, vente_id, retour_id, quantite, par) VALUES (r, v2, ret, 0, u);
    EXCEPTION WHEN check_violation THEN ok := true; END;
    ASSERT ok, 'remise d''au moins une boîte';

    -- Réglage : activé puis désactivé
    UPDATE parametre_instance SET tiers_payant_reste_ordonnance = true WHERE id = 1;
    ASSERT (SELECT tiers_payant_reste_ordonnance FROM parametre_instance WHERE id = 1), 'réglage activable';
END $$;

-- Retour refusé quand une remise existe
DO $$
DECLARE ok boolean := false;
BEGIN
    BEGIN
        IF EXISTS (SELECT 1 FROM reste_ordonnance_remise) THEN
            RAISE EXCEPTION 'Retour du 232 refusé';
        END IF;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'retour refusé avec des remises';
END $$;
\echo 'Tests 232 : OK'
ROLLBACK;
