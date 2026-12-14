-- =====================================================================
-- Tests du script central 137 (Tracodex Qarib conforme : aucun prix, psychotropes exclus) et de son retour, en transaction ANNULÉE, sur une base
-- où les scripts centraux jusqu'au 137 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/137_qarib_sans_prix_psychotropes_exclus_tests.sql
-- Retour ×2 puis aller ×2 ; désignation des lignes : membre « prix » refusé, ligne mise de côté sans prix ; prix jamais changé ensuite ; vue du relais,
-- résumé du dossier et réservations de l'officine sans prix ; psychotrope reconnu par sa classe seule (ordonnance entière refusée) ; droits.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

SET client_min_messages = warning;
\ir ../retour/137_qarib_sans_prix_psychotropes_exclus_retour.sql
\ir ../retour/137_qarib_sans_prix_psychotropes_exclus_retour.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_patient_reservation_ligne_sans_prix()') IS NULL, 'retour : déclencheur retiré';
    ASSERT pg_get_functiondef('public.cloud_patient_relais_vue(uuid)'::regprocedure) LIKE '%''prix''%', 'retour : vue avec prix (096)';
    ASSERT pg_get_functiondef('public.cloud_poste_patient_designer_lignes(text,uuid,jsonb,bigint)'::regprocedure) NOT LIKE '%Script 137%', 'retour : définition du 091';
END $$;
SET client_min_messages = warning;
\ir ../137_qarib_sans_prix_psychotropes_exclus.sql
\ir ../137_qarib_sans_prix_psychotropes_exclus.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT (SELECT NOT attnotnull FROM pg_attribute WHERE attrelid = 'patient_reservation_ligne'::regclass AND attname = 'prix_annonce'), 'prix facultatif';
    ASSERT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'trg_patient_reservation_ligne_sans_prix' AND tgrelid = 'patient_reservation_ligne'::regclass), 'déclencheur posé';
    ASSERT pg_get_functiondef('public.cloud_patient_relais_vue(uuid)'::regprocedure) NOT LIKE '%''prix''%', 'vue sans prix';
    ASSERT pg_get_functiondef('public.cloud_patient_dossier_resume(uuid)'::regprocedure) NOT LIKE '%''prix''%', 'résumé sans prix';
    ASSERT pg_get_functiondef('public.cloud_poste_patient_designer_lignes(text,uuid,jsonb,bigint)'::regprocedure) NOT LIKE '%''prix''%', 'désignation sans prix';
    ASSERT pg_get_functiondef('public.cloud_poste_patient_complement_repondre(text,bigint,boolean,text,jsonb,bigint)'::regprocedure) NOT LIKE '%''prix''%', 'complément sans prix';
    ASSERT pg_get_functiondef('public.cloud_poste_patient_retrait_ouvrir(text,text)'::regprocedure) NOT LIKE '%l.prix_annonce%', 'retrait sans prix';
    ASSERT pg_get_functiondef('public.cloud_poste_patient_reservations(text,uuid)'::regprocedure) NOT LIKE '%l.prix_annonce%', 'réservations sans prix';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_designer_lignes(text,uuid,jsonb,bigint)', 'EXECUTE')
       AND has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_reservations(text,uuid)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_poste_patient_designer_lignes(text,uuid,jsonb,bigint)', 'EXECUTE'), 'droits gardés';
END $$;

-- ---- Fixtures (même forme que les tests du 096) : officine A (produits 200 libre, 201 classé psychotrope sans liste), service ouvert ----
CREATE SEQUENCE t137_n;
CREATE SEQUENCE t137_ref;
CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.moi(p_off uuid) RETURNS void LANGUAGE sql AS $$ SELECT set_config('app.officine_id', coalesce(p_off::text, ''), true) $$;
CREATE FUNCTION pg_temp.off() RETURNS uuid LANGUAGE sql IMMUTABLE AS $$ SELECT 'b0000000-0000-0000-0000-000000013701'::uuid $$;
CREATE FUNCTION pg_temp.cert() RETURNS text LANGUAGE sql IMMUTABLE AS $$ SELECT repeat('d', 63) || '7' $$;
INSERT INTO officine (id, libelle) VALUES (pg_temp.off(), 'Essai 137');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance) VALUES (pg_temp.cert(), pg_temp.off(), 'principal', '1371', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e137', 'Éditeur 137', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e137@exemple.invalid', 'tests 137');
    PERFORM set_config('app.officine_id', pg_temp.off()::text, true);
    INSERT INTO patient_reglage (officine_id, id, sync_epoque, sync_numero, active, delai_retrait_minutes, reserve_boites, accord, charte_version, charte_empreinte, accord_le, modifie_le)
    VALUES (pg_temp.off(), 1, 1, nextval('t137_n'), true, 1440, 0, true, 1, repeat('a', 64), now(), now());
    INSERT INTO patient_cle (officine_id, cle_id, sync_epoque, sync_numero, cle_publique, version, cree_le)
    VALUES (pg_temp.off(), substr(replace(pg_temp.off()::text, '-', ''), 1, 16), 1, nextval('t137_n'), repeat('A', 87), 1, now());
    INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES (pg_temp.off(), 1, 5, now());
    INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement, classe) VALUES (pg_temp.off(), 200, 1, nextval('t137_n'), 'T1370', 'libre');
    INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement, classe) VALUES (pg_temp.off(), 201, 1, nextval('t137_n'), 'T1371', 'psychotrope');
    PERFORM set_config('app.officine_id', '', true);
    INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse)
    SELECT pg_temp.off(), 'Pharmacie 137', '021000000', '16', c.nom, c.id, '5 rue d''essai' FROM ref_commune c WHERE c.id = 557;
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('37', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'editeur.e137';
DO $$ DECLARE e text := repeat('37', 32); s text; BEGIN
    IF NOT EXISTS (SELECT 1 FROM patient_charte) THEN
        s := pg_temp.code_action(e);
        ASSERT (SELECT version FROM cloud_ecran_patient_charte_publier(e, repeat('a', 30), repeat('b', 30), repeat('c', 30), true, s)) = 1, 'charte';
    END IF;
    IF NOT cloud_patient_ouvert() THEN
        s := pg_temp.code_action(e);
        ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, s)) = 'ok', 'service ouvert';
    END IF;
