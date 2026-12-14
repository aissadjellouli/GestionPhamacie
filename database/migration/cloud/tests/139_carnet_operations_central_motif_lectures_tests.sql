-- =====================================================================
-- Tests du script central 139 (carnet des opérations : motif des journaux du central, lectures tracées) et de son retour, en
-- transaction ANNULÉE, sur une base où les scripts centraux jusqu'au 139 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/139_carnet_operations_central_motif_lectures_tests.sql
-- Retour ×2 puis aller ×2 ; motif toujours rempli (journal des accès et journal de sécurité, quel que soit l'écrivain) ; motif saisi
-- recopié ; chaîne vérifiée (acces-v1 puis acces-v2) ; lectures tracées une fois par page et par minute, sans texte tapé ; écrans
-- du journal avec le motif (texte saisi dans son propre journal seulement) ; droits ; retour refusé dès qu'une ligne porte un motif ;
-- cloud_reglage_editeur inchangée (aucun droit des rôles applicatifs).
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

SET client_min_messages = warning;
\ir ../retour/139_carnet_operations_central_motif_lectures_retour.sql
\ir ../retour/139_carnet_operations_central_motif_lectures_retour.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT to_regclass('public.journal_central_motif') IS NULL, 'retour : référentiel retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'journal_acces_distant' AND column_name = 'motif_code'), 'retour : colonne retirée';
    ASSERT pg_get_functiondef('public.cloud_ecran_legere_liste(text,text,text,text,integer,integer)'::regprocedure) NOT LIKE '%journaliser_lecture%', 'retour : lecture d''avant';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_mon_journal_filtre(text,date,date,text,integer,integer)', 'EXECUTE'), 'retour : droit gardé';
END $$;
-- Une ligne écrite avant le 139 (acces-v1) reste vérifiable après
SELECT cloud_ecran_journaliser(NULL, NULL, NULL, 'compte_cree', 'ok', 'console');
SET client_min_messages = warning;
\ir ../139_carnet_operations_central_motif_lectures.sql
\ir ../139_carnet_operations_central_motif_lectures.sql
RESET client_min_messages;

DO $$
DECLARE n int;
BEGIN
    ASSERT (SELECT premiere_rupture FROM cloud_ecran_verifier_journal_acces()) IS NULL, 'chaîne intacte après le script (lignes acces-v1)';
    ASSERT (SELECT count(*) FROM journal_central_motif) >= 15 AND EXISTS (SELECT 1 FROM journal_central_motif WHERE code = 'non_classe'), 'référentiel';
    ASSERT cloud_journal_motif_deduit('ouverture_officine') = 'suivi_officines', 'exact';
    ASSERT cloud_journal_motif_deduit('code_rattachement_cree') = 'suivi_officines', 'préfixe le plus long';
    ASSERT cloud_journal_motif_deduit('code_demande') = 'comptes_acces', 'préfixe court';
    ASSERT cloud_journal_motif_deduit('reseau_journal_purge') = 'conservation', 'exact avant préfixe';
    ASSERT cloud_journal_motif_deduit('patient_signalements_lus') = 'qarib', 'Qarib';
    ASSERT cloud_journal_motif_deduit('evenement_inconnu') = 'non_classe', 'à défaut';
    ASSERT cloud_journal_motif_deduit('xcode') = 'non_classe', 'le « _ » d''un préfixe n''est pas un joker';
    -- Droits : seuls les écrans lisent le journal, par les fonctions ; aucune table ni aide ouverte aux rôles applicatifs
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_mon_journal_motif(text,date,date,text,integer,integer)', 'EXECUTE'), 'mon journal : écrans';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_journal_motif(text,uuid,date,date,integer,integer)', 'EXECUTE'), 'journal officine : écrans';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_journal_securite_motif(text,integer,integer)', 'EXECUTE'), 'journal sécurité : écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_journaliser_lecture(uuid,bigint,uuid,text,text)', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_ecran_journaliser_lecture(uuid,bigint,uuid,text,text)', 'EXECUTE'), 'trace : jamais appelée directement';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_mon_journal_motif(text,date,date,text,integer,integer)', 'EXECUTE'), 'pas de droit public';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'journal_central_motif', 'SELECT') AND NOT has_table_privilege('pharma_cloud_api', 'journal_central_motif_regle', 'INSERT'), 'référentiel fermé';
    -- cloud_reglage_editeur (sans sécurité par ligne) : toujours aucun droit des rôles applicatifs
    SELECT count(*) INTO n FROM (VALUES ('pharma_cloud_ecrans'), ('pharma_cloud_api'), ('pharma_cloud_etat')) r(role)
    WHERE has_table_privilege(r.role, 'cloud_reglage_editeur', 'SELECT') OR has_table_privilege(r.role, 'cloud_reglage_editeur', 'UPDATE');
    ASSERT n = 0, 'cloud_reglage_editeur non ouverte';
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
CREATE TEMP TABLE essai139 (cle text PRIMARY KEY, valeur text);
GRANT ALL ON essai139 TO PUBLIC;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e139', 'Éditeur 139', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e139@exemple.invalid', 'tests 139');
END $$;
SELECT pg_temp.session('editeur.e139', repeat('e9', 32));

