-- =====================================================================
-- Tests du script central 136 (restes de la relecture du 2026-12-13) et de son retour, en transaction ANNULÉE, sur une base où les
-- scripts centraux jusqu'au 136 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/136_restes_relecture_annulation_legere_page_stock_groupe_tests.sql
-- Retour ×2 (définitions du 124 et du 130 rendues), aller ×2, rejeu du 124 et du 130 après le 136 (gardes) ; droits ;
-- annulation par le poste d'un règlement « à confirmer » : retirée avant le passage de la légère, « fige » après ;
-- liste du stock du groupe : page au-delà de la fin « vide » avec le vrai total, 0 seulement sans aucun produit.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

SET client_min_messages = warning;
\ir ../retour/136_restes_relecture_annulation_legere_page_stock_groupe_retour.sql
\ir ../retour/136_restes_relecture_annulation_legere_page_stock_groupe_retour.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT pg_get_functiondef('public.cloud_poste_legere_reglement_annoncer(text,uuid,bigint,text,text,numeric,text,bigint)'::regprocedure) NOT LIKE '%Script 136%', 'retour : définition du 124';
    ASSERT pg_get_functiondef('public.cloud_poste_reseau_groupe_stock(text,uuid,text,integer,integer)'::regprocedure) NOT LIKE '%Script 136%', 'retour : définition du 130';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_legere_reglement_annoncer(text,uuid,bigint,text,text,numeric,text,bigint)', 'EXECUTE'), 'retour : droit gardé';
END $$;
SET client_min_messages = warning;
\ir ../136_restes_relecture_annulation_legere_page_stock_groupe.sql
\ir ../136_restes_relecture_annulation_legere_page_stock_groupe.sql
-- Rejeu du 124 et du 130 après le 136 : les définitions du 136 restent
\ir ../124_reglements_officine_legere.sql
\ir ../130_stock_reseau_groupe_et_majorite.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT pg_get_functiondef('public.cloud_poste_legere_reglement_annoncer(text,uuid,bigint,text,text,numeric,text,bigint)'::regprocedure) LIKE '%Script 136%', 'garde du 124';
    ASSERT pg_get_functiondef('public.cloud_poste_reseau_groupe_stock(text,uuid,text,integer,integer)'::regprocedure) LIKE '%Script 136%', 'garde du 130';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_legere_reglement_annoncer(text,uuid,bigint,text,text,numeric,text,bigint)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_legere_reglement_annoncer(text,uuid,bigint,text,text,numeric,text,bigint)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_poste_legere_reglement_annoncer(text,uuid,bigint,text,text,numeric,text,bigint)', 'EXECUTE'), 'annonce : API seulement';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_groupe_stock(text,uuid,text,integer,integer)', 'EXECUTE')
       AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_reseau_groupe_stock(text,uuid,text,integer,integer)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_poste_reseau_groupe_stock(text,uuid,text,integer,integer)', 'EXECUTE'), 'liste : API seulement';
END $$;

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

-- ---- 1. Annulation par le poste d'un règlement « à confirmer » ----
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000136', 'Essai 136 A');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 61) || '136', 'aaaaaaaa-0000-0000-0000-000000000136', 'principal', '1361', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
VALUES ('aaaaaaaa-0000-0000-0000-000000000136', 'Pharmacie Équipée 136', '021000136', '16', 'Alger-Centre')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, telephone = EXCLUDED.telephone, wilaya_code = EXCLUDED.wilaya_code, commune = EXCLUDED.commune;
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e136', 'Éditeur 136', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e136@exemple.invalid', 'tests 136');
END $$;
SELECT pg_temp.session('editeur.e136', repeat('e6', 32));

