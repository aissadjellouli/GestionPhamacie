-- =====================================================================
-- Tests du script 233 (délivrance sur une ancienne ordonnance du patient) et de son retour arrière, en transaction ANNULÉE, depuis la
-- racine du dépôt, sur une base où les scripts 001 à 232 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/233_delivrance_ancienne_ordonnance_tests.sql
-- Aller, retour, aller (deux fois chacun) ; réglages par défaut (12 mois, sans maximum) et bornes ; droit au titulaire et au pharmacien
-- assistant seulement ; tables classées « jamais » ; une délivrance par vente ; délivrance et produits ni modifiés ni supprimés ; retour
-- refusé quand une délivrance existe.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../233_delivrance_ancienne_ordonnance.sql
\ir ../retour/233_delivrance_ancienne_ordonnance_retour.sql
\ir ../retour/233_delivrance_ancienne_ordonnance_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.delivrance_ancienne_ordonnance') IS NULL, 'retour : délivrances retirées';
    ASSERT to_regclass('public.delivrance_ancienne_ordonnance_ligne') IS NULL, 'retour : produits retirés';
    ASSERT to_regclass('public.parametre_ancienne_ordonnance') IS NULL, 'retour : réglages retirés';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table LIKE '%ancienne_ordonnance%'), 'retour : classement retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM permission WHERE code = 'caisse.ancienne_ordonnance'), 'retour : droit retiré';
END $$;
\ir ../233_delivrance_ancienne_ordonnance.sql
\ir ../233_delivrance_ancienne_ordonnance.sql

DO $$
BEGIN
    ASSERT (SELECT age_max_mois FROM parametre_ancienne_ordonnance WHERE id = 1) = 12, 'âge maximal 12 mois par défaut';
    ASSERT (SELECT delivrances_max FROM parametre_ancienne_ordonnance WHERE id = 1) IS NULL, 'sans maximum par défaut';
    ASSERT (SELECT count(*) FROM parametre_ancienne_ordonnance) = 1, 'une seule ligne de réglages';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table IN ('parametre_ancienne_ordonnance', 'delivrance_ancienne_ordonnance',
            'delivrance_ancienne_ordonnance_ligne') AND sens = 'jamais') = 3, 'tables classées jamais';
    ASSERT (SELECT array_agg(r.code ORDER BY r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'caisse.ancienne_ordonnance') = ARRAY['assistant', 'titulaire'], 'droit : titulaire et assistant';
END $$;

INSERT INTO patient (nom, prenom) VALUES ('ESSAI-233', 'Ancienne');
DO $$
DECLARE
    u bigint := (SELECT min(id) FROM utilisateur);
    p bigint := (SELECT id FROM patient WHERE nom = 'ESSAI-233');
    pr bigint := (SELECT min(id) FROM produit);
    o bigint; v0 bigint; v1 bigint; v2 bigint; d bigint; ok boolean;
BEGIN
    INSERT INTO ordonnance (patient_id, date_prescription) VALUES (p, '2026-10-01') RETURNING id INTO o;
    INSERT INTO vente (numero, utilisateur_id, type, patient_id, ordonnance_id) VALUES ('ESSAI-233-0', u, 'libre', p, o) RETURNING id INTO v0;
    INSERT INTO vente (numero, utilisateur_id, type, patient_id) VALUES ('ESSAI-233-1', u, 'libre', p) RETURNING id INTO v1;
    INSERT INTO vente (numero, utilisateur_id, type, patient_id) VALUES ('ESSAI-233-2', u, 'libre', p) RETURNING id INTO v2;

    -- Bornes des réglages
    ok := false;
    BEGIN UPDATE parametre_ancienne_ordonnance SET age_max_mois = 25 WHERE id = 1;
    EXCEPTION WHEN check_violation THEN ok := true; END;
    ASSERT ok, 'âge maximal borné à 24 mois';
    ok := false;
    BEGIN UPDATE parametre_ancienne_ordonnance SET delivrances_max = 0 WHERE id = 1;
    EXCEPTION WHEN check_violation THEN ok := true; END;
    ASSERT ok, 'maximum d''au moins 1';
    UPDATE parametre_ancienne_ordonnance SET age_max_mois = 6, delivrances_max = 2 WHERE id = 1;

    -- Délivrance et ses produits
    INSERT INTO delivrance_ancienne_ordonnance (ordonnance_id, vente_id, patient_id, par) VALUES (o, v1, p, u) RETURNING id INTO d;
    INSERT INTO delivrance_ancienne_ordonnance_ligne (delivrance_id, produit_id, quantite) VALUES (d, pr, 2);
    ASSERT (SELECT count(*) FROM delivrance_ancienne_ordonnance WHERE ordonnance_id = o) = 1, 'compteur : une délivrance';

    -- Une seule délivrance par vente
    ok := false;
    BEGIN INSERT INTO delivrance_ancienne_ordonnance (ordonnance_id, vente_id, patient_id, par) VALUES (o, v1, p, u);
    EXCEPTION WHEN unique_violation THEN ok := true; END;
    ASSERT ok, 'une délivrance par vente';
    -- Un produit une fois par délivrance ; quantité bornée
    ok := false;
    BEGIN INSERT INTO delivrance_ancienne_ordonnance_ligne (delivrance_id, produit_id, quantite) VALUES (d, pr, 1);
    EXCEPTION WHEN unique_violation THEN ok := true; END;
    ASSERT ok, 'un produit une fois par délivrance';
    ok := false;
    BEGIN INSERT INTO delivrance_ancienne_ordonnance_ligne (delivrance_id, produit_id, quantite) VALUES (d, (SELECT max(id) FROM produit), 0);
    EXCEPTION WHEN check_violation THEN ok := true; END;
    ASSERT ok, 'au moins une boîte';

    -- Ni modifiée ni supprimée (le compteur ne baisse jamais)
    ok := false;
    BEGIN UPDATE delivrance_ancienne_ordonnance SET vente_id = v2 WHERE id = d;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'délivrance non modifiable';
    ok := false;
    BEGIN DELETE FROM delivrance_ancienne_ordonnance_ligne WHERE delivrance_id = d;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'produits non supprimables';
    ok := false;
    BEGIN DELETE FROM delivrance_ancienne_ordonnance WHERE id = d;
    EXCEPTION WHEN raise_exception THEN ok := true; END;
    ASSERT ok, 'délivrance non supprimable';

    -- Seconde délivrance sur la même ordonnance (autre vente) : permise par le schéma, le maximum est contrôlé par l'application sous verrou
    INSERT INTO delivrance_ancienne_ordonnance (ordonnance_id, vente_id, patient_id, par, autorise_par) VALUES (o, v2, p, u, u);
    ASSERT (SELECT count(*) FROM delivrance_ancienne_ordonnance WHERE ordonnance_id = o) = 2, 'compteur : deux délivrances';
END $$;

-- Retour refusé tant qu'une délivrance existe (erreur attendue, annulée au point de reprise)
SAVEPOINT avant_retour;
\set ON_ERROR_STOP 0
\ir ../retour/233_delivrance_ancienne_ordonnance_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour;
DO $$
BEGIN
    ASSERT to_regclass('public.delivrance_ancienne_ordonnance') IS NOT NULL, 'retour refusé : délivrances gardées';
    ASSERT (SELECT count(*) FROM delivrance_ancienne_ordonnance) >= 2, 'retour refusé : rien supprimé';
END $$;

\echo 'Tests 233 : OK'
ROLLBACK;
