-- =====================================================================
-- Tests du script 127 (lot 6 H2-6 : reprise des échanges d'une ancienne officine légère par son poste) et de son retour, en transaction
-- ANNULÉE, sur une base où les scripts centraux jusqu'au 127 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/127_reprise_officine_legere_tests.sql
-- Droits ; « aucune » pour une officine jamais légère et pour une légère encore légère ; après le passage sur place (116) : « disponible »
-- avec les nombres ; confrères repris (relation acceptée, retirée après acceptation, refusée exclue) ; solde d'ouverture des seuls
-- mouvements confirmés ; historique (tous états, sens vu de l'officine, produits, sans employé) ; volume au-delà de 5 000 lignes ;
-- reprise notée une seule fois (nombres bornés) ; registre intact ; journal ; retour, puis aller rejoué deux fois.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.session(p_identifiant text, p_jeton text) RETURNS void LANGUAGE sql AS $$
    UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant = p_identifiant;
    INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
    SELECT p_jeton, c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = p_identifiant;
$$;
CREATE FUNCTION pg_temp.poste(p_officine uuid) RETURNS void LANGUAGE sql AS $$ SELECT set_config('app.officine_id', p_officine::text, true) $$;
CREATE FUNCTION pg_temp.h(p text) RETURNS text LANGUAGE sql AS $$ SELECT encode(sha256(convert_to(p, 'UTF8')), 'hex') $$;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000127', 'Essai 127 A'), ('bbbbbbbb-0000-0000-0000-000000000127', 'Essai 127 B'),
    ('cccccccc-0000-0000-0000-000000000127', 'Essai 127 C');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 61) || '127', 'aaaaaaaa-0000-0000-0000-000000000127', 'principal', '1271', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000127', 'Pharmacie Équipée 127 A', '021000127', '16', 'Alger-Centre'),
       ('bbbbbbbb-0000-0000-0000-000000000127', 'Pharmacie Équipée 127 B', '021000128', '31', 'Oran')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code, commune = EXCLUDED.commune;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e127', 'Éditeur 127', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e127@exemple.invalid', 'tests 127');
END $$;
SELECT pg_temp.session('editeur.e127', repeat('e7', 32));

