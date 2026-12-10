-- =====================================================================
-- Tests du script 116 (mise à niveau d'une officine légère vers la version équipée) et de son retour, en transaction ANNULÉE, sur une base
-- où les scripts centraux jusqu'au 116 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/116_version_legere_mise_a_niveau_tests.sql
-- Droits ; préparation (refus, fenêtre de 30 jours, un seul code valable) ; verrous (type, certificat, rattachement) ; activation refusée
-- (autre identifiant, sans préparation, préparation échue ou annulée) ; activation acceptée SUR PLACE (même officine, données gardées,
-- interrupteurs fermés, demande de démonstration close) ; activation ordinaire d'une officine équipée inchangée (renommage) ; retour.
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
CREATE FUNCTION pg_temp.refuse(p_sql text) RETURNS boolean LANGUAGE plpgsql AS $$
BEGIN
    EXECUTE p_sql;
    RETURN false;
EXCEPTION WHEN insufficient_privilege THEN
    RETURN true;
END $$;
CREATE FUNCTION pg_temp.h(p text) RETURNS text LANGUAGE sql AS $$ SELECT encode(sha256(convert_to(p, 'UTF8')), 'hex') $$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e116', 'Éditeur 116', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e116@exemple.invalid', 'tests 116');
END $$;
SELECT pg_temp.session('editeur.e116', repeat('e6', 32));

