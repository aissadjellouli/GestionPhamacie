-- =====================================================================
-- Tests du script 070 (conservation des journaux chaînés, purge automatique des lots bruts), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/070_conservation_journaux_chaines_tests.sql
-- Dates calculées depuis la limite de conservation du jour (cloud_journal_conservation_limite) : le test ne vieillit pas.
-- Règle des 6 ans civils et période de janvier ; droits ; verrou fermé par défaut ; simulation ; ajout seul toujours actif (suppression
-- sans autorisation, autorisation falsifiée, verrou fermé) ; purge par lots (début de chaîne vérifié seulement, frontière d'heure
-- d'Algérie, chaîne jamais vérifiée gardée, arrêt avant une restauration) ; ancres ; journal de sécurité ; vérification complète et
-- incrémentale OK après purge (sceaux, vérification croisée, tickets) ; altération après l'ancre détectée ; ancre falsifiée détectée ;
-- renvoi d'une ligne purgée ignoré et compté (synchro et chargement complet, lignes absentes inchangées) ; lots bruts sous verrou ;
-- effacement d'une officine partie (tables techniques).
-- Sur une base qui a déjà des journaux datés avant la limite (autres officines), la purge du test les traite aussi, puis tout est annulé.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

-- Depuis le script 073, journal_registre_psychotrope n'est plus purgé (catalogue) : ce test du mécanisme du 070 le remet en purge,
-- dans sa transaction annulée
DO $$
BEGIN
    IF to_regclass('public.cloud_conservation_miroir') IS NOT NULL THEN
        UPDATE cloud_conservation_miroir SET regle = 'journal' WHERE nom_table = 'journal_registre_psychotrope';
    END IF;
END $$;

-- ---- Outils du test (schéma temporaire, annulés avec la transaction) ----
-- Lignes d'un lot pour journal_vente : chaîne « officine », rangs 1..n aux dates données, empreintes calculées comme au central (012)
CREATE FUNCTION pg_temp.t070_vente(p_dates timestamptz[], p_ventes int[], p_premier_n bigint) RETURNS jsonb
LANGUAGE plpgsql AS $$
DECLARE v_prec bytea := decode(repeat('00', 32), 'hex'); v_d jsonb; v_can text; v_h bytea; v_l jsonb := '[]'; i int;
BEGIN
    FOR i IN 1 .. cardinality(p_dates) LOOP
        v_d := jsonb_build_object('id', i, 'evenement', CASE WHEN p_ventes[i] IS NULL THEN 'ouverture' ELSE 'vente' END,
            'numero_ticket', CASE WHEN p_ventes[i] IS NOT NULL THEN 'T-' || lpad(p_ventes[i]::text, 6, '0') END, 'vente_id', p_ventes[i],
            'survenu_le', p_dates[i], 'enregistre_le', p_dates[i], 'montant_ttc', (i * 10)::numeric(14,2),
            'cle_chaine', 'officine', 'rang', i, 'hash_precedent', '\x' || encode(v_prec, 'hex'));
        EXECUTE format('SELECT %s FROM jsonb_populate_record(NULL::journal_vente, $1) r', cloud_integrite_expression('journal_vente')) INTO v_can USING v_d;
        v_h := sha256(convert_to(v_can, 'UTF8') || v_prec);
        v_l := v_l || jsonb_build_object('n', p_premier_n + i, 'table', 'journal_vente', 'id', i::text, 'op', 'creation',
                                         'donnees', v_d || jsonb_build_object('hash', '\x' || encode(v_h, 'hex')));
        v_prec := v_h;
    END LOOP;
    RETURN v_l;
END $$;
-- Registre (mode « liaison » : chaînage seul vérifié) : empreintes quelconques, bien chaînées
CREATE FUNCTION pg_temp.t070_registre(p_dates timestamptz[], p_premier_n bigint) RETURNS jsonb
LANGUAGE plpgsql AS $$
DECLARE v_prec bytea := decode(repeat('00', 32), 'hex'); v_h bytea; v_l jsonb := '[]'; i int;
BEGIN
    FOR i IN 1 .. cardinality(p_dates) LOOP
        v_h := sha256(convert_to('registre ' || i, 'UTF8'));
        v_l := v_l || jsonb_build_object('n', p_premier_n + i, 'table', 'journal_registre_psychotrope', 'id', i::text, 'op', 'creation',
            'donnees', jsonb_build_object('id', i, 'nature', 'mouvement', 'quantite', 1, 'cree_le', p_dates[i], 'cle_chaine', 'officine', 'rang', i,
                                          'hash', '\x' || encode(v_h, 'hex'), 'hash_precedent', '\x' || encode(v_prec, 'hex')));
        v_prec := v_h;
    END LOOP;
    RETURN v_l;
END $$;
CREATE FUNCTION pg_temp.t070_audit(p_ids int[], p_dates timestamptz[], p_premier_n bigint) RETURNS jsonb
LANGUAGE sql AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object('n', p_premier_n + k, 'table', 'journal_audit', 'id', p_ids[k]::text, 'op', 'creation',
        'donnees', jsonb_build_object('id', p_ids[k], 'action', 'essai', 'cree_le', p_dates[k])) ORDER BY k), '[]')
    FROM generate_series(1, cardinality(p_ids)) k
