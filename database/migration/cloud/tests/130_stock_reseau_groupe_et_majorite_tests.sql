-- =====================================================================
-- Tests du script 130 (liste du stock dans le groupe du titulaire ; « Oui » / « Majorité » hors groupe) et de son retour arrière, en
-- transaction ANNULÉE, sur une base centrale où les scripts 001 à 130 sont passés (002 régénéré) :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/130_stock_reseau_groupe_et_majorite_tests.sql
-- Aller, retour, aller (deux fois chacun) ; droits ; réglage copié du miroir (groupe seulement) ; noms tirés du miroir produit ;
-- liste : officines ouvertes seulement, filtre, pagination, réserve, exclusions, quantité seulement en « quantité exacte », refus
-- identique hors groupe ou réglage inactif, pages vues notées et montrées à l'officine consultée ; hors groupe : Oui, Majorité, Non
-- (jamais la quantité), au journal (réponse 10), comptée pour les limites et dans le résumé du jour.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

SET client_min_messages = warning;
\ir ../130_stock_reseau_groupe_et_majorite.sql
\ir ../130_stock_reseau_groupe_et_majorite.sql
\ir ../retour/130_stock_reseau_groupe_et_majorite_retour.sql
\ir ../retour/130_stock_reseau_groupe_et_majorite_retour.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT to_regprocedure('public.cloud_poste_reseau_groupe_stock(text, uuid, text, integer, integer)') IS NULL, 'retour : liste retirée';
    ASSERT to_regclass('public.reseau_produit_nom') IS NULL, 'retour : noms retirés';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'reseau_cercle' AND column_name = 'voir_tout_stock'), 'retour : réglage retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname IN ('trg_reseau_adhesion_voir_tout', 'trg_reseau_produit_nom')), 'retour : déclencheurs retirés';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND prosrc LIKE '%Script 130%'), 'retour : définitions du 069 et du 076 rendues';
    ASSERT EXISTS (SELECT 1 FROM pg_proc WHERE proname = 'cloud_poste_reseau_zone' AND prosrc LIKE '%Script 076%'), 'retour : recherche du 076';
    ASSERT EXISTS (SELECT 1 FROM reseau_journal_resultat WHERE id = 10 AND code = 'majorite'), 'retour : réponse 10 gardée (journal en ajout seul)';
END $$;
SET client_min_messages = warning;
\ir ../130_stock_reseau_groupe_et_majorite.sql
\ir ../130_stock_reseau_groupe_et_majorite.sql
-- Rejeu du 076 après le 130 : les définitions du 130 restent
\ir ../076_reseau_appartenance_seule.sql
RESET client_min_messages;

DO $$ BEGIN
    ASSERT (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND prosrc LIKE '%Script 130%'
            AND proname IN ('cloud_poste_reseau_zone', 'cloud_poste_reseau_cascade', 'cloud_reseau_journal_resultat', 'cloud_reseau_journal_resumer',
                            'cloud_reseau_journal_lus_du_jour')) = 5, 'définitions du 130 en place (rejeu du 076 compris)';
    ASSERT (SELECT count(*) FROM pg_trigger WHERE tgname IN ('trg_reseau_adhesion_voir_tout', 'trg_reseau_produit_nom')) = 2, 'déclencheurs posés une fois';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_groupe_stock(text, uuid, text, integer, integer)', 'EXECUTE'), 'liste : API des postes';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_groupe_stock_officines(text)', 'EXECUTE'), 'officines : API des postes';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_groupe_stock_vues(text, integer, integer)', 'EXECUTE'), 'pages vues : API des postes';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_reseau_groupe_stock(text, uuid, text, integer, integer)', 'EXECUTE'), 'liste : fermée aux écrans';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_reseau_groupe_stock(text, uuid, text, integer, integer)', 'EXECUTE'), 'liste : fermée à PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_produit_nom_recalculer(uuid, text)', 'EXECUTE'), 'recalcul : interne';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'reseau_produit_nom', 'SELECT'), 'noms : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'reseau_groupe_stock_vue', 'SELECT'), 'pages vues : aucun droit direct';
    ASSERT (SELECT bool_and(p.prosecdef AND p.proconfig::text LIKE '%search_path=public, pg_temp%') FROM pg_proc p
            WHERE p.proname IN ('cloud_poste_reseau_groupe_stock', 'cloud_poste_reseau_groupe_stock_officines', 'cloud_poste_reseau_groupe_stock_vues')),
        'SECURITY DEFINER, search_path fixé';
