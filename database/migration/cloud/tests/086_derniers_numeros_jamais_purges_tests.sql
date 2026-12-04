-- =====================================================================
-- Tests du script 086 (dernier n° émis par officine et par série, jamais purgé), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/086_derniers_numeros_jamais_purges_tests.sql
-- Dates calculées depuis la limite de conservation du jour (cloud_journal_conservation_limite) : le test ne vieillit pas.
-- Structure et droits ; hors catalogue de conservation ; mise à jour à la réception (synchro, jamais en baisse, modification d'un n°) ;
-- cloisonnement par officine ; n° illisibles ignorés ; remplissage depuis les copies présentes ; PURGE des copies puis n° jamais réémis
-- (cloud_derniers_numeros, cloud_dernier_ticket) ; garde (baisse, suppression, TRUNCATE refusés) ; effacement d'une officine partie.
-- Sur une base qui a déjà des tables miroir datées avant la limite (autres officines), la purge du test les traite aussi, puis tout est annulé.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

-- Le script 086 doit déjà être passé (il porte son propre BEGIN/COMMIT) ; son rejeu est couvert par RejeuScriptsCentrauxTests
DO $$ BEGIN ASSERT to_regclass('public.cloud_numero_emis') IS NOT NULL, 'script 086 non passé'; END $$;

-- Depuis le script 073 (paiements sans vente purgés) : ce test remet, dans sa transaction annulée, les règles du 071 utilisées ici (comme le test 071)
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = to_regclass('public.cloud_conservation_miroir') AND attname = 'ordre_sans_mere' AND NOT attisdropped) THEN
        UPDATE cloud_conservation_miroir SET ordre_sans_mere = NULL, colonne_date = NULL WHERE nom_table = 'paiement';
        UPDATE cloud_conservation_miroir SET regle = 'a_verifier', ordre = NULL, colonne_date = NULL WHERE nom_table IN ('remise_automatique', 'rupture_grossiste');
        UPDATE cloud_conservation_miroir SET regle = 'mere', ordre = 230, colonne_date = 'cree_le' WHERE nom_table = 'registre_psychotrope';
        UPDATE cloud_conservation_miroir SET regle = 'mere', ordre = 240, colonne_date = 'cree_le' WHERE nom_table = 'forcage_alerte_psychotrope';
        UPDATE cloud_conservation_miroir SET regle = 'fille', mere = 'registre_psychotrope', lien = 'registre_id' WHERE nom_table = 'annulation_registre';
        UPDATE cloud_conservation_miroir SET regle = 'journal' WHERE nom_table = 'journal_registre_psychotrope';
        PERFORM cloud_conservation_miroir_appliquer();
    END IF;
END $$;

-- ---- Outils du test (schéma temporaire, annulés avec la transaction) ----
CREATE TEMP SEQUENCE t086_n;
CREATE FUNCTION pg_temp.ins(p_table text, p_donnees jsonb) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    EXECUTE format('INSERT INTO public.%1$I SELECT * FROM jsonb_populate_record(NULL::public.%1$I, $1)', p_table)
        USING p_donnees || jsonb_build_object('officine_id', cloud_officine_courante(), 'sync_epoque', 1, 'sync_numero', nextval('t086_n'), 'sync_recu_le', now());
END $$;
CREATE FUNCTION pg_temp.n(p_table text) RETURNS bigint
LANGUAGE plpgsql AS $$
DECLARE v bigint;
BEGIN
    EXECUTE format('SELECT count(*) FROM public.%I x WHERE x.officine_id = cloud_officine_courante()', p_table) INTO v;
    RETURN v;
END $$;
-- Table des derniers n° de l'officine courante, en une ligne : « avoir:2026=7 bon_sortie=3 … »
CREATE FUNCTION pg_temp.emis() RETURNS text
LANGUAGE sql AS $$
    SELECT coalesce(string_agg(serie || CASE WHEN annee > 0 THEN ':' || annee ELSE '' END || '=' || maximum, ' ' ORDER BY serie, annee), '')
    FROM cloud_numero_emis WHERE officine_id = cloud_officine_courante()
