-- =====================================================================
-- Tests du script 053 (réseau d'officines RS3c : signalements, paliers, votes, plaintes, sanctions), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/053_reseau_votes_plaintes_sanctions_tests.sql
-- Droits ; signalements automatiques et paliers (rappel, suspension, vote d'expulsion) ; vote secret, droit de réponse, majorité hors
-- membre visé, échéance, exclusion de 6 mois ; pas de vote à deux membres ; intitulé et visibilité ; plaintes confirmée, infirmée, non
-- vérifiable, V3 ; dossier d'un réseau par défaut décidé par l'éditeur ; notifications « reseau_message » valables ; ajout seul.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;
-- Détection des abus suspendue ou rétablie sur le journal : table reseau_consultation_detail depuis le script 069 (avant : reseau_consultation)
CREATE FUNCTION pg_temp.detection(p_active boolean) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    EXECUTE format('ALTER TABLE %I %s TRIGGER trg_reseau_consultation_detecter',
        CASE WHEN to_regclass('public.reseau_consultation_detail') IS NULL THEN 'reseau_consultation' ELSE 'reseau_consultation_detail' END,
        CASE WHEN p_active THEN 'ENABLE' ELSE 'DISABLE' END);
END $$;

DO $$ BEGIN
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_vote_bulletin', 'SELECT'), 'bulletins : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_signalement', 'SELECT'), 'signalements : aucun droit direct';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_reseau_voter(text, uuid, bigint, text, text)', 'EXECUTE'), 'vote pour les écrans';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_editeur_reseau_decider(text, bigint, text, text, text)', 'EXECUTE'), 'décision pour les écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_reseau_signaler(text, uuid, text, text, integer, date, bigint)', 'EXECUTE'), 'fonction interne';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_titulaire_reseau_votes(text, uuid)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_ordre_central_type') LIKE '%''reseau_message''%'
       AND (SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_ordre_central_type') LIKE '%''referentiel''%', 'type ajouté, types existants gardés';
    ASSERT cloud_reseau_message_controle('{"format":"reseau-message-v1","sujet":"rappel","texte":"Voir www.exemple.com"}') = 'lien', 'lien refusé';
END $$;

-- Officines A, B, C, D d'un même titulaire (droit « ordres »), charte signée ; éditeur ; réseau d'entraide A, B, C
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000531', 'Essai 0531 A'), ('bbbbbbbb-0000-0000-0000-000000000531', 'Essai 0531 B'),
    ('cccccccc-0000-0000-0000-000000000531', 'Essai 0531 C'), ('dddddddd-0000-0000-0000-000000000531', 'Essai 0531 D');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t531', 'Titulaire 0531', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't531@exemple.invalid', 'tests 053');
    PERFORM cloud_compte_distant_creer('editeur.e531', 'Éditeur 0531', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e531@exemple.invalid', 'tests 053');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, o.id, 'tests 053', ARRAY['consulter', 'journal_acces', 'ordres', CASE WHEN EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%') THEN 'reseaux' ELSE 'ordres' END] FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t531' AND o.libelle LIKE 'Essai 0531 %';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('53', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.t531';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('5e', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'editeur.e531';
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c WHERE o.libelle LIKE 'Essai 0531 %' AND c.identifiant = 'titulaire.t531';
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT 'eeeeeeee-0000-0000-0000-000000000531', 'Entraide Essai 531', 'entraideessai531', 'public', 'aaaaaaaa-0000-0000-0000-000000000531', id
FROM compte_distant WHERE identifiant = 'titulaire.t531';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT 'eeeeeeee-0000-0000-0000-000000000531', o.id, c.id FROM officine o, compte_distant c
WHERE o.id IN ('aaaaaaaa-0000-0000-0000-000000000531', 'bbbbbbbb-0000-0000-0000-000000000531', 'cccccccc-0000-0000-0000-000000000531') AND c.identifiant = 'titulaire.t531';
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, 'sous_reseaux', true, 'oui_non', true, true, 5, NULL, 50 FROM officine o WHERE o.libelle LIKE 'Essai 0531 %';

CREATE FUNCTION pg_temp.code(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.messages(p_officine uuid, p_sujet text) RETURNS integer LANGUAGE plpgsql AS $$
DECLARE n integer;
BEGIN
    PERFORM set_config('app.officine_id', p_officine::text, true);
    SELECT count(*) INTO n FROM ordre_central o WHERE o.officine_id = p_officine AND o.type = 'reseau_message' AND o.donnees ->> 'sujet' = p_sujet
                                                AND cloud_reseau_message_controle(o.donnees) IS NULL AND o.origine = 'console';
    PERFORM set_config('app.officine_id', '', true);
    RETURN n;
END $$;

-- 1er signalement de A (essais de quantités) : rappel à l'ordre et notification ; 2e (limites sur 3 jours) : suspension 7 jours
DO $$
DECLARE r text := 'entraide:eeeeeeee-0000-0000-0000-000000000531'; a uuid := 'aaaaaaaa-0000-0000-0000-000000000531'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000531';
BEGIN
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau)
    SELECT a, b, 'sous_reseaux', 'N:X531', q, 'indisponible', r FROM generate_series(1, 4) q;
    ASSERT (SELECT palier FROM reseau_signalement WHERE officine_id = a AND regle = 'essais_quantites') = 'rappel', '1er signalement : rappel';
    ASSERT pg_temp.messages(a, 'rappel') = 1, 'rappel notifié au poste';
    ASSERT NOT cloud_reseau_suspendu(a, r), 'pas encore suspendu';
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, le)
    SELECT a, b, 'sous_reseaux', 'N:Y531', 1, 'limite', r, now() - make_interval(days => d) FROM generate_series(0, 2) d;
    ASSERT (SELECT palier FROM reseau_signalement WHERE officine_id = a AND regle = 'limites') = 'suspension', '2e signalement en 30 jours : suspension';
    ASSERT cloud_reseau_suspendu(a, r), 'recherches suspendues 7 jours dans ce réseau';
    ASSERT pg_temp.messages(a, 'suspension') = 1, 'suspension notifiée';
    -- 3e (plainte confirmée ; script 077 : la recherche sans réciprocité n'est plus signalée) : vote d'expulsion ouvert par les paliers, A prévenu
    UPDATE reseau_cercle SET actif = false WHERE officine_id = a AND cercle = 'sous_reseaux';
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau)
    VALUES (a, b, 'sous_reseaux', 'N:Z531', 1, 'indisponible', r);
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_signalement WHERE officine_id = a AND regle = 'sans_reciprocite'), '077 : recherche sans partage jamais signalée';
    PERFORM cloud_reseau_signaler(r, a, 'plainte', 'plainte confirmée (essai)', 1, current_date, NULL);
    ASSERT (SELECT palier FROM reseau_signalement WHERE officine_id = a AND regle = 'plainte') = 'vote', '3e : vote d''expulsion';
    ASSERT EXISTS (SELECT 1 FROM reseau_vote WHERE vise_officine = a AND statut = 'ouvert' AND origine = 'paliers'), 'vote ouvert';
    ASSERT pg_temp.messages(a, 'vote') = 1, 'vote notifié au membre visé';