END $$;

-- Officines : A (cherche), B (groupe, ouvre son stock), D (groupe, n'ouvre pas), C (réseau d'entraide avec A), Z (aucun réseau)
INSERT INTO officine (id, libelle) SELECT ('a0000000-0000-0000-0000-00000000130' || x)::uuid, 'Essai 130 ' || x
FROM unnest(ARRAY['1', '2', '3', '4', '9']) x;
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
SELECT repeat('c', 63) || x, ('a0000000-0000-0000-0000-00000000130' || x)::uuid, 'principal', '1300' || x, now() + interval '1 year'
FROM unnest(ARRAY['1', '2', '3', '9']) x;
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t130', 'Titulaire 130', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't130@exemple.invalid', 'tests 130');
    PERFORM cloud_compte_distant_creer('titulaire.t130b', 'Titulaire 130 bis', 'titulaire', '$2a$12$' || repeat('u', 53), NULL, 't130b@exemple.invalid', 'tests 130');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par) SELECT c.id, o.id, 'tests 130' FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t130' AND o.id IN ('a0000000-0000-0000-0000-000000001301', 'a0000000-0000-0000-0000-000000001302', 'a0000000-0000-0000-0000-000000001304');
INSERT INTO reseau_groupe_confirmation (officine_id) VALUES ('a0000000-0000-0000-0000-000000001301'), ('a0000000-0000-0000-0000-000000001302'),
    ('a0000000-0000-0000-0000-000000001304');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune)
SELECT ('a0000000-0000-0000-0000-00000000130' || x)::uuid, 'Pharmacie 130-' || x, '02101300' || x, '16', 'Kouba' FROM unnest(ARRAY['1', '2', '3', '4', '9']) x;
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c
WHERE o.libelle LIKE 'Essai 130 %' AND c.identifiant = 'titulaire.t130b';
-- Cercles : groupe en quantité exacte, réserve 0, sans exclusion ; hors groupe : plafond 5, réserve du produit (stock minimum 2)
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, x.cercle, true, CASE WHEN x.cercle = 'groupe' THEN 'quantite' ELSE 'oui_non' END, x.cercle <> 'groupe', x.cercle <> 'groupe',
       CASE WHEN x.cercle = 'groupe' THEN NULL ELSE 5 END, CASE WHEN x.cercle = 'groupe' THEN 0 END, CASE WHEN x.cercle = 'groupe' THEN NULL ELSE 50 END
FROM officine o, (VALUES ('groupe'), ('zone'), ('sous_reseaux')) x(cercle) WHERE o.libelle LIKE 'Essai 130 %';
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT 'b0000000-0000-0000-0000-000000001300', 'Entraide 130', 'entraide130', 'prive', 'a0000000-0000-0000-0000-000000001301', c.id
FROM compte_distant c WHERE c.identifiant = 'titulaire.t130b';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT 'b0000000-0000-0000-0000-000000001300', o.id, c.id FROM officine o, compte_distant c
WHERE c.identifiant = 'titulaire.t130b' AND o.id IN ('a0000000-0000-0000-0000-000000001301', 'a0000000-0000-0000-0000-000000001303');
UPDATE reseau_rs4_reglage SET active = true, limite_minute = 100, limite_jour = 1000, essais_quantites = 10 WHERE id = 1;