DO $$
DECLARE ee text := repeat('e7', 32); ca text := repeat('a', 61) || '127'; cl text := pg_temp.h('cert-127');
        oa uuid := 'aaaaaaaa-0000-0000-0000-000000000127'; ob uuid := 'bbbbbbbb-0000-0000-0000-000000000127'; oc uuid := 'cccccccc-0000-0000-0000-000000000127';
        w text; c int; l uuid; x record; fn text; a jsonb; b jsonb; n int;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    FOREACH fn IN ARRAY ARRAY['cloud_poste_legere_reprise_etat(text)', 'cloud_poste_legere_reprise(text)', 'cloud_poste_legere_reprise_noter(text,integer,integer)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'API du central seulement : ' || fn;
    END LOOP;
    FOREACH fn IN ARRAY ARRAY['cloud_legere_reprise_confreres(uuid)', 'cloud_legere_reprise_officine(uuid)'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'interne : ' || fn;
    END LOOP;

    -- ---- Officine jamais légère : rien à reprendre ----
    PERFORM pg_temp.poste(oa);
    SELECT * INTO x FROM cloud_poste_legere_reprise_etat(ca);
    ASSERT x.statut = 'aucune' AND x.confreres IS NULL, 'jamais légère : aucune';
    SELECT * INTO x FROM cloud_poste_legere_reprise(ca);
    ASSERT x.statut = 'aucune' AND x.confreres IS NULL AND x.historique IS NULL, 'jamais légère : rien rendu';
    ASSERT cloud_poste_legere_reprise_noter(ca, 0, 0) = 'aucune', 'jamais légère : rien noté';

    -- ---- Officine légère avec un registre ----
    SELECT y.officine INTO l FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-127-1', true, 'Pharmacie Légère 127',
        '1 rue des Essais', '0550000271', w, c, 'titulaire.l127', 'Titulaire Légère 127', NULL, 'legere127@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    ASSERT cloud_legere_reprise_officine(l) = 'aucune', 'encore légère : aucune';
    INSERT INTO relation_legere (equipee, legere, etat, repondue_le) VALUES (oa, l, 'acceptee', now());
    INSERT INTO relation_legere (equipee, legere, etat, repondue_le, retiree_le, retiree_par) VALUES (ob, l, 'retiree', now(), now(), 'legere');
    INSERT INTO relation_legere (equipee, legere, etat, repondue_le) VALUES (oc, l, 'refusee', now());
    -- Échanges (sens vu de la légère) : A remise donnée 500 (valide), A reçu 200 (confirmé), A reçu 999 (à confirmer), B donnée 300 (contestée)
    INSERT INTO echange_legere (legere, confrere, sens, demande_numero, lignes, valeur, etat)
    VALUES (l, oa, 'donne', 'DEM-2026-12701', '[{"rang": 1, "produit": "SPASFON CPR B/30", "lot": "LS1", "quantite": 2, "prix": 250}]', 500, 'valide');
    INSERT INTO echange_legere (legere, confrere, sens, lignes, valeur, etat, origine, poste_ref, poste_numero)
    VALUES (l, oa, 'recu', '[{"rang": 1, "produit": "SMECTA SACHETS B/30", "quantite": 1, "prix": 200}]', 200, 'valide', 'poste', 1, 'ECH-2026-00001'),
           (l, oa, 'recu', '[{"rang": 1, "produit": "SMECTA SACHETS B/30", "quantite": 3, "prix": 333}]', 999, 'annonce', 'poste', 2, 'ECH-2026-00002');
    INSERT INTO echange_legere (legere, confrere, sens, demande_numero, lignes, valeur, etat, conteste_raison, conteste_le)
    VALUES (l, ob, 'donne', 'DEM-2026-12702', '[{"rang": 1, "produit": "DOLIPRANE 1000 MG", "quantite": 3, "prix": 100}]', 300, 'contestee', 'prix trop élevé', now());
    -- Règlements (sens vu de la légère) : A argent reçu 100 (confirmé), B argent versé 50 (confirmé), B argent reçu 70 (à confirmer)
    INSERT INTO reglement_legere (legere, confrere, sens, mode, montant, declare_par, etat, traite_le)
    VALUES (l, oa, 'recu', 'especes', 100, 'legere', 'confirme', now()), (l, ob, 'verse', 'cheque', 50, 'legere', 'confirme', now());
    INSERT INTO reglement_legere (legere, confrere, sens, mode, montant, declare_par, etat) VALUES (l, ob, 'recu', 'virement', 70, 'legere', 'annonce');

    -- ---- Passage sur place (116) ----
    ASSERT (SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), l, 'installation prévue', pg_temp.h('a127'))) = 'ok', 'préparé';
    ASSERT cloud_activer(pg_temp.h('a127'), l, cl, 'S127', now() + interval '1 year'), 'activation de mise à niveau';
    ASSERT (SELECT type FROM officine WHERE id = l) = 'equipee', 'passée équipée';

    -- ---- État : disponible ----
    PERFORM pg_temp.poste(l);
    SELECT * INTO x FROM cloud_poste_legere_reprise_etat(cl);
    ASSERT x.statut = 'disponible' AND x.confreres = 2 AND x.lignes = 7 AND x.reprise_le IS NULL, 'disponible : 2 confrères (refusée exclue), 7 lignes';

    -- ---- Volume : au-delà de 5 000 lignes, rien n'est rendu ----
    INSERT INTO reglement_legere (legere, confrere, sens, mode, montant, declare_par, etat)
    SELECT l, oa, 'verse', 'autre', 1, 'legere', 'annonce' FROM generate_series(1, 4994);
    SELECT * INTO x FROM cloud_poste_legere_reprise(cl);
    ASSERT x.statut = 'volume' AND x.confreres IS NULL AND x.historique IS NULL, 'plus de 5 000 lignes : volume';
    DELETE FROM reglement_legere WHERE legere = l AND mode = 'autre';

    -- ---- Reprise ----
    SELECT * INTO x FROM cloud_poste_legere_reprise(cl);
    ASSERT x.statut = 'ok' AND jsonb_array_length(x.confreres) = 2 AND jsonb_array_length(x.historique) = 7, 'reprise lue';
    SELECT e INTO a FROM jsonb_array_elements(x.confreres) e WHERE (e ->> 'officine')::uuid = oa;
    SELECT e INTO b FROM jsonb_array_elements(x.confreres) e WHERE (e ->> 'officine')::uuid = ob;
    ASSERT a ->> 'nom' = 'Pharmacie Équipée 127 A' AND a ->> 'telephone' = '021000127' AND a ->> 'wilaya_code' = '16' AND a ->> 'commune' = 'Alger-Centre'
           AND a ->> 'relation' = 'acceptee', 'fiche du confrère A';
    ASSERT (a ->> 'solde')::numeric = 200, 'solde A : 500 donné - 200 reçu - 100 argent reçu (999 à confirmer exclu) : ' || (a ->> 'solde');
    ASSERT b ->> 'relation' = 'retiree' AND (b ->> 'solde')::numeric = 50, 'solde B : 50 versé (contestée et à confirmer exclues) : ' || (b ->> 'solde');
    ASSERT NOT EXISTS (SELECT 1 FROM jsonb_array_elements(x.confreres) e WHERE (e ->> 'officine')::uuid = oc), 'relation refusée sans mouvement : exclue';
    ASSERT (SELECT count(*) FROM jsonb_array_elements(x.historique) h WHERE h ->> 'nature' = 'echange') = 4
       AND (SELECT count(*) FROM jsonb_array_elements(x.historique) h WHERE h ->> 'nature' = 'reglement') = 3, 'historique : 4 échanges, 3 règlements';
    ASSERT EXISTS (SELECT 1 FROM jsonb_array_elements(x.historique) h WHERE h ->> 'numero' = 'DEM-2026-12701' AND h ->> 'sens' = 'donne'
                   AND h ->> 'etat' = 'confirme' AND h ->> 'detail' = 'SPASFON CPR B/30 (2)' AND (h ->> 'montant')::numeric = 500), 'remise : n° DEM, produits';
    ASSERT EXISTS (SELECT 1 FROM jsonb_array_elements(x.historique) h WHERE h ->> 'numero' = 'ECH-2026-00002' AND h ->> 'etat' = 'annonce'), 'à confirmer gardé';
    ASSERT EXISTS (SELECT 1 FROM jsonb_array_elements(x.historique) h WHERE h ->> 'etat' = 'conteste' AND h ->> 'raison' = 'prix trop élevé'), 'contestée : raison';
    ASSERT EXISTS (SELECT 1 FROM jsonb_array_elements(x.historique) h WHERE h ->> 'nature' = 'reglement' AND h ->> 'mode' = 'cheque' AND h ->> 'sens' = 'verse'),
        'règlement : mode et sens';
    ASSERT NOT EXISTS (SELECT 1 FROM jsonb_array_elements(x.historique) h WHERE h ? 'employe' OR h ? 'patient'), 'ni employé ni patient';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l AND j.evenement = 'legere_reprise_lue' AND j.detail LIKE '%2 confrère(s), 7 ligne(s)%'),
        'lecture journalisée (nombres)';

    -- ---- Reprise notée une seule fois ----
    ASSERT cloud_poste_legere_reprise_noter(cl, -1, 7) = 'nombres' AND cloud_poste_legere_reprise_noter(cl, 2, 5001) = 'nombres'
       AND cloud_poste_legere_reprise_noter(cl, NULL, 7) = 'nombres', 'nombres hors bornes';
    ASSERT cloud_poste_legere_reprise_noter(cl, 2, 7) = 'ok', 'reprise notée';
    ASSERT cloud_poste_legere_reprise_noter(cl, 2, 7) = 'faite', 'notée une seule fois';
    SELECT * INTO x FROM cloud_poste_legere_reprise_etat(cl);
    ASSERT x.statut = 'faite' AND x.confreres = 2 AND x.lignes = 7 AND x.reprise_le IS NOT NULL, 'état : faite';
    SELECT * INTO x FROM cloud_poste_legere_reprise(cl);
    ASSERT x.statut = 'faite' AND x.confreres IS NULL AND x.historique IS NULL, 'déjà faite : rien rendu';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l AND j.evenement = 'legere_reprise_faite'), 'reprise journalisée';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l AND j.evenement LIKE 'legere_reprise%'
                       AND (j.detail LIKE '%DA%' OR j.detail LIKE '%Équipée%' OR j.detail LIKE '%SPASFON%')), 'journal : nombres seulement';
    -- Registre et règlements intacts
    ASSERT (SELECT count(*) FROM echange_legere WHERE legere = l) = 4 AND (SELECT count(*) FROM reglement_legere WHERE legere = l) = 3, 'registre intact';
    PERFORM pg_temp.poste(oa);
    ASSERT (SELECT statut FROM cloud_poste_legere_reprise_etat(ca)) = 'aucune', 'autre officine : toujours aucune';
END $$;

-- ---- Retour, puis aller rejoué deux fois ----
\ir ../retour/127_reprise_officine_legere_retour.sql
\ir ../retour/127_reprise_officine_legere_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_poste_legere_reprise(text)') IS NULL AND to_regprocedure('public.cloud_poste_legere_reprise_etat(text)') IS NULL
       AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'officine_legere' AND column_name = 'reprise_le'), 'retour : tout retiré';
    ASSERT (SELECT count(*) FROM echange_legere e JOIN officine_legere l ON l.officine_id = e.legere WHERE l.nom = 'Pharmacie Légère 127') = 4, 'retour : registre gardé';
END $$;
\ir ../127_reprise_officine_legere.sql
\ir ../127_reprise_officine_legere.sql
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_legere_reprise(text)', 'EXECUTE')
       AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'officine_legere' AND column_name = 'reprise_le'), 'aller rejoué deux fois, droits remis';
END $$;

\echo 'Tests 127 : tous réussis'
ROLLBACK;
