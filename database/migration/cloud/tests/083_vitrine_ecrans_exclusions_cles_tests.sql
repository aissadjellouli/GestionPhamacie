-- =====================================================================
-- Tests du script 083 (Tracodex Qarib, lot C3 : liste des exclusions et clés publiques pour les écrans de l'éditeur) et de son retour,
-- en transaction ANNULÉE, sur une base où les scripts centraux jusqu'au 083 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/083_vitrine_ecrans_exclusions_cles_tests.sql
-- Éditeur seulement (titulaire et jeton inconnu refusés) ; droits (rôle des écrans, ni PUBLIC ni API) ; filtre actives / levées / toutes ;
-- pagination bornée ; motif rendu ; clés publiques en lecture ; retour arrière puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e831', 'Éditeur 0831', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e831@exemple.invalid', 'tests 083');
    PERFORM cloud_compte_distant_creer('titulaire.t831', 'Titulaire 0831', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't831@exemple.invalid', 'tests 083');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT x.jeton, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES ('editeur.e831', repeat('3e', 32)), ('titulaire.t831', repeat('3b', 32))) x(identifiant, jeton) JOIN compte_distant c ON c.identifiant = x.identifiant;
INSERT INTO officine (id, libelle) VALUES ('00000001-0000-0000-0000-000000000831', 'Essai 0831 A'), ('00000002-0000-0000-0000-000000000831', 'Essai 0831 B');
INSERT INTO vitrine_exclusion (officine_id, motif, exclue_par, exclue_le) SELECT '00000001-0000-0000-0000-000000000831', 'Informations fausses', c.id, now() - interval '2 days'
    FROM compte_distant c WHERE c.identifiant = 'editeur.e831';
INSERT INTO vitrine_exclusion (officine_id, motif, exclue_par, exclue_le, levee_le, levee_par) SELECT '00000002-0000-0000-0000-000000000831', 'Fiche trompeuse', c.id,
    now() - interval '5 days', now() - interval '1 day', c.id FROM compte_distant c WHERE c.identifiant = 'editeur.e831';
INSERT INTO vitrine_cle_publique (cle_id, cle_publique, role) VALUES
    ('d1707077f8c245a7', 'MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEjHNSRMr1QLHDOGZMY3EWcCgEkyghMP1YiaLdgCK5OVgZLnCo0CGBdHBU7MTd20DcGRHGc4lx78kkuYB4qPjNxQ==', 'principale');

DO $$
DECLARE e text := repeat('3e', 32); t text := repeat('3b', 32); refuse boolean := false;
BEGIN
    -- Éditeur seulement
    BEGIN PERFORM cloud_ecran_vitrine_exclusions(t, NULL, 1, 20); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'exclusions : le titulaire est refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_cles(t); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'clés : le titulaire est refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_exclusions(repeat('0', 64), NULL, 1, 20); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'exclusions : jeton inconnu refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_cles(repeat('0', 64)); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'clés : jeton inconnu refusé';

    -- Droits : rôle des écrans seulement
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_exclusions(text, text, int, int)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_cles(text)', 'EXECUTE'), 'rôle des écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_vitrine_exclusions(text, text, int, int)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_vitrine_cles(text)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_ecran_vitrine_exclusions(text, text, int, int)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_ecran_vitrine_cles(text)', 'EXECUTE'), 'ni l''API ni PUBLIC';

    -- Liste et filtre
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_exclusions(e, NULL, 1, 20)) = 2, 'toutes les exclusions';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_exclusions(e, 'active', 1, 20)) = 1
           AND (SELECT motif FROM cloud_ecran_vitrine_exclusions(e, 'active', 1, 20)) = 'Informations fausses', 'actives : le motif est rendu';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_exclusions(e, 'levee', 1, 20)) = 1
           AND (SELECT levee_par FROM cloud_ecran_vitrine_exclusions(e, 'levee', 1, 20)) = 'Éditeur 0831', 'levées : qui a levé';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_exclusions(e, 'autre', 1, 20)) = 0, 'état inconnu : rien';
    ASSERT (SELECT motif FROM cloud_ecran_vitrine_exclusions(e, NULL, 1, 20) LIMIT 1) = 'Informations fausses', 'la plus récente d''abord';
    -- Pagination : taille bornée à 10 au moins, total sur chaque ligne, page hors limite vide
    ASSERT (SELECT max(total) FROM cloud_ecran_vitrine_exclusions(e, NULL, 1, 1)) = 2, 'total indépendant de la page';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_exclusions(e, NULL, 2, 10)) = 0, 'page 2 vide';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_exclusions(e, NULL, -5, 1000)) = 2, 'page et taille bornées';

    -- Clés publiques
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_cles(e)) = 1 AND (SELECT cle_id FROM cloud_ecran_vitrine_cles(e)) = 'd1707077f8c245a7'
           AND (SELECT role FROM cloud_ecran_vitrine_cles(e)) = 'principale', 'clé publique en lecture';
END $$;

-- Rejeu et retour arrière
\ir ../083_vitrine_ecrans_exclusions_cles.sql
\ir ../retour/083_vitrine_ecrans_exclusions_cles_retour.sql
\ir ../retour/083_vitrine_ecrans_exclusions_cles_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_ecran_vitrine_exclusions(text,text,integer,integer)') IS NULL AND to_regprocedure('public.cloud_ecran_vitrine_cles(text)') IS NULL, 'retour : fonctions retirées';
    ASSERT to_regprocedure('public.cloud_ecran_vitrine_officines(text,text,integer,text,text,integer,integer)') IS NOT NULL, 'retour : fonctions du 080 intactes';
END $$;
\ir ../083_vitrine_ecrans_exclusions_cles.sql
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_cles(text)', 'EXECUTE'), 'aller après retour : droits rendus';
END $$;

\echo 'Tests 083 : tous réussis (transaction annulée)'
ROLLBACK;
