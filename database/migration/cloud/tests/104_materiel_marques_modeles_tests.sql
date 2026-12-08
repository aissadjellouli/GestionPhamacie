-- =====================================================================
-- Tests du script 104 (service matériel : référentiel des marques et des modèles) et de son retour, en transaction ANNULÉE, sur une base où
-- les scripts centraux jusqu'au 104 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/104_materiel_marques_modeles_tests.sql
-- Droits (écrans seulement, tables fermées, déclencheur à personne), éditeur seulement, liste de départ pour les neuf types, article relié au
-- modèle du référentiel (orthographe du référentiel), marque et modèle absents ajoutés (origine editeur), garde-fou de la table (écriture
-- directe reliée, modèle d'un autre type refusé), journaux, retour (articles gardés en texte) puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e104', 'Éditeur Référentiel', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e104@exemple.invalid', 'tests 104');
    PERFORM cloud_compte_distant_creer('titulaire.t104', 'Titulaire Référentiel', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't104@exemple.invalid', 'tests 104');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.e104', 'titulaire.t104');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('a4', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'editeur.e104';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('b4', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'titulaire.t104';
INSERT INTO materiel_fournisseur (raison_sociale, mode_vente, statut) VALUES ('Fournisseur Essai 104', 'revente', 'actif');

DO $$
DECLARE tb text; f bigint := (SELECT id FROM materiel_fournisseur WHERE raison_sociale = 'Fournisseur Essai 104');
        e text := repeat('a4', 32); t text := repeat('b4', 32); refuse boolean := false; st text; a1 bigint; a2 bigint; a3 bigint; x record;
        nb_marques bigint; nb_modeles bigint; ty text;
BEGIN
    -- Droits : tables fermées, deux fonctions de lecture aux écrans, déclencheur à personne
    FOREACH tb IN ARRAY ARRAY['materiel_marque', 'materiel_modele'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_ecrans', tb, 'SELECT') AND NOT has_table_privilege('pharma_cloud_api', tb, 'SELECT')
               AND NOT has_table_privilege('pharma_cloud_etat', tb, 'SELECT') AND NOT has_table_privilege('public', tb, 'SELECT'), 'aucun droit direct sur ' || tb;
    END LOOP;
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matref\_%'
            AND has_function_privilege('pharma_cloud_ecrans', p.oid, 'EXECUTE') AND NOT has_function_privilege('public', p.oid, 'EXECUTE')) = 2, 'deux fonctions des écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_materiel_article_modele()', 'EXECUTE'), 'déclencheur à personne';
    BEGIN PERFORM cloud_ecran_matref_modeles(t, 'onduleur'); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'modèles : titulaire refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_matref_marques(t); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'marques : titulaire refusé'; refuse := false;

    -- Liste de départ : chaque type a des modèles du référentiel ; la liste d'un type ne rend que ce type
    FOREACH ty IN ARRAY ARRAY['ordinateur', 'imprimante_ticket', 'imprimante_etiquettes', 'scanner_douchette', 'tiroir_caisse', 'afficheur_client',
                              'onduleur', 'monnayeur', 'lecteur_carte'] LOOP
        ASSERT (SELECT count(*) FROM cloud_ecran_matref_modeles(e, ty) WHERE origine = 'referentiel') > 0, 'liste de départ : ' || ty;
    END LOOP;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_matref_modeles(e, 'onduleur') r JOIN materiel_modele mx ON mx.id = r.id WHERE mx.type_materiel <> 'onduleur'), 'un seul type';
    ASSERT (SELECT count(*) FROM cloud_ecran_matref_modeles(e, 'autre')) = 0, 'type inconnu : liste vide';
    ASSERT (SELECT count(*) FROM cloud_ecran_matref_marques(e)) = (SELECT count(*) FROM materiel_marque), 'toutes les marques';

    -- Article sur un modèle du référentiel saisi sans la casse : relié, orthographe du référentiel, rien d'ajouté
    SELECT r.marque, r.modele, r.id INTO x FROM cloud_ecran_matref_modeles(e, 'onduleur') r ORDER BY r.id LIMIT 1;
    SELECT count(*) INTO nb_modeles FROM materiel_modele;
    SELECT count(*) INTO nb_marques FROM materiel_marque;
    SELECT statut, article INTO st, a1 FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'onduleur', upper(x.marque), ' ' || lower(x.modele) || ' ', f,
        10000, 'pourcentage', 10, 24, NULL, true, pg_temp.code_action(e));
    ASSERT st = 'ok', 'article sur un modèle du référentiel : ' || st;
    ASSERT (SELECT modele_id = x.id AND marque = x.marque AND modele = x.modele FROM materiel_article WHERE id = a1), 'relié, orthographe du référentiel';
    ASSERT (SELECT count(*) FROM materiel_modele) = nb_modeles AND (SELECT count(*) FROM materiel_marque) = nb_marques, 'rien ajouté au référentiel';

    -- Marque et modèle absents : ajoutés (origine editeur, auteur), journalisés ; une marque connue n'est pas doublée
    SELECT statut, article INTO st, a2 FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'monnayeur', 'Marque Essai 104', 'Modèle Z-104', f,
        50000, 'montant', 0, 12, NULL, true, pg_temp.code_action(e));
    ASSERT st = 'ok', 'nouvelle marque et nouveau modèle : ' || st;
    ASSERT (SELECT m.origine = 'editeur' AND x2.origine = 'editeur' AND x2.type_materiel = 'monnayeur' AND m.cree_par IS NOT NULL
            FROM materiel_article a JOIN materiel_modele x2 ON x2.id = a.modele_id JOIN materiel_marque m ON m.id = x2.marque_id WHERE a.id = a2), 'ajoutés (editeur)';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'materiel_modele' AND objet LIKE 'cree:%'), 'journal : modèle ajouté';
    SELECT statut, article INTO st, a3 FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'onduleur', 'marque essai 104', 'OND-104', f,
        9000, 'montant', 0, 12, NULL, true, pg_temp.code_action(e));
    ASSERT st = 'ok' AND (SELECT count(*) FROM materiel_marque WHERE lower(nom) = 'marque essai 104') = 1, 'marque connue réutilisée';
    ASSERT (SELECT marque FROM materiel_article WHERE id = a3) = 'Marque Essai 104', 'orthographe de la marque du référentiel';
    -- Refus de forme inchangés (avant le code)
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'onduleur', '', 'X', f, 1, 'montant', 0, 0, NULL, true, NULL)) = 'marque', 'marque vide';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'onduleur', 'M', '<b>', f, 1, 'montant', 0, 0, NULL, true, NULL)) = 'modele', 'balise';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'onduleur', 'M', 'X', f, 1, 'montant', 0, 0, NULL, true, NULL)) = 'aucun', 'code exigé';

    -- Garde-fou de la table : écriture directe reliée ; modèle d'un autre type refusé
    INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois)
    VALUES ('tiroir_caisse', 'Marque Directe 104', 'TIR-104', f, 100, 'montant', 0, 0) RETURNING id INTO a3;
    ASSERT (SELECT modele_id IS NOT NULL FROM materiel_article WHERE id = a3), 'écriture directe reliée';
    BEGIN
        UPDATE materiel_article SET modele_id = (SELECT modele_id FROM materiel_article WHERE id = a2) WHERE id = a3;
    EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'modèle d''un autre type refusé'; refuse := false;
    UPDATE materiel_article SET modele_id = (SELECT x3.id FROM materiel_modele x3 WHERE x3.type_materiel = 'tiroir_caisse' AND x3.origine = 'referentiel' LIMIT 1) WHERE id = a3;
    ASSERT (SELECT a.marque = m.nom AND a.modele = x3.nom FROM materiel_article a JOIN materiel_modele x3 ON x3.id = a.modele_id JOIN materiel_marque m ON m.id = x3.marque_id
            WHERE a.id = a3), 'changement de modèle : textes réécrits';
