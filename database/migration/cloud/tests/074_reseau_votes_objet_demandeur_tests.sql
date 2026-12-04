-- =====================================================================
-- Tests du script 074 (votes lisibles au central : objet en une phrase, demandeur, motif et faits), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/074_reseau_votes_objet_demandeur_tests.sql
-- Droits ; intitulé d'avant noté à l'ouverture ; objet de chaque type de vote ; demandeur (soi, autre membre avec sa wilaya, automatique,
-- masqué pour toute expulsion : son nom n'apparaît dans AUCUNE colonne) ; motif et faits (raison du membre, signalements des paliers
-- des 30 jours avant l'ouverture, faute grave prouvée) ; vote clos avant le 074 (intitulé d'avant inconnu) ; rejeu du script.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

\ir ../074_reseau_votes_objet_demandeur.sql
\ir ../074_reseau_votes_objet_demandeur.sql

DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_reseau_votes(text, uuid)', 'EXECUTE'), 'écran des votes ouvert aux écrans';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_titulaire_reseau_votes(text, uuid)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_reseau_vote_faits(bigint)', 'EXECUTE'), 'faits : interne';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_reseau_officine_nom_wilaya(uuid)', 'EXECUTE'), 'libellé : interne';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_vote_intitule_avant()', 'EXECUTE'), 'déclencheur : interne';
    ASSERT pg_get_functiondef('cloud_ecran_titulaire_reseau_votes(text, uuid)'::regprocedure) LIKE '%''reseaux''%', 'ouverture avec le droit « reseaux » (055)';
    ASSERT NOT pg_get_functiondef('cloud_ecran_titulaire_reseau_votes(text, uuid)'::regprocedure) LIKE '%reseau_vote_decompte%', 'aucun bulletin lu';
END $$;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000741', 'Essai 0741 A'), ('bbbbbbbb-0000-0000-0000-000000000741', 'Essai 0741 B'),
    ('cccccccc-0000-0000-0000-000000000741', 'Essai 0741 C'), ('dddddddd-0000-0000-0000-000000000741', 'Essai 0741 D');
INSERT INTO reseau_officine (officine_id, nom, wilaya_code) VALUES
    ('aaaaaaaa-0000-0000-0000-000000000741', 'Pharmacie Alpha 0741', '16'), ('bbbbbbbb-0000-0000-0000-000000000741', 'Pharmacie Beta 0741', '31'),
    ('cccccccc-0000-0000-0000-000000000741', 'Pharmacie Gamma 0741', '31'), ('dddddddd-0000-0000-0000-000000000741', 'Pharmacie Delta 0741', NULL)