END $$;

-- Vote : A ne vote pas sur sa propre expulsion, répond ; B et C votent « pour » ; bulletins secrets ; échéance : exclusion de 6 mois
DO $$
DECLARE j text := repeat('53', 32); a uuid := 'aaaaaaaa-0000-0000-0000-000000000531'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000531';
        c uuid := 'cccccccc-0000-0000-0000-000000000531'; e uuid := 'eeeeeeee-0000-0000-0000-000000000531'; v bigint; x record;
BEGIN
    SELECT id INTO v FROM reseau_vote WHERE vise_officine = a AND statut = 'ouvert';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_voter(j, a, v, 'contre', pg_temp.code(j))) = 'vise', 'pas de vote sur sa propre expulsion';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_repondre_vote(j, b, v, 'réponse', pg_temp.code(j))) = 'pas_vise', 'réponse du visé seulement';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_repondre_vote(j, a, v, 'Je conteste ces faits.', pg_temp.code(j))) = 'ok', 'droit de réponse';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_voter(j, b, v, 'pour', pg_temp.code(j))) = 'ok', 'vote de B';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_voter(j, b, v, 'contre', pg_temp.code(j))) = 'deja_vote', 'un seul bulletin';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_voter(j, c, v, 'pour', pg_temp.code(j))) = 'ok', 'vote de C';
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_votes(j, b) y WHERE y.vote_id = v;
    ASSERT x.pour IS NULL AND x.a_vote AND NOT x.peut_voter AND x.reponse = 'Je conteste ces faits.', 'vote ouvert : aucun total publié, réponse lue par tous';
    UPDATE reseau_vote SET echeance = now() - interval '1 second' WHERE id = v;
    PERFORM cloud_reseau_clore_votes();
    ASSERT (SELECT statut || ':' || pour || '/' || contre || '/' || votants_possibles FROM reseau_vote WHERE id = v) = 'adopte:2/0/2', 'majorité hors membre visé';
    ASSERT NOT cloud_reseau_membre(a, e), 'A exclu';
    ASSERT cloud_reseau_exclu(a, 'entraide:' || e) AND cloud_entraide_peut_demander(a, e) = 'exclu', 'nouvelle demande impossible 6 mois';
    ASSERT pg_temp.messages(a, 'exclusion') = 1, 'exclusion notifiée';
    ASSERT (SELECT dissous_le FROM reseau_entraide WHERE id = e) IS NULL, 'B et C restent : réseau gardé';
    -- À deux membres : pas de vote
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, b, e, 'visibilite', NULL, 'prive', NULL, NULL, pg_temp.code(j))) = 'petit', 'pas de vote à deux';
END $$;

