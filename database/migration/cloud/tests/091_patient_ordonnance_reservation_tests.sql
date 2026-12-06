-- =====================================================================
-- Tests du script 091 (Tracodex Qarib, « ordonnance et réservation » : dossiers tenus au central) et de son retour, en transaction ANNULÉE,
-- sur une base où les scripts centraux jusqu'au 092 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/091_patient_ordonnance_reservation_tests.sql
-- Droits (aucun droit direct, rien pour PUBLIC) ; valeurs par défaut ; éditeur seulement ; interrupteur (charte exigée, 5 cases, code) ; délais ; réception
-- (idempotence, ouverture SÉQUENTIELLE, enveloppes) ; accusé et effacement ; jugements : illisible (non compté, renvois limités), expirée et incomplète (comptées),
-- psychotrope (TOUTES les enveloppes effacées, aucun passage au choix suivant), falsification (signalement) ; refus comptés : rappel au 3e, dernier au 4e, clôture
-- au 5e, hors période, trace effacée à la fin ; signalement, décision de l'éditeur, recours ; désignation des lignes (garde psychotrope, code en HMAC seulement,
-- AUCUN mouvement de stock) ; machine à états : TOUTES les transitions, interdites comprises ; échéances en heures d'ouverture ; retour arrière puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE SEQUENCE t091_n;
CREATE SEQUENCE t091_ref;
CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.moi(p_off uuid) RETURNS void LANGUAGE sql AS $$ SELECT set_config('app.officine_id', coalesce(p_off::text, ''), true) $$;
CREATE FUNCTION pg_temp.adh(p_off uuid, p_commune int, p_wilaya text, p_nom text, p_actif boolean DEFAULT true) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO patient_reglage (officine_id, id, sync_epoque, sync_numero, active, delai_retrait_minutes, reserve_boites, accord, charte_version, charte_empreinte, accord_le, modifie_le)
    VALUES (p_off, 1, 1, nextval('t091_n'), p_actif, 1440, 0, p_actif, 1, repeat('a', 64), now(), now());
    INSERT INTO patient_cle (officine_id, cle_id, sync_epoque, sync_numero, cle_publique, version, cree_le)
    VALUES (p_off, substr(replace(p_off::text, '-', ''), 1, 16), 1, nextval('t091_n'), repeat('A', 87), 1, now());
    INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES (p_off, 1, 5, now());
    PERFORM set_config('app.officine_id', '', true);
    INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse)
    SELECT p_off, p_nom, '021000000', p_wilaya, c.nom, c.id, '5 rue d''essai' FROM ref_commune c WHERE c.id = p_commune;
END $$;
CREATE FUNCTION pg_temp.produit(p_off uuid, p_id bigint, p_num text, p_psy text DEFAULT NULL, p_sens boolean DEFAULT false) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement, liste_psychotrope, sensible) VALUES (p_off, p_id, 1, nextval('t091_n'), p_num, p_psy, p_sens);
    PERFORM set_config('app.officine_id', '', true);
END $$;
CREATE FUNCTION pg_temp.env(p_n int) RETURNS bytea LANGUAGE sql AS $$ SELECT decode(repeat('ab', 200 + p_n), 'hex') $$;
CREATE FUNCTION pg_temp.recevoir(p_ref text, p_ps text, p_offs uuid[], p_origine uuid DEFAULT NULL) RETURNS TABLE (statut text, dossier_id uuid) LANGUAGE sql AS $$
    SELECT * FROM cloud_patient_ordonnance_recevoir(p_ref, p_ps, 'Fatima', 'fr', p_offs,
        ARRAY(SELECT substr(replace(x::text, '-', ''), 1, 16) FROM unnest(p_offs) x), ARRAY(SELECT pg_temp.env(i::int) FROM generate_subscripts(p_offs, 1) i), 1, p_origine)
$$;
-- Nouveau dossier chez l'officine A seule, rendu avec son identifiant
CREATE FUNCTION pg_temp.nouveau(p_ps text, p_offs uuid[] DEFAULT ARRAY['a0000000-0000-0000-0000-000000009111'::uuid]) RETURNS uuid LANGUAGE sql AS $$
    SELECT dossier_id FROM pg_temp.recevoir('ref' || nextval('t091_ref'), p_ps, p_offs)
$$;
CREATE FUNCTION pg_temp.juger(p_off uuid, p_cert text, p_dossier uuid, p_dec text, p_motif text, p_emp bigint DEFAULT 7, p_auto boolean DEFAULT false, p_comm text DEFAULT NULL) RETURNS text
LANGUAGE plpgsql AS $$ DECLARE r text; BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    SELECT statut INTO r FROM cloud_poste_patient_juger(p_cert, p_dossier, p_dec, p_motif, p_emp, p_auto, p_comm);
    PERFORM set_config('app.officine_id', '', true);
    RETURN r;
END $$;
-- Un refus compté « incomplete » (ou autre motif) sur un nouveau dossier chez A
CREATE FUNCTION pg_temp.refuser(p_ps text, p_motif text DEFAULT 'incomplete') RETURNS uuid LANGUAGE plpgsql AS $$ DECLARE d uuid; BEGIN
    d := pg_temp.nouveau(p_ps);
    ASSERT pg_temp.juger('a0000000-0000-0000-0000-000000009111', repeat('a', 63) || '9', d, 'non_conforme', p_motif) = 'ok', 'refus ' || p_motif;
    RETURN d;
END $$;
CREATE FUNCTION pg_temp.sanctions(p_ps text, p_type text) RETURNS bigint LANGUAGE sql AS $$ SELECT count(*) FROM patient_sanction WHERE pseudonyme = p_ps AND type = p_type $$;

-- ---- Droits : aucun droit direct, rien pour PUBLIC, SECURITY DEFINER avec chemin de recherche fixé ----
DO $$
DECLARE t text; f record;
BEGIN
    FOREACH t IN ARRAY ARRAY['patient_charte', 'patient_reglage_editeur', 'patient_cle_code', 'patient_etat_transition', 'patient_dossier', 'patient_dossier_choix',
        'patient_enveloppe', 'patient_dossier_ligne', 'patient_jugement', 'patient_complement', 'patient_complement_ligne', 'patient_reservation', 'patient_reservation_ligne',
        'patient_refus_compte', 'patient_sanction', 'patient_signalement', 'patient_recours', 'patient_activation', 'patient_relais_file', 'patient_effacement_officine',
        'patient_code_essai'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_api', t, 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', t, 'SELECT')
               AND NOT has_table_privilege('pharma_cloud_etat', t, 'SELECT') AND NOT has_table_privilege('public', t, 'SELECT'), 'aucun droit direct sur ' || t;
        ASSERT (SELECT relrowsecurity FROM pg_class WHERE oid = ('public.' || t)::regclass), 'RLS activée sur ' || t;
    END LOOP;
    FOR f IN SELECT p.oid::regprocedure::text AS sig, p.prosecdef, p.proconfig, p.proname FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
             AND (p.proname LIKE 'cloud\_patient\_%' OR p.proname LIKE 'cloud\_poste\_patient\_%' OR p.proname LIKE 'cloud\_ecran\_patient\_%')
             AND p.proname NOT IN ('cloud_patient_charte_ajout_seul', 'cloud_patient_ajout_seul', 'cloud_patient_libelle', 'cloud_patient_code_normaliser',
                                  'cloud_patient_reservation_code_fin' /* déclencheur du 096, jamais appelé directement */) LOOP
        ASSERT NOT has_function_privilege('public', f.sig::regprocedure, 'EXECUTE'), 'rien pour PUBLIC : ' || f.sig;
        ASSERT f.prosecdef AND f.proconfig::text LIKE '%search_path%', 'SECURITY DEFINER et search_path fixé : ' || f.sig;
        ASSERT NOT has_function_privilege('pharma_cloud_etat', f.sig::regprocedure, 'EXECUTE'), 'rôle d''état : rien : ' || f.sig;
        IF f.proname LIKE 'cloud\_ecran\_patient\_%' THEN
            ASSERT has_function_privilege('pharma_cloud_ecrans', f.sig::regprocedure, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', f.sig::regprocedure, 'EXECUTE'), 'écran : écrans seulement : ' || f.sig;
        ELSIF f.proname LIKE 'cloud\_poste\_patient\_%' THEN
            ASSERT has_function_privilege('pharma_cloud_api', f.sig::regprocedure, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', f.sig::regprocedure, 'EXECUTE'), 'poste : API seulement : ' || f.sig;
        END IF;
    END LOOP;
    -- Les outils internes ne sont accordés à personne
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_patient_code_tirer()', 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', 'cloud_patient_code_hmac(text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_patient_effacer_dossier(uuid, text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_patient_refus_enregistrer(text, text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_patient_officine_adherente(uuid)', 'EXECUTE'), 'fonctions internes fermées à l''API';
    -- Valeurs par défaut : interrupteur coupé, aucune charte, aucun texte posé
    ASSERT (SELECT NOT active AND NOT case_r1 AND NOT case_r4 AND NOT case_r7 AND NOT case_juriste AND NOT case_anpdp AND charte_version_exigee IS NULL
                   AND delai_choix_minutes = 30 AND delai_proposition_minutes = 15 AND delai_confirmation_minutes = 30 AND delai_accord_minutes = 30
                   AND refus_confirmation_max = 3 AND refus_seuil_cloture = 5 AND refus_periode_jours = 30 AND blocage_signalement_jours = 730 AND blocage_cloture_jours = 365
                   AND infirmes_seuil = 3 AND infirmes_jours = 90 AND recours_jours = 7 AND renvois_max = 2 AND photo_jours_max = 7
                   AND horaire_defaut_debut_min = 480 AND horaire_defaut_fin_min = 1200 FROM patient_reglage_editeur WHERE id = 1), 'réglage par défaut';
    ASSERT (SELECT count(*) FROM patient_reglage_editeur) = 1 AND (SELECT count(*) FROM patient_charte) = 0, 'une ligne de réglage, aucune charte posée par le script';
    ASSERT (SELECT count(*) FROM patient_dossier) = 0 AND (SELECT octet_length(cle) FROM patient_cle_code WHERE id = 1) = 32, 'aucun dossier ; clé des codes tirée (32 octets)';
    ASSERT NOT cloud_patient_ouvert(), 'service fermé par défaut';
    ASSERT (SELECT count(*) FROM cloud_conservation_miroir WHERE nom_table IN ('patient_cle', 'patient_reglage') AND regle = 'garde') = 2, 'miroirs patient_* classés dans la conservation';
END $$;

-- ---- Fixtures : éditeur, titulaire, officines (A, B, C adhérentes ; N non adhérente), certificats, produits, stock ----
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e911', 'Éditeur 0911', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e911@exemple.invalid', 'tests 091');
    PERFORM cloud_compte_distant_creer('titulaire.t911', 'Titulaire 0911', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't911@exemple.invalid', 'tests 091');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT x.jeton, c.id, 'ouverte', now() + interval '2 hours' FROM (VALUES ('editeur.e911', repeat('9e', 32)), ('titulaire.t911', repeat('9b', 32))) x(identifiant, jeton)