ON CONFLICT (officine_id) DO UPDATE SET nom = EXCLUDED.nom, wilaya_code = EXCLUDED.wilaya_code;
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t741', 'Titulaire 0741', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't741@exemple.invalid', 'tests 074');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, o.id, 'tests 074', ARRAY['consulter', 'journal_acces', 'ordres', 'reseaux'] FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t741' AND o.libelle LIKE 'Essai 0741 %';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('74', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.t741';
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c WHERE o.libelle LIKE 'Essai 0741 %' AND c.identifiant = 'titulaire.t741';
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT '11111111-0000-0000-0000-000000000741', 'Essai X 0741', 'essaix0741', 'public', 'aaaaaaaa-0000-0000-0000-000000000741', c.id
FROM compte_distant c WHERE c.identifiant = 'titulaire.t741';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT '11111111-0000-0000-0000-000000000741', o.id, c.id FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t741' AND o.libelle LIKE 'Essai 0741 %';

-- Votes : renommage (B), visibilité (A), expulsion de C proposée par B, expulsion de D par les paliers, expulsion de A pour faute grave (B)
DO $$
DECLARE x uuid := '11111111-0000-0000-0000-000000000741'; a uuid := 'aaaaaaaa-0000-0000-0000-000000000741'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000741';
        c uuid := 'cccccccc-0000-0000-0000-000000000741'; d uuid := 'dddddddd-0000-0000-0000-000000000741'; k uuid; v bigint;
BEGIN
    SELECT id INTO k FROM compte_distant WHERE identifiant = 'titulaire.t741';
    PERFORM cloud_reseau_ouvrir_vote(x, 'intitule', NULL, 'Nouveau nom 0741', NULL, NULL, 'membre', b, k);
    ASSERT (SELECT intitule_avant FROM reseau_vote WHERE entraide_id = x AND objet = 'intitule') = 'Essai X 0741', 'intitulé d''avant noté à l''ouverture';
    PERFORM cloud_reseau_ouvrir_vote(x, 'visibilite', NULL, 'prive', NULL, NULL, 'membre', a, k);
    PERFORM cloud_reseau_ouvrir_vote(x, 'expulsion', c, NULL, 'accord_non_respecte', 'Accord de dépannage non tenu', 'membre', b, k);
    -- Paliers : deux signalements de D dans les 30 jours (retenus), un plus ancien (non retenu), un dans un autre réseau (non retenu)
    INSERT INTO reseau_signalement (reseau, officine_id, regle, faits, nombre, jour, palier, cree_le) VALUES
        ('entraide:' || x, d, 'limites', 'fait ancien 0741', 3, current_date - 45, 'rappel', now() - interval '45 days'),
        ('entraide:' || x, d, 'limites', 'limite atteinte 3 jours 0741', 3, current_date - 10, 'rappel', now() - interval '10 days'),
        ('entraide:' || x, d, 'plainte', 'plainte d''un membre confirmée : limite atteinte 3 jour(s)', 1, current_date, 'vote', now()),
        ('defaut:wilaya', d, 'limites', 'autre réseau 0741', 3, current_date - 2, 'rappel', now() - interval '2 days');
    PERFORM cloud_reseau_ouvrir_vote(x, 'expulsion', d, NULL, 'comportement_signale', '3 signalements en 30 jours, dernier : plainte', 'paliers', NULL, NULL);
    v := cloud_reseau_ouvrir_vote(x, 'expulsion', a, NULL, 'faute_grave', 'faute grave prouvée par l''éditeur', 'membre', b, k);
    INSERT INTO reseau_faute_grave (entraide_id, vise_officine, demande_officine, demande_compte, motif, faits, statut, decide_le, vote_id)
    VALUES (x, a, b, k, 'usurpation_identite', 'Se présente au grossiste sous le nom d''une autre officine', 'prouvee', now(), v);
END $$;

DO $$
DECLARE j text := repeat('74', 32); a uuid := 'aaaaaaaa-0000-0000-0000-000000000741'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000741';
        c uuid := 'cccccccc-0000-0000-0000-000000000741'; d uuid := 'dddddddd-0000-0000-0000-000000000741'; y record;
BEGIN
    -- Renommage : objet en une phrase ; demandeur : autre membre (nom et wilaya), soi-même
    SELECT * INTO y FROM cloud_ecran_titulaire_reseau_votes(j, a) z WHERE z.objet = 'intitule';
    ASSERT y.objet_libelle = 'Renommer le réseau « Essai X 0741 » en « Nouveau nom 0741 »', 'renommage : ' || coalesce(y.objet_libelle, 'NULL');
    ASSERT y.demandeur = 'Pharmacie Beta 0741 (Oran)', 'demandeur vu par A : ' || coalesce(y.demandeur, 'NULL');
    ASSERT y.motif_vote IS NULL AND y.faits IS NULL, 'pas de motif pour un renommage sans raison';
    SELECT * INTO y FROM cloud_ecran_titulaire_reseau_votes(j, b) z WHERE z.objet = 'intitule';
    ASSERT y.demandeur = 'Votre officine', 'demandeur vu par B lui-même';
    -- Visibilité
    SELECT * INTO y FROM cloud_ecran_titulaire_reseau_votes(j, b) z WHERE z.objet = 'visibilite';
    ASSERT y.objet_libelle = 'Rendre le réseau privé' AND y.demandeur = 'Pharmacie Alpha 0741 (Alger)', 'visibilité : ' || coalesce(y.objet_libelle, 'NULL') || ' / ' || coalesce(y.demandeur, 'NULL');
    -- Expulsion proposée par un membre : visé avec sa wilaya, demandeur masqué, motif et raison
    SELECT * INTO y FROM cloud_ecran_titulaire_reseau_votes(j, a) z WHERE z.objet = 'expulsion' AND z.vise LIKE 'Pharmacie Gamma%';
    ASSERT y.objet_libelle = 'Exclure Pharmacie Gamma 0741 (Oran)', 'expulsion : ' || coalesce(y.objet_libelle, 'NULL');
    ASSERT y.vise = 'Pharmacie Gamma 0741 (Oran)', 'visé : nom et wilaya';
    ASSERT y.demandeur = 'Un membre du réseau', 'demandeur masqué';
    ASSERT y.motif_vote = 'Accord non respecté' AND y.faits = 'Accord de dépannage non tenu', 'motif et raison du membre';
    SELECT * INTO y FROM cloud_ecran_titulaire_reseau_votes(j, b) z WHERE z.objet = 'expulsion' AND z.vise LIKE 'Pharmacie Gamma%';
    ASSERT y.demandeur = 'Un membre du réseau', 'masqué même pour le demandeur (rien ne le distingue)';
    SELECT * INTO y FROM cloud_ecran_titulaire_reseau_votes(j, c) z WHERE z.objet = 'expulsion' AND z.vise_moi;
    ASSERT y.objet_libelle = 'Exclure votre officine' AND y.demandeur = 'Un membre du réseau', 'vu par le visé';
    -- Paliers : demandeur automatique, signalements des 30 jours avant l'ouverture, dans ce réseau
    SELECT * INTO y FROM cloud_ecran_titulaire_reseau_votes(j, a) z WHERE z.objet = 'expulsion' AND z.vise LIKE 'Pharmacie Delta%';
    ASSERT y.objet_libelle = 'Exclure Pharmacie Delta 0741', 'sans wilaya connue : le nom seul';
    ASSERT y.demandeur = 'Automatique (paliers de signalements)', 'paliers';
    ASSERT y.motif_vote = 'Comportement signalé', 'motif des paliers';
    ASSERT y.faits LIKE '3 signalements en 30 jours, dernier : plainte. Signalements retenus : %limite atteinte 3 jours 0741 ; %plainte d''un membre confirmée%', 'faits des paliers : ' || coalesce(y.faits, 'NULL');
    ASSERT y.faits NOT LIKE '%fait ancien 0741%' AND y.faits NOT LIKE '%autre réseau 0741%', 'hors 30 jours et autre réseau : non retenus';
    -- Faute grave : motif et faits de la demande prouvée ; demandeur masqué
    SELECT * INTO y FROM cloud_ecran_titulaire_reseau_votes(j, c) z WHERE z.objet = 'expulsion' AND z.vise LIKE 'Pharmacie Alpha%';
    ASSERT y.objet_libelle = 'Exclure Pharmacie Alpha 0741 (Alger)' AND y.motif_vote = 'Faute grave' AND y.demandeur = 'Un membre du réseau', 'faute grave';
    ASSERT y.faits = 'Prouvée par l''éditeur (usurpation d''identité) : Se présente au grossiste sous le nom d''une autre officine', 'faits de la faute : ' || coalesce(y.faits, 'NULL');
    -- Le nom du demandeur d'une expulsion n'apparaît dans aucune colonne, pour aucun membre
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_reseau_votes(j, a) z WHERE z.objet = 'expulsion' AND row_to_json(z)::text LIKE '%Beta%'), 'demandeur jamais rendu (A)';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_reseau_votes(j, c) z WHERE z.objet = 'expulsion' AND row_to_json(z)::text LIKE '%Beta%'), 'demandeur jamais rendu (C)';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_reseau_votes(j, d) z WHERE z.objet = 'expulsion' AND row_to_json(z)::text LIKE '%Beta%'), 'demandeur jamais rendu (D)';
    -- Bulletins : aucune colonne de choix
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.parameters p JOIN information_schema.routines r ON r.specific_name = p.specific_name
                       WHERE r.routine_name = 'cloud_ecran_titulaire_reseau_votes' AND p.parameter_name IN ('choix', 'votant', 'demande_officine')), 'aucun bulletin ni demandeur brut';
