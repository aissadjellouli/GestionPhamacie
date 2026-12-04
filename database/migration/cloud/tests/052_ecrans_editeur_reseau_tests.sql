-- =====================================================================
-- Tests du script 052 (écrans de l'éditeur : noms refusés, référence des référentiels), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/052_ecrans_editeur_reseau_tests.sql
-- Éditeur seulement (titulaire refusé) ; ajout (forme normalisée, catégorie, doublon, contrôles avant le code), effet sur la création
-- d'un réseau, réseaux concernés comptés sans changement ; retrait ; publication d'une version (source, historique, refus mémorisés
-- tombés) ; aucun droit direct, publication par le propriétaire passée par l'historique.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_nom_refuse', 'SELECT'), 'noms refusés : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'referentiel_version_historique', 'SELECT'), 'historique : aucun droit direct';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_nomrefuse_ajouter(text, text, text, text)', 'EXECUTE'), 'ajout pour les écrans';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_reference_publier(text, text, text)', 'EXECUTE'), 'publication pour les écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_referentiel_nouvelle_version(text, uuid)', 'EXECUTE'), 'fonction interne';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_nomrefuse_ajouter(text, text, text, text)', 'EXECUTE'), 'fermée à PUBLIC';
END $$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e521', 'Éditeur 0521', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e521@exemple.invalid', 'tests 052');
    PERFORM cloud_compte_distant_creer('titulaire.t521', 'Titulaire 0521', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't521@exemple.invalid', 'tests 052');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('5e', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'editeur.e521';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('5f', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.t521';

-- Code de confirmation d'action valable pour la session de l'éditeur
CREATE FUNCTION pg_temp.code_action() RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = repeat('5e', 32);
    SELECT repeat('c', 64);
$$;

-- Un réseau d'entraide existant dont l'intitulé contiendra un nom refusé ajouté ensuite
INSERT INTO officine (id, libelle) VALUES ('11111111-0000-0000-0000-000000000521', 'Essai 0521');
INSERT INTO reseau_entraide (intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT 'Entraide Pharmalab Est', cloud_entraide_cle('Entraide Pharmalab Est'), 'public', '11111111-0000-0000-0000-000000000521', c.id
FROM compte_distant c WHERE c.identifiant = 'titulaire.t521';

DO $$
DECLARE e text := repeat('5e', 32); refuse boolean := false; v1 int; v2 int; r record;
BEGIN
    -- Titulaire refusé
    BEGIN PERFORM cloud_ecran_nomrefuse_liste(repeat('5f', 32), NULL, NULL, 1, 20); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'écran réservé à l''éditeur';
    refuse := false;
    BEGIN PERFORM cloud_ecran_reference_publier(repeat('5f', 32), 'Décret essai 052', pg_temp.code_action()); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'publication réservée à l''éditeur';

    -- Ajout : contrôles avant le code, puis ajout, doublon (forme normalisée)
    ASSERT (SELECT statut FROM cloud_ecran_nomrefuse_ajouter(e, 'x', 'marque', repeat('c', 64))) = 'libelle', 'libellé trop court';
    ASSERT (SELECT statut FROM cloud_ecran_nomrefuse_ajouter(e, 'Pharmalab', 'inconnue', repeat('c', 64))) = 'categorie', 'catégorie de la liste';
    ASSERT (SELECT statut FROM cloud_ecran_nomrefuse_ajouter(e, 'Pharmalab', 'laboratoire', repeat('d', 64))) = 'aucun', 'code exigé';
    ASSERT (SELECT statut FROM cloud_ecran_nomrefuse_ajouter(e, 'Pharmalab', 'laboratoire', pg_temp.code_action())) = 'ok', 'ajouté';
    ASSERT (SELECT statut FROM cloud_ecran_nomrefuse_ajouter(e, 'PHARMA-LAB', 'marque', pg_temp.code_action())) = 'existe', 'même forme normalisée';
    SELECT * INTO r FROM cloud_ecran_nomrefuse_liste(e, 'pharma', NULL, 1, 20);
    ASSERT r.libelle = 'Pharmalab' AND r.categorie = 'laboratoire' AND r.par = 'Éditeur 0521' AND r.reseaux_concernes >= 1,
        'liste : libellé, catégorie, auteur, réseau existant concerné compté';
    ASSERT EXISTS (SELECT 1 FROM reseau_entraide WHERE intitule = 'Entraide Pharmalab Est' AND dissous_le IS NULL), 'aucun changement automatique du réseau existant';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_nomrefuse_liste(e, NULL, 'marque', 1, 20)), 'filtre par catégorie';

    -- Retrait
    ASSERT (SELECT statut FROM cloud_ecran_nomrefuse_retirer(e, 'inexistant', pg_temp.code_action())) = 'inconnu', 'retrait d''un nom absent';
    ASSERT (SELECT statut FROM cloud_ecran_nomrefuse_retirer(e, r.forme, pg_temp.code_action())) = 'ok', 'retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_nom_refuse WHERE nom_cle = r.forme), 'plus dans la liste';

    -- Publication de la référence : source contrôlée avant le code, version + 1, historique, version courante marquée
    SELECT version INTO v1 FROM referentiel_version WHERE id = 1;
    ASSERT (SELECT statut FROM cloud_ecran_reference_publier(e, 'JO', pg_temp.code_action())) = 'source', 'source de 5 caractères au moins';
    SELECT * INTO r FROM cloud_ecran_reference_publier(e, 'Décret exécutif essai 052 (JO n° 99)', pg_temp.code_action());
    ASSERT r.statut = 'ok' AND r.version = v1 + 1, 'nouvelle version';
    ASSERT (SELECT h.source FROM referentiel_version_historique h WHERE h.version = v1 + 1) = 'Décret exécutif essai 052 (JO n° 99)', 'historique';
    ASSERT (SELECT x.version FROM cloud_ecran_reference_versions(e, 1, 20) x WHERE x.courante) = v1 + 1, 'version courante marquée';
    -- Le propriétaire passe par le même chemin (historique compris)
    v2 := cloud_referentiel_publier('Publication par le propriétaire (essai 052)');
    ASSERT v2 = v1 + 2 AND EXISTS (SELECT 1 FROM referentiel_version_historique h WHERE h.version = v2 AND h.compte_id IS NULL), 'publication du propriétaire historisée';
    ASSERT (SELECT count(*) FROM journal_acces_distant j WHERE j.evenement IN ('nom_refuse', 'reference_publiee')) >= 8, 'décisions et refus au journal des accès';
END $$;

\echo 'Tests 052 : tous réussis (transaction annulée)'
ROLLBACK;