DO $$
DECLARE ee text := repeat('e6', 32); el text := repeat('61', 32); w text; c int; off1 uuid; off2 uuid; off3 uuid; x record; n int; fn text;
        autre uuid := gen_random_uuid(); fin1 timestamptz; eq uuid := gen_random_uuid(); eq2 uuid := gen_random_uuid();
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_legere_mise_a_niveau(text,uuid)', 'cloud_ecran_legere_mise_a_niveau_preparer(text,text,uuid,text,text)',
                              'cloud_ecran_legere_mise_a_niveau_annuler(text,text,uuid,text)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_legere_mise_a_niveau_ouverte(uuid)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_legere_mise_a_niveau_ouverte(uuid)', 'EXECUTE'), 'contrôle interne : aucun droit';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_activer(text,uuid,text,text,timestamptz)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_activer(text,uuid,text,text,timestamptz)', 'EXECUTE'), 'activation : API seule (inchangé)';

    -- Trois officines légères
    SELECT y.officine INTO off1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-116-1', true, 'Pharmacie Légère 116',
        '1 rue des Essais', '0550000161', w, c, 'titulaire.l116', 'Titulaire Légère', NULL, 'legere116@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    SELECT y.officine INTO off2 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-116-2', true, 'Pharmacie Légère 116 bis',
        '2 rue des Essais', '0550000162', w, c, 'titulaire.m116', 'Titulaire Légère bis', NULL, 'legere116b@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    SELECT y.officine INTO off3 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-116-3', true, 'Pharmacie Légère 116 ter',
        '3 rue des Essais', '0550000163', w, c, 'titulaire.n116', 'Titulaire Légère ter', NULL, 'legere116c@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    ASSERT off1 IS NOT NULL AND off2 IS NOT NULL AND off3 IS NOT NULL, 'officines légères créées';
    PERFORM pg_temp.session('titulaire.l116', el);
    -- Données rattachées à off1 : interrupteur ouvert, demande de démonstration ouverte
    UPDATE legere_service SET ouvert = true WHERE service = 'reseaux';
    INSERT INTO legere_service_officine (officine_id, service, ouvert) VALUES (off1, 'reseaux', true)
        ON CONFLICT (officine_id, service) DO UPDATE SET ouvert = true;
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, pg_temp.code_action(el), off1, 'matin', NULL) = 'ok', 'demande de démonstration ouverte';

    -- ---- Verrous sans préparation ----
    ASSERT pg_temp.refuse(format('UPDATE officine SET type = %L WHERE id = %L', 'equipee', off1)), 'type figé sans préparation';
    PERFORM set_config('tracodex.mise_a_niveau', off1::text, true);
    ASSERT pg_temp.refuse(format('UPDATE officine SET type = %L WHERE id = %L', 'equipee', off1)), 'marque seule, sans préparation : refusé';
    PERFORM set_config('tracodex.mise_a_niveau', '', true);
    ASSERT pg_temp.refuse(format('INSERT INTO code_activation (empreinte_code, officine_id, serveur, expire_le) VALUES (%L, %L, %L, now() + interval ''1 day'')',
        pg_temp.h('direct'), off1, 'principal')), 'code d''activation refusé sans préparation';
    SELECT * INTO x FROM cloud_ecran_legere_mise_a_niveau(ee, off1);
    ASSERT x.etat = 'aucune' AND x.codes_en_attente = 0, 'état initial';

    -- ---- Préparation : refus ----
    ASSERT (SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), gen_random_uuid(), 'installation prévue', pg_temp.h('a0'))) = 'inconnue', 'inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), off1, '', pg_temp.h('a0'))) = 'motif', 'motif';
    ASSERT (SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, repeat('f', 64), off1, 'installation prévue', pg_temp.h('a0'))) <> 'ok', 'code faux';
    ASSERT (SELECT y FROM cloud_ecran_legere_etat(ee, pg_temp.code_action(ee), off2, 'suspendue', 'retard de paiement') y) = 'ok', 'off2 suspendue';
    ASSERT (SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), off2, 'installation prévue', pg_temp.h('a0'))) = 'pas_active', 'suspendue : refus';
    ASSERT NOT EXISTS (SELECT 1 FROM code_activation WHERE officine_id IN (off1, off2)), 'aucun code émis par un refus';

    -- ---- Préparation acceptée : 30 jours, un code ; réémission sans prolonger, ancien code expiré ----
    SELECT * INTO x FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), off1, 'installation prévue le 20', pg_temp.h('a1'));
    ASSERT x.statut = 'ok' AND x.jusqu_au BETWEEN now() + interval '29 days 23 hours' AND now() + interval '30 days 1 minute'
           AND x.code_expire_le BETWEEN now() + interval '23 hours' AND now() + interval '24 hours 1 minute', 'préparée : 30 jours, code 24 h';
    fin1 := x.jusqu_au;
    SELECT * INTO x FROM cloud_ecran_legere_mise_a_niveau(ee, off1);
    ASSERT x.etat = 'en_cours' AND x.codes_en_attente = 1 AND x.prepare_par = 'editeur.e116', 'en cours, un code';
    ASSERT (SELECT etat FROM officine_legere WHERE officine_id = off1) = 'active' AND cloud_legere_service_ouvert(off1, 'reseaux'), 'M2 : services légers ouverts pendant la préparation';
    SELECT * INTO x FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), off1, 'code perdu, nouveau code', pg_temp.h('a2'));
    ASSERT x.statut = 'ok' AND x.jusqu_au = fin1, 'réémission : fenêtre inchangée';
    ASSERT (SELECT count(*) FROM code_activation WHERE officine_id = off1 AND utilise_le IS NULL AND expire_le > now()) = 1, 'un seul code valable';
    ASSERT pg_temp.refuse(format('INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance) VALUES (%L, %L, %L, %L, now() + interval ''1 year'')',
        pg_temp.h('cert-direct'), off1, 'principal', 'S1')), 'certificat direct refusé tant que légère';
    ASSERT pg_temp.refuse(format('UPDATE officine SET type = %L WHERE id = %L', 'equipee', off1)), 'type : UPDATE direct refusé même préparé (marque absente)';
    -- Audit après code : pendant la fenêtre, aucun code hors « Préparer » (écran générique « nouveau code », 2e serveur, insertion directe)
    ASSERT pg_temp.refuse(format('INSERT INTO code_activation (empreinte_code, officine_id, serveur, expire_le) VALUES (%L, %L, %L, now() + interval ''1 day'')',
        pg_temp.h('direct-fenetre'), off1, 'principal')), 'code direct refusé même pendant la fenêtre';
    PERFORM set_config('tracodex.mise_a_niveau_code', off1::text, true);
    ASSERT pg_temp.refuse(format('INSERT INTO code_activation (empreinte_code, officine_id, serveur, expire_le) VALUES (%L, %L, %L, now() + interval ''1 day'')',
        pg_temp.h('second'), off1, 'second')), 'jamais de code pour le 2e serveur';
    PERFORM set_config('tracodex.mise_a_niveau_code', '', true);
    ASSERT cloud_ecran_ouvrir(ee, off1), 'fiche de l''officine ouverte par l''éditeur';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_nouveau_code_activation(%L, %L, %L, %L, %L, %L)', ee, pg_temp.code_action(ee), 'essai écran générique',
        'Pharmacie Légère 116', 'principal', pg_temp.h('generique'))), 'écran générique « nouveau code » refusé pour une officine légère';

    -- ---- Activation refusée ----
    ASSERT NOT cloud_activer(pg_temp.h('a1'), off1, pg_temp.h('cert-0'), 'S0', now() + interval '1 year'), 'ancien code expiré';
    ASSERT NOT cloud_activer(pg_temp.h('a2'), autre, pg_temp.h('cert-1'), 'S1', now() + interval '1 year'), 'autre identifiant : refusé';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = off1 AND j.evenement = 'legere_mise_a_niveau_refusee'), 'refus journalisé';
    ASSERT (SELECT type FROM officine WHERE id = off1) = 'legere' AND NOT EXISTS (SELECT 1 FROM officine WHERE id = autre), 'rien changé, aucun renommage';

    -- ---- Activation acceptée, sur place ----
    ASSERT cloud_activer(pg_temp.h('a2'), off1, pg_temp.h('cert-2'), 'S2', now() + interval '1 year'), 'activation de mise à niveau';
    ASSERT (SELECT type FROM officine WHERE id = off1) = 'equipee', 'officine passée équipée';
    ASSERT EXISTS (SELECT 1 FROM certificat WHERE officine_id = off1 AND empreinte = pg_temp.h('cert-2')), 'certificat émis pour la même officine';
    SELECT * INTO x FROM officine_legere WHERE officine_id = off1;
    ASSERT x.passee_equipee_le IS NOT NULL AND x.mise_a_niveau_jusqu_au IS NULL AND x.nom = 'Pharmacie Légère 116', 'fiche légère gardée, passage noté';
    ASSERT NOT EXISTS (SELECT 1 FROM legere_service_officine WHERE officine_id = off1 AND ouvert), 'interrupteurs légers fermés';
    ASSERT NOT cloud_legere_service_ouvert(off1, 'reseaux') AND NOT cloud_legere_existe(off1), 'plus une officine légère';
    ASSERT (SELECT etat FROM legere_passage_demande WHERE officine_id = off1) = 'traitee', 'demande de démonstration close';
    ASSERT EXISTS (SELECT 1 FROM compte_officine co JOIN compte_distant cd ON cd.id = co.compte_id WHERE co.officine_id = off1 AND cd.identifiant = 'titulaire.l116'
                   AND co.retire_le IS NULL), 'compte du titulaire gardé';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = off1 AND j.evenement = 'legere_passee_equipee'), 'passage journalisé';
    SELECT * INTO x FROM cloud_ecran_legere_mise_a_niveau(ee, off1);
    ASSERT x.etat = 'faite' AND x.passee_equipee_le IS NOT NULL, 'état : faite';
    ASSERT (SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), off1, 'encore une fois', pg_temp.h('a3'))) = 'pas_active', 'déjà équipée';
    ASSERT pg_temp.refuse(format('UPDATE officine SET type = %L WHERE id = %L', 'legere', off1)), 'jamais de retour à la version légère';

    -- ---- Annulation, puis préparation échue ----
    ASSERT cloud_ecran_legere_mise_a_niveau_annuler(ee, pg_temp.code_action(ee), off3, 'rien') = 'aucune', 'rien à annuler';
    ASSERT (SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), off3, 'installation prévue', pg_temp.h('b1'))) = 'ok', 'off3 préparée';
    ASSERT cloud_ecran_legere_mise_a_niveau_annuler(ee, pg_temp.code_action(ee), off3, '') = 'motif', 'annulation : motif';
    ASSERT cloud_ecran_legere_mise_a_niveau_annuler(ee, pg_temp.code_action(ee), off3, 'le pharmacien renonce') = 'ok', 'annulée';
    ASSERT NOT cloud_activer(pg_temp.h('b1'), off3, pg_temp.h('cert-3'), 'S3', now() + interval '1 year'), 'code expiré par l''annulation';
    ASSERT (SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer(ee, pg_temp.code_action(ee), off3, 'nouvelle date', pg_temp.h('b2'))) = 'ok', 'préparée de nouveau';
    UPDATE officine_legere SET mise_a_niveau_jusqu_au = now() - interval '1 minute' WHERE officine_id = off3;
    ASSERT NOT cloud_activer(pg_temp.h('b2'), off3, pg_temp.h('cert-4'), 'S4', now() + interval '1 year'), 'M3 : fenêtre échue, activation refusée';
    ASSERT (SELECT type FROM officine WHERE id = off3) = 'legere', 'reste légère';
    SELECT * INTO x FROM cloud_ecran_legere_mise_a_niveau(ee, off3);
    ASSERT x.etat = 'echue_ou_annulee', 'état : échue';

    -- ---- Activation ordinaire d'une officine équipée : inchangée (renommage vers l'identifiant du poste) ----
    INSERT INTO officine (id, libelle) VALUES (eq, 'Pharmacie Équipée 116');
    INSERT INTO code_activation (empreinte_code, officine_id, serveur, expire_le) VALUES (pg_temp.h('e1'), eq, 'principal', now() + interval '1 day');
    ASSERT cloud_activer(pg_temp.h('e1'), eq2, pg_temp.h('cert-e'), 'SE', now() + interval '1 year'), 'activation ordinaire';
    ASSERT EXISTS (SELECT 1 FROM officine WHERE id = eq2 AND type = 'equipee') AND NOT EXISTS (SELECT 1 FROM officine WHERE id = eq), 'renommage inchangé';
