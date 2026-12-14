-- =====================================================================
-- Tests du script central 129 (courriel d'une demande de mise en relation ; continuité des relations après le passage au logiciel
-- complet ; mouvements gelés avant la reprise ; purge des invitations) et de son retour, en transaction ANNULÉE, sur une base où les
-- scripts centraux jusqu'au 129 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/129_relations_legeres_courriel_passage_purge_invitations_tests.sql
-- Retour, puis aller rejoué deux fois ; droits ; courriel (relation demandée seulement, adresse du titulaire léger, nom et wilaya de
-- l'équipée, une seule fois, 3 essais au plus, journal sans adresse) ; après le passage : demande permise dans les deux sens avec une
-- relation acceptée, refusée sans relation (aucune nouvelle officine) ; relations passées ; nombre gelé ; purge à un an.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../retour/129_relations_legeres_courriel_passage_purge_invitations_retour.sql
\ir ../retour/129_relations_legeres_courriel_passage_purge_invitations_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.relation_legere_avis') IS NULL AND to_regprocedure('public.cloud_poste_relations_passees(text)') IS NULL
       AND to_regprocedure('public.cloud_legere_invitations_purger()') IS NULL, 'retour : tout retiré';
    ASSERT position('cloud_relation_legere_passee' IN pg_get_functiondef('cloud_poste_confrere_demander(text,uuid,text,text,boolean,jsonb)'::regprocedure)) = 0,
        'retour : demande du 121';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_confrere_demander(text,uuid,text,text,boolean,jsonb)', 'EXECUTE'), 'retour : droit gardé';
END $$;
\ir ../129_relations_legeres_courriel_passage_purge_invitations.sql
\ir ../129_relations_legeres_courriel_passage_purge_invitations.sql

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

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000129', 'Essai 129 A'), ('bbbbbbbb-0000-0000-0000-000000000129', 'Essai 129 B');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 61) || '129', 'aaaaaaaa-0000-0000-0000-000000000129', 'principal', '1291', now() + interval '1 year'),
       (repeat('b', 61) || '129', 'bbbbbbbb-0000-0000-0000-000000000129', 'principal', '1292', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000129', 'Pharmacie Équipée 129 A', '021000129', '16', 'Alger-Centre'),
       ('bbbbbbbb-0000-0000-0000-000000000129', 'Pharmacie Équipée 129 B', '041000129', '31', 'Oran')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code, commune = EXCLUDED.commune;
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e129', 'Éditeur 129', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e129@exemple.invalid', 'tests 129');
END $$;
SELECT pg_temp.session('editeur.e129', repeat('e9', 32));

DO $$
DECLARE ee text := repeat('e9', 32); ca text := repeat('a', 61) || '129'; cb text := repeat('b', 61) || '129'; cl text := pg_temp.h('cert-129');
        oa uuid := 'aaaaaaaa-0000-0000-0000-000000000129'; ob uuid := 'bbbbbbbb-0000-0000-0000-000000000129';
        w text; c int; l uuid; ra uuid; x record; fn text; n int; i1 uuid;
        lignes jsonb := '[{"rang": 1, "produit": "SPASFON CPR B/30", "quantite": 2}]';
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'relation_legere_avis', 'SELECT') AND (SELECT relrowsecurity FROM pg_class WHERE oid = 'relation_legere_avis'::regclass),
        'table fermée';
    FOREACH fn IN ARRAY ARRAY['cloud_legere_relations_avis_a_envoyer(integer)', 'cloud_legere_relations_avis_noter(uuid,boolean)',
                              'cloud_poste_relations_passees(text)', 'cloud_poste_legere_reprise_geles(text)', 'cloud_legere_invitations_purger()',
                              'cloud_poste_confrere_demander(text,uuid,text,text,boolean,jsonb)', 'cloud_poste_legere_inviter(text,bigint,text,text,text,text)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'API du central seulement : ' || fn;
    END LOOP;
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_relation_legere_passee(uuid,uuid)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_relation_legere_passee(uuid,uuid)', 'EXECUTE'), 'interne';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_editeur_legere_invitation_traiter(text,uuid,text,text)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_editeur_legere_invitation_traiter(text,uuid,text,text)', 'EXECUTE'), 'écran éditeur';

    -- ---- Légère et demande de mise en relation ----
    SELECT y.officine INTO l FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-129-1', true, 'Pharmacie Légère 129',
        '1 rue des Essais', '0550000291', w, c, 'titulaire.l129', 'Titulaire Légère 129', NULL, 'legere129@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    UPDATE legere_service SET ouvert = true WHERE service = 'echanges';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l;
    PERFORM pg_temp.poste(oa);
    SELECT relation_id INTO ra FROM cloud_poste_relation_demander(ca, 'AG-L-129-1');
    ASSERT ra IS NOT NULL, 'relation demandée';

    -- ---- Courriel : une fois, adresse du titulaire léger, nom et wilaya de l'équipée ----
    SELECT * INTO x FROM cloud_legere_relations_avis_a_envoyer(200) a WHERE a.relation_id = ra;
    ASSERT x.email = 'legere129@exemple.invalid' AND x.officine = 'Pharmacie Équipée 129 A' AND x.wilaya_code = '16' AND x.wilaya IS NOT NULL,
        'avis à envoyer : ' || coalesce(x.email, 'aucun');
    PERFORM cloud_legere_relations_avis_noter(ra, false);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_relations_avis_a_envoyer(200) a WHERE a.relation_id = ra), 'échec : nouvel essai dans 15 minutes';
    UPDATE relation_legere_avis SET prochain_essai = now() - interval '1 minute' WHERE relation_id = ra;
    PERFORM cloud_legere_relations_avis_noter(ra, true);
    UPDATE relation_legere_avis SET prochain_essai = now() - interval '1 minute' WHERE relation_id = ra;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_relations_avis_a_envoyer(200) a WHERE a.relation_id = ra), 'envoyé une seule fois';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = l AND j.evenement = 'relation_legere_courriel' AND j.detail NOT LIKE '%@%'),
        'journal sans adresse';
    UPDATE relation_legere_avis SET envoye_le = NULL, essais = 3 WHERE relation_id = ra;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_relations_avis_a_envoyer(200) a WHERE a.relation_id = ra), '3 essais au plus';

    -- Relation acceptée : plus de courriel
    UPDATE relation_legere SET etat = 'acceptee', repondue_le = now() - interval '1 hour' WHERE id = ra;
    DELETE FROM relation_legere_avis WHERE relation_id = ra;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_legere_relations_avis_a_envoyer(200) a WHERE a.relation_id = ra), 'acceptée : aucun courriel';

    -- Encore légère : relations passées vides
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_relations_passees(ca)), 'encore légère : rien de passé';

    -- ---- Passage sur place (116) ----
    INSERT INTO echange_legere (legere, confrere, sens, demande_numero, lignes, valeur, etat)
    VALUES (l, oa, 'donne', 'DEM-2026-12901', '[{"rang": 1, "produit": "SPASFON CPR B/30", "quantite": 2, "prix": 250}]', 500, 'valide');
    INSERT INTO reglement_legere (legere, confrere, sens, mode, montant, declare_par, etat) VALUES (l, oa, 'recu', 'virement', 70, 'legere', 'annonce');
    ASSERT (SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), l, 'installation prévue', pg_temp.h('a129'))) = 'ok', 'préparé';
    ASSERT cloud_activer(pg_temp.h('a129'), l, cl, 'S129', now() + interval '1 year'), 'activation de mise à niveau';
    ASSERT (SELECT type FROM officine WHERE id = l) = 'equipee', 'passée équipée';

    -- Relations passées et mouvements gelés
    ASSERT (SELECT array_agg(relation_id) FROM cloud_poste_relations_passees(ca)) = ARRAY[ra], 'relation passée vue par l''équipée';
    PERFORM pg_temp.poste(l);
    ASSERT cloud_poste_legere_reprise_geles(cl) = 1, 'un mouvement gelé (règlement à confirmer)';
    PERFORM pg_temp.poste(ob);
    ASSERT cloud_poste_legere_reprise_geles(cb) IS NULL, 'jamais légère : rien';

    -- ---- Continuité : demande permise dans les deux sens avec la relation acceptée ----
    PERFORM pg_temp.poste(oa);
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(ca, l, 'DEM-2026-12910', 'Vendeur Essai', true, lignes)) = 'ok', 'équipée → ancienne légère';
    PERFORM pg_temp.poste(l);
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(cl, oa, 'DEM-2026-12911', 'Vendeur Essai', false, lignes)) = 'ok', 'ancienne légère → équipée';
    -- Aucune nouvelle officine par ce chemin : B, sans relation, reste refusée
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(cl, ob, 'DEM-2026-12912', 'Vendeur Essai', false, lignes)) IN ('hors_groupe', 'indisponible_rs4'),
        'sans relation : refusée';
    -- Relation retirée : refusée
    UPDATE relation_legere SET etat = 'retiree', retiree_le = now(), retiree_par = 'equipee' WHERE id = ra;
    ASSERT (SELECT statut FROM cloud_poste_confrere_demander(cl, oa, 'DEM-2026-12913', 'Vendeur Essai', false, lignes)) IN ('hors_groupe', 'indisponible_rs4'),
        'relation retirée : refusée';
    -- Relation acceptée APRÈS le passage : jamais prise en compte
    UPDATE relation_legere SET etat = 'acceptee', retiree_le = NULL, retiree_par = NULL, repondue_le = now() + interval '1 day' WHERE id = ra;
    ASSERT NOT cloud_relation_legere_passee(oa, l), 'acceptée après le passage : refusée';

    -- ---- Purge des invitations à un an ----
    PERFORM pg_temp.poste(oa);
    ASSERT cloud_poste_legere_inviter(ca, 1, 'Pharmacie Ancienne 129', '16', NULL, '021 00 01 29') = 'ok', 'invitée';
    ASSERT cloud_poste_legere_inviter(ca, 2, 'Pharmacie Récente 129', '16', NULL, '021 00 02 29') = 'ok', 'invitée';
    ASSERT cloud_poste_legere_inviter(ca, 3, 'Pharmacie Nouvelle 129', '16', NULL, '021 00 03 29') = 'ok', 'invitée';
    UPDATE invitation_legere SET etat = 'traitee', traitee_le = now() - interval '13 months', traitee_par = (SELECT id FROM compte_distant WHERE identifiant = 'editeur.e129')
    WHERE officine = oa AND poste_ref = 1;
    UPDATE invitation_legere SET etat = 'ecartee', raison = 'doublon', traitee_le = now() - interval '11 months', traitee_par = (SELECT id FROM compte_distant WHERE identifiant = 'editeur.e129')
    WHERE officine = oa AND poste_ref = 2;
    UPDATE invitation_legere SET cree_le = now() - interval '2 years' WHERE officine = oa AND poste_ref = 3;
    n := cloud_legere_invitations_purger();
    ASSERT n = 1, 'une invitation purgée : ' || n;
    ASSERT NOT EXISTS (SELECT 1 FROM invitation_legere WHERE officine = oa AND poste_ref = 1), 'traitée depuis plus d''un an : effacée';
    ASSERT EXISTS (SELECT 1 FROM invitation_legere WHERE officine = oa AND poste_ref = 2), 'écartée depuis moins d''un an : gardée';
    ASSERT EXISTS (SELECT 1 FROM invitation_legere WHERE officine = oa AND poste_ref = 3), 'nouvelle : jamais effacée';
    UPDATE invitation_legere SET traitee_le = now() - interval '2 years' WHERE officine = oa AND poste_ref = 2;
    SELECT id INTO i1 FROM invitation_legere WHERE officine = oa AND poste_ref = 3;
    ASSERT cloud_ecran_editeur_legere_invitation_traiter(ee, i1, 'traitee', NULL) = 'ok', 'traitée';
    ASSERT NOT EXISTS (SELECT 1 FROM invitation_legere WHERE officine = oa AND poste_ref = 2), 'purge au traitement';
END $$;

ROLLBACK;
\echo 'Tests du script central 129 : tous réussis (transaction annulée)'