-- ---- Réglage copié du miroir : B ouvre son stock (groupe) ; un autre cercle ne peut pas l'ouvrir ----
DO $$ BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000001302', true);
    INSERT INTO reseau_adhesion (officine_id, cercle, sync_epoque, sync_numero, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites,
                                 reserve_boites, recherches_jour, voir_tout_stock)
    VALUES ('a0000000-0000-0000-0000-000000001302', 'groupe', 1, 1, true, 'quantite', false, false, NULL, 0, NULL, true),
           ('a0000000-0000-0000-0000-000000001302', 'zone', 1, 2, true, 'oui_non', true, true, 5, NULL, 50, true);
    ASSERT (SELECT voir_tout_stock FROM reseau_cercle WHERE officine_id = 'a0000000-0000-0000-0000-000000001302' AND cercle = 'groupe'), 'B : stock ouvert au groupe';
    ASSERT NOT (SELECT voir_tout_stock FROM reseau_cercle WHERE officine_id = 'a0000000-0000-0000-0000-000000001302' AND cercle = 'zone'), 'jamais hors groupe';
    -- Noms tirés du miroir produit (déjà reçu) : la clé commune relie produit et stock
    INSERT INTO produit (officine_id, id, sync_epoque, sync_numero, num_enregistrement, nom_commercial, dosage, forme, actif, liste_psychotrope, sensible)
    VALUES ('a0000000-0000-0000-0000-000000001302', 1, 1, 3, 'T130', 'Doliprane', '1 g', 'comprimé', true, NULL, false),
           ('a0000000-0000-0000-0000-000000001302', 2, 1, 4, 'T130P', 'Rivotril', '2 mg', 'comprimé', true, 'Tableau B', false),
           ('a0000000-0000-0000-0000-000000001302', 3, 1, 5, 'T130Z', 'Zyrtec', '10 mg', 'comprimé', true, NULL, false);
    ASSERT (SELECT nom || ' ' || dosage FROM reseau_produit_nom WHERE officine_id = 'a0000000-0000-0000-0000-000000001302' AND cle = 'N:T130') = 'Doliprane 1 g', 'nom tiré du miroir';
    UPDATE produit SET nom_commercial = 'Doliprane adulte' WHERE officine_id = 'a0000000-0000-0000-0000-000000001302' AND id = 1;
    ASSERT (SELECT nom FROM reseau_produit_nom WHERE officine_id = 'a0000000-0000-0000-0000-000000001302' AND cle = 'N:T130') = 'Doliprane adulte', 'nom suivi';
    PERFORM set_config('app.officine_id', '', true);
END $$;
-- Résumés de stock (la synchronisation des lots les tiendrait à jour) : B 9 Doliprane, 4 Rivotril (psychotrope), 2 Zyrtec ; D 8 ; C 6 Doliprane
DELETE FROM reseau_disponibilite WHERE officine_id::text LIKE 'a0000000-0000-0000-0000-00000000130%';
INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible, peremption_proche)
VALUES ('a0000000-0000-0000-0000-000000001302', 'N:T130', 9, 2, false, false, date '2027-06-30'),
       ('a0000000-0000-0000-0000-000000001302', 'N:T130P', 4, 2, true, false, NULL),
       ('a0000000-0000-0000-0000-000000001302', 'N:T130Z', 2, 2, false, false, NULL),
       ('a0000000-0000-0000-0000-000000001304', 'N:T130', 8, 2, false, false, NULL),
       ('a0000000-0000-0000-0000-000000001303', 'N:T130', 6, 2, false, false, NULL);