-- ---- 1. Motif déduit et motif saisi recopié (création d'une officine légère par l'éditeur) ----
DO $$
DECLARE ee text := repeat('e9', 32); w text; c int; l1 uuid; j journal_acces_distant;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;
    SELECT y.officine INTO l1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel au titulaire', 'AG-L-139-1', true, 'Pharmacie Légère 139',
        '1 rue des Essais', '0550000139', w, c, 'titulaire.l139', 'Titulaire Légère 139', NULL, 'legere139@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    ASSERT l1 IS NOT NULL, 'légère créée';
    INSERT INTO essai139 VALUES ('l1', l1::text);
    SELECT * INTO j FROM journal_acces_distant x WHERE x.evenement = 'legere_creee' ORDER BY x.id DESC LIMIT 1;
    ASSERT j.motif_code = 'reseau_legere', 'motif déduit : ' || coalesce(j.motif_code, '(vide)');
    ASSERT j.motif_texte = 'vérifié par appel au titulaire', 'motif saisi recopié : ' || coalesce(j.motif_texte, '(vide)');
    ASSERT (SELECT count(*) FROM journal_acces_distant x WHERE x.motif_code IS NULL AND x.le >= now()) = 1, 'motif toujours rempli (seule la ligne d''avant le script en est sans)';
END $$;

-- ---- 2. Lectures tracées : une ligne par page, une par minute au plus, jamais le texte tapé ----
DO $$
DECLARE ee text := repeat('e9', 32); l1 uuid := (SELECT valeur::uuid FROM essai139 WHERE cle = 'l1'); n int; e text;
BEGIN
    PERFORM count(*) FROM cloud_ecran_legere_liste(ee, 'texte tapé secret', NULL, NULL, 1, 20);
    PERFORM count(*) FROM cloud_ecran_legere_liste(ee, 'autre texte', NULL, NULL, 1, 20);
    SELECT count(*) INTO n FROM journal_acces_distant WHERE evenement = 'legere_liste_lue';
    ASSERT n = 1, 'même page relue dans la minute : une seule trace (' || n || ')';
    PERFORM count(*) FROM cloud_ecran_legere_liste(ee, NULL, NULL, NULL, 2, 20);
    SELECT count(*) INTO n FROM journal_acces_distant WHERE evenement = 'legere_liste_lue';
    ASSERT n = 2, 'autre page : nouvelle trace';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_acces_distant WHERE objet LIKE '%secret%' OR objet LIKE '%texte%'), 'jamais le texte tapé';
    PERFORM count(*) FROM cloud_ecran_legere_fiche(ee, l1);
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'legere_fiche_lue' AND officine_id = l1 AND motif_code = 'reseau_legere'), 'fiche lue';
    PERFORM count(*) FROM cloud_ecran_legere_demande_liste(ee, 'cherche', NULL, NULL, NULL, 1, 20);
    PERFORM count(*) FROM cloud_ecran_legere_passage_liste(ee, NULL, 1, 20);
    PERFORM count(*) FROM cloud_ecran_editeur_reseau_dossiers(ee, 1, 20);
    PERFORM count(*) FROM cloud_ecran_editeur_reseau_fautes(ee, 1, 20);
    PERFORM count(*) FROM cloud_ecran_patient_signalements(ee, NULL, 1, 20);
    PERFORM count(*) FROM cloud_ecran_patient_recours(ee, NULL, 1, 20);
    PERFORM count(*) FROM cloud_ecran_patient_sanctions(ee, NULL, 1, 20);
    FOREACH e IN ARRAY ARRAY['legere_demandes_lues', 'legere_passages_lus', 'reseau_dossiers_lus', 'reseau_fautes_lues'] LOOP
        ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = e AND objet = 'page:1' AND resultat = 'ok'), 'trace ' || e;
    END LOOP;
    FOREACH e IN ARRAY ARRAY['patient_signalements_lus', 'patient_recours_lus', 'patient_sanctions_lues'] LOOP
        ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = e AND objet = 'page:1' AND motif_code = 'qarib'), 'trace Qarib ' || e;
    END LOOP;
END $$;

