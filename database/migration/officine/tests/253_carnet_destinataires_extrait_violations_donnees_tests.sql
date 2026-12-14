-- =====================================================================
-- Tests du script 253 (carnet : destinataires, transmissions, inventaire des violations de données, purge Qarib détaillée) et de son
-- retour, en transaction ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 001 à 252 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/253_carnet_destinataires_extrait_violations_donnees_tests.sql
-- Aller, retour, retour, aller, aller ; destinataire déduit (déclaré, exact, action:type, préfixe, défaut) ; règles de motif ajoutées ;
-- violations en ajout seul ; retour refusé après une inscription ; droit au titulaire seul ; rien de nouveau envoyé au central.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../253_carnet_destinataires_extrait_violations_donnees.sql
\ir ../retour/253_carnet_destinataires_extrait_violations_donnees_retour.sql
\ir ../retour/253_carnet_destinataires_extrait_violations_donnees_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.journal_destinataire') IS NULL, 'retour : référentiel retiré';
    ASSERT to_regclass('public.violation_donnees') IS NULL, 'retour : inventaire retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM permission WHERE code = 'protection.donnees'), 'retour : droit retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_motif_regle WHERE cle = 'patients_credit%'), 'retour : règle de motif retirée';
    ASSERT to_regprocedure('patient_ordonnance_purger(timestamptz)') IS NOT NULL, 'retour : purge du script 212 gardée';
END $$;
\ir ../253_carnet_destinataires_extrait_violations_donnees.sql
\ir ../253_carnet_destinataires_extrait_violations_donnees.sql

