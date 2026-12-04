-- =====================================================================
-- Tests du script 067 (recherche en cascade dans tous les réseaux), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/067_reseau_recherche_cascade_tests.sql
-- Droits ; statuts globaux (clé, quantité, lieu, recherche précédente) ; ordre des niveaux (groupe, réseaux privés, commune, daïra, wilaya,
-- région, national) ; une officine interrogée une seule fois (même si elle a répondu « non ») ; groupe en quantité, ailleurs « disponible »
-- seulement ; niveaux sautés (non membre, non adhérent, RS4 désactivé, plus de 20 boîtes) ; lieu préféré (filtre et centre) ; « Élargir »
-- (officines déjà interrogées exclues) ; limites : une cascade = une recherche, refus « essais » avec groupe gardé ; journal en une instruction.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid)', 'EXECUTE'), 'cascade : API des postes';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid)', 'EXECUTE'), 'cascade : fermée aux écrans';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid)', 'EXECUTE'), 'cascade : fermée à PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_centre_lieu(text, text)', 'EXECUTE'), 'centre : fonction interne';
    ASSERT (SELECT bool_and(p.prosecdef AND p.proconfig::text LIKE '%search_path=public, pg_temp%') FROM pg_proc p
            WHERE p.proname IN ('cloud_poste_reseau_cascade', 'cloud_reseau_centre_lieu')), 'SECURITY DEFINER, search_path fixé';
END $$;

-- Officines : A cherche ; B même titulaire (groupe) ; C membre du réseau privé P ; D, E même commune (Kouba) ; F même daïra ; G même wilaya ;
-- H autre wilaya (national). Toutes à Kouba sauf F, G, H.
INSERT INTO officine (id, libelle) SELECT ('a0000000-0000-0000-0000-00000000067' || x)::uuid, 'Essai 067 ' || upper(x)
FROM unnest(ARRAY['1', '2', '3', '4', '5', '6', '7', '8']) x;
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '7', 'a0000000-0000-0000-0000-000000000671', 'principal', '6701', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t67', 'Titulaire 067', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't67@exemple.invalid', 'tests 067');
    PERFORM cloud_compte_distant_creer('titulaire.t67b', 'Titulaire 067 bis', 'titulaire', '$2a$12$' || repeat('u', 53), NULL, 't67b@exemple.invalid', 'tests 067');
END $$;
-- Groupe : A et B rattachées au même titulaire, toutes deux confirmées
INSERT INTO compte_officine (compte_id, officine_id, accorde_par) SELECT c.id, o.id, 'tests 067' FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t67' AND o.id IN ('a0000000-0000-0000-0000-000000000671', 'a0000000-0000-0000-0000-000000000672');
INSERT INTO reseau_groupe_confirmation (officine_id) VALUES ('a0000000-0000-0000-0000-000000000671'), ('a0000000-0000-0000-0000-000000000672');