$$;
-- Résultat de cloud_derniers_numeros() en une ligne
CREATE FUNCTION pg_temp.numeros() RETURNS text
LANGUAGE sql AS $$
    SELECT coalesce(string_agg(compteur || coalesce(':' || annee, '') || '=' || maximum, ' ' ORDER BY compteur, annee), '') FROM cloud_derniers_numeros()
$$;
CREATE FUNCTION pg_temp.t086_lot(p_numero bigint, p_lignes jsonb) RETURNS text
LANGUAGE plpgsql AS $$
DECLARE r record;
BEGIN
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO r FROM cloud_appliquer_lot(1, p_numero, md5(p_lignes::text) || md5(p_numero::text), 'sync-v1', convert_to(jsonb_build_object('lignes', p_lignes)::text, 'UTF8'));
    RESET ROLE;
    RETURN r.statut;
END $$;
CREATE FUNCTION pg_temp.l(p_n bigint, p_table text, p_donnees jsonb, p_op text DEFAULT 'creation') RETURNS jsonb
LANGUAGE sql AS $$
    SELECT jsonb_build_object('n', p_n, 'table', p_table, 'id', coalesce(p_donnees ->> 'id', p_donnees ->> 'ordre_id'), 'op', p_op, 'donnees', p_donnees)
$$;