END $$;

-- Renommage adopté : l'intitulé d'avant reste lu ; vote clos avant le 074 (intitulé d'avant inconnu) : « Renommer le réseau en … »
DO $$
DECLARE j text := repeat('74', 32); a uuid := 'aaaaaaaa-0000-0000-0000-000000000741'; x uuid := '11111111-0000-0000-0000-000000000741'; y record;
BEGIN
    UPDATE reseau_vote SET statut = 'adopte', clos_le = now() WHERE entraide_id = x AND objet = 'intitule';
    UPDATE reseau_entraide SET intitule = 'Nouveau nom 0741', intitule_cle = 'nouveaunom0741' WHERE id = x;
    SELECT * INTO y FROM cloud_ecran_titulaire_reseau_votes(j, a) z WHERE z.objet = 'intitule';
    ASSERT y.objet_libelle = 'Renommer le réseau « Essai X 0741 » en « Nouveau nom 0741 »', 'adopté : intitulé d''avant gardé';
    UPDATE reseau_vote SET intitule_avant = NULL WHERE entraide_id = x AND objet = 'intitule';
    SELECT * INTO y FROM cloud_ecran_titulaire_reseau_votes(j, a) z WHERE z.objet = 'intitule';
    ASSERT y.objet_libelle = 'Renommer le réseau en « Nouveau nom 0741 »', 'clos sans intitulé d''avant : ' || coalesce(y.objet_libelle, 'NULL');
END $$;

\echo 'Tests 074 : tous réussis (transaction annulée)'
ROLLBACK;
