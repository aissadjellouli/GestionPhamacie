-- =====================================================================
-- Tests du script 109 (demandes entre officines par le central, lot 2c) et de son retour, en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/109_demandes_entre_officines_tests.sql
-- Aucun droit direct ; certificat exigé ; groupe seulement (hors groupe : indisponible_rs4 tant que l'interrupteur est coupé) ;
-- contrôles de forme ; idempotence par n° ; file des deux côtés ; acceptation, refus, remise, clôture, annulation, échéance ;
-- journal sans nom de produit ni d'employé ; retour puis aller de nouveau.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000109', 'Essai 109 A'), ('bbbbbbbb-0000-0000-0000-000000000109', 'Essai 109 B'),
                                          ('cccccccc-0000-0000-0000-000000000109', 'Essai 109 C');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 62) || '09', 'aaaaaaaa-0000-0000-0000-000000000109', 'principal', '1091', now() + interval '1 year'),
       (repeat('b', 62) || '09', 'bbbbbbbb-0000-0000-0000-000000000109', 'principal', '1092', now() + interval '1 year'),
       (repeat('c', 62) || '09', 'cccccccc-0000-0000-0000-000000000109', 'principal', '1093', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t109', 'Titulaire 109', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't109@exemple.invalid', 'tests 109');
END $$;
-- A et B : même titulaire, groupe confirmé par les deux ; C : autre officine
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, o.id, 'tests 109', ARRAY['consulter'] FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t109' AND o.id IN ('aaaaaaaa-0000-0000-0000-000000000109', 'bbbbbbbb-0000-0000-0000-000000000109');
INSERT INTO reseau_groupe_confirmation (officine_id) VALUES ('aaaaaaaa-0000-0000-0000-000000000109'), ('bbbbbbbb-0000-0000-0000-000000000109');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('bbbbbbbb-0000-0000-0000-000000000109', 'Pharmacie Essai B', '021000109', '16', 'Alger-Centre')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone;
UPDATE reseau_rs4_reglage SET active = false WHERE id = 1;

DO $$
DECLARE ca text := repeat('a', 62) || '09'; cb text := repeat('b', 62) || '09'; cc text := repeat('c', 62) || '09';
        oa uuid := 'aaaaaaaa-0000-0000-0000-000000000109'; ob uuid := 'bbbbbbbb-0000-0000-0000-000000000109'; oc uuid := 'cccccccc-0000-0000-0000-000000000109';
        l jsonb := '[{"produit": "DOLIPRANE 1000 MG CPR B/8", "num_enregistrement": "N01/23/456", "code_barre": "6130000000109", "quantite": 2},
                     {"produit": "AUGMENTIN 1 G", "quantite": 1}]';
        x record; d1 uuid; d2 uuid; d3 uuid; n int;
