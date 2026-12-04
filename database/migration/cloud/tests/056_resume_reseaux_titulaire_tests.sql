-- =====================================================================
-- Tests du script 056 (résumé des réseaux pour le titulaire), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/056_resume_reseaux_titulaire_tests.sql
-- Une ligne par officine rattachée ; accès = droit « reseaux » seul (« ordres » n'ouvre pas les réseaux) ; sans accès : aucun compte ; comptes justes (charte,
-- réseaux par défaut, réseaux d'entraide, demandes à traiter, votes ouverts, signalements) ; droits.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_reseaux_resume(text)', 'EXECUTE'), 'pour les écrans';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_titulaire_reseaux_resume(text)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_titulaire_reseaux_resume(text)', 'EXECUTE'), 'pas pour l''API des postes';
END $$;

-- A : droit « reseaux » (script 055) ; B : droit « ordres » seul (n'ouvre pas les réseaux) ; C : sans droit ; D et E : autres officines
INSERT INTO officine (id, libelle) VALUES ('11111111-0000-0000-0000-000000000561', 'Essai 0561 A'), ('22222222-0000-0000-0000-000000000561', 'Essai 0561 B'),
    ('33333333-0000-0000-0000-000000000561', 'Essai 0561 C'), ('44444444-0000-0000-0000-000000000561', 'Essai 0561 D'),
    ('55555555-0000-0000-0000-000000000561', 'Essai 0561 E');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t561', 'Titulaire T 0561', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't561@exemple.invalid', 'tests 056');
    PERFORM cloud_compte_distant_creer('titulaire.u561', 'Titulaire U 0561', 'titulaire', '$2a$12$' || repeat('b', 53), NULL, 'u561@exemple.invalid', 'tests 056');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, '11111111-0000-0000-0000-000000000561', 'tests 056', ARRAY['consulter', 'reseaux'] FROM compte_distant c WHERE c.identifiant = 'titulaire.t561';
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, '22222222-0000-0000-0000-000000000561', 'tests 056', ARRAY['consulter', 'ordres'] FROM compte_distant c WHERE c.identifiant = 'titulaire.t561';
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, '33333333-0000-0000-0000-000000000561', 'tests 056', ARRAY['consulter'] FROM compte_distant c WHERE c.identifiant = 'titulaire.t561';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('56', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.t561';

-- A : charte signée, réseau national, membre d'un réseau d'entraide avec D ; demande ouverte de E ; un vote ouvert ; un signalement
DO $$
DECLARE t uuid := (SELECT id FROM compte_distant WHERE identifiant = 'titulaire.t561');
        u uuid := (SELECT id FROM compte_distant WHERE identifiant = 'titulaire.u561');
        a uuid := '11111111-0000-0000-0000-000000000561'; d uuid := '44444444-0000-0000-0000-000000000561';
        e uuid := '55555555-0000-0000-0000-000000000561'; v int := (SELECT max(version) FROM reseau_charte); r uuid;
BEGIN
    INSERT INTO reseau_signature (officine_id, version, compte_id) VALUES (a, v, t);
    INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id) VALUES (a, 'national', 'dz', v, t);
    INSERT INTO reseau_entraide (intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
    VALUES ('Entraide essai 0561', 'entraideessai0561', 'public', a, t) RETURNING id INTO r;
    INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id) VALUES (r, a, t), (r, d, u);
    INSERT INTO reseau_entraide_demande (reseau_id, officine_id, compte_id, origine, expire_le) VALUES (r, e, u, 'liste', now() + interval '7 days');
    INSERT INTO reseau_vote (entraide_id, objet, valeur, origine, demande_officine, demande_compte, echeance)
    VALUES (r, 'intitule', 'Nouvel intitulé 0561', 'membre', d, u, now() + interval '72 hours');
    INSERT INTO reseau_signalement (reseau, officine_id, regle, faits, nombre, jour) VALUES ('defaut:national', a, 'limites', 'limite atteinte', 1, current_date);
END $$;

DO $$
DECLARE j text := repeat('56', 32); r record; n int;
BEGIN
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_reseaux_resume(j);
    ASSERT n = 3, 'une ligne par officine rattachée (A, B, C)';
    SELECT * INTO r FROM cloud_ecran_titulaire_reseaux_resume(j) x WHERE x.id = '11111111-0000-0000-0000-000000000561';
    ASSERT r.acces AND r.charte_signee_le IS NOT NULL AND r.defaut_rejoints = 1 AND r.entraide = 1 AND r.demandes_a_traiter = 1
       AND r.votes_ouverts = 1 AND r.signalements_30j = 1, 'A : comptes justes';
    SELECT * INTO r FROM cloud_ecran_titulaire_reseaux_resume(j) x WHERE x.id = '22222222-0000-0000-0000-000000000561';
    ASSERT NOT r.acces AND r.defaut_rejoints IS NULL AND r.entraide IS NULL, 'B : « ordres » seul, pas d''accès aux réseaux';
    SELECT * INTO r FROM cloud_ecran_titulaire_reseaux_resume(j) x WHERE x.id = '33333333-0000-0000-0000-000000000561';
    ASSERT NOT r.acces AND r.defaut_rejoints IS NULL AND r.votes_ouverts IS NULL, 'C : sans droit, aucun compte';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'reseaux_resume' AND objet = 'officines:3'), 'lecture notée au journal';
END $$;

\echo 'Tests 056 : tous réussis (transaction annulée)'
ROLLBACK;