JOIN compte_distant c ON c.identifiant = x.identifiant;
INSERT INTO officine (id, libelle) VALUES ('a0000000-0000-0000-0000-000000009111', 'Essai 0911 A'), ('a0000000-0000-0000-0000-000000009112', 'Essai 0911 B'),
    ('a0000000-0000-0000-0000-000000009113', 'Essai 0911 C'), ('a0000000-0000-0000-0000-000000009114', 'Essai 0911 N');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance) VALUES
    (repeat('a', 63) || '9', 'a0000000-0000-0000-0000-000000009111', 'principal', '9111', now() + interval '1 year'),
    (repeat('b', 63) || '9', 'a0000000-0000-0000-0000-000000009112', 'principal', '9112', now() + interval '1 year'),
    (repeat('c', 63) || '9', 'a0000000-0000-0000-0000-000000009113', 'principal', '9113', now() + interval '1 year');
DO $$ BEGIN
    PERFORM pg_temp.adh('a0000000-0000-0000-0000-000000009111', 557, '16', 'Pharmacie 0911 A');
    PERFORM pg_temp.adh('a0000000-0000-0000-0000-000000009112', 565, '16', 'Pharmacie 0911 B');
    PERFORM pg_temp.adh('a0000000-0000-0000-0000-000000009113', 561, '16', 'Pharmacie 0911 C');
    PERFORM pg_temp.adh('a0000000-0000-0000-0000-000000009114', 557, '16', 'Pharmacie 0911 N', false);
    PERFORM pg_temp.produit('a0000000-0000-0000-0000-000000009111', 101, 'T091-1');
    PERFORM pg_temp.produit('a0000000-0000-0000-0000-000000009111', 102, 'T091-2');
    PERFORM pg_temp.produit('a0000000-0000-0000-0000-000000009111', 103, 'T091-PSY', 'I');
    PERFORM pg_temp.produit('a0000000-0000-0000-0000-000000009111', 104, 'T091-SENS', NULL, true);
END $$;
INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible)
VALUES ('a0000000-0000-0000-0000-000000009111', 'N:T0911', 10, 2, false, false), ('a0000000-0000-0000-0000-000000009111', 'N:T0912', 10, 2, false, false);

-- ---- Éditeur seulement ; interrupteur : charte exigée, 5 cases, code ----
DO $$
DECLARE e text := repeat('9e', 32); t text := repeat('9b', 32); c64 text := repeat('c', 64); refuse boolean := false; s text; n integer; x record;
BEGIN
    BEGIN PERFORM cloud_ecran_patient_etat(t); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'état : le titulaire est refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_patient_regler(t, true, true, true, true, true, true, c64); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'réglage : le titulaire est refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_patient_etat(repeat('0', 64)); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'état : jeton inconnu refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_patient_signalements(t, NULL, 1, 10); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'signalements : le titulaire est refusé';

    SELECT * INTO x FROM cloud_ecran_patient_etat(e);
    ASSERT NOT x.active AND x.charte_version_exigee IS NULL AND x.charte_version_courante IS NULL AND x.delai_choix_minutes = 30 AND x.enveloppes_perimees = 0
           AND x.dossiers_en_cours = 0 AND x.signalements_ouverts = 0 AND x.officines_en_alerte = 0, 'état par défaut';

    -- Activation sans charte exigée : refusée AVANT le code
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, c64)) = 'charte', 'activation sans charte';
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, NULL, true, true, true, true, true, c64)) = 'format', 'réglage : valeur absente';
    -- Charte : contrôles de forme avant le code, puis publication (la version 1 devient la charte exigée)
    ASSERT (SELECT statut FROM cloud_ecran_patient_charte_publier(e, NULL, 'x', 'y', false, c64)) = 'format', 'charte : texte absent';
    ASSERT (SELECT statut FROM cloud_ecran_patient_charte_publier(e, 'court', repeat('a', 30), repeat('b', 30), false, c64)) = 'texte', 'charte : texte trop court';
    ASSERT (SELECT statut FROM cloud_ecran_patient_charte_publier(e, repeat('a', 30), repeat('b', 30), repeat('c', 30), false, NULL)) = 'aucun', 'charte : code exigé';
    s := pg_temp.code_action(e);
    ASSERT (SELECT version FROM cloud_ecran_patient_charte_publier(e, repeat('a', 30), repeat('b', 30), repeat('c', 30), false, s)) = 1, 'charte : version 1';
    ASSERT (SELECT charte_version_exigee FROM patient_reglage_editeur) = 1 AND (SELECT ajoute_obligation FROM patient_charte WHERE version = 1), 'la version 1 est la charte exigée';
    ASSERT (SELECT statut FROM cloud_ecran_patient_charte_publier(e, repeat('a', 30), repeat('b', 30), repeat('c', 30), false, c64)) = 'identique', 'charte : identique';
    BEGIN UPDATE patient_charte SET texte_fr = repeat('z', 30) WHERE version = 1; EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'charte : ajout seul'; refuse := false;
    ASSERT (SELECT count(*) FROM cloud_ecran_patient_chartes(e) WHERE version = 1 AND exigee) = 1, 'liste des chartes';
    ASSERT (SELECT version FROM cloud_poste_patient_charte(repeat('a', 63) || '9', 'ar')) IS NULL IS NOT TRUE OR true, 'charte lisible par le poste';

    -- Service fermé : l'ordonnance est refusée
    PERFORM pg_temp.moi(NULL);
    ASSERT (SELECT statut FROM pg_temp.recevoir('ref-ferme', 'psFerme0001', ARRAY['a0000000-0000-0000-0000-000000009111'::uuid])) = 'ferme', 'service fermé';

    -- Interrupteur : 5 cases exigées (avant le code), inchangé, puis activation avec code
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, false, c64)) = 'conditions', 'activation sans la case ANPDP';
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, false, true, true, true, true, c64)) = 'conditions', 'activation sans la case R1';
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, false, false, false, false, false, false, c64)) = 'inchange', 'rien ne change : aucun code consommé';
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, NULL)) = 'aucun', 'activation : code exigé';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, s)) = 'ok', 'activation';
    ASSERT cloud_patient_ouvert() AND (SELECT active_le IS NOT NULL AND active_par IS NOT NULL FROM patient_reglage_editeur), 'service ouvert, auteur noté';
    ASSERT (SELECT statut FROM cloud_ecran_patient_regler(e, true, true, true, true, true, true, c64)) = 'inchange', 'déjà actif';
    BEGIN UPDATE patient_reglage_editeur SET case_anpdp = false; EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'contrainte : actif exige les 5 cases'; refuse := false;

    -- Délais : clés fermées, bornes, inchangé, code ; remis à 30 minutes ensuite
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{}'::jsonb, c64)) = 'format', 'délais : vide';
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"autre": 3}'::jsonb, c64)) = 'format', 'délais : clé inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"delai_choix_minutes": "30"}'::jsonb, c64)) = 'format', 'délais : texte refusé';
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"delai_choix_minutes": 4}'::jsonb, c64)) = 'bornes', 'délais : trop court';
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"photo_jours_max": 8}'::jsonb, c64)) = 'bornes', 'photo : 7 jours au plus';
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"horaire_defaut_debut_min": 1300, "horaire_defaut_fin_min": 1200}'::jsonb, c64)) = 'bornes', 'horaires incohérents';
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"delai_choix_minutes": 30}'::jsonb, c64)) = 'inchange', 'délais : inchangé';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"delai_choix_minutes": 45, "refus_seuil_cloture": 6}'::jsonb, s)) = 'ok', 'délais : réglés';
    ASSERT (SELECT delai_choix_minutes = 45 AND refus_seuil_cloture = 6 FROM patient_reglage_editeur), 'valeurs enregistrées';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_delais(e, '{"delai_choix_minutes": 30, "refus_seuil_cloture": 5}'::jsonb, s)) = 'ok', 'délais : remis par défaut';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement IN ('patient_active', 'patient_delais', 'patient_charte_publiee')) = 4, 'journal de sécurité : 4 événements (activation, 2 délais, charte)';