-- Titulaire de la légère : confrères, relations, demandes, échanges, balance (fonctions refusées sans service : aucune trace alors)
SELECT pg_temp.session('titulaire.l139', repeat('9e', 32));
DO $$
DECLARE et text := repeat('9e', 32); l1 uuid := (SELECT valeur::uuid FROM essai139 WHERE cle = 'l1'); e text;
BEGIN
    UPDATE legere_service SET ouvert = true WHERE service = 'echanges';
    UPDATE legere_service_officine SET ouvert = true WHERE service = 'echanges' AND officine_id = l1;
    PERFORM count(*) FROM cloud_ecran_titulaire_legere_confreres(et, l1);
    PERFORM count(*) FROM cloud_ecran_titulaire_legere_relations(et, l1, NULL, 1, 20);
    PERFORM count(*) FROM cloud_ecran_titulaire_legere_demandes(et, l1, NULL, 1, 20);
    PERFORM count(*) FROM cloud_ecran_titulaire_legere_demandes_envoyees(et, l1, NULL, 1, 20);
    PERFORM count(*) FROM cloud_ecran_titulaire_legere_echanges(et, l1, NULL, NULL, NULL, NULL, 1, 20);
    PERFORM count(*) FROM cloud_ecran_titulaire_legere_echange(et, l1, '00000000-0000-0000-0000-000000000139');
    PERFORM count(*) FROM cloud_ecran_titulaire_legere_balance(et, l1, NULL, NULL, 1, 20);
    FOREACH e IN ARRAY ARRAY['legere_confreres_lus', 'legere_relations_lues', 'legere_demandes_recues_lues', 'legere_demandes_envoyees_lues',
                             'legere_echanges_lus', 'legere_echange_lu', 'legere_balance_lue'] LOOP
        ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = e AND officine_id = l1 AND motif_code = 'reseau_legere'), 'trace titulaire ' || e;
    END LOOP;
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'legere_echange_lu' AND objet = 'echange:00000000-0000-0000-0000-000000000139'), 'fiche d''échange par identifiant';
    -- Officine d'un autre : refus (noté par l'ouverture), aucune trace de lecture
    PERFORM count(*) FROM cloud_ecran_titulaire_legere_confreres(et, '00000000-0000-0000-0000-0000000001ff');
    ASSERT NOT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'legere_confreres_lus' AND officine_id = '00000000-0000-0000-0000-0000000001ff'), 'refus : pas de lecture';
END $$;

-- ---- 3. Écrans du journal : motif affiché, lecture tracée ----
DO $$
DECLARE ee text := repeat('e9', 32); et text := repeat('9e', 32); l1 uuid := (SELECT valeur::uuid FROM essai139 WHERE cle = 'l1'); r record; n int;
BEGIN
    SELECT * INTO r FROM cloud_ecran_mon_journal_motif(ee, NULL, NULL, NULL, 1, 100) x WHERE x.evenement = 'legere_creee';
    ASSERT r.motif_operation = 'Réseau de stock, entraide et version légère', 'motif affiché : ' || coalesce(r.motif_operation, '(vide)');
    ASSERT r.motif_saisi = 'vérifié par appel au titulaire', 'motif saisi dans son propre journal';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'journal_acces_lu' AND objet = 'compte:page:1' AND motif_code = 'protection_donnees'), 'lecture du journal tracée';
    -- Ancienne fonction (mêmes colonnes) : passe par la nouvelle, même page dans la minute : pas de seconde trace
    SELECT count(*) INTO n FROM cloud_ecran_mon_journal_filtre(ee, NULL, NULL, NULL, 1, 20);
    ASSERT n > 0, 'ancienne fonction lit toujours';
    SELECT count(*) INTO n FROM journal_acces_distant WHERE evenement = 'journal_acces_lu' AND objet = 'compte:page:1';
    ASSERT n = 1, 'une trace par minute pour la même page (' || n || ')';
    PERFORM count(*) FROM cloud_ecran_mon_journal(ee, 2, 20);
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'journal_acces_lu' AND objet = 'compte:page:2'), 'ancienne fonction sans filtre tracée';
    -- Journal de l'officine (titulaire) : motif sans le texte saisi par l'éditeur
    UPDATE compte_officine x SET droits = array_append(x.droits, 'journal_acces') FROM compte_distant c
    WHERE c.id = x.compte_id AND c.identifiant = 'titulaire.l139' AND x.officine_id = l1 AND NOT 'journal_acces' = ANY (x.droits);
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_journal_motif(et, l1, NULL, NULL, 1, 100) x WHERE x.motif_operation IS NOT NULL;
    ASSERT n > 0, 'journal officine avec motif';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.proname = 'cloud_ecran_titulaire_journal_motif'
                       AND pg_get_function_result(p.oid) LIKE '%motif_saisi%'), 'pas de texte saisi dans le journal de l''officine';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'journal_acces_lu' AND objet = 'officine:page:1' AND officine_id = l1), 'journal officine lu tracé';
    PERFORM count(*) FROM cloud_ecran_titulaire_journal_filtre(et, l1, NULL, NULL, 2, 20);
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'journal_acces_lu' AND objet = 'officine:page:2'), 'ancienne fonction tracée';
END $$;