$$;
CREATE FUNCTION pg_temp.t070_lot(p_numero bigint, p_lignes jsonb) RETURNS text
LANGUAGE plpgsql AS $$
DECLARE r record;
BEGIN
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO r FROM cloud_appliquer_lot(1, p_numero, md5(p_lignes::text) || md5(p_numero::text), 'sync-v1', convert_to(jsonb_build_object('lignes', p_lignes)::text, 'UTF8'));
    RESET ROLE;
    RETURN r.statut;
END $$;

-- ---- 1. Règle de conservation, période, droits, structure ----
DO $$
DECLARE t text; f text;
BEGIN
    -- Durée : 6 ans civils (070), 10 ans depuis le script central 135 (CPF art. 64, LF 2025)
    IF to_regclass('public.cloud_reglage_editeur') IS NULL THEN
        -- Ligne du 15/03/2026 : gardée jusqu'au 31/12/2032, purgeable à partir du 01/01/2033 (jour d'Algérie)
        ASSERT NOT (timestamptz '2026-03-15 10:00+01' < cloud_journal_conservation_limite(timestamptz '2032-12-31 23:00+01')), 'gardée le 31/12/2032';
        ASSERT timestamptz '2026-03-15 10:00+01' < cloud_journal_conservation_limite(timestamptz '2033-01-01 00:30+01'), 'purgeable le 01/01/2033';
        ASSERT cloud_journal_conservation_limite(timestamptz '2026-11-30 12:00+01') = timestamptz '2020-01-01 00:00+01', 'limite 2026 : 01/01/2020';
        -- 31/12 23:30 UTC = 01/01 00:30 en Algérie : déjà l'année suivante
        ASSERT cloud_journal_conservation_limite(timestamptz '2026-12-31 23:30+00') = timestamptz '2021-01-01 00:00+01', 'année d''Algérie';
    ELSE
        -- Ligne du 15/03/2026 : gardée jusqu'au 31/12/2036, purgeable à partir du 01/01/2037 (jour d'Algérie)
        ASSERT NOT (timestamptz '2026-03-15 10:00+01' < cloud_journal_conservation_limite(timestamptz '2036-12-31 23:00+01')), 'gardée le 31/12/2036';
        ASSERT timestamptz '2026-03-15 10:00+01' < cloud_journal_conservation_limite(timestamptz '2037-01-01 00:30+01'), 'purgeable le 01/01/2037';
        ASSERT cloud_journal_conservation_limite(timestamptz '2026-11-30 12:00+01') = timestamptz '2016-01-01 00:00+01', 'limite 2026 : 01/01/2016';
        ASSERT cloud_journal_conservation_limite(timestamptz '2026-12-31 23:30+00') = timestamptz '2017-01-01 00:00+01', 'année d''Algérie';
    END IF;
    ASSERT cloud_journal_purge_periode(timestamptz '2027-01-15 12:00+01') AND cloud_journal_purge_periode(timestamptz '2026-12-31 23:30+00')
       AND NOT cloud_journal_purge_periode(timestamptz '2027-02-01 00:00+01') AND NOT cloud_journal_purge_periode(timestamptz '2026-12-31 22:30+00'), 'janvier seulement';
    ASSERT cloud_journal_colonne_date('journal_vente') = 'enregistre_le' AND cloud_journal_colonne_date('journal_registre_psychotrope') = 'cree_le'
       AND cloud_journal_colonne_date('journal_audit') = 'cree_le', 'colonnes date';
    ASSERT (SELECT colonne_date FROM cloud_chaine_reference WHERE journal = 'journal_vente') = cloud_journal_colonne_date('journal_vente')
       AND (SELECT colonne_date FROM cloud_chaine_reference WHERE journal = 'journal_registre_psychotrope') = cloud_journal_colonne_date('journal_registre_psychotrope'),
        'même date que la vérification d''intégrité';
    -- Droits : l'API ne reçoit que les deux purges automatiques ; aucune table
    FOREACH t IN ARRAY ARRAY['cloud_journal_ancre', 'cloud_journal_renvoi_ignore'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_api', t, 'SELECT') AND NOT has_table_privilege('pharma_cloud_api', t, 'INSERT')
           AND NOT has_table_privilege('pharma_cloud_ecrans', t, 'SELECT') AND NOT has_table_privilege('pharma_cloud_etat', t, 'SELECT')
           AND NOT has_table_privilege('public', t, 'SELECT'), t || ' : aucun droit';
    END LOOP;
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_purger_journaux_auto(integer)', 'EXECUTE')
       AND has_function_privilege('pharma_cloud_api', 'cloud_purger_lots_auto()', 'EXECUTE'), 'API : purges automatiques';
    FOREACH f IN ARRAY ARRAY['cloud_purger_journaux_lot(integer)', 'cloud_purger_journaux_simulation()', 'cloud_regler_purge_journaux(boolean)',
                             'cloud_journal_purge_permise(text, jsonb)', 'cloud_journal_purger_chaine(uuid, text, text, bigint, timestamptz, integer)',
                             'cloud_journal_purger_audit(uuid, timestamptz, integer)', 'cloud_purger_lots(boolean)'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_api', f, 'EXECUTE') AND NOT has_function_privilege('public', f, 'EXECUTE'), f || ' : propriétaire seulement';
    END LOOP;
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_purger_journaux_auto(integer)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_purger_journaux_auto(integer)', 'EXECUTE'), 'purge auto : ni écrans ni PUBLIC';
    -- Verrou fermé par défaut ; index BRIN ; déclencheurs d'ajout seul et de renvoi
    ASSERT (SELECT column_default FROM information_schema.columns WHERE table_name = 'cloud_parametre' AND column_name = 'purge_journaux_active') = 'false', 'verrou fermé par défaut';
    FOREACH t IN ARRAY ARRAY['journal_vente', 'journal_registre_psychotrope', 'journal_audit'] LOOP
        ASSERT EXISTS (SELECT 1 FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_am a ON a.oid = c.relam
                       WHERE i.indrelid = ('public.' || t)::regclass AND a.amname = 'brin'), t || ' : index BRIN';
        ASSERT EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = ('public.' || t)::regclass AND tgname = 'trg_cloud_journal_renvoi_filtre' AND tgenabled = 'O'), t || ' : filtre de renvoi';
    END LOOP;
    ASSERT (SELECT count(*) FROM pg_trigger WHERE tgname = 'trg_cloud_integrite_ajout_seul' AND tgenabled = 'O'
            AND tgrelid IN ('public.journal_vente'::regclass, 'public.journal_registre_psychotrope'::regclass)) = 2, 'ajout seul actif';
    ASSERT 'cloud_journal_ancre' = ANY (cloud_effacement_tables_techniques()) AND 'cloud_journal_renvoi_ignore' = ANY (cloud_effacement_tables_techniques())
       AND (cloud_effacement_tables_techniques())[cardinality(cloud_effacement_tables_techniques())] = 'officine_epoque', 'effacement d''une officine partie : ancres comprises, époques en dernier';
END $$;

-- ---- 2. Données : officine A (vérifiée), B (version divergente au rang 3), C (chaîne jamais vérifiée) ----
INSERT INTO officine (id, libelle) VALUES ('a0700000-0000-0000-0000-000000000701', 'Essai 070 A'), ('a0700000-0000-0000-0000-000000000702', 'Essai 070 B'),
                                          ('a0700000-0000-0000-0000-000000000703', 'Essai 070 C');
CREATE TEMP TABLE t070 (cle text PRIMARY KEY, le timestamptz, h bytea) ON COMMIT DROP;
DO $$
DECLARE L timestamptz := cloud_journal_conservation_limite(); d timestamptz[]; v_l jsonb;
BEGIN
    -- Officine A. Journal fiscal : rangs 1 à 4 avant la limite (le 4 à 23:30 heure d'Algérie la veille), 5 juste après (00:30), 6 récent
    d := ARRAY[L - interval '2 years', L - interval '2 years' + interval '1 hour', L - interval '1 year', L - interval '30 minutes',
               L + interval '30 minutes', now() - interval '10 days'];
    INSERT INTO t070 SELECT 'v' || k, d[k], NULL FROM generate_series(1, 6) k;
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    v_l := pg_temp.t070_vente(d, ARRAY[NULL, 1, NULL, NULL, NULL, 2]::int[], 0)
      || pg_temp.t070_registre(ARRAY[L - interval '1 year', L - interval '1 hour', now() - interval '5 days'], 10)
      || pg_temp.t070_audit(ARRAY[1, 2, 3, 4, 5], ARRAY[L - interval '3 years', L - interval '2 years', L - interval '1 minute', L + interval '1 minute', now()], 20)
      || jsonb_build_array(
             jsonb_build_object('n', 30, 'table', 'compteur_ticket', 'id', '1', 'op', 'creation', 'donnees',
                 jsonb_build_object('id', 1, 'prefixe', 'T-', 'dernier_numero', 3, 'premier_numero_continu', 1, 'mis_en_service_le', L - interval '3 years')),
             jsonb_build_object('n', 31, 'table', 'vente', 'id', '1', 'op', 'creation', 'donnees', jsonb_build_object('id', 1, 'numero', 'T-000001', 'statut', 'validee', 'date_vente', d[2])),
             jsonb_build_object('n', 32, 'table', 'vente', 'id', '2', 'op', 'creation', 'donnees', jsonb_build_object('id', 2, 'numero', 'T-000002', 'statut', 'validee', 'date_vente', d[6])),
             jsonb_build_object('n', 33, 'table', 'vente', 'id', '3', 'op', 'creation', 'donnees', jsonb_build_object('id', 3, 'numero', 'T-000003', 'statut', 'validee', 'date_vente', now() - interval '3 days')));
    ASSERT pg_temp.t070_lot(1, v_l) = 'accepte', 'lot 1 de A';
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    UPDATE t070 t SET h = j.hash FROM journal_vente j WHERE j.officine_id = 'a0700000-0000-0000-0000-000000000701' AND t.cle = 'v' || j.id;
    -- Sceaux de l'officine : rang 2 et rang 4 (futur point d'ancrage) ; vérifications de l'officine : fin au rang 4 (vente), rang 1 (registre)
    v_l := jsonb_build_array(
        jsonb_build_object('n', 40, 'table', 'sceau_integrite', 'id', '1', 'op', 'creation', 'donnees', jsonb_build_object('id', 1, 'journal', 'journal_vente',
            'cle_chaine', 'officine', 'dernier_rang', 2, 'dernier_id', 2, 'dernier_hash', '\x' || encode((SELECT h FROM t070 WHERE cle = 'v2'), 'hex'))),
        jsonb_build_object('n', 41, 'table', 'sceau_integrite', 'id', '2', 'op', 'creation', 'donnees', jsonb_build_object('id', 2, 'journal', 'journal_vente',
            'cle_chaine', 'officine', 'dernier_rang', 4, 'dernier_id', 4, 'dernier_hash', '\x' || encode((SELECT h FROM t070 WHERE cle = 'v4'), 'hex'))),
        jsonb_build_object('n', 42, 'table', 'verification_integrite', 'id', '1', 'op', 'creation', 'donnees', jsonb_build_object('id', 1, 'journal', 'journal_vente',
            'cle_chaine', 'officine', 'statut', 'ok', 'verifie_le', L - interval '20 minutes', 'dernier_rang', 4, 'dernier_hash', '\x' || encode((SELECT h FROM t070 WHERE cle = 'v4'), 'hex'))),
        jsonb_build_object('n', 43, 'table', 'verification_integrite', 'id', '2', 'op', 'creation', 'donnees', jsonb_build_object('id', 2, 'journal', 'journal_registre_psychotrope',
            'cle_chaine', 'officine', 'statut', 'ok', 'verifie_le', L - interval '2 hours', 'dernier_rang', 1, 'dernier_hash', '\x' || encode(sha256(convert_to('registre 1', 'UTF8')), 'hex'))));
    ASSERT pg_temp.t070_lot(2, v_l) = 'accepte', 'lot 2 de A';

    -- Officine B : 4 lignes anciennes ; version divergente reçue au rang 3 (restauration) : la purge s'arrête au rang 2
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000702', true);
    ASSERT pg_temp.t070_lot(1, pg_temp.t070_vente(ARRAY[L - interval '4 years', L - interval '3 years', L - interval '2 years', L - interval '1 year'], ARRAY[]::int[], 0)) = 'accepte', 'lot 1 de B';
    -- Officine C : 2 lignes anciennes, chaîne jamais vérifiée : jamais purgée
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000703', true);
    ASSERT pg_temp.t070_lot(1, pg_temp.t070_vente(ARRAY[L - interval '4 years', L - interval '3 years'], ARRAY[]::int[], 0)) = 'accepte', 'lot 1 de C';
END $$;

-- ---- 3. Vérification avant purge (A et B) ----
DO $$
DECLARE r jsonb; e cloud_integrite_etat;
BEGIN
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    UPDATE vente SET sync_recu_le = now() - interval '25 hours';
    UPDATE sceau_integrite SET sync_recu_le = now() - interval '25 hours';
    UPDATE verification_integrite SET sync_recu_le = now() - interval '25 hours';
    r := cloud_verifier_integrite(true);
    SELECT * INTO e FROM cloud_integrite_etat WHERE journal = 'journal_vente' AND cle_chaine = 'officine';
    ASSERT e.statut = 'ok' AND e.dernier_rang = 6, 'A : journal fiscal vérifié avant purge : ' || e.statut || ' ' || e.dernier_rang;
    SELECT * INTO e FROM cloud_integrite_etat WHERE journal = 'journal_registre_psychotrope' AND cle_chaine = 'officine';
    ASSERT e.statut = 'ok' AND e.dernier_rang = 3, 'A : registre vérifié avant purge';
    ASSERT (SELECT string_agg(sceau_id || ':' || statut, ',' ORDER BY sceau_id) FROM cloud_integrite_sceau) = '1:ok,2:ok', 'A : sceaux ancrés avant purge';
    ASSERT (SELECT string_agg(nature || ':' || cle_ligne, ',') FROM cloud_anomalie_integrite) = 'vente_sans_ligne:T-000003', 'A : seule anomalie, la vente 3 sans ligne : '
        || coalesce((SELECT string_agg(nature || ':' || coalesce(cle_ligne, rang::text), ',') FROM cloud_anomalie_integrite), 'aucune');
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000702', true);
    r := cloud_verifier_integrite(true);
    ASSERT (SELECT dernier_rang FROM cloud_integrite_etat WHERE journal = 'journal_vente') = 4, 'B : vérifié';
    INSERT INTO cloud_ligne_divergente (officine_id, nom_table, cle, cle_chaine, rang, ligne, epoque, numero, epoque_existante, changement_id)
    VALUES ('a0700000-0000-0000-0000-000000000702', 'journal_vente', '{"id":3}', 'officine', 3, '{"id":3,"rang":3}', 2, 1, 1, 1);
END $$;

-- ---- 4. Verrou fermé ; simulation ; ajout seul toujours actif ----
DO $$
DECLARE r record; n_avant bigint; n bigint;
BEGIN
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    SELECT count(*) INTO n_avant FROM journal_vente;
    SELECT * INTO r FROM cloud_purger_journaux_lot(2);
    ASSERT r.statut = 'ferme' AND r.lignes = 0, 'verrou fermé : rien';
    SELECT * INTO r FROM cloud_purger_journaux_auto(2);
    ASSERT r.statut = 'ferme', 'verrou fermé : purge automatique sans effet';
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    ASSERT (SELECT count(*) FROM journal_vente) = n_avant, 'rien de purgé';

    -- Simulation : compte, ne supprime rien
    CREATE TEMP TABLE t070_sim ON COMMIT DROP AS
        SELECT * FROM cloud_purger_journaux_simulation() s WHERE s.officine_id::text LIKE 'a0700000-%';
    ASSERT (SELECT lignes FROM t070_sim WHERE officine_id = 'a0700000-0000-0000-0000-000000000701' AND journal = 'journal_vente') = 4, 'simulation A : 4 lignes du journal fiscal';
    ASSERT (SELECT au FROM t070_sim WHERE officine_id = 'a0700000-0000-0000-0000-000000000701' AND journal = 'journal_vente') = (SELECT le FROM t070 WHERE cle = 'v4'), 'simulation : période';
    ASSERT (SELECT lignes FROM t070_sim WHERE officine_id = 'a0700000-0000-0000-0000-000000000701' AND journal = 'journal_registre_psychotrope') = 2, 'simulation A : 2 lignes du registre';
    ASSERT (SELECT lignes FROM t070_sim WHERE officine_id = 'a0700000-0000-0000-0000-000000000701' AND journal = 'journal_audit') = 3, 'simulation A : 3 lignes d''audit';
    ASSERT (SELECT lignes || '/' || gardees FROM t070_sim WHERE officine_id = 'a0700000-0000-0000-0000-000000000702') = '2/2', 'simulation B : arrêt avant la restauration';
    ASSERT (SELECT lignes || '/' || gardees FROM t070_sim WHERE officine_id = 'a0700000-0000-0000-0000-000000000703') = '0/2', 'simulation C : chaîne jamais vérifiée gardée';
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    ASSERT (SELECT count(*) FROM journal_vente) = n_avant, 'simulation : rien de supprimé';

    -- Ajout seul : suppression sans autorisation, autorisation falsifiée sur une ligne récente, verrou fermé : lignes gardées
    BEGIN
        DELETE FROM journal_vente WHERE id = 1;
        ASSERT EXISTS (SELECT 1 FROM journal_vente WHERE id = 1), 'suppression sans autorisation : ligne gardée';
        ASSERT EXISTS (SELECT 1 FROM cloud_anomalie_integrite WHERE nature = 'suppression_refusee' AND rang = 1), 'suppression notée';
        PERFORM set_config('cloud.journal_purge', 'a0700000-0000-0000-0000-000000000701|journal_vente|officine|6', true);
        DELETE FROM journal_vente WHERE id IN (2, 6);
        ASSERT (SELECT count(*) FROM journal_vente WHERE id IN (2, 6)) = 2, 'autorisation sans verrou ouvert, ou ligne récente : gardées';
        PERFORM set_config('cloud.journal_purge', '', true);
        BEGIN
            UPDATE cloud_journal_ancre SET rang = 1;
            INSERT INTO cloud_journal_ancre (officine_id, journal, cle_chaine, rang, hash, purge_avant)
            VALUES ('a0700000-0000-0000-0000-000000000701', 'journal_vente', 'officine', 1, '\x00', now());
            RAISE EXCEPTION 'ancre écrite hors purge';
        EXCEPTION WHEN raise_exception THEN
            ASSERT SQLERRM LIKE '%purge de conservation seulement%', SQLERRM;
        END;
        RAISE EXCEPTION USING ERRCODE = 'ZZ070';
    EXCEPTION WHEN SQLSTATE 'ZZ070' THEN NULL;
    END;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_anomalie_integrite WHERE nature = 'suppression_refusee'), 'essais annulés';