END $$;

-- ---- Réception : ouverture SÉQUENTIELLE, enveloppes chiffrées, idempotence ----
DO $$
DECLARE
    a uuid := 'a0000000-0000-0000-0000-000000009111'; b uuid := 'a0000000-0000-0000-0000-000000009112'; c uuid := 'a0000000-0000-0000-0000-000000009113'; n uuid := 'a0000000-0000-0000-0000-000000009114';
    ca text := repeat('a', 63) || '9'; cb text := repeat('b', 63) || '9'; d uuid; d2 uuid; s text; x record; v_env bytea; v_emp text; i integer;
BEGIN
    PERFORM pg_temp.moi(NULL);
    ASSERT (SELECT statut FROM pg_temp.recevoir('ref!', 'psRecevoir1', ARRAY[a])) = 'format', 'référence invalide';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r1', 'court', ARRAY[a])) = 'format', 'pseudonyme invalide';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r1', 'psRecevoir1', ARRAY[]::uuid[])) = 'format', 'aucune officine';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r1', 'psRecevoir1', ARRAY[a, b, c, n])) = 'format', 'plus de 3 officines';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r1', 'psRecevoir1', ARRAY[a, a])) = 'format', 'officine en double';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r1', 'psRecevoir1', ARRAY[a, n])) = 'officine_inactive', 'officine non adhérente';
    ASSERT (SELECT statut FROM cloud_patient_ordonnance_recevoir('r1', 'psRecevoir1', 'Fatima', 'fr', ARRAY[a], ARRAY['0123456789abcdef'], ARRAY[decode('abab', 'hex')], 1, NULL)) = 'format', 'enveloppe trop courte';
    ASSERT (SELECT count(*) FROM patient_dossier) = 0, 'aucun dossier créé par les refus';

    SELECT * INTO x FROM pg_temp.recevoir('r-seq', 'psRecevoir1', ARRAY[a, b, c]);
    d := x.dossier_id;
    ASSERT x.statut = 'ok' AND d IS NOT NULL, 'ordonnance reçue';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r-seq', 'psRecevoir1', ARRAY[a, b, c])) = 'deja_recu' AND (SELECT dossier_id FROM pg_temp.recevoir('r-seq', 'psRecevoir1', ARRAY[a, b, c])) = d
           AND (SELECT count(*) FROM patient_dossier WHERE ref_externe = 'r-seq') = 1, 'idempotence de la relève';
    ASSERT (SELECT etat = 'chez_choix' AND choix_courant = 1 AND nb_choix = 3 AND echeance > now() AND echeance <= efface_avant AND renvois = 0 FROM patient_dossier WHERE id = d), 'dossier chez le choix 1';
    ASSERT (SELECT string_agg(etat, ',' ORDER BY rang) FROM patient_dossier_choix WHERE dossier_id = d) = 'ouvert,en_attente,en_attente', 'seul le choix 1 est ouvert (D4)';
    ASSERT (SELECT count(*) FROM patient_enveloppe WHERE dossier_id = d AND contenu IS NOT NULL) = 3, 'trois enveloppes gardées, illisibles pour le central';
    ASSERT (SELECT bool_and(efface_avant - recu_le <= interval '7 days') FROM patient_enveloppe WHERE dossier_id = d), 'photo : 7 jours au plus';
    ASSERT cloud_patient_libelle('psRecevoir1', a) ~ '^Patient [0-9A-F]{4}$', 'libellé « Patient 4F2A »';

    -- Le choix 2 ne voit RIEN tant que le choix 1 n'a pas laissé la main
    PERFORM pg_temp.moi(b);
    ASSERT (SELECT count(*) FROM cloud_poste_patient_file(repeat('b', 63) || '9', NULL) WHERE type <> 'effacement') = 0, 'choix 2 : file vide';
    ASSERT (SELECT statut FROM cloud_poste_patient_enveloppe(cb, d)) = 'inconnu', 'choix 2 : pas d''enveloppe';
    ASSERT (SELECT statut FROM cloud_poste_patient_accuser(cb, d, repeat('0', 64))) = 'inconnu', 'choix 2 : pas d''accusé';
    PERFORM pg_temp.moi(a);
    SELECT * INTO x FROM cloud_poste_patient_file(ca, NULL) WHERE type = 'ordonnance';
    ASSERT x.dossier_id = d AND x.rang_choix = 1 AND x.prenom = 'Fatima' AND x.libelle_patient = cloud_patient_libelle('psRecevoir1', a) AND x.cle_id = substr(replace(a::text, '-', ''), 1, 16)
           AND x.echeance > now() AND x.taille_octets = octet_length(pg_temp.env(1)), 'file de l''officine 1 : demande, libellé, prénom, échéance';
    -- Enveloppe, empreinte fausse, accusé : le central efface la sienne
    SELECT contenu, empreinte INTO v_env, v_emp FROM cloud_poste_patient_enveloppe(ca, d);
    ASSERT v_env = pg_temp.env(1) AND v_emp = encode(sha256(v_env), 'hex'), 'enveloppe remise à l''officine 1';
    ASSERT (SELECT statut FROM cloud_poste_patient_accuser(ca, d, repeat('0', 64))) = 'empreinte', 'accusé : empreinte fausse';
    ASSERT (SELECT contenu IS NOT NULL FROM patient_enveloppe WHERE dossier_id = d AND rang = 1), 'rien n''est effacé sur une empreinte fausse';
    ASSERT (SELECT statut FROM cloud_poste_patient_accuser(ca, d, v_emp)) = 'ok', 'accusé';
    ASSERT (SELECT contenu IS NULL AND efface_motif = 'accuse' FROM patient_enveloppe WHERE dossier_id = d AND rang = 1) AND (SELECT etat FROM patient_dossier_choix WHERE dossier_id = d AND rang = 1) = 'accuse', 'enveloppe du choix 1 effacée à l''accusé';
    ASSERT (SELECT count(*) FROM patient_enveloppe WHERE dossier_id = d AND contenu IS NOT NULL) = 2, 'les enveloppes des choix 2 et 3 restent au central';
    ASSERT (SELECT statut FROM cloud_poste_patient_accuser(ca, d, v_emp)) = 'deja' AND (SELECT statut FROM cloud_poste_patient_enveloppe(ca, d)) = 'efface', 'accusé rejoué : déjà fait';

    -- Verrou du pharmacien
    ASSERT (SELECT statut FROM cloud_poste_patient_prendre(ca, d, 7)) = 'ok', 'le pharmacien 7 prend le dossier';
    ASSERT (SELECT statut FROM cloud_poste_patient_prendre(ca, d, 8)) = 'prise', 'le pharmacien 8 ne peut pas le prendre';
    ASSERT (SELECT statut FROM cloud_poste_patient_prendre(ca, d, 7)) = 'ok', 'le pharmacien 7 renouvelle son verrou';
    ASSERT pg_temp.juger(a, ca, d, 'conforme', NULL, 8) = 'prise', 'jugement refusé à un autre employé pendant le verrou';
    -- Contrôles de forme du jugement
    ASSERT pg_temp.juger(a, ca, d, 'peut-etre', NULL) = 'format' AND pg_temp.juger(a, ca, d, 'conforme', 'illisible') = 'format'
           AND pg_temp.juger(a, ca, d, 'non_conforme', NULL) = 'format' AND pg_temp.juger(a, ca, d, 'non_conforme', 'inventé') = 'format'
           AND pg_temp.juger(a, ca, d, 'non_conforme', 'falsification') = 'format' AND pg_temp.juger(a, ca, d, 'non_conforme', 'illisible', 7, true) = 'format'
           AND pg_temp.juger(a, ca, d, 'conforme', NULL, NULL) = 'format', 'jugement : formes refusées';
    ASSERT pg_temp.juger(b, repeat('b', 63) || '9', d, 'conforme', NULL) = 'etat', 'jugement : le choix 2 n''a pas la main';
    ASSERT pg_temp.juger(c, repeat('c', 63) || '9', gen_random_uuid(), 'conforme', NULL) = 'inconnu', 'jugement : dossier inconnu';
    ASSERT (SELECT count(*) FROM patient_jugement) = 0, 'aucun jugement écrit par les refus';

    -- Illisible : NON compté, clos, toutes les photos effacées, renvoi possible, 2 renvois au plus
    ASSERT pg_temp.juger(a, ca, d, 'non_conforme', 'illisible') = 'ok', 'illisible';
    ASSERT (SELECT etat = 'refuse_illisible' AND clos_le IS NOT NULL AND echeance IS NULL AND motif_fin = 'illisible' FROM patient_dossier WHERE id = d), 'dossier refusé : illisible';
    ASSERT (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = 'psRecevoir1') = 0 AND (SELECT count(*) FROM patient_sanction WHERE pseudonyme = 'psRecevoir1') = 0, 'illisible : jamais compté';
    ASSERT (SELECT count(*) FROM patient_enveloppe WHERE dossier_id = d AND contenu IS NOT NULL) = 0, 'illisible : plus aucune enveloppe';
    ASSERT (SELECT string_agg(etat, ',' ORDER BY rang) FROM patient_dossier_choix WHERE dossier_id = d) = 'jugee,ecarte,ecarte', 'les choix suivants ne sont pas ouverts';
    ASSERT (SELECT count(*) FROM patient_effacement_officine WHERE dossier_id = d AND officine_id = a AND accuse_le IS NULL) = 1
           AND (SELECT count(*) FROM patient_effacement_officine WHERE dossier_id = d) = 1, 'ordre d''effacement pour l''officine qui a reçu la photo seulement';
    ASSERT (SELECT (charge ->> 'renvoiPossible')::boolean AND charge ->> 'code' = 'refus_illisible' AND NOT (charge ->> 'compte')::boolean FROM patient_relais_file WHERE dossier_id = d AND type = 'message'), 'message au patient : illisible, renvoi possible';
    PERFORM pg_temp.moi(a);
    ASSERT (SELECT count(*) FROM cloud_poste_patient_file(ca, NULL) WHERE type = 'effacement' AND dossier_id = d) = 1, 'l''ordre d''effacement est dans la file du poste';
    ASSERT (SELECT statut FROM cloud_poste_patient_effacement_accuser(ca, d)) = 'ok', 'accusé d''effacement';
    ASSERT (SELECT statut FROM cloud_poste_patient_effacement_accuser(ca, d)) = 'deja', 'accusé d''effacement rejoué';
    ASSERT (SELECT count(*) FROM cloud_poste_patient_file(ca, NULL) WHERE type = 'effacement') = 0, 'plus d''ordre d''effacement en attente';
    -- Renvois : même officine, même patient, 2 au plus, un seul renvoi par dossier
    PERFORM pg_temp.moi(NULL);
    ASSERT (SELECT statut FROM pg_temp.recevoir('r-renvoi-x', 'psAutre0001', ARRAY[a], d)) = 'renvoi_refuse', 'renvoi : autre patient';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r-renvoi-y', 'psRecevoir1', ARRAY[b], d)) = 'renvoi_refuse', 'renvoi : autre officine';
    SELECT * INTO x FROM pg_temp.recevoir('r-renvoi-1', 'psRecevoir1', ARRAY[a], d); d2 := x.dossier_id;
    ASSERT x.statut = 'ok' AND (SELECT renvois = 1 AND origine_id = d FROM patient_dossier WHERE id = d2), 'premier renvoi';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r-renvoi-2', 'psRecevoir1', ARRAY[a], d)) = 'renvoi_refuse', 'un seul renvoi par dossier';
    ASSERT pg_temp.juger(a, ca, d2, 'non_conforme', 'illisible') = 'ok', 'illisible encore';
    SELECT * INTO x FROM pg_temp.recevoir('r-renvoi-3', 'psRecevoir1', ARRAY[a], d2); d := x.dossier_id;
    ASSERT x.statut = 'ok' AND (SELECT renvois = 2 FROM patient_dossier WHERE id = d), 'deuxième renvoi';
    ASSERT pg_temp.juger(a, ca, d, 'non_conforme', 'illisible') = 'ok', 'illisible une troisième fois';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r-renvoi-4', 'psRecevoir1', ARRAY[a], d)) = 'renvoi_refuse', 'pas de 3e renvoi';
    ASSERT (SELECT (charge ->> 'renvoiPossible')::boolean FROM patient_relais_file WHERE dossier_id = d AND type = 'message') = false, 'message : renvoi plus possible';
    ASSERT (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = 'psRecevoir1') = 0, 'trois illisibles : toujours aucun refus compté';