-- ---- 4. Journal de sécurité : motif rempli quel que soit l'écrivain ; lecture par l'éditeur tracée ----
DO $$
DECLARE ee text := repeat('e9', 32); l1 uuid := (SELECT valeur::uuid FROM essai139 WHERE cle = 'l1'); r record;
BEGIN
    INSERT INTO journal_securite (officine_id, evenement, detail) VALUES (l1, 'certificat_refuse', 'essai 139');
    PERFORM cloud_journaliser(l1, NULL, 'ordre_cree', 'essai 139');
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE detail = 'essai 139' AND motif_code IS NULL), 'motif toujours rempli';
    ASSERT (SELECT motif_code FROM journal_securite WHERE detail = 'essai 139' AND evenement = 'certificat_refuse') = 'securite', 'motif déduit (insertion directe)';
    ASSERT (SELECT motif_code FROM journal_securite WHERE detail = 'essai 139' AND evenement = 'ordre_cree') = 'suivi_officines', 'motif déduit (fonction)';
    ASSERT cloud_ecran_ouvrir(ee, l1), 'ouverture de la fiche';
    SELECT * INTO r FROM cloud_ecran_journal_securite_motif(ee, 1, 20) x WHERE x.detail = 'essai 139' AND x.evenement = 'certificat_refuse';
    ASSERT r.motif_operation = 'Sécurité du central (certificats, activations, révocations)', 'motif affiché';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'journal_securite_lu' AND officine_id = l1 AND objet = 'page:1'), 'lecture tracée';
END $$;

-- ---- 5. Chaîne : lignes acces-v1 et acces-v2 vérifiées ; toutes les nouvelles lignes portent un motif ----
DO $$
DECLARE r journal_acces_distant; v_modifie boolean;
BEGIN
    ASSERT (SELECT premiere_rupture FROM cloud_ecran_verifier_journal_acces()) IS NULL, 'chaîne intacte (v1 puis v2)';
    SELECT * INTO r FROM journal_acces_distant WHERE motif_code IS NOT NULL ORDER BY id DESC LIMIT 1;
    ASSERT r.empreinte = cloud_ecran_journal_canonique_v2(r.id, r.le, r.compte_id, r.session_id, r.officine_id, r.evenement, r.resultat, r.objet,
                                                          r.motif_code, r.motif_texte, r.empreinte_precedente), 'empreinte v2';
    ASSERT r.empreinte <> cloud_ecran_journal_canonique(r.id, r.le, r.compte_id, r.session_id, r.officine_id, r.evenement, r.resultat, r.objet,
                                                        r.empreinte_precedente), 'le motif est couvert par l''empreinte';
    ASSERT cloud_ecran_journal_canonique_v2(1, now(), NULL, NULL, NULL, 'e', 'ok', NULL, 'securite', NULL, NULL)
        <> cloud_ecran_journal_canonique_v2(1, now(), NULL, NULL, NULL, 'e', 'ok', NULL, 'qarib', NULL, NULL), 'motif différent, empreinte différente';
    BEGIN
        UPDATE journal_acces_distant SET motif_code = 'non_classe' WHERE id = r.id;
        v_modifie := true;
    EXCEPTION WHEN OTHERS THEN v_modifie := false;
    END;
    ASSERT NOT v_modifie, 'ajout seul : motif non modifiable';
    ASSERT (SELECT count(*) FROM journal_acces_distant x WHERE x.motif_code IS NULL AND x.le >= now()) = 1, 'toutes les nouvelles lignes ont un motif';
END $$;

-- ---- 6. Retour refusé : des lignes portent un motif (erreurs attendues ci-dessous, puis retour au point de sauvegarde) ----
SAVEPOINT avant_retour;
\set ON_ERROR_STOP 0
SET client_min_messages = error;
\ir ../retour/139_carnet_operations_central_motif_lectures_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour;
RESET client_min_messages;
DO $$ BEGIN
    ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'journal_acces_distant' AND column_name = 'motif_code'), 'retour refusé : colonnes gardées';
    ASSERT pg_get_functiondef('public.cloud_ecran_legere_liste(text,text,text,text,integer,integer)'::regprocedure) LIKE '%journaliser_lecture%', 'retour refusé : lectures tracées';
END $$;

ROLLBACK;
\echo 'Tests du script central 139 : tous réussis (transaction annulée)'
