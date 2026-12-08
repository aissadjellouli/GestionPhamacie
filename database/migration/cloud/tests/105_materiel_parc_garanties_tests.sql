-- =====================================================================
-- Tests du script 105 (service matériel, lot 3 : parc installé et garanties) et de son retour, en transaction ANNULÉE, sur une base où les
-- scripts centraux jusqu'au 105 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/105_materiel_parc_garanties_tests.sql
-- Droits (écrans seulement, table fermée, fonction interne à personne), éditeur seulement, contrôles avant le code, numéro de série unique par
-- modèle, deux garanties et leurs fins, garant fournisseur obligatoire, lien avec une commande livrée (lignes à poser), mise en service, états,
-- alerte des 30 jours, filtres, journal sans numéro de série, retour puis aller de nouveau.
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
    PERFORM cloud_compte_distant_creer('editeur.e105', 'Éditeur Parc', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e105@exemple.invalid', 'tests 105');
    PERFORM cloud_compte_distant_creer('titulaire.t105', 'Titulaire Parc', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't105@exemple.invalid', 'tests 105');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.e105', 'titulaire.t105');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('a5', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'editeur.e105';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('b5', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'titulaire.t105';
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000105', 'Essai 105 Active'), ('bbbbbbbb-0000-0000-0000-000000000105', 'Essai 105 Autre');
INSERT INTO materiel_fournisseur (raison_sociale, mode_vente, statut) VALUES ('Fournisseur Essai 105', 'revente', 'actif');
INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois, actif)
SELECT t.ty, 'Marque105', t.mo, f.id, 1000, 'montant', 0, 12, true FROM materiel_fournisseur f, (VALUES ('ordinateur', 'PC-105'), ('onduleur', 'OND-105')) t(ty, mo)
WHERE f.raison_sociale = 'Fournisseur Essai 105';
-- Une commande livrée de l'officine active : 2 PC et 1 onduleur
INSERT INTO materiel_commande (numero, officine_id, mode_vente, valide_jusqu_au, etape, envoye_le, accepte_le, paye_le, reglement_mode, commande_le, livre_le)
VALUES ('D-2026-9105', 'aaaaaaaa-0000-0000-0000-000000000105', 'revente', current_date + 30, 'livre', current_date - 5, current_date - 5, current_date - 4,
        'especes', current_date - 4, current_date - 2);
INSERT INTO materiel_commande_ligne (commande_id, article_id, fournisseur_id, designation, quantite, prix_achat, marge_type, marge_valeur, garantie_mois)
SELECT c.id, a.id, a.fournisseur_id, a.marque || ' ' || a.modele, CASE a.modele WHEN 'PC-105' THEN 2 ELSE 1 END, 1000, 'montant', 0, 12
FROM materiel_commande c, materiel_article a WHERE c.numero = 'D-2026-9105' AND a.marque = 'Marque105';

DO $$
DECLARE e text := repeat('a5', 32); t text := repeat('b5', 32); s text; refuse boolean := false;
        oa uuid := 'aaaaaaaa-0000-0000-0000-000000000105'; ob uuid := 'bbbbbbbb-0000-0000-0000-000000000105';
        f bigint; apc bigint; aond bigint; mpc bigint; mond bigint; c1 bigint; p1 bigint; p2 bigint; p3 bigint; x record; fn regprocedure; n bigint;