END $$;

-- ---- 5. Ouverture du verrou ; purge par lots de 2 lignes ----
DO $$
DECLARE r record; n int := 0; a cloud_journal_ancre;
BEGIN
    PERFORM cloud_regler_purge_journaux(true);
    ASSERT (SELECT purge_journaux_active FROM cloud_parametre) AND EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reglage_purge_journaux' AND detail LIKE '%OUVERTE%'), 'verrou ouvert, noté';
    CREATE TEMP TABLE t070_lots (k int, statut text, officine_id uuid, journal text, cle_chaine text, lignes bigint, termine boolean) ON COMMIT DROP;
    LOOP
        n := n + 1;
        SELECT * INTO r FROM cloud_purger_journaux_lot(2);
        INSERT INTO t070_lots VALUES (n, r.statut, r.officine_id, r.journal, r.cle_chaine, r.lignes, r.termine);
        EXIT WHEN r.statut <> 'lot' OR n > 500;
    END LOOP;
    ASSERT r.statut = 'termine', 'purge terminée : ' || r.statut;
    ASSERT (SELECT string_agg(journal || ':' || lignes || ':' || termine, ',' ORDER BY k) FROM t070_lots WHERE officine_id = 'a0700000-0000-0000-0000-000000000701')
         = 'journal_registre_psychotrope:2:true,journal_vente:2:false,journal_vente:2:true,journal_audit:2:false,journal_audit:1:true',
        'lots de A : ' || (SELECT string_agg(journal || ':' || lignes || ':' || termine, ',' ORDER BY k) FROM t070_lots WHERE officine_id = 'a0700000-0000-0000-0000-000000000701');
    -- Plus rien à faire : un nouvel appel le dit sans rien toucher
    SELECT * INTO r FROM cloud_purger_journaux_lot(2);
    ASSERT r.statut = 'termine', 'rappel : rien';

    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    ASSERT (SELECT string_agg(id::text, ',' ORDER BY id) FROM journal_vente) = '5,6', 'A : journal fiscal, rangs 5 et 6 gardés (frontière à minuit heure d''Algérie)';
    ASSERT (SELECT string_agg(id::text, ',' ORDER BY id) FROM journal_registre_psychotrope) = '3', 'A : registre, rang 3 gardé';
    ASSERT (SELECT string_agg(id::text, ',' ORDER BY id) FROM journal_audit) = '4,5', 'A : audit, lignes après la limite gardées';
    a := cloud_journal_ancre_de('journal_vente', 'officine');
    ASSERT a.rang = 4 AND a.ligne_id = 4 AND a.hash = (SELECT h FROM t070 WHERE cle = 'v4') AND a.date_ligne = (SELECT le FROM t070 WHERE cle = 'v4')
       AND a.lignes_purgees = 4 AND a.campagne_lignes = 0 AND a.purge_avant = cloud_journal_conservation_limite(), 'ancre du journal fiscal';
    ASSERT (cloud_journal_ancre_de('journal_registre_psychotrope', 'officine')).rang = 2, 'ancre du registre';
    ASSERT (cloud_journal_ancre_de('journal_audit', '')).lignes_purgees = 3 AND (cloud_journal_ancre_de('journal_audit', '')).rang IS NULL, 'ancre d''audit';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'journal_purge' AND officine_id = 'a0700000-0000-0000-0000-000000000701') = 3, 'une ligne au journal de sécurité par journal';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'journal_purge' AND officine_id = 'a0700000-0000-0000-0000-000000000701'
                   AND detail LIKE 'journal_vente (chaîne officine) : 4 ligne(s) purgée(s), datées du %' AND detail LIKE '%ancre : rang 4'), 'journal de sécurité : officine, journal, nombre, période';
    -- B : arrêt avant la version divergente (rang 3) ; C : jamais vérifiée, rien
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000702', true);
    ASSERT (SELECT string_agg(id::text, ',' ORDER BY id) FROM journal_vente) = '3,4' AND (cloud_journal_ancre_de('journal_vente', 'officine')).rang = 2, 'B : purgé jusqu''au rang 2';
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000703', true);
    ASSERT (SELECT count(*) FROM journal_vente) = 2 AND (cloud_journal_ancre_de('journal_vente', 'officine')).rang IS NULL, 'C : rien de purgé';