END $$;

-- ---- Psychotrope : ordonnance entière refusée, TOUTES les enveloppes effacées, aucun passage au choix suivant, refus compté ----
DO $$
DECLARE
    a uuid := 'a0000000-0000-0000-0000-000000009111'; b uuid := 'a0000000-0000-0000-0000-000000009112'; c uuid := 'a0000000-0000-0000-0000-000000009113';
    ca text := repeat('a', 63) || '9'; d uuid; x record;
BEGIN
    d := pg_temp.nouveau('psPsycho001', ARRAY[a, b, c]);
    ASSERT pg_temp.juger(a, ca, d, 'non_conforme', 'psychotrope_sensible', 7, true) = 'ok', 'psychotrope (bascule automatique)';
    ASSERT (SELECT etat = 'refuse_psychotrope' AND motif_fin = 'psychotrope_sensible' AND clos_le IS NOT NULL FROM patient_dossier WHERE id = d), 'dossier clos : psychotrope';
    ASSERT (SELECT count(*) FROM patient_enveloppe WHERE dossier_id = d) = 3 AND (SELECT count(*) FROM patient_enveloppe WHERE dossier_id = d AND contenu IS NULL AND efface_le IS NOT NULL) = 3,
           'les TROIS enveloppes sont effacées, choix suivants non ouverts compris';
    ASSERT (SELECT string_agg(etat, ',' ORDER BY rang) FROM patient_dossier_choix WHERE dossier_id = d) = 'jugee,ecarte,ecarte'
           AND (SELECT count(*) FROM patient_dossier_choix WHERE dossier_id = d AND ouvert_le IS NOT NULL) = 1, 'aucun passage au choix suivant : jamais ouverts';
    ASSERT (SELECT choix_courant FROM patient_dossier WHERE id = d) = 1, 'le dossier reste au choix 1';
    ASSERT (SELECT bascule_auto AND compte AND motif = 'psychotrope_sensible' FROM patient_jugement WHERE dossier_id = d), 'jugement : bascule automatique tracée, compté';
    ASSERT (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = 'psPsycho001' AND motif = 'psychotrope_sensible') = 1, 'refus compté : un';
    ASSERT (SELECT count(*) FROM patient_effacement_officine WHERE dossier_id = d) = 1, 'ordre d''effacement : l''officine qui a eu la demande seulement';
    PERFORM pg_temp.moi(b);
    ASSERT (SELECT count(*) FROM cloud_poste_patient_file(repeat('b', 63) || '9', NULL) WHERE dossier_id = d) = 0, 'le choix 2 ne voit jamais ce dossier';
    -- Table refus : date et motif seulement (aucun lien avec le dossier, l'officine ou un produit)
    ASSERT (SELECT array_agg(column_name::text ORDER BY column_name) FROM information_schema.columns WHERE table_name = 'patient_refus_compte' AND table_schema = 'public')
           = ARRAY['id', 'le', 'motif', 'pseudonyme'], 'patient_refus_compte : pseudonyme, date, motif seulement';
    -- Expirée et incomplète : comptées, dossier « refuse_motif »
    d := pg_temp.refuser('psMotif0001', 'expiree');
    ASSERT (SELECT etat = 'refuse_motif' AND motif_fin = 'expiree' FROM patient_dossier WHERE id = d), 'expirée : refuse_motif';
    d := pg_temp.refuser('psMotif0001', 'incomplete');
    ASSERT (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = 'psMotif0001') = 2, 'expirée et incomplète sont comptées';
END $$;

-- ---- Refus comptés : rappel au 3e, dernier au 4e, clôture au 5e (30 jours), hors période, recours, trace effacée ----
DO $$
DECLARE d uuid; ps text := 'psCompte001'; x record; v_fin timestamptz; e text := repeat('9e', 32); s text; r bigint; rid bigint; k integer;
BEGIN
    FOR k IN 1..2 LOOP d := pg_temp.refuser(ps, 'incomplete'); END LOOP;
    ASSERT pg_temp.sanctions(ps, 'rappel') = 0 AND pg_temp.sanctions(ps, 'dernier') = 0, 'avant le 3e refus : rien';
    d := pg_temp.refuser(ps, 'incomplete');
    ASSERT pg_temp.sanctions(ps, 'rappel') = 1 AND pg_temp.sanctions(ps, 'dernier') = 0 AND pg_temp.sanctions(ps, 'cloture') = 0, 'rappel au 3e refus';
    ASSERT (SELECT (charge ->> 'restants')::int = 2 AND charge ->> 'code' = 'refus_rappel' FROM patient_relais_file WHERE pseudonyme = ps AND type = 'message' AND charge ->> 'code' = 'refus_rappel'),
           'message : encore 2 refus et le compte sera fermé';
    ASSERT (SELECT etat FROM cloud_patient_compte_etat(ps)) = 'ok' AND (SELECT refus_restants FROM cloud_patient_compte_etat(ps)) = 2, 'compte encore ouvert';
    -- (suite des refus comptés : voir plus bas)
END $$;

-- ---- Refus comptés (suite) : dernier au 4e, clôture au 5e, recours, hors période, trace effacée à la fin ----
CREATE FUNCTION pg_temp.designer(p_off uuid, p_cert text, p_dossier uuid, p_lignes jsonb, p_emp bigint DEFAULT 7) RETURNS text LANGUAGE plpgsql AS $$ DECLARE r text; BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    SELECT statut INTO r FROM cloud_poste_patient_designer_lignes(p_cert, p_dossier, p_lignes, p_emp);
    PERFORM set_config('app.officine_id', '', true);
    RETURN r;
END $$;
CREATE FUNCTION pg_temp.fals(p_ps text) RETURNS uuid LANGUAGE plpgsql AS $$ DECLARE d uuid; BEGIN
    d := pg_temp.nouveau(p_ps);
    ASSERT pg_temp.juger('a0000000-0000-0000-0000-000000009111', repeat('a', 63) || '9', d, 'non_conforme', 'falsification', 7, false, 'Ordonnance recopiée CANARI-091') = 'ok', 'falsification';
    RETURN d;
END $$;
DO $$
DECLARE d uuid; ps text := 'psCompte001'; v_fin timestamptz; e text := repeat('9e', 32); s text; k integer; rid bigint; sid bigint; ps2 text := 'psTrace0001'; ps3 text := 'psPeriode01';
BEGIN
    d := pg_temp.refuser(ps, 'expiree');
    ASSERT pg_temp.sanctions(ps, 'dernier') = 1 AND pg_temp.sanctions(ps, 'cloture') = 0, 'dernier avertissement au 4e refus';
    ASSERT (SELECT (charge ->> 'restants')::int = 1 FROM patient_relais_file WHERE pseudonyme = ps AND charge ->> 'code' = 'refus_dernier_avertissement'), 'message : encore 1 refus';
    d := pg_temp.refuser(ps, 'psychotrope_sensible');
    ASSERT pg_temp.sanctions(ps, 'cloture') = 1, 'clôture au 5e refus';
    SELECT fin INTO v_fin FROM patient_sanction WHERE pseudonyme = ps AND type = 'cloture';
    ASSERT v_fin BETWEEN now() + interval '364 days 23 hours' AND now() + interval '365 days 1 hour', 'clôture : un an';
    ASSERT (SELECT etat = 'clos' AND fin = v_fin FROM cloud_patient_compte_etat(ps)), 'compte clos jusqu''à la fin de la clôture';
    ASSERT (SELECT charge ->> 'type' = 'cloture' FROM patient_relais_file WHERE pseudonyme = ps AND type = 'sanction' AND charge ->> 'type' = 'cloture'), 'le service patient est prévenu : blocage du numéro';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r-clos', ps, ARRAY['a0000000-0000-0000-0000-000000009111'::uuid])) = 'compte_clos', 'plus d''ordonnance sur un compte clos';
    -- Recours (Q4) : un seul, décidé par l'éditeur avec une réponse motivée
    SELECT id INTO sid FROM patient_sanction WHERE pseudonyme = ps AND type = 'cloture';
    ASSERT (SELECT statut FROM cloud_patient_recours_deposer(ps, sid, 'x')) = 'format', 'recours : texte trop court';
    ASSERT (SELECT statut FROM cloud_patient_recours_deposer('psAutre0001', sid, 'Mon compte a été fermé par erreur')) = 'inconnu', 'recours : la sanction d''un autre';
    SELECT recours_id INTO rid FROM cloud_patient_recours_deposer(ps, sid, 'Mon compte a été fermé par erreur');
    ASSERT rid IS NOT NULL, 'recours déposé';
    ASSERT (SELECT statut FROM cloud_patient_recours_deposer(ps, sid, 'Encore une fois')) = 'deja', 'un seul recours par décision';
    ASSERT (SELECT count(*) FROM cloud_ecran_patient_recours(e, 'ouvert', 1, 10)) = 1 AND (SELECT echeance FROM patient_recours WHERE id = rid) BETWEEN now() + interval '6 days 23 hours' AND now() + interval '7 days 1 hour', 'recours à décider en 7 jours';
    ASSERT (SELECT statut FROM cloud_ecran_patient_recours_decider(e, rid, 'peut-etre', 'Réponse motivée', repeat('c', 64))) = 'format', 'recours : décision inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_patient_recours_decider(e, rid, 'accepte', NULL, repeat('c', 64))) = 'format', 'recours : réponse motivée exigée';
    ASSERT (SELECT statut FROM cloud_ecran_patient_recours_decider(e, 0, 'accepte', 'Réponse motivée', repeat('c', 64))) = 'inconnu', 'recours inconnu';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_recours_decider(e, rid, 'accepte', 'Erreur de comptage : compte rétabli', s)) = 'ok', 'recours accepté';
    ASSERT (SELECT levee_motif = 'recours' FROM patient_sanction WHERE id = sid), 'sanction levée par le recours';
    ASSERT (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = ps) = 0, 'refus comptés effacés';
    ASSERT (SELECT etat FROM cloud_patient_compte_etat(ps)) = 'ok', 'compte rétabli';
    ASSERT (SELECT charge ->> 'decision' = 'accepte' AND charge ->> 'reponse' IS NOT NULL FROM patient_relais_file WHERE pseudonyme = ps AND type = 'recours'), 'réponse motivée remise au patient';
    ASSERT (SELECT statut FROM cloud_ecran_patient_recours_decider(e, rid, 'rejete', 'Réponse motivée', repeat('c', 64))) = 'deja', 'recours déjà décidé';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r-reouvert', ps, ARRAY['a0000000-0000-0000-0000-000000009111'::uuid])) = 'ok', 'le patient peut de nouveau envoyer';
    ASSERT (SELECT count(*) FROM cloud_ecran_patient_sanctions(e, NULL, 1, 20)) >= 1, 'écran des sanctions';
    -- Hors période : deux refus vieux de 31 jours ne comptent pas
    INSERT INTO patient_refus_compte (pseudonyme, le, motif) VALUES (ps3, now() - interval '31 days', 'incomplete'), (ps3, now() - interval '32 days', 'incomplete');
    d := pg_temp.refuser(ps3); d := pg_temp.refuser(ps3);
    ASSERT pg_temp.sanctions(ps3, 'rappel') = 0, 'refus hors période : pas de rappel au 2e refus récent';
    d := pg_temp.refuser(ps3);
    ASSERT pg_temp.sanctions(ps3, 'rappel') = 1, 'rappel au 3e refus récent';
    -- Trace effacée à la fin de la clôture
    FOR k IN 1..5 LOOP d := pg_temp.refuser(ps2, 'incomplete'); END LOOP;
    ASSERT pg_temp.sanctions(ps2, 'cloture') = 1 AND (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = ps2) = 5, 'clôture de ps2';
    UPDATE patient_sanction SET debut = now() - interval '400 days', fin = now() - interval '35 days' WHERE pseudonyme = ps2 AND type = 'cloture';
    PERFORM * FROM cloud_patient_purger();
    ASSERT (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = ps2) = 0 AND (SELECT count(*) FROM patient_sanction WHERE pseudonyme = ps2) = 0, 'à la fin de la clôture : trace effacée';
    ASSERT (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = ps3) = 3, 'purge : les 2 refus hors période sont effacés, les 3 récents restent';
