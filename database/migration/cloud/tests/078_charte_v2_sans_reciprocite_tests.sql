-- =====================================================================
-- Tests du script 078 (charte des réseaux, version 2 sans l'engagement de réciprocité), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/078_charte_v2_sans_reciprocite_tests.sql
-- Texte de la version 2 (engagement 7 retiré, articles 5 et 9 corrigés, le reste inchangé) ; signature de la version 1 toujours valable (entraide, adhésion,
-- écrans du titulaire, lecture sans enregistrement, poste) ; nouveaux signataires sur la version 2 ; une version future qui ajoute une
-- obligation exige une nouvelle signature ; relecture des signatures antérieures ; droits ; rejeu du 078, du 056 et du 057.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

\ir ../078_charte_v2_sans_reciprocite.sql
\ir ../078_charte_v2_sans_reciprocite.sql

-- ---- Droits ----
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_charte_valable(text)', 'EXECUTE'), 'poste : accordée à l''API des postes';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_reseau_charte_valable(text)', 'EXECUTE'), 'poste : pas pour les écrans';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_reseau_charte_valable(text)', 'EXECUTE'), 'poste : fermée à PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_charte_version_exigee(integer)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_charte_version_exigee(integer)', 'EXECUTE'), 'version exigée : interne';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_charte_signature_affichee(uuid)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_charte_signature_affichee(uuid)', 'EXECUTE'), 'signature montrée : interne';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_charte(text, uuid)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_titulaire_charte(text, uuid)', 'EXECUTE'), 'charte : écrans seulement (recréée)';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_reseaux_resume(text)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_ecran_titulaire_reseaux_resume(text)', 'EXECUTE'), 'résumé : écrans seulement (recréé)';
    ASSERT (SELECT bool_and(p.prosecdef AND p.proconfig::text LIKE '%search_path=public, pg_temp%') FROM pg_proc p
            WHERE p.proname IN ('cloud_charte_version_exigee', 'cloud_charte_signature_conforme', 'cloud_charte_signature_affichee',
                                'cloud_poste_reseau_charte_valable', 'cloud_ecran_titulaire_charte', 'cloud_ecran_titulaire_reseaux_resume')), 'SECURITY DEFINER, search_path fixé';
END $$;

-- ---- Texte de la version 2 ----
DO $$
DECLARE v1 text := (SELECT texte FROM reseau_charte WHERE version = 1); v2 text := (SELECT texte FROM reseau_charte WHERE version = 2);
BEGIN
    ASSERT (SELECT max(version) FROM reseau_charte) = 2, 'version courante : 2';
    ASSERT (SELECT signatures_anterieures_valables FROM reseau_charte WHERE version = 2), 'version 2 : signatures antérieures valables';
    ASSERT NOT (SELECT signatures_anterieures_valables FROM reseau_charte WHERE version = 1), 'version 1 : signature exigée';
    -- Fins de ligne de la version 1 gardées telles quelles (Windows ou Unix, selon le fichier 047 qui l'a insérée)
    -- Articles 5 et 9 corrigés (script 079, « ok recommandations charte » du 2026-11-30 ; le 078 écrit directement ce texte)
    ASSERT v2 = replace(replace(replace(replace(replace(v1, E'\r\n7) Respecter la réciprocité : celui qui consulte accepte d''être consultable.', ''),
                                E'\n7) Respecter la réciprocité : celui qui consulte accepte d''être consultable.', ''),
                        'officines — version 1', 'officines — version 2'),
                        ', consultation sans réciprocité. Ces signalements', '. Ces signalements'),
                        'Une nouvelle version est proposée à tous ; tant qu''elle n''est pas signée, aucune nouvelle recherche ni adhésion.',
                        'Une nouvelle version est proposée à tous ; si elle ajoute une obligation, aucune nouvelle recherche ni adhésion tant qu''elle '
                        'n''est pas signée ; si elle ne fait qu''en retirer, aucune nouvelle signature n''est exigée.'),
        'version 2 = version 1 sans l''engagement 7, articles 5 et 9 corrigés, le reste inchangé';
    ASSERT strpos(v2, 'réciprocité') = 0, 'version 2 : plus aucune mention de la réciprocité';
    ASSERT strpos(v2, 'accepte d''être consultable') = 0 AND strpos(v2, 'réciprocité :') = 0 AND strpos(v2, '— version 2') > 0, 'engagement retiré, titre « version 2 »';
    ASSERT replace(v2, E'\r', '') LIKE E'%6) Respecter la réglementation : délivrance, ordonnances, psychotropes, cession entre officines.\n\n3. Usages interdits%',
        'l''engagement 6 précède directement l''article 3';
    ASSERT (SELECT count(*) FROM cloud_charte_parties(v2)) = 10, 'version 2 : toujours 10 parties';
    ASSERT cloud_charte_version_exigee(2) = 1 AND cloud_charte_version_exigee(1) = 1, 'version exigée : 1';
END $$;

-- A : signée en version 1 (lecture vérifiée) ; B : jamais signée ; C : signée en version 1 avant le 057 (sans trace de lecture)
INSERT INTO officine (id, libelle) VALUES ('a0000000-0000-0000-0000-000000000781', 'Essai 078 A'), ('a0000000-0000-0000-0000-000000000782', 'Essai 078 B'),
    ('a0000000-0000-0000-0000-000000000783', 'Essai 078 C');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('c', 63) || '8', 'a0000000-0000-0000-0000-000000000781', 'principal', '7801', now() + interval '1 year'),
       (repeat('c', 63) || '9', 'a0000000-0000-0000-0000-000000000782', 'principal', '7802', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t78', 'Titulaire 078', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't78@exemple.invalid', 'tests 078');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, o.id, 'tests 078', ARRAY['consulter', 'reseaux'] FROM compte_distant c, officine o WHERE c.identifiant = 'titulaire.t78' AND o.libelle LIKE 'Essai 078 %';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('78', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'titulaire.t78';
DO $$ BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000781', true);
    INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, wilaya_code) VALUES ('a0000000-0000-0000-0000-000000000781', 1, 1, 1, 'Pharmacie A', '16');
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000782', true);
    INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, wilaya_code) VALUES ('a0000000-0000-0000-0000-000000000782', 1, 1, 1, 'Pharmacie B', '16');
    PERFORM set_config('app.officine_id', '', true);