END $$;

-- ---- 6. Vérification après purge : complète et incrémentale OK (reprise à l'ancre), sceaux, croisée, tickets ----
DO $$
DECLARE r jsonb; e cloud_integrite_etat;
BEGIN
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    r := cloud_verifier_integrite(true);
    SELECT * INTO e FROM cloud_integrite_etat WHERE journal = 'journal_vente' AND cle_chaine = 'officine';
    ASSERT e.statut = 'ok' AND e.dernier_rang = 6, 'chaîne purgée puis vérifiée (complète) : ' || e.statut || ' ' || e.dernier_rang;
    ASSERT (SELECT statut = 'ok' AND dernier_rang = 3 FROM cloud_integrite_etat WHERE journal = 'journal_registre_psychotrope'), 'registre purgé puis vérifié';
    r := cloud_verifier_integrite(false);
    ASSERT (SELECT statut FROM cloud_integrite_etat WHERE journal = 'journal_vente') = 'ok', 'incrémentale';
    ASSERT (SELECT string_agg(sceau_id || ':' || statut, ',' ORDER BY sceau_id) FROM cloud_integrite_sceau) = '1:ok,2:ok', 'sceaux : statut gardé (rang 2), ancre (rang 4)';
    ASSERT (SELECT string_agg(nature || ':' || cle_ligne, ',') FROM cloud_anomalie_integrite) = 'vente_sans_ligne:T-000003',
        'aucune anomalie nouvelle (ni ligne manquante, ni vente 1 sans ligne, ni croisée) : '
        || coalesce((SELECT string_agg(nature || ':' || coalesce(cle_ligne, rang::text), ',') FROM cloud_anomalie_integrite), 'aucune');
    ASSERT r ->> 'statut' = 'anomalie', 'résumé : l''anomalie d''avant reste';
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000702', true);
    r := cloud_verifier_integrite(true);
    ASSERT (SELECT statut = 'ok' AND dernier_rang = 4 FROM cloud_integrite_etat WHERE journal = 'journal_vente'), 'B : vérifié depuis l''ancre';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_anomalie_integrite), 'B : aucune anomalie';

    -- Sceaux après purge : faux au rang de l'ancre → incohérent ; plus ancien jamais vérifié → non vérifiable
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    BEGIN
        INSERT INTO sceau_integrite (officine_id, id, sync_epoque, sync_numero, journal, cle_chaine, dernier_rang, dernier_id, dernier_hash)
        VALUES ('a0700000-0000-0000-0000-000000000701', 3, 1, 900, 'journal_vente', 'officine', 4, 4, '\xabcd'),
               ('a0700000-0000-0000-0000-000000000701', 4, 1, 901, 'journal_vente', 'officine', 1, 1, '\xabcd');
        PERFORM cloud_verifier_integrite(false);
        ASSERT (SELECT string_agg(sceau_id || ':' || statut, ',' ORDER BY sceau_id) FROM cloud_integrite_sceau WHERE sceau_id IN (3, 4)) = '3:incoherent,4:non_verifiable', 'sceaux après purge';
        ASSERT EXISTS (SELECT 1 FROM cloud_anomalie_integrite WHERE nature = 'sceau_incoherent' AND cle_ligne = 'sceau 3'), 'sceau faux au rang de l''ancre noté';
        RAISE EXCEPTION USING ERRCODE = 'ZZ070';
    EXCEPTION WHEN SQLSTATE 'ZZ070' THEN NULL;
    END;

    -- Altération d'une ligne gardée (après l'ancre) : détectée par la vérification complète
    BEGIN
        ALTER TABLE journal_vente DISABLE TRIGGER trg_cloud_integrite_ajout_seul;
        UPDATE journal_vente SET montant_ttc = 0.01 WHERE id = 6;
        ALTER TABLE journal_vente ENABLE TRIGGER trg_cloud_integrite_ajout_seul;
        PERFORM cloud_verifier_integrite(true);
        ASSERT EXISTS (SELECT 1 FROM cloud_anomalie_integrite WHERE nature = 'ligne_modifiee' AND rang = 6), 'altération après l''ancre détectée';
        ASSERT (SELECT statut || ':' || rang_rupture FROM cloud_integrite_etat WHERE journal = 'journal_vente') = 'rupture:6', 'rupture au rang 6';
        RAISE EXCEPTION USING ERRCODE = 'ZZ070';
    EXCEPTION WHEN SQLSTATE 'ZZ070' THEN NULL;
    END;
    -- Ancre falsifiée : le rang suivant ne s'y chaîne plus, détecté
    BEGIN
        PERFORM set_config('cloud.journal_purge', 'essai', true);
        UPDATE cloud_journal_ancre SET hash = sha256('\x01'::bytea) WHERE journal = 'journal_vente';
        PERFORM set_config('cloud.journal_purge', '', true);
        PERFORM cloud_verifier_integrite(true);
        ASSERT EXISTS (SELECT 1 FROM cloud_anomalie_integrite WHERE nature = 'chainage_rompu' AND rang = 5), 'ancre falsifiée détectée au rang 5';
        RAISE EXCEPTION USING ERRCODE = 'ZZ070';
    EXCEPTION WHEN SQLSTATE 'ZZ070' THEN NULL;
    END;
    ASSERT (SELECT statut FROM cloud_integrite_etat WHERE journal = 'journal_vente') = 'ok', 'essais annulés';
