-- =====================================================================
-- Tests du script 128 (lot 6 H2-7 : invitation d'une pharmacie hors Tracodex depuis le poste) et de son retour, en transaction ANNULÉE,
-- sur une base où les scripts centraux jusqu'au 128 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/128_invitation_officine_legere_tests.sql
-- Droits (table fermée, poste à l'API, écrans au rôle des écrans) ; invitation (contrôles, une fois par fiche, 10 par jour, journal avec
-- la wilaya seulement) ; liste de l'éditeur (filtre, ordre, nom de l'officine qui invite, invitations du même nom) ; traitement (états,
-- raison, une seule fois, journal des accès) ; retour refusé s'il existe une invitation ; retour, puis aller rejoué deux fois.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

-- Retour et aller rejoués d'abord, sur une table vide
\ir ../retour/128_invitation_officine_legere_retour.sql
\ir ../retour/128_invitation_officine_legere_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.invitation_legere') IS NULL AND to_regprocedure('public.cloud_poste_legere_inviter(text,bigint,text,text,text,text)') IS NULL,
        'retour : tout retiré';
END $$;
\ir ../128_invitation_officine_legere.sql
\ir ../128_invitation_officine_legere.sql

CREATE FUNCTION pg_temp.session(p_identifiant text, p_jeton text) RETURNS void LANGUAGE sql AS $$
    UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant = p_identifiant;
    INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
    SELECT p_jeton, c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = p_identifiant;
$$;
CREATE FUNCTION pg_temp.poste(p_officine uuid) RETURNS void LANGUAGE sql AS $$ SELECT set_config('app.officine_id', p_officine::text, true) $$;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000128', 'Essai 128 A');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 61) || '128', 'aaaaaaaa-0000-0000-0000-000000000128', 'principal', '1281', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000128', 'Pharmacie Équipée 128', '021000128', '16', 'Alger-Centre')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom;
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e128', 'Éditeur 128', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e128@exemple.invalid', 'tests 128');
END $$;
SELECT pg_temp.session('editeur.e128', repeat('e8', 32));

DO $$
DECLARE ee text := repeat('e8', 32); ca text := repeat('a', 61) || '128'; oa uuid := 'aaaaaaaa-0000-0000-0000-000000000128';
        fn text; x record; i1 uuid; n int;
