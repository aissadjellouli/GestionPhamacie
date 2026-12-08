-- =====================================================================
-- Tests du script 107 (droit « voit les prix d'achat et marges » par compte éditeur) et de son retour, en transaction ANNULÉE, sur une base où
-- les scripts centraux jusqu'au 107 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/107_materiel_droit_prix_achat_tests.sql
-- Droits (fonctions d'origine à personne, nouvelles fonctions aux écrans seulement), comptes existants avec le droit, masquage des prix d'achat,
-- marges et totaux d'achat (prix de vente gardé), écritures sans le droit (création refusée, modification sans toucher aux prix, marge d'une
-- ligne refusée), réglage du droit (auteur avec le droit, éditeur seulement, jamais le dernier, code), journal, retour puis aller de nouveau.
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
    PERFORM cloud_compte_distant_creer('editeur.a107', 'Éditeur A 107', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'a107@exemple.invalid', 'tests 107');
    PERFORM cloud_compte_distant_creer('editeur.b107', 'Éditeur B 107', 'editeur', '$2a$12$' || repeat('b', 53), NULL, 'b107@exemple.invalid', 'tests 107');
    PERFORM cloud_compte_distant_creer('titulaire.t107', 'Titulaire 107', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't107@exemple.invalid', 'tests 107');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.a107', 'editeur.b107', 'titulaire.t107');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT j, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES (repeat('a7', 32), 'editeur.a107'), (repeat('b7', 32), 'editeur.b107')) v(j, i) JOIN compte_distant c ON c.identifiant = v.i;
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000107', 'Essai 107');
INSERT INTO materiel_fournisseur (raison_sociale, mode_vente, statut) VALUES ('Fournisseur Essai 107', 'revente', 'actif');
INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois, actif)
SELECT 'onduleur', 'Marque107', 'OND-107', f.id, 1000, 'montant', 250, 12, true FROM materiel_fournisseur f WHERE f.raison_sociale = 'Fournisseur Essai 107';
INSERT INTO materiel_formule (type_formule, libelle, active) VALUES ('serveur', 'Formule Essai 107', true);
INSERT INTO materiel_formule_ligne (formule_id, article_id, quantite)
SELECT f.id, a.id, 2 FROM materiel_formule f, materiel_article a WHERE f.libelle = 'Formule Essai 107' AND a.modele = 'OND-107';
INSERT INTO materiel_commande (numero, officine_id, mode_vente, valide_jusqu_au) VALUES ('D-2026-9107', 'aaaaaaaa-0000-0000-0000-000000000107', 'revente', current_date + 30);
INSERT INTO materiel_commande_ligne (commande_id, article_id, fournisseur_id, designation, quantite, prix_achat, marge_type, marge_valeur, garantie_mois)
SELECT c.id, a.id, a.fournisseur_id, 'Marque107 OND-107', 1, 1000, 'montant', 250, 12 FROM materiel_commande c, materiel_article a
WHERE c.numero = 'D-2026-9107' AND a.modele = 'OND-107';