END $$;
INSERT INTO reseau_signature (officine_id, version, compte_id, signe_le, lecture_verifiee)
SELECT 'a0000000-0000-0000-0000-000000000781', 1, c.id, now() - interval '1 hour', true FROM compte_distant c WHERE c.identifiant = 'titulaire.t78';
INSERT INTO reseau_signature (officine_id, version, compte_id, signe_le, lecture_verifiee)
SELECT 'a0000000-0000-0000-0000-000000000783', 1, c.id, (SELECT exige_depuis FROM reseau_charte_reglage) - interval '1 day', false
FROM compte_distant c WHERE c.identifiant = 'titulaire.t78';
UPDATE reseau_charte_reglage SET lecture_minimale_secondes = 0, lecture_partie_secondes = 0;

CREATE FUNCTION pg_temp.code_action() RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = repeat('78', 32);
    SELECT repeat('c', 64);
$$;

-- ---- Signature de la version 1 toujours valable ; aucune nouvelle signature exigée ----
DO $$
DECLARE j text := repeat('78', 32); a uuid := 'a0000000-0000-0000-0000-000000000781'; b uuid := 'a0000000-0000-0000-0000-000000000782';
        c uuid := 'a0000000-0000-0000-0000-000000000783'; r record;
BEGIN
    ASSERT cloud_entraide_charte_signee(a) AND cloud_charte_signature_conforme(a, 2) AND cloud_charte_signature_conforme(a, 1), 'A : version 1 valable';
    ASSERT NOT cloud_charte_signature_conforme(a, 3), 'version inexistante : jamais conforme';
    ASSERT NOT cloud_entraide_charte_signee(b), 'B : jamais signée';
    ASSERT cloud_entraide_charte_signee(c), 'C : signature antérieure au 057 gardée';
    -- Écrans du titulaire
    SELECT * INTO r FROM cloud_ecran_titulaire_charte(j, a);
    ASSERT r.version = 2 AND r.signee_le IS NOT NULL AND r.version_signee = 1, 'charte : version 2, signée en version 1';
    SELECT * INTO r FROM cloud_ecran_titulaire_charte(j, b);
    ASSERT r.version = 2 AND r.signee_le IS NULL AND r.version_signee IS NULL, 'charte : B à signer';
    ASSERT (SELECT bool_and(x.charte_signee_le IS NOT NULL AND x.charte_version = 2) FROM cloud_ecran_titulaire_reseaux(j, a) x), 'réseaux : A signée';
    ASSERT (SELECT bool_and(x.charte_signee_le IS NULL) FROM cloud_ecran_titulaire_reseaux(j, b) x), 'réseaux : B à signer';
    SELECT * INTO r FROM cloud_ecran_titulaire_reseaux_resume(j) x WHERE x.id = a;
    ASSERT r.charte_version = 2 AND r.charte_signee_le IS NOT NULL AND r.charte_version_signee = 1, 'résumé : A signée en version 1';
    SELECT * INTO r FROM cloud_ecran_titulaire_reseaux_resume(j) x WHERE x.id = b;
    ASSERT r.charte_signee_le IS NULL AND r.charte_version_signee IS NULL, 'résumé : B à signer';
    -- Relecture de la version 2 par A : sans enregistrement ni attente
    SELECT * INTO r FROM cloud_ecran_titulaire_charte_lire(j, a, 2, 5);
    ASSERT r.partie = 5 AND r.signee_le IS NOT NULL, 'A : lecture libre de la version 2';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_charte_lecture WHERE officine_id = a), 'A : aucune lecture enregistrée';
    -- Adhésion à un réseau par défaut : A sans nouvelle signature ; B refusée
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(j, a, 'national', pg_temp.code_action())) = 'ok', 'A : adhésion sans nouvelle signature';
    ASSERT (SELECT charte_version FROM reseau_defaut_adhesion WHERE officine_id = a AND niveau = 'national') = 2, 'adhésion sous la version 2';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(j, b, 'national', pg_temp.code_action())) = 'charte', 'B : charte d''abord';
    -- Poste
    PERFORM set_config('app.officine_id', a::text, true);
    ASSERT cloud_poste_reseau_charte_valable(repeat('c', 63) || '8'), 'poste A : charte valable';
    ASSERT (SELECT charte_version || '/' || charte_signee_version FROM cloud_poste_reseau_mes_reseaux(repeat('c', 63) || '8') WHERE genre = 'resume') = '2/1',
        '« Mes réseaux » : version courante 2, dernière signée 1 (inchangé)';
    PERFORM set_config('app.officine_id', b::text, true);
    ASSERT NOT cloud_poste_reseau_charte_valable(repeat('c', 63) || '9'), 'poste B : charte à signer';
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- Nouveau signataire : signe la version 2 ----
DO $$
DECLARE j text := repeat('78', 32); b uuid := 'a0000000-0000-0000-0000-000000000782'; n int;
BEGIN
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(j, b, 1, true, repeat('c', 64))) = 'version', 'B : la version 1 ne se signe plus';
    FOR n IN 1..10 LOOP PERFORM cloud_ecran_titulaire_charte_lire(j, b, 2, n); END LOOP;
    ASSERT (SELECT count(*) FROM reseau_charte_lecture WHERE officine_id = b AND version = 2) = 10, 'B : dix parties de la version 2 lues';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_signer_charte(j, b, 2, true, pg_temp.code_action())) = 'ok', 'B : version 2 signée';
    ASSERT cloud_entraide_charte_signee(b) AND (SELECT version_signee FROM cloud_ecran_titulaire_charte(j, b)) = 2, 'B : signée en version 2';