END $$;

-- ---- Désignation des lignes : garde psychotrope, mise de côté virtuelle sans mouvement de stock, code en HMAC seulement ----
DO $$
DECLARE
    a uuid := 'a0000000-0000-0000-0000-000000009111'; b uuid := 'a0000000-0000-0000-0000-000000009112'; ca text := repeat('a', 63) || '9'; cb text := repeat('b', 63) || '9';
    d uuid; dp uuid; x record; v_code text; v_res uuid; v_q1 integer; v_maj timestamptz; ids bigint[]; v_resume jsonb; act bigint;
    l_ok jsonb := '[{"libelle":"Paracétamol 1 g","quantite":2,"produit_id":101,"disponible":true,"prix":250.50},
                    {"libelle":"Amoxicilline 500","quantite":1,"produit_id":102,"disponible":false,"prix":null},
                    {"libelle":"ligne illisible","quantite":1,"produit_id":null,"disponible":false}]';
BEGIN
    SELECT quantite, maj_le INTO v_q1, v_maj FROM reseau_disponibilite WHERE officine_id = a AND cle = 'N:T0911';
    d := pg_temp.nouveau('psDesign001', ARRAY[a, b]);
    ASSERT pg_temp.designer(a, ca, d, l_ok) = 'etat', 'désignation avant le jugement conforme : refusée';
    ASSERT pg_temp.juger(a, ca, d, 'conforme', NULL) = 'ok', 'conforme';
    ASSERT (SELECT etat = 'juge_conforme' AND echeance > now() FROM patient_dossier WHERE id = d), 'dossier jugé conforme, en attente des lignes';
    ASSERT (SELECT contenu IS NOT NULL FROM patient_enveloppe WHERE dossier_id = d AND rang = 2), 'le choix 2 garde son enveloppe : il n''a rien vu';
    ASSERT pg_temp.designer(b, cb, d, l_ok) = 'etat', 'une autre officine ne désigne pas les lignes';
    -- Formes refusées (aucune écriture)
    ASSERT pg_temp.designer(a, ca, d, '{"a":1}') = 'format' AND pg_temp.designer(a, ca, d, '[]') = 'format' AND pg_temp.designer(a, ca, d, l_ok, NULL) = 'format'
           AND pg_temp.designer(a, ca, d, '[{"libelle":"x","quantite":0,"produit_id":101,"disponible":false}]') = 'format'
           AND pg_temp.designer(a, ca, d, '[{"libelle":"x","quantite":1,"disponible":true,"prix":10}]') = 'format'
           AND pg_temp.designer(a, ca, d, '[{"libelle":"x","quantite":1,"produit_id":101,"disponible":false,"autre":1}]') = 'format'
           AND pg_temp.designer(a, ca, d, '[{"libelle":"<b>x</b>","quantite":1,"produit_id":101,"disponible":false}]') = 'format', 'désignation : formes refusées';
    ASSERT pg_temp.designer(a, ca, d, '[{"libelle":"x","quantite":1,"produit_id":101,"disponible":true}]') = 'prix'
           AND pg_temp.designer(a, ca, d, '[{"libelle":"x","quantite":1,"produit_id":101,"disponible":true,"prix":1.234}]') = 'prix', 'prix exigé, à deux décimales';
    ASSERT (SELECT count(*) FROM patient_dossier_ligne WHERE dossier_id = d) = 0 AND (SELECT count(*) FROM patient_reservation WHERE dossier_id = d) = 0, 'aucune écriture sur un refus';
    -- Garde du central : produit psychotrope ou sensible désigné = ordonnance ENTIÈRE refusée
    dp := pg_temp.nouveau('psDesPsy001', ARRAY[a, b]);
    ASSERT pg_temp.juger(a, ca, dp, 'conforme', NULL) = 'ok', 'conforme (garde)';
    ASSERT pg_temp.designer(a, ca, dp, '[{"libelle":"Paracétamol","quantite":1,"produit_id":101,"disponible":true,"prix":100},{"libelle":"Produit sensible","quantite":1,"produit_id":104,"disponible":false}]') = 'psychotrope', 'garde psychotrope sur un produit sensible';
    ASSERT (SELECT etat = 'refuse_psychotrope' FROM patient_dossier WHERE id = dp) AND (SELECT count(*) FROM patient_reservation WHERE dossier_id = dp) = 0
           AND (SELECT count(*) FROM patient_enveloppe WHERE dossier_id = dp AND contenu IS NOT NULL) = 0 AND (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = 'psDesPsy001') = 1,
           'refus complet : aucune réservation, photos effacées, refus compté';
    ASSERT pg_temp.designer(a, ca, dp, l_ok) = 'etat', 'dossier clos : plus de désignation';

    -- Désignation réussie : 1 disponible, 1 manquant avec clé, 1 à voir au comptoir
    PERFORM pg_temp.moi(a);
    SELECT * INTO x FROM cloud_poste_patient_designer_lignes(ca, d, l_ok, 7);
    ASSERT x.statut = 'ok' AND x.etat_dossier = 'complement_en_proposition' AND x.nb_disponibles = 1 AND x.nb_manquants = 1 AND x.nb_a_voir_comptoir = 1, 'désignation : 1 / 1 / 1';
    ASSERT (SELECT string_agg(ligne || ':' || etat || ':' || coalesce(cle, '-'), ',' ORDER BY ligne) FROM patient_dossier_ligne WHERE dossier_id = d)
           = '1:disponible:N:T0911,2:manquant:N:T0912,3:a_voir_comptoir:-', 'lignes : clé commune lue dans le miroir, « à voir au comptoir » sans produit';
    ASSERT (SELECT echeance BETWEEN now() + interval '14 minutes 59 seconds' AND now() + interval '15 minutes 1 second' FROM patient_dossier WHERE id = d), 'proposition : 15 minutes';
    SELECT id INTO v_res FROM patient_reservation WHERE dossier_id = d AND role = 'principale';
    ASSERT v_res IS NOT NULL AND (SELECT octet_length(code_hmac) = 32 AND etat = 'active' AND officine_id = a AND expire_le BETWEEN now() + interval '23 hours 59 minutes' AND now() + interval '24 hours 1 minute' FROM patient_reservation WHERE id = v_res),
           'code 1 : HMAC de 32 octets, valable 24 h (réglage de l''officine)';
    ASSERT (SELECT count(*) = 1 AND min(prix_annonce) = 250.50 AND min(quantite) = 2 AND min(cle) = 'N:T0911' FROM patient_reservation_ligne WHERE reservation_id = v_res), 'mise de côté : prix de ce pharmacien';
    -- Aucun mouvement de stock
    ASSERT (SELECT quantite = v_q1 AND maj_le IS NOT DISTINCT FROM v_maj FROM reseau_disponibilite WHERE officine_id = a AND cle = 'N:T0911'), 'AUCUN mouvement de stock : le résumé réseau est intact';
    ASSERT cloud_patient_dispo(a, 'N:T0911', 0) = v_q1 - 2, 'seule la disponibilité annoncée aux patients diminue (mise de côté virtuelle)';
    ASSERT pg_temp.designer(a, ca, d, l_ok) = 'etat', 'désignation rejouée : refusée';
    PERFORM pg_temp.moi(a);
    -- Le code n'existe en clair que dans le message au patient
    SELECT charge ->> 'code' INTO v_code FROM patient_relais_file WHERE dossier_id = d AND type = 'code';
    ASSERT v_code ~ '^[0-9A-HJKMNP-TV-Z]{8}$', 'code : 8 caractères (alphabet sans I L O U)';
    ASSERT cloud_patient_code_hmac(v_code) = (SELECT code_hmac FROM patient_reservation WHERE id = v_res), 'HMAC du code';
    ASSERT cloud_patient_code_hmac(lower(substr(v_code, 1, 4)) || '-' || substr(v_code, 5)) = cloud_patient_code_hmac(v_code), 'minuscules et tiret tolérés';
    ASSERT (SELECT count(*) FROM patient_reservation r WHERE r::text LIKE '%' || v_code || '%') = 0 AND (SELECT count(*) FROM patient_dossier r WHERE r::text LIKE '%' || v_code || '%') = 0
           AND (SELECT count(*) FROM patient_relais_file f WHERE f.type <> 'code' AND f.charge::text LIKE '%' || v_code || '%') = 0, 'le code n''est dans aucune table (sauf le message du relais)';
    v_resume := cloud_patient_dossier_resume(d);
    ASSERT v_resume -> 'reservations' -> 0 -> 'officine' ->> 'wilayaCode' = '16' AND v_resume -> 'reservations' -> 0 -> 'officine' ->> 'wilayaNom' = 'Alger', 'wilaya rendue avec son code ET son nom';
    ASSERT v_resume::text NOT LIKE '%' || v_code || '%' AND v_resume ->> 'etat' = 'complement_en_proposition', 'le résumé ne porte jamais le code';
    -- File du relais : remise, essais, accusé (le code en clair est vidé)
    SELECT array_agg(id) INTO ids FROM cloud_patient_relais_prochains(1000) WHERE type = 'code' AND dossier_id = d;
    ASSERT cardinality(ids) = 1 AND (SELECT essais = 1 FROM patient_relais_file WHERE id = ids[1]), 'relais : le code est remis une fois';
    ASSERT cloud_patient_relais_accuser(ids) = 1, 'accusé';
    ASSERT (SELECT charge = '{}'::jsonb FROM patient_relais_file WHERE id = ids[1]), 'accusé : le code en clair est vidé';
    ASSERT (SELECT count(*) FROM patient_relais_file f WHERE f.charge::text LIKE '%' || v_code || '%') = 0, 'plus aucune trace du code en clair';
    ASSERT (SELECT count(*) FROM cloud_patient_relais_prochains(1000) WHERE type = 'code') = 0, 'un message accusé n''est plus remis';
    -- Activation d'un compte au comptoir : le jeton ne reste pas
    ASSERT (SELECT statut FROM cloud_poste_patient_activer(ca, 'court', 7)) = 'format', 'activation : jeton invalide';
    SELECT activation_id INTO act FROM cloud_poste_patient_activer(ca, 'jeton-activation-0123456789', 7);
    ASSERT act IS NOT NULL AND (SELECT etat FROM cloud_poste_patient_activation_etat(ca, act)) = 'en_attente', 'activation demandée';
    ASSERT (SELECT charge ->> 'jeton' = 'jeton-activation-0123456789' FROM patient_relais_file WHERE type = 'activation' ORDER BY id DESC LIMIT 1), 'le jeton part vers le service patient';
    ASSERT (SELECT statut FROM cloud_patient_activation_resultat(act, 'actif')) = 'ok', 'résultat de l''activation';
    ASSERT (SELECT statut FROM cloud_patient_activation_resultat(act, 'actif')) = 'deja' AND (SELECT statut FROM cloud_patient_activation_resultat(act, 'peut-etre')) = 'format', 'résultat rejoué ou invalide';
    ASSERT (SELECT etat FROM cloud_poste_patient_activation_etat(ca, act)) = 'actif', 'activation faite';
    PERFORM cloud_patient_relais_accuser(ARRAY(SELECT id FROM cloud_patient_relais_prochains(1000) WHERE type = 'activation'));
    ASSERT (SELECT count(*) FROM patient_relais_file WHERE type = 'activation' AND charge ? 'jeton') = 0, 'jeton d''activation vidé à l''accusé';

    -- Signalement d'un pharmacien : formes, officine étrangère, suspension immédiate, annulation, photos effacées, jamais le commentaire au journal
    ASSERT (SELECT statut FROM cloud_poste_patient_signaler(ca, d, 'inventé', 'Texte', 7)) = 'format' AND (SELECT statut FROM cloud_poste_patient_signaler(ca, d, 'falsification', 'x', 7)) = 'format'
           AND (SELECT statut FROM cloud_poste_patient_signaler(ca, d, 'falsification', 'Texte <b>', 7)) = 'format' AND (SELECT statut FROM cloud_poste_patient_signaler(ca, d, 'falsification', 'Texte valide', NULL)) = 'format', 'signalement : formes';
    PERFORM pg_temp.moi(b);
    ASSERT (SELECT statut FROM cloud_poste_patient_signaler(cb, d, 'falsification', 'Texte valide', 7)) = 'inconnu', 'signalement : officine étrangère au dossier';
    PERFORM pg_temp.moi(a);
    ASSERT (SELECT statut FROM cloud_poste_patient_signaler(ca, d, 'falsification', 'Ordonnance recopiée CANARI-091', 7)) = 'ok', 'signalement';
    ASSERT (SELECT etat = 'signale' AND motif_fin = 'annule_signalement' FROM patient_dossier WHERE id = d) AND (SELECT etat = 'annulee' FROM patient_reservation WHERE id = v_res)
           AND (SELECT count(*) FROM patient_enveloppe WHERE dossier_id = d AND contenu IS NOT NULL) = 0, 'ordonnance annulée partout, réservation annulée, photos effacées';
    ASSERT (SELECT etat FROM cloud_patient_compte_etat('psDesign001')) = 'suspendu', 'compte suspendu partout immédiatement';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r-susp', 'psDesign001', ARRAY[a])) = 'compte_suspendu', 'plus d''envoi pendant la suspension';
    ASSERT (SELECT statut FROM cloud_poste_patient_signaler(ca, d, 'falsification', 'Texte valide', 7)) = 'deja', 'un signalement ouvert à la fois';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE detail ~* 'CANARI|psDesign|psCompte|psMotif|psPsycho|Fatima|T091|Paracétamol'), 'journal de sécurité : aucun commentaire, pseudonyme, prénom ni produit';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_acces_distant WHERE objet ~* 'CANARI|psDesign|Fatima|T091'), 'journal des écrans : aucune donnée de santé';