-- D entre ; visibilité adoptée, intitulé rejeté faute de majorité, expulsion rejetée (1 pour sur 2 votants possibles)
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT 'eeeeeeee-0000-0000-0000-000000000531', 'dddddddd-0000-0000-0000-000000000531', id FROM compte_distant WHERE identifiant = 'titulaire.t531';
-- Rappel à l'ordre ancien de D dans ce réseau (script 060 : pas d'expulsion proposée sans rappel préalable)
INSERT INTO reseau_signalement (reseau, officine_id, regle, faits, nombre, jour, palier, cree_le)
VALUES ('entraide:eeeeeeee-0000-0000-0000-000000000531', 'dddddddd-0000-0000-0000-000000000531', 'limites', 'essai', 3, current_date - 40, 'rappel', now() - interval '40 days');
DO $$
DECLARE j text := repeat('53', 32); b uuid := 'bbbbbbbb-0000-0000-0000-000000000531'; c uuid := 'cccccccc-0000-0000-0000-000000000531';
        d uuid := 'dddddddd-0000-0000-0000-000000000531'; e uuid := 'eeeeeeee-0000-0000-0000-000000000531'; vv bigint; vi bigint; ve bigint;
BEGIN
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, b, e, 'visibilite', NULL, 'public', NULL, NULL, pg_temp.code(j))) = 'meme', 'valeur inchangée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, b, e, 'visibilite', NULL, 'prive', NULL, NULL, pg_temp.code(j))) = 'ok', 'visibilité proposée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, c, e, 'visibilite', NULL, 'prive', NULL, NULL, pg_temp.code(j))) = 'deja_ouvert', 'un vote ouvert par objet';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, b, e, 'intitule', NULL, 'Entraide Nouvelle 531', NULL, NULL, pg_temp.code(j))) = 'ok', 'intitulé proposé';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, b, e, 'expulsion', d, NULL, 'autre', NULL, pg_temp.code(j))) = 'raison', 'motif « autre » : texte obligatoire';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, b, e, 'expulsion', d, NULL, 'accord_non_respecte', 'Accord du 1er non tenu', pg_temp.code(j))) = 'ok', 'expulsion proposée';
    SELECT id INTO vv FROM reseau_vote WHERE entraide_id = e AND objet = 'visibilite' AND statut = 'ouvert';
    SELECT id INTO vi FROM reseau_vote WHERE entraide_id = e AND objet = 'intitule' AND statut = 'ouvert';
    SELECT id INTO ve FROM reseau_vote WHERE entraide_id = e AND objet = 'expulsion' AND statut = 'ouvert';
    PERFORM cloud_ecran_titulaire_reseau_voter(j, b, vv, 'pour', pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_reseau_voter(j, c, vv, 'pour', pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_reseau_voter(j, c, vi, 'contre', pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_reseau_voter(j, d, vi, 'abstention', pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_reseau_voter(j, b, ve, 'pour', pg_temp.code(j));
    UPDATE reseau_vote SET echeance = now() - interval '1 second' WHERE id IN (vv, vi, ve);
    PERFORM cloud_reseau_clore_votes();
    ASSERT (SELECT visibilite FROM reseau_entraide WHERE id = e) = 'prive', 'visibilité adoptée';
    ASSERT (SELECT intitule FROM reseau_entraide WHERE id = e) = 'Entraide Essai 531' AND (SELECT statut FROM reseau_vote WHERE id = vi) = 'rejete', 'intitulé rejeté';
    ASSERT (SELECT statut || ':' || pour || '/' || votants_possibles FROM reseau_vote WHERE id = ve) = 'rejete:1/2', 'expulsion sans majorité rejetée';
    ASSERT cloud_reseau_membre(d, e) AND pg_temp.messages(d, 'resultat_vote') = 1, 'D reste membre, résultat notifié';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, b, e, 'expulsion', d, NULL, 'accord_non_respecte', 'Encore', pg_temp.code(j))) = 'deja_ce_mois',
        'une demande d''expulsion par membre et par mois contre la même pharmacie';
END $$;

-- Plaintes : non vérifiable, confirmée (= signalement), infirmée ; V3 : 3 infirmées en 90 jours → plaintes suspendues 30 jours
DO $$
DECLARE j text := repeat('53', 32); b uuid := 'bbbbbbbb-0000-0000-0000-000000000531'; c uuid := 'cccccccc-0000-0000-0000-000000000531';
        d uuid := 'dddddddd-0000-0000-0000-000000000531'; e uuid := 'eeeeeeee-0000-0000-0000-000000000531'; x record;
BEGIN
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_porter_plainte(j, b, e, c, '{}', 'Sans fait précis', pg_temp.code(j));
    ASSERT x.statut = 'ok' AND x.resultat = 'non_verifiable', 'aucun fait cité : non vérifiable';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_porter_plainte(j, b, e, c, '{limites}', NULL, pg_temp.code(j))) = 'deja', 'une plainte par jour contre la même pharmacie';
    -- D essaie 4 quantités : signalement automatique (rappel) ; la plainte de C contre D est confirmée (2e signalement : suspension)
    -- Détection automatique suspendue le temps de l'insertion (script 059 : un fait déjà signalé automatiquement ne compte pas deux fois)
    PERFORM pg_temp.detection(false);
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau)
    SELECT d, c, 'sous_reseaux', 'N:W531', q, 'indisponible', 'entraide:' || e FROM generate_series(1, 4) q;
    PERFORM pg_temp.detection(true);
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_porter_plainte(j, c, e, d, '{essais_quantites}', 'Essais répétés', pg_temp.code(j));
    ASSERT x.resultat = 'confirmee', 'plainte confirmée par les journaux';
    ASSERT (SELECT palier FROM reseau_signalement WHERE officine_id = d AND regle = 'plainte') = 'rappel', 'plainte confirmée = signalement (paliers)';
    ASSERT (SELECT comptee FROM reseau_plainte WHERE mis_en_cause = d AND resultat = 'confirmee'), 'plainte comptée';
    ASSERT pg_temp.messages(c, 'plainte') = 1, 'résultat notifié au plaignant';
    -- B : deux plaintes infirmées antérieures, la 3e infirmée suspend ses plaintes ; la suivante est refusée
    INSERT INTO reseau_plainte (entraide_id, plaignant, plaignant_compte, mis_en_cause, faits_cites, resultat, constats, deposee_le)
    SELECT e, b, id, d, '{limites}', 'infirmee', 'aucun fait', now() - make_interval(days => k) FROM compte_distant, generate_series(10, 11) k WHERE identifiant = 'titulaire.t531';
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_porter_plainte(j, b, e, d, '{sans_reciprocite}', NULL, pg_temp.code(j));
    ASSERT x.resultat = 'infirmee', 'fait non constaté : infirmée';
    ASSERT EXISTS (SELECT 1 FROM reseau_plaignant_suspendu WHERE officine_id = b AND jusqu_au > now()), 'V3 : plaintes suspendues 30 jours';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_porter_plainte(j, b, e, c, '{limites}', NULL, pg_temp.code(j))) = 'suspendu', 'plainte refusée pendant la suspension';
    ASSERT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_reseau_plaintes(j, d) p WHERE p.sens = 'recue' AND p.resultat = 'confirmee')
       AND NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_reseau_plaintes(j, d) p WHERE p.sens = 'recue' AND p.resultat <> 'confirmee'),
        'le mis en cause ne voit que les plaintes confirmées';