-- ---- 1. Structure, droits, hors catalogue de conservation ----
DO $$
DECLARE t text; f text; n int;
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_conservation_miroir WHERE nom_table = 'cloud_numero_emis')
       AND NOT EXISTS (SELECT 1 FROM cloud_table_miroir WHERE nom_table = 'cloud_numero_emis'),
        'la table n''est ni une table miroir ni dans le catalogue de conservation : aucune purge ne la lit';
    ASSERT (SELECT relrowsecurity AND relforcerowsecurity FROM pg_class WHERE oid = 'public.cloud_numero_emis'::regclass), 'RLS forcée';
    ASSERT EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public.cloud_numero_emis'::regclass AND polname = 'cloisonnement'), 'politique de cloisonnement';
    FOREACH t IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat', 'public'] LOOP
        ASSERT NOT has_table_privilege(t, 'cloud_numero_emis', 'SELECT') AND NOT has_table_privilege(t, 'cloud_numero_emis', 'INSERT')
           AND NOT has_table_privilege(t, 'cloud_numero_emis', 'UPDATE') AND NOT has_table_privilege(t, 'cloud_numero_emis', 'DELETE'), t || ' : aucun droit sur la table';
    END LOOP;
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_derniers_numeros()', 'EXECUTE') AND has_function_privilege('pharma_cloud_api', 'cloud_dernier_ticket()', 'EXECUTE'),
        'API : les deux fonctions de la route';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_derniers_numeros()', 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_dernier_ticket()', 'EXECUTE'),
        'écrans : aucun droit';
    FOREACH f IN ARRAY ARRAY['cloud_numero_emis_recalculer()', 'cloud_numero_emis_noter(uuid, text, integer, bigint)', 'cloud_numeros_lus()', 'cloud_ticket_lu()',
                             'cloud_numero_emis_declencheur()', 'cloud_numero_emis_declencheur_ligne()', 'cloud_numero_emis_garde()'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_api', f, 'EXECUTE') AND NOT has_function_privilege('public', f, 'EXECUTE'), f || ' : propriétaire seulement';
    END LOOP;
    -- Sept tables suivies, deux déclencheurs chacune (insertion : instruction ; modification du n° : ligne)
    SELECT count(*) INTO n FROM pg_trigger WHERE tgname IN ('trg_cloud_numero_emis_ins', 'trg_cloud_numero_emis_maj') AND NOT tgisinternal AND tgenabled = 'O'
        AND tgrelid::regclass::text IN ('vente', 'facture_client', 'commande_fournisseur', 'retour_fournisseur', 'paiement', 'reglement_fournisseur', 'mouvement_tiroir');
    ASSERT n = 14, 'déclencheurs de réception : ' || n;
    ASSERT 'cloud_numero_emis' = ANY (cloud_effacement_tables_techniques())
       AND (cloud_effacement_tables_techniques())[cardinality(cloud_effacement_tables_techniques())] = 'officine_epoque', 'effacement : table comprise, époques en dernier';
    -- Séries et année contrôlées (officine courante posée : la sécurité par ligne laisse passer, les contraintes jugent)
    PERFORM set_config('app.officine_id', '99860000-0000-0000-0000-000000000860', true);
    BEGIN
        INSERT INTO cloud_numero_emis (officine_id, serie, annee, maximum) VALUES ('99860000-0000-0000-0000-000000000860', 'inconnue', 0, 1);
        RAISE EXCEPTION 'série inconnue acceptée';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN
        INSERT INTO cloud_numero_emis (officine_id, serie, annee, maximum) VALUES ('99860000-0000-0000-0000-000000000860', 'facture', 0, 1);
        RAISE EXCEPTION 'facture sans année acceptée';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN
        INSERT INTO cloud_numero_emis (officine_id, serie, annee, maximum) VALUES ('99860000-0000-0000-0000-000000000860', 'commande', 2026, 1);
        RAISE EXCEPTION 'commande avec année acceptée';
    EXCEPTION WHEN check_violation THEN NULL; END;
END $$;

INSERT INTO officine (id, libelle) VALUES ('a0860000-0000-0000-0000-000000000861', 'Essai 086 A'), ('b0860000-0000-0000-0000-000000000862', 'Essai 086 B');

-- ---- 2. Réception : la table suit les lots (synchro), par officine ----
DO $$
BEGIN
    PERFORM set_config('app.officine_id', 'a0860000-0000-0000-0000-000000000861', true);
    ASSERT pg_temp.emis() = '' AND pg_temp.numeros() = '', 'officine neuve : rien';
    ASSERT pg_temp.t086_lot(1, jsonb_build_array(
        pg_temp.l(1, 'compteur_ticket', jsonb_build_object('id', 1, 'prefixe', 'T-', 'dernier_numero', 0, 'premier_numero_continu', 1)),
        pg_temp.l(2, 'facture_client', jsonb_build_object('id', 1, 'type', 'facture', 'numero', 'F-2025-0099')),
        pg_temp.l(3, 'facture_client', jsonb_build_object('id', 2, 'type', 'facture', 'numero', 'F-2026-0135')),
        pg_temp.l(4, 'facture_client', jsonb_build_object('id', 3, 'type', 'avoir', 'numero', 'AV-2026-0007')),
        pg_temp.l(5, 'facture_client', jsonb_build_object('id', 4, 'type', 'facture', 'numero', 'F-ESSAI')),
        pg_temp.l(6, 'commande_fournisseur', jsonb_build_object('id', 1, 'numero', 'C-000041')),
        pg_temp.l(7, 'retour_fournisseur', jsonb_build_object('id', 1, 'numero', 'R-000005')),
        pg_temp.l(8, 'paiement', jsonb_build_object('id', 1, 'numero_recu', 'RC-000077')),
        pg_temp.l(9, 'reglement_fournisseur', jsonb_build_object('id', 1, 'numero', 'RG-000008')),
        pg_temp.l(10, 'mouvement_tiroir', jsonb_build_object('id', 1, 'numero', 'BS-000003')),
        pg_temp.l(11, 'vente', jsonb_build_object('id', 1, 'numero', 'T-000900', 'statut', 'validee')),
        pg_temp.l(12, 'vente', jsonb_build_object('id', 2, 'numero', 'T-000005', 'statut', 'validee')),
        pg_temp.l(13, 'vente', jsonb_build_object('id', 3, 'numero', 'X-000999', 'statut', 'validee')))) = 'accepte', 'lot A reçu';
    ASSERT pg_temp.emis() = 'avoir:2026=7 bon_sortie=3 commande=41 facture:2025=99 facture:2026=135 recu=77 reglement=8 retour=5 ticket=900',
        'table de A (n° illisible et autre préfixe ignorés) : ' || pg_temp.emis();
    ASSERT pg_temp.numeros() = 'avoir:2026=7 bon_sortie=3 commande=41 facture:2025=99 facture:2026=135 recu=77 reglement=8 retour=5', 'route : documents : ' || pg_temp.numeros();
    ASSERT cloud_dernier_ticket() = 900, 'route : ticket';
    -- Un lot plus bas ne fait pas baisser ; un lot plus haut fait monter ; une modification de n° compte aussi
    ASSERT pg_temp.t086_lot(2, jsonb_build_array(
        pg_temp.l(1, 'commande_fournisseur', jsonb_build_object('id', 2, 'numero', 'C-000010')),
        pg_temp.l(2, 'retour_fournisseur', jsonb_build_object('id', 2, 'numero', 'R-000006')),
        pg_temp.l(3, 'vente', jsonb_build_object('id', 4, 'numero', 'T-000001', 'statut', 'validee')))) = 'accepte', 'lot A 2';
    ASSERT pg_temp.emis() = 'avoir:2026=7 bon_sortie=3 commande=41 facture:2025=99 facture:2026=135 recu=77 reglement=8 retour=6 ticket=900', 'jamais en baisse : ' || pg_temp.emis();
    ASSERT pg_temp.t086_lot(3, jsonb_build_array(
        pg_temp.l(5, 'commande_fournisseur', jsonb_build_object('id', 2, 'numero', 'C-000050'), 'modification'))) = 'accepte', 'lot A 3';
    ASSERT pg_temp.emis() LIKE '%commande=50 %', 'n° modifié : ' || pg_temp.emis();
    -- Officine B : séries propres
    PERFORM set_config('app.officine_id', 'b0860000-0000-0000-0000-000000000862', true);
    ASSERT pg_temp.t086_lot(1, jsonb_build_array(
        pg_temp.l(1, 'facture_client', jsonb_build_object('id', 1, 'type', 'facture', 'numero', 'F-2026-0999')),
        pg_temp.l(2, 'commande_fournisseur', jsonb_build_object('id', 1, 'numero', 'C-000999')))) = 'accepte', 'lot B reçu';
    ASSERT pg_temp.emis() = 'commande=999 facture:2026=999', 'table de B : ' || pg_temp.emis();
    PERFORM set_config('app.officine_id', 'a0860000-0000-0000-0000-000000000861', true);
    ASSERT pg_temp.emis() LIKE 'avoir:2026=7 %' AND pg_temp.emis() NOT LIKE '%999%', 'cloisonnement : A ne voit pas B';
END $$;

-- ---- 3. Garde : baisse, suppression et vidage refusés ----
DO $$
BEGIN
    PERFORM set_config('app.officine_id', 'a0860000-0000-0000-0000-000000000861', true);
    BEGIN
        UPDATE cloud_numero_emis SET maximum = maximum - 1 WHERE serie = 'commande';
        RAISE EXCEPTION 'baisse acceptée';
    EXCEPTION WHEN raise_exception THEN
        ASSERT SQLERRM LIKE '%ne baisse jamais%', SQLERRM;
    END;
    BEGIN
        UPDATE cloud_numero_emis SET annee = 2030 WHERE serie = 'facture' AND annee = 2025;
        RAISE EXCEPTION 'clé modifiée';
    EXCEPTION WHEN raise_exception THEN
        ASSERT SQLERRM LIKE '%non modifiable%', SQLERRM;
    END;
    BEGIN
        DELETE FROM cloud_numero_emis WHERE serie = 'commande';
        RAISE EXCEPTION 'suppression acceptée';
    EXCEPTION WHEN raise_exception THEN
        ASSERT SQLERRM LIKE '%jamais supprimée%', SQLERRM;
    END;
    BEGIN
        TRUNCATE cloud_numero_emis;
        RAISE EXCEPTION 'vidage accepté';
    EXCEPTION WHEN raise_exception THEN
        NULL;   -- refusé par cloud_ajout_seul()
    END;
    UPDATE cloud_numero_emis SET maximum = maximum + 1, mis_a_jour_le = now() WHERE serie = 'commande' AND officine_id = 'a0860000-0000-0000-0000-000000000861';
    UPDATE cloud_numero_emis SET maximum = maximum - 1 WHERE serie = 'commande' AND officine_id = 'b0860000-0000-0000-0000-000000000862' AND false;   -- aucune ligne : pas d'erreur
    PERFORM cloud_numero_emis_noter('a0860000-0000-0000-0000-000000000861', 'commande', 0, 3);
    ASSERT pg_temp.emis() LIKE '%commande=51 %', 'hausse permise, noter() plus bas sans effet : ' || pg_temp.emis();
    -- Sous le rôle de l'API : aucun accès direct
    SET LOCAL ROLE pharma_cloud_api;
    BEGIN
        PERFORM count(*) FROM cloud_numero_emis;
        RAISE EXCEPTION 'lecture directe acceptée';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    RESET ROLE;
END $$;

-- ---- 4. Remplissage depuis les copies présentes (déclencheurs coupés le temps d'écrire les copies de l'officine C) ----
INSERT INTO officine (id, libelle) VALUES ('c0860000-0000-0000-0000-000000000863', 'Essai 086 C');
ALTER TABLE commande_fournisseur DISABLE TRIGGER trg_cloud_numero_emis_ins;
ALTER TABLE facture_client DISABLE TRIGGER trg_cloud_numero_emis_ins;
ALTER TABLE vente DISABLE TRIGGER trg_cloud_numero_emis_ins;
DO $$
BEGIN
    PERFORM set_config('app.officine_id', 'c0860000-0000-0000-0000-000000000863', true);
    PERFORM pg_temp.ins('commande_fournisseur', jsonb_build_object('id', 1, 'numero', 'C-000120'));
    PERFORM pg_temp.ins('facture_client', jsonb_build_object('id', 1, 'type', 'facture', 'numero', 'F-2024-0031'));
    PERFORM pg_temp.ins('vente', jsonb_build_object('id', 1, 'numero', 'T-000044', 'statut', 'validee'));
    ASSERT pg_temp.emis() = '', 'déclencheurs coupés : table vide';
    ASSERT cloud_numero_emis_recalculer() = 3, 'trois séries lues';
    ASSERT pg_temp.emis() = 'commande=120 facture:2024=31 ticket=44', 'remplissage : ' || pg_temp.emis();
    ASSERT cloud_numero_emis_recalculer() = 3 AND pg_temp.emis() = 'commande=120 facture:2024=31 ticket=44', 'remplissage rejouable, sans changement';
END $$;
ALTER TABLE commande_fournisseur ENABLE TRIGGER trg_cloud_numero_emis_ins;
ALTER TABLE facture_client ENABLE TRIGGER trg_cloud_numero_emis_ins;
ALTER TABLE vente ENABLE TRIGGER trg_cloud_numero_emis_ins;

-- ---- 5. PURGE des copies puis n° jamais réémis (officine D : documents de plus de 6 ans) ----
INSERT INTO officine (id, libelle) VALUES ('d0860000-0000-0000-0000-000000000864', 'Essai 086 D');
DO $$
DECLARE L timestamptz := cloud_journal_conservation_limite(); a1 constant interval := interval '1 year';
BEGIN
    PERFORM set_config('app.officine_id', 'd0860000-0000-0000-0000-000000000864', true);
    PERFORM pg_temp.ins('compteur_ticket', jsonb_build_object('id', 1, 'prefixe', 'T-', 'dernier_numero', 900, 'premier_numero_continu', 1, 'mis_en_service_le', L - 8 * a1));
    -- Ticket 900 très ancien (purgeable) avec son encaissement RC-, ticket 12 récent (gardé)
    PERFORM pg_temp.ins('vente', jsonb_build_object('id', 1, 'numero', 'T-000900', 'statut', 'validee', 'date_vente', L - 2 * a1));
    PERFORM pg_temp.ins('vente', jsonb_build_object('id', 2, 'numero', 'T-000012', 'statut', 'validee', 'date_vente', L + interval '1 day'));
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 1, 'vente_id', 1, 'mode', 'especes', 'montant', 10, 'numero_recu', 'RC-000500', 'cree_le', L - 2 * a1));
    -- Facture payée ancienne (F-2019-0042) et avoir ; facture récente d'une autre année
    PERFORM pg_temp.ins('facture_client', jsonb_build_object('id', 1, 'type', 'facture', 'numero', 'F-2019-0042', 'statut', 'emise', 'date_facture', ((L - 3 * a1) AT TIME ZONE 'Africa/Algiers')::date,
        'montant_ttc', 100, 'deja_paye', 100, 'cree_le', L - 3 * a1));
    PERFORM pg_temp.ins('facture_client', jsonb_build_object('id', 2, 'type', 'facture', 'numero', 'F-2026-0003', 'statut', 'emise', 'date_facture', ((L + interval '1 day') AT TIME ZONE 'Africa/Algiers')::date,
        'montant_ttc', 100, 'deja_paye', 0, 'cree_le', L + interval '1 day'));
    -- Fournisseur : commande, retour, règlement anciens
    PERFORM pg_temp.ins('commande_fournisseur', jsonb_build_object('id', 1, 'numero', 'C-000777', 'date_commande', L - 2 * a1));
    PERFORM pg_temp.ins('retour_fournisseur', jsonb_build_object('id', 1, 'numero', 'R-000333', 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('reglement_fournisseur', jsonb_build_object('id', 1, 'numero', 'RG-000019', 'date_reglement', ((L - 2 * a1) AT TIME ZONE 'Africa/Algiers')::date, 'montant', 50, 'statut', 'valide'));
    -- Caisse : session fermée ancienne et sa sortie de tiroir BS-
    PERFORM pg_temp.ins('session_caisse', jsonb_build_object('id', 1, 'ouverte_le', L - 2 * a1 - interval '1 hour', 'fermee_le', L - 2 * a1, 'montant_compte', 0));
    PERFORM pg_temp.ins('mouvement_tiroir', jsonb_build_object('id', 1, 'session_caisse_id', 1, 'numero', 'BS-000011', 'cree_le', L - 2 * a1));
END $$;
DO $$
DECLARE r record; n int := 0; v_avant text;
BEGIN
    PERFORM set_config('app.officine_id', 'd0860000-0000-0000-0000-000000000864', true);
    -- Les déclencheurs ont noté chaque série à l'écriture des copies
    ASSERT pg_temp.emis() = 'bon_sortie=11 commande=777 facture:2019=42 facture:2026=3 recu=500 reglement=19 retour=333 ticket=900', 'avant la purge : ' || pg_temp.emis();
    v_avant := pg_temp.numeros();
    -- Purge de conservation par lots de 2, verrou ouvert
    PERFORM cloud_regler_purge_miroir(true);
    LOOP
        n := n + 1;
        SELECT * INTO r FROM cloud_purger_miroir_lot(2);
        EXIT WHEN r.statut <> 'lot' OR n > 2000;
    END LOOP;
    ASSERT r.statut = 'termine', 'purge terminée : ' || r.statut;
    PERFORM set_config('app.officine_id', 'd0860000-0000-0000-0000-000000000864', true);
    -- Les copies anciennes ont bien disparu (le test a une valeur)
    ASSERT pg_temp.n('commande_fournisseur') = 0 AND pg_temp.n('retour_fournisseur') = 0 AND pg_temp.n('reglement_fournisseur') = 0 AND pg_temp.n('mouvement_tiroir') = 0
       AND pg_temp.n('paiement') = 0 AND pg_temp.n('facture_client') = 1 AND pg_temp.n('vente') = 1
       AND NOT EXISTS (SELECT 1 FROM vente WHERE officine_id = cloud_officine_courante() AND numero = 'T-000900')
       AND NOT EXISTS (SELECT 1 FROM facture_client WHERE officine_id = cloud_officine_courante() AND numero = 'F-2019-0042'),
        'copies anciennes purgées : commande ' || pg_temp.n('commande_fournisseur') || ', facture ' || pg_temp.n('facture_client') || ', vente ' || pg_temp.n('vente')
        || ', paiement ' || pg_temp.n('paiement') || ', tiroir ' || pg_temp.n('mouvement_tiroir');
    -- Aucun n° réémis : la table n'a pas bougé, la route rend les mêmes plus grands n° qu'avant la purge
    ASSERT pg_temp.emis() = 'bon_sortie=11 commande=777 facture:2019=42 facture:2026=3 recu=500 reglement=19 retour=333 ticket=900', 'table intacte après la purge : ' || pg_temp.emis();
    ASSERT pg_temp.numeros() = v_avant, 'cloud_derniers_numeros inchangée : ' || pg_temp.numeros() || ' / ' || v_avant;
    ASSERT pg_temp.numeros() LIKE '%commande=777%' AND pg_temp.numeros() LIKE '%facture:2019=42%' AND pg_temp.numeros() LIKE '%recu=500%'
       AND pg_temp.numeros() LIKE '%bon_sortie=11%' AND pg_temp.numeros() LIKE '%reglement=19%' AND pg_temp.numeros() LIKE '%retour=333%', 'route : tous les n° purgés restent connus';
    -- Ticket : le plus grand ticket (900) était purgé ; la présente (12) est plus petite
    ASSERT cloud_dernier_ticket() = 900, 'dernier ticket : ' || cloud_dernier_ticket();
    -- Preuve : les copies présentes seules ne suffiraient plus (commande purgée)
    ASSERT (SELECT max(l.maximum) FROM cloud_numeros_lus() l WHERE l.compteur = 'commande') IS NULL, 'les copies présentes ne connaissent plus la commande : la table seule la garde';
    -- Un nouveau document reçu après la purge continue la série
    PERFORM set_config('app.officine_id', 'd0860000-0000-0000-0000-000000000864', true);
    ASSERT pg_temp.t086_lot(1, jsonb_build_array(pg_temp.l(1, 'commande_fournisseur', jsonb_build_object('id', 2, 'numero', 'C-000778')))) = 'accepte', 'nouvelle commande';
    ASSERT pg_temp.numeros() LIKE '%commande=778%', 'série continuée : ' || pg_temp.numeros();
    -- Renvoi d'une ancienne commande (C-000100) après la purge : ignorée ou reçue, mais la table ne baisse jamais
    PERFORM pg_temp.t086_lot(2, jsonb_build_array(pg_temp.l(1, 'commande_fournisseur', jsonb_build_object('id', 3, 'numero', 'C-000100', 'date_commande', cloud_journal_conservation_limite() - interval '2 years'))));
    ASSERT pg_temp.emis() LIKE '%commande=778%', 'jamais en baisse après un renvoi : ' || pg_temp.emis();
END $$;

-- ---- 6. Effacement d'une officine partie : la table est effacée avec elle ----
DO $$
DECLARE n bigint;
BEGIN
    UPDATE officine SET resiliee_le = now() - interval '20 years' WHERE id = 'd0860000-0000-0000-0000-000000000864';
    SELECT sum(lignes) INTO n FROM cloud_effacer_officine('d0860000-0000-0000-0000-000000000864', true, 'essai 086') x WHERE x.nom_table = 'cloud_numero_emis';
    ASSERT n > 0, 'lignes effacées : ' || coalesce(n::text, 'null');
    PERFORM set_config('app.officine_id', 'd0860000-0000-0000-0000-000000000864', true);
    ASSERT pg_temp.emis() = '' AND pg_temp.n('vente') = 0, 'officine effacée';
    -- Les autres officines gardent leurs n°
    PERFORM set_config('app.officine_id', 'a0860000-0000-0000-0000-000000000861', true);
    ASSERT pg_temp.emis() LIKE 'avoir:2026=7 %', 'A intacte';
END $$;

ROLLBACK;
\echo '086 : tous réussis'