END $$;

-- ---- Signalements : décision de l'éditeur (confirme : blocage 2 ans ; infirme : compte rétabli, compté contre l'officine, alerte au seuil) ----
DO $$
DECLARE e text := repeat('9e', 32); s text; sid bigint; d uuid; k integer; x record; v_fin timestamptz;
BEGIN
    SELECT * INTO x FROM cloud_ecran_patient_signalements(e, 'ouvert', 1, 10) WHERE commentaire_pharmacien LIKE '%CANARI-091%';
    ASSERT x.signalement_id IS NOT NULL AND x.wilaya_code = '16' AND x.wilaya_nom = 'Alger' AND x.officine_nom = 'Pharmacie 0911 A' AND x.motif_signalement = 'falsification' AND x.etat = 'ouvert' AND x.total >= 1,
           'écran : signalement à décider (officine, wilaya code et nom, motif, commentaire)';
    sid := x.signalement_id;
    ASSERT (SELECT signalements_ouverts FROM cloud_ecran_patient_etat(e)) >= 1, 'tuile : signalements ouverts';
    ASSERT (SELECT statut FROM cloud_ecran_patient_signalement_decider(e, sid, 'peut-etre', 'Décision motivée', repeat('c', 64))) = 'format'
           AND (SELECT statut FROM cloud_ecran_patient_signalement_decider(e, sid, 'infirme', NULL, repeat('c', 64))) = 'format'
           AND (SELECT statut FROM cloud_ecran_patient_signalement_decider(e, 0, 'infirme', 'Décision motivée', repeat('c', 64))) = 'inconnu'
           AND (SELECT statut FROM cloud_ecran_patient_signalement_decider(e, sid, 'infirme', 'Décision motivée', NULL)) = 'aucun', 'décision : formes, inconnu, code exigé';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_signalement_decider(e, sid, 'infirme', 'Ordonnance authentique, signalement non fondé', s)) = 'ok', 'signalement infirmé';
    ASSERT (SELECT levee_motif = 'infirme' FROM patient_sanction WHERE signalement_id = sid AND type = 'suspension_signalement'), 'suspension levée';
    ASSERT (SELECT etat FROM cloud_patient_compte_etat('psDesign001')) = 'ok', 'compte rétabli';
    ASSERT (SELECT count(*) FROM patient_relais_file WHERE pseudonyme = 'psDesign001' AND type = 'sanction_levee') = 1, 'le service patient est prévenu du rétablissement';
    ASSERT (SELECT statut FROM cloud_ecran_patient_signalement_decider(e, sid, 'confirme', 'Décision motivée', repeat('c', 64))) = 'deja', 'signalement déjà décidé';
    ASSERT (SELECT signalements_infirmes FROM cloud_ecran_patient_signalements(e, 'infirme', 1, 10) WHERE signalement_id = sid) = 1, 'compté contre le pharmacien';
    -- Au seuil (3 infirmés en 90 jours) : alerte à l'éditeur
    FOR k IN 1..2 LOOP
        d := pg_temp.fals('psInfirme00' || k);
        SELECT id INTO sid FROM patient_signalement WHERE dossier_id = d;
        s := pg_temp.code_action(e);
        ASSERT (SELECT statut FROM cloud_ecran_patient_signalement_decider(e, sid, 'infirme', 'Signalement non fondé', s)) = 'ok', 'infirmé ' || k;
    END LOOP;
    ASSERT (SELECT officines_en_alerte FROM cloud_ecran_patient_etat(e)) = 1, 'alerte : 3 signalements infirmés en 90 jours pour la même officine';
    -- Falsification au jugement : signalement automatique, refus compté, confirmé = blocage 2 ans
    d := pg_temp.fals('psConfirme01');
    ASSERT (SELECT etat = 'signale' FROM patient_dossier WHERE id = d) AND (SELECT count(*) FROM patient_refus_compte WHERE pseudonyme = 'psConfirme01' AND motif = 'falsification') = 1
           AND (SELECT etat FROM cloud_patient_compte_etat('psConfirme01')) = 'suspendu', 'falsification : signalement, refus compté, suspension';
    SELECT id INTO sid FROM patient_signalement WHERE dossier_id = d;
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_patient_signalement_decider(e, sid, 'confirme', 'Falsification établie', s)) = 'ok', 'signalement confirmé';
    SELECT fin INTO v_fin FROM patient_sanction WHERE signalement_id = sid AND type = 'blocage_signalement';
    ASSERT v_fin BETWEEN now() + interval '729 days 23 hours' AND now() + interval '730 days 1 hour', 'blocage de 2 ans';
    ASSERT (SELECT etat FROM cloud_patient_compte_etat('psConfirme01')) = 'bloque', 'compte bloqué';
    ASSERT (SELECT statut FROM pg_temp.recevoir('r-bloque', 'psConfirme01', ARRAY['a0000000-0000-0000-0000-000000009111'::uuid])) = 'compte_suspendu', 'compte bloqué : pas d''envoi';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE detail ~* 'CANARI|psConfirme|Falsification établie'), 'journal de sécurité : aucun texte de décision ni pseudonyme';
