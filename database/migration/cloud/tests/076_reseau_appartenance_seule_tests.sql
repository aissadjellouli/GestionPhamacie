-- =====================================================================
-- Tests du script 076 (seule l'appartenance au réseau donne le droit d'y chercher), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/076_reseau_appartenance_seule_tests.sql
-- Droits ; appartenance (groupe, réseau d'entraide, aucun réseau) ; A membre sans partager cherche dans le groupe, dans son réseau
-- d'entraide et en cascade ; Z membre d'aucun réseau : non_membre partout, rien au journal ; « prêt » sans partage ; une officine
-- consultée qui ne partage pas n'est jamais lue ; rejeu du 076 et du 066 sans ramener les anciennes définitions.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

\ir ../076_reseau_appartenance_seule.sql
\ir ../076_reseau_appartenance_seule.sql

DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_appartenance(text)', 'EXECUTE'), 'appartenance : API des postes';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_reseau_appartenance(text)', 'EXECUTE'), 'appartenance : fermée aux écrans';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_reseau_appartenance(text)', 'EXECUTE'), 'appartenance : fermée à PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_membre_d_un_reseau(uuid)', 'EXECUTE'), 'membre d''un réseau : fonction interne';
    ASSERT (SELECT bool_and(p.prosecdef AND p.proconfig::text LIKE '%search_path=public, pg_temp%') FROM pg_proc p
            WHERE p.proname IN ('cloud_poste_reseau_appartenance', 'cloud_reseau_membre_d_un_reseau')), 'SECURITY DEFINER, search_path fixé';
END $$;

-- Officines : A (cherche, ne partage rien), B (même titulaire : groupe, partage), C (réseau d'entraide avec A, partage),
-- D (même titulaire, ne partage pas : jamais lue), Z (membre d'aucun réseau, partage tout)
INSERT INTO officine (id, libelle) SELECT ('a0000000-0000-0000-0000-00000000076' || x)::uuid, 'Essai 076 ' || x
FROM unnest(ARRAY['1', '2', '3', '4', '9']) x;
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance) VALUES
    (repeat('b', 63) || '1', 'a0000000-0000-0000-0000-000000000761', 'principal', '7601', now() + interval '1 year'),
    (repeat('b', 63) || '9', 'a0000000-0000-0000-0000-000000000769', 'principal', '7609', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t76', 'Titulaire 076', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't76@exemple.invalid', 'tests 076');
    PERFORM cloud_compte_distant_creer('titulaire.t76b', 'Titulaire 076 bis', 'titulaire', '$2a$12$' || repeat('u', 53), NULL, 't76b@exemple.invalid', 'tests 076');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par) SELECT c.id, o.id, 'tests 076' FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t76' AND o.id IN ('a0000000-0000-0000-0000-000000000761', 'a0000000-0000-0000-0000-000000000762', 'a0000000-0000-0000-0000-000000000764');
INSERT INTO reseau_groupe_confirmation (officine_id) VALUES ('a0000000-0000-0000-0000-000000000761'), ('a0000000-0000-0000-0000-000000000762'),
    ('a0000000-0000-0000-0000-000000000764');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
SELECT ('a0000000-0000-0000-0000-00000000076' || x)::uuid, 'Pharmacie ' || x, '02100076' || x, '16', 'Kouba' FROM unnest(ARRAY['1', '2', '3', '4', '9']) x;
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c
WHERE o.libelle LIKE 'Essai 076 %' AND c.identifiant = 'titulaire.t76b';
-- Cercles : A et D ne partagent rien ; B, C, Z partagent tout (groupe en quantité exacte, réserve 0)
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, x.cercle, o.libelle NOT IN ('Essai 076 1', 'Essai 076 4'), CASE WHEN x.cercle = 'groupe' THEN 'quantite' ELSE 'oui_non' END, true, true,
       CASE WHEN x.cercle = 'groupe' THEN NULL ELSE 5 END, CASE WHEN x.cercle = 'groupe' THEN 0 END, CASE WHEN x.cercle = 'groupe' THEN NULL ELSE 50 END
FROM officine o, (VALUES ('groupe'), ('zone'), ('sous_reseaux')) x(cercle) WHERE o.libelle LIKE 'Essai 076 %';
-- Réseau d'entraide P : A et C
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT 'b0000000-0000-0000-0000-000000000760', 'Entraide 076 P', 'entraide076p', 'prive', 'a0000000-0000-0000-0000-000000000761', c.id
FROM compte_distant c WHERE c.identifiant = 'titulaire.t76b';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT 'b0000000-0000-0000-0000-000000000760', o.id, c.id FROM officine o, compte_distant c
WHERE c.identifiant = 'titulaire.t76b' AND o.id IN ('a0000000-0000-0000-0000-000000000761', 'a0000000-0000-0000-0000-000000000763');
-- Stocks du produit T76 : B 9, C 6, D 8 (D ne partage pas : jamais lue), Z 7
INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible)
SELECT ('a0000000-0000-0000-0000-00000000076' || x.n)::uuid, 'N:T76', x.q, 2, false, false FROM (VALUES ('2', 9), ('3', 6), ('4', 8), ('9', 7)) x(n, q);
UPDATE reseau_rs4_reglage SET active = true, limite_minute = 100, limite_jour = 1000, essais_quantites = 5 WHERE id = 1;

