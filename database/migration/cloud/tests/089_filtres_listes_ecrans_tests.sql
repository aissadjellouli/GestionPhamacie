-- =====================================================================
-- Tests du script 089 (filtres des listes des écrans du central) et de son retour, en transaction ANNULÉE, sur une base où les
-- scripts centraux jusqu'au 089 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/089_filtres_listes_ecrans_tests.sql
-- Comptes : texte (identifiant ou nom, % et _ pris tels quels), rôle, état, valeurs hors liste ignorées, ancienne signature = sans filtre ;
-- mon journal : période et résultat ; envois Qarib : résultat et période ; journal d'une officine : signature et droits ; droits (écrans
-- seulement, jamais PUBLIC, motif interne jamais accordé) ; retour puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e891', 'Éditeur Filtre', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e891@exemple.invalid', 'tests 089');
    PERFORM cloud_compte_distant_creer('titulaire.t891', 'Titulaire Oliviers', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't891@exemple.invalid', 'tests 089');
    PERFORM cloud_compte_distant_creer('titulaire.t892', 'Titulaire 100% sûr', 'titulaire', '$2a$12$' || repeat('u', 53), NULL, 't892@exemple.invalid', 'tests 089');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.e891', 'titulaire.t891');
UPDATE compte_distant SET actif = false WHERE identifiant = 'titulaire.t891';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('89', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'editeur.e891';

DO $$
DECLARE j text := repeat('89', 32); n bigint; tous bigint; hier date := (now() AT TIME ZONE 'Africa/Algiers')::date - 1;
BEGIN
    -- Comptes : texte sur l'identifiant et sur le nom, sans casse
    ASSERT (SELECT count(*) FROM cloud_ecran_comptes_liste_filtre(j, 'E891', NULL, NULL, 1, 100)) = 1, 'texte sur l''identifiant';
    ASSERT (SELECT count(*) FROM cloud_ecran_comptes_liste_filtre(j, 'oliviers', NULL, NULL, 1, 100)) = 1, 'texte sur le nom';
    -- % et _ pris tels quels (jamais des jokers)
    ASSERT (SELECT count(*) FROM cloud_ecran_comptes_liste_filtre(j, '100%', NULL, NULL, 1, 100)) = 1, '% littéral';
    ASSERT (SELECT count(*) FROM cloud_ecran_comptes_liste_filtre(j, '%', NULL, NULL, 1, 100)) = 1, '% seul : seulement le nom qui le contient';
    ASSERT (SELECT count(*) FROM cloud_ecran_comptes_liste_filtre(j, 'e_891', NULL, NULL, 1, 100)) = 0, '_ littéral';
    -- Rôle, état
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_comptes_liste_filtre(j, NULL, 'editeur', NULL, 1, 100) WHERE role <> 'editeur'), 'rôle éditeur';
    ASSERT (SELECT count(*) FROM cloud_ecran_comptes_liste_filtre(j, 't89', 'titulaire', NULL, 1, 100)) = 2, 'rôle titulaire';
    ASSERT (SELECT array_agg(identifiant) FROM cloud_ecran_comptes_liste_filtre(j, 't89', NULL, 'inactif', 1, 100)) = ARRAY['titulaire.t891'], 'état inactif';
    ASSERT (SELECT array_agg(identifiant) FROM cloud_ecran_comptes_liste_filtre(j, 't89', NULL, 'provisoire', 1, 100)) = ARRAY['titulaire.t892'], 'état provisoire';
    ASSERT (SELECT array_agg(identifiant) FROM cloud_ecran_comptes_liste_filtre(j, '891', NULL, 'actif', 1, 100)) = ARRAY['editeur.e891'], 'état actif (sans provisoire)';
    -- Valeurs hors liste ignorées ; ancienne signature = sans filtre
    SELECT count(*) INTO tous FROM cloud_ecran_comptes_liste_filtre(j, NULL, NULL, NULL, 1, 100);
    ASSERT (SELECT count(*) FROM cloud_ecran_comptes_liste_filtre(j, '', 'administrateur', 'inconnu', 1, 100)) = tous, 'valeurs hors liste ignorées';
    ASSERT (SELECT count(*) FROM cloud_ecran_comptes_liste(j, 1, 100)) = tous, 'ancienne signature';
    ASSERT (SELECT max(total) FROM cloud_ecran_comptes_liste_filtre(j, 't89', NULL, NULL, 1, 10)) = 2, 'total du filtre';

    -- Mon journal : les listes ci-dessus sont notées (« liste_comptes », ok) ; période et résultat
    SELECT count(*) INTO n FROM cloud_ecran_mon_journal_filtre(j, NULL, NULL, NULL, 1, 100);
    ASSERT n >= 1, 'journal du compte';
    ASSERT (SELECT count(*) FROM cloud_ecran_mon_journal_filtre(j, NULL, NULL, 'ok', 1, 100)) = n, 'résultat ok';
    ASSERT (SELECT count(*) FROM cloud_ecran_mon_journal_filtre(j, NULL, NULL, 'refus', 1, 100)) = 0, 'résultat refus';
    ASSERT (SELECT count(*) FROM cloud_ecran_mon_journal_filtre(j, NULL, hier, NULL, 1, 100)) = 0, 'jusqu''à hier';
    ASSERT (SELECT count(*) FROM cloud_ecran_mon_journal_filtre(j, hier, NULL, NULL, 1, 100)) = n, 'depuis hier';
    ASSERT (SELECT count(*) FROM cloud_ecran_mon_journal_filtre(j, NULL, NULL, 'autre', 1, 100)) = n, 'résultat hors liste ignoré';
    ASSERT (SELECT count(*) FROM cloud_ecran_mon_journal(j, 1, 100)) = n, 'ancienne signature du journal';

    -- Envois de Tracodex Qarib : le filtre ne rend jamais plus que la liste entière, valeur hors liste ignorée
    SELECT count(*) INTO tous FROM cloud_ecran_vitrine_envois_filtre(j, NULL, NULL, NULL, 1, 100);
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_envois_filtre(j, 'applique', NULL, NULL, 1, 100)) <= tous, 'résultat appliqué';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_vitrine_envois_filtre(j, 'echec', NULL, NULL, 1, 100) WHERE resultat IS DISTINCT FROM 'echec'), 'résultat échec';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_envois_filtre(j, 'inconnu', NULL, NULL, 1, 100)) = tous, 'résultat hors liste ignoré';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_envois_filtre(j, NULL, NULL, date '2000-01-01', 1, 100)) = 0, 'période passée';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_envois(j, 1, 100)) = tous, 'ancienne signature des envois';

    -- Droits : les écrans seulement, jamais PUBLIC ; le motif interne n'est accordé à personne
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_comptes_liste_filtre(text, text, text, text, int, int)', 'EXECUTE'), 'droit comptes';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_mon_journal_filtre(text, date, date, text, int, int)', 'EXECUTE'), 'droit journal';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_journal_filtre(text, uuid, date, date, int, int)', 'EXECUTE'), 'droit journal officine';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_envois_filtre(text, text, date, date, int, int)', 'EXECUTE'), 'droit envois';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_mon_journal(text, int, int)', 'EXECUTE'), 'ancienne signature gardée';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_motif_contient(text)', 'EXECUTE'), 'motif interne';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p, aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
                       WHERE p.proname IN ('cloud_ecran_comptes_liste_filtre', 'cloud_ecran_mon_journal_filtre', 'cloud_ecran_titulaire_journal_filtre',
                                           'cloud_ecran_vitrine_envois_filtre', 'cloud_ecran_motif_contient') AND a.grantee = 0), 'rien pour PUBLIC';
    -- Le titulaire n'ouvre pas les comptes de l'éditeur
    BEGIN
        PERFORM cloud_ecran_comptes_liste_filtre(repeat('00', 32), NULL, NULL, NULL, 1, 10);
        RAISE EXCEPTION 'session inconnue acceptée';
    EXCEPTION WHEN OTHERS THEN
        IF SQLERRM = 'session inconnue acceptée' THEN RAISE; END IF;
    END;
END $$;

-- Retour puis aller de nouveau (rejouables)
\ir ../retour/089_filtres_listes_ecrans_retour.sql
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc WHERE proname LIKE 'cloud\_ecran\_%\_filtre'), 'retour : fonctions filtrées retirées';
    ASSERT (SELECT count(*) FROM cloud_ecran_comptes_liste(repeat('89', 32), 1, 100)) >= 3, 'retour : ancienne fonction rétablie';
END $$;
\ir ../retour/089_filtres_listes_ecrans_retour.sql
\ir ../089_filtres_listes_ecrans.sql
\ir ../089_filtres_listes_ecrans.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM cloud_ecran_comptes_liste_filtre(repeat('89', 32), 'e891', NULL, NULL, 1, 100)) = 1, 'aller de nouveau';
END $$;

\echo 'Tests 089 : tous réussis (transaction annulée)'
ROLLBACK;