DO $$
DECLARE ea text := repeat('a7', 32); eb text := repeat('b7', 32); s text; x record; art bigint; mod bigint; cmd bigint; ida uuid; idb uuid; idt uuid; fn text;
BEGIN
    SELECT id, modele_id INTO art, mod FROM materiel_article WHERE modele = 'OND-107';
    SELECT id INTO cmd FROM materiel_commande WHERE numero = 'D-2026-9107';
    SELECT id INTO ida FROM compte_distant WHERE identifiant = 'editeur.a107';
    SELECT id INTO idb FROM compte_distant WHERE identifiant = 'editeur.b107';
    SELECT id INTO idt FROM compte_distant WHERE identifiant = 'titulaire.t107';

    -- ---- Droits ----
    FOR fn IN SELECT p.oid::regprocedure::text FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
              AND (p.proname LIKE 'cloud\_materiel\_brut\_%' OR p.proname = 'cloud_materiel_voit_prix') LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'interne : ' || fn;
    END LOOP;
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_materiel\_brut\_%') = 7, 'sept fonctions d''origine';
    FOR fn IN SELECT p.oid::regprocedure::text FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
              AND (p.proname LIKE 'cloud\_ecran\_prixachat\_%' OR p.proname IN ('cloud_ecran_materiel_articles', 'cloud_ecran_materiel_formules',
                   'cloud_ecran_matcommande_liste', 'cloud_ecran_matcommande_fiche', 'cloud_ecran_matcommande_lignes',
                   'cloud_ecran_materiel_article_enregistrer', 'cloud_ecran_matcommande_ligne')) LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('public', fn, 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;

    -- ---- Comptes existants et nouveaux : droit donné par défaut ----
    ASSERT NOT EXISTS (SELECT 1 FROM compte_distant WHERE NOT voit_prix_achat AND identifiant LIKE '%107'), 'droit par défaut';
    ASSERT cloud_ecran_prixachat_voit(ea) AND cloud_ecran_prixachat_voit(eb), 'les deux éditeurs voient';

    -- ---- Réglage : contrôles avant le code ----
    ASSERT (SELECT statut FROM cloud_ecran_prixachat_regler(ea, idt, false, NULL)) = 'role', 'pas un éditeur';
    ASSERT (SELECT statut FROM cloud_ecran_prixachat_regler(ea, gen_random_uuid(), false, NULL)) = 'inconnu', 'compte inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_prixachat_regler(ea, idb, false, NULL)) = 'aucun', 'code exigé';
    s := pg_temp.code_action(ea);
    ASSERT (SELECT statut FROM cloud_ecran_prixachat_regler(ea, idb, false, s)) = 'ok', 'droit retiré à B';
    ASSERT NOT cloud_ecran_prixachat_voit(eb), 'B ne voit plus';
    ASSERT (SELECT voit_prix_achat FROM cloud_ecran_prixachat_lire(ea, idb)) IS FALSE, 'lecture du droit';
    ASSERT (SELECT statut FROM cloud_ecran_prixachat_regler(eb, idb, true, NULL)) = 'droit', 'B ne se redonne pas le droit';

    -- ---- Masquage pour B, rien de masqué pour A ----
    SELECT * INTO x FROM cloud_ecran_materiel_articles(eb, 'OND-107', NULL, NULL, NULL, 1, 20);
    ASSERT x.prix_achat IS NULL AND x.marge_type IS NULL AND x.marge_valeur IS NULL AND x.prix_vente = 1250, 'article : achat masqué, vente gardée';
    SELECT * INTO x FROM cloud_ecran_materiel_articles(ea, 'OND-107', NULL, NULL, NULL, 1, 20);
    ASSERT x.prix_achat = 1000 AND x.marge_valeur = 250, 'article : A voit tout';
    SELECT * INTO x FROM cloud_ecran_materiel_formules(eb, 'serveur', 1, 100) f WHERE f.libelle = 'Formule Essai 107';
    ASSERT x.prix_achat_total IS NULL AND x.prix_vente_total = 2500, 'formule : total d''achat masqué';
    SELECT * INTO x FROM cloud_ecran_matcommande_liste(eb, 'D-2026-9107', NULL, NULL, 1, 20);
    ASSERT x.total_achat IS NULL AND x.total_vente = 1250, 'liste des commandes';
    SELECT * INTO x FROM cloud_ecran_matcommande_fiche(eb, cmd);
    ASSERT x.total_achat IS NULL AND x.total_vente = 1250, 'fiche de la commande';
    SELECT * INTO x FROM cloud_ecran_matcommande_lignes(eb, cmd);
    ASSERT x.prix_achat IS NULL AND x.marge_type IS NULL AND x.marge_valeur IS NULL AND x.prix_vente = 1250, 'lignes de la commande';
    SELECT * INTO x FROM cloud_ecran_matcommande_lignes(ea, cmd);
    ASSERT x.prix_achat = 1000, 'lignes : A voit tout';

    -- ---- Écritures sans le droit ----
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(eb, NULL, 'onduleur', 'Marque107', 'OND-NEUF', NULL, 500, 'montant', 0, 12, NULL, true, NULL))
        = 'prix_droit', 'création refusée sans le droit';
    s := pg_temp.code_action(eb);
    ASSERT (SELECT statut FROM cloud_ecran_materiel_article_enregistrer(eb, art, 'onduleur', 'Marque107', 'OND-107', (SELECT fournisseur_id FROM materiel_article WHERE id = art),
            NULL, NULL, NULL, 24, NULL, true, s)) = 'ok', 'modification sans les prix';
    ASSERT (SELECT (prix_achat, marge_type, marge_valeur, garantie_mois) = (1000::numeric, 'montant'::text, 250::numeric, 24) FROM materiel_article WHERE id = art),
        'prix d''achat et marge gardés, garantie changée';
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(eb, cmd, art, 2, 'montant', 0, NULL)) = 'prix_droit', 'marge de ligne refusée';
    s := pg_temp.code_action(eb);
    ASSERT (SELECT statut FROM cloud_ecran_matcommande_ligne(eb, cmd, art, 2, NULL, NULL, s)) = 'ok', 'quantité sans marge';
    ASSERT (SELECT (quantite, marge_valeur) = (2, 250::numeric) FROM materiel_commande_ligne WHERE commande_id = cmd), 'marge gardée';

    -- ---- Jamais le dernier éditeur actif avec le droit ----
    UPDATE compte_distant SET voit_prix_achat = false WHERE role = 'editeur' AND id <> ida;
    ASSERT (SELECT statut FROM cloud_ecran_prixachat_regler(ea, ida, false, NULL)) = 'dernier', 'dernier éditeur avec le droit';
    s := pg_temp.code_action(ea);
    ASSERT (SELECT statut FROM cloud_ecran_prixachat_regler(ea, idb, true, s)) = 'ok', 'droit redonné à B';
    s := pg_temp.code_action(ea);
    ASSERT (SELECT statut FROM cloud_ecran_prixachat_regler(ea, ida, false, s)) = 'ok', 'A peut le retirer à lui-même s''il reste B';

    -- ---- Journal : jamais un prix ----
    ASSERT (SELECT count(*) FROM journal_acces_distant j WHERE j.compte_id IN (ida, idb) AND j.evenement = 'compte_droit_prix') >= 6, 'réglages journalisés';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant j WHERE j.compte_id = idb AND j.objet = 'article:prix_droit'), 'refus journalisé';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_acces_distant j WHERE j.compte_id IN (ida, idb) AND j.objet ~ '1000|250'), 'aucun prix au journal';