END $$;
CREATE FUNCTION pg_temp.conforme(p_ps text) RETURNS uuid LANGUAGE plpgsql AS $$
DECLARE d uuid; v_offs uuid[] := ARRAY[pg_temp.off()]; s text;
BEGIN
    PERFORM pg_temp.moi(NULL);
    SELECT dossier_id INTO d FROM cloud_patient_ordonnance_recevoir('ref137-' || nextval('t137_ref'), p_ps, 'Fatima', 'fr', v_offs,
        ARRAY(SELECT substr(replace(y::text, '-', ''), 1, 16) FROM unnest(v_offs) y), ARRAY(SELECT decode(repeat('ab', 220), 'hex') FROM unnest(v_offs)), 1, NULL);
    ASSERT d IS NOT NULL, 'dossier reçu';
    PERFORM pg_temp.moi(pg_temp.off());
    SELECT statut INTO s FROM cloud_poste_patient_juger(pg_temp.cert(), d, 'conforme', NULL, 7, false, NULL);
    ASSERT s = 'ok', 'conforme';
    RETURN d;
END $$;

-- ---- Aucun prix : refusé à l'entrée, jamais enregistré, jamais rendu ----
DO $$
DECLARE d uuid; s text; r uuid; v jsonb; x record;
BEGIN
    d := pg_temp.conforme('ps137Prix0001');
    SELECT statut INTO s FROM cloud_poste_patient_designer_lignes(pg_temp.cert(), d, '[{"libelle":"Médicament A","quantite":2,"produit_id":200,"disponible":true,"prix":100}]'::jsonb, 7);
    ASSERT s = 'format', 'un membre « prix » est refusé';
    SELECT statut INTO s FROM cloud_poste_patient_designer_lignes(pg_temp.cert(), d, '[{"libelle":"Médicament A","quantite":2,"produit_id":200,"disponible":true}]'::jsonb, 7);
    ASSERT s = 'ok', 'lignes sans prix acceptées';
    SELECT id INTO r FROM patient_reservation WHERE dossier_id = d;
    ASSERT r IS NOT NULL AND (SELECT prix_annonce FROM patient_reservation_ligne WHERE reservation_id = r) IS NULL, 'ligne mise de côté sans prix';
    UPDATE patient_reservation_ligne SET prix_annonce = 5 WHERE reservation_id = r;
    ASSERT (SELECT prix_annonce FROM patient_reservation_ligne WHERE reservation_id = r) IS NULL, 'le prix ne change jamais ensuite';
    INSERT INTO patient_reservation_ligne (reservation_id, ligne, produit_id, cle, quantite, prix_annonce) VALUES (r, 9, 200, 'N:T1370', 1, 42);
    ASSERT (SELECT prix_annonce FROM patient_reservation_ligne WHERE reservation_id = r AND ligne = 9) IS NULL, 'insertion directe : prix vidé';
    DELETE FROM patient_reservation_ligne WHERE reservation_id = r AND ligne = 9;
    v := cloud_patient_relais_vue(d);
    ASSERT jsonb_array_length(v -> 'reservations') = 1 AND NOT ((v -> 'reservations' -> 0 -> 'lignes' -> 0) ? 'prix'), 'vue du relais sans prix';
    ASSERT (v -> 'reservations' -> 0 -> 'lignes' -> 0 ->> 'quantite')::int = 2, 'vue : quantité gardée';
    v := cloud_patient_dossier_resume(d);
    ASSERT NOT ((v -> 'reservations' -> 0 -> 'lignes' -> 0) ? 'prix'), 'résumé sans prix';
    PERFORM pg_temp.moi(pg_temp.off());
    SELECT count(*) AS n, count(prix) AS avec_prix, min(quantite) AS qte INTO x FROM cloud_poste_patient_reservations(pg_temp.cert(), d) WHERE statut = 'ok';
    ASSERT x.n = 1 AND x.avec_prix = 0 AND x.qte = 2, 'réservations de l''officine : colonne prix toujours vide';
    PERFORM pg_temp.moi(NULL);
END $$;

-- ---- Psychotrope reconnu par sa classe seule : ordonnance entière refusée, aucune mise de côté ----
DO $$
DECLARE d uuid; s text;
BEGIN
    d := pg_temp.conforme('ps137Psy00001');
    SELECT statut INTO s FROM cloud_poste_patient_designer_lignes(pg_temp.cert(), d,
        '[{"libelle":"Médicament A","quantite":1,"produit_id":200,"disponible":true},{"libelle":"Psychotrope","quantite":1,"produit_id":201,"disponible":true}]'::jsonb, 7);
    ASSERT s = 'psychotrope', 'classe psychotrope sans liste : refus';
    ASSERT (SELECT etat FROM patient_dossier WHERE id = d) = 'refuse_psychotrope', 'dossier refusé en entier';
    ASSERT NOT EXISTS (SELECT 1 FROM patient_reservation WHERE dossier_id = d), 'aucune mise de côté';
    PERFORM pg_temp.moi(NULL);
END $$;

ROLLBACK;
\echo 'Tests du script central 137 : tous réussis (transaction annulée)'
