-- =====================================================================
-- Tests du script 095 (Tracodex Qarib : retrait par code, réponse neutre et compteur des codes faux verrouillé) et de son retour, en transaction
-- ANNULÉE, sur une base où les scripts centraux jusqu'au 095 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/095_patient_retrait_code_neutre_verrou_tests.sql
-- Code valide dans une autre officine : « inconnu » (même réponse qu'un code faux, plus jamais « autre_officine »), compté comme un code faux, distinction
-- au journal de sécurité seulement (sans code ni autre officine) ; verrou par officine pris avant le comptage ; limite de 10 codes faux ; retrait normal
-- inchangé ; droits ; retour arrière (remet le 092) puis aller de nouveau. La concurrence réelle (deux sessions) est essayée à part (voir securite.md).
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE SEQUENCE t095_n;
CREATE SEQUENCE t095_ref;
CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.moi(p_off uuid) RETURNS void LANGUAGE sql AS $$ SELECT set_config('app.officine_id', coalesce(p_off::text, ''), true) $$;
CREATE FUNCTION pg_temp.off(p_n text) RETURNS uuid LANGUAGE sql IMMUTABLE AS $$ SELECT ('b0000000-0000-0000-0000-00000000950' || p_n)::uuid $$;
CREATE FUNCTION pg_temp.cert(p_n text) RETURNS text LANGUAGE sql IMMUTABLE AS $$ SELECT repeat(p_n, 63) || '5' $$;
CREATE FUNCTION pg_temp.adh(p_off uuid, p_commune int, p_wilaya text, p_nom text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO patient_reglage (officine_id, id, sync_epoque, sync_numero, active, delai_retrait_minutes, reserve_boites, accord, charte_version, charte_empreinte, accord_le, modifie_le)
    VALUES (p_off, 1, 1, nextval('t095_n'), true, 1440, 0, true, 1, repeat('a', 64), now(), now());
    INSERT INTO patient_cle (officine_id, cle_id, sync_epoque, sync_numero, cle_publique, version, cree_le)
    VALUES (p_off, substr(replace(p_off::text, '-', ''), 1, 16), 1, nextval('t095_n'), repeat('A', 87), 1, now());
    INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES (p_off, 1, 5, now());
    PERFORM set_config('app.officine_id', '', true);
    INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse)
    SELECT p_off, p_nom, '021000000', p_wilaya, c.nom, c.id, '5 rue d''essai' FROM ref_commune c WHERE c.id = p_commune;
END $$;
CREATE FUNCTION pg_temp.produit(p_off uuid, p_id bigint, p_num text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement) VALUES (p_off, p_id, 1, nextval('t095_n'), p_num);
    PERFORM set_config('app.officine_id', '', true);
END $$;
-- Dossier chez A seulement, jugé conforme, une ligne disponible chez A (produit 200) : une réservation chez A, son code est rendu dans la file du relais
CREATE FUNCTION pg_temp.dossier(p_ps text) RETURNS uuid LANGUAGE plpgsql AS $$
DECLARE d uuid; v_offs uuid[] := ARRAY[pg_temp.off('1')]; s text;
BEGIN
    PERFORM pg_temp.moi(NULL);
    SELECT dossier_id INTO d FROM cloud_patient_ordonnance_recevoir('ref' || nextval('t095_ref'), p_ps, 'Fatima', 'fr', v_offs,
        ARRAY(SELECT substr(replace(y::text, '-', ''), 1, 16) FROM unnest(v_offs) y), ARRAY(SELECT decode(repeat('ab', 220), 'hex') FROM unnest(v_offs)), 1, NULL);
    ASSERT d IS NOT NULL, 'dossier reçu';
    PERFORM pg_temp.moi(pg_temp.off('1'));
    SELECT statut INTO s FROM cloud_poste_patient_juger(pg_temp.cert('a'), d, 'conforme', NULL, 7, false, NULL);
    ASSERT s = 'ok', 'conforme';
    SELECT statut INTO s FROM cloud_poste_patient_designer_lignes(pg_temp.cert('a'), d, '[{"libelle":"Médicament A","quantite":2,"produit_id":200,"disponible":true,"prix":100}]'::jsonb, 7);
    ASSERT s = 'ok', 'lignes désignées';
    PERFORM pg_temp.moi(NULL);
    RETURN d;
END $$;

-- ---- Fixtures : A (officine 1, a le produit 200) et B (officine 2), service ouvert ----
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e951', 'Éditeur 0951', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e951@exemple.invalid', 'tests 095');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('95', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'editeur.e951';
INSERT INTO officine (id, libelle) SELECT pg_temp.off(n), 'Essai 0951 ' || n FROM unnest(ARRAY['1', '2']) n;
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
SELECT pg_temp.cert(x.l), pg_temp.off(x.n), 'principal', '95' || x.n, now() + interval '1 year' FROM (VALUES ('1', 'a'), ('2', 'b')) x(n, l);
DO $$ BEGIN
    PERFORM pg_temp.adh(pg_temp.off('1'), 557, '16', 'Pharmacie 0951 A');
    PERFORM pg_temp.adh(pg_temp.off('2'), 565, '16', 'Pharmacie 0951 B');
    PERFORM pg_temp.produit(pg_temp.off('1'), 200, 'T0950');
END $$;
DO $$ DECLARE e text := repeat('95', 32); s text; BEGIN
    s := pg_temp.code_action(e);
    ASSERT (SELECT version FROM cloud_ecran_patient_charte_publier(e, repeat('a', 30), repeat('b', 30), repeat('c', 30), true, s)) = 1, 'charte';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, s)) = 'ok', 'service ouvert';