DO $$
DECLARE ee text := repeat('e6', 32); el text := repeat('63', 32); ca text := repeat('a', 61) || '136'; oa uuid := 'aaaaaaaa-0000-0000-0000-000000000136';
        w text; c int; l1 uuid; rel uuid; s text; g1 uuid; g2 uuid;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;
    SELECT y.officine INTO l1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-136-1', true, 'Pharmacie Légère 136',
        '1 rue des Essais', '0550000136', w, c, 'titulaire.l136', 'Titulaire Légère 136', NULL, 'legere136@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    UPDATE legere_service SET ouvert = true WHERE service = 'echanges';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;
    PERFORM pg_temp.session('titulaire.l136', el);
    PERFORM pg_temp.poste(oa);
    SELECT relation_id INTO rel FROM cloud_poste_relation_demander(ca, 'AG-L-136-1');
    ASSERT cloud_ecran_titulaire_legere_relation_repondre(el, pg_temp.code_action(el), l1, rel, true) = 'ok', 'relation acceptée';
    PERFORM pg_temp.poste(oa);
    -- Deux règlements annoncés par le poste, « à confirmer » par la légère
    SELECT x.statut, x.id INTO s, g1 FROM cloud_poste_legere_reglement_annoncer(ca, l1, 13601, 'verse', 'especes', 100, NULL, NULL) x;
    ASSERT s = 'ok', 'annonce 1';
    SELECT x.statut, x.id INTO s, g2 FROM cloud_poste_legere_reglement_annoncer(ca, l1, 13602, 'verse', 'especes', 250, NULL, NULL) x;
    ASSERT s = 'ok', 'annonce 2';
    -- Avant le passage : l'annulation du poste retire le règlement sans réponse (inchangé)
    SELECT x.statut INTO s FROM cloud_poste_legere_reglement_annoncer(ca, l1, 13603, 'recu', 'especes', 100, NULL, 13601) x;
    ASSERT s = 'annule' AND (SELECT etat FROM reglement_legere WHERE id = g1) = 'annule', 'annulé avant le passage';
    -- Passage au logiciel complet : l'annulation ne touche plus le règlement « à confirmer »
    UPDATE officine_legere SET passee_equipee_le = now() WHERE officine_id = l1;
    SELECT x.statut INTO s FROM cloud_poste_legere_reglement_annoncer(ca, l1, 13604, 'recu', 'especes', 250, NULL, 13602) x;
    ASSERT s = 'fige', format('gelé après le passage (%s)', s);
    ASSERT (SELECT etat FROM reglement_legere WHERE id = g2) = 'annonce', 'resté à confirmer (historique repris inchangé)';
    ASSERT NOT EXISTS (SELECT 1 FROM reglement_legere WHERE confrere = oa AND poste_ref = 13604), 'aucun mouvement inverse créé';
    -- Renvoi d'une annonce déjà connue : même réponse qu'avant
    SELECT x.statut INTO s FROM cloud_poste_legere_reglement_annoncer(ca, l1, 13602, 'verse', 'especes', 250, NULL, NULL) x;
    ASSERT s = 'ok', 'renvoi idempotent';
END $$;

-- ---- 2. Liste du stock du groupe : page au-delà de la fin ----
INSERT INTO officine (id, libelle) SELECT ('a0000000-0000-0000-0000-00000000136' || x)::uuid, 'Essai 136 ' || x FROM unnest(ARRAY['1', '2']) x;
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('d', 63) || '1', 'a0000000-0000-0000-0000-000000001361', 'principal', '13611', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t136', 'Titulaire 136', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't136@exemple.invalid', 'tests 136');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par) SELECT c.id, o.id, 'tests 136' FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t136' AND o.id IN ('a0000000-0000-0000-0000-000000001361', 'a0000000-0000-0000-0000-000000001362');
INSERT INTO reseau_groupe_confirmation (officine_id) VALUES ('a0000000-0000-0000-0000-000000001361'), ('a0000000-0000-0000-0000-000000001362');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
SELECT ('a0000000-0000-0000-0000-00000000136' || x)::uuid, 'Pharmacie 136-' || x, '02101360' || x, '16', 'Kouba' FROM unnest(ARRAY['1', '2']) x
ON CONFLICT (officine_id) DO NOTHING;
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour, voir_tout_stock)
VALUES ('a0000000-0000-0000-0000-000000001362', 'groupe', true, 'quantite', false, false, NULL, 0, NULL, true)
ON CONFLICT (officine_id, cercle) DO UPDATE SET actif = true, niveau = 'quantite', exclure_psychotropes = false, exclure_sensibles = false,
    reserve_boites = 0, voir_tout_stock = true;
DELETE FROM reseau_disponibilite WHERE officine_id = 'a0000000-0000-0000-0000-000000001362';
INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible, peremption_proche)
SELECT 'a0000000-0000-0000-0000-000000001362', 'N:T136-' || i, 5, 2, false, false, NULL FROM generate_series(1, 7) i;

DO $$
DECLARE c text := repeat('d', 63) || '1'; b uuid := 'a0000000-0000-0000-0000-000000001362'; s text; n bigint;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000001361', true);
    SELECT max(x.statut), max(x.total), count(*) INTO s, n FROM cloud_poste_reseau_groupe_stock(c, b, NULL, 2, 5) x;
    ASSERT s = 'ok' AND n = 7, format('page 2 de 5 : 2 lignes, total 7 (%s, %s)', s, n);
    SELECT string_agg(x.statut, ','), max(x.total) INTO s, n FROM cloud_poste_reseau_groupe_stock(c, b, NULL, 3, 5) x;
    ASSERT s = 'vide' AND n = 7, format('page au-delà de la fin : vide, vrai total 7 (%s, %s)', s, n);
    SELECT string_agg(x.statut, ','), max(x.total) INTO s, n FROM cloud_poste_reseau_groupe_stock(c, b, 'inconnu', 1, 5) x;
    ASSERT s = 'vide' AND n = 0, 'aucun produit pour ce filtre : total 0';
    -- Réserve qui cache tout : total 0
    UPDATE reseau_cercle SET reserve_boites = 5 WHERE officine_id = b AND cercle = 'groupe';
    SELECT string_agg(x.statut, ','), max(x.total) INTO s, n FROM cloud_poste_reseau_groupe_stock(c, b, NULL, 2, 5) x;
    ASSERT s = 'vide' AND n = 0, format('stock utilisable nul : total 0 (%s, %s)', s, n);
    ASSERT (SELECT count(*) FROM reseau_groupe_stock_vue WHERE officine_consultee = b) = 4, 'chaque page vue notée';
END $$;

ROLLBACK;
\echo 'Tests du script central 136 : tous réussis (transaction annulée)'