DO $$
DECLARE k int := (SELECT id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba');
        kd int := (SELECT daira_id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba');
        f int := (SELECT id FROM ref_commune WHERE daira_id = (SELECT daira_id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba')
                  AND nom <> 'Kouba' AND latitude IS NOT NULL ORDER BY id LIMIT 1);
        w int := (SELECT id FROM ref_commune WHERE wilaya_code = '16' AND daira_id <> (SELECT daira_id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba')
                  AND latitude IS NOT NULL ORDER BY id LIMIT 1);
        h int := (SELECT id FROM ref_commune WHERE wilaya_code = '31' AND latitude IS NOT NULL ORDER BY id LIMIT 1);
BEGIN
    ASSERT k IS NOT NULL AND f IS NOT NULL AND w IS NOT NULL AND h IS NOT NULL, 'communes du référentiel trouvées';
    INSERT INTO reseau_officine (officine_id, nom, telephone, adresse, wilaya_code, commune, commune_id) VALUES
        ('a0000000-0000-0000-0000-000000000671', 'Pharmacie A', '021000671', '1 rue A', '16', 'Kouba', k),
        ('a0000000-0000-0000-0000-000000000672', 'Pharmacie B', '021000672', '2 rue B', '16', 'Kouba', k),
        ('a0000000-0000-0000-0000-000000000673', 'Pharmacie C', '021000673', '3 rue C', '16', 'Kouba', k),
        ('a0000000-0000-0000-0000-000000000674', 'Pharmacie D', '021000674', '4 rue D', '16', 'Kouba', k),
        ('a0000000-0000-0000-0000-000000000675', 'Pharmacie E', '021000675', '5 rue E', '16', 'Kouba', k),
        ('a0000000-0000-0000-0000-000000000676', 'Pharmacie F', '021000676', '6 rue F', '16', (SELECT nom FROM ref_commune WHERE id = f), f),
        ('a0000000-0000-0000-0000-000000000677', 'Pharmacie G', '021000677', '7 rue G', '16', (SELECT nom FROM ref_commune WHERE id = w), w),
        ('a0000000-0000-0000-0000-000000000678', 'Pharmacie H', '041000678', '8 rue H', '31', (SELECT nom FROM ref_commune WHERE id = h), h);
    -- Adhésions par défaut selon la localisation (codes rendus par cloud_reseau_defaut_proposes)
    INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
    SELECT o.id, p.niveau, p.code, (SELECT max(version) FROM reseau_charte), (SELECT id FROM compte_distant WHERE identifiant = 'titulaire.t67b')
    FROM officine o CROSS JOIN LATERAL cloud_reseau_defaut_proposes(o.id) p
    WHERE o.libelle LIKE 'Essai 067 %' AND p.code IS NOT NULL AND p.motif IS NULL;
END $$;
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c
WHERE o.libelle LIKE 'Essai 067 %' AND c.identifiant = 'titulaire.t67b';
-- Cercles : tout actif ; groupe en quantité exacte, réserve 0 ; zone et réseaux privés : oui/non
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, x.cercle, true, CASE WHEN x.cercle = 'groupe' THEN 'quantite' ELSE 'oui_non' END, true, true, NULL, CASE WHEN x.cercle = 'groupe' THEN 0 END, NULL
FROM officine o, (VALUES ('groupe'), ('zone'), ('sous_reseaux')) x(cercle) WHERE o.libelle LIKE 'Essai 067 %';
-- Réseau privé P : A, C, D (D est aussi à Kouba : vue dans P, elle ne doit plus être interrogée au niveau commune)
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT 'b0000000-0000-0000-0000-000000000670', 'Entraide 067 P', 'entraide067p', 'prive', 'a0000000-0000-0000-0000-000000000671', c.id
FROM compte_distant c WHERE c.identifiant = 'titulaire.t67b';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT 'b0000000-0000-0000-0000-000000000670', o.id, c.id FROM officine o, compte_distant c
WHERE c.identifiant = 'titulaire.t67b' AND o.id IN ('a0000000-0000-0000-0000-000000000671', 'a0000000-0000-0000-0000-000000000673', 'a0000000-0000-0000-0000-000000000674');
-- Stocks du produit T67 : B 9 ; C 6 ; D 1 (« non » au niveau privé) ; E 6 ; F 6 ; G 6 ; H 6 (minimum 2 partout)
INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible)
SELECT ('a0000000-0000-0000-0000-00000000067' || x.n)::uuid, 'N:T67', x.q, 2, false, false
FROM (VALUES ('2', 9), ('3', 6), ('4', 1), ('5', 6), ('6', 6), ('7', 6), ('8', 6)) x(n, q);
UPDATE reseau_rs4_reglage SET active = true, limite_minute = 100, limite_jour = 1000, essais_quantites = 3 WHERE id = 1;

-- ---- Statuts globaux ----
DO $$
DECLARE c text := repeat('a', 63) || '7'; s text;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000671', true);
    SELECT statut INTO s FROM cloud_poste_reseau_cascade(c, NULL, NULL, 2, NULL, NULL, NULL);
    ASSERT s = 'produit_sans_cle', 'produit sans clé';
    SELECT statut INTO s FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 0, NULL, NULL, NULL);
    ASSERT s = 'quantite_invalide', 'quantité 0';
    SELECT statut INTO s FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 2, 'wilaya', '99', NULL);
    ASSERT s = 'lieu_invalide', 'wilaya inconnue';
    SELECT statut INTO s FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 2, 'commune', NULL, NULL);
    ASSERT s = 'lieu_invalide', 'type sans lieu';
    SELECT statut INTO s FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 2, NULL, NULL, gen_random_uuid());
    ASSERT s = 'precedente_inconnue', 'recherche précédente inconnue';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_consultation WHERE officine_cherche = 'a0000000-0000-0000-0000-000000000671'), 'refus globaux : rien au journal';
