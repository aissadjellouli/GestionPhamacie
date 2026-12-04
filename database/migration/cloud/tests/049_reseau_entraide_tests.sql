-- =====================================================================
-- Tests du script 049 (réseau d'officines RS3b : réseaux d'entraide), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/049_reseau_entraide_tests.sql
-- Droits ; création (charte signée, intitulé N1 : longueur, unicité sans casse ni accents, nom refusé, libellé d'une officine non
-- membre ; visibilité) ; liste publique sans les réseaux privés ni la liste des officines ; demande d'entrée à l'unanimité (une
-- acceptation par membre, un refus clôt) ; une seule demande ouverte ; invitation à usage unique (empreinte seule) ; plusieurs
-- réseaux par officine (N4) ; départ et dissolution d'un réseau de deux membres (E6) ; expiration ; journaux.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_entraide', 'SELECT'), 'réseaux : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_entraide_invitation', 'SELECT'), 'invitations : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'reseau_entraide_membre', 'SELECT'), 'membres : aucun droit pour l''API';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_entraide_creer(text, uuid, text, text, text)', 'EXECUTE'), 'création pour les écrans';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_titulaire_entraide_creer(text, uuid, text, text, text)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_entraide_conclure(bigint)', 'EXECUTE'), 'fonction interne';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_titulaire_entraide_liste(text, uuid, text, int, int)', 'EXECUTE'), 'pas pour l''API des postes';
END $$;

