-- =====================================================================
-- Tests du script 071 (conservation des tables miroir au central, ajout seul de journal_audit), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/071_conservation_tables_miroir_tests.sql
-- Dates calculées depuis la limite de conservation du jour (cloud_journal_conservation_limite) : le test ne vieillit pas.
-- Catalogue (toutes les tables miroir classées, règles, liens, colonnes date) ; droits ; verrou fermé par défaut ; simulation ; purge par
-- lots de 2 (filles avant mères, frontière d'heure d'Algérie, exceptions : crédit non soldé / soldé avant la limite, avoir non consommé /
-- consommé, chèque non remis / remis, part organisme sur bordereau non soldé / soldé, vente annulée, facture non réglée / réglée, lot et
-- boîte épuisés, prêt terminé / en cours, réception non réglée et son règlement, session ouverte, fille sans mère, fiches) ; ancres et
-- journal de sécurité ; passe faite une fois par limite ; tickets purgés non signalés manquants ; dernier ticket et maximums ;
-- renvoi d'une ligne purgée ignoré et compté (synchro et chargement complet, lignes absentes inchangées) ; officine sans purge ;
-- ajout seul de journal_audit ; ancre écrite hors purge refusée ; effacement d'une officine partie.
-- Sur une base qui a déjà des tables miroir datées avant la limite (autres officines), la purge du test les traite aussi, puis tout est annulé.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

-- Depuis le script 073 (paiements sans vente, remises, ruptures purgés ; registre gardé) : ce test du mécanisme du 071 remet les
-- règles du 071, dans sa transaction annulée (le 073 a ses propres tests)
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
CREATE TEMP SEQUENCE t071_n;
-- Ligne d'une table miroir écrite par le propriétaire pour l'officine courante
CREATE FUNCTION pg_temp.ins(p_table text, p_donnees jsonb) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    EXECUTE format('INSERT INTO public.%1$I SELECT * FROM jsonb_populate_record(NULL::public.%1$I, $1)', p_table)
        USING p_donnees || jsonb_build_object('officine_id', cloud_officine_courante(), 'sync_epoque', 1, 'sync_numero', nextval('t071_n'), 'sync_recu_le', now());