END $$;

-- ---- Retour (deux fois) puis aller (deux fois) ----
\ir ../retour/107_materiel_droit_prix_achat_retour.sql
\ir ../retour/107_materiel_droit_prix_achat_retour.sql
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
                       AND (p.proname LIKE 'cloud\_materiel\_brut\_%' OR p.proname LIKE 'cloud\_ecran\_prixachat\_%' OR p.proname = 'cloud_materiel_voit_prix')),
        'fonctions retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'compte_distant' AND column_name = 'voit_prix_achat'), 'colonne retirée';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_materiel_articles(text, text, text, bigint, text, int, int)', 'EXECUTE'), 'origine rendue aux écrans';
    ASSERT (SELECT prix_achat FROM cloud_ecran_materiel_articles(repeat('b7', 32), 'OND-107', NULL, NULL, NULL, 1, 20)) = 1000, 'prix revus par tous';
END $$;
\ir ../107_materiel_droit_prix_achat.sql
\ir ../107_materiel_droit_prix_achat.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_materiel\_brut\_%') = 7, 'aller rejoué';
    ASSERT NOT EXISTS (SELECT 1 FROM compte_distant WHERE NOT voit_prix_achat), 'droit redonné à tous par défaut';
END $$;
\echo 'Tests 107 : tous réussis (transaction annulée)'
ROLLBACK;
