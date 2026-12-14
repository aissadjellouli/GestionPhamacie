-- =====================================================================
-- Tests du script 062 (RS4 : recherche dans les réseaux par défaut et d'entraide, interrupteur), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/062_reseau_rs4_zone_entraide_tests.sql
-- Droits ; interrupteur faux par défaut (statut indisponible_rs4, rien journalisé, une seule ligne d'état) ; changement par l'éditeur
-- seulement, avec code (inchange, format) ; recherche oui/non, plafond, catégorie du produit, distance et niveau commun, adhésion,
-- charte, suspension ; limites par jour, par minute et essais de quantités (refus journalisés) ; journal en une instruction ;
-- détection des abus (réseau par défaut et GROUPE : rappel seulement) ; consultations sans les lignes de l'officine qui cherche.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_zone(text, text, text, text, integer)', 'EXECUTE'), 'recherche : API des postes';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_rs4_etat(text)', 'EXECUTE'), 'état : API des postes';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_reseau_zone(text, text, text, text, integer)', 'EXECUTE'), 'recherche : fermée aux écrans';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_editeur_reseau_rs4_regler(text, boolean, boolean, text)', 'EXECUTE'), 'interrupteur : écrans';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_editeur_reseau_rs4_etat(text)', 'EXECUTE'), 'état de l''interrupteur : écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_editeur_reseau_rs4_regler(text, boolean, boolean, text)', 'EXECUTE'), 'interrupteur : fermé à l''API des postes';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_editeur_reseau_rs4_limites(text, integer, integer, integer, integer, integer, text)', 'EXECUTE'), 'limites : écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_editeur_reseau_rs4_limites(text, integer, integer, integer, integer, integer, text)', 'EXECUTE'), 'limites : fermées à l''API des postes';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_reseau_limite_prevenir(uuid, uuid[], text)', 'EXECUTE'), 'notification : interne';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_limite_notifiee', 'SELECT'), 'notifications de limite : aucun droit direct';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_rs4_active()', 'EXECUTE'), 'fonction interne';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_reseau_zone(text, text, text, text, integer)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_rs4_reglage', 'SELECT'), 'réglage : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'reseau_rs4_reglage', 'SELECT'), 'réglage : aucun droit direct (API)';
    ASSERT (SELECT active FROM reseau_rs4_reglage WHERE id = 1) = false, 'RS4 désactivé par défaut';
    ASSERT (SELECT count(*) FROM reseau_rs4_reglage) = 1, 'une seule ligne de réglage';
    ASSERT (SELECT limite_jour || '/' || limite_minute || '/' || essais_quantites || '/' || plafond_defaut || '/' || resultats_max FROM reseau_rs4_reglage) = '50/10/3/5/20', 'limites par défaut';
    ASSERT pg_get_functiondef('cloud_poste_reseau_groupe(text, text, text, integer)'::regprocedure) NOT LIKE '%LOOP%', 'groupe : plus de boucle ligne par ligne';
    ASSERT cloud_reseau_libelle('groupe') = 'groupe du titulaire', 'libellé du groupe';