-- ---- 1. Liste du stock dans le groupe ----
DO $$
DECLARE c text := repeat('c', 63) || '1'; s text; n bigint; q int; t text;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000001301', true);
    SELECT string_agg(x.nom, ',') INTO t FROM cloud_poste_reseau_groupe_stock_officines(c) x;
    ASSERT t = 'Pharmacie 130-2', format('officines ouvertes : B seule, D n''ouvre pas (%s)', t);
    SELECT string_agg(x.nom || ':' || x.quantite, ',' ORDER BY x.nom), max(x.total) INTO t, n
    FROM cloud_poste_reseau_groupe_stock(c, 'a0000000-0000-0000-0000-000000001302', NULL, 1, 20) x WHERE x.statut = 'ok';
    ASSERT t = 'Doliprane adulte:9,Rivotril:4,Zyrtec:2' AND n = 3, format('liste complète, réserve 0 (%s, %s)', t, n);
    SELECT x.quantite, x.peremption_proche::text INTO q, t FROM cloud_poste_reseau_groupe_stock(c, 'a0000000-0000-0000-0000-000000001302', 'DOLI', 1, 20) x;
    ASSERT q = 9 AND t = '2027-06-30', 'filtre sans majuscules ; quantité et péremption en quantité exacte';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_groupe_stock(c, 'a0000000-0000-0000-0000-000000001302', '%', 1, 20) x WHERE x.statut = 'ok') = 0, 'filtre : % littéral';
    ASSERT (SELECT string_agg(x.statut, ',') FROM cloud_poste_reseau_groupe_stock(c, 'a0000000-0000-0000-0000-000000001302', 'inconnu', 1, 20) x) = 'vide', 'filtre sans résultat';
    -- Pagination côté serveur (5 par page au moins) : page 2 vide
    ASSERT (SELECT string_agg(x.statut, ',') FROM cloud_poste_reseau_groupe_stock(c, 'a0000000-0000-0000-0000-000000001302', NULL, 2, 5) x) = 'vide', 'page 2 vide';
    -- Exclusions et réserve du groupe
    UPDATE reseau_cercle SET exclure_psychotropes = true, reserve_boites = 2 WHERE officine_id = 'a0000000-0000-0000-0000-000000001302' AND cercle = 'groupe';
    SELECT string_agg(x.nom || ':' || x.quantite, ',' ORDER BY x.nom) INTO t FROM cloud_poste_reseau_groupe_stock(c, 'a0000000-0000-0000-0000-000000001302', NULL, 1, 20) x;
    ASSERT t = 'Doliprane adulte:7', format('psychotrope exclu, réserve 2 déduite, stock nul caché (%s)', t);
    -- Réponse oui/non dans le groupe : jamais la quantité
    UPDATE reseau_cercle SET niveau = 'oui_non' WHERE officine_id = 'a0000000-0000-0000-0000-000000001302' AND cercle = 'groupe';
    SELECT x.quantite, x.peremption_proche::text INTO q, t FROM cloud_poste_reseau_groupe_stock(c, 'a0000000-0000-0000-0000-000000001302', NULL, 1, 20) x;
    ASSERT q IS NULL AND t IS NULL, 'groupe en oui/non : ni quantité ni péremption';
    UPDATE reseau_cercle SET niveau = 'quantite', exclure_psychotropes = false, reserve_boites = 0 WHERE officine_id = 'a0000000-0000-0000-0000-000000001302' AND cercle = 'groupe';
    -- Refus identiques : D (n'ouvre pas), C (hors groupe), B cercle inactif, B groupe non confirmé
    SELECT string_agg(x.statut, ',') INTO s FROM cloud_poste_reseau_groupe_stock(c, 'a0000000-0000-0000-0000-000000001304', NULL, 1, 20) x;
    ASSERT s = 'non_autorise', format('D : %s', s);
    SELECT string_agg(x.statut, ',') INTO s FROM cloud_poste_reseau_groupe_stock(c, 'a0000000-0000-0000-0000-000000001303', NULL, 1, 20) x;
    ASSERT s = 'non_autorise', format('C hors groupe : %s', s);
    UPDATE reseau_cercle SET actif = false WHERE officine_id = 'a0000000-0000-0000-0000-000000001302' AND cercle = 'groupe';
    SELECT string_agg(x.statut, ',') INTO s FROM cloud_poste_reseau_groupe_stock(c, 'a0000000-0000-0000-0000-000000001302', NULL, 1, 20) x;
    ASSERT s = 'non_autorise', format('B cercle inactif : %s', s);
    UPDATE reseau_cercle SET actif = true WHERE officine_id = 'a0000000-0000-0000-0000-000000001302' AND cercle = 'groupe';
    DELETE FROM reseau_groupe_confirmation WHERE officine_id = 'a0000000-0000-0000-0000-000000001302';
    SELECT string_agg(x.statut, ',') INTO s FROM cloud_poste_reseau_groupe_stock(c, 'a0000000-0000-0000-0000-000000001302', NULL, 1, 20) x;
    ASSERT s = 'non_autorise', format('B non confirmée : %s', s);
    INSERT INTO reseau_groupe_confirmation (officine_id) VALUES ('a0000000-0000-0000-0000-000000001302');
    -- Z (aucun groupe) : refus
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000001309', true);
    SELECT string_agg(x.statut, ',') INTO s FROM cloud_poste_reseau_groupe_stock(repeat('c', 63) || '9', 'a0000000-0000-0000-0000-000000001302', NULL, 1, 20) x;
    ASSERT s = 'non_autorise', format('Z : %s', s);
    -- Pages vues : notées pour les demandes acceptées seulement, montrées à B avec le nom de A
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000001302', true);
    SELECT max(x.total), string_agg(DISTINCT x.officine, ',') INTO n, t FROM cloud_poste_reseau_groupe_stock_vues(repeat('c', 63) || '2', 1, 20) x;
    ASSERT n = 7 AND t = 'Pharmacie 130-1', format('pages vues : %s par %s', n, t);
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- 2. Hors groupe : Oui, Majorité, Non ; jamais la quantité ----
DO $$
DECLARE c text := repeat('c', 63) || '1'; t text; v jsonb;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000001301', true);
    -- C : 6 boîtes, réserve 2 (stock minimum) → 4 utilisables. 4 demandées : Oui ; 5 demandées : Majorité (4 ≥ 2,5)
    SELECT string_agg(z.statut || ':' || z.resultat, ',') INTO t FROM cloud_poste_reseau_zone(c, 'entraide:b0000000-0000-0000-0000-000000001300', 'T130', NULL, 4) z;
    ASSERT t = 'ok:disponible', format('4 demandées : Oui (%s)', t);
    SELECT string_agg(z.statut || ':' || z.resultat, ',') INTO t FROM cloud_poste_reseau_zone(c, 'entraide:b0000000-0000-0000-0000-000000001300', 'T130', NULL, 5) z;
    ASSERT t = 'ok:majorite', format('5 demandées : Majorité (%s)', t);
    -- Cascade : B dans le groupe (quantité, inchangé), C en réseau privé : Majorité sans quantité
    SELECT string_agg(x.niveau || ':' || x.resultat || ':' || coalesce(x.quantite::text, '-'), ',' ORDER BY x.ordinality) INTO t
    FROM cloud_poste_reseau_cascade(c, 'T130', NULL, 5, NULL, NULL, NULL) WITH ORDINALITY x WHERE x.statut = 'ok';
    ASSERT t = 'groupe:quantite:9,groupe:quantite:8,entraide:majorite:-', format('cascade (%s)', t);
    -- C : 3 boîtes → 1 utilisable ; 5 demandées : Non (1 < 2,5) : non rendue
    UPDATE reseau_disponibilite SET quantite = 3 WHERE officine_id = 'a0000000-0000-0000-0000-000000001303';
    SELECT string_agg(z.statut || ':' || coalesce(z.nom, '-'), ',') INTO t FROM cloud_poste_reseau_zone(c, 'entraide:b0000000-0000-0000-0000-000000001300', 'T130', NULL, 5) z;
    ASSERT t IS NULL, format('Non : aucune ligne (%s)', t);
    -- 2 demandées, 1 utilisable : Majorité (1 ≥ 1, moitié exacte)
    SELECT string_agg(z.resultat, ',') INTO t FROM cloud_poste_reseau_zone(c, 'entraide:b0000000-0000-0000-0000-000000001300', 'T130', NULL, 2) z;
    ASSERT t = 'majorite', format('moitié exacte : Majorité (%s)', t);
    -- Plafond inchangé : 6 demandées > 5
    SELECT string_agg(z.statut || ':' || coalesce(z.resultat, '-'), ',') INTO t FROM cloud_poste_reseau_zone(c, 'entraide:b0000000-0000-0000-0000-000000001300', 'T130', NULL, 6) z;
    ASSERT t IS NULL, format('au-dessus du plafond : rien (%s)', t);
    -- Journal : réponse 10, lue comme une consultation du stock (limites propres)
    ASSERT (SELECT count(*) FROM reseau_consultation_detail d WHERE d.officine_cherche = 'a0000000-0000-0000-0000-000000001301'
            AND d.officine_consultee = 'a0000000-0000-0000-0000-000000001303' AND d.resultat = 10) = 3, 'journal : 3 réponses Majorité';
    v := cloud_reseau_journal_lus_du_jour('a0000000-0000-0000-0000-000000001301', date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers');
    ASSERT (v ->> 'a0000000-0000-0000-0000-000000001303|sous_reseaux')::int = 5, format('limites : Majorité comptée (%s)', v);
    -- Résumé du jour : colonne majorite
    PERFORM cloud_reseau_journal_resumer((now() AT TIME ZONE 'Africa/Algiers')::date);
    ASSERT (SELECT sum(j.majorite) FROM reseau_consultation_jour j WHERE j.officine_consultee = 'a0000000-0000-0000-0000-000000001303') = 3, 'résumé : 3 Majorité';
    -- Qui a consulté mon stock (C) : la réponse « majorite » en clair
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000001303', true);
    ASSERT EXISTS (SELECT 1 FROM cloud_poste_reseau_consultations(repeat('c', 63) || '3', 1, 50) x WHERE x.resultat = 'majorite' AND x.officine IS NULL),
        'consultations : Majorité, officine non nommée hors groupe';
    PERFORM set_config('app.officine_id', '', true);
END $$;

\echo 'Tests 130 : tous réussis (transaction annulée)'
ROLLBACK;
