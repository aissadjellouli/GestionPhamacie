-- =====================================================================
-- Tests du script central 134 (mouvements d'une officine légère gelés après son passage au logiciel complet) et de son retour, en
-- transaction ANNULÉE, sur une base où les scripts centraux jusqu'au 134 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/134_mouvements_legere_geles_apres_passage_tests.sql
-- Retour ×2 (définition du 124 rendue), aller ×2 ; droits ; avant le passage : le poste confirme un règlement ; après le passage : un
-- règlement « à confirmer » et la contestation d'une remise sont « fige », le renvoi d'une décision déjà prise reste « ok ».
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../retour/134_mouvements_legere_geles_apres_passage_retour.sql
\ir ../retour/134_mouvements_legere_geles_apres_passage_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_legere_passee(uuid)') IS NULL, 'retour : fonction interne retirée';
    ASSERT pg_get_functiondef('public.cloud_poste_legere_traiter(text,text,uuid,text,text,bigint)'::regprocedure) NOT LIKE '%Script 134%', 'retour : définition du 124';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_legere_traiter(text,text,uuid,text,text,bigint)', 'EXECUTE'), 'retour : droit gardé';
END $$;
\ir ../134_mouvements_legere_geles_apres_passage.sql
\ir ../134_mouvements_legere_geles_apres_passage.sql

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

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000134', 'Essai 134 A');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 61) || '134', 'aaaaaaaa-0000-0000-0000-000000000134', 'principal', '1341', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000134', 'Pharmacie Équipée 134', '021000134', '16', 'Alger-Centre')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code, commune = EXCLUDED.commune;
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e134', 'Éditeur 134', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e134@exemple.invalid', 'tests 134');
END $$;
SELECT pg_temp.session('editeur.e134', repeat('e5', 32));

DO $$
DECLARE ee text := repeat('e5', 32); el text := repeat('53', 32); ca text := repeat('a', 61) || '134'; oa uuid := 'aaaaaaaa-0000-0000-0000-000000000134';
        w text; c int; l1 uuid; rel uuid; g1 uuid; g2 uuid; e1 uuid;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_legere_traiter(text,text,uuid,text,text,bigint)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_legere_traiter(text,text,uuid,text,text,bigint)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_poste_legere_traiter(text,text,uuid,text,text,bigint)', 'EXECUTE'), 'API du central seulement';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_legere_passee(uuid)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_legere_passee(uuid)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_legere_passee(uuid)', 'EXECUTE'), 'interne : aucun droit';

    -- ---- Légère reliée à A, trois règlements déclarés par la légère ----
    SELECT y.officine INTO l1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-134-1', true, 'Pharmacie Légère 134',
        '1 rue des Essais', '0550000134', w, c, 'titulaire.l134', 'Titulaire Légère 134', NULL, 'legere134@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    UPDATE legere_service SET ouvert = true WHERE service = 'echanges';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;
    PERFORM pg_temp.session('titulaire.l134', el);
    PERFORM pg_temp.poste(oa);
    SELECT relation_id INTO rel FROM cloud_poste_relation_demander(ca, 'AG-L-134-1');
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel, true) = 'ok', 'relation acceptée';
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'recu', 'especes', 200, NULL) = 'ok', 'règlement 1';
    ASSERT cloud_ecran_titulaire_legere_reglement_declarer(el, pg_temp.code_action(el), l1, oa, 'recu', 'especes', 300, NULL) = 'ok', 'règlement 2';
    SELECT id INTO g1 FROM reglement_legere WHERE legere = l1 AND montant = 200;
    SELECT id INTO g2 FROM reglement_legere WHERE legere = l1 AND montant = 300;
    -- Remise valide de la légère (moins de 30 jours), posée directement
    INSERT INTO echange_legere (legere, confrere, sens, lignes, valeur, etat, origine)
    VALUES (l1, oa, 'donne', '[{"produit": "SPASFON CPR B/30", "quantite": 1}]'::jsonb, 50, 'valide', 'remise') RETURNING id INTO e1;

    -- ---- Avant le passage : inchangé ----
    PERFORM pg_temp.poste(oa);
    ASSERT NOT cloud_legere_passee(l1), 'encore légère';
    ASSERT cloud_poste_legere_traiter(ca, 'reglement', g1, 'confirmer', NULL, 13401) = 'ok', 'confirmé avant le passage';

    -- ---- Passage au logiciel complet ----
    UPDATE officine_legere SET passee_equipee_le = now() WHERE officine_id = l1;
    ASSERT cloud_legere_passee(l1), 'passée';
    ASSERT cloud_poste_legere_traiter(ca, 'reglement', g2, 'confirmer', NULL, 13402) = 'fige', 'à confirmer : gelé après le passage';
    ASSERT cloud_poste_legere_traiter(ca, 'reglement', g2, 'contester', 'Pas reçu', NULL) = 'fige', 'contestation gelée';
    ASSERT (SELECT etat FROM reglement_legere WHERE id = g2) = 'annonce', 'resté à confirmer';
    ASSERT cloud_poste_legere_traiter(ca, 'echange', e1, 'contester', 'Prix faux', NULL) = 'fige', 'remise : contestation gelée';
    ASSERT (SELECT etat FROM echange_legere WHERE id = e1) = 'valide', 'remise inchangée';
    ASSERT cloud_poste_legere_traiter(ca, 'reglement', g1, 'confirmer', NULL, 13401) = 'ok', 'renvoi d''une décision déjà prise : ok';
END $$;

ROLLBACK;
\echo 'Tests du script central 134 : tous réussis (transaction annulée)'
