-- =====================================================================
-- Tests du script 102 (service matériel, lot 1 : fournisseurs, catalogue et formules) et de son retour, en transaction ANNULÉE, sur une base où
-- les scripts centraux jusqu'au 102 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/102_materiel_fournisseurs_catalogue_tests.sql
-- Droits (écrans seulement, tables fermées, fonctions internes à personne), éditeur seulement, contrôles avant le code, fournisseur (création,
-- doublon, wilayas, modification), notes en ajout seul et sans code, catalogue (prix de vente calculé, bornes, fournisseur arrêté, filtres),
-- formules (lignes, totaux, retrait), journaux sans contact ni prix, retour puis aller de nouveau.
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
    PERFORM cloud_compte_distant_creer('editeur.e102', 'Éditeur Matériel', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e102@exemple.invalid', 'tests 102');
    PERFORM cloud_compte_distant_creer('titulaire.t102', 'Titulaire Matériel', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't102@exemple.invalid', 'tests 102');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.e102', 'titulaire.t102');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('a2', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'editeur.e102';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('b2', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'titulaire.t102';

DO $$
DECLARE e text := repeat('a2', 32); t text := repeat('b2', 32); c64 text := repeat('c', 64); s text; refuse boolean := false; n bigint;
        f1 bigint; f2 bigint; a1 bigint; a2 bigint; m1 bigint; st text; x record; fn regprocedure; tb text;
BEGIN
    -- ---- Droits ----
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_materiel\_%') = 13, 'treize fonctions des écrans';
    FOR fn IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_materiel\_%' LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('public', fn, 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_etat', fn, 'EXECUTE'), 'droits de ' || fn;
    END LOOP;
    FOR fn IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname IN ('cloud_materiel_prix_vente', 'cloud_materiel_texte', 'cloud_materiel_note_ajout_seul') LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('public', fn, 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE'), 'fonction interne jamais accordée : ' || fn;
    END LOOP;
    FOREACH tb IN ARRAY ARRAY['materiel_fournisseur', 'materiel_fournisseur_wilaya', 'materiel_fournisseur_note', 'materiel_article', 'materiel_formule', 'materiel_formule_ligne'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_ecrans', tb, 'SELECT, INSERT, UPDATE, DELETE') AND NOT has_table_privilege('pharma_cloud_api', tb, 'SELECT, INSERT, UPDATE, DELETE')
               AND NOT has_table_privilege('pharma_cloud_etat', tb, 'SELECT') AND NOT has_table_privilege('public', tb, 'SELECT'), 'aucun droit direct sur ' || tb;
    END LOOP;
    -- Aucune colonne interdite aux écrans (liste du test 031) dans ces fonctions
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p, unnest(p.proargnames) WITH ORDINALITY AS a(nom, n)
                       WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_materiel\_%' AND p.proargmodes[a.n] IN ('o', 't')
                         AND a.nom IN ('code', 'motif', 'auteur', 'telephone', 'email', 'nom', 'identifiant', 'montant_ttc')), 'colonne interdite';

    -- ---- Éditeur seulement ; jeton inconnu refusé ----
    BEGIN PERFORM cloud_ecran_materiel_fournisseurs(t, NULL, NULL, NULL, 1, 20); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'liste : titulaire refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_materiel_article_enregistrer(t, NULL, 'onduleur', 'M', 'X', 1, 10, 'montant', 1, 12, NULL, true, c64); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'article : titulaire refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_materiel_formules(repeat('0', 64), NULL, 1, 20); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'jeton inconnu refusé';

    -- ---- Fournisseur : contrôles AVANT le code (aucun code consommé) ----
    -- Code exigé (aucun code en cours)
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, 'Info Sétif', NULL, NULL, NULL, NULL, NULL, false, 'revente', 'discussion', NULL, NULL)) = 'aucun', 'code exigé';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, ' x ', NULL, NULL, NULL, NULL, NULL, false, 'revente', 'discussion', NULL, s)) = 'raison', 'raison trop courte';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, 'Info <b>', NULL, NULL, NULL, NULL, NULL, false, 'revente', 'discussion', NULL, s)) = 'raison', 'balise';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, 'Info Sétif', 'A', NULL, NULL, NULL, NULL, false, 'revente', 'discussion', NULL, s)) = 'contact', 'nom du contact';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, 'Info Sétif', NULL, NULL, '12ab', NULL, NULL, false, 'revente', 'discussion', NULL, s)) = 'telephone', 'téléphone';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, 'Info Sétif', NULL, NULL, NULL, 'pas-un-mail', NULL, false, 'revente', 'discussion', NULL, s)) = 'email', 'e-mail';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, 'Info Sétif', NULL, NULL, NULL, NULL, 400, false, 'revente', 'discussion', NULL, s)) = 'delai', 'délai';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, 'Info Sétif', NULL, NULL, NULL, NULL, NULL, false, 'tout_central', 'discussion', NULL, s)) = 'mode', 'mode C pas encore ouvert';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, 'Info Sétif', NULL, NULL, NULL, NULL, NULL, false, 'revente', 'autre', NULL, s)) = 'statut', 'statut';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, 'Info Sétif', NULL, NULL, NULL, NULL, NULL, false, 'revente', 'discussion', ARRAY['16', 'ZZ'], s)) = 'wilaya', 'wilaya inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, 999999, 'Info Sétif', NULL, NULL, NULL, NULL, NULL, false, 'revente', 'discussion', NULL, s)) = 'inconnu', 'fournisseur inconnu';
    ASSERT (SELECT utilise_le IS NULL FROM code_second_facteur WHERE empreinte_code = s ORDER BY id DESC LIMIT 1), 'code non consommé par un refus de forme';
    ASSERT (SELECT count(*) FROM materiel_fournisseur) = 0, 'rien créé';

    -- ---- Fournisseur : création, doublon, modification, wilayas ----
    SELECT statut, fournisseur INTO st, f1 FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, '  Info   Sétif ', 'Karim Essai', 'Commercial', '0550 12 34 56', 'Contact@Exemple.INVALID',
        3, true, 'revente', 'actif', ARRAY['19', '16', '16'], s);
    ASSERT st = 'ok' AND f1 IS NOT NULL, 'fournisseur créé';
    SELECT * INTO x FROM cloud_ecran_materiel_fournisseur(e, f1);
    ASSERT x.raison_sociale = 'Info Sétif' AND x.contact_telephone = '0550123456' AND x.contact_email = 'contact@exemple.invalid' AND x.wilayas = '16,19'
           AND x.montage AND x.delai_livraison_jours = 3 AND x.statut = 'actif', 'fiche : texte nettoyé, wilayas triées et dédoublonnées';
    ASSERT (SELECT utilise_le IS NOT NULL FROM code_second_facteur WHERE empreinte_code = s ORDER BY id DESC LIMIT 1), 'code consommé par la création';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, 'INFO sétif', NULL, NULL, NULL, NULL, NULL, false, 'revente', 'discussion', NULL, s)) = 'existe', 'doublon sans casse';
    SELECT statut, fournisseur INTO st, f2 FROM cloud_ecran_materiel_fournisseur_enregistrer(e, NULL, 'Caisse Oran', NULL, NULL, NULL, NULL, NULL, false, 'mise_en_relation', 'discussion', ARRAY['31'], s);
    ASSERT st = 'ok', 'second fournisseur';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, f1, 'Info Sétif', NULL, NULL, NULL, NULL, 5, false, 'revente', 'actif', ARRAY['19', '34'], s)) = 'ok', 'modification';
    SELECT * INTO x FROM cloud_ecran_materiel_fournisseur(e, f1);
    ASSERT x.wilayas = '19,34' AND x.contact_nom IS NULL AND x.contact_email IS NULL AND NOT x.montage AND x.modifie_le IS NOT NULL, 'modification : wilayas remplacées, contact retiré';
    -- Liste : filtres texte, statut, wilaya ; total
    ASSERT (SELECT total FROM cloud_ecran_materiel_fournisseurs(e, NULL, NULL, NULL, 1, 20) LIMIT 1) = 2, 'deux fournisseurs';
    ASSERT (SELECT count(*) FROM cloud_ecran_materiel_fournisseurs(e, 'sétif', NULL, NULL, 1, 20)) = 1, 'filtre texte';
    ASSERT (SELECT count(*) FROM cloud_ecran_materiel_fournisseurs(e, NULL, 'actif', NULL, 1, 20)) = 1, 'filtre statut';
    ASSERT (SELECT raison_sociale FROM cloud_ecran_materiel_fournisseurs(e, NULL, NULL, '31', 1, 20)) = 'Caisse Oran', 'filtre wilaya';
    ASSERT (SELECT count(*) FROM cloud_ecran_materiel_fournisseurs(e, NULL, 'n''importe', 'xx', 1, 20)) = 2, 'filtres hors liste ignorés';
    ASSERT (SELECT nb_wilayas FROM cloud_ecran_materiel_fournisseurs(e, 'sétif', NULL, NULL, 1, 20)) = 2, 'nombre de wilayas';

    -- ---- Notes : sans code, ajout seul ----
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_noter(e, f1, ' a ')) = 'texte', 'note trop courte';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_noter(e, 999999, 'Premier appel')) = 'inconnu', 'note : fournisseur inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_noter(e, f1, 'Premier appel : liste de prix demandée')) = 'ok', 'note ajoutée';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_noter(e, f1, 'Liste reçue')) = 'ok', 'seconde note';
    SELECT * INTO x FROM cloud_ecran_materiel_fournisseur_notes(e, f1) LIMIT 1;
    ASSERT x.texte = 'Liste reçue' AND x.par = 'Éditeur Matériel', 'notes : la plus récente d''abord, avec son auteur';
    BEGIN UPDATE materiel_fournisseur_note SET texte = 'réécrit'; EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'note : modification refusée'; refuse := false;
    BEGIN DELETE FROM materiel_fournisseur_note; EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'note : suppression refusée'; refuse := false;

    -- ---- Catalogue : prix de vente calculé, bornes ----
    ASSERT cloud_materiel_prix_vente(1000, 'montant', 250) = 1250.00 AND cloud_materiel_prix_vente(1000, 'pourcentage', 12.5) = 1125.00
           AND cloud_materiel_prix_vente(999.99, 'pourcentage', 0) = 999.99 AND cloud_materiel_prix_vente(33.33, 'pourcentage', 10) = 36.66, 'prix de vente calculé';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'clavier', 'Epson', 'TM-T20', f1, 30000, 'pourcentage', 10, 12, NULL, true, s)) = 'type', 'type hors liste';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', ' ', 'TM-T20', f1, 30000, 'pourcentage', 10, 12, NULL, true, s)) = 'marque', 'marque vide';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', 'Epson', NULL, f1, 30000, 'pourcentage', 10, 12, NULL, true, s)) = 'modele', 'modèle absent';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', 'Epson', 'TM-T20', 999999, 30000, 'pourcentage', 10, 12, NULL, true, s)) = 'fournisseur', 'fournisseur inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', 'Epson', 'TM-T20', f1, -1, 'pourcentage', 10, 12, NULL, true, s)) = 'prix', 'prix négatif';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', 'Epson', 'TM-T20', f1, 10.005, 'pourcentage', 10, 12, NULL, true, s)) = 'prix', 'trois décimales';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', 'Epson', 'TM-T20', f1, 30000, 'pourcentage', 1000.01, 12, NULL, true, s)) = 'marge', 'pourcentage trop grand';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', 'Epson', 'TM-T20', f1, 30000, 'forfait', 10, 12, NULL, true, s)) = 'marge', 'type de marge';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', 'Epson', 'TM-T20', f1, 30000, 'montant', -5, 12, NULL, true, s)) = 'marge', 'marge négative';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', 'Epson', 'TM-T20', f1, 30000, 'pourcentage', 10, 121, NULL, true, s)) = 'garantie', 'garantie';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', 'Epson', 'TM-T20', f1, 30000, 'pourcentage', 10, 12, current_date + 2, true, s)) = 'essai', 'essai futur';
    ASSERT (SELECT utilise_le IS NULL FROM code_second_facteur WHERE empreinte_code = s ORDER BY id DESC LIMIT 1), 'article : code non consommé par un refus de forme';
    SELECT statut, article INTO st, a1 FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', 'Epson', ' TM-T20 ', f1, 30000, 'pourcentage', 10, 12, current_date - 3, true, s);
    ASSERT st = 'ok', 'article créé';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'imprimante_ticket', 'EPSON', 'tm-t20', f1, 1, 'montant', 0, 0, NULL, true, s)) = 'existe', 'même modèle chez le même fournisseur';
    SELECT statut, article INTO st, a2 FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'tiroir_caisse', 'Safescan', 'SD-4141', f2, 8000.50, 'montant', 0, 24, NULL, true, s);
    ASSERT st = 'ok', 'marge réductible à zéro';
    SELECT * INTO x FROM cloud_ecran_materiel_articles(e, 'tm-t', NULL, NULL, NULL, 1, 20);
    ASSERT x.prix_achat = 30000 AND x.prix_vente = 33000.00 AND x.fournisseur = 'Info Sétif' AND x.modele = 'TM-T20' AND x.essaye_le = current_date - 3, 'liste : prix de vente calculé';
    ASSERT (SELECT prix_vente FROM cloud_ecran_materiel_articles(e, NULL, 'tiroir_caisse', NULL, NULL, 1, 20)) = 8000.50, 'marge nulle : prix de vente = prix d''achat';
    ASSERT (SELECT count(*) FROM cloud_ecran_materiel_articles(e, NULL, NULL, f2, NULL, 1, 20)) = 1 AND (SELECT count(*) FROM cloud_ecran_materiel_articles(e, NULL, NULL, NULL, 'essaye', 1, 20)) = 1
           AND (SELECT count(*) FROM cloud_ecran_materiel_articles(e, NULL, NULL, NULL, 'non_essaye', 1, 20)) = 1, 'filtres fournisseur et essai';
    -- Fournisseur arrêté : refusé pour un nouvel article, gardé pour un article existant
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_fournisseur_enregistrer(e, f2, 'Caisse Oran', NULL, NULL, NULL, NULL, NULL, false, 'mise_en_relation', 'arrete', ARRAY['31'], s)) = 'ok', 'fournisseur arrêté';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, NULL, 'onduleur', 'APC', 'BX700', f2, 15000, 'pourcentage', 5, 24, NULL, true, s)) = 'fournisseur', 'nouvel article chez un fournisseur arrêté';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(e, a2, 'tiroir_caisse', 'Safescan', 'SD-4141', f2, 8200, 'montant', 300, 24, NULL, false, s)) = 'ok', 'article existant modifié et retiré du catalogue';
    ASSERT (SELECT count(*) FROM cloud_ecran_materiel_articles(e, NULL, NULL, NULL, 'inactif', 1, 20)) = 1, 'filtre inactif';
    ASSERT (SELECT count(*) FROM cloud_ecran_materiel_articles_choix(e)) = 1, 'choix d''une formule : articles actifs seulement';
    ASSERT (SELECT count(*) FROM cloud_ecran_materiel_fournisseurs_choix(e)) = 2, 'choix des fournisseurs';
    ASSERT (SELECT nb_articles FROM cloud_ecran_materiel_fournisseurs(e, 'sétif', NULL, NULL, 1, 20)) = 1, 'nombre d''articles du fournisseur';

    -- ---- Formules ----
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_enregistrer(e, NULL, 'poste_mobile', 'Caisse standard', true, s)) = 'type', 'type de formule';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_enregistrer(e, NULL, 'poste_caisse', 'C', true, s)) = 'libelle', 'libellé';
    SELECT statut, formule INTO st, m1 FROM cloud_ecran_materiel_formule_enregistrer(e, NULL, 'poste_caisse', 'Caisse standard', true, s);
    ASSERT st = 'ok', 'formule créée';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_enregistrer(e, NULL, 'serveur', 'caisse STANDARD', true, s)) = 'existe', 'libellé déjà pris';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_ligne(e, m1, a1, 21, s)) = 'quantite', 'quantité hors bornes';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_ligne(e, 999999, a1, 1, s)) = 'inconnu', 'formule inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_ligne(e, m1, 999999, 1, s)) = 'article', 'article inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_ligne(e, m1, a2, 1, s)) = 'article', 'article retiré du catalogue : pas d''ajout';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_ligne(e, m1, a1, 0, s)) = 'absent', 'retrait d''une ligne absente';
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_ligne(e, m1, a1, 2, s)) = 'ok', 'ligne ajoutée';
    SELECT * INTO x FROM cloud_ecran_materiel_formules(e, 'poste_caisse', 1, 20);
    ASSERT x.nb_articles = 2 AND x.prix_achat_total = 60000 AND x.prix_vente_total = 66000.00, 'totaux de la formule';
    SELECT * INTO x FROM cloud_ecran_materiel_formule_lignes(e, m1);
    ASSERT x.quantite = 2 AND x.prix_vente = 33000.00 AND x.prix_vente_ligne = 66000.00 AND x.article_actif, 'ligne de la formule';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_ligne(e, m1, a1, 1, s)) = 'ok', 'quantité remplacée';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_ligne(e, m1, a1, 0, s)) = 'ok', 'ligne retirée';
    ASSERT (SELECT nb_articles = 0 AND prix_vente_total = 0 FROM cloud_ecran_materiel_formules(e, NULL, 1, 20)), 'formule vide';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_formule_enregistrer(e, m1, 'poste_gestion', 'Gestion standard', false, s)) = 'ok', 'formule modifiée';
    ASSERT (SELECT type_formule = 'poste_gestion' AND NOT active FROM cloud_ecran_materiel_formules(e, NULL, 1, 20)), 'formule : type et état';

    -- ---- Journaux : décisions et refus notés ; jamais le contact ni un prix ----
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'materiel_fournisseur' AND resultat = 'ok' AND objet = 'cree:' || f1), 'journal des accès : création';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'materiel_fournisseur' AND resultat = 'refus' AND objet = 'enregistrer:existe'), 'journal des accès : refus';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'materiel_formule' AND objet = 'ligne-retiree:' || m1 || '.' || a1), 'journal des accès : ligne retirée';
    SELECT count(*) INTO n FROM journal_securite WHERE evenement LIKE 'materiel\_%';
    ASSERT n >= 8, 'journal de sécurité : créations et modifications';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE evenement LIKE 'materiel\_%'
                       AND (detail ILIKE '%karim%' OR detail LIKE '%0550%' OR detail ILIKE '%exemple.invalid%' OR detail LIKE '%30000%' OR detail LIKE '%8200%')), 'journal de sécurité sans contact ni prix';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'materiel_article_modifie' AND detail LIKE '%prix d''achat ou marge modifié%'), 'changement de prix signalé sans sa valeur';