END $$;

-- ---- 7. Renvoi de lignes purgées (synchro, puis chargement complet) : ignorées, comptées, rien ne revient ; vérification inchangée ----
DO $$
DECLARE L timestamptz := cloud_journal_conservation_limite(); v jsonb; d record; f record; n bigint;
BEGIN
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    v := pg_temp.t070_vente(ARRAY(SELECT le FROM t070 WHERE cle LIKE 'v%' ORDER BY cle), ARRAY[NULL, 1, NULL, NULL, NULL, 2]::int[], 100);
    -- Lot 3 : lignes 1 et 6 du journal fiscal (1 purgée, 6 identique), audit 1 (purgée) et 99 (ancienne, jamais reçue)
    ASSERT pg_temp.t070_lot(3, jsonb_build_array(v -> 0, v -> 5) || pg_temp.t070_audit(ARRAY[1, 99], ARRAY[L - interval '3 years', L - interval '2 years'], 110)) = 'accepte', 'lot 3';
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    ASSERT (SELECT string_agg(id::text, ',' ORDER BY id) FROM journal_vente) = '5,6' AND (SELECT string_agg(id::text, ',' ORDER BY id) FROM journal_audit) = '4,5',
        'lignes purgées jamais remises';
    ASSERT (SELECT string_agg(journal || ':' || lignes, ',' ORDER BY journal) FROM cloud_journal_renvoi_ignore) = 'journal_audit:2,journal_vente:1', 'renvois comptés';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'journal_renvoi_ignore' AND officine_id = 'a0700000-0000-0000-0000-000000000701') = 2, 'trace par journal';
    -- Même renvoi : compte cumulé, trace une fois par jour
    ASSERT pg_temp.t070_lot(4, jsonb_build_array(v -> 1) || pg_temp.t070_audit(ARRAY[2], ARRAY[L - interval '2 years'], 120)) = 'accepte', 'lot 4';
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    ASSERT (SELECT string_agg(journal || ':' || lignes, ',' ORDER BY journal) FROM cloud_journal_renvoi_ignore) = 'journal_audit:3,journal_vente:2', 'renvois cumulés';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'journal_renvoi_ignore' AND officine_id = 'a0700000-0000-0000-0000-000000000701') = 2, 'trace une fois par jour';

    -- Chargement complet de l'époque 1 : instantané des 6 lignes ; les 4 purgées sont ignorées, aucune ligne absente
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO d FROM cloud_debut_chargement(1, 1, 500, 4, 'demande', ARRAY['journal_vente']);
    SELECT * INTO f FROM cloud_appliquer_lot(1, 5, repeat('7', 64), 'sync-v1', convert_to(jsonb_build_object('lignes',
        (SELECT jsonb_agg(x || jsonb_build_object('n', 500, 'op', 'instantane')) FROM jsonb_array_elements(v) x))::text, 'UTF8'));
    ASSERT f.statut = 'accepte', 'lot de l''instantané : ' || f.statut;
    SELECT * INTO f FROM cloud_fin_chargement(1, '{"journal_vente":6}');
    RESET ROLE;
    ASSERT f.absentes = 0, 'chargement : aucune ligne absente : ' || f.absentes;
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    ASSERT (SELECT string_agg(id || ':' || sync_chargement, ',' ORDER BY id) FROM journal_vente) = '5:1,6:1', 'lignes gardées vues par le chargement';
    ASSERT (SELECT lignes FROM cloud_journal_renvoi_ignore WHERE journal = 'journal_vente') = 6, 'instantané : 4 lignes purgées ignorées';
    PERFORM cloud_verifier_integrite(true);
    ASSERT (SELECT statut = 'ok' AND dernier_rang = 6 FROM cloud_integrite_etat WHERE journal = 'journal_vente'), 'vérification après renvoi et chargement';
    -- Ligne ancienne d'une officine sans purge (C : audit) : reçue normalement
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000703', true);
    ASSERT pg_temp.t070_lot(2, pg_temp.t070_audit(ARRAY[7], ARRAY[L - interval '5 years'], 10)) = 'accepte', 'lot 2 de C';
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000703', true);
    ASSERT (SELECT count(*) FROM journal_audit) = 1 AND NOT EXISTS (SELECT 1 FROM cloud_journal_renvoi_ignore), 'sans purge : ligne ancienne reçue';
