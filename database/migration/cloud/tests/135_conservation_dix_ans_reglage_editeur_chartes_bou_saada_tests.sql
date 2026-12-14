-- =====================================================================
-- Tests du script central 135 (conservation 10 ans, réglage de l'éditeur, empreinte des chartes, Bou Saâda) et de son retour, en
-- transaction ANNULÉE, sur une base centrale où les scripts 001 à 134 sont passés :
--   psql -U <propriétaire> -d <base centrale> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/135_conservation_dix_ans_reglage_editeur_chartes_bou_saada_tests.sql
-- Aller, retour, retour, aller, aller ; rejeu du 011 et du 054 après le 135 sans retour en arrière.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../135_conservation_dix_ans_reglage_editeur_chartes_bou_saada.sql
\ir ../retour/135_conservation_dix_ans_reglage_editeur_chartes_bou_saada_retour.sql
\ir ../retour/135_conservation_dix_ans_reglage_editeur_chartes_bou_saada_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.cloud_reglage_editeur') IS NULL, 'retour : réglage retiré';
    ASSERT extract(year FROM cloud_journal_conservation_limite('2026-06-01T00:00:00Z')) = 2020, 'retour : 6 ans';
    ASSERT pg_get_functiondef('cloud_descendants(bigint)'::regprocedure) NOT LIKE '%reglage_editeur%', 'retour : descendants du 011';
    ASSERT (SELECT nom FROM ref_wilaya WHERE code = '68') = 'Bou Saada', 'retour : ancien nom';
    ASSERT pg_get_functiondef('cloud_regler_purge_journaux(boolean)'::regprocedure) LIKE '%(6 ans civils)%', 'retour : libellé 6 ans';
END $$;
\ir ../135_conservation_dix_ans_reglage_editeur_chartes_bou_saada.sql
\ir ../135_conservation_dix_ans_reglage_editeur_chartes_bou_saada.sql
-- Rejeu des anciens scripts après le 135 : rien ne revient en arrière (le 070 a ses propres BEGIN/COMMIT : sa garde se vérifie hors de
-- cette transaction, en le rejouant sur une copie de la base après le 135)
\ir ../011_descendant_ajouts_locaux_motifs_remises.sql
\ir ../054_ref_wilayas_orthographe_jo.sql

DO $$
DECLARE v_off uuid; e jsonb;
BEGIN
    ASSERT extract(year FROM cloud_journal_conservation_limite('2026-06-01T00:00:00Z')) = 2016, '10 ans civils : 1/1/2016 pour 2026';
    ASSERT pg_get_functiondef('cloud_descendants(bigint)'::regprocedure) LIKE '%reglage_editeur%', 'descendants publie le réglage de l''éditeur';
    ASSERT (SELECT conservation_lots_ans >= 10 AND conservation_depart_ans >= 10 FROM cloud_parametre WHERE id = 1), 'lots et départ : 10 ans au moins';
    ASSERT (SELECT nom FROM ref_wilaya WHERE code = '68') = 'Bou Saâda', 'wilaya 68 Bou Saâda au décret 26-206';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc WHERE prosrc LIKE '%6 ans civils%' AND prosrc NOT LIKE '%résumé gardé 6 ans civils%' AND proname LIKE 'cloud\_%'),
        'libellés des purges : 10 ans civils';
    -- Réglage : global par défaut (français, timbre désactivé), surcharge d'une officine, journal
    e := cloud_reglage_editeur_effectif(NULL);
    ASSERT e ->> 'format' = 'editeur-v1' AND e ->> 'langue_ticket' = 'fr' AND NOT (e -> 'droit_timbre' ->> 'factures')::boolean
           AND NOT (e -> 'droit_timbre' ->> 'tickets')::boolean AND (e -> 'droit_timbre' -> 'bareme' ->> 'minimum')::numeric = 5, 'défauts';
    SELECT id INTO v_off FROM officine LIMIT 1;
    IF v_off IS NOT NULL THEN
        PERFORM cloud_reglage_editeur_regler(v_off, 'ar', NULL, true, NULL, 'essai 135');
        e := cloud_reglage_editeur_effectif(v_off);
        ASSERT e ->> 'langue_ticket' = 'ar' AND (e -> 'droit_timbre' ->> 'tickets')::boolean AND NOT (e -> 'droit_timbre' ->> 'factures')::boolean,
            'surcharge de l''officine, le reste suit la ligne globale';
        ASSERT (cloud_reglage_editeur_effectif(NULL) ->> 'langue_ticket') = 'fr', 'global inchangé';
        ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reglage_editeur' AND officine_id = v_off), 'journal de sécurité';
    END IF;
    BEGIN
        PERFORM cloud_reglage_editeur_regler(NULL, 'en', NULL, NULL, NULL, 'essai');
        ASSERT false, 'langue inconnue refusée';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        PERFORM cloud_reglage_editeur_regler(NULL, NULL, NULL, NULL, '{"seuil": "x"}'::jsonb, 'essai');
        ASSERT false, 'barème illisible refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        PERFORM cloud_reglage_editeur_regler(NULL, 'fr', NULL, NULL, NULL, ' ');
        ASSERT false, 'auteur obligatoire';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    -- Chartes : empreinte du texte exact
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_signature WHERE charte_empreinte IS NOT NULL), 'signatures antérieures jamais réécrites';
    ASSERT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'trg_reseau_signature_empreinte') AND EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'trg_reseau_defaut_adhesion_empreinte'),
        'déclencheurs posés';
END $$;

\echo 'Tests 135 : tous réussis (transaction annulée)'
ROLLBACK;