END $$;

-- ---- Retour arrière du 102 puis aller de nouveau ----
-- Les scripts 108 (demandes des postes), 104 (référentiel des marques et modèles) et 103 (commandes) s'appuient sur le catalogue : leurs retours passent d'abord,
-- dans l'ordre inverse (sans effet s'ils ne sont pas encore passés)
\ir ../retour/108_materiel_demandes_poste_retour.sql
\ir ../retour/107_materiel_droit_prix_achat_retour.sql
\ir ../retour/106_materiel_interventions_retour.sql
\ir ../retour/105_materiel_parc_garanties_retour.sql
\ir ../retour/104_materiel_marques_modeles_retour.sql
\ir ../retour/103_materiel_commandes_retour.sql
\ir ../retour/102_materiel_fournisseurs_catalogue_retour.sql
\ir ../retour/102_materiel_fournisseurs_catalogue_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.materiel_fournisseur') IS NULL AND to_regclass('public.materiel_article') IS NULL AND to_regclass('public.materiel_formule_ligne') IS NULL, 'retour : tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND (p.proname LIKE 'cloud\_ecran\_materiel\_%' OR p.proname LIKE 'cloud\_materiel\_%')), 'retour : fonctions retirées';
    ASSERT to_regprocedure('public.cloud_ecran_wilayas(text)') IS NOT NULL AND to_regclass('public.ref_wilaya') IS NOT NULL, 'retour : le reste est gardé';
END $$;
\ir ../102_materiel_fournisseurs_catalogue.sql
\ir ../102_materiel_fournisseurs_catalogue.sql
DO $$ BEGIN
    ASSERT to_regclass('public.materiel_fournisseur') IS NOT NULL AND (SELECT count(*) FROM materiel_fournisseur) = 0, 'aller de nouveau : tables vides';
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_materiel\_%'
            AND has_function_privilege('pharma_cloud_ecrans', p.oid, 'EXECUTE')) = 13, 'aller de nouveau : fonctions et droits';
    ASSERT (SELECT count(*) FROM pg_trigger WHERE tgname = 'tg_materiel_fournisseur_note_ajout_seul') = 1, 'aller de nouveau : garde des notes';
END $$;

\echo 'Tests 102 : tous réussis (transaction annulée)'
ROLLBACK;