BEGIN
    -- ---- Droits ----
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'invitation_legere', 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', 'invitation_legere', 'SELECT'),
        'table fermée';
    ASSERT (SELECT relrowsecurity FROM pg_class WHERE oid = 'invitation_legere'::regclass), 'RLS';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_legere_inviter(text,bigint,text,text,text,text)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_legere_inviter(text,bigint,text,text,text,text)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_poste_legere_inviter(text,bigint,text,text,text,text)', 'EXECUTE'), 'poste : API seulement';
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_editeur_legere_invitations(text,text,integer,integer)', 'cloud_ecran_editeur_legere_invitation_traiter(text,uuid,text,text)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
           AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;

    -- ---- Invitation ----
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_inviter(ca, 0, 'Pharmacie X', '16', NULL, '021 00 00 00') = 'nom', 'fiche inconnue';
    ASSERT cloud_poste_legere_inviter(ca, 1, ' X ', '16', NULL, '021 00 00 00') = 'nom', 'nom trop court';
    ASSERT cloud_poste_legere_inviter(ca, 1, 'Pharmacie X', '99', NULL, '021 00 00 00') = 'wilaya', 'wilaya inconnue';
    ASSERT cloud_poste_legere_inviter(ca, 1, 'Pharmacie X', '16', repeat('c', 81), '021 00 00 00') = 'commune', 'commune trop longue';
    ASSERT cloud_poste_legere_inviter(ca, 1, 'Pharmacie X', '16', NULL, 'appelez-moi') = 'telephone', 'téléphone illisible';
    ASSERT cloud_poste_legere_inviter(ca, 1, 'Pharmacie X', '16', NULL, '12') = 'telephone', 'téléphone trop court';
    ASSERT cloud_poste_legere_inviter(ca, 1, ' Pharmacie des Essais 128 ', ' 16 ', ' Bab El Oued ', ' 021 00 01 28 ') = 'ok', 'invitée';
    ASSERT cloud_poste_legere_inviter(ca, 1, 'Autre nom', '16', NULL, '0550000000') = 'deja', 'une fois par fiche';
    SELECT * INTO x FROM invitation_legere WHERE officine = oa AND poste_ref = 1;
    ASSERT x.nom = 'Pharmacie des Essais 128' AND x.wilaya_code = '16' AND x.commune = 'Bab El Oued' AND x.telephone = '021 00 01 28' AND x.etat = 'nouvelle',
        'données de l''officine nettoyées';
    i1 := x.id;
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = oa AND j.evenement = 'legere_invitation' AND j.detail LIKE '%wilaya 16%'
                   AND j.detail NOT LIKE '%Essais%' AND j.detail NOT LIKE '%021%'), 'journal : wilaya seulement';
    -- 10 par jour
    FOR n IN 2..10 LOOP
        ASSERT cloud_poste_legere_inviter(ca, n, 'Pharmacie ' || n, '31', NULL, '041000000') = 'ok', 'invitation ' || n;
    END LOOP;
    ASSERT cloud_poste_legere_inviter(ca, 11, 'Pharmacie 11', '31', NULL, '041000000') = 'limite', '11e du jour refusée';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = oa AND j.evenement = 'legere_invitation_refusee'), 'limite journalisée';
    UPDATE invitation_legere SET cree_le = now() - interval '2 days' WHERE officine = oa;
    UPDATE invitation_legere SET cree_le = now() - interval '3 days' WHERE id = i1;
    ASSERT cloud_poste_legere_inviter(ca, 11, 'pharmacie des essais 128', '16', NULL, '021000129') = 'ok', 'le lendemain';
    BEGIN
        INSERT INTO invitation_legere (officine, poste_ref, nom, wilaya_code, telephone, etat) VALUES (oa, 50, 'Pharmacie Z', '16', '021000000', 'traitee');
        RAISE EXCEPTION 'traitée sans date acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;

    -- ---- Liste de l'éditeur ----
    SELECT * INTO x FROM cloud_ecran_editeur_legere_invitations(ee, 'nouvelle', 1, 20) LIMIT 1;
    ASSERT x.total >= 11 AND x.id = i1 AND x.wilaya = (SELECT nom FROM ref_wilaya WHERE code = '16') AND x.invitee_par = 'Pharmacie Équipée 128'
       AND x.invitee_par_wilaya = '16' AND x.invitations_meme_nom = 2, 'plus ancienne d''abord, wilaya et officine qui invite, même nom compté';
    ASSERT (SELECT count(*) FROM cloud_ecran_editeur_legere_invitations(ee, 'nouvelle', 1, 5)) = 5, 'paginée';

    -- ---- Traitement ----
    ASSERT cloud_ecran_editeur_legere_invitation_traiter(ee, gen_random_uuid(), 'traitee', NULL) = 'inconnu', 'inconnue';
    ASSERT cloud_ecran_editeur_legere_invitation_traiter(ee, i1, 'nouvelle', NULL) = 'etat', 'état hors liste';
    ASSERT cloud_ecran_editeur_legere_invitation_traiter(ee, i1, 'ecartee', ' ab ') = 'raison', 'raison trop courte';
    ASSERT cloud_ecran_editeur_legere_invitation_traiter(ee, i1, 'ecartee', ' Pharmacie déjà inscrite ') = 'ok', 'écartée';
    ASSERT cloud_ecran_editeur_legere_invitation_traiter(ee, i1, 'traitee', NULL) = 'deja', 'une seule fois';
    SELECT * INTO x FROM invitation_legere WHERE id = i1;
    ASSERT x.etat = 'ecartee' AND x.raison = 'Pharmacie déjà inscrite' AND x.traitee_le IS NOT NULL
       AND x.traitee_par = (SELECT id FROM compte_distant WHERE identifiant = 'editeur.e128'), 'traitement gardé';
    ASSERT (SELECT count(*) FROM cloud_ecran_editeur_legere_invitations(ee, 'ecartee', 1, 20) y WHERE y.id = i1) = 1, 'filtre écartées';
END $$;

-- Retour refusé : une invitation existe
SAVEPOINT avant_retour;
\set ON_ERROR_STOP 0
\ir ../retour/128_invitation_officine_legere_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour;
DO $$ BEGIN
    ASSERT to_regclass('public.invitation_legere') IS NOT NULL AND (SELECT count(*) FROM invitation_legere WHERE poste_ref = 1) >= 1, 'retour refusé';
END $$;

\echo 'Tests 128 : tous réussis'
ROLLBACK;
