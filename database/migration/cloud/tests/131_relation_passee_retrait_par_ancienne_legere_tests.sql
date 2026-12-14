-- =====================================================================
-- Tests du script central 131 (retrait d'une relation par une ancienne officine légère passée au logiciel complet) et de son retour,
-- en transaction ANNULÉE, sur une base où les scripts centraux jusqu'au 131 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/131_relation_passee_retrait_par_ancienne_legere_tests.sql
-- Retour ×2, aller ×2 ; droits ; encore légère : rien ; après le passage : liste, retrait (même effet qu'un retrait ordinaire : état,
-- demandes ouvertes annulées, journal des deux officines, ligne propre au poste), rejeu « ok », relation d'une autre officine « inconnu ».
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../retour/131_relation_passee_retrait_par_ancienne_legere_retour.sql
\ir ../retour/131_relation_passee_retrait_par_ancienne_legere_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_poste_relations_passees_legere(text)') IS NULL
       AND to_regprocedure('public.cloud_poste_relation_passee_retirer(text,uuid)') IS NULL, 'retour : tout retiré';
END $$;
\ir ../131_relation_passee_retrait_par_ancienne_legere.sql
\ir ../131_relation_passee_retrait_par_ancienne_legere.sql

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

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000131', 'Essai 131 A'), ('bbbbbbbb-0000-0000-0000-000000000131', 'Essai 131 B');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 61) || '131', 'aaaaaaaa-0000-0000-0000-000000000131', 'principal', '1311', now() + interval '1 year'),
       (repeat('b', 61) || '131', 'bbbbbbbb-0000-0000-0000-000000000131', 'principal', '1312', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000131', 'Pharmacie Équipée 131 A', '021000131', '16', 'Alger-Centre'),
       ('bbbbbbbb-0000-0000-0000-000000000131', 'Pharmacie Équipée 131 B', '041000131', '31', 'Oran')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code, commune = EXCLUDED.commune;
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e131', 'Éditeur 131', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e131@exemple.invalid', 'tests 131');
END $$;
SELECT pg_temp.session('editeur.e131', repeat('e3', 32));

DO $$
DECLARE ee text := repeat('e3', 32); ca text := repeat('a', 61) || '131'; cb text := repeat('b', 61) || '131'; cl text := pg_temp.h('cert-131');
        oa uuid := 'aaaaaaaa-0000-0000-0000-000000000131'; ob uuid := 'bbbbbbbb-0000-0000-0000-000000000131';
        w text; c int; l uuid; ra uuid; rb uuid; x record; fn text; d1 uuid;
        lignes jsonb := '[{"rang": 1, "produit": "SPASFON CPR B/30", "quantite": 2}]';
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits : API des postes seulement ----
    FOREACH fn IN ARRAY ARRAY['cloud_poste_relations_passees_legere(text)', 'cloud_poste_relation_passee_retirer(text,uuid)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'API du central seulement : ' || fn;
    END LOOP;

    -- ---- Légère reliée à A (acceptée) et à B (acceptée) ----
    SELECT y.officine INTO l FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-131-1', true, 'Pharmacie Légère 131',
        '1 rue des Essais', '0550000131', w, c, 'titulaire.l131', 'Titulaire Légère 131', NULL, 'legere131@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    UPDATE legere_service SET ouvert = true WHERE service = 'echanges';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l;
    PERFORM pg_temp.poste(oa);
    SELECT relation_id INTO ra FROM cloud_poste_relation_demander(ca, 'AG-L-131-1');
    PERFORM pg_temp.poste(ob);
    SELECT relation_id INTO rb FROM cloud_poste_relation_demander(cb, 'AG-L-131-1');
    UPDATE relation_legere SET etat = 'acceptee', repondue_le = now() - interval '1 hour' WHERE id IN (ra, rb);

    -- ---- Passage sur place (116) ----
    ASSERT (SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), l, 'installation prévue', pg_temp.h('a131'))) = 'ok', 'préparé';
    ASSERT cloud_activer(pg_temp.h('a131'), l, cl, 'S131', now() + interval '1 year'), 'activation de mise à niveau';
    ASSERT (SELECT type FROM officine WHERE id = l) = 'equipee', 'passée équipée';

    -- ---- Liste vue par l'ancienne légère ----
    PERFORM pg_temp.poste(l);
    ASSERT (SELECT count(*) FROM cloud_poste_relations_passees_legere(cl)) = 2, 'deux relations passées';
    SELECT * INTO x FROM cloud_poste_relations_passees_legere(cl) p WHERE p.relation_id = ra;
    ASSERT x.officine = oa AND x.nom = 'Pharmacie Équipée 131 A' AND x.wilaya_code = '16' AND x.commune = 'Alger-Centre', 'identité de l''équipée';
    PERFORM pg_temp.poste(oa);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_relations_passees_legere(ca)), 'jamais légère : rien';

    -- Demande ouverte entre A et l'ancienne légère (continuité du 129)
    SELECT demande_id INTO d1 FROM cloud_poste_confrere_demander(ca, l, 'DEM-2026-13101', 'Vendeur Essai', true, lignes);
    ASSERT d1 IS NOT NULL, 'demande ouverte';

    -- ---- Retrait par l'ancienne légère : même effet qu'un retrait ordinaire ----
    PERFORM pg_temp.poste(l);
    ASSERT (SELECT statut FROM cloud_poste_relation_passee_retirer(cl, ra)) = 'ok', 'retirée';
    ASSERT (SELECT (etat, retiree_par) = ('retiree', 'legere') AND retiree_le IS NOT NULL FROM relation_legere WHERE id = ra), 'état retiré par la légère';
    ASSERT (SELECT (etat, raison) = ('annulee', 'Relation retirée') FROM demande_officine WHERE id = d1), 'demande ouverte annulée';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = oa AND j.evenement = 'relation_legere_retiree'), 'journal de l''équipée';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l AND j.evenement = 'relation_legere_retiree'), 'journal de l''ancienne légère';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l AND j.evenement = 'relation_passee_retiree'), 'ligne du poste';
    ASSERT NOT cloud_relation_legere_passee(oa, l), 'plus de continuité';
    ASSERT (SELECT array_agg(relation_id) FROM cloud_poste_relations_passees_legere(cl)) = ARRAY[rb], 'B reste';
    PERFORM pg_temp.poste(oa);
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, l, 'DEM-2026-13102', 'Vendeur Essai', true, lignes)) IN ('hors_groupe', 'indisponible_rs4'),
        'nouvelle demande refusée';
    -- Côté équipée : la relève voit la relation retirée par la légère
    ASSERT (SELECT (etat, retiree_par) = ('retiree', 'legere') FROM cloud_poste_relations(ca) p WHERE p.relation_id = ra), 'relève de l''équipée';

    -- ---- Rejeu et refus ----
    PERFORM pg_temp.poste(l);
    ASSERT (SELECT statut FROM cloud_poste_relation_passee_retirer(cl, ra)) = 'ok', 'déjà retirée : même résultat';
    ASSERT (SELECT count(*) FROM journal_securite j WHERE j.officine_id = l AND j.evenement = 'relation_passee_retiree') = 1, 'rejeu : rien de plus au journal';
    PERFORM pg_temp.poste(oa);
    ASSERT (SELECT statut FROM cloud_poste_relation_passee_retirer(ca, rb)) = 'inconnu', 'relation d''une autre officine : inconnu';
    ASSERT (SELECT statut FROM cloud_poste_relation_passee_retirer(ca, gen_random_uuid())) = 'inconnu', 'inconnue';
    -- Relation acceptée APRÈS le passage : pas une relation passée
    UPDATE relation_legere SET repondue_le = now() + interval '1 day' WHERE id = rb;
    PERFORM pg_temp.poste(l);
    ASSERT (SELECT statut FROM cloud_poste_relation_passee_retirer(cl, rb)) = 'inconnu', 'acceptée après le passage : inconnu';
    ASSERT (SELECT etat FROM relation_legere WHERE id = rb) = 'acceptee', 'rien changé';
END $$;

ROLLBACK;
\echo 'Tests du script central 131 : tous réussis (transaction annulée)'