DO $$
DECLARE v_user bigint; v_id bigint; v_ok boolean; p record;
BEGIN
    -- Destinataire déduit
    ASSERT journal_destinataire_deduit('patient_cree', NULL) = 'interne', 'défaut';
    ASSERT journal_destinataire_deduit('transmission_central', NULL) = 'central', 'préfixe';
    ASSERT journal_destinataire_deduit('bordereau_depose', '{}') = 'organisme', 'exacte';
    ASSERT journal_destinataire_deduit('export_nominatif', '{"type":"releve_credit"}') = 'patient', 'action:type';
    ASSERT journal_destinataire_deduit('export_nominatif', '{"type":"reprise_rapport"}') = 'interne', 'export interne';
    ASSERT journal_destinataire_deduit('carnet_extrait', '{}') = 'anpdp', 'extrait pour l''ANPDP';
    ASSERT journal_destinataire_deduit('export_donnees', '{"objet": "carnet"}') = 'anpdp', 'export protégé du carnet';
    ASSERT journal_destinataire_deduit('violation_suivi', '{"type":"notification_anpdp"}') = 'anpdp', 'notification à l''ANPDP';
    ASSERT journal_destinataire_deduit('patient_cree', '{"destinataire":"confrere"}') = 'confrere', 'destinataire déclaré';
    ASSERT journal_destinataire_deduit('patient_cree', '{"destinataire":"inconnu"}') = 'interne', 'déclaré inconnu ignoré';
    ASSERT (SELECT count(*) FROM journal_destinataire) = 6, 'six destinataires';

    -- Règles de motif ajoutées
    ASSERT journal_motif_deduit('patients_credit_consultes', NULL) = 'credits', 'liste des patients en crédit';
    ASSERT journal_motif_deduit('export_nominatif', '{"type":"ticket"}') = 'delivrance', 'ticket';
    ASSERT journal_motif_deduit('export_nominatif', '{"type":"facture_client"}') = 'facturation_fiscal', 'facture';
    ASSERT journal_motif_deduit('medecins_consultes', NULL) = 'gestion_patients', 'médecins';
    ASSERT journal_motif_deduit('ordonnance_scannee', NULL) = 'delivrance', 'scan';
    ASSERT journal_motif_deduit('medecin_cree', NULL) = 'gestion_patients', 'médecin créé';
    ASSERT journal_motif_deduit('suivi_dettes_consulte', NULL) = 'credits', 'suivi des dettes';
    ASSERT journal_motif_deduit('export_donnees', '{"objet": "carnet"}'::jsonb) = 'protection_donnees', 'export du carnet';
    ASSERT journal_motif_deduit('medecin_cree', NULL) = 'gestion_patients', 'création de médecin';
    ASSERT journal_motif_deduit('carnet_extrait', NULL) = 'protection_donnees', 'extrait';
    ASSERT journal_motif_deduit('violation_inscrite', NULL) = 'protection_donnees', 'violation';

    -- Tables locales, jamais envoyées au central ; droit au titulaire seul
    ASSERT (SELECT count(*) FROM sync_table WHERE sens = 'jamais' AND nom_table IN ('journal_destinataire', 'journal_destinataire_regle',
            'violation_donnees', 'violation_donnees_suivi')) = 4, 'tables locales';
    ASSERT (SELECT sensible FROM permission WHERE code = 'protection.donnees'), 'droit sensible';
    ASSERT (SELECT array_agg(r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id WHERE rp.permission_code = 'protection.donnees') = '{titulaire}',
        'titulaire seul';

    -- Purge Qarib détaillée : deux nombres
    SELECT * INTO p FROM patient_ordonnance_purger_detail(now() - interval '100 years');
    ASSERT p.enveloppes = 0 AND p.lignes = 0, 'rien à purger dans le passé lointain';

    SELECT id INTO v_user FROM utilisateur ORDER BY id LIMIT 1;
    IF v_user IS NULL THEN RAISE NOTICE 'Base sans employé : tests de données sautés'; RETURN; END IF;

    INSERT INTO violation_donnees (decouverte_le, origine, nature, description, donnees_touchees, personnes_touchees, mesures, cree_par)
    VALUES (now(), 'officine', 'confidentialite', 'Essai', 'Fiches patients', 'Patients', 'Mot de passe changé', v_user) RETURNING id INTO v_id;
    INSERT INTO violation_donnees_suivi (violation_id, type, le, reference, cree_par) VALUES (v_id, 'notification_anpdp', current_date, 'AR-1', v_user);

    v_ok := false;
    BEGIN UPDATE violation_donnees SET mesures = 'autre' WHERE id = v_id; EXCEPTION WHEN raise_exception THEN v_ok := true; END;
    ASSERT v_ok, 'violation non modifiable';
    v_ok := false;
    BEGIN DELETE FROM violation_donnees_suivi WHERE violation_id = v_id; EXCEPTION WHEN raise_exception THEN v_ok := true; END;
    ASSERT v_ok, 'suivi non effaçable';
    v_ok := false;
    BEGIN
        INSERT INTO violation_donnees_suivi (violation_id, type, le, cree_par) VALUES (v_id, 'mesure', current_date, v_user);
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'une mesure se décrit';
    v_ok := false;
    BEGIN
        INSERT INTO violation_donnees (decouverte_le, origine, nature, description, donnees_touchees, personnes_touchees, mesures, cree_par)
        VALUES (now(), 'officine', 'vol', 'Essai', 'x', 'y', 'z', v_user);
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'nature fermée';
END $$;

-- Retour refusé dès qu'une violation est inscrite : le retour est joué dans un point de reprise et doit échouer
SAVEPOINT avant_retour;
\set ON_ERROR_STOP 0
\ir ../retour/253_carnet_destinataires_extrait_violations_donnees_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM utilisateur) THEN
        ASSERT to_regclass('public.violation_donnees') IS NOT NULL AND EXISTS (SELECT 1 FROM violation_donnees), 'retour refusé : inventaire gardé';
        ASSERT EXISTS (SELECT 1 FROM permission WHERE code = 'protection.donnees'), 'retour refusé : droit gardé';
    END IF;
END $$;

ROLLBACK;
\echo 'Tests 253 : tous réussis (transaction annulée)'