END $$;

-- Retour (deux fois) : référentiel retiré, articles gardés en texte, fonction du 102 rendue
\ir ../retour/107_materiel_droit_prix_achat_retour.sql
\ir ../retour/106_materiel_interventions_retour.sql
\ir ../retour/105_materiel_parc_garanties_retour.sql
\ir ../retour/104_materiel_marques_modeles_retour.sql
\ir ../retour/104_materiel_marques_modeles_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.materiel_marque') IS NULL AND to_regclass('public.materiel_modele') IS NULL, 'retour : tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'materiel_article' AND column_name = 'modele_id'), 'retour : colonne retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
                       AND (p.proname LIKE 'cloud\_ecran\_matref\_%' OR p.proname = 'cloud_materiel_article_modele')), 'retour : fonctions retirées';
    ASSERT EXISTS (SELECT 1 FROM materiel_article WHERE marque = 'Marque Essai 104' AND modele = 'Modèle Z-104'), 'retour : articles gardés en texte';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_materiel_article_enregistrer(text, bigint, text, text, text, bigint, numeric, text, numeric, integer, date, boolean, text)', 'EXECUTE'),
        'retour : fonction d''enregistrement du 102 rendue';
    ASSERT position('materiel_marque' IN pg_get_functiondef('cloud_ecran_materiel_article_enregistrer(text, bigint, text, text, text, bigint, numeric, text, numeric, integer, date, boolean, text)'::regprocedure)) = 0,
        'retour : corps du 102';
END $$;
-- Aller de nouveau (deux fois) : articles présents versés au référentiel et reliés
\ir ../104_materiel_marques_modeles.sql
\ir ../104_materiel_marques_modeles.sql
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM materiel_article WHERE modele_id IS NULL), 'aller de nouveau : tous les articles reliés';
    ASSERT (SELECT origine FROM materiel_modele WHERE nom = 'Modèle Z-104') = 'editeur', 'aller de nouveau : article présent versé (editeur)';
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matref\_%'
            AND has_function_privilege('pharma_cloud_ecrans', p.oid, 'EXECUTE')) = 2, 'aller de nouveau : fonctions et droits';
    ASSERT (SELECT count(*) FROM materiel_modele WHERE origine = 'referentiel') > 0, 'aller de nouveau : liste de départ';
END $$;

\echo 'Tests 104 : tous réussis (transaction annulée)'
ROLLBACK;