BEGIN
    -- ---- Droits ----
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'demande_officine', 'SELECT') AND NOT has_table_privilege('pharma_cloud_api', 'demande_officine', 'INSERT')
       AND NOT has_table_privilege('pharma_cloud_ecrans', 'demande_officine', 'SELECT'), 'aucun droit direct sur la table';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_confrere_demander(text, uuid, text, text, boolean, jsonb)', 'EXECUTE'), 'API des postes : demander';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_confrere_file(text, timestamptz)', 'EXECUTE'), 'écrans : rien';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_confrere_expirer()', 'EXECUTE'), 'fonctions internes : à personne';

    -- ---- Certificat exigé ----
    PERFORM set_config('app.officine_id', oa::text, true);
    BEGIN PERFORM * FROM cloud_poste_confrere_officines(cb); ASSERT false, 'certificat d''une autre officine refusé'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN PERFORM * FROM cloud_poste_confrere_file(NULL); ASSERT false, 'certificat absent refusé'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;

    -- ---- Officines à qui demander : le groupe ----
    ASSERT (SELECT array_agg(officine_id) FROM cloud_poste_confrere_officines(ca)) = ARRAY[ob], 'groupe de A : B seulement';
    ASSERT (SELECT nom || '|' || telephone FROM cloud_poste_confrere_officines(ca)) = 'Pharmacie Essai B|021000109', 'nom et téléphone de B';

    -- ---- Demander : contrôles ----
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, oc, 'DEM-2026-00001', 'Amina H.', true, l)) = 'indisponible_rs4', 'hors groupe, interrupteur coupé';
    UPDATE reseau_rs4_reglage SET active = true WHERE id = 1;
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, oc, 'DEM-2026-00001', 'Amina H.', true, l)) = 'hors_groupe', 'hors groupe, interrupteur ouvert';
    UPDATE reseau_rs4_reglage SET active = false WHERE id = 1;
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, oa, 'DEM-2026-00001', 'Amina H.', true, l)) = 'destinataire', 'pas à soi-même';
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, ob, 'DEM-26-1', 'Amina H.', true, l)) = 'numero', 'n° invalide';
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, ob, 'DEM-2026-00001', '<b>', true, l)) = 'employe', 'employé invalide';
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, ob, 'DEM-2026-00001', 'Amina H.', true, '[]')) = 'lignes', 'sans ligne';
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, ob, 'DEM-2026-00001', 'Amina H.', true, '[{"produit": "X", "quantite": 0}]')) = 'lignes', 'quantité 0';
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, ob, 'DEM-2026-00001', 'Amina H.', true, '[{"produit": "<script>", "quantite": 1}]')) = 'lignes', 'balise';
    ASSERT NOT EXISTS (SELECT 1 FROM demande_officine WHERE emettrice = oa), 'aucune demande déposée par les refus';

    -- ---- Demander, puis même n° : même demande ----
    SELECT * INTO x FROM cloud_poste_confrere_demander(ca, ob, 'DEM-2026-00001', 'Amina H.', true, l);
    ASSERT x.statut = 'ok' AND x.demande_id IS NOT NULL, 'demande déposée'; d1 := x.demande_id;
    ASSERT (SELECT demande_id FROM cloud_poste_confrere_demander(ca, ob, 'DEM-2026-00001', 'Autre', false, l)) = d1, 'idempotente par n°';
    ASSERT (SELECT count(*) FROM demande_officine WHERE emettrice = oa) = 1, 'une seule demande';
    ASSERT (SELECT echeance BETWEEN now() + interval '23 hours 59 minutes' AND now() + interval '24 hours 1 minute' FROM demande_officine WHERE id = d1), '24 heures';
    ASSERT (SELECT lignes -> 0 ->> 'rang' = '1' AND lignes -> 1 ->> 'num_enregistrement' IS NULL FROM demande_officine WHERE id = d1), 'lignes numérotées';

    -- ---- File : B la voit reçue (nom de l'employé compris), A envoyée ----
    PERFORM set_config('app.officine_id', ob::text, true);
    SELECT * INTO x FROM cloud_poste_confrere_file(cb, NULL) WHERE demande_id = d1;
    ASSERT x.sens = 'recue' AND x.employe = 'Amina H.' AND x.patient_attend AND x.etat = 'envoyee' AND x.officine_id = oa, 'B : demande reçue';
    ASSERT (SELECT count(*) FROM cloud_poste_confrere_file(cb, now() + interval '1 minute')) = 0, 'rien de modifié depuis';
    PERFORM set_config('app.officine_id', oc::text, true);
    ASSERT (SELECT count(*) FROM cloud_poste_confrere_file(cc, NULL)) = 0, 'C ne voit rien';
    ASSERT (SELECT statut FROM cloud_poste_confrere_repondre(cc, d1, true, NULL, '[{"rang":1,"quantite":1},{"rang":2,"quantite":1}]')) = 'inconnu', 'C ne répond pas';
    PERFORM set_config('app.officine_id', oa::text, true);
    ASSERT (SELECT sens FROM cloud_poste_confrere_file(ca, NULL) WHERE demande_id = d1) = 'envoyee', 'A : demande envoyée';
    ASSERT (SELECT statut FROM cloud_poste_confrere_repondre(ca, d1, true, NULL, '[{"rang":1,"quantite":1},{"rang":2,"quantite":1}]')) = 'inconnu', 'A ne répond pas à sa demande';

    -- ---- B accepte : quantités contrôlées ----
    PERFORM set_config('app.officine_id', ob::text, true);
    ASSERT (SELECT statut FROM cloud_poste_confrere_repondre(cb, d1, true, NULL, '[{"rang":1,"quantite":3},{"rang":2,"quantite":1}]')) = 'quantites', 'plus que demandé';
    ASSERT (SELECT statut FROM cloud_poste_confrere_repondre(cb, d1, true, NULL, '[{"rang":1,"quantite":0},{"rang":2,"quantite":0}]')) = 'quantites', 'rien accordé';
    ASSERT (SELECT statut FROM cloud_poste_confrere_repondre(cb, d1, true, NULL, '[{"rang":1,"quantite":1}]')) = 'quantites', 'ligne oubliée';
    ASSERT (SELECT statut FROM cloud_poste_confrere_repondre(cb, d1, true, NULL, '[{"rang":1,"quantite":2},{"rang":2,"quantite":0}]')) = 'ok', 'acceptée en partie';
    ASSERT (SELECT statut FROM cloud_poste_confrere_repondre(cb, d1, false, 'Plus en stock', NULL)) = 'fige', 'déjà répondue';
    -- Remise : lots contrôlés, quantité accordée remise en entier
    ASSERT (SELECT statut FROM cloud_poste_confrere_remettre(cb, d1, '[{"rang":1,"lot":"L1","peremption":"2020-01-01","quantite":2}]')) = 'lots', 'périmé';
    ASSERT (SELECT statut FROM cloud_poste_confrere_remettre(cb, d1, format('[{"rang":1,"lot":"L1","peremption":"%s","quantite":1}]', current_date + 200)::jsonb)) = 'lots', 'remise incomplète';
    ASSERT (SELECT statut FROM cloud_poste_confrere_remettre(cb, d1, format('[{"rang":2,"lot":"L1","peremption":"%s","quantite":1}]', current_date + 200)::jsonb)) = 'lots', 'ligne non accordée';
    ASSERT (SELECT statut FROM cloud_poste_confrere_remettre(cb, d1, format('[{"rang":1,"lot":"L1","peremption":"%s","quantite":1},{"rang":1,"lot":"L2","peremption":"%s","quantite":1}]',
                                                                            current_date + 200, current_date + 300)::jsonb)) = 'ok', 'remise en deux lots';
    ASSERT (SELECT statut FROM cloud_poste_confrere_remettre(cb, d1, '[]')) = 'ok', 'remise répétée : même résultat';
    -- A : annulation impossible après la remise ; clôture
    PERFORM set_config('app.officine_id', oa::text, true);
    SELECT * INTO x FROM cloud_poste_confrere_file(ca, NULL) WHERE demande_id = d1;
    ASSERT x.etat = 'remise' AND jsonb_array_length(x.remise) = 2 AND x.reponse -> 0 ->> 'quantite' = '2', 'A voit la remise et ses lots';
    ASSERT (SELECT statut FROM cloud_poste_confrere_annuler(ca, d1, 'Patient parti')) = 'fige', 'remise : plus d''annulation';
    ASSERT (SELECT statut FROM cloud_poste_confrere_cloturer(ca, d1)) = 'ok', 'clôture acceptée';
    ASSERT (SELECT etat FROM demande_officine WHERE id = d1) = 'recue', 'reçue';
    ASSERT (SELECT statut FROM cloud_poste_confrere_cloturer(ca, d1)) = 'ok', 'clôture répétée';

    -- ---- Refus avec raison ; annulation avec raison ; échéance ----
    d2 := (SELECT demande_id FROM cloud_poste_confrere_demander(ca, ob, 'DEM-2026-00002', 'Amina H.', false, l));
    d3 := (SELECT demande_id FROM cloud_poste_confrere_demander(ca, ob, 'DEM-2026-00003', 'Amina H.', false, l));
    ASSERT (SELECT statut FROM cloud_poste_confrere_annuler(ca, d2, 'x')) = 'raison', 'annulation sans raison';
    ASSERT (SELECT statut FROM cloud_poste_confrere_annuler(ca, d2, 'Patient parti ailleurs')) = 'ok', 'annulée';
    PERFORM set_config('app.officine_id', ob::text, true);
    ASSERT (SELECT statut FROM cloud_poste_confrere_repondre(cb, d2, true, NULL, '[{"rang":1,"quantite":1},{"rang":2,"quantite":1}]')) = 'fige', 'annulée : plus de réponse';
    ASSERT (SELECT statut FROM cloud_poste_confrere_repondre(cb, d3, false, NULL, NULL)) = 'raison', 'refus sans raison';
    UPDATE demande_officine SET echeance = now() - interval '1 minute' WHERE id = d3;
    ASSERT (SELECT statut FROM cloud_poste_confrere_repondre(cb, d3, false, 'Plus en stock', NULL)) = 'expiree', 'échue';
    ASSERT (SELECT etat FROM demande_officine WHERE id = d3) = 'expiree', 'expirée à la lecture';

    -- ---- Limite des demandes ouvertes vers une officine (20) ----
    PERFORM set_config('app.officine_id', oa::text, true);
    FOR n IN 10..29 LOOP PERFORM cloud_poste_confrere_demander(ca, ob, 'DEM-2026-000' || n, 'Amina H.', false, l); END LOOP;
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, ob, 'DEM-2026-00099', 'Amina H.', false, l)) IN ('ouvertes', 'limite'), 'demandes ouvertes bornées';

    -- ---- Journal : les deux officines, sans nom de produit ni d'employé ----
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE officine_id = oa AND evenement = 'confrere_demande_envoyee')
       AND EXISTS (SELECT 1 FROM journal_securite WHERE officine_id = ob AND evenement = 'confrere_demande_recue')
       AND EXISTS (SELECT 1 FROM journal_securite WHERE officine_id = ob AND evenement = 'confrere_demande_remise'), 'journal des deux officines';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE evenement LIKE 'confrere\_%' AND (detail ILIKE '%DOLIPRANE%' OR detail LIKE '%Amina%')), 'journal sans produit ni employé';

    -- ---- Conservation : close depuis plus de 90 jours, effacée à la relève ----
    UPDATE demande_officine SET modifie_le = now() - interval '91 days' WHERE id = d2;
    PERFORM * FROM cloud_poste_confrere_file(ca, NULL);
    ASSERT NOT EXISTS (SELECT 1 FROM demande_officine WHERE id = d2) AND EXISTS (SELECT 1 FROM demande_officine WHERE id = d1), 'close ancienne effacée, récente gardée';