END $$;

-- ---- Ordre des niveaux, aucune officine en double, réponse selon le niveau ----
DO $$
DECLARE c text := repeat('a', 63) || '7'; r record; ordre text; v_rech uuid; n_rech int; n_lignes int;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000671', true);
    SELECT string_agg(x.nom || ':' || x.niveau, ',' ORDER BY x.ordinality) INTO ordre
    FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 2, NULL, NULL, NULL) WITH ORDINALITY x WHERE x.statut = 'ok';
    -- B (groupe), C (privé ; D interrogée en privé avec « non » : jamais plus loin), E (commune), F (daïra), G (wilaya), H (national)
    ASSERT ordre = 'Pharmacie B:groupe,Pharmacie C:entraide,Pharmacie E:commune,Pharmacie F:daira,Pharmacie G:wilaya,Pharmacie H:national',
        format('ordre des niveaux sans doublon : %s', ordre);
    SELECT * INTO r FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 2, NULL, NULL, NULL) x WHERE x.statut = 'ok' AND x.niveau = 'groupe';
    ASSERT r.resultat = 'quantite' AND r.quantite = 9, 'groupe : quantité exacte (réserve 0)';
    SELECT * INTO r FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 2, NULL, NULL, NULL) x WHERE x.statut = 'ok' AND x.niveau = 'commune';
    ASSERT r.resultat = 'disponible' AND r.quantite IS NULL AND r.peremption_proche IS NULL, 'hors groupe : disponible, jamais la quantité';
    -- Journal : D apparaît une seule fois (réseau privé), jamais au niveau commune ; une ligne « recherche » par cascade
    SELECT x.recherche_id INTO v_rech FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 2, NULL, NULL, NULL) x LIMIT 1;
    SELECT count(*) FILTER (WHERE resultat = 'recherche'), count(*) FILTER (WHERE officine_consultee = 'a0000000-0000-0000-0000-000000000674')
    INTO n_rech, n_lignes FROM reseau_consultation WHERE recherche_id = v_rech;
    ASSERT n_rech = 1, 'une cascade = une ligne « recherche »';
    ASSERT n_lignes = 1 AND (SELECT reseau FROM reseau_consultation WHERE recherche_id = v_rech AND officine_consultee = 'a0000000-0000-0000-0000-000000000674')
        = 'entraide:b0000000-0000-0000-0000-000000000670', 'D interrogée une seule fois, dans le réseau privé';
    ASSERT (SELECT reseau FROM reseau_consultation WHERE recherche_id = v_rech AND officine_consultee = 'a0000000-0000-0000-0000-000000000672') = 'groupe', 'B au journal du groupe';
END $$;