-- ---- Appartenance ----
DO $$ BEGIN
    ASSERT cloud_reseau_membre_d_un_reseau('a0000000-0000-0000-0000-000000000761'), 'A : membre (groupe et entraide)';
    ASSERT cloud_reseau_membre_d_un_reseau('a0000000-0000-0000-0000-000000000763'), 'C : membre (entraide seulement)';
    ASSERT NOT cloud_reseau_membre_d_un_reseau('a0000000-0000-0000-0000-000000000769'), 'Z : membre d''aucun réseau';
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000761', true);
    ASSERT cloud_poste_reseau_appartenance(repeat('b', 63) || '1'), 'poste A : membre';
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000769', true);
    ASSERT NOT cloud_poste_reseau_appartenance(repeat('b', 63) || '9'), 'poste Z : membre d''aucun réseau';
    -- Entraide dissoute : C n'est plus membre de rien
    UPDATE reseau_entraide SET dissous_le = now() WHERE id = 'b0000000-0000-0000-0000-000000000760';
    ASSERT NOT cloud_reseau_membre_d_un_reseau('a0000000-0000-0000-0000-000000000763'), 'C : réseau d''entraide dissous';
    ASSERT cloud_reseau_membre_d_un_reseau('a0000000-0000-0000-0000-000000000761'), 'A : toujours dans le groupe';
    UPDATE reseau_entraide SET dissous_le = NULL WHERE id = 'b0000000-0000-0000-0000-000000000760';
END $$;

-- ---- A, membre sans partager : cherche dans le groupe, dans son réseau d'entraide et en cascade ; D (ne partage pas) jamais lue ----
DO $$
DECLARE c text := repeat('b', 63) || '1'; noms text; s text;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000761', true);
    SELECT string_agg(g.nom || ':' || g.resultat, ',' ORDER BY g.nom) INTO noms FROM cloud_poste_reseau_groupe(c, 'T76', NULL, 2) g WHERE g.statut = 'ok';
    ASSERT noms = 'Pharmacie 2:quantite', format('groupe : B seule, D (sans partage) jamais lue (%s)', noms);
    SELECT string_agg(z.statut || ':' || coalesce(z.nom, '-'), ',') INTO noms
    FROM cloud_poste_reseau_zone(c, 'entraide:b0000000-0000-0000-0000-000000000760', 'T76', NULL, 2) z;
    ASSERT noms = 'ok:Pharmacie 3', format('entraide : C trouvée (%s)', noms);
    SELECT string_agg(x.nom || ':' || x.niveau, ',' ORDER BY x.ordinality) INTO noms
    FROM cloud_poste_reseau_cascade(c, 'T76', NULL, 2, NULL, NULL, NULL) WITH ORDINALITY x WHERE x.statut = 'ok';
    ASSERT noms = 'Pharmacie 2:groupe,Pharmacie 3:entraide', format('cascade : groupe puis entraide (%s)', noms);
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_reseau_cascade(c, 'T76', NULL, 2, NULL, NULL, NULL) x WHERE x.raison = 'non_adherent'), 'cascade : plus de saut non_adherent';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_consultation WHERE officine_cherche = 'a0000000-0000-0000-0000-000000000761'
                       AND officine_consultee = 'a0000000-0000-0000-0000-000000000764'), 'D (sans partage) jamais au journal';
    -- Pas membre du réseau national : non_membre (et non plus reseau_inconnu)
    SELECT statut INTO s FROM cloud_poste_reseau_zone(c, 'defaut:national', 'T76', NULL, 2);
    ASSERT s = 'non_membre', format('réseau national dont A n''est pas membre : %s', s);
    -- « Prêt » : charte signée suffit, même sans partage
    ASSERT (SELECT pret FROM cloud_poste_reseau_rs4_etat(c) WHERE reseau = 'entraide:b0000000-0000-0000-0000-000000000760'), 'état : A prête sans partager';
END $$;

-- ---- Z, membre d'aucun réseau : refusée partout, rien au journal ----
DO $$
DECLARE c text := repeat('b', 63) || '9'; s text;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000769', true);
    SELECT statut INTO s FROM cloud_poste_reseau_groupe(c, 'T76', NULL, 2);
    ASSERT s = 'non_membre', format('groupe : %s', s);
    SELECT statut INTO s FROM cloud_poste_reseau_zone(c, 'entraide:b0000000-0000-0000-0000-000000000760', 'T76', NULL, 2);
    ASSERT s = 'non_membre', format('entraide : %s', s);
    ASSERT (SELECT string_agg(x.statut, ',') FROM cloud_poste_reseau_cascade(c, 'T76', NULL, 2, NULL, NULL, NULL) x) = 'non_membre', 'cascade : refus global';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_consultation WHERE officine_cherche = 'a0000000-0000-0000-0000-000000000769'), 'Z : rien au journal';
END $$;

-- ---- Rejeu du 066 : la définition du 076 reste (le 069 ouvre sa propre transaction : son rejeu est vérifié à part) ----
SET client_min_messages = warning;
\ir ../066_reseau_exceptions_poste.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND prosrc LIKE '%Script 076%'
            AND proname IN ('cloud_poste_reseau_groupe', 'cloud_poste_reseau_zone', 'cloud_poste_reseau_cascade', 'cloud_poste_reseau_rs4_etat')) = 4,
        'rejeu du 066 : définitions du 076 gardées';
    PERFORM set_config('app.officine_id', '', true);
END $$;

\echo 'Tests 076 : tous réussis (transaction annulée)'
ROLLBACK;
