-- =====================================================================
-- Tests du script 103 (service matériel, lot 2 : commandes des officines) et de son retour, en transaction ANNULÉE, sur une base où les scripts
-- centraux jusqu'au 103 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/103_materiel_commandes_tests.sql
-- Droits (écrans seulement, tables fermées, fonction interne à personne), éditeur seulement, contrôles avant le code, création et numéro,
-- lignes (prix copiés du catalogue, marge ajustable jusqu'à zéro, retrait), formule dépliée, étapes en ordre strict avec leurs dates,
-- règlement unique, installation, annulation, pièces selon le mode, journaux sans prix, retour puis aller de nouveau.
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
    PERFORM cloud_compte_distant_creer('editeur.e103', 'Éditeur Commandes', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e103@exemple.invalid', 'tests 103');
    PERFORM cloud_compte_distant_creer('titulaire.t103', 'Titulaire Commandes', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't103@exemple.invalid', 'tests 103');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.e103', 'titulaire.t103');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('a3', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'editeur.e103';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('b3', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'titulaire.t103';
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000103', 'Essai 103 Active'), ('bbbbbbbb-0000-0000-0000-000000000103', 'Essai 103 Résiliée');
UPDATE officine SET resiliee_le = now() WHERE id = 'bbbbbbbb-0000-0000-0000-000000000103';
-- Catalogue d'essai : un fournisseur, trois articles (dont un retiré), une formule de deux articles
INSERT INTO materiel_fournisseur (raison_sociale, mode_vente, statut) VALUES ('Fournisseur Essai 103', 'revente', 'actif');
INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois, actif)
SELECT t.ty, 'Marque103', t.mo, f.id, t.pa, t.mt, t.mv, 12, t.ac FROM materiel_fournisseur f,
    (VALUES ('ordinateur', 'PC-A', 43210.00, 'pourcentage', 10.00, true), ('onduleur', 'OND-B', 8765.00, 'montant', 500.00, true),
            ('monnayeur', 'MON-C', 1000.00, 'montant', 0.00, false)) t(ty, mo, pa, mt, mv, ac)
WHERE f.raison_sociale = 'Fournisseur Essai 103';
INSERT INTO materiel_formule (type_formule, libelle, active) VALUES ('poste_caisse', 'Formule Essai 103', true), ('serveur', 'Formule Vide 103', true);
INSERT INTO materiel_formule_ligne (formule_id, article_id, quantite)
SELECT m.id, a.id, CASE a.modele WHEN 'PC-A' THEN 1 ELSE 2 END FROM materiel_formule m, materiel_article a
WHERE m.libelle = 'Formule Essai 103' AND a.marque = 'Marque103' AND a.actif;

DO $$
DECLARE e text := repeat('a3', 32); t text := repeat('b3', 32); c64 text := repeat('c', 64); s text; refuse boolean := false; n bigint;
        oa uuid := 'aaaaaaaa-0000-0000-0000-000000000103'; ob uuid := 'bbbbbbbb-0000-0000-0000-000000000103';
        a1 bigint; a2 bigint; a3 bigint; m1 bigint; m2 bigint; c1 bigint; c2 bigint; c3 bigint; st text; x record; fn regprocedure; tb text;
        j date := current_date; p1 bigint;
BEGIN
    SELECT id INTO a1 FROM materiel_article WHERE modele = 'PC-A'; SELECT id INTO a2 FROM materiel_article WHERE modele = 'OND-B';
    SELECT id INTO a3 FROM materiel_article WHERE modele = 'MON-C';
    SELECT id INTO m1 FROM materiel_formule WHERE libelle = 'Formule Essai 103'; SELECT id INTO m2 FROM materiel_formule WHERE libelle = 'Formule Vide 103';

    -- ---- Droits ----
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matcommande\_%') = 13, 'treize fonctions des écrans';
    FOR fn IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matcommande\_%' LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('public', fn, 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_etat', fn, 'EXECUTE'), 'droits de ' || fn;
    END LOOP;
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_materiel_commande_date_etape(bigint)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_materiel_commande_date_etape(bigint)', 'EXECUTE'), 'fonction interne jamais accordée';
    FOREACH tb IN ARRAY ARRAY['materiel_commande', 'materiel_commande_ligne', 'materiel_commande_piece'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_ecrans', tb, 'SELECT, INSERT, UPDATE, DELETE') AND NOT has_table_privilege('pharma_cloud_api', tb, 'SELECT, INSERT, UPDATE, DELETE')
               AND NOT has_table_privilege('pharma_cloud_etat', tb, 'SELECT') AND NOT has_table_privilege('public', tb, 'SELECT'), 'aucun droit direct sur ' || tb;
        ASSERT (SELECT relrowsecurity FROM pg_class WHERE oid = to_regclass('public.' || tb)), 'sécurité par ligne sur ' || tb;
    END LOOP;
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p, unnest(p.proargnames) WITH ORDINALITY AS a(nom, n)
                       WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matcommande\_%' AND p.proargmodes[a.n] IN ('o', 't')
                         AND a.nom IN ('code', 'motif', 'auteur', 'telephone', 'email', 'nom', 'identifiant', 'montant_ttc')), 'colonne interdite';

    -- ---- Éditeur seulement ; jeton inconnu refusé ----
    BEGIN PERFORM cloud_ecran_matcommande_liste(t, NULL, NULL, NULL, 1, 20); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'liste : titulaire refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_matcommande_creer(t, oa, 'revente', j + 30, c64); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'création : titulaire refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_matcommande_fiche(repeat('0', 64), 1); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'jeton inconnu refusé';

    -- ---- Création : contrôles AVANT le code ----
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_creer(e, oa, 'revente', j + 30, NULL)) = 'aucun', 'code exigé';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_creer(e, NULL, 'revente', j + 30, s)) = 'officine', 'officine absente';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_creer(e, ob, 'revente', j + 30, s)) = 'officine', 'officine résiliée';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_creer(e, oa, 'tout_central', j + 30, s)) = 'mode', 'mode C pas encore ouvert';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_creer(e, oa, 'revente', j - 1, s)) = 'validite', 'validité passée';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_creer(e, oa, 'revente', j + 400, s)) = 'validite', 'validité trop lointaine';
    ASSERT (SELECT utilise_le IS NULL FROM code_second_facteur WHERE empreinte_code = s ORDER BY id DESC LIMIT 1), 'code non consommé par un refus de forme';
    ASSERT (SELECT count(*) FROM materiel_commande) = 0, 'rien créé';
    SELECT statut, commande INTO st, c1 FROM cloud_ecran_matcommande_creer(e, oa, 'revente', j + 30, s);
    ASSERT st = 'ok' AND c1 IS NOT NULL, 'devis créé';
    ASSERT (SELECT utilise_le IS NOT NULL FROM code_second_facteur WHERE empreinte_code = s ORDER BY id DESC LIMIT 1), 'code consommé par la création';
    s := pg_temp.code_action(e);
    SELECT statut, commande INTO st, c2 FROM cloud_ecran_matcommande_creer(e, oa, 'mise_en_relation', j + 10, s);
    ASSERT st = 'ok', 'second devis créé';
    ASSERT (SELECT numero FROM materiel_commande WHERE id = c1) = 'D-' || to_char(j, 'YYYY') || '-0001'
           AND (SELECT numero FROM materiel_commande WHERE id = c2) = 'D-' || to_char(j, 'YYYY') || '-0002', 'numéros qui se suivent';
    SELECT * INTO x FROM cloud_ecran_matcommande_fiche(e, c1);
    ASSERT x.etape = 'brouillon' AND x.officine = 'Essai 103 Active' AND x.nb_lignes = 0 AND x.total_vente = 0 AND x.valide_jusqu_au = j + 30, 'fiche du brouillon';
    ASSERT (SELECT count(*) FROM cloud_ecran_matcommande_officines(e, 'essai 103')) = 1, 'officines proposées : la résiliée est écartée';
    ASSERT (SELECT count(*) FROM cloud_ecran_matcommande_officines(e, NULL)) = 0, 'officines proposées : rien sans texte';

    -- ---- Lignes : prix copiés du catalogue, marge ajustable, retrait ----
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, 999999, a1, 1, NULL, NULL, s)) = 'inconnu', 'commande inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, 999999, 1, NULL, NULL, s)) = 'article', 'article inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a3, 1, NULL, NULL, s)) = 'article', 'article retiré du catalogue';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a1, 100, NULL, NULL, s)) = 'quantite', 'quantité trop grande';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a1, 0, NULL, NULL, s)) = 'absent', 'retrait d''une ligne absente';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a1, 1, 'montant', NULL, s)) = 'marge', 'marge incomplète';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a1, 1, 'pourcentage', 1001, s)) = 'marge', 'pourcentage trop grand';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a1, 1, 'montant', -1, s)) = 'marge', 'marge négative';
    ASSERT (SELECT utilise_le IS NULL FROM code_second_facteur WHERE empreinte_code = s ORDER BY id DESC LIMIT 1), 'lignes : code non consommé par un refus';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a1, 2, NULL, NULL, s)) = 'ok', 'ligne ajoutée à la marge du catalogue';
    SELECT * INTO x FROM cloud_ecran_matcommande_lignes(e, c1);
    ASSERT x.quantite = 2 AND x.prix_achat = 43210.00 AND x.marge_type = 'pourcentage' AND x.marge_valeur = 10 AND x.prix_vente = 47531.00
           AND x.total_vente = 95062.00 AND x.designation = 'Marque103 PC-A' AND x.fournisseur = 'Fournisseur Essai 103' AND x.garantie_mois = 12, 'ligne : copie et prix calculé';
    -- Le catalogue change : le devis garde ses prix
    UPDATE materiel_article SET prix_achat = 50000, marge_valeur = 20 WHERE id = a1;
    ASSERT (SELECT prix_achat = 43210.00 AND marge_valeur = 10 FROM cloud_ecran_matcommande_lignes(e, c1)), 'prix figés à l''ajout';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a1, 1, 'montant', 0, s)) = 'ok', 'marge ramenée à zéro';
    ASSERT (SELECT quantite = 1 AND prix_vente = 43210.00 AND marge_type = 'montant' FROM cloud_ecran_matcommande_lignes(e, c1)), 'marge à zéro : prix de vente = prix d''achat';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a1, 3, NULL, NULL, s)) = 'ok', 'quantité changée, marge gardée';
    ASSERT (SELECT quantite = 3 AND marge_type = 'montant' AND marge_valeur = 0 FROM cloud_ecran_matcommande_lignes(e, c1)), 'marge inchangée quand elle n''est pas donnée';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a1, 0, NULL, NULL, s)) = 'ok', 'ligne retirée';
    ASSERT (SELECT count(*) FROM materiel_commande_ligne WHERE commande_id = c1) = 0, 'plus aucune ligne';

    -- ---- Formule dépliée ----
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_formule(e, c1, 999999, s)) = 'formule', 'formule inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_formule(e, c1, m2, s)) = 'formule', 'formule vide';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_formule(e, c1, m1, s)) = 'ok', 'formule dépliée';
    ASSERT (SELECT count(*) FROM materiel_commande_ligne WHERE commande_id = c1) = 2
           AND (SELECT quantite FROM materiel_commande_ligne WHERE commande_id = c1 AND article_id = a2) = 2
           AND (SELECT prix_achat FROM materiel_commande_ligne WHERE commande_id = c1 AND article_id = a1) = 50000, 'une ligne par article, aux prix du moment';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_formule(e, c1, m1, s)) = 'ok', 'formule ajoutée une seconde fois';
    ASSERT (SELECT quantite FROM materiel_commande_ligne WHERE commande_id = c1 AND article_id = a2) = 4, 'quantités ajoutées';
    UPDATE materiel_commande_ligne SET quantite = 98 WHERE commande_id = c1 AND article_id = a2;
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_formule(e, c1, m1, s)) = 'quantite', 'formule : dépassement de 99 refusé';
    UPDATE materiel_commande_ligne SET quantite = 2 WHERE commande_id = c1 AND article_id = a2;
    UPDATE materiel_commande_ligne SET quantite = 1 WHERE commande_id = c1 AND article_id = a1;
    SELECT * INTO x FROM cloud_ecran_matcommande_fiche(e, c1);
    -- 1 × 50 000 à 20 % = 60 000 ; 2 × (8 765 + 500) = 18 530
    ASSERT x.nb_lignes = 2 AND x.total_achat = 67530.00 AND x.total_vente = 78530.00, 'totaux de la fiche';
    ASSERT (SELECT total_vente = 78530.00 AND nb_lignes = 2 AND total = 1 FROM cloud_ecran_matcommande_liste(e, 'essai 103', 'brouillon', 'revente', 1, 20)), 'liste filtrée';
    ASSERT (SELECT count(*) FROM cloud_ecran_matcommande_liste(e, 'D-', NULL, 'mise_en_relation', 1, 20)) = 1, 'liste : filtre par numéro et mode';

    -- ---- En-tête ----
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_entete(e, c1, 'revente', j - 2, s)) = 'validite', 'en-tête : validité passée';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_entete(e, c1, 'revente', j + 5, s)) = 'ok', 'en-tête modifié';
    s := pg_temp.code_action(e);

    -- ---- Étapes en ordre strict ----
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'accepte', j, NULL, s)) = 'etape', 'étape sautée refusée';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'envoye', j + 1, NULL, s)) = 'date', 'date future refusée';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'envoye', NULL, NULL, s)) = 'date', 'date absente refusée';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c2, 'envoye', j, NULL, s)) = 'vide', 'devis sans ligne : envoi refusé';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, 999999, 'envoye', j, NULL, s)) = 'inconnu', 'commande inconnue';
    ASSERT (SELECT utilise_le IS NULL FROM code_second_facteur WHERE empreinte_code = s ORDER BY id DESC LIMIT 1), 'étapes : code non consommé par un refus';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'envoye', j, NULL, s)) = 'ok', 'devis envoyé';
    s := pg_temp.code_action(e);
    -- Encore modifiable tant qu'il n'est pas accepté
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a2, 2, 'montant', 500, s)) = 'ok', 'ligne modifiable après l''envoi';
    s := pg_temp.code_action(e);
    -- Acceptation après la validité : refusée
    UPDATE materiel_commande SET valide_jusqu_au = j - 1, envoye_le = j - 3, cree_le = now() - interval '5 days' WHERE id = c1;
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'accepte', j, NULL, s)) = 'perime', 'acceptation après la validité';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'accepte', j - 4, NULL, s)) = 'date', 'date avant l''envoi';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'accepte', j - 2, NULL, s)) = 'ok', 'devis accepté';
    s := pg_temp.code_action(e);
    -- Accepté : plus rien ne se modifie
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c1, a2, 1, NULL, NULL, s)) = 'fige', 'ligne figée après l''acceptation';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_formule(e, c1, m1, s)) = 'fige', 'formule figée après l''acceptation';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_entete(e, c1, 'revente', j + 5, s)) = 'fige', 'en-tête figé après l''acceptation';
    -- Règlement comptant unique
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'paye', j - 1, NULL, s)) = 'reglement', 'mode de règlement exigé';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'paye', j - 1, 'credit', s)) = 'reglement', 'mode de règlement inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'commande', j - 1, NULL, s)) = 'etape', 'commande au fournisseur avant le paiement : refusée';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'paye', j - 1, 'cheque', s)) = 'ok', 'commande payée';
    ASSERT (SELECT paye_le = j - 1 AND reglement_mode = 'cheque' AND etape = 'paye' FROM cloud_ecran_matcommande_fiche(e, c1)), 'règlement noté';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'paye', j, 'especes', s)) = 'etape', 'un seul règlement';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'commande', j - 1, NULL, s)) = 'ok', 'commandé au fournisseur';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'livre', j, NULL, s)) = 'ok', 'livré';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'installe', j, NULL, s)) = 'monteur', 'installation : qui monte est exigé';
    -- Installation
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_installation(e, c1, 'voisin', j, s)) = 'monteur', 'monteur inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_installation(e, c1, 'technicien', j + 800, s)) = 'date', 'date prévue trop lointaine';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_installation(e, c1, 'technicien', j + 3, s)) = 'ok', 'installation prévue';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_annuler(e, c1, 'Le pharmacien renonce', s)) = 'etape', 'annulation refusée après la livraison';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'installe', j, NULL, s)) = 'ok', 'installé';
    s := pg_temp.code_action(e);
    SELECT * INTO x FROM cloud_ecran_matcommande_fiche(e, c1);
    ASSERT x.etape = 'installe' AND x.installe_le = j AND x.monteur = 'technicien' AND x.installation_prevue_le = j + 3 AND x.envoye_le = j - 3
           AND x.accepte_le = j - 2 AND x.commande_le = j - 1 AND x.livre_le = j, 'fiche : toutes les dates d''étape';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c1, 'installe', j, NULL, s)) = 'etape', 'plus d''étape après l''installation';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_installation(e, c1, 'fournisseur', NULL, s)) = 'fige', 'installation figée une fois faite';

    -- ---- Pièces selon le mode ----
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c2, NULL, 'facture_marge', 'FM-1', j, 100, NULL, s)) = 'etape', 'pièce refusée avant l''acceptation';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c1, NULL, 'facture_marge', 'FM-1', j, 100, NULL, s)) = 'type', 'pièce du mauvais mode';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c1, NULL, 'facture_pharmacien', ' ', j, 100, NULL, s)) = 'numero', 'numéro absent';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c1, NULL, 'facture_pharmacien', 'F-1', j + 1, 100, NULL, s)) = 'date', 'date future';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c1, NULL, 'facture_pharmacien', 'F-1', j, -1, NULL, s)) = 'montant', 'montant négatif';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c1, NULL, 'facture_pharmacien', 'F-1', j, 100, 'du', s)) = 'etat', 'état réservé au reversement';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c1, 999999, 'facture_pharmacien', 'F-1', j, 100, NULL, s)) = 'absent', 'pièce à corriger introuvable';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c1, NULL, 'facture_pharmacien', 'F-1', j, 78530.004, NULL, s)) = 'ok', 'facture au pharmacien suivie';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c1, NULL, 'facture_pharmacien', 'f-1', j, 5, NULL, s)) = 'existe', 'même type et même numéro refusés';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c1, NULL, 'facture_achat', 'F-1', j, 67530, NULL, s)) = 'ok', 'facture d''achat suivie';
    s := pg_temp.code_action(e);
    SELECT id INTO p1 FROM cloud_ecran_matcommande_pieces(e, c1) WHERE type_piece = 'facture_pharmacien';
    ASSERT (SELECT montant FROM cloud_ecran_matcommande_pieces(e, c1) WHERE id = p1) = 78530.00, 'montant arrondi au centime';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c1, p1, 'facture_pharmacien', 'F-1 bis', j, 78000, NULL, s)) = 'ok', 'pièce corrigée';
    s := pg_temp.code_action(e);
    ASSERT (SELECT numero = 'F-1 bis' AND montant = 78000 FROM cloud_ecran_matcommande_pieces(e, c1) WHERE id = p1) AND (SELECT count(*) FROM cloud_ecran_matcommande_pieces(e, c1)) = 2, 'deux pièces';
    -- Mise en relation : reversement dû puis reçu
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(e, c2, a2, 1, NULL, NULL, s)) = 'ok', 'ligne du second devis';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c2, 'envoye', j, NULL, s)) = 'ok', 'second devis envoyé';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c2, 'accepte', j, NULL, s)) = 'ok', 'second devis accepté';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c2, NULL, 'facture_pharmacien', 'F-9', j, 10, NULL, s)) = 'type', 'mise en relation : pas de facture du central au pharmacien';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c2, NULL, 'reversement', 'R-1', j, 500, NULL, s)) = 'etat', 'reversement : état exigé';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c2, NULL, 'reversement', 'R-1', j, 500, 'paye', s)) = 'etat', 'reversement : état inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c2, NULL, 'reversement', 'R-1', j, 500, 'du', s)) = 'ok', 'reversement dû';
    s := pg_temp.code_action(e);
    SELECT id INTO p1 FROM cloud_ecran_matcommande_pieces(e, c2);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c2, p1, 'reversement', 'R-1', j, 500, 'recu', s)) = 'ok', 'reversement reçu';
    s := pg_temp.code_action(e);
    ASSERT (SELECT etat FROM cloud_ecran_matcommande_pieces(e, c2)) = 'recu', 'état du reversement';

    -- ---- Annulation ----
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_annuler(e, c2, ' x ', s)) = 'motif', 'motif trop court';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_annuler(e, c2, 'Motif <b>', s)) = 'motif', 'balise refusée';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_annuler(e, c2, '  Le pharmacien   renonce ', s)) = 'ok', 'commande annulée';
    s := pg_temp.code_action(e);
    SELECT * INTO x FROM cloud_ecran_matcommande_fiche(e, c2);
    ASSERT x.etape = 'annule' AND x.annule_motif = 'Le pharmacien renonce' AND x.annule_le IS NOT NULL, 'fiche annulée, motif nettoyé';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_annuler(e, c2, 'Encore une fois', s)) = 'etape', 'déjà annulée';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_avancer(e, c2, 'paye', j, 'especes', s)) = 'etape', 'plus d''étape après l''annulation';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_piece(e, c2, NULL, 'facture_marge', 'FM-2', j, 10, NULL, s)) = 'etape', 'plus de pièce après l''annulation';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_installation(e, c2, 'fournisseur', NULL, s)) = 'fige', 'installation figée après l''annulation';

    -- ---- Journaux : décisions et refus notés ; jamais un prix ----
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'materiel_commande' AND resultat = 'ok' AND objet = 'cree:' || c1 AND officine_id = oa), 'journal des accès : création';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'materiel_commande' AND resultat = 'refus' AND objet = 'avancer:etape'), 'journal des accès : refus';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'materiel_commande' AND objet = 'installe:' || c1), 'journal des accès : étape';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'materiel_commande_etape' AND officine_id = oa) = 8, 'journal de sécurité : huit changements d''étape';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'materiel_commande_annulee') = 1 AND (SELECT count(*) FROM journal_securite WHERE evenement = 'materiel_commande_creee') = 2, 'journal de sécurité : créations et annulation';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE evenement LIKE 'materiel\_commande%'
                       AND (detail LIKE '%43210%' OR detail LIKE '%50000%' OR detail LIKE '%78530%' OR detail LIKE '%67530%' OR detail ILIKE '%renonce%')), 'journal de sécurité sans prix ni motif';