END $$;

-- Réseau par défaut : 3 signalements en 30 jours → dossier ; l'éditeur exclut ; adhésion refusée pendant 6 mois
DO $$
DECLARE je text := repeat('5e', 32); jt text := repeat('53', 32); b uuid := 'bbbbbbbb-0000-0000-0000-000000000531'; dos bigint; refuse boolean := false;
BEGIN
    INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
    SELECT b, 'national', 'dz', (SELECT max(version) FROM reseau_charte), id FROM compte_distant WHERE identifiant = 'titulaire.t531';
    PERFORM cloud_reseau_signaler('defaut:national', b, 'limites', 'essai', 1, current_date - 2, NULL);
    PERFORM cloud_reseau_signaler('defaut:national', b, 'essais_quantites', 'essai', 4, current_date - 1, NULL);
    PERFORM cloud_reseau_signaler('defaut:national', b, 'plainte', 'essai', 1, current_date, NULL);   -- 077 : « sans_reciprocite » ne compte plus
    SELECT id INTO dos FROM reseau_dossier WHERE officine_id = b AND niveau = 'national' AND statut = 'ouvert';
    ASSERT dos IS NOT NULL AND pg_temp.messages(b, 'dossier') = 1, 'récidive : dossier soumis à l''éditeur';
    BEGIN PERFORM cloud_ecran_editeur_reseau_dossiers(jt, 1, 20); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'dossiers réservés à l''éditeur';
    ASSERT EXISTS (SELECT 1 FROM cloud_ecran_editeur_reseau_dossiers(je, 1, 20) d WHERE d.dossier_id = dos AND d.signalements = 3), 'dossier listé';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_decider(je, dos, 'exclusion', 'oui', pg_temp.code(je))) = 'texte', 'motif de 5 caractères au moins';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_decider(je, dos, 'exclusion', 'Récidive constatée', pg_temp.code(je))) = 'ok', 'exclusion décidée';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_defaut_adhesion WHERE officine_id = b AND niveau = 'national'), 'adhésion retirée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_adherer_reseau(jt, b, 'national', pg_temp.code(jt))) = 'exclu', 'nouvelle adhésion refusée 6 mois';
    ASSERT pg_temp.messages(b, 'exclusion') = 1, 'exclusion notifiée avec le motif';
END $$;

-- Journaux en ajout seul ; notifications valables
DO $$
DECLARE refuse boolean := false;
BEGIN
    BEGIN DELETE FROM reseau_vote_votant; EXCEPTION WHEN raise_exception THEN refuse := true; END;
    ASSERT refuse, 'votants en ajout seul';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'reseau_detection_erreur') = 0, 'aucune erreur de détection';
END $$;

\echo 'Tests 053 : tous réussis (transaction annulée)'
ROLLBACK;
