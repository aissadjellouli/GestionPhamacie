-- =====================================================================
-- Tests du script 055 (droit « reseaux » d'un compte distant), en transaction ANNULÉE, depuis database/migration/cloud :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/055_droit_reseaux_tests.sql
-- Contrainte élargie ; droit accordé depuis le poste ; écrans des réseaux ouverts avec « reseaux » seulement ; référentiels toujours
-- avec « ordres » ; transition (compte qui avait « ordres » reçoit « reseaux », journalisé) ; rejeu sans effet.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_compte_officine_droits') LIKE '%''reseaux''%',
        'contrainte des droits élargie à reseaux';
    ASSERT (SELECT prosrc FROM pg_proc WHERE proname = 'cloud_poste_compte_droits') LIKE '%''reseaux''%', 'droit accordé depuis le poste';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace
                       AND (proname LIKE 'cloud\_ecran\_titulaire\_reseau%' OR proname LIKE 'cloud\_ecran\_titulaire\_entraide%'
                            OR proname IN ('cloud_ecran_titulaire_charte', 'cloud_ecran_titulaire_signer_charte', 'cloud_ecran_titulaire_adherer_reseau',
                                           'cloud_ecran_titulaire_quitter_reseau'))
                       AND prosrc ~ 'cloud_ecran_ouvrir_titulaire\([^;]*?''ordres'''), 'aucun écran des réseaux n''ouvre avec « ordres »';
    ASSERT (SELECT bool_and(prosrc ~ 'cloud_ecran_ouvrir_titulaire\([^;]*?''ordres''') FROM pg_proc
            WHERE proname IN ('cloud_ecran_titulaire_referentiels', 'cloud_ecran_titulaire_proposer_referentiel')), 'référentiels : toujours « ordres »';
END $$;

-- Officine A, titulaire T, session ouverte
INSERT INTO officine (id, libelle) VALUES ('11111111-0000-0000-0000-000000000551', 'Essai 0551 A');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t551', 'Titulaire T 0551', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't551@exemple.invalid', 'tests 055');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT id, '11111111-0000-0000-0000-000000000551', 'tests 055', ARRAY['consulter', 'ordres'] FROM compte_distant WHERE identifiant = 'titulaire.t551';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('55', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.t551';

DO $$
DECLARE j text := repeat('55', 32); a uuid := '11111111-0000-0000-0000-000000000551';
BEGIN
    -- « ordres » seul : réseaux fermés, référentiels ouverts
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_reseaux(j, a)), 'réseaux fermés sans « reseaux »';
    ASSERT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_referentiels(j, a)), 'référentiels ouverts avec « ordres »';
    -- « reseaux » seul : réseaux ouverts, référentiels fermés
    UPDATE compte_officine SET droits = ARRAY['consulter', 'reseaux'] WHERE officine_id = a;
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_reseaux(j, a)) = 5, 'réseaux ouverts avec « reseaux »';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_referentiels(j, a)), 'référentiels fermés sans « ordres »';
END $$;

-- Transition : contrainte remise à l'état d'avant 055 (sans contrôle des lignes existantes), compte avec « ordres » seul, puis 055
DO $$ BEGIN
    UPDATE compte_officine SET droits = ARRAY['consulter', 'ordres'] WHERE officine_id = '11111111-0000-0000-0000-000000000551';
    ALTER TABLE compte_officine DROP CONSTRAINT ck_compte_officine_droits;
    ALTER TABLE compte_officine ADD CONSTRAINT ck_compte_officine_droits
        CHECK (cardinality(droits) >= 1 AND droits <@ ARRAY['consulter', 'journal_acces', 'ordres']::text[]) NOT VALID;
END $$;
\ir ../055_droit_reseaux.sql
\ir ../055_droit_reseaux.sql
DO $$ BEGIN
    ASSERT (SELECT droits FROM compte_officine WHERE officine_id = '11111111-0000-0000-0000-000000000551') = ARRAY['consulter', 'ordres', 'reseaux'],
        'transition : « reseaux » ajouté à un compte qui avait « ordres », une seule fois';
    ASSERT (SELECT count(*) FROM journal_securite WHERE officine_id = '11111111-0000-0000-0000-000000000551'
            AND detail LIKE 'script central 055 : droit « reseaux » ajouté%') = 1, 'transition journalisée une fois';
END $$;

\echo 'Tests 055 : tous réussis (transaction annulée)'
ROLLBACK;