END $$;

-- ---- 8. Purge automatique (janvier seulement), lots bruts sous verrou, fermeture ----
DO $$
DECLARE r record; l record;
BEGIN
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO r FROM cloud_purger_journaux_auto(1000);
    SELECT * INTO l FROM cloud_purger_lots_auto();
    RESET ROLE;
    ASSERT r.statut = CASE WHEN cloud_journal_purge_periode() THEN 'termine' ELSE 'hors_periode' END, 'purge automatique : ' || r.statut;
    ASSERT l.statut = CASE WHEN (SELECT purge_lots_active FROM cloud_parametre) THEN 'ok' ELSE 'ferme' END, 'lots bruts : verrou respecté : ' || l.statut;
    PERFORM cloud_regler_purge(true);
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO l FROM cloud_purger_lots_auto();
    RESET ROLE;
    ASSERT l.statut = 'ok', 'lots bruts : verrou ouvert : ' || l.statut;
    PERFORM cloud_regler_purge_journaux(false);
    SELECT * INTO r FROM cloud_purger_journaux_lot(2);
    ASSERT r.statut = 'ferme' AND EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reglage_purge_journaux' AND detail LIKE '%fermée%'), 'verrou refermé';
END $$;

-- ---- 9. Effacement d'une officine partie : ancres et renvois effacés avec elle ----
DO $$
DECLARE n bigint;
BEGIN
    UPDATE officine SET resiliee_le = now() - interval '20 years' WHERE id = 'a0700000-0000-0000-0000-000000000701';
    SELECT sum(lignes) INTO n FROM cloud_effacer_officine('a0700000-0000-0000-0000-000000000701', true, 'essai 070') x WHERE x.nom_table IN ('cloud_journal_ancre', 'cloud_journal_renvoi_ignore');
    ASSERT n = 5, 'ancres (3) et renvois (2) effacés : ' || coalesce(n::text, 'aucun');
    PERFORM set_config('app.officine_id', 'a0700000-0000-0000-0000-000000000701', true);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_journal_ancre) AND NOT EXISTS (SELECT 1 FROM journal_vente), 'officine effacée';
END $$;

\echo 'Tests 070 : tous réussis (transaction annulée)'
ROLLBACK;