-- A et B : titulaire T1 ; C : titulaire T2 ; D : titulaire T3 (charte non signée)
INSERT INTO officine (id, libelle) VALUES ('a0000000-0000-0000-0000-000000000491', 'Essai 0491 A'), ('b0000000-0000-0000-0000-000000000491', 'Essai 0491 B'),
    ('c0000000-0000-0000-0000-000000000491', 'Essai 0491 C'), ('d0000000-0000-0000-0000-000000000491', 'Essai 0491 D');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t491', 'Titulaire T1 0491', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't491@exemple.invalid', 'tests 049');
    PERFORM cloud_compte_distant_creer('titulaire.u491', 'Titulaire T2 0491', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 'u491@exemple.invalid', 'tests 049');
    PERFORM cloud_compte_distant_creer('titulaire.v491', 'Titulaire T3 0491', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 'v491@exemple.invalid', 'tests 049');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, o.id, 'tests 049', ARRAY['consulter', 'journal_acces', 'ordres', CASE WHEN EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%') THEN 'reseaux' ELSE 'ordres' END] FROM compte_distant c
JOIN (VALUES ('titulaire.t491', 'a0000000-0000-0000-0000-000000000491'::uuid), ('titulaire.t491', 'b0000000-0000-0000-0000-000000000491'::uuid),
             ('titulaire.u491', 'c0000000-0000-0000-0000-000000000491'::uuid), ('titulaire.v491', 'd0000000-0000-0000-0000-000000000491'::uuid)) x(i, o)
  ON x.i = c.identifiant
JOIN officine o ON o.id = x.o;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT j, c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c
JOIN (VALUES ('titulaire.t491', repeat('41', 32)), ('titulaire.u491', repeat('42', 32)), ('titulaire.v491', repeat('43', 32))) x(i, j) ON x.i = c.identifiant;
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c
WHERE c.identifiant = 'titulaire.t491' AND o.id IN ('a0000000-0000-0000-0000-000000000491', 'b0000000-0000-0000-0000-000000000491', 'c0000000-0000-0000-0000-000000000491');
INSERT INTO reseau_officine (officine_id, nom, wilaya_code) VALUES ('a0000000-0000-0000-0000-000000000491', 'Pharmacie Alpha 491', '16'),
    ('b0000000-0000-0000-0000-000000000491', 'Pharmacie Beta 491', '31'), ('c0000000-0000-0000-0000-000000000491', 'Pharmacie Gamma 491', '25')
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, wilaya_code = EXCLUDED.wilaya_code;
INSERT INTO reseau_nom_refuse (nom_cle) VALUES ('interdit491') ON CONFLICT DO NOTHING;

-- Code de confirmation d'action valable pour une session (empreinte connue)
CREATE FUNCTION pg_temp.code(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;

CREATE TEMP TABLE essai_reseaux (cle text PRIMARY KEY, id uuid) ON COMMIT DROP;

DO $$
DECLARE t1 text := repeat('41', 32); t2 text := repeat('42', 32); t3 text := repeat('43', 32);
        a uuid := 'a0000000-0000-0000-0000-000000000491'; b uuid := 'b0000000-0000-0000-0000-000000000491';
        c uuid := 'c0000000-0000-0000-0000-000000000491'; d uuid := 'd0000000-0000-0000-0000-000000000491';
        r record; est uuid; n int;
BEGIN
    -- Création : refus avant le code, puis réussite
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_creer(t3, d, 'Entraide 491', 'public', pg_temp.code(t3))) = 'charte', 'charte signée exigée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_creer(t1, a, 'ab', 'public', pg_temp.code(t1))) = 'intitule', '3 caractères au moins';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_creer(t1, a, 'Entraide <b>', 'public', pg_temp.code(t1))) = 'intitule', 'pas de balise';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_creer(t1, a, 'Entraide 491', 'secret', pg_temp.code(t1))) = 'visibilite', 'public ou privé';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_creer(t1, a, 'Groupe Interdit 491', 'public', pg_temp.code(t1))) = 'nom_refuse', 'nom refusé par l''éditeur';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_creer(t1, a, 'Pharmacie Gamma 491', 'public', pg_temp.code(t1))) = 'intitule_indisponible', 'libellé d''une officine non membre';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_creer(t1, a, 'Entraide 491', 'public', repeat('d', 64))) = 'faux', 'code faux';
    SELECT * INTO r FROM cloud_ecran_titulaire_entraide_creer(t1, a, '  Entraide   Est 491 ', 'public', pg_temp.code(t1));
    ASSERT r.statut = 'ok' AND r.reseau_id IS NOT NULL, 'réseau public créé';
    est := r.reseau_id;
    INSERT INTO essai_reseaux VALUES ('est', est);
    ASSERT (SELECT intitule FROM reseau_entraide WHERE id = est) = 'Entraide Est 491', 'espaces réduits';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_creer(t2, c, 'ENTRAIDE-est 491', 'prive', pg_temp.code(t2))) = 'intitule_indisponible',
        'unicité sans casse, accents ni ponctuation';
    ASSERT (SELECT membres FROM cloud_ecran_titulaire_entraide_reseaux(t1, a) x WHERE x.reseau_id = est) = 1, 'le créateur est membre';

    -- Liste publique vue par C : le réseau, un membre, sa wilaya ; jamais pour un compte sans droit sur l'officine
    SELECT * INTO r FROM cloud_ecran_titulaire_entraide_liste(t2, c, 'est', 1, 20) x WHERE x.reseau_id = est;
    ASSERT r.membres = 1 AND r.wilayas = '16' AND NOT r.est_membre AND NOT r.demande_ouverte, 'liste publique : nombre de membres et wilayas';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_entraide_liste(t2, a, NULL, 1, 20)), 'officine d''un autre titulaire : rien';

    -- Demande de C, unanimité à un membre (A accepte) → C entre
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_demander(t2, c, est, pg_temp.code(t2))) = 'ok', 'demande depuis la liste';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_demander(t2, c, est, pg_temp.code(t2))) = 'deja_demande', 'une seule demande ouverte';
    SELECT * INTO r FROM cloud_ecran_titulaire_entraide_demandes(t1, a) x WHERE x.sens = 'recue' AND x.statut = 'ouverte';
    ASSERT r.demandeur = 'Pharmacie Gamma 491' AND r.demandeur_wilaya = '25' AND r.membres_requis = 1, 'demande reçue par A';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_repondre(t2, c, r.demande_id, true, pg_temp.code(t2))) = 'demande', 'le demandeur ne répond pas';
    ASSERT (SELECT etat FROM cloud_ecran_titulaire_entraide_repondre(t1, a, r.demande_id, true, pg_temp.code(t1))) = 'acceptee', 'acceptée par tous (un membre)';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_repondre(t1, a, r.demande_id, true, pg_temp.code(t1))) = 'demande', 'demande close';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_demander(t2, c, est, pg_temp.code(t2))) = 'deja_membre', 'déjà membre';

    -- Demande de B : A accepte, C refuse → refusée (un seul refus suffit)
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_demander(t1, b, est, pg_temp.code(t1))) = 'ok', 'demande de B';
    SELECT demande_id INTO n FROM cloud_ecran_titulaire_entraide_demandes(t1, a) x WHERE x.sens = 'recue' AND x.statut = 'ouverte';
    ASSERT (SELECT etat FROM cloud_ecran_titulaire_entraide_repondre(t1, a, n, true, pg_temp.code(t1))) = 'ouverte', 'une acceptation sur deux';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_repondre(t1, a, n, false, pg_temp.code(t1))) = 'deja_repondu', 'une réponse par membre';
    ASSERT (SELECT etat FROM cloud_ecran_titulaire_entraide_repondre(t2, c, n, false, pg_temp.code(t2))) = 'refusee', 'un refus clôt la demande';
    ASSERT (SELECT x.statut FROM cloud_ecran_titulaire_entraide_demandes(t1, b) x WHERE x.sens = 'envoyee' AND x.demande_id = n) = 'refusee', 'B voit le refus';