END $$;

-- ---- Réponse neutre, compteur, journal ----
DO $$
DECLARE d uuid; c1 text; r1 uuid; x record; i integer; ca text := pg_temp.cert('a'); cb text := pg_temp.cert('b'); cle bigint := hashtextextended('patient_code_faux:' || pg_temp.off('2')::text, 0);
BEGIN
    d := pg_temp.dossier('psNeutre0001');
    SELECT charge ->> 'code' INTO c1 FROM patient_relais_file WHERE dossier_id = d AND type = 'code' AND charge ->> 'officine' = pg_temp.off('1')::text;
    SELECT id INTO r1 FROM patient_reservation WHERE dossier_id = d AND officine_id = pg_temp.off('1');
    ASSERT c1 IS NOT NULL AND r1 IS NOT NULL, 'réservation chez A et son code';

    -- B essaie le code valide de A : « inconnu », exactement comme un code faux
    PERFORM pg_temp.moi(pg_temp.off('2'));
    SELECT * INTO x FROM cloud_poste_patient_retrait_ouvrir(cb, c1);
    ASSERT x.statut = 'inconnu' AND x.reservation_id IS NULL AND x.role IS NULL AND x.prenom IS NULL AND x.expire_le IS NULL AND x.ligne IS NULL
           AND x.produit_id IS NULL AND x.quantite IS NULL AND x.prix IS NULL, 'code d''une autre officine : « inconnu », aucune donnée';
    SELECT * INTO x FROM cloud_poste_patient_retrait_ouvrir(cb, '00000000');
    ASSERT x.statut = 'inconnu' AND x.reservation_id IS NULL AND x.prenom IS NULL, 'code faux : même réponse';
    ASSERT (SELECT count(*) FROM cloud_poste_patient_retrait_ouvrir(cb, c1)) = 1, 'une seule ligne, comme un code faux';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_patient_retrait_ouvrir(cb, c1) WHERE statut = 'autre_officine'), 'le statut « autre_officine » n''existe plus';
    ASSERT (SELECT count(*) FROM patient_code_essai WHERE officine_id = pg_temp.off('2') AND resultat = 'faux') = 4, 'les essais d''une autre officine comptent comme des codes faux (4 essais)';
    ASSERT NOT EXISTS (SELECT 1 FROM patient_code_essai WHERE officine_id = pg_temp.off('1')), 'rien n''est compté contre A';

    -- Verrou par officine tenu jusqu'à la fin de la transaction (pris avant le comptage)
    ASSERT (SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND pid = pg_backend_pid() AND granted AND ((classid::bigint << 32) | objid::bigint) = cle) = 1,
           'verrou consultatif de l''officine B tenu';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_locks WHERE locktype = 'advisory' AND pid = pg_backend_pid()
                       AND ((classid::bigint << 32) | objid::bigint) = hashtextextended('patient_code_faux:' || pg_temp.off('1')::text, 0)), 'aucun verrou pour A (A n''a rien saisi)';

    -- Journal : la distinction est gardée, sans code, sans autre officine, sans patient ; un code faux simple n''y est pas
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'patient_code_autre_officine' AND officine_id = pg_temp.off('2')) = 3, 'journal : 3 essais avec un code valide ailleurs (le code faux simple n''y est pas)';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE detail LIKE '%' || c1 || '%' OR detail LIKE '%' || pg_temp.off('1')::text || '%' OR detail ~* 'psNeutre|Fatima|Médicament'), 'journal : ni code, ni officine A, ni patient';

    -- Limite : 10 codes faux en 15 minutes ; au-delà « limite » même pour le code valide d'une autre officine (aucune information)
    FOR i IN 1..6 LOOP
        ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(cb, lpad(i::text, 8, '0'))) = 'inconnu', 'code faux ' || i;
    END LOOP;
    ASSERT (SELECT count(*) FROM patient_code_essai WHERE officine_id = pg_temp.off('2') AND resultat = 'faux') = 10, '10 codes faux notés';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(cb, c1)) = 'limite' AND (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(cb, '11111111')) = 'limite', 'saisie bloquée après 10 codes faux';
    ASSERT (SELECT count(*) FROM patient_code_essai WHERE officine_id = pg_temp.off('2')) = 10, 'bloqué : plus aucun essai noté';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'patient_codes_faux' AND officine_id = pg_temp.off('2')) = 1, 'alerte « codes faux » une seule fois';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(cb, 'abc')) = 'format', 'code mal formé : « format » (avant tout verrou et tout comptage)';

    -- A retire normalement : rien ne change pour l'officine du code
    PERFORM pg_temp.moi(pg_temp.off('1'));
    SELECT * INTO x FROM cloud_poste_patient_retrait_ouvrir(ca, c1) LIMIT 1;
    ASSERT x.statut = 'ok' AND x.reservation_id = r1 AND x.role = 'principale' AND x.prenom = 'Fatima' AND x.produit_id = 200 AND x.quantite = 2 AND x.prix = 100, 'retrait chez A inchangé';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_consommer(ca, r1, 'ticket-95', 7)) = 'ok', 'encaissement chez A';
    ASSERT (SELECT statut FROM cloud_poste_patient_retrait_ouvrir(ca, c1)) = 'deja_retiree', 'code déjà utilisé : message propre à A';
    PERFORM pg_temp.moi(NULL);