-- ---- Lieu préféré : seulement les officines du lieu ; « Élargir » n'interroge pas de nouveau ----
DO $$
DECLARE c text := repeat('a', 63) || '7'; ordre text; v_rech uuid; kd text; w31 text := '31';
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000671', true);
    SELECT string_agg(x.nom, ',' ORDER BY x.ordinality) INTO ordre
    FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 3, 'wilaya', w31, NULL) WITH ORDINALITY x WHERE x.statut = 'ok';
    ASSERT ordre = 'Pharmacie H', format('lieu wilaya 31 : seulement H (%s)', ordre);
    ASSERT (SELECT x.distance_km FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 3, 'wilaya', w31, NULL) x WHERE x.statut = 'ok') < 200,
        'distance depuis le centre de la wilaya choisie';
    -- Commune de Kouba, puis « Élargir » à sa daïra : B, C, E déjà interrogées ne reviennent pas ; F apparaît
    SELECT x.recherche_id INTO v_rech FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 4, 'commune', (SELECT id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba')::text, NULL) x LIMIT 1;
    kd := (SELECT daira_id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba')::text;
    SELECT string_agg(x.nom, ',' ORDER BY x.ordinality) INTO ordre
    FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 4, 'daira', kd, v_rech) WITH ORDINALITY x WHERE x.statut = 'ok';
    ASSERT ordre = 'Pharmacie F', format('élargir à la daïra : seulement F (%s)', ordre);
END $$;

-- ---- Niveaux sautés : RS4 désactivé (groupe seul), plus de 20 boîtes, non membre, non adhérent ----
DO $$
DECLARE c text := repeat('a', 63) || '7'; ordre text; sauts text;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000671', true);
    UPDATE reseau_rs4_reglage SET active = false WHERE id = 1;
    SELECT string_agg(x.nom, ',') FILTER (WHERE x.statut = 'ok'), string_agg(DISTINCT x.raison, ',') FILTER (WHERE x.statut = 'saute') INTO ordre, sauts
    FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 5, NULL, NULL, NULL) x;
    ASSERT ordre = 'Pharmacie B' AND sauts = 'indisponible_rs4', format('RS4 désactivé : groupe seul (%s / %s)', ordre, sauts);
    UPDATE reseau_rs4_reglage SET active = true WHERE id = 1;
    SELECT string_agg(DISTINCT x.raison, ',') FILTER (WHERE x.statut = 'saute') INTO sauts FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 25, NULL, NULL, NULL) x;
    ASSERT sauts = 'quantite', 'plus de 20 boîtes : hors groupe sauté';
    -- A quitte le niveau commune et désactive le cercle des réseaux privés
    DELETE FROM reseau_defaut_adhesion WHERE officine_id = 'a0000000-0000-0000-0000-000000000671' AND niveau = 'commune';
    UPDATE reseau_cercle SET actif = false WHERE officine_id = 'a0000000-0000-0000-0000-000000000671' AND cercle = 'sous_reseaux';
    SELECT string_agg(x.niveau || '=' || x.raison, ',' ORDER BY x.niveau) INTO sauts FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 2, NULL, NULL, NULL) x WHERE x.statut = 'saute';
    -- Script 076 : le cercle des réseaux privés désactivé chez A ne fait plus sauter son réseau privé (seule l'appartenance compte)
    ASSERT sauts = 'commune=non_membre', format('sautés : %s', sauts);
    -- Réseaux sautés : D et E (Kouba) sont alors interrogées au niveau daïra, jamais deux fois
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 2, NULL, NULL, NULL) x WHERE x.statut = 'ok' AND x.nom = 'Pharmacie E') = 1, 'E une seule fois';
END $$;

-- ---- Limites : quantités différentes comptées sur toutes les recherches hors groupe ; le groupe tourne quand même ----
DO $$
DECLARE c text := repeat('a', 63) || '7'; ordre text; sauts text; v_rech uuid;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000671', true);
    -- Quantités déjà demandées aujourd'hui : 2, 3, 4, 5, 6 (plus que la limite de 3) : une nouvelle quantité est refusée
    SELECT string_agg(x.nom, ',') FILTER (WHERE x.statut = 'ok'), string_agg(DISTINCT x.raison, ',') FILTER (WHERE x.statut = 'saute'), max(x.recherche_id::text)::uuid
    INTO ordre, sauts, v_rech FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 7, NULL, NULL, NULL) x;
    ASSERT ordre = 'Pharmacie B', format('essais : groupe gardé (%s)', ordre);
    ASSERT sauts LIKE '%essais%', format('essais : hors groupe refusé (%s)', sauts);
    ASSERT EXISTS (SELECT 1 FROM reseau_consultation WHERE recherche_id = v_rech AND resultat = 'essais' AND reseau IS NOT NULL), 'refus noté par réseau prêt';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_consultation WHERE recherche_id = v_rech AND resultat = 'recherche'), 'refus : pas de ligne « recherche »';
    -- Une quantité déjà demandée reste permise
    ASSERT EXISTS (SELECT 1 FROM cloud_poste_reseau_cascade(c, 'T67', NULL, 2, NULL, NULL, NULL) x WHERE x.statut = 'ok' AND x.niveau <> 'groupe'), 'même quantité : permise';
    PERFORM set_config('app.officine_id', '', true);
END $$;

\echo 'Tests 067 : tous réussis (transaction annulée)'
ROLLBACK;