END $$;

-- ---- Relecture des signatures antérieures exigée : C n'est plus signée, A (lecture vérifiée) l'est toujours ----
DO $$
DECLARE j text := repeat('78', 32); a uuid := 'a0000000-0000-0000-0000-000000000781'; c uuid := 'a0000000-0000-0000-0000-000000000783';
BEGIN
    UPDATE reseau_charte_reglage SET relecture_anterieures = true;
    ASSERT NOT cloud_entraide_charte_signee(c) AND (SELECT signee_le FROM cloud_ecran_titulaire_charte(j, c)) IS NULL, 'C : relecture exigée';
    ASSERT cloud_entraide_charte_signee(a), 'A : lecture vérifiée, toujours valable';
    UPDATE reseau_charte_reglage SET relecture_anterieures = false;
END $$;

-- ---- Version future qui ajoute une obligation (par défaut) : nouvelle signature exigée de tous ----
INSERT INTO reseau_charte (version, texte)
SELECT 3, 'Charte de test 078, version 3' || E'\n\n' || 'Préambule' || E'\n' || repeat('Texte du préambule. ', 5) || E'\n\n' || '1. Article' || E'\n' || repeat('Texte de l''article. ', 5);
DO $$
DECLARE j text := repeat('78', 32); a uuid := 'a0000000-0000-0000-0000-000000000781'; b uuid := 'a0000000-0000-0000-0000-000000000782';
BEGIN
    ASSERT cloud_charte_version_exigee(3) = 3, 'version 3 : signature exigée';
    ASSERT NOT cloud_entraide_charte_signee(a) AND NOT cloud_entraide_charte_signee(b), 'version 3 : A et B à signer';
    ASSERT (SELECT signee_le FROM cloud_ecran_titulaire_charte(j, a)) IS NULL, 'écran : A à signer';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(j, b, 'national', pg_temp.code_action())) = 'charte', 'adhésion refusée : version 3 non signée';
    -- Une version 3 qui ne ferait que retirer des obligations garderait les signatures
    UPDATE reseau_charte SET signatures_anterieures_valables = true WHERE version = 3;
    ASSERT cloud_entraide_charte_signee(a) AND cloud_entraide_charte_signee(b), 'version 3 sans nouvelle obligation : A et B toujours signées';
END $$;

-- ---- Rejeu du 056 et du 057 : les définitions du 078 restent ----
SET client_min_messages = warning;
\ir ../056_resume_reseaux_titulaire.sql
\ir ../057_charte_lecture_obligatoire.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND prosrc LIKE '%Script 078%'
            AND proname IN ('cloud_charte_signature_conforme', 'cloud_ecran_titulaire_charte_lire', 'cloud_ecran_titulaire_reseaux_resume',
                            'cloud_ecran_titulaire_charte', 'cloud_ecran_titulaire_reseaux')) = 5, 'rejeu du 056 et du 057 : définitions du 078 gardées';
END $$;

\echo 'Tests 078 : tous réussis (transaction annulée)'
ROLLBACK;