END $$;

-- Réseau privé, invitation à usage unique, plusieurs réseaux par officine, départ et dissolution, expiration
DO $$
DECLARE t1 text := repeat('41', 32); t2 text := repeat('42', 32);
        a uuid := 'a0000000-0000-0000-0000-000000000491'; b uuid := 'b0000000-0000-0000-0000-000000000491'; c uuid := 'c0000000-0000-0000-0000-000000000491';
        prive uuid; est uuid := (SELECT id FROM essai_reseaux WHERE cle = 'est'); inv text := encode(digest('INV491', 'sha256'), 'hex'); n bigint; r record;
BEGIN
    SELECT reseau_id INTO prive FROM cloud_ecran_titulaire_entraide_creer(t1, a, 'Cercle Privé 491', 'prive', pg_temp.code(t1));
    ASSERT prive IS NOT NULL, 'réseau privé créé';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_entraide_liste(t2, c, NULL, 1, 100) x WHERE x.reseau_id = prive), 'privé : absent de la liste';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_demander(t2, c, prive, pg_temp.code(t2))) = 'reseau', 'privé : pas de demande depuis la liste';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_inviter(t2, c, prive, inv, pg_temp.code(t2))) = 'reseau', 'seul un membre invite';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_inviter(t1, a, prive, inv, pg_temp.code(t1))) = 'ok', 'invitation créée';
    ASSERT (SELECT count(*) FROM reseau_entraide_invitation WHERE empreinte_code = inv) = 1, 'seule l''empreinte est gardée';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_rejoindre(t2, c, repeat('e', 64), pg_temp.code(t2))) = 'invitation', 'invitation inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_rejoindre(t2, c, inv, pg_temp.code(t2))) = 'ok', 'demande par invitation';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_rejoindre(t1, b, inv, pg_temp.code(t1))) = 'invitation', 'invitation à usage unique';
    SELECT demande_id INTO n FROM cloud_ecran_titulaire_entraide_demandes(t1, a) x WHERE x.sens = 'recue' AND x.statut = 'ouverte' AND x.reseau_id = prive;
    ASSERT (SELECT etat FROM cloud_ecran_titulaire_entraide_repondre(t1, a, n, true, pg_temp.code(t1))) = 'acceptee', 'C entre dans le réseau privé';
    ASSERT (SELECT count(*) FROM cloud_ecran_titulaire_entraide_reseaux(t2, c)) = 2, 'N4 : C dans deux réseaux d''entraide';

    -- Départ de C du réseau privé à deux membres : dissous (E6), plus aucun membre, invitations sans effet
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_quitter(t2, c, prive, repeat('d', 64))) = 'faux', 'code exigé';
    SELECT * INTO r FROM cloud_ecran_titulaire_entraide_quitter(t2, c, prive, pg_temp.code(t2));
    ASSERT r.statut = 'ok' AND r.dissous, 'réseau de deux membres dissous au départ de l''un';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_entraide_membre WHERE reseau_id = prive), 'plus aucun membre';
    ASSERT (SELECT dissous_le FROM reseau_entraide WHERE id = prive) IS NOT NULL, 'date de dissolution';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_quitter(t1, a, prive, pg_temp.code(t1))) = 'reseau', 'plus membre d''un réseau dissous';
    -- Un réseau dissous libère son intitulé
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_creer(t2, c, 'Cercle Prive 491', 'public', pg_temp.code(t2))) = 'ok', 'intitulé libéré';

    -- Expiration : demande de B sur le réseau public, échue → expirée
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_entraide_demander(t1, b, est, pg_temp.code(t1))) = 'ok', 'nouvelle demande après un refus';
    UPDATE reseau_entraide_demande SET expire_le = now() - interval '1 second' WHERE officine_id = b AND statut = 'ouverte';
    ASSERT (SELECT x.statut FROM cloud_ecran_titulaire_entraide_demandes(t1, b) x WHERE x.sens = 'envoyee' ORDER BY x.demande_id DESC LIMIT 1) = 'expiree',
        'demande échue : expirée';

    -- Journaux
    ASSERT (SELECT count(*) FROM journal_acces_distant WHERE evenement LIKE 'entraide\_%' AND resultat = 'refus') >= 10, 'refus au journal des accès';
    ASSERT (SELECT count(*) FROM journal_securite WHERE officine_id = c AND evenement IN ('entraide_entree', 'entraide_depart')) >= 3, 'journal de l''officine';
END $$;

\echo 'Tests 049 : tous réussis (transaction annulée)'
ROLLBACK;