BEGIN
    SELECT id INTO f FROM materiel_fournisseur WHERE raison_sociale = 'Fournisseur Essai 105';
    SELECT id, modele_id INTO apc, mpc FROM materiel_article WHERE modele = 'PC-105';
    SELECT id, modele_id INTO aond, mond FROM materiel_article WHERE modele = 'OND-105';
    SELECT id INTO c1 FROM materiel_commande WHERE numero = 'D-2026-9105';

    -- ---- Droits ----
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matparc\_%') = 7, 'sept fonctions des écrans';
    FOR fn IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matparc\_%' LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('public', fn, 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_etat', fn, 'EXECUTE'), 'droits de ' || fn;
    END LOOP;
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_materiel_fin_garantie(date, integer)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_materiel_fin_garantie(date, integer)', 'EXECUTE'), 'fonction interne jamais accordée';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'materiel_parc', 'SELECT, INSERT, UPDATE, DELETE') AND NOT has_table_privilege('pharma_cloud_api', 'materiel_parc', 'SELECT')
           AND NOT has_table_privilege('pharma_cloud_etat', 'materiel_parc', 'SELECT') AND NOT has_table_privilege('public', 'materiel_parc', 'SELECT'), 'aucun droit direct';
    ASSERT (SELECT relrowsecurity FROM pg_class WHERE oid = 'public.materiel_parc'::regclass), 'sécurité par ligne';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p, unnest(p.proargnames) WITH ORDINALITY AS a(nom, n)
                       WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matparc\_%' AND p.proargmodes[a.n] IN ('o', 't')
                         AND a.nom IN ('code', 'motif', 'auteur', 'telephone', 'email', 'nom', 'identifiant', 'montant_ttc')), 'colonne interdite';

    -- ---- Éditeur seulement ----
    BEGIN PERFORM cloud_ecran_matparc_liste(t, NULL, NULL, NULL, NULL, 1, 20); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'liste : titulaire refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_matparc_enregistrer(t, NULL, oa, NULL, mpc, 'SN1', current_date, 'fournisseur', 12, f, 12, NULL, NULL, repeat('c', 64));
    EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'écriture : titulaire refusé'; refuse := false;

    -- ---- Lignes à poser (lot 2) ----
    ASSERT (SELECT count(*) FROM cloud_ecran_matparc_a_poser(e) WHERE commande_id = c1) = 2, 'deux lignes à poser';

    -- ---- Contrôles de forme AVANT le code (aucun code consommé) ----
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, NULL, ob, NULL, mpc, 'SN1', current_date, 'fournisseur', 12, f, 12, apc, c1, NULL)) = 'commande', 'commande d''une autre officine';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, NULL, mpc, '', current_date, 'fournisseur', 12, f, 12, NULL, NULL, NULL)) = 'serie', 'série vide';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, NULL, mpc, 'SN<1', current_date, 'fournisseur', 12, f, 12, NULL, NULL, NULL)) = 'serie', 'série avec chevron';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, NULL, mpc, 'SN1', current_date + 1, 'fournisseur', 12, f, 12, NULL, NULL, NULL)) = 'date', 'pose future';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, NULL, mpc, 'SN1', current_date, 'fournisseur', 12, NULL, 12, NULL, NULL, NULL)) = 'fournisseur', 'garant fournisseur sans fournisseur';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, NULL, mpc, 'SN1', current_date, 'autre', 12, f, 12, NULL, NULL, NULL)) = 'garant', 'garant inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, NULL, mpc, 'SN1', current_date, 'fournisseur', 121, f, 12, NULL, NULL, NULL)) = 'garantie', 'garantie hors bornes';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, NULL, mpc, 'SN1', current_date, 'fournisseur', 12, f, 12, aond, NULL, NULL)) = 'article', 'article d''un autre modèle';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, NULL, NULL, 'SN1', current_date, 'fournisseur', 12, f, 12, NULL, NULL, NULL)) = 'modele', 'modèle absent';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, NULL, mpc, 'SN1', current_date, 'fournisseur', 12, f, 12, NULL, NULL, NULL)) = 'aucun', 'code exigé';

    -- ---- Création depuis la commande livrée : garanties comptées depuis la pose ----
    s := pg_temp.code_action(e);
    SELECT * INTO x FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, 'Caisse 1', mpc, 'SN-PC-001', current_date - 360, 'fournisseur', 12, f, 24, apc, c1, s);
    ASSERT x.statut = 'ok' AND x.id IS NOT NULL, 'création : ' || x.statut; p1 := x.id;
    SELECT * INTO x FROM cloud_ecran_matparc_fiche(e, p1);
    ASSERT x.fin_pharmacien = ((current_date - 360) + interval '12 months')::date AND x.fin_fournisseur = ((current_date - 360) + interval '24 months')::date, 'fins calculées';
    ASSERT x.commande = 'D-2026-9105' AND x.fournisseur = 'Fournisseur Essai 105' AND x.marque = 'Marque105' AND x.type_materiel = 'ordinateur', 'fiche complète';
    ASSERT (SELECT poses FROM cloud_ecran_matparc_a_poser(e) WHERE commande_id = c1 AND article_id = apc) = 1, 'un PC posé sur deux';

    -- Même numéro de série pour le même modèle (sans casse) : refusé ; pour un autre modèle : permis
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, NULL, mpc, 'sn-pc-001', current_date, 'fournisseur', 12, f, 12, NULL, NULL, s)) = 'doublon', 'doublon de série';
    SELECT * INTO x FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, 'Arrière-boutique', mond, 'SN-PC-001', current_date, 'editeur', 6, NULL, 0, NULL, NULL, s);
    ASSERT x.statut = 'ok', 'même série, autre modèle ; garant éditeur sans fournisseur : ' || x.statut; p2 := x.id;
    s := pg_temp.code_action(e);
    SELECT * INTO x FROM cloud_ecran_matparc_enregistrer(e, NULL, oa, NULL, mpc, 'SN-PC-002', current_date - 400, 'fournisseur', 12, f, 12, apc, c1, s);
    ASSERT x.statut = 'ok', 'second PC'; p3 := x.id;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_matparc_a_poser(e) WHERE commande_id = c1 AND article_id = apc), 'PC tous posés : plus proposés';

    -- La commande d'origine ne change plus
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, p1, oa, 'Caisse 2', mpc, 'SN-PC-001', current_date - 360, 'fournisseur', 12, f, 24, apc, NULL, s)) = 'commande', 'commande figée';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_enregistrer(e, p1, oa, 'Caisse 2', mpc, 'SN-PC-001', current_date - 360, 'fournisseur', 12, f, 24, apc, c1, s)) = 'ok', 'modification';
    ASSERT (SELECT emplacement FROM cloud_ecran_matparc_fiche(e, p1)) = 'Caisse 2', 'emplacement modifié';

    -- ---- Alerte des 30 jours et filtres ----
    -- p1 : garantie due au pharmacien finit dans 5 jours ; p3 : toutes deux échues
    ASSERT (SELECT garanties_30j FROM cloud_ecran_matparc_alerte(e)) >= 1, 'alerte';
    ASSERT EXISTS (SELECT 1 FROM cloud_ecran_matparc_liste(e, 'Essai 105', NULL, NULL, '30j', 1, 20) WHERE id = p1), 'filtre 30 jours';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_matparc_liste(e, 'Essai 105', NULL, NULL, '30j', 1, 20) WHERE id = p3), 'échue hors des 30 jours';
    ASSERT EXISTS (SELECT 1 FROM cloud_ecran_matparc_liste(e, 'Essai 105', NULL, NULL, 'echue', 1, 20) WHERE id = p3), 'filtre échues';
    ASSERT (SELECT count(*) FROM cloud_ecran_matparc_liste(e, 'SN-PC-00', 'ordinateur', NULL, NULL, 1, 20)) = 2, 'recherche par série et type';

    -- ---- Mise en service ----
    ASSERT (SELECT statut FROM cloud_ecran_matparc_service(e, p1, current_date - 400, 'Technicien A', ARRAY['logiciel'], true, NULL, NULL)) = 'date', 'avant la pose';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_service(e, p1, current_date, 'T', ARRAY['logiciel'], true, NULL, NULL)) = 'technicien', 'technicien trop court';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_service(e, p1, current_date, 'Technicien A', ARRAY['autre'], true, NULL, NULL)) = 'essais', 'essai inconnu';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matparc_service(e, p1, current_date, 'Technicien A', ARRAY['logiciel', 'impression', 'logiciel'], true, 'RAS', s)) = 'ok', 'mise en service';
    SELECT * INTO x FROM cloud_ecran_matparc_fiche(e, p1);
    ASSERT x.service_essais = ARRAY['impression', 'logiciel'] AND x.service_accord AND x.service_technicien = 'Technicien A', 'fiche de mise en service';

    -- ---- États ----
    ASSERT (SELECT statut FROM cloud_ecran_matparc_etat(e, p2, 'en_service', NULL, NULL)) = 'etat', 'même état';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_etat(e, p2, 'retire', NULL, NULL)) = 'date', 'retrait sans date';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matparc_etat(e, p2, 'en_panne', NULL, s)) = 'ok', 'en panne';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matparc_etat(e, p2, 'retire', current_date, s)) = 'ok', 'retiré';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_etat(e, p2, 'en_service', NULL, NULL)) = 'fige', 'retrait définitif';
    ASSERT (SELECT statut FROM cloud_ecran_matparc_service(e, p2, current_date, 'Technicien A', '{}', false, NULL, NULL)) = 'retire', 'pas de mise en service d''un matériel retiré';

    -- ---- Journal : jamais le numéro de série ----
    SELECT count(*) INTO n FROM journal_acces_distant j JOIN compte_distant c ON c.id = j.compte_id
    WHERE c.identifiant = 'editeur.e105' AND j.evenement = 'materiel_parc';
    ASSERT n >= 10, 'décisions et refus journalisés';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_acces_distant j JOIN compte_distant c ON c.id = j.compte_id
                       WHERE c.identifiant = 'editeur.e105' AND j.objet ILIKE '%SN-%'), 'aucun numéro de série au journal';
END $$;

-- ---- Retour (deux fois) puis aller (deux fois) ----
\ir ../retour/107_materiel_droit_prix_achat_retour.sql
\ir ../retour/106_materiel_interventions_retour.sql
\ir ../retour/105_materiel_parc_garanties_retour.sql
\ir ../retour/105_materiel_parc_garanties_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.materiel_parc') IS NULL, 'table retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
                       AND (p.proname LIKE 'cloud\_ecran\_matparc\_%' OR p.proname = 'cloud_materiel_fin_garantie')), 'fonctions retirées';
    ASSERT to_regclass('public.materiel_commande') IS NOT NULL AND to_regclass('public.materiel_modele') IS NOT NULL, 'scripts 103 et 104 intacts';
END $$;
\ir ../105_materiel_parc_garanties.sql
\ir ../105_materiel_parc_garanties.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matparc\_%') = 7, 'aller rejoué';
END $$;
\echo 'Tests 105 : tous réussis (transaction annulée)'
ROLLBACK;