END $$;
CREATE FUNCTION pg_temp.ids(p_table text) RETURNS text
LANGUAGE plpgsql AS $$
DECLARE v text;
BEGIN
    EXECUTE format('SELECT coalesce(string_agg(x.id::text, '','' ORDER BY x.id), '''') FROM public.%I x WHERE x.officine_id = cloud_officine_courante()', p_table) INTO v;
    RETURN v;
END $$;
CREATE FUNCTION pg_temp.n(p_table text) RETURNS bigint
LANGUAGE plpgsql AS $$
DECLARE v bigint;
BEGIN
    EXECUTE format('SELECT count(*) FROM public.%I x WHERE x.officine_id = cloud_officine_courante()', p_table) INTO v;
    RETURN v;
END $$;
-- Lot de synchronisation déposé par l'API (époque 1)
CREATE FUNCTION pg_temp.t071_lot(p_numero bigint, p_lignes jsonb) RETURNS text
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

-- ---- 1. Catalogue, règles, droits, structure ----
DO $$
DECLARE c record; g record; t text; f text;
BEGIN
    ASSERT NOT EXISTS (SELECT m.nom_table FROM cloud_table_miroir m EXCEPT SELECT k.nom_table FROM cloud_conservation_miroir k),
        'tables miroir sans règle de conservation : ' || (SELECT string_agg(x, ', ') FROM (SELECT m.nom_table AS x FROM cloud_table_miroir m EXCEPT SELECT k.nom_table FROM cloud_conservation_miroir k) z);
    FOR c IN SELECT * FROM cloud_conservation_miroir WHERE regle IN ('mere', 'fille') LOOP
        ASSERT to_regclass('public.' || c.nom_table) IS NOT NULL, c.nom_table || ' : table absente';
        IF c.regle = 'mere' THEN
            SELECT * INTO g FROM cloud_miroir_regle(c.nom_table);
            ASSERT g.prefiltre IS NOT NULL AND g.reference IS NOT NULL AND g.condition IS NOT NULL, c.nom_table || ' : règle complète';
            ASSERT g.mode <> 'curseur' OR (SELECT cle FROM cloud_table_miroir WHERE nom_table = c.nom_table) = ARRAY['id'], c.nom_table || ' : curseur sur id';
        ELSE
            ASSERT EXISTS (SELECT 1 FROM cloud_conservation_miroir m WHERE m.nom_table = c.mere AND m.regle IN ('mere', 'fille')), c.nom_table || ' : mère classée';
            ASSERT (SELECT cle FROM cloud_table_miroir WHERE nom_table = c.mere) = ARRAY['id'], c.nom_table || ' : mère à clé id';
            ASSERT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = ('public.' || c.nom_table)::regclass AND attname = c.lien AND NOT attisdropped), c.nom_table || ' : lien ' || c.lien;
        END IF;
        IF c.colonne_date IS NOT NULL THEN
            ASSERT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = ('public.' || c.nom_table)::regclass AND attname = c.colonne_date AND NOT attisdropped), c.nom_table || ' : date ' || c.colonne_date;
        END IF;
        ASSERT EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = ('public.' || c.nom_table)::regclass AND tgname = 'trg_cloud_miroir_renvoi_filtre' AND tgenabled = 'O')
           AND EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = ('public.' || c.nom_table)::regclass AND tgname = 'trg_cloud_miroir_renvoi_compter' AND tgenabled = 'O'),
            c.nom_table || ' : filtre de renvoi';
    END LOOP;
    -- Fiches et paramètres gardés, sans déclencheur ; journaux au 070
    FOREACH t IN ARRAY ARRAY['patient', 'produit', 'medecin', 'fournisseur', 'utilisateur', 'role', 'parametre_caisse', 'credit_ouverture', 'cloture_fiscale', 'compteur_ticket'] LOOP
        ASSERT (SELECT regle FROM cloud_conservation_miroir WHERE nom_table = t) = 'garde', t || ' : gardée sans limite';
        ASSERT NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = ('public.' || t)::regclass AND tgname = 'trg_cloud_miroir_renvoi_filtre'), t || ' : sans filtre';
    END LOOP;
    ASSERT (SELECT count(*) FROM cloud_conservation_miroir WHERE regle = 'journal') = 3, 'journaux du 070';
    -- Verrou fermé par défaut ; droits : l'API ne reçoit que la purge automatique ; aucune table
    ASSERT (SELECT column_default FROM information_schema.columns WHERE table_name = 'cloud_parametre' AND column_name = 'purge_miroir_active') = 'false', 'verrou fermé par défaut';
    FOREACH t IN ARRAY ARRAY['cloud_miroir_ancre', 'cloud_conservation_miroir'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_api', t, 'SELECT') AND NOT has_table_privilege('pharma_cloud_api', t, 'INSERT')
           AND NOT has_table_privilege('pharma_cloud_ecrans', t, 'SELECT') AND NOT has_table_privilege('pharma_cloud_etat', t, 'SELECT')
           AND NOT has_table_privilege('public', t, 'SELECT'), t || ' : aucun droit';
    END LOOP;
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_purger_miroir_auto(integer)', 'EXECUTE')
       AND has_function_privilege('pharma_cloud_api', 'cloud_dernier_ticket()', 'EXECUTE') AND has_function_privilege('pharma_cloud_api', 'cloud_maximums_officine()', 'EXECUTE'),
        'API : purge automatique, dernier ticket, maximums';
    FOREACH f IN ARRAY ARRAY['cloud_purger_miroir_lot(integer)', 'cloud_purger_miroir_simulation()', 'cloud_regler_purge_miroir(boolean)',
                             'cloud_miroir_purger_table(uuid, text, timestamptz, integer)', 'cloud_miroir_supprimer(uuid, text, bigint[], timestamptz)',
                             'cloud_miroir_ancre_lue(uuid, text)', 'cloud_journal_purger_audit(uuid, timestamptz, integer)'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_api', f, 'EXECUTE') AND NOT has_function_privilege('public', f, 'EXECUTE'), f || ' : propriétaire seulement';
    END LOOP;
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_purger_miroir_auto(integer)', 'EXECUTE'), 'purge auto : pas les écrans';
    -- REINDEX CONCURRENTLY des BRIN des journaux par le service : droit MAINTAIN sur les trois journaux seulement
    ASSERT has_table_privilege('pharma_cloud_api', 'journal_vente', 'MAINTAIN') AND has_table_privilege('pharma_cloud_api', 'journal_audit', 'MAINTAIN')
       AND has_table_privilege('pharma_cloud_api', 'journal_registre_psychotrope', 'MAINTAIN') AND NOT has_table_privilege('pharma_cloud_api', 'vente', 'MAINTAIN'), 'MAINTAIN';
    -- journal_audit : ajout seul
    ASSERT EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = 'public.journal_audit'::regclass AND tgname = 'trg_cloud_journal_audit_ajout_seul' AND tgenabled = 'O')
       AND EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = 'public.journal_audit'::regclass AND tgname = 'trg_cloud_journal_audit_non_vidable'), 'journal_audit : ajout seul';
    -- Index valides ; effacement d'une officine partie : ancres comprises, époques en dernier
    ASSERT (SELECT count(*) FROM pg_index x JOIN pg_class pc ON pc.oid = x.indexrelid WHERE pc.relname LIKE 'ix_conservation_%' AND x.indisvalid) = 24, 'index de conservation';   -- 24e : mouvement_detail (script 140)
    ASSERT 'cloud_miroir_ancre' = ANY (cloud_effacement_tables_techniques())
       AND (cloud_effacement_tables_techniques())[cardinality(cloud_effacement_tables_techniques())] = 'officine_epoque', 'effacement : ancres comprises';
    -- Instant d'une date : minuit heure d'Algérie
    ASSERT cloud_conservation_instant(date '2020-01-01') = timestamptz '2020-01-01 00:00+01', 'date lue à minuit, heure d''Algérie';
END $$;

-- ---- 2. Données de l'officine A ----
INSERT INTO officine (id, libelle) VALUES ('a0710000-0000-0000-0000-000000000711', 'Essai 071 A');
DO $$
DECLARE L timestamptz := cloud_journal_conservation_limite(); a1 constant interval := interval '1 year'; i int;
BEGIN
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000711', true);
    PERFORM pg_temp.ins('compteur_ticket', jsonb_build_object('id', 1, 'prefixe', 'T-', 'dernier_numero', 12, 'premier_numero_continu', 1, 'mis_en_service_le', L - 3 * a1));
    PERFORM pg_temp.ins('patient', jsonb_build_object('id', 'P-1', 'cree_le', L - 5 * a1));
    -- Ventes 1 à 12 (T-000001 …), validées sauf la 11 (annulée)
    FOR i IN 1 .. 12 LOOP
        PERFORM pg_temp.ins('vente', jsonb_build_object('id', i, 'numero', 'T-' || lpad(i::text, 6, '0'), 'statut', CASE WHEN i = 11 THEN 'annulee' ELSE 'validee' END,
            'date_vente', CASE i WHEN 1 THEN L - 2 * a1 WHEN 6 THEN L - interval '1 hour' WHEN 7 THEN L + interval '1 hour' ELSE L - a1 END,
            'patient_id', CASE i WHEN 2 THEN 'P-1' WHEN 3 THEN 'P-2' WHEN 10 THEN 'P-3' END,
            'part_organisme', CASE i WHEN 8 THEN 100 WHEN 9 THEN 50 WHEN 11 THEN 40 ELSE 0 END));
    END LOOP;
    -- 1 : filles (lignes, paiement, retour et sa ligne)
    PERFORM pg_temp.ins('ligne_vente', jsonb_build_object('id', 101, 'vente_id', 1, 'quantite', 1));
    PERFORM pg_temp.ins('ligne_vente', jsonb_build_object('id', 102, 'vente_id', 1, 'quantite', 2));
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 201, 'vente_id', 1, 'mode', 'especes', 'montant', 10, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('retour_client', jsonb_build_object('id', 301, 'vente_id', 1, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('retour_client_ligne', jsonb_build_object('id', 401, 'retour_id', 301, 'quantite', 1));
    -- 2 : crédit non soldé (P-1) ; 3 : crédit soldé avant la limite (P-2), imputation
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 501, 'patient_id', 'P-1', 'type', 'vente_credit', 'montant', 100, 'solde_apres', 100, 'vente_id', 2, 'cree_le', L - a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 502, 'patient_id', 'P-2', 'type', 'vente_credit', 'montant', 50, 'solde_apres', 50, 'vente_id', 3, 'cree_le', L - a1));
    PERFORM pg_temp.ins('credit_mouvement', jsonb_build_object('id', 503, 'patient_id', 'P-2', 'type', 'remboursement', 'montant', -50, 'solde_apres', 0, 'cree_le', L - interval '200 days'));
    PERFORM pg_temp.ins('credit_imputation', jsonb_build_object('id', 601, 'credit_mouvement_id', 503, 'vente_id', 3, 'montant', 50, 'cree_le', L - interval '200 days'));
    -- 4 : chèque non remis ; 5 : chèque remis (remise datée avant la limite)
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 204, 'vente_id', 4, 'mode', 'cheque', 'montant', 10, 'cree_le', L - a1));
    PERFORM pg_temp.ins('paiement', jsonb_build_object('id', 205, 'vente_id', 5, 'mode', 'cheque', 'montant', 10, 'cree_le', L - a1));
    PERFORM pg_temp.ins('remise_cheques', jsonb_build_object('id', 701, 'date_remise', ((L - interval '300 days') AT TIME ZONE 'Africa/Algiers')::date));
    PERFORM pg_temp.ins('remise_cheque_paiement', jsonb_build_object('remise_id', 701, 'paiement_id', 205));
    -- 8 : part organisme sur un bordereau déposé (non soldé) ; 9 : sur un bordereau soldé (versement avant la limite)
    PERFORM pg_temp.ins('bordereau', jsonb_build_object('id', 81, 'statut', 'depose', 'date_envoi', ((L - a1) AT TIME ZONE 'Africa/Algiers')::date, 'depose_le', L - a1));
    PERFORM pg_temp.ins('bordereau', jsonb_build_object('id', 82, 'statut', 'solde', 'date_envoi', ((L - a1) AT TIME ZONE 'Africa/Algiers')::date, 'depose_le', L - a1));
    PERFORM pg_temp.ins('bordereau_vente', jsonb_build_object('id', 801, 'bordereau_id', 81, 'vente_id', 8, 'part_organisme', 100));
    PERFORM pg_temp.ins('bordereau_vente', jsonb_build_object('id', 802, 'bordereau_id', 82, 'vente_id', 9, 'part_organisme', 50));
    PERFORM pg_temp.ins('mouvement_tresorerie', jsonb_build_object('id', 1001, 'date_mouvement', ((L - interval '300 days') AT TIME ZONE 'Africa/Algiers')::date, 'sens', 'entree', 'montant', 50));
    PERFORM pg_temp.ins('versement_bordereau', jsonb_build_object('id', 901, 'mouvement_id', 1001, 'bordereau_id', 82, 'montant', 50));
    -- 10 : avoir non consommé (P-3) ; P-4 : avoir consommé avant la limite (sans vente), puis un nouvel avoir après
    PERFORM pg_temp.ins('avoir_mouvement', jsonb_build_object('id', 1101, 'patient_id', 'P-3', 'sens', 'credit', 'montant', 30, 'origine', 'annulation_vente', 'vente_id', 10, 'cree_le', L - a1));
    PERFORM pg_temp.ins('avoir_mouvement', jsonb_build_object('id', 1102, 'patient_id', 'P-4', 'sens', 'credit', 'montant', 20, 'origine', 'saisie', 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('avoir_mouvement', jsonb_build_object('id', 1103, 'patient_id', 'P-4', 'sens', 'debit', 'montant', 20, 'origine', 'remboursement', 'cree_le', L - a1));
    PERFORM pg_temp.ins('avoir_mouvement', jsonb_build_object('id', 1104, 'patient_id', 'P-4', 'sens', 'credit', 'montant', 5, 'origine', 'saisie', 'cree_le', L + interval '1 day'));
    -- 12 : sur une facture non réglée ; facture 1 réglée (déjà payée), sans ligne
    PERFORM pg_temp.ins('facture_client', jsonb_build_object('id', 1, 'type', 'facture', 'statut', 'emise', 'date_facture', ((L - a1) AT TIME ZONE 'Africa/Algiers')::date,
        'montant_ttc', 100, 'deja_paye', 100, 'cree_le', L - a1));
    PERFORM pg_temp.ins('facture_client', jsonb_build_object('id', 2, 'type', 'facture', 'statut', 'emise', 'date_facture', ((L - a1) AT TIME ZONE 'Africa/Algiers')::date,
        'montant_ttc', 100, 'deja_paye', 0, 'cree_le', L - a1));
    PERFORM pg_temp.ins('facture_client_ligne', jsonb_build_object('id', 1, 'facture_id', 2, 'vente_id', 12, 'part', 'patient', 'montant_ttc', 100));
    -- Caisse : session fermée (comptage, tiroir, événement), session ouverte, sortie de tiroir sans session
    PERFORM pg_temp.ins('session_caisse', jsonb_build_object('id', 1201, 'ouverte_le', L - a1 - interval '1 hour', 'fermee_le', L - a1, 'montant_compte', 0));
    PERFORM pg_temp.ins('session_caisse', jsonb_build_object('id', 1202, 'ouverte_le', L - a1));
    PERFORM pg_temp.ins('comptage_caisse', jsonb_build_object('session_id', 1201, 'coupure', 1000, 'nombre', 1));
    PERFORM pg_temp.ins('mouvement_tiroir', jsonb_build_object('id', 1301, 'session_caisse_id', 1201, 'cree_le', L - a1));
    PERFORM pg_temp.ins('mouvement_tiroir', jsonb_build_object('id', 1302, 'cree_le', L - a1));
    PERFORM pg_temp.ins('evenement_caisse', jsonb_build_object('id', 1401, 'session_caisse_id', 1201, 'cree_le', L - a1));
    -- Stock : lot épuisé ancien (2 mouvements, correction), lot épuisé récemment, lot en stock
    PERFORM pg_temp.ins('lot', jsonb_build_object('id', 1501, 'quantite_disponible', 0));
    PERFORM pg_temp.ins('lot', jsonb_build_object('id', 1502, 'quantite_disponible', 0));
    PERFORM pg_temp.ins('lot', jsonb_build_object('id', 1503, 'quantite_disponible', 5));
    PERFORM pg_temp.ins('mouvement_stock', jsonb_build_object('id', 1601, 'lot_id', 1501, 'type', 'entree', 'quantite', 2, 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('mouvement_stock', jsonb_build_object('id', 1602, 'lot_id', 1501, 'type', 'vente', 'quantite', -2, 'cree_le', L - a1));
    PERFORM pg_temp.ins('mouvement_stock', jsonb_build_object('id', 1603, 'lot_id', 1502, 'type', 'entree', 'quantite', 1, 'cree_le', L - a1));
    PERFORM pg_temp.ins('mouvement_stock', jsonb_build_object('id', 1604, 'lot_id', 1502, 'type', 'vente', 'quantite', -1, 'cree_le', L + interval '1 day'));
    PERFORM pg_temp.ins('mouvement_stock', jsonb_build_object('id', 1605, 'lot_id', 1503, 'type', 'entree', 'quantite', 5, 'cree_le', L - a1));
    PERFORM pg_temp.ins('correction_lot', jsonb_build_object('id', 1701, 'lot_id', 1501, 'mouvement_id', 1602, 'corrige_le', L - a1));
    -- Boîtes : vendue (événement, vérification), en stock
    PERFORM pg_temp.ins('boite', jsonb_build_object('id', 1801, 'lot_id', 1501, 'statut', 'vendue', 'scannee_le', L - a1));
    PERFORM pg_temp.ins('boite', jsonb_build_object('id', 1802, 'lot_id', 1503, 'statut', 'en_stock', 'scannee_le', L - a1));
    PERFORM pg_temp.ins('boite_evenement', jsonb_build_object('id', 1901, 'boite_id', 1801, 'type', 'vente', 'cree_le', L - a1));
    PERFORM pg_temp.ins('boite_evenement', jsonb_build_object('id', 1902, 'boite_id', 1802, 'type', 'reception', 'cree_le', L - a1));
    PERFORM pg_temp.ins('verification_serialisation', jsonb_build_object('id', 2001, 'boite_id', 1801, 'operation', 'verifier', 'cree_le', L - a1));
    -- Achats : réception réglée (règlement avant la limite) ; réception réglée à moitié et son règlement
    PERFORM pg_temp.ins('reception', jsonb_build_object('id', 2101, 'date_reception', L - a1, 'montant_ttc', 100));
    PERFORM pg_temp.ins('reception', jsonb_build_object('id', 2102, 'date_reception', L - a1, 'montant_ttc', 100));
    PERFORM pg_temp.ins('reception_ligne', jsonb_build_object('id', 2201, 'reception_id', 2101, 'quantite', 1));
    PERFORM pg_temp.ins('reglement_fournisseur', jsonb_build_object('id', 2301, 'date_reglement', ((L - interval '300 days') AT TIME ZONE 'Africa/Algiers')::date, 'montant', 100, 'statut', 'valide'));
    PERFORM pg_temp.ins('reglement_fournisseur', jsonb_build_object('id', 2302, 'date_reglement', ((L - a1) AT TIME ZONE 'Africa/Algiers')::date, 'montant', 50, 'statut', 'valide'));
    PERFORM pg_temp.ins('reglement_facture', jsonb_build_object('reglement_id', 2301, 'reception_id', 2101, 'montant', 100));
    PERFORM pg_temp.ins('reglement_facture', jsonb_build_object('reglement_id', 2302, 'reception_id', 2102, 'montant', 50));
    -- Prêts : terminé et payé avant la limite ; en cours (échéance après la limite)
    PERFORM pg_temp.ins('pret_bancaire', jsonb_build_object('id', 2401, 'date_pret', ((L - 3 * a1) AT TIME ZONE 'Africa/Algiers')::date, 'montant', 1000));
    PERFORM pg_temp.ins('pret_bancaire', jsonb_build_object('id', 2402, 'date_pret', ((L - 3 * a1) AT TIME ZONE 'Africa/Algiers')::date, 'montant', 1000));
    PERFORM pg_temp.ins('echeance_pret', jsonb_build_object('id', 2501, 'pret_id', 2401, 'rang', 1, 'date_echeance', ((L - a1) AT TIME ZONE 'Africa/Algiers')::date));
    PERFORM pg_temp.ins('echeance_pret', jsonb_build_object('id', 2502, 'pret_id', 2402, 'rang', 1, 'date_echeance', ((L + a1) AT TIME ZONE 'Africa/Algiers')::date));
    PERFORM pg_temp.ins('paiement_echeance_pret', jsonb_build_object('id', 2601, 'echeance_id', 2501, 'date_paiement', ((L - a1) AT TIME ZONE 'Africa/Algiers')::date));
    -- Divers : alerte traitée / nouvelle, connexion, résultats d'ordre traité / à confirmer, registre et son annulation
    PERFORM pg_temp.ins('alerte', jsonb_build_object('id', 2701, 'statut', 'traitee', 'cree_le', L - 2 * a1, 'traitee_le', L - a1));
    PERFORM pg_temp.ins('alerte', jsonb_build_object('id', 2702, 'statut', 'nouvelle', 'cree_le', L - 2 * a1));
    PERFORM pg_temp.ins('connexion_employe', jsonb_build_object('id', 2801, 'cree_le', L - a1));
    PERFORM pg_temp.ins('sync_ordre_resultat', jsonb_build_object('ordre_id', 'a0710000-0000-0000-0000-0000000000a1', 'statut', 'applique', 'traite_le', L - a1));
    PERFORM pg_temp.ins('sync_ordre_resultat', jsonb_build_object('ordre_id', 'a0710000-0000-0000-0000-0000000000a2', 'statut', 'a_confirmer'));
    PERFORM pg_temp.ins('registre_psychotrope', jsonb_build_object('id', 2901, 'quantite', 1, 'cree_le', L - a1));
    PERFORM pg_temp.ins('annulation_registre', jsonb_build_object('id', 3001, 'registre_id', 2901, 'cree_le', L - a1));
    PERFORM pg_temp.ins('journal_audit', jsonb_build_object('id', 1, 'action', 'essai', 'cree_le', now()));
END $$;

-- ---- 3. Verrou fermé ; simulation (rien n'est écrit) ----
DO $$
DECLARE r record; n_avant bigint;
BEGIN
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000711', true);
    n_avant := pg_temp.n('vente') + pg_temp.n('ligne_vente');
    SELECT * INTO r FROM cloud_purger_miroir_lot(2);
    ASSERT r.statut = 'ferme' AND r.lignes = 0, 'verrou fermé : rien';
    SELECT * INTO r FROM cloud_purger_miroir_auto(2);
    ASSERT r.statut = 'ferme', 'verrou fermé : purge automatique sans effet';
    CREATE TEMP TABLE t071_sim ON COMMIT DROP AS SELECT * FROM cloud_purger_miroir_simulation() s WHERE s.officine_id = 'a0710000-0000-0000-0000-000000000711';
    -- Ventes : 1, 5, 6, 9, 11 purgeables maintenant (la 3 attend la purge de son crédit) ; 11 datées avant la limite ; lignes liées de 1 et 5
    ASSERT (SELECT meres || '/' || lignes || '/' || gardees FROM t071_sim WHERE nom_table = 'vente') = '5/11/6',
        'simulation des ventes : ' || (SELECT meres || '/' || lignes || '/' || gardees FROM t071_sim WHERE nom_table = 'vente');
    ASSERT (SELECT meres || '/' || lignes || '/' || gardees FROM t071_sim WHERE nom_table = 'credit_mouvement') = '2/3/1', 'simulation du crédit';
    ASSERT (SELECT meres || '/' || gardees FROM t071_sim WHERE nom_table = 'avoir_mouvement') = '2/1', 'simulation des avoirs';
    ASSERT (SELECT meres || '/' || gardees FROM t071_sim WHERE nom_table = 'lot') = '1/1', 'simulation des lots épuisés';
    ASSERT (SELECT au FROM t071_sim WHERE nom_table = 'vente') = cloud_journal_conservation_limite() - interval '1 hour', 'simulation : période';
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000711', true);
    ASSERT pg_temp.n('vente') + pg_temp.n('ligne_vente') = n_avant AND NOT EXISTS (SELECT 1 FROM cloud_miroir_ancre), 'simulation : rien de supprimé ni écrit';
    -- Ancre écrite hors purge : refusée
    BEGIN
        INSERT INTO cloud_miroir_ancre (officine_id, nom_table, id_max, purge_avant, lignes_purgees) VALUES ('a0710000-0000-0000-0000-000000000711', 'vente', 99, now(), 1);
        RAISE EXCEPTION 'ancre écrite hors purge';
    EXCEPTION WHEN raise_exception THEN
        ASSERT SQLERRM LIKE '%purge de conservation seulement%', SQLERRM;
    END;
END $$;

-- ---- 4. Ouverture du verrou ; purge par lots de 2 ----
DO $$
DECLARE r record; n int := 0;
BEGIN
    PERFORM cloud_regler_purge_miroir(true);
    ASSERT (SELECT purge_miroir_active FROM cloud_parametre) AND EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reglage_purge_miroir' AND detail LIKE '%OUVERTE%'), 'verrou ouvert, noté';
    CREATE TEMP TABLE t071_lots (k int, statut text, officine_id uuid, nom_table text, meres bigint, lignes bigint, termine boolean) ON COMMIT DROP;
    LOOP
        n := n + 1;
        SELECT * INTO r FROM cloud_purger_miroir_lot(2);
        INSERT INTO t071_lots VALUES (n, r.statut, r.officine_id, r.nom_table, r.meres, r.lignes, r.termine);
        EXIT WHEN r.statut <> 'lot' OR n > 2000;
    END LOOP;
    ASSERT r.statut = 'termine', 'purge terminée : ' || r.statut;
    -- Ordre de passage : ce qui tient une mère passe avant elle
    ASSERT (SELECT min(k) FROM t071_lots WHERE nom_table = 'credit_mouvement' AND meres > 0) < (SELECT min(k) FROM t071_lots WHERE nom_table = 'vente' AND meres > 0)
       AND (SELECT max(k) FROM t071_lots WHERE nom_table = 'vente' AND meres > 0) < (SELECT min(k) FROM t071_lots WHERE nom_table = 'bordereau' AND meres > 0)
       AND (SELECT max(k) FROM t071_lots WHERE nom_table = 'lot' AND meres > 0) < (SELECT min(k) FROM t071_lots WHERE nom_table = 'mouvement_stock' AND meres > 0), 'ordre de passage';
    ASSERT (SELECT max(meres) FROM t071_lots WHERE nom_table <> 'avoir_mouvement') <= 2, 'lots de 2 fiches au plus';
    -- Rappel : plus rien (passe faite pour cette limite)
    SELECT * INTO r FROM cloud_purger_miroir_lot(2);
    ASSERT r.statut = 'termine', 'rappel : rien';
END $$;

-- ---- 5. Ce qui reste ; ancres ; journal de sécurité ----
DO $$
DECLARE a cloud_miroir_ancre; L timestamptz := cloud_journal_conservation_limite();
BEGIN
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000711', true);
    ASSERT pg_temp.ids('vente') = '2,4,7,8,10,12', 'ventes gardées (crédit non soldé, chèque non remis, après la limite, bordereau déposé, avoir, facture due) : ' || pg_temp.ids('vente');
    ASSERT pg_temp.n('ligne_vente') = 0 AND pg_temp.ids('paiement') = '204' AND pg_temp.n('retour_client') = 0 AND pg_temp.n('retour_client_ligne') = 0, 'filles des ventes purgées';
    ASSERT pg_temp.ids('credit_mouvement') = '501' AND pg_temp.n('credit_imputation') = 0, 'crédit : soldé purgé, non soldé gardé';
    ASSERT pg_temp.ids('avoir_mouvement') = '1101,1104', 'avoirs : consommé purgé, non consommé et récent gardés : ' || pg_temp.ids('avoir_mouvement');
    ASSERT pg_temp.n('remise_cheques') = 0 AND pg_temp.n('remise_cheque_paiement') = 0, 'remise purgée après sa vente';
    ASSERT pg_temp.ids('bordereau') = '81' AND pg_temp.ids('bordereau_vente') = '801' AND pg_temp.n('versement_bordereau') = 0 AND pg_temp.n('mouvement_tresorerie') = 0, 'bordereaux';
    ASSERT pg_temp.ids('facture_client') = '2' AND pg_temp.ids('facture_client_ligne') = '1', 'facture réglée purgée, due gardée';
    ASSERT pg_temp.ids('session_caisse') = '1202' AND pg_temp.n('comptage_caisse') = 0 AND pg_temp.ids('mouvement_tiroir') = '1302' AND pg_temp.n('evenement_caisse') = 0,
        'caisse : session fermée purgée avec ses filles ; ouverte et sortie sans session gardées';
    ASSERT pg_temp.ids('lot') = '1502,1503' AND pg_temp.ids('mouvement_stock') = '1604' AND pg_temp.n('correction_lot') = 0, 'stock : ' || pg_temp.ids('lot') || ' / ' || pg_temp.ids('mouvement_stock');
    ASSERT pg_temp.ids('boite') = '1802' AND pg_temp.ids('boite_evenement') = '1902' AND pg_temp.n('verification_serialisation') = 0, 'boîtes';
    ASSERT pg_temp.ids('reception') = '2102' AND pg_temp.n('reception_ligne') = 0 AND pg_temp.ids('reglement_fournisseur') = '2302'
       AND (SELECT count(*) FROM reglement_facture) = 1, 'achats : réception réglée et son règlement purgés, réception due et son règlement gardés';
    ASSERT pg_temp.ids('pret_bancaire') = '2402' AND pg_temp.ids('echeance_pret') = '2502' AND pg_temp.n('paiement_echeance_pret') = 0, 'prêts';
    ASSERT pg_temp.ids('alerte') = '2702' AND pg_temp.n('connexion_employe') = 0 AND pg_temp.n('registre_psychotrope') = 0 AND pg_temp.n('annulation_registre') = 0, 'divers';
    ASSERT (SELECT string_agg(statut, ',') FROM sync_ordre_resultat) = 'a_confirmer', 'résultats d''ordre';
    ASSERT pg_temp.n('patient') = 1 AND pg_temp.n('compteur_ticket') = 1, 'fiches gardées';
    -- Ancres
    SELECT * INTO a FROM cloud_miroir_ancre WHERE nom_table = 'vente';
    ASSERT a.id_max = 11 AND a.ticket_max = 11 AND a.lignes_purgees = 6 AND a.purge_avant = L AND a.termine_pour = L AND a.curseur IS NULL AND a.campagne_meres = 0,
        'ancre des ventes : ' || row_to_json(a)::text;
    ASSERT (SELECT id_max FROM cloud_miroir_ancre WHERE nom_table = 'ligne_vente') = 102 AND (SELECT lignes_purgees FROM cloud_miroir_ancre WHERE nom_table = 'comptage_caisse') = 1,
        'ancres des filles';
    ASSERT (SELECT count(*) FROM cloud_miroir_ancre WHERE termine_pour = L) = (SELECT count(*) FROM cloud_conservation_miroir WHERE regle = 'mere'), 'passe faite pour chaque table mère';
    -- Journal de sécurité : une ligne par table mère purgée, avec le nombre et la période
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'miroir_purge' AND officine_id = 'a0710000-0000-0000-0000-000000000711'
                   AND detail LIKE 'vente : 6 fiche(s) purgée(s), 12 ligne(s) avec les lignes liées, datées du %' AND detail LIKE '%avant le ' || to_char(L AT TIME ZONE 'Africa/Algiers', 'DD/MM/YYYY') || ')'),
        'journal de sécurité des ventes : ' || coalesce((SELECT detail FROM journal_securite WHERE evenement = 'miroir_purge' AND detail LIKE 'vente :%'), 'aucun');
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'miroir_purge' AND officine_id = 'a0710000-0000-0000-0000-000000000711') = 18,
        'une ligne par table mère purgée : ' || (SELECT count(*) FROM journal_securite WHERE evenement = 'miroir_purge' AND officine_id = 'a0710000-0000-0000-0000-000000000711');
END $$;

-- ---- 6. Tickets purgés non signalés manquants ; dernier ticket ; maximums ----
DO $$
DECLARE r jsonb;
BEGIN
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000711', true);
    UPDATE vente SET sync_recu_le = now() - interval '25 hours';
    r := cloud_verifier_integrite(true);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_anomalie_integrite WHERE nature = 'ticket_manquant'), 'n° purgés non signalés : '
        || coalesce((SELECT string_agg(cle_ligne, ',') FROM cloud_anomalie_integrite WHERE nature = 'ticket_manquant'), '');
    ASSERT cloud_dernier_ticket() = 12, 'dernier ticket';
    DELETE FROM vente WHERE id = 12;   -- (essai : le plus grand ticket présent supprimé) le plus grand purgé compte
    -- Depuis le script 086 (table cloud_numero_emis, jamais en baisse) : le n° 12 reçu reste connu même si la ligne disparaît ; sans lui, le plus grand purgé (11)
    ASSERT cloud_dernier_ticket() = CASE WHEN to_regclass('public.cloud_numero_emis') IS NULL THEN 11 ELSE 12 END, 'dernier ticket : purgé compris';
    ASSERT (SELECT maximum FROM cloud_maximums_officine() WHERE nom_table = 'ligne_vente') = 102
       AND (SELECT maximum FROM cloud_maximums_officine() WHERE nom_table = 'connexion_employe') = 2801, 'maximums : ids purgés compris';
END $$;

-- ---- 7. Renvoi de lignes purgées (synchro, puis chargement complet) : ignorées, comptées ; lignes gardées et nouvelles reçues ----
DO $$
DECLARE L timestamptz := cloud_journal_conservation_limite(); v jsonb; d record; f record;
BEGIN
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000711', true);
    v := jsonb_build_array(
        pg_temp.l(1001, 'vente', jsonb_build_object('id', 1, 'numero', 'T-000001', 'statut', 'validee', 'date_vente', L - interval '2 years')),
        pg_temp.l(1002, 'ligne_vente', jsonb_build_object('id', 101, 'vente_id', 1, 'quantite', 1)),
        pg_temp.l(1003, 'lot', jsonb_build_object('id', 1501, 'quantite_disponible', 0)),
        pg_temp.l(1004, 'mouvement_stock', jsonb_build_object('id', 1601, 'lot_id', 1501, 'quantite', 2, 'cree_le', L - interval '2 years')),
        pg_temp.l(1005, 'avoir_mouvement', jsonb_build_object('id', 1102, 'patient_id', 'P-4', 'sens', 'credit', 'montant', 20, 'origine', 'saisie', 'cree_le', L - interval '2 years')),
        pg_temp.l(1006, 'sync_ordre_resultat', jsonb_build_object('ordre_id', 'a0710000-0000-0000-0000-0000000000a1', 'statut', 'applique', 'traite_le', L - interval '1 year')),
        -- Vente gardée (exception) modifiée, et sa nouvelle ligne ; vente nouvelle et sa ligne (la fille arrive avant la mère dans le lot)
        pg_temp.l(1007, 'vente', jsonb_build_object('id', 2, 'numero', 'T-000002', 'statut', 'validee', 'date_vente', L - interval '1 year', 'patient_id', 'P-1', 'montant_total', 99)),
        pg_temp.l(1008, 'ligne_vente', jsonb_build_object('id', 150, 'vente_id', 2, 'quantite', 1)),
        pg_temp.l(1009, 'ligne_vente', jsonb_build_object('id', 151, 'vente_id', 20, 'quantite', 1)),
        pg_temp.l(1010, 'vente', jsonb_build_object('id', 20, 'numero', 'T-000020', 'statut', 'validee', 'date_vente', now())));
    ASSERT pg_temp.t071_lot(1, v) = 'accepte', 'lot 1';
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000711', true);
    ASSERT pg_temp.ids('vente') = '2,4,7,8,10,20' AND pg_temp.ids('ligne_vente') = '150,151' AND pg_temp.ids('lot') = '1502,1503'
       AND pg_temp.ids('mouvement_stock') = '1604' AND pg_temp.ids('avoir_mouvement') = '1101,1104' AND (SELECT count(*) FROM sync_ordre_resultat) = 1,
        'lignes purgées jamais remises ; gardées et nouvelles reçues : ' || pg_temp.ids('vente') || ' / ' || pg_temp.ids('ligne_vente');
    ASSERT (SELECT montant_total FROM vente WHERE id = 2) = 99, 'vente gardée mise à jour';
    ASSERT (SELECT string_agg(journal || ':' || lignes, ',' ORDER BY journal) FROM cloud_journal_renvoi_ignore) =
        'avoir_mouvement:1,ligne_vente:1,lot:1,mouvement_stock:1,sync_ordre_resultat:1,vente:1',
        'renvois comptés : ' || coalesce((SELECT string_agg(journal || ':' || lignes, ',' ORDER BY journal) FROM cloud_journal_renvoi_ignore), 'aucun');
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'journal_renvoi_ignore' AND officine_id = 'a0710000-0000-0000-0000-000000000711') = 6, 'trace par table';
    -- Chargement complet des ventes : instantané des ventes présentes et de deux ventes purgées ; aucune ligne absente
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO d FROM cloud_debut_chargement(1, 1, 5000, 1, 'demande', ARRAY['vente']);
    SELECT * INTO f FROM cloud_appliquer_lot(1, 2, repeat('7', 64), 'sync-v1', convert_to(jsonb_build_object('lignes', (SELECT jsonb_agg(
        pg_temp.l(5000, 'vente', jsonb_build_object('id', k, 'numero', 'T-' || lpad(k::text, 6, '0'), 'statut', 'validee',
                  'date_vente', CASE WHEN k IN (1, 3) THEN L - interval '1 year' WHEN k IN (7, 20) THEN now() ELSE L - interval '1 year' END), 'instantane'))
        FROM unnest(ARRAY[1, 2, 3, 4, 7, 8, 10, 20]) k))::text, 'UTF8'));
    ASSERT f.statut = 'accepte', 'lot de l''instantané : ' || f.statut;
    SELECT * INTO f FROM cloud_fin_chargement(1, '{"vente":8}');
    RESET ROLE;
    ASSERT f.absentes = 0, 'chargement : aucune ligne absente : ' || f.absentes;
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000711', true);
    ASSERT (SELECT string_agg(id || ':' || sync_chargement, ',' ORDER BY id) FROM vente) = '2:1,4:1,7:1,8:1,10:1,20:1', 'ventes vues par le chargement';
    ASSERT (SELECT lignes FROM cloud_journal_renvoi_ignore WHERE journal = 'vente') = 3, 'instantané : 2 ventes purgées ignorées';
    -- Officine sans purge : ligne ancienne reçue normalement
    INSERT INTO officine (id, libelle) VALUES ('a0710000-0000-0000-0000-000000000712', 'Essai 071 B');
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000712', true);
    ASSERT pg_temp.t071_lot(1, jsonb_build_array(pg_temp.l(1, 'vente', jsonb_build_object('id', 1, 'numero', 'T-000001', 'statut', 'validee', 'date_vente', L - interval '3 years')))) = 'accepte', 'lot B';
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000712', true);
    ASSERT pg_temp.n('vente') = 1 AND NOT EXISTS (SELECT 1 FROM cloud_journal_renvoi_ignore), 'sans purge : ligne ancienne reçue';
END $$;

-- ---- 8. journal_audit : ajout seul (complément du 070) ----
DO $$
DECLARE L timestamptz := cloud_journal_conservation_limite();
BEGIN
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000711', true);
    UPDATE journal_audit SET action = 'changée' WHERE id = 1;
    ASSERT (SELECT action FROM journal_audit WHERE id = 1) = 'essai', 'modification refusée, ligne d''origine gardée';
    UPDATE journal_audit SET sync_absente_le = now() WHERE id = 1;
    ASSERT (SELECT sync_absente_le IS NOT NULL FROM journal_audit WHERE id = 1), 'marques du chargement permises';
    DELETE FROM journal_audit WHERE id = 1;
    ASSERT EXISTS (SELECT 1 FROM journal_audit WHERE id = 1), 'suppression refusée';
    ASSERT (SELECT count(*) FROM journal_securite WHERE officine_id = 'a0710000-0000-0000-0000-000000000711'
            AND evenement IN ('journal_audit_modification_refusee', 'journal_audit_suppression_refusee')) = 2, 'refus tracés';
    -- Autorisation falsifiée (ligne récente, ou verrou des journaux fermé) : gardée
    PERFORM set_config('cloud.journal_purge', 'a0710000-0000-0000-0000-000000000711|journal_audit||0', true);
    DELETE FROM journal_audit WHERE id = 1;
    ASSERT EXISTS (SELECT 1 FROM journal_audit WHERE id = 1), 'autorisation sur une ligne récente : gardée';
    PERFORM set_config('cloud.journal_purge', '', true);
    BEGIN
        TRUNCATE journal_audit;
        RAISE EXCEPTION 'journal_audit vidé';
    EXCEPTION WHEN raise_exception THEN
        ASSERT SQLERRM LIKE '%ajout seul%', SQLERRM;
    END;
    -- Purge de conservation (070, lot redéfini par le 071) : permise
    PERFORM pg_temp.ins('journal_audit', jsonb_build_object('id', 2, 'action', 'ancienne', 'cree_le', L - interval '1 year'));
    PERFORM cloud_regler_purge_journaux(true);
    PERFORM cloud_journal_purger_audit('a0710000-0000-0000-0000-000000000711', L, 10);
    ASSERT pg_temp.ids('journal_audit') = '1', 'purge de conservation de journal_audit permise';
END $$;

-- ---- 9. Purge automatique (janvier seulement), fermeture ----
DO $$
DECLARE r record;
BEGIN
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO r FROM cloud_purger_miroir_auto(1000);
    RESET ROLE;
    -- En janvier, l'officine B (créée après la passe) a une vente ancienne : un lot est purgé
    ASSERT CASE WHEN cloud_journal_purge_periode() THEN r.statut IN ('lot', 'termine') ELSE r.statut = 'hors_periode' END, 'purge automatique : ' || r.statut;
    PERFORM cloud_regler_purge_miroir(false);
    SELECT * INTO r FROM cloud_purger_miroir_lot(2);
    ASSERT r.statut = 'ferme' AND EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reglage_purge_miroir' AND detail LIKE '%fermée%'), 'verrou refermé';
END $$;

-- ---- 10. Effacement d'une officine partie : ancres effacées avec elle ----
DO $$
DECLARE n bigint;
BEGIN
    UPDATE officine SET resiliee_le = now() - interval '20 years' WHERE id = 'a0710000-0000-0000-0000-000000000711';
    SELECT sum(lignes) INTO n FROM cloud_effacer_officine('a0710000-0000-0000-0000-000000000711', true, 'essai 071') x WHERE x.nom_table = 'cloud_miroir_ancre';
    ASSERT n > 0, 'ancres effacées';
    PERFORM set_config('app.officine_id', 'a0710000-0000-0000-0000-000000000711', true);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_miroir_ancre) AND pg_temp.n('vente') = 0, 'officine effacée';
END $$;

\echo 'Tests 071 : tous réussis (transaction annulée)'
ROLLBACK;