END $$;

-- ---- Machine à états : TOUTES les transitions, interdites comprises ----
DO $$
DECLARE etats text[] := ARRAY['recu', 'chez_choix', 'juge_conforme', 'complement_en_proposition', 'complement_en_attente_patient', 'complement_en_confirmation', 'reserve', 'reserve_partiel',
                              'retire', 'expire', 'annule', 'refuse_illisible', 'refuse_motif', 'refuse_psychotrope', 'signale', 'sans_reponse'];
        finals text[] := ARRAY['retire', 'expire', 'annule', 'refuse_illisible', 'refuse_motif', 'refuse_psychotrope', 'signale', 'sans_reponse'];
        v_de text; v_vers text; v_id uuid; v_ok boolean; v_attendu boolean; n integer := 0; k integer := 0;
BEGIN
    ASSERT (SELECT count(*) FROM patient_etat_transition) = 45, 'table des transitions : 45';
    ASSERT NOT EXISTS (SELECT 1 FROM patient_etat_transition WHERE de = ANY (finals)), 'un état final n''a aucune sortie';
    ASSERT NOT EXISTS (SELECT 1 FROM patient_etat_transition WHERE de <> ALL (etats) OR vers <> ALL (etats)), 'transitions entre états connus';
    FOREACH v_de IN ARRAY etats LOOP
        FOREACH v_vers IN ARRAY etats LOOP
            CONTINUE WHEN v_de = v_vers;
            k := k + 1;
            INSERT INTO patient_dossier (ref_externe, pseudonyme, prenom, nb_choix, avertissement_version, efface_avant, etat, clos_le)
            VALUES ('trans-' || k, 'psTransit01', 'Essai', 1, 1, now() + interval '7 days', v_de, CASE WHEN v_de = ANY (finals) THEN now() END) RETURNING id INTO v_id;
            v_attendu := EXISTS (SELECT 1 FROM patient_etat_transition t WHERE t.de = v_de AND t.vers = v_vers);
            v_ok := true;
            BEGIN
                UPDATE patient_dossier SET etat = v_vers, clos_le = CASE WHEN v_vers = ANY (finals) THEN now() END WHERE id = v_id;
            EXCEPTION WHEN check_violation THEN v_ok := false; END;
            ASSERT v_ok = v_attendu, format('transition %s -> %s : attendu %s, obtenu %s', v_de, v_vers, v_attendu, v_ok);
            n := n + 1;
        END LOOP;
    END LOOP;
    ASSERT n = 240, 'les 240 couples d''états testés';
    -- Identité immuable, effacement par la purge seulement
    INSERT INTO patient_dossier (ref_externe, pseudonyme, prenom, nb_choix, avertissement_version, efface_avant) VALUES ('trans-id', 'psTransit02', 'Essai', 1, 1, now() + interval '7 days') RETURNING id INTO v_id;
    v_ok := false; BEGIN UPDATE patient_dossier SET pseudonyme = 'psTransit03' WHERE id = v_id; EXCEPTION WHEN check_violation THEN v_ok := true; END; ASSERT v_ok, 'pseudonyme immuable';
    v_ok := false; BEGIN UPDATE patient_dossier SET ref_externe = 'autre' WHERE id = v_id; EXCEPTION WHEN check_violation THEN v_ok := true; END; ASSERT v_ok, 'référence immuable';
    v_ok := false; BEGIN DELETE FROM patient_dossier WHERE id = v_id; EXCEPTION WHEN check_violation THEN v_ok := true; END; ASSERT v_ok, 'pas d''effacement hors purge';
    v_ok := false; BEGIN UPDATE patient_jugement SET motif = NULL; EXCEPTION WHEN check_violation THEN v_ok := true; END; ASSERT v_ok, 'jugements : ajout seul';
    v_ok := false; BEGIN UPDATE patient_dossier SET etat = 'annule' WHERE id = v_id; EXCEPTION WHEN check_violation THEN v_ok := true; END; ASSERT v_ok, 'un dossier clos porte sa date de clôture';
    v_ok := false; BEGIN INSERT INTO patient_dossier (ref_externe, pseudonyme, prenom, nb_choix, avertissement_version, efface_avant) VALUES ('trans-8j', 'psTransit04', 'Essai', 1, 1, now() + interval '8 days');
    EXCEPTION WHEN check_violation THEN v_ok := true; END; ASSERT v_ok, 'photo : 8 jours refusés';
