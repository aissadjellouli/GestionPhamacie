-- =====================================================================
-- Tests du script 090 (référentiel des wilayas pour les écrans du central) et de son retour, en transaction ANNULÉE, sur une base
-- où les scripts centraux jusqu'au 090 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/090_ecrans_wilayas_nom_tests.sql
-- Lecture (tout le référentiel, code et nom), session ouverte exigée (inconnue et incomplète refusées), titulaire admis,
-- droits (écrans seulement, jamais PUBLIC), retour puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e901', 'Éditeur Wilayas', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e901@exemple.invalid', 'tests 090');
    PERFORM cloud_compte_distant_creer('titulaire.t901', 'Titulaire Wilayas', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't901@exemple.invalid', 'tests 090');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.e901', 'titulaire.t901');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('90', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'editeur.e901';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('91', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'titulaire.t901';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('92', 32), c.id, 'code', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'titulaire.t901';

DO $$ BEGIN
    -- Tout le référentiel, code et nom, triés par code
    ASSERT (SELECT count(*) FROM cloud_ecran_wilayas(repeat('90', 32))) = (SELECT count(*) FROM ref_wilaya), 'éditeur : tout le référentiel';
    ASSERT (SELECT wilaya_nom FROM cloud_ecran_wilayas(repeat('90', 32)) WHERE wilaya_code = '16') = (SELECT nom FROM ref_wilaya WHERE code = '16'), 'nom de la wilaya 16';
    ASSERT (SELECT count(*) FROM cloud_ecran_wilayas(repeat('91', 32))) = (SELECT count(*) FROM ref_wilaya), 'titulaire admis';
    ASSERT (SELECT wilaya_code FROM cloud_ecran_wilayas(repeat('90', 32)) LIMIT 1) = (SELECT min(code) FROM ref_wilaya), 'trié par code';
    -- Droits : écrans seulement, jamais PUBLIC
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p, aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
                       WHERE p.proname = 'cloud_ecran_wilayas' AND a.grantee = 0), 'rien pour PUBLIC';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_wilayas(text)', 'EXECUTE'), 'écrans autorisés';
    -- Session inconnue ou incomplète (étape « code ») : refus
    BEGIN
        PERFORM cloud_ecran_wilayas(repeat('00', 32));
        RAISE EXCEPTION 'session inconnue acceptée';
    EXCEPTION WHEN OTHERS THEN
        IF SQLERRM = 'session inconnue acceptée' THEN RAISE; END IF;
    END;
    BEGIN
        PERFORM cloud_ecran_wilayas(repeat('92', 32));
        RAISE EXCEPTION 'session incomplète acceptée';
    EXCEPTION WHEN OTHERS THEN
        IF SQLERRM = 'session incomplète acceptée' THEN RAISE; END IF;
    END;
END $$;

-- Retour puis aller de nouveau (rejouables)
\ir ../retour/090_ecrans_wilayas_nom_retour.sql
\ir ../retour/090_ecrans_wilayas_nom_retour.sql
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc WHERE proname = 'cloud_ecran_wilayas'), 'retour : fonction retirée';
END $$;
\ir ../090_ecrans_wilayas_nom.sql
\ir ../090_ecrans_wilayas_nom.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM cloud_ecran_wilayas(repeat('90', 32))) = (SELECT count(*) FROM ref_wilaya), 'aller de nouveau';
END $$;

\echo 'Tests 090 : tous réussis (transaction annulée)'
ROLLBACK;