END $$;

-- ---- Retour (deux fois) puis aller de nouveau (deux fois) ----
-- Le 122 (H2-2 : demande_legere_avis référence demande_officine) est retiré d'abord s'il est passé (transaction annulée : rien ne reste).
\ir ../retour/122_reponse_officine_legere_retour.sql
\ir ../retour/109_demandes_entre_officines_retour.sql
\ir ../retour/109_demandes_entre_officines_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.demande_officine') IS NULL, 'retour : table retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND (p.proname LIKE 'cloud\_poste\_confrere\_%' OR p.proname LIKE 'cloud\_confrere\_%')), 'retour : fonctions retirées';
    ASSERT to_regclass('public.materiel_demande') IS NOT NULL, 'retour : le reste est gardé';
END $$;
\ir ../109_demandes_entre_officines.sql
\ir ../109_demandes_entre_officines.sql
DO $$ BEGIN
    ASSERT to_regclass('public.demande_officine') IS NOT NULL AND (SELECT count(*) FROM demande_officine) = 0, 'aller de nouveau : table vide';
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_poste\_confrere\_%'
            AND has_function_privilege('pharma_cloud_api', p.oid, 'EXECUTE')) = 7, 'aller de nouveau : 7 fonctions du poste';
END $$;

\echo 'Tests 109 : tous réussis (transaction annulée)'
ROLLBACK;