END $$;

-- ---- Retour refusé tant qu'une mise à niveau est faite (erreur attendue ci-dessous) ----
\set ON_ERROR_STOP 0
SAVEPOINT avant_retour_refuse;
\ir ../retour/116_version_legere_mise_a_niveau_retour.sql
ROLLBACK TO SAVEPOINT avant_retour_refuse;
\set ON_ERROR_STOP 1
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_legere_mise_a_niveau_ouverte(uuid)') IS NOT NULL, 'retour refusé : rien de retiré';
END $$;
SET LOCAL tracodex.retour_116_force = 'oui';
\ir ../retour/116_version_legere_mise_a_niveau_retour.sql
\ir ../retour/116_version_legere_mise_a_niveau_retour.sql
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_legere_mise_a_niveau_ouverte(uuid)') IS NULL
           AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'officine_legere' AND column_name = 'mise_a_niveau_jusqu_au')
           AND has_function_privilege('pharma_cloud_api', 'cloud_activer(text,uuid,text,text,timestamptz)', 'EXECUTE'), 'retour : tout retiré, activation remise';
    ASSERT position('legere' IN pg_get_functiondef('cloud_activer(text,uuid,text,text,timestamptz)'::regprocedure)) = 0, 'cloud_activer d''origine';
END $$;
\ir ../116_version_legere_mise_a_niveau.sql
\ir ../116_version_legere_mise_a_niveau.sql
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_legere_mise_a_niveau_preparer(text,text,uuid,text,text)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_api', 'cloud_activer(text,uuid,text,text,timestamptz)', 'EXECUTE'), 'aller rejoué deux fois, droits remis';
END $$;

\echo 'Tests 116 : tous réussis'
ROLLBACK;