END $$;

-- ---- Retour arrière du 103 puis aller de nouveau ----
-- Le script 104 (référentiel des marques et modèles) suit le 103 : son retour passe d'abord (transaction annulée : rien à rejouer)
\ir ../retour/108_materiel_demandes_poste_retour.sql
\ir ../retour/107_materiel_droit_prix_achat_retour.sql
\ir ../retour/106_materiel_interventions_retour.sql
\ir ../retour/105_materiel_parc_garanties_retour.sql
\ir ../retour/104_materiel_marques_modeles_retour.sql
\ir ../retour/103_materiel_commandes_retour.sql
\ir ../retour/103_materiel_commandes_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.materiel_commande') IS NULL AND to_regclass('public.materiel_commande_ligne') IS NULL AND to_regclass('public.materiel_commande_piece') IS NULL, 'retour : tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND (p.proname LIKE 'cloud\_ecran\_matcommande\_%' OR p.proname = 'cloud_materiel_commande_date_etape')), 'retour : fonctions retirées';
    ASSERT to_regclass('public.materiel_article') IS NOT NULL AND (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_materiel\_%') = 13, 'retour : le lot 1 est gardé';
END $$;
\ir ../103_materiel_commandes.sql
\ir ../103_materiel_commandes.sql
DO $$ BEGIN
    ASSERT to_regclass('public.materiel_commande') IS NOT NULL AND (SELECT count(*) FROM materiel_commande) = 0, 'aller de nouveau : tables vides';
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matcommande\_%'
            AND has_function_privilege('pharma_cloud_ecrans', p.oid, 'EXECUTE')) = 13, 'aller de nouveau : fonctions et droits';
END $$;

\echo 'Tests 103 : tous réussis (transaction annulée)'
ROLLBACK;