END $$;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000621', 'Essai 0621 A'), ('bbbbbbbb-0000-0000-0000-000000000621', 'Essai 0621 B'),
    ('cccccccc-0000-0000-0000-000000000621', 'Essai 0621 C'), ('dddddddd-0000-0000-0000-000000000621', 'Essai 0621 D'),
    ('eeeeeeee-0000-0000-0000-000000000621', 'Essai 0621 E'), ('ffffffff-0000-0000-0000-000000000621', 'Essai 0621 F');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '6', 'aaaaaaaa-0000-0000-0000-000000000621', 'principal', '6211', now() + interval '1 year'),
       (repeat('b', 63) || '6', 'bbbbbbbb-0000-0000-0000-000000000621', 'principal', '6212', now() + interval '1 year'),
       (repeat('d', 63) || '6', 'dddddddd-0000-0000-0000-000000000621', 'principal', '6213', now() + interval '1 year'),
       (repeat('e', 63) || '6', 'eeeeeeee-0000-0000-0000-000000000621', 'principal', '6214', now() + interval '1 year'),
       (repeat('f', 63) || '6', 'ffffffff-0000-0000-0000-000000000621', 'principal', '6215', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t621', 'Titulaire 0621', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't621@exemple.invalid', 'tests 062');
    PERFORM cloud_compte_distant_creer('editeur.e621', 'Éditeur 0621', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e621@exemple.invalid', 'tests 062');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('6e', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'editeur.e621';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('6f', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.t621';
CREATE FUNCTION pg_temp.code_action() RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = repeat('6e', 32);
    SELECT repeat('c', 64);
$$;

-- Localisation : A à Kouba (Alger), B dans la même daïra, C à Oran, D à Kouba, E à Kouba, F à Kouba
DO $$
DECLARE k int := (SELECT id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba');
        k2 int := (SELECT c2.id FROM ref_commune c2 JOIN ref_commune c ON c.id = k AND c2.daira_id = c.daira_id AND c2.id <> c.id ORDER BY c2.id LIMIT 1);
        o int := (SELECT id FROM ref_commune WHERE wilaya_code = '31' ORDER BY id LIMIT 1);
BEGIN
    ASSERT k IS NOT NULL AND k2 IS NOT NULL AND o IS NOT NULL, 'communes du référentiel trouvées';
    INSERT INTO reseau_officine (officine_id, nom, telephone, adresse, wilaya_code, commune, commune_id) VALUES
        ('aaaaaaaa-0000-0000-0000-000000000621', 'Pharmacie A', '021000001', '1 rue A', '16', 'Kouba', k),
        ('bbbbbbbb-0000-0000-0000-000000000621', 'Pharmacie B', '021000002', '2 rue B', '16', 'Voisine', k2),
        ('cccccccc-0000-0000-0000-000000000621', 'Pharmacie C', '041000003', '3 rue C', '31', 'Oran', o),
        ('dddddddd-0000-0000-0000-000000000621', 'Pharmacie D', '021000004', '4 rue D', '16', 'Kouba', k),
        ('eeeeeeee-0000-0000-0000-000000000621', 'Pharmacie E', '021000005', NULL, '16', 'Kouba', k),
        ('ffffffff-0000-0000-0000-000000000621', 'Pharmacie F', '021000006', NULL, '16', 'Kouba', k);
END $$;
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c
WHERE o.libelle LIKE 'Essai 0621 %' AND o.libelle <> 'Essai 0621 F' AND c.identifiant = 'titulaire.t621';
-- Réseau national : A, B, C, D, F ; réseau de la wilaya : A, B
INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
SELECT o.id, 'national', 'dz', (SELECT max(version) FROM reseau_charte), c.id FROM officine o, compte_distant c
WHERE o.libelle IN ('Essai 0621 A', 'Essai 0621 B', 'Essai 0621 C', 'Essai 0621 D', 'Essai 0621 F') AND c.identifiant = 'titulaire.t621';
INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
SELECT o.id, 'wilaya', '16', (SELECT max(version) FROM reseau_charte), c.id FROM officine o, compte_distant c
WHERE o.libelle IN ('Essai 0621 A', 'Essai 0621 B') AND c.identifiant = 'titulaire.t621';
-- Cercles : zone actif pour A, B, C, F (pas D) ; réseaux d'entraide actifs pour A, B, E ; groupe pour A et B
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, 'zone', o.libelle <> 'Essai 0621 D', 'oui_non', true, true, NULL, NULL, NULL FROM officine o WHERE o.libelle LIKE 'Essai 0621 %';
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, 'sous_reseaux', o.libelle IN ('Essai 0621 A', 'Essai 0621 B', 'Essai 0621 E'), 'oui_non', true, true, NULL, NULL, NULL FROM officine o WHERE o.libelle LIKE 'Essai 0621 %';
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, 'groupe', true, 'oui_non', true, true, NULL, NULL, NULL FROM officine o WHERE o.libelle IN ('Essai 0621 A', 'Essai 0621 B');
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, o.id, 'tests 062', ARRAY['consulter', 'reseaux'] FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t621' AND o.libelle IN ('Essai 0621 A', 'Essai 0621 B');
INSERT INTO reseau_groupe_confirmation (officine_id) VALUES ('aaaaaaaa-0000-0000-0000-000000000621'), ('bbbbbbbb-0000-0000-0000-000000000621');
-- Réseau d'entraide : A, B, E
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT '11111111-0000-0000-0000-000000000621', 'Entraide 0621', 'entraide0621', 'public', 'aaaaaaaa-0000-0000-0000-000000000621', c.id
FROM compte_distant c WHERE c.identifiant = 'titulaire.t621';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT '11111111-0000-0000-0000-000000000621', o.id, c.id FROM officine o, compte_distant c
WHERE o.libelle IN ('Essai 0621 A', 'Essai 0621 B', 'Essai 0621 E') AND c.identifiant = 'titulaire.t621';
-- Stocks : produit ordinaire chez B (10, minimum 2 : 8 utilisables) et C (4 : 2 utilisables) ; psychotrope chez B
INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible) VALUES
    ('bbbbbbbb-0000-0000-0000-000000000621', 'N:T62A', 10, 2, false, false), ('cccccccc-0000-0000-0000-000000000621', 'N:T62A', 4, 2, false, false),
    ('bbbbbbbb-0000-0000-0000-000000000621', 'N:T62P', 10, 2, true, false);

DO $$
DECLARE a uuid := 'aaaaaaaa-0000-0000-0000-000000000621'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000621'; d uuid := 'dddddddd-0000-0000-0000-000000000621';
        e uuid := 'eeeeeeee-0000-0000-0000-000000000621'; f uuid := 'ffffffff-0000-0000-0000-000000000621';
        ca text := repeat('a', 63) || '6'; cb text := repeat('b', 63) || '6'; cd text := repeat('d', 63) || '6'; ce text := repeat('e', 63) || '6'; cf text := repeat('f', 63) || '6';
        ed text := repeat('6e', 32); ti text := repeat('6f', 32); r record; n int; refuse boolean := false; v_avant bigint; rech uuid;
BEGIN
    PERFORM set_config('app.officine_id', a::text, true);

    -- ---- Interrupteur faux : aucune donnée lue ni journalisée ----
    SELECT count(*) INTO n FROM reseau_consultation;
    SELECT * INTO r FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 2);
    ASSERT r.statut = 'indisponible_rs4', 'interrupteur faux : indisponible_rs4';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 2)) = 1, 'une seule ligne';
    ASSERT (SELECT count(*) FROM reseau_consultation) = n, 'aucune consultation journalisée';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_rs4_etat(ca)) = 1 AND (SELECT actif FROM cloud_poste_reseau_rs4_etat(ca)) = false, 'état : une ligne, actif faux';
    -- Le groupe n'est pas concerné par l'interrupteur
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_groupe(ca, 'T62A', NULL, 1)) = 1, 'le groupe fonctionne interrupteur faux';
    SELECT count(*) INTO n FROM reseau_consultation WHERE officine_cherche = a AND reseau = 'groupe';
    ASSERT n = 1, 'groupe : une ligne de journal avec le réseau groupe';

    -- Certificat d'une autre officine : refusé
    BEGIN PERFORM * FROM cloud_poste_reseau_zone(cb, 'defaut:national', 'T62A', NULL, 2); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'certificat de B avec A posée : refusé';
    refuse := false;

    -- ---- Changement par l'éditeur seulement, avec code ----
    BEGIN PERFORM * FROM cloud_ecran_editeur_reseau_rs4_etat(ti); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'titulaire refusé (état)';
    refuse := false;
    BEGIN PERFORM * FROM cloud_ecran_editeur_reseau_rs4_regler(ti, true, true, pg_temp.code_action()); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'titulaire refusé (changement)';
    ASSERT (SELECT active FROM cloud_ecran_editeur_reseau_rs4_etat(ed)) = false, 'état vu par l''éditeur : faux';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_regler(ed, NULL, true, pg_temp.code_action())) = 'format', 'valeur absente';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_regler(ed, false, false, pg_temp.code_action())) = 'inchange', 'déjà faux : inchangé, sans code consommé';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_regler(ed, true, false, pg_temp.code_action())) = 'conditions', 'activation sans la case R1 à R5 : refusée en base, code non consommé';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_regler(ed, true, NULL, pg_temp.code_action())) = 'conditions', 'case absente : refusée';
    ASSERT (SELECT active FROM reseau_rs4_reglage) = false, 'toujours faux sans la case';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_regler(ed, true, true, repeat('d', 64))) IN ('faux', 'aucun'), 'code exigé';
    ASSERT (SELECT active FROM reseau_rs4_reglage) = false, 'refusé : toujours faux';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_regler(ed, true, true, pg_temp.code_action())) = 'ok', 'activé';
    ASSERT (SELECT active FROM cloud_ecran_editeur_reseau_rs4_etat(ed)) = true AND (SELECT par FROM cloud_ecran_editeur_reseau_rs4_etat(ed)) = 'Éditeur 0621', 'activé par l''éditeur';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_regler(ed, true, true, pg_temp.code_action())) = 'inchange', 'déjà vrai : inchangé';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reseau_zone_activee'), 'journal de sécurité';

    -- ---- Limites réglables par l'éditeur : bornes en base, code, journal, titulaire refusé ----
    BEGIN PERFORM * FROM cloud_ecran_editeur_reseau_rs4_limites(ti, 60, 20, 4, 6, 25, pg_temp.code_action()); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'limites : titulaire refusé';
    refuse := false;
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, NULL, 20, 4, 6, 25, pg_temp.code_action())) = 'format', 'valeur absente';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, 0, 10, 3, 5, 20, pg_temp.code_action())) = 'limite_jour', 'jour : minimum 1';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, 1001, 10, 3, 5, 20, pg_temp.code_action())) = 'limite_jour', 'jour : maximum 1000';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, 50, 101, 3, 5, 20, pg_temp.code_action())) = 'limite_minute', 'minute : maximum 100';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, 50, 10, 11, 5, 20, pg_temp.code_action())) = 'essais', 'essais : maximum 10';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, 50, 10, 3, 21, 20, pg_temp.code_action())) = 'plafond', 'plafond : maximum 20';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, 50, 10, 3, 5, 4, pg_temp.code_action())) = 'resultats', 'résultats : minimum 5';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, 50, 10, 3, 5, 51, pg_temp.code_action())) = 'resultats', 'résultats : maximum 50';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, 50, 10, 3, 5, 20, pg_temp.code_action())) = 'inchange', 'mêmes valeurs : inchangé';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, 60, 20, 4, 6, 25, repeat('d', 64))) IN ('faux', 'aucun'), 'code exigé';
    ASSERT (SELECT limite_jour FROM reseau_rs4_reglage) = 50, 'refusé : rien n''est changé';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, 60, 20, 4, 6, 25, pg_temp.code_action())) = 'ok', 'limites changées';
    ASSERT (SELECT limite_jour || '/' || limite_minute || '/' || essais_quantites || '/' || plafond_defaut || '/' || resultats_max FROM reseau_rs4_reglage) = '60/20/4/6/25', 'valeurs enregistrées';
    ASSERT (SELECT limite_jour FROM cloud_ecran_editeur_reseau_rs4_etat(ed)) = 60, 'état rendu à l''écran';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reseau_zone_limites' AND detail LIKE '%60 par jour (avant 50)%'), 'journal de sécurité : avant et après';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'reseau_limites' AND resultat = 'ok'), 'journal des accès de l''éditeur';
    ASSERT (SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites(ed, 50, 10, 3, 5, 20, pg_temp.code_action())) = 'ok', 'valeurs par défaut remises pour la suite';

    -- ---- État pour le poste ----
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_rs4_etat(ca) x WHERE x.reseau IS NULL AND x.actif) = 1, 'ligne d''état actif';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_rs4_etat(ca) x WHERE x.reseau IN ('defaut:national', 'defaut:wilaya', 'entraide:11111111-0000-0000-0000-000000000621') AND x.pret) = 3,
        'trois réseaux, prêts (cercles activés, charte signée)';
    UPDATE reseau_rs4_reglage SET limite_minute = 100;   -- la rafale a son propre essai plus bas

    -- ---- Contrôles de la demande ----
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'n''importe quoi', 'T62A', NULL, 2)) = 'reseau_inconnu', 'format du réseau';
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'defaut:commune', 'T62A', NULL, 2)) = 'non_membre', 'réseau dont A n''est pas membre (076)';
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'entraide:22222222-0000-0000-0000-000000000621', 'T62A', NULL, 2)) = 'non_membre', 'entraide inconnue (076 : non membre)';
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'defaut:national', NULL, NULL, 2)) = 'produit_sans_cle', 'produit sans clé';
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 0)) = 'quantite_invalide', 'quantité 0';
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 21)) = 'quantite_invalide', 'quantité au-dessus de 20';
    PERFORM set_config('app.officine_id', d::text, true);
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(cd, 'defaut:national', 'T62A', NULL, 2) LIMIT 1) <> 'non_adherent', 'cercle zone de D non activé : D cherche quand même (076)';
    PERFORM set_config('app.officine_id', e::text, true);
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ce, 'defaut:national', 'T62A', NULL, 2)) = 'non_membre', 'E n''est pas membre du réseau national (076)';
    PERFORM set_config('app.officine_id', f::text, true);
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(cf, 'defaut:national', 'T62A', NULL, 2)) = 'charte', 'charte courante non signée par F';
    PERFORM set_config('app.officine_id', a::text, true);
    ASSERT (SELECT count(*) FROM reseau_consultation WHERE officine_cherche IN (e, f)) = 0, 'refus de contrôle : rien journalisé (076 : D, membre, cherche et est journalisée)';

    -- ---- Recherche dans le réseau national : oui/non, plus proche d'abord, jamais de quantité ----
    SELECT count(*) INTO n FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 2);
    ASSERT n = 2, 'B et C peuvent fournir 2 boîtes (D hors cercle, F sans charte)';
    SELECT * INTO r FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 2) ORDER BY distance_km NULLS LAST LIMIT 1;
    ASSERT r.statut = 'ok' AND r.nom = 'Pharmacie B' AND r.resultat = 'disponible' AND r.adresse = '2 rue B' AND r.telephone = '021000002', 'B d''abord, avec adresse et téléphone';
    ASSERT (SELECT zone FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 2) WHERE nom = 'Pharmacie B') IN ('commune', 'daira'), 'B : même daïra';
    ASSERT (SELECT zone FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 2) WHERE nom = 'Pharmacie C') IN ('region', 'national'), 'C : autre wilaya';
    ASSERT (SELECT distance_km FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 2) WHERE nom = 'Pharmacie C') >
           (SELECT distance_km FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 2) WHERE nom = 'Pharmacie B'), 'C plus loin que B';
    ASSERT (SELECT count(*) FROM information_schema.columns WHERE table_name = 'reseau_consultation' AND column_name = 'quantite') = 0, 'aucune colonne de quantité réelle';
    -- Script 130 : C (2 utilisables sur 3 demandées) répond « Majorité » (au moins la moitié) ; avant le 130 : non rendue
    ASSERT (SELECT count(*) FILTER (WHERE z.nom = 'Pharmacie B') = 1
               AND count(*) FILTER (WHERE z.nom = 'Pharmacie C')
                   = CASE WHEN EXISTS (SELECT 1 FROM pg_proc WHERE proname = 'cloud_poste_reseau_zone' AND prosrc LIKE '%Script 130%') THEN 1 ELSE 0 END
            FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 3) z),
        '3 boîtes : B (oui) ; C a 2 utilisables (Majorité depuis le 130)';
    -- Quantité demandée au-dessus du plafond par défaut (5) : personne ne répond
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 6)) = 0, 'au-dessus du plafond : aucune réponse';
    SELECT recherche_id INTO rech FROM reseau_consultation WHERE officine_cherche = a AND resultat = 'recherche' AND quantite_demandee = 2 AND reseau = 'defaut:national' ORDER BY id LIMIT 1;
    ASSERT (SELECT count(*) FROM reseau_consultation WHERE recherche_id = rech) = 3, 'une recherche : ligne de A + lignes de B et C (stock lu)';
    ASSERT (SELECT count(DISTINCT cercle) FROM reseau_consultation WHERE recherche_id = rech) = 1 AND (SELECT cercle FROM reseau_consultation WHERE recherche_id = rech LIMIT 1) = 'zone', 'cercle zone';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_consultation WHERE recherche_id = rech AND officine_consultee IN (d, f)), 'D et F non consultées';
    -- Une même quantité répétée n'est pas un essai ; la 4e quantité différente du jour est refusée
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 2)) = 2, 'même quantité : répondu';
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 4)) = 'essais', 'quatrième quantité différente refusée';
    ASSERT EXISTS (SELECT 1 FROM reseau_consultation WHERE officine_cherche = a AND resultat = 'essais' AND quantite_demandee = 4), 'refus journalisé';
    ASSERT EXISTS (SELECT 1 FROM reseau_signalement WHERE officine_id = a AND reseau = 'defaut:national' AND regle = 'essais_quantites' AND palier = 'rappel'),
        'détection : essais de quantités signalés, rappel à l''ordre';
    -- Une autre clé produit a ses propres essais
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 5)) = 'essais', 'toujours refusé pour ce produit';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_zone(ca, 'defaut:wilaya', 'T62A', NULL, 4)) = 1, 'autre réseau : ses propres essais (B seule dans la wilaya)';

    -- ---- Catégorie du produit : « exclu » même si l'officine ne détient pas le produit ----
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62P', NULL, 1)) = 'produit_exclu', 'psychotrope exclu par toutes les officines du réseau';
    ASSERT EXISTS (SELECT 1 FROM reseau_consultation WHERE officine_cherche = a AND cle = 'N:T62P' AND officine_consultee = b AND resultat = 'exclu'), 'exclusion journalisée chez B (stock lu)';
    UPDATE reseau_cercle SET exclure_psychotropes = false WHERE officine_id = 'cccccccc-0000-0000-0000-000000000621' AND cercle = 'zone';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62P', NULL, 1)) = 0, 'mais C n''en a pas et B l''exclut : aucune réponse';
    UPDATE reseau_cercle SET exclure_psychotropes = true WHERE officine_id = 'cccccccc-0000-0000-0000-000000000621' AND cercle = 'zone';

    -- ---- Réseau d'entraide ----
    SELECT * INTO r FROM cloud_poste_reseau_zone(ca, 'entraide:11111111-0000-0000-0000-000000000621', 'T62A', NULL, 1);
    ASSERT r.statut = 'ok' AND r.nom = 'Pharmacie B' AND r.resultat = 'disponible', 'entraide : B répond, E (sans stock) non';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_zone(ca, 'entraide:11111111-0000-0000-0000-000000000621', 'T62A', NULL, 1)) = 1, 'une seule officine';
    ASSERT EXISTS (SELECT 1 FROM reseau_consultation WHERE officine_cherche = a AND reseau = 'entraide:11111111-0000-0000-0000-000000000621' AND cercle = 'sous_reseaux'), 'journal du réseau d''entraide';
    PERFORM set_config('app.officine_id', e::text, true);
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ce, 'entraide:11111111-0000-0000-0000-000000000621', 'T62A', NULL, 1)) = 'ok', 'E (membre, cercle actif) peut chercher';
    PERFORM set_config('app.officine_id', a::text, true);
    -- Script 076 : partage retiré, A reste membre du réseau d'entraide : recherche permise
    UPDATE reseau_cercle SET actif = false WHERE officine_id = a AND cercle = 'sous_reseaux';
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'entraide:11111111-0000-0000-0000-000000000621', 'T62A', NULL, 1) LIMIT 1) = 'ok', 'cercle des réseaux d''entraide non activé : membre, recherche permise (076)';
    UPDATE reseau_cercle SET actif = true WHERE officine_id = a AND cercle = 'sous_reseaux';

    -- ---- Suspension ----
    INSERT INTO reseau_suspension (reseau, officine_id, debut, fin) VALUES ('entraide:11111111-0000-0000-0000-000000000621', a, now() - interval '1 hour', now() + interval '1 day');
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'entraide:11111111-0000-0000-0000-000000000621', 'T62A', NULL, 1)) = 'suspendu', 'recherches suspendues dans ce réseau';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_zone(ca, 'defaut:wilaya', 'T62A', NULL, 2)) = 1, 'autre réseau non touché par la suspension';
    DELETE FROM reseau_suspension WHERE officine_id = a;

    -- ---- Limites : par minute, par jour (refus journalisés, rien lu) ----
    UPDATE reseau_rs4_reglage SET limite_minute = 1;
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'defaut:wilaya', 'T62A', NULL, 2)) = 'rafale', 'rafale : 1 recherche par minute';
    ASSERT EXISTS (SELECT 1 FROM reseau_consultation WHERE officine_cherche = a AND resultat = 'rafale'), 'rafale journalisée';
    UPDATE reseau_rs4_reglage SET limite_minute = 100;
    SELECT count(*) INTO n FROM reseau_consultation WHERE officine_cherche = a AND resultat = 'recherche' AND cercle IN ('zone', 'sous_reseaux');
    UPDATE reseau_rs4_reglage SET limite_jour = n;
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'defaut:wilaya', 'T62A', NULL, 2)) = 'limite', 'limite du jour atteinte';
    ASSERT EXISTS (SELECT 1 FROM reseau_consultation WHERE officine_cherche = a AND resultat = 'limite' AND officine_consultee = a), 'refus « limite » journalisé';
    UPDATE reseau_rs4_reglage SET limite_jour = 50;
    -- Dépassement : le titulaire consulté (B) et celui qui cherche (A) sont prévenus, une seule fois par jour et par couple
    PERFORM set_config('app.officine_id', b::text, true);
    SELECT count(*) INTO n FROM ordre_central o WHERE o.officine_id = b AND o.type = 'reseau_message' AND o.donnees ->> 'texte' LIKE '%Limite de recherches dépassée%';
    ASSERT n = 1, 'B prévenue une fois du dépassement';
    ASSERT NOT EXISTS (SELECT 1 FROM ordre_central o WHERE o.officine_id = b AND o.donnees ->> 'texte' LIKE '%Pharmacie A%'), 'l''officine qui cherche n''est pas nommée';
    PERFORM set_config('app.officine_id', a::text, true);
    SELECT count(*) INTO n FROM ordre_central o WHERE o.officine_id = a AND o.type = 'reseau_message' AND o.donnees ->> 'texte' LIKE '%Limite de recherches atteinte%';
    ASSERT n = 1, 'A prévenue une fois (rafale, puis limite du jour : même couple, même jour)';
    ASSERT (SELECT count(*) FROM reseau_limite_notifiee WHERE officine_cherche = a AND jour = (now() AT TIME ZONE 'Africa/Algiers')::date) >= 1, 'couple noté';
    -- Limite propre à l'officine consultée (C : une recherche par jour)
    UPDATE reseau_cercle SET recherches_jour = 1 WHERE officine_id = 'cccccccc-0000-0000-0000-000000000621' AND cercle = 'zone';
    DELETE FROM reseau_limite_notifiee WHERE officine_consultee = 'cccccccc-0000-0000-0000-000000000621';   -- C avait déjà été prévenue lors du refus « essais » : on isole ici la limite propre à C
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 2)) = 1, 'C n''est plus consultable aujourd''hui : seule B répond';
    PERFORM set_config('app.officine_id', 'cccccccc-0000-0000-0000-000000000621', true);
    ASSERT (SELECT count(*) FROM ordre_central o WHERE o.officine_id = 'cccccccc-0000-0000-0000-000000000621' AND o.type = 'reseau_message' AND o.donnees ->> 'texte' LIKE '%Limite de recherches dépassée%') = 2,
        'C prévenue de la limite de ses recherches du jour';
    PERFORM set_config('app.officine_id', a::text, true);
    PERFORM * FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T62A', NULL, 2);
    PERFORM set_config('app.officine_id', 'cccccccc-0000-0000-0000-000000000621', true);
    ASSERT (SELECT count(*) FROM ordre_central o WHERE o.officine_id = 'cccccccc-0000-0000-0000-000000000621' AND o.type = 'reseau_message' AND o.donnees ->> 'texte' LIKE '%Limite de recherches dépassée%') = 2,
        'pas de seconde notification le même jour pour le même couple';
    PERFORM set_config('app.officine_id', a::text, true);
    UPDATE reseau_cercle SET recherches_jour = NULL WHERE officine_id = 'cccccccc-0000-0000-0000-000000000621' AND cercle = 'zone';

    -- ---- Consultations : jamais les lignes de l'officine qui cherche ; officine non nommée hors groupe ----
    PERFORM set_config('app.officine_id', a::text, true);
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_consultations(ca, 1, 100) x WHERE x.cercle IN ('zone', 'sous_reseaux')) = 0, 'A ne voit pas ses propres recherches comme des consultations';
    PERFORM set_config('app.officine_id', b::text, true);
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_consultations(cb, 1, 100) x WHERE x.cercle = 'zone') >= 2, 'B voit les consultations de son stock';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_consultations(cb, 1, 100) x WHERE x.cercle IN ('zone', 'sous_reseaux') AND x.officine IS NOT NULL) = 0, 'officine qui cherche non nommée hors groupe';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_consultations(cb, 1, 100) x WHERE x.resultat IN ('recherche', 'rafale', 'essais', 'limite')) = 0, 'aucun refus ni marqueur montré';
    PERFORM set_config('app.officine_id', a::text, true);

    -- ---- Groupe du titulaire : détection sur toutes les recherches, rappel seulement ----
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_groupe(ca, 'T62A', NULL, 1)) = 1, 'groupe 1';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_groupe(ca, 'T62A', NULL, 2)) = 1, 'groupe 2';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_groupe(ca, 'T62A', NULL, 3)) = 1, 'groupe 3';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_signalement WHERE officine_id = a AND reseau = 'groupe'), 'trois quantités : pas de signalement';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_groupe(ca, 'T62A', NULL, 4)) = 1, 'groupe 4 : jamais refusé dans le groupe (aucune restriction)';
    ASSERT EXISTS (SELECT 1 FROM reseau_signalement WHERE officine_id = a AND reseau = 'groupe' AND regle = 'essais_quantites' AND palier = 'rappel'), 'quatre quantités : rappel d''information';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_suspension WHERE officine_id = a AND reseau = 'groupe'), 'aucune suspension dans le groupe';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_dossier WHERE officine_id = a) AND NOT EXISTS (SELECT 1 FROM reseau_vote WHERE vise_officine = a), 'ni dossier ni vote';
    ASSERT (SELECT count(DISTINCT recherche_id) FROM reseau_consultation WHERE officine_cherche = a AND reseau = 'groupe') = 5, 'une valeur de recherche par recherche du groupe';

    -- La notification du groupe est une information (sans menace d'exclusion)
    PERFORM set_config('app.officine_id', a::text, true);
    ASSERT EXISTS (SELECT 1 FROM ordre_central o WHERE o.officine_id = a AND o.type = 'reseau_message' AND o.donnees ->> 'sujet' = 'rappel'
                   AND o.donnees ->> 'texte' LIKE '%groupe du titulaire%' AND o.donnees ->> 'texte' LIKE '%Aucune sanction%'), 'message d''information du groupe';
    PERFORM set_config('app.officine_id', '', true);
END $$;

\echo 'Tests 062 : tous réussis (transaction annulée)'
ROLLBACK;
