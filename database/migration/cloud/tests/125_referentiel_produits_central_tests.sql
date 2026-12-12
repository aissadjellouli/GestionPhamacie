-- =====================================================================
-- Tests du script 125 (lot 6 H2-0 : référentiel des produits au central) et de son retour, en transaction ANNULÉE, sur une base où les
-- scripts centraux jusqu'au 125 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/125_referentiel_produits_central_tests.sql
-- Droits (écrans seulement, aucune table ouverte) ; classement identique à la règle du poste (substance dans la DCI, accents et
-- majuscules ignorés, puis LISTE I / II, sinon libre) ; liste des substances identique au poste ; fichiers gardés ; chargement (refus :
-- fichier inconnu, aucune ligne, situation inconnue, code faux ; remplacement de la version précédente ; journal) ; état ; recherche
-- (texte sans accents, classe, situation, pagination, caractères spéciaux) ; écran réservé à l'éditeur ; retour, aller rejoué.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.session(p_identifiant text, p_jeton text) RETURNS void LANGUAGE sql AS $$
    UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant = p_identifiant;
    INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
    SELECT p_jeton, c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = p_identifiant;
$$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e125', 'Éditeur 125', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e125@exemple.invalid', 'tests 125');
END $$;
SELECT pg_temp.session('editeur.e125', repeat('e5', 32));
-- Base où un référentiel est déjà chargé (copie d'essai) : vidé ici, dans la transaction annulée
DELETE FROM referentiel_produit;

DO $$
DECLARE ee text := repeat('e5', 32); el text := repeat('25', 32); w text; c int; off1 uuid; f1 bigint; f2 bigint; x record; n bigint; fn text;
        lignes jsonb;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_editeur_referentiel_produits_etat(text)', 'cloud_ecran_editeur_referentiel_fichiers(text,integer,integer)',
                              'cloud_ecran_editeur_referentiel_fichier_contenu(text,bigint)',
                              'cloud_ecran_editeur_referentiel_produits_charger(text,text,bigint,jsonb)',
                              'cloud_ecran_editeur_referentiel_produits(text,text,text,text,integer,integer)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['cloud_referentiel_classe(text,text)', 'cloud_majuscule_sans_accent(text)'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'aucun droit : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['referentiel_produit', 'referentiel_produit_version', 'referentiel_substance_surveillee'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_ecrans', fn, 'SELECT') AND NOT has_table_privilege('pharma_cloud_api', fn, 'SELECT'),
               'table sans droit direct : ' || fn;
    END LOOP;

    -- ---- Substances : même liste que le poste (script officine 023) ----
    ASSERT (SELECT array_agg(s.motif ORDER BY s.motif) FROM referentiel_substance_surveillee s WHERE s.classe = 'psychotrope')
           = ARRAY['BUPRENORPHINE', 'CLONAZEPAM', 'CLORAZEPATE', 'MIDAZOLAM', 'PREGABALINE', 'TRAMADOL', 'TRIHEXYPHENIDYLE', 'ZOLPIDEM'],
           'huit psychotropes de l''arrêté du 11 août 2021';

    -- ---- Classement : même règle que v_nomenclature du poste ----
    ASSERT cloud_referentiel_classe('Prégabaline', 'LISTE I') = 'psychotrope', 'substance avant la liste, accents ignorés';
    ASSERT cloud_referentiel_classe('tramadol chlorhydrate + paracétamol', NULL) = 'psychotrope', 'substance dans une association';
    ASSERT cloud_referentiel_classe('TRIHEXYPHÉNIDYLE', 'LISTE II') = 'psychotrope', 'É majuscule accentué';
    ASSERT cloud_referentiel_classe('AMOXICILLINE', ' liste i ') = 'liste_i', 'LISTE I (casse et espaces)';
    ASSERT cloud_referentiel_classe('AMOXICILLINE', 'LISTE 1') = 'liste_i', 'LISTE 1';
    ASSERT cloud_referentiel_classe('PARACETAMOL', 'LISTE 2') = 'liste_ii', 'LISTE 2';
    ASSERT cloud_referentiel_classe('PARACETAMOL', NULL) = 'libre', 'sans liste : libre';
    ASSERT cloud_referentiel_classe(NULL, NULL) = 'libre', 'rien : libre';

    -- ---- Écran réservé à l'éditeur ----
    SELECT y.officine INTO off1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-125-1', true, 'Pharmacie Légère 125',
        '1 rue des Essais', '0550000125', w, c, 'titulaire.l125', 'Titulaire Légère', NULL, 'legere125@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    PERFORM pg_temp.session('titulaire.l125', el);
    BEGIN
        PERFORM * FROM cloud_ecran_editeur_referentiel_produits(el, NULL, NULL, NULL, 1, 20);
        RAISE EXCEPTION 'le titulaire ne doit pas lire le référentiel de l''éditeur';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    BEGIN
        PERFORM cloud_ecran_editeur_referentiel_produits_charger(el, pg_temp.code_action(el), 1, '[]'::jsonb);
        RAISE EXCEPTION 'le titulaire ne doit pas charger le référentiel';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;

    -- ---- Fichiers gardés : deux nomenclatures (contenu quelconque, la lecture du classeur se fait au serveur des écrans) ----
    f1 := cloud_importer_referentiel('nomenclature', 'Nomenclature 125 A', 'nomenclature-125-a.xlsx', decode('504b0304', 'hex') || convert_to('-125-a-' || clock_timestamp(), 'UTF8'), 'tests 125');
    f2 := cloud_importer_referentiel('nomenclature', 'Nomenclature 125 B', 'nomenclature-125-b.xlsx', decode('504b0304', 'hex') || convert_to('-125-b-' || clock_timestamp(), 'UTF8'), 'tests 125');
    UPDATE referentiel_fichier SET importe_le = now() - interval '1 hour' WHERE id = f1;
    SELECT * INTO x FROM cloud_ecran_editeur_referentiel_fichiers(ee, 1, 5) LIMIT 1;
    ASSERT x.id = f2 AND NOT x.charge AND x.total >= 2, 'le plus récent d''abord, rien de chargé';
    SELECT * INTO x FROM cloud_ecran_editeur_referentiel_fichier_contenu(ee, f1);
    ASSERT x.libelle = 'Nomenclature 125 A' AND position(convert_to('-125-a-', 'UTF8') in x.contenu) = 5, 'contenu remis à l''éditeur';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_editeur_referentiel_fichier_contenu(ee, -1)), 'fichier inconnu : rien';

    -- ---- Chargement : refus ----
    lignes := '[{"situation":"en_vigueur","num_enregistrement":"125/01 A 001/26","dci":"PREGABALINE","marque":"LYRIQA-125","forme":"GELULE","dosage":"75 MG","liste":"LISTE I"},
                {"situation":"en_vigueur","num_enregistrement":"125/02 A 002/26","dci":"AMOXICILLINE","marque":"AMOXÉ-125","forme":"GELULE","dosage":"500 MG","liste":"LISTE I"},
                {"situation":"en_vigueur","num_enregistrement":"125/03 A 003/26","dci":"PARACETAMOL","marque":"DOLI_125%","forme":"COMPRIME","dosage":"1 G","liste":null},
                {"situation":"non_renouvele","num_enregistrement":"125/04 A 004/26","dci":"Clonazépam","marque":"RIVO-125","forme":"GOUTTES","dosage":"2,5 MG/ML","liste":"LISTE I"},
                {"situation":"retire","num_enregistrement":"125/05 A 005/26","dci":"IBUPROFENE","marque":"IBU-125","forme":"COMPRIME","dosage":"400 MG","liste":"LISTE 2"}]';
    ASSERT cloud_ecran_editeur_referentiel_produits_charger(ee, pg_temp.code_action(ee), -1, lignes) = 'inconnu', 'fichier inconnu';
    ASSERT cloud_ecran_editeur_referentiel_produits_charger(ee, pg_temp.code_action(ee), f1, '[]'::jsonb) = 'vide', 'aucune ligne';
    ASSERT cloud_ecran_editeur_referentiel_produits_charger(ee, pg_temp.code_action(ee), f1, '{"a":1}'::jsonb) = 'vide', 'pas une liste';
    ASSERT cloud_ecran_editeur_referentiel_produits_charger(ee, pg_temp.code_action(ee), f1, '[{"situation":"autre"}]'::jsonb) = 'situation', 'situation inconnue';
    ASSERT cloud_ecran_editeur_referentiel_produits_charger(ee, pg_temp.code_action(ee), f1, '[{"marque":"X"}]'::jsonb) = 'situation', 'situation absente';
    ASSERT cloud_ecran_editeur_referentiel_produits_charger(ee, repeat('f', 64), f1, lignes) <> 'ok', 'code faux';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_editeur_referentiel_produits_etat(ee)), 'rien chargé après les refus';

    -- ---- Chargement du fichier A, puis remplacement par le fichier B ----
    ASSERT cloud_ecran_editeur_referentiel_produits_charger(ee, pg_temp.code_action(ee), f1, lignes) = 'ok', 'chargement A';
    SELECT * INTO x FROM cloud_ecran_editeur_referentiel_produits_etat(ee);
    ASSERT x.fichier = 'nomenclature-125-a.xlsx' AND x.en_vigueur = 3 AND x.non_renouveles = 1 AND x.retraits = 1 AND x.psychotropes = 2
           AND x.liste_i = 1 AND x.liste_ii = 1 AND x.libres = 1 AND x.stupefiants = 0 AND x.auteur = 'editeur.e125', 'état après A : ' || row_to_json(x)::text;
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.evenement = 'referentiel_produits_charge'
                   AND j.detail LIKE '%fichier n° ' || f1 || ' (Nomenclature 125 A) : 5 produits dont 2 psychotropes ou stupéfiants%'), 'chargement journalisé';
    SELECT * INTO x FROM cloud_ecran_editeur_referentiel_fichiers(ee, 1, 5) WHERE id = f1;
    ASSERT x.charge, 'fichier A marqué chargé';
    ASSERT (SELECT p.classe FROM referentiel_produit p WHERE p.marque = 'RIVO-125') = 'psychotrope', 'clonazépam accentué : psychotrope';

    ASSERT cloud_ecran_editeur_referentiel_produits_charger(ee, pg_temp.code_action(ee), f2,
        '[{"situation":"en_vigueur","num_enregistrement":"125/09","dci":"ZOLPIDEM","marque":"STIL-125","liste":"LISTE I"},
          {"situation":"en_vigueur","num_enregistrement":"125/10","dci":"METFORMINE","marque":"GLU-125","liste":"LISTE II"}]'::jsonb) = 'ok', 'chargement B';
    SELECT count(*) INTO n FROM referentiel_produit;
    ASSERT n = 2, 'seule la dernière version est gardée : ' || n;
    SELECT * INTO x FROM cloud_ecran_editeur_referentiel_produits_etat(ee);
    ASSERT x.fichier = 'nomenclature-125-b.xlsx' AND x.psychotropes = 1 AND x.liste_ii = 1, 'état après B';
    ASSERT (SELECT count(*) FROM referentiel_produit_version WHERE fichier_id IN (f1, f2)) = 2, 'historique des chargements gardé';

    -- ---- Recherche ----
    ASSERT cloud_ecran_editeur_referentiel_produits_charger(ee, pg_temp.code_action(ee), f1, lignes) = 'ok', 'retour au fichier A';
    SELECT count(*) INTO n FROM cloud_ecran_editeur_referentiel_produits(ee, 'amoxe', NULL, NULL, 1, 20);
    ASSERT n = 1, 'marque accentuée trouvée sans accent';
    SELECT count(*) INTO n FROM cloud_ecran_editeur_referentiel_produits(ee, 'prégab', NULL, NULL, 1, 20);
    ASSERT n = 1, 'DCI avec accent dans le texte';
    SELECT count(*) INTO n FROM cloud_ecran_editeur_referentiel_produits(ee, '125/03', NULL, NULL, 1, 20);
    ASSERT n = 1, 'n° d''enregistrement';
    SELECT count(*) INTO n FROM cloud_ecran_editeur_referentiel_produits(ee, '_125%', NULL, NULL, 1, 20);
    ASSERT n = 1, '_ et % pris à la lettre';
    SELECT count(*) INTO n FROM cloud_ecran_editeur_referentiel_produits(ee, NULL, 'psychotrope', NULL, 1, 20);
    ASSERT n = 2, 'filtre classe';
    SELECT count(*) INTO n FROM cloud_ecran_editeur_referentiel_produits(ee, NULL, NULL, 'retire', 1, 20);
    ASSERT n = 1, 'filtre situation';
    SELECT count(*) INTO n FROM cloud_ecran_editeur_referentiel_produits(ee, 'x', NULL, NULL, 1, 20);
    ASSERT n = 5, 'un seul caractère : pas de filtre de texte';
    SELECT max(total), count(*) INTO x FROM cloud_ecran_editeur_referentiel_produits(ee, NULL, NULL, NULL, 1, 10);
    ASSERT x.max = 5 AND x.count = 5, 'total et page';
    SELECT count(*) INTO n FROM cloud_ecran_editeur_referentiel_produits(ee, NULL, NULL, NULL, 2, 10);
    ASSERT n = 0, 'page 2 vide';
    SELECT * INTO x FROM cloud_ecran_editeur_referentiel_produits(ee, NULL, NULL, NULL, 1, 10) LIMIT 1;
    ASSERT x.marque = 'AMOXÉ-125', 'tri par marque';
END $$;

-- ---- Retour (deux fois), puis aller (deux fois) ----
\ir ../retour/125_referentiel_produits_central_retour.sql
\ir ../retour/125_referentiel_produits_central_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.referentiel_produit') IS NULL AND to_regclass('public.referentiel_produit_version') IS NULL
           AND to_regclass('public.referentiel_substance_surveillee') IS NULL
           AND to_regprocedure('public.cloud_referentiel_classe(text,text)') IS NULL
           AND to_regprocedure('public.cloud_ecran_editeur_referentiel_produits_charger(text,text,bigint,jsonb)') IS NULL, 'retour : tout retiré';
    ASSERT EXISTS (SELECT 1 FROM referentiel_fichier WHERE libelle = 'Nomenclature 125 A'), 'retour : fichiers gardés intacts';
END $$;
\ir ../125_referentiel_produits_central.sql
\ir ../125_referentiel_produits_central.sql
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_editeur_referentiel_produits_charger(text,text,bigint,jsonb)', 'EXECUTE')
           AND (SELECT count(*) FROM referentiel_substance_surveillee) = 8, 'aller rejoué deux fois, droits et substances remis';
END $$;

\echo 'Tests 125 : tous réussis'
ROLLBACK;