END $$;

-- ---- Droits ----
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_retrait_ouvrir(text, text)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_poste_patient_retrait_ouvrir(text, text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_patient_retrait_ouvrir(text, text)', 'EXECUTE'), 'droits du 095';
    ASSERT (SELECT prosecdef FROM pg_proc WHERE oid = 'public.cloud_poste_patient_retrait_ouvrir(text,text)'::regprocedure), 'SECURITY DEFINER conservé';
    ASSERT (SELECT 'search_path=public, pg_temp' = ANY (proconfig) FROM pg_proc WHERE oid = 'public.cloud_poste_patient_retrait_ouvrir(text,text)'::regprocedure), 'search_path fixé';
END $$;

-- ---- Retour arrière du 095 (remet le 092) puis aller de nouveau ----
\ir ../retour/095_patient_retrait_code_neutre_verrou_retour.sql
\ir ../retour/095_patient_retrait_code_neutre_verrou_retour.sql
DO $$ BEGIN
    ASSERT (SELECT prosrc LIKE '%''autre_officine''%' AND prosrc NOT LIKE '%advisory%' FROM pg_proc WHERE oid = 'public.cloud_poste_patient_retrait_ouvrir(text,text)'::regprocedure), 'retour : fonction du 092 remise';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_retrait_ouvrir(text, text)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_poste_patient_retrait_ouvrir(text, text)', 'EXECUTE'), 'retour : droits gardés';
    ASSERT to_regprocedure('public.cloud_poste_patient_retrait_consommer(text,uuid,text,bigint)') IS NOT NULL, 'retour : le reste du 092 est intact';
END $$;
\ir ../095_patient_retrait_code_neutre_verrou.sql
\ir ../095_patient_retrait_code_neutre_verrou.sql
DO $$ BEGIN
    ASSERT (SELECT prosrc LIKE '%pg_advisory_xact_lock%' AND prosrc NOT LIKE '%''autre_officine''%' FROM pg_proc WHERE oid = 'public.cloud_poste_patient_retrait_ouvrir(text,text)'::regprocedure), 'aller de nouveau : fonction du 095';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_patient_retrait_ouvrir(text, text)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_poste_patient_retrait_ouvrir(text, text)', 'EXECUTE'), 'aller de nouveau : droits';
END $$;

\echo 'Tests 095 : tous réussis (transaction annulée)'
ROLLBACK;