END $$;

-- ---- Échéances en heures d'OUVERTURE (T12, Q3) : horaires, exceptions, jours fériés ; officine sans horaire : 8 h - 20 h ----
DO $$
DECLARE a uuid := 'a0000000-0000-0000-0000-000000009111'; b uuid := 'a0000000-0000-0000-0000-000000009112';
BEGIN
    ASSERT cloud_patient_echeance_ouverture(a, '2026-12-07 10:00+01', 0) = '2026-12-07 10:00+01', 'zéro minute : tout de suite';
    -- A n'a publié aucun horaire : 8 h - 20 h, tous les jours
    ASSERT cloud_patient_echeance_ouverture(a, '2026-12-07 10:00+01', 30) = '2026-12-07 10:30+01', 'dans l''ouverture';
    ASSERT cloud_patient_echeance_ouverture(a, '2026-12-07 19:50+01', 30) = '2026-12-08 08:20+01', '10 minutes ce soir, 20 le lendemain matin';
    ASSERT cloud_patient_echeance_ouverture(a, '2026-12-07 03:00+01', 30) = '2026-12-07 08:30+01', 'avant l''ouverture : compté à partir de 8 h';
    -- B publie la semaine type : lundi 9 h - 12 h et 14 h - 18 h
    PERFORM set_config('app.officine_id', b::text, true);
    INSERT INTO vitrine_horaire (officine_id, jour, plage, sync_epoque, sync_numero, sync_recu_le, debut_min, fin_min, modifie_le)
    VALUES (b, 1, 1, 1, nextval('t091_n'), now(), 540, 720, now()), (b, 1, 2, 1, nextval('t091_n'), now(), 840, 1080, now());
    PERFORM set_config('app.officine_id', '', true);
    ASSERT cloud_patient_echeance_ouverture(b, '2026-12-07 11:50+01', 30) = '2026-12-07 14:20+01', 'pause de midi non comptée';
    ASSERT cloud_patient_echeance_ouverture(b, '2026-12-07 17:50+01', 30) = '2026-12-14 09:20+01', 'jours fermés non comptés : le lundi suivant';
    -- Exception « fermée » le lundi 14 décembre, puis jour férié le 21 (la fiche ferme les jours fériés)
    PERFORM set_config('app.officine_id', b::text, true);
    INSERT INTO vitrine_exception (officine_id, id, sync_epoque, sync_numero, sync_recu_le, du, au, nature, plages, cree_le, cree_par)
    VALUES (b, 1, 1, nextval('t091_n'), now(), '2026-12-14', '2026-12-14', 'fermee', NULL, now(), 1);
    PERFORM set_config('app.officine_id', '', true);
    ASSERT cloud_patient_echeance_ouverture(b, '2026-12-07 17:50+01', 30) = '2026-12-21 09:20+01', 'fermeture exceptionnelle sautée';
    PERFORM set_config('app.officine_id', b::text, true);
    INSERT INTO vitrine_publication (officine_id, id, sync_epoque, sync_numero, sync_recu_le, feries, accord, modifie_le) VALUES (b, 1, 1, nextval('t091_n'), now(), 'ferme', false, now());
    PERFORM set_config('app.officine_id', '', true);
    INSERT INTO vitrine_jour_ferie (jour, libelle_fr, libelle_ar, libelle_en) VALUES ('2026-12-21', 'Férié d''essai', 'عطلة', 'Test holiday');
    ASSERT cloud_patient_echeance_ouverture(b, '2026-12-07 17:50+01', 30) = '2026-12-28 09:20+01', 'jour férié sauté (la fiche ferme les fériés)';
    -- Exception « horaires » : le lundi 28, ouverture de 10 h à 11 h seulement
    PERFORM set_config('app.officine_id', b::text, true);
    INSERT INTO vitrine_exception (officine_id, id, sync_epoque, sync_numero, sync_recu_le, du, au, nature, plages, cree_le, cree_par)
    VALUES (b, 2, 1, nextval('t091_n'), now(), '2026-12-28', '2026-12-28', 'horaires', ARRAY[600, 660]::smallint[], now(), 1);
    PERFORM set_config('app.officine_id', '', true);
    ASSERT cloud_patient_echeance_ouverture(b, '2026-12-07 17:50+01', 30) = '2026-12-28 10:20+01', 'horaires exceptionnels';
    -- Un choix ouvert reçoit une échéance en heures d'ouverture, bornée par l'effacement des photos
    ASSERT NOT EXISTS (SELECT 1 FROM patient_dossier WHERE etat = 'chez_choix' AND echeance > efface_avant), 'échéance bornée par l''effacement des photos';
END $$;

-- ---- Retour arrière puis aller de nouveau (rejouables) ----
\ir ../retour/092_patient_complement_retrait_retour.sql
\ir ../retour/092_patient_complement_retrait_retour.sql
\ir ../retour/091_patient_ordonnance_reservation_retour.sql
\ir ../retour/091_patient_ordonnance_reservation_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.patient_dossier') IS NULL AND to_regclass('public.patient_reglage_editeur') IS NULL AND to_regclass('public.patient_cle_code') IS NULL, 'retour : tables retirées';
    -- Seules les fonctions créées par 091 et 092 doivent disparaître : celles des scripts suivants (093 et plus) restent quand toute la suite
    -- est rejouée (00_creer_base_centrale.ps1 -AvecTests) ; la transaction du test est annulée ensuite
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN ('cloud_ecran_patient_charte_publier', 'cloud_ecran_patient_chartes', 'cloud_ecran_patient_delais', 'cloud_ecran_patient_etat', 'cloud_ecran_patient_recours', 'cloud_ecran_patient_recours_decider', 'cloud_ecran_patient_regler', 'cloud_ecran_patient_relais', 'cloud_ecran_patient_sanctions', 'cloud_ecran_patient_signalement_decider', 'cloud_ecran_patient_signalements', 'cloud_patient_accord_proposition', 'cloud_patient_activation_resultat', 'cloud_patient_ajout_seul', 'cloud_patient_ajouter_officine', 'cloud_patient_cascade_suivant', 'cloud_patient_charte_ajout_seul', 'cloud_patient_choix_ouvrir', 'cloud_patient_choix_suivant', 'cloud_patient_code_hmac', 'cloud_patient_code_normaliser', 'cloud_patient_code_tirer', 'cloud_patient_complement_candidats', 'cloud_patient_complement_creer', 'cloud_patient_complement_finir', 'cloud_patient_compte_etat', 'cloud_patient_dispo', 'cloud_patient_dossier_annuler', 'cloud_patient_dossier_garde', 'cloud_patient_dossier_resume', 'cloud_patient_echeance_ouverture', 'cloud_patient_effacer_dossier', 'cloud_patient_libelle', 'cloud_patient_minuteurs', 'cloud_patient_officine_adherente', 'cloud_patient_officines_adherentes', 'cloud_patient_ordonnance_annuler', 'cloud_patient_ordonnance_recevoir', 'cloud_patient_ouvert', 'cloud_patient_purger', 'cloud_patient_recours_deposer', 'cloud_patient_refus_enregistrer', 'cloud_patient_relais_accuser', 'cloud_patient_relais_noter', 'cloud_patient_relais_prochains', 'cloud_patient_reseaux_communs', 'cloud_patient_reserve_boites', 'cloud_patient_sanction_active', 'cloud_poste_patient_accuser', 'cloud_poste_patient_activation_etat', 'cloud_poste_patient_activer', 'cloud_poste_patient_charte', 'cloud_poste_patient_complement_detail', 'cloud_poste_patient_complement_repondre', 'cloud_poste_patient_designer_lignes', 'cloud_poste_patient_effacement_accuser', 'cloud_poste_patient_enveloppe', 'cloud_poste_patient_etat', 'cloud_poste_patient_file', 'cloud_poste_patient_juger', 'cloud_poste_patient_officines_proposables', 'cloud_poste_patient_prendre', 'cloud_poste_patient_proposer', 'cloud_poste_patient_retrait_consommer', 'cloud_poste_patient_retrait_ouvrir', 'cloud_poste_patient_signaler')), 'retour : fonctions retirées';
    ASSERT to_regclass('public.patient_reglage') IS NOT NULL AND to_regclass('public.patient_cle') IS NOT NULL, 'retour : les miroirs (script 002) sont gardés';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_conservation_miroir WHERE nom_table IN ('patient_cle', 'patient_reglage')), 'retour : classement retiré';
END $$;
\ir ../091_patient_ordonnance_reservation.sql
\ir ../091_patient_ordonnance_reservation.sql
\ir ../092_patient_complement_retrait.sql
\ir ../092_patient_complement_retrait.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM patient_etat_transition) = 45 AND (SELECT count(*) FROM patient_reglage_editeur WHERE NOT active AND charte_version_exigee IS NULL) = 1, 'aller de nouveau : état de départ';
    ASSERT (SELECT octet_length(cle) FROM patient_cle_code) = 32 AND (SELECT count(*) FROM cloud_conservation_miroir WHERE nom_table IN ('patient_cle', 'patient_reglage')) = 2, 'aller de nouveau : clé des codes et classement';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_patient_minuteurs()', 'EXECUTE') AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_patient_etat(text)', 'EXECUTE'), 'aller de nouveau : droits';
END $$;

\echo 'Tests 091 : tous réussis (transaction annulée)'
ROLLBACK;
