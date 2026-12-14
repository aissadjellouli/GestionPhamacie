-- =====================================================================
-- Tests du script 069 (journal des consultations allégé, découpé par jour et purgé), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/069_reseau_journal_consultations_tests.sql
-- Droits (aucune table ni vue ouverte, entretien seul accordé à l'API) ; structure (table partitionnée par jour, colonnes réduites, deux
-- index, partition par défaut, partitions des 7 prochains jours, vue de compatibilité) ; tables de référence ; écriture d'une recherche
-- en UNE instruction et détection des abus une fois par recherche ; « Qui a consulté mon stock » trié par date ; limites ; « Élargir »
-- (recherche de moins de 24 heures) ; partition manquante (partition par défaut rangée par l'entretien) ; résumé d'un jour ; purge du
-- détail de plus de 92 jours et des résumés d'années civiles terminées depuis plus de 6 ans ; ajout seul.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

-- ---- Droits et structure ----
DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['reseau_consultation', 'reseau_consultation_detail', 'reseau_journal_niveau', 'reseau_journal_resultat', 'reseau_journal_produit',
                             'reseau_consultation_jour', 'reseau_recherche_jour', 'reseau_journal_jour_resume'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_api', t, 'SELECT') AND NOT has_table_privilege('pharma_cloud_api', t, 'INSERT'), t || ' : aucun droit pour l''API';
        ASSERT NOT has_table_privilege('pharma_cloud_ecrans', t, 'SELECT') AND NOT has_table_privilege('pharma_cloud_etat', t, 'SELECT'), t || ' : aucun droit pour les écrans ni l''état';
        ASSERT NOT has_table_privilege('public', t, 'SELECT'), t || ' : rien pour PUBLIC';
    END LOOP;
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_reseau_journal_entretenir()', 'EXECUTE'), 'entretien : API centrale';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_reseau_journal_entretenir()', 'EXECUTE')
       AND NOT has_function_privilege('public', 'cloud_reseau_journal_entretenir()', 'EXECUTE'), 'entretien : ni écrans ni PUBLIC';
    FOREACH t IN ARRAY ARRAY['cloud_reseau_journal_produit(text)', 'cloud_reseau_journal_partition(date)', 'cloud_reseau_journal_reclasser()',
                             'cloud_reseau_journal_resumer(date)', 'cloud_reseau_journal_niveau(text, text)', 'cloud_reseau_journal_lus_du_jour(uuid, timestamptz)',
                             'cloud_reseau_detecter()', 'cloud_reseau_faits(uuid, text)'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_api', t, 'EXECUTE') AND NOT has_function_privilege('public', t, 'EXECUTE'), t || ' : fonction interne';
    END LOOP;
    FOREACH t IN ARRAY ARRAY['cloud_poste_reseau_groupe(text, text, text, integer)', 'cloud_poste_reseau_consultations(text, integer, integer)',
                             'cloud_poste_reseau_zone(text, text, text, text, integer)', 'cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_api', t, 'EXECUTE') AND NOT has_function_privilege('public', t, 'EXECUTE'), t || ' : API des postes seulement';
        ASSERT (SELECT prosrc LIKE '%Script 069%' AND prosrc LIKE '%reseau_consultation_detail%' FROM pg_proc WHERE oid = to_regprocedure(t)), t || ' : définition du 069';
    END LOOP;
    ASSERT (SELECT bool_and(p.prosecdef AND p.proconfig::text LIKE '%search_path=public, pg_temp%') FROM pg_proc p
            WHERE p.proname IN ('cloud_reseau_journal_entretenir', 'cloud_reseau_journal_produit', 'cloud_reseau_journal_partition', 'cloud_reseau_journal_resumer',
                                'cloud_reseau_journal_reclasser', 'cloud_reseau_detecter', 'cloud_reseau_faits', 'cloud_reseau_faits_plainte')), 'SECURITY DEFINER, search_path fixé';
    -- Détail : partitionné par plage sur « le », colonnes réduites, deux index, partition par défaut, aujourd'hui + 7 jours
    ASSERT (SELECT relkind FROM pg_class WHERE oid = 'reseau_consultation_detail'::regclass) = 'p', 'détail partitionné';
    ASSERT (SELECT pg_get_partkeydef('reseau_consultation_detail'::regclass)) = 'RANGE (le)', 'découpage par date';
    ASSERT (SELECT string_agg(attname, ',' ORDER BY attnum) FROM pg_attribute WHERE attrelid = 'reseau_consultation_detail'::regclass AND attnum > 0 AND NOT attisdropped)
           = 'le,officine_cherche,officine_consultee,recherche_id,entraide,produit,quantite,niveau,resultat', 'colonnes du strict nécessaire (ni id ni cercle)';
    ASSERT (SELECT count(*) FROM pg_index WHERE indrelid = 'reseau_consultation_detail'::regclass) = 2, 'deux index seulement';
    ASSERT (SELECT string_agg(pg_get_indexdef(indexrelid), ' | ' ORDER BY pg_get_indexdef(indexrelid)) FROM pg_index WHERE indrelid = 'reseau_consultation_detail'::regclass)
           LIKE '%(officine_cherche, le)% | %(officine_consultee, le DESC)%', 'index : (officine_cherche, le) et (officine_consultee, le DESC)';
    ASSERT to_regclass('public.reseau_consultation_detail_defaut') IS NOT NULL, 'partition par défaut';
    ASSERT (SELECT count(*) FROM generate_series(0, 7) k
            WHERE to_regclass('public.reseau_consultation_detail_j' || to_char((now() AT TIME ZONE 'Africa/Algiers')::date + k, 'YYYYMMDD')) IS NOT NULL) = 8,
           'partitions d''aujourd''hui et des 7 prochains jours';
    ASSERT (SELECT relkind FROM pg_class WHERE oid = 'reseau_consultation'::regclass) = 'v', 'reseau_consultation : vue de compatibilité';
    -- Références
    ASSERT (SELECT string_agg(id || ':' || code || ':' || cercle, ',' ORDER BY id) FROM reseau_journal_niveau)
           = '1:groupe:groupe,2:entraide:sous_reseaux,3:commune:zone,4:daira:zone,5:wilaya:zone,6:region:zone,7:national:zone,8:cascade:zone', 'niveaux';
    ASSERT (SELECT string_agg(code, ',' ORDER BY id) FROM reseau_journal_resultat) IN ('quantite,disponible,indisponible,limite,plafond,exclu,recherche,rafale,essais',
              'quantite,disponible,indisponible,limite,plafond,exclu,recherche,rafale,essais,majorite'), 'réponses (majorite : script 130)';
    -- Détection : déclencheur PAR INSTRUCTION avec table de transition, sur le détail
    ASSERT (SELECT (t.tgtype & 1) = 0 AND t.tgnewtable = 'nouvelles' FROM pg_trigger t
            WHERE t.tgrelid = 'reseau_consultation_detail'::regclass AND t.tgname = 'trg_reseau_consultation_detecter'), 'détection par instruction sur le détail';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid WHERE c.relname = 'reseau_consultation' AND t.tgname = 'trg_reseau_consultation_detecter'),
           'plus de détection sur la vue';
END $$;

-- ---- Données : A cherche ; B même titulaire (groupe) ; C réseau privé P ; D, E même commune (Kouba) ; F même daïra ; G même wilaya ; H autre wilaya ----
INSERT INTO officine (id, libelle) SELECT ('a0000000-0000-0000-0000-00000000069' || x)::uuid, 'Essai 069 ' || upper(x)
FROM unnest(ARRAY['1', '2', '3', '4', '5', '6', '7', '8']) x;
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance) VALUES
    (repeat('a', 63) || '9', 'a0000000-0000-0000-0000-000000000691', 'principal', '6901', now() + interval '1 year'),
    (repeat('b', 63) || '9', 'a0000000-0000-0000-0000-000000000692', 'principal', '6902', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t69', 'Titulaire 069', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't69@exemple.invalid', 'tests 069');
    PERFORM cloud_compte_distant_creer('titulaire.t69b', 'Titulaire 069 bis', 'titulaire', '$2a$12$' || repeat('u', 53), NULL, 't69b@exemple.invalid', 'tests 069');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par) SELECT c.id, o.id, 'tests 069' FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t69' AND o.id IN ('a0000000-0000-0000-0000-000000000691', 'a0000000-0000-0000-0000-000000000692');
INSERT INTO reseau_groupe_confirmation (officine_id) VALUES ('a0000000-0000-0000-0000-000000000691'), ('a0000000-0000-0000-0000-000000000692');
DO $$
DECLARE k int := (SELECT id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba');
        f int := (SELECT id FROM ref_commune WHERE daira_id = (SELECT daira_id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba')
                  AND nom <> 'Kouba' AND latitude IS NOT NULL ORDER BY id LIMIT 1);
        w int := (SELECT id FROM ref_commune WHERE wilaya_code = '16' AND daira_id <> (SELECT daira_id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba')
                  AND latitude IS NOT NULL ORDER BY id LIMIT 1);
        h int := (SELECT id FROM ref_commune WHERE wilaya_code = '31' AND latitude IS NOT NULL ORDER BY id LIMIT 1);
BEGIN
    INSERT INTO reseau_officine (officine_id, nom, telephone, adresse, wilaya_code, commune, commune_id) VALUES
        ('a0000000-0000-0000-0000-000000000691', 'Pharmacie A', '021000691', '1 rue A', '16', 'Kouba', k),
        ('a0000000-0000-0000-0000-000000000692', 'Pharmacie B', '021000692', '2 rue B', '16', 'Kouba', k),
        ('a0000000-0000-0000-0000-000000000693', 'Pharmacie C', '021000693', '3 rue C', '16', 'Kouba', k),
        ('a0000000-0000-0000-0000-000000000694', 'Pharmacie D', '021000694', '4 rue D', '16', 'Kouba', k),
        ('a0000000-0000-0000-0000-000000000695', 'Pharmacie E', '021000695', '5 rue E', '16', 'Kouba', k),
        ('a0000000-0000-0000-0000-000000000696', 'Pharmacie F', '021000696', '6 rue F', '16', (SELECT nom FROM ref_commune WHERE id = f), f),
        ('a0000000-0000-0000-0000-000000000697', 'Pharmacie G', '021000697', '7 rue G', '16', (SELECT nom FROM ref_commune WHERE id = w), w),
        ('a0000000-0000-0000-0000-000000000698', 'Pharmacie H', '041000698', '8 rue H', '31', (SELECT nom FROM ref_commune WHERE id = h), h);
    INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
    SELECT o.id, p.niveau, p.code, (SELECT max(version) FROM reseau_charte), (SELECT id FROM compte_distant WHERE identifiant = 'titulaire.t69b')
    FROM officine o CROSS JOIN LATERAL cloud_reseau_defaut_proposes(o.id) p
    WHERE o.libelle LIKE 'Essai 069 %' AND p.code IS NOT NULL AND p.motif IS NULL;
END $$;
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c
WHERE o.libelle LIKE 'Essai 069 %' AND c.identifiant = 'titulaire.t69b';
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, x.cercle, true, CASE WHEN x.cercle = 'groupe' THEN 'quantite' ELSE 'oui_non' END, true, true, NULL, CASE WHEN x.cercle = 'groupe' THEN 0 END, NULL
FROM officine o, (VALUES ('groupe'), ('zone'), ('sous_reseaux')) x(cercle) WHERE o.libelle LIKE 'Essai 069 %';
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT 'b0000000-0000-0000-0000-000000000690', 'Entraide 069 P', 'entraide069p', 'prive', 'a0000000-0000-0000-0000-000000000691', c.id
FROM compte_distant c WHERE c.identifiant = 'titulaire.t69b';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT 'b0000000-0000-0000-0000-000000000690', o.id, c.id FROM officine o, compte_distant c
WHERE c.identifiant = 'titulaire.t69b' AND o.id IN ('a0000000-0000-0000-0000-000000000691', 'a0000000-0000-0000-0000-000000000693', 'a0000000-0000-0000-0000-000000000694');
INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible)
SELECT ('a0000000-0000-0000-0000-00000000069' || x.n)::uuid, 'N:T69', x.q, 2, false, false
FROM (VALUES ('2', 9), ('3', 6), ('4', 1), ('5', 6), ('6', 6), ('7', 6), ('8', 6)) x(n, q);
UPDATE reseau_rs4_reglage SET active = true, limite_minute = 100, limite_jour = 1000, essais_quantites = 3 WHERE id = 1;

-- ---- Cascade : UNE instruction par recherche, identifiants dans le détail, textes rendus par la vue ----
DO $$
DECLARE c text := repeat('a', 63) || '9'; v_rech uuid; n int; p int;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000691', true);
    SELECT max(x.recherche_id::text)::uuid INTO v_rech FROM cloud_poste_reseau_cascade(c, 'T69', NULL, 2, NULL, NULL, NULL) x;
    SELECT count(*) INTO n FROM reseau_consultation_detail WHERE recherche_id = v_rech;
    ASSERT n = 8, format('cascade : ligne « recherche » + 7 officines lues (%s)', n);
    ASSERT (SELECT count(DISTINCT (cmin::text)) FROM reseau_consultation_detail WHERE recherche_id = v_rech) = 1, 'une seule instruction (une commande) par recherche';
    ASSERT (SELECT count(*) FROM reseau_consultation_detail WHERE recherche_id = v_rech AND niveau = 8 AND resultat = 7 AND officine_consultee = officine_cherche) = 1,
           'ligne « recherche » de la cascade : niveau cascade';
    ASSERT (SELECT entraide FROM reseau_consultation_detail WHERE recherche_id = v_rech AND officine_consultee = 'a0000000-0000-0000-0000-000000000694')
           = 'b0000000-0000-0000-0000-000000000690', 'réseau d''entraide gardé pour le niveau entraide';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_consultation_detail WHERE recherche_id = v_rech AND niveau <> 2 AND entraide IS NOT NULL), 'entraide vide hors niveau entraide';
    SELECT id INTO p FROM reseau_journal_produit WHERE cle = 'N:T69';
    ASSERT p IS NOT NULL AND NOT EXISTS (SELECT 1 FROM reseau_consultation_detail WHERE recherche_id = v_rech AND produit <> p), 'produit en identifiant';
    -- Vue de compatibilité : anciennes colonnes et textes
    ASSERT (SELECT reseau || '/' || cercle || '/' || cle || '/' || resultat FROM reseau_consultation WHERE recherche_id = v_rech AND officine_consultee = 'a0000000-0000-0000-0000-000000000692')
           = 'groupe/groupe/N:T69/quantite', 'vue : groupe';
    ASSERT (SELECT reseau || '/' || cercle FROM reseau_consultation WHERE recherche_id = v_rech AND officine_consultee = 'a0000000-0000-0000-0000-000000000694')
           = 'entraide:b0000000-0000-0000-0000-000000000690/sous_reseaux', 'vue : entraide';
    ASSERT (SELECT reseau IS NULL AND cercle = 'zone' FROM reseau_consultation WHERE recherche_id = v_rech AND resultat = 'recherche'), 'vue : ligne « recherche » de la cascade sans réseau';
    ASSERT (SELECT reseau FROM reseau_consultation WHERE recherche_id = v_rech AND officine_consultee = 'a0000000-0000-0000-0000-000000000698') = 'defaut:national', 'vue : national';
    -- Produit inscrit une seule fois
    PERFORM cloud_poste_reseau_cascade(c, 'T69', NULL, 2, NULL, NULL, NULL);
    ASSERT (SELECT count(*) FROM reseau_journal_produit WHERE cle = 'N:T69') = 1, 'produit inscrit une fois';
    -- Recherche réseau par réseau : ligne « recherche » + stocks lus, une instruction
    SELECT count(*) INTO n FROM cloud_poste_reseau_zone(c, 'defaut:national', 'T69', NULL, 2);
    SELECT recherche_id INTO v_rech FROM reseau_consultation_detail WHERE officine_cherche = 'a0000000-0000-0000-0000-000000000691' AND niveau = 7 AND resultat = 7
    ORDER BY le DESC LIMIT 1;
    ASSERT (SELECT count(DISTINCT (cmin::text)) FROM reseau_consultation_detail WHERE recherche_id = v_rech) = 1, 'réseau national : une instruction';
    ASSERT (SELECT count(*) FROM reseau_consultation_detail WHERE recherche_id = v_rech) >= 2, 'réseau national : ligne « recherche » et stocks lus';
END $$;

-- ---- Détection des abus : une fois par recherche, sur le détail (4 quantités dans le groupe : un rappel d'information) ----
DO $$
DECLARE c text := repeat('a', 63) || '9'; q int;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000691', true);
    FOR q IN 11..14 LOOP
        PERFORM cloud_poste_reseau_groupe(c, 'T69', NULL, q);
    END LOOP;
    ASSERT (SELECT count(*) FROM reseau_signalement WHERE officine_id = 'a0000000-0000-0000-0000-000000000691' AND reseau = 'groupe' AND regle = 'essais_quantites') = 1,
           'quatre quantités dans le groupe : un signalement';
    ASSERT (SELECT palier FROM reseau_signalement WHERE officine_id = 'a0000000-0000-0000-0000-000000000691' AND reseau = 'groupe' AND regle = 'essais_quantites') = 'rappel',
           'groupe : rappel d''information seulement';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'reseau_detection_erreur' AND officine_id = 'a0000000-0000-0000-0000-000000000691') = 0, 'aucune erreur de détection';
    -- Faits lus dans le détail
    ASSERT (SELECT essais_max FROM cloud_reseau_faits('a0000000-0000-0000-0000-000000000691', 'groupe')) = 0, 'fait déjà retenu aujourd''hui';
    ASSERT (SELECT reel_essais FROM cloud_reseau_faits_plainte('a0000000-0000-0000-0000-000000000691', 'groupe')) >= 4, 'faits de plainte lus dans le détail';
    ASSERT (SELECT jours_limite FROM cloud_reseau_faits('a0000000-0000-0000-0000-000000000691', 'inconnu')) = 0, 'réseau inconnu : aucun fait';
END $$;

-- ---- Qui a consulté mon stock : trié par date, officine nommée seulement dans le groupe, jamais les lignes de l'officine qui cherche ----
DO $$
DECLARE cb text := repeat('b', 63) || '9'; v_prod int := cloud_reseau_journal_produit('N:T69'); r record; v_avant timestamptz;
BEGIN
    INSERT INTO reseau_consultation_detail (le, officine_cherche, officine_consultee, recherche_id, produit, quantite, niveau, resultat)
    VALUES (now() - interval '2 days', 'a0000000-0000-0000-0000-000000000693', 'a0000000-0000-0000-0000-000000000692', gen_random_uuid(), v_prod, 1, 7, 3);
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000692', true);
    FOR r IN SELECT * FROM cloud_poste_reseau_consultations(cb, 1, 100) LOOP
        ASSERT v_avant IS NULL OR r.le <= v_avant, 'trié par date, la plus récente d''abord';
        v_avant := r.le;
        ASSERT (r.cercle = 'groupe') = (r.officine IS NOT NULL), 'officine nommée seulement dans le groupe';
        ASSERT r.resultat NOT IN ('recherche', 'rafale', 'essais'), 'jamais les lignes de l''officine qui cherche';
    END LOOP;
    ASSERT v_avant = now() - interval '2 days', 'la consultation d''il y a deux jours vient en dernier';
    ASSERT (SELECT total FROM cloud_poste_reseau_consultations(cb, 1, 10) LIMIT 1) = (SELECT count(*) FROM cloud_poste_reseau_consultations(cb, 1, 100)), 'total sur toutes les pages';
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- Limites : recherches du jour comptées dans le détail ; refus noté ----
DO $$
DECLARE c text := repeat('a', 63) || '9'; n int; s text;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000691', true);
    SELECT count(*) INTO n FROM reseau_consultation_detail WHERE officine_cherche = 'a0000000-0000-0000-0000-000000000691' AND resultat = 7 AND niveau <> 1
      AND le >= date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
    UPDATE reseau_rs4_reglage SET limite_jour = n WHERE id = 1;
    SELECT statut INTO s FROM cloud_poste_reseau_zone(c, 'defaut:wilaya', 'T69', NULL, 2);
    ASSERT s = 'limite', format('limite du jour atteinte (%s recherches) : %s', n, s);
    ASSERT EXISTS (SELECT 1 FROM reseau_consultation_detail WHERE officine_cherche = 'a0000000-0000-0000-0000-000000000691'
                   AND officine_consultee = officine_cherche AND niveau = 5 AND resultat = 4), 'refus « limite » noté au journal';
    SELECT string_agg(DISTINCT x.raison, ',') FILTER (WHERE x.statut = 'saute') INTO s FROM cloud_poste_reseau_cascade(c, 'T69', NULL, 2, NULL, NULL, NULL) x;
    ASSERT s LIKE '%limite%', 'cascade : hors groupe refusé à la limite';
    UPDATE reseau_rs4_reglage SET limite_jour = 1000 WHERE id = 1;
    -- Limite propre d'une officine consultée (une recherche par jour) : comptée sur les lignes du jour
    UPDATE reseau_cercle SET recherches_jour = 1 WHERE officine_id = 'a0000000-0000-0000-0000-000000000692' AND cercle = 'groupe';
    ASSERT (SELECT resultat FROM cloud_poste_reseau_groupe(c, 'T69', NULL, 2) WHERE officine_id = 'a0000000-0000-0000-0000-000000000692') = 'limite', 'limite propre de B atteinte';
    UPDATE reseau_cercle SET recherches_jour = NULL WHERE officine_id = 'a0000000-0000-0000-0000-000000000692' AND cercle = 'groupe';
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- « Élargir » : recherche précédente de moins de 24 heures ----
DO $$
DECLARE c text := repeat('a', 63) || '9'; v_vieille uuid := gen_random_uuid(); v_rech uuid;
BEGIN
    PERFORM set_config('app.officine_id', 'a0000000-0000-0000-0000-000000000691', true);
    INSERT INTO reseau_consultation_detail (le, officine_cherche, officine_consultee, recherche_id, produit, quantite, niveau, resultat)
    VALUES (now() - interval '2 days', 'a0000000-0000-0000-0000-000000000691', 'a0000000-0000-0000-0000-000000000691', v_vieille, cloud_reseau_journal_produit('N:T69'), 2, 8, 7);
    ASSERT (SELECT statut FROM cloud_poste_reseau_cascade(c, 'T69', NULL, 2, NULL, NULL, v_vieille) LIMIT 1) = 'precedente_inconnue', 'recherche de plus de 24 heures : inconnue';
    SELECT x.recherche_id INTO v_rech FROM cloud_poste_reseau_cascade(c, 'T69', NULL, 2, 'commune', (SELECT id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba')::text, NULL) x LIMIT 1;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_reseau_cascade(c, 'T69', NULL, 2, NULL, NULL, v_rech) x
                       WHERE x.statut = 'ok' AND x.nom IN ('Pharmacie B', 'Pharmacie E')), 'élargir : officines déjà interrogées exclues';
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- Ajout seul ----
DO $$
DECLARE refus int := 0;
BEGIN
    BEGIN UPDATE reseau_consultation_detail SET quantite = 1; EXCEPTION WHEN raise_exception THEN refus := refus + 1; END;
    BEGIN DELETE FROM reseau_consultation_detail; EXCEPTION WHEN raise_exception THEN refus := refus + 1; END;
    BEGIN DELETE FROM reseau_consultation; EXCEPTION WHEN raise_exception THEN refus := refus + 1; END;
    BEGIN UPDATE reseau_journal_produit SET cle = 'N:X'; EXCEPTION WHEN raise_exception THEN refus := refus + 1; END;
    ASSERT refus = 4, 'détail, vue et produits en ajout seul';
END $$;

-- ---- Partition manquante : la ligne tombe dans la partition par défaut ; l'entretien la range dans son jour ----
DO $$
DECLARE r record; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date + 20; n0 bigint := (SELECT count(*) FROM reseau_consultation_detail_defaut);
BEGIN
    ASSERT to_regclass('public.reseau_consultation_detail_j' || to_char(v_jour, 'YYYYMMDD')) IS NULL, 'pas de partition à J+20';
    INSERT INTO reseau_consultation_detail (le, officine_cherche, officine_consultee, recherche_id, produit, quantite, niveau, resultat)
    VALUES (now() + interval '20 days', 'a0000000-0000-0000-0000-000000000691', 'a0000000-0000-0000-0000-000000000692', gen_random_uuid(),
            cloud_reseau_journal_produit('N:T69'), 1, 1, 1);
    ASSERT (SELECT count(*) FROM reseau_consultation_detail_defaut) = n0 + 1, 'ligne reçue par la partition par défaut (avec les lignes d''il y a deux jours, jour sans partition)';
    ASSERT NOT cloud_reseau_journal_partition(v_jour), 'partition refusée tant que la partition par défaut a des lignes de ce jour';
    SELECT * INTO r FROM cloud_reseau_journal_entretenir();
    ASSERT r.statut = 'ok' AND r.lignes_rangees = n0 + 1, format('entretien : lignes rangées (%s)', r);
    ASSERT (SELECT count(*) FROM reseau_consultation_detail_defaut) = 0, 'partition par défaut vide';
    ASSERT to_regclass('public.reseau_consultation_detail_j' || to_char(v_jour, 'YYYYMMDD')) IS NOT NULL, 'partition du jour créée';
    ASSERT (SELECT count(*) FROM reseau_consultation_detail WHERE le = now() + interval '20 days') = 1, 'ligne gardée';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reseau_journal_reclasse'), 'rangement noté au journal de sécurité';
END $$;

-- ---- Résumé d'un jour et purge du détail de plus de 92 jours ----
DO $$
DECLARE r record; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date - 100; v_le timestamptz; v_prod int := cloud_reseau_journal_produit('N:T69');
        a uuid := 'a0000000-0000-0000-0000-000000000691'; b uuid := 'a0000000-0000-0000-0000-000000000692'; c uuid := 'a0000000-0000-0000-0000-000000000693';
BEGIN
    v_le := (v_jour::timestamp + interval '10 hours') AT TIME ZONE 'Africa/Algiers';
    ASSERT cloud_reseau_journal_partition(v_jour), 'partition d''il y a 100 jours créée';
    ALTER TABLE reseau_consultation_detail DISABLE TRIGGER trg_reseau_consultation_detecter;
    INSERT INTO reseau_consultation_detail (le, officine_cherche, officine_consultee, recherche_id, entraide, produit, quantite, niveau, resultat) VALUES
        (v_le, a, b, 'f0000000-0000-0000-0000-000000000001', NULL, v_prod, 2, 1, 1),
        (v_le, a, b, 'f0000000-0000-0000-0000-000000000002', NULL, v_prod, 3, 1, 1),
        (v_le, c, b, 'f0000000-0000-0000-0000-000000000003', NULL, v_prod, 2, 1, 3),
        (v_le, a, a, 'f0000000-0000-0000-0000-000000000004', NULL, v_prod, 2, 7, 7),
        (v_le, a, b, 'f0000000-0000-0000-0000-000000000004', NULL, v_prod, 2, 7, 2),
        (v_le, a, c, 'f0000000-0000-0000-0000-000000000004', NULL, v_prod, 2, 7, 3),
        (v_le, c, b, 'f0000000-0000-0000-0000-000000000005', NULL, v_prod, 2, 7, 3),
        (v_le, a, a, 'f0000000-0000-0000-0000-000000000006', NULL, v_prod, 2, 7, 4),
        (v_le, a, a, 'f0000000-0000-0000-0000-000000000007', 'b0000000-0000-0000-0000-000000000690', v_prod, 2, 2, 8);
    ALTER TABLE reseau_consultation_detail ENABLE TRIGGER trg_reseau_consultation_detecter;
    SELECT * INTO r FROM cloud_reseau_journal_entretenir();
    ASSERT r.statut = 'ok' AND r.jours_resumes >= 1 AND r.partitions_supprimees >= 1, format('entretien : résumé et purge (%s)', r);
    ASSERT to_regclass('public.reseau_consultation_detail_j' || to_char(v_jour, 'YYYYMMDD')) IS NULL, 'détail de plus de 92 jours supprimé (partition)';
    ASSERT (SELECT lignes FROM reseau_journal_jour_resume WHERE jour = v_jour) = 9, 'jour résumé : 9 lignes';
    -- Consultations reçues par B : groupe avec l'officine qui cherche, national sans elle
    ASSERT (SELECT quantite FROM reseau_consultation_jour WHERE jour = v_jour AND officine_consultee = b AND niveau = 1 AND officine_cherche = a) = 2, 'groupe : A nommée, 2 quantités';
    ASSERT (SELECT indisponible FROM reseau_consultation_jour WHERE jour = v_jour AND officine_consultee = b AND niveau = 1 AND officine_cherche = c) = 1, 'groupe : C nommée';
    ASSERT (SELECT disponible || '/' || indisponible FROM reseau_consultation_jour WHERE jour = v_jour AND officine_consultee = b AND niveau = 7) = '1/1',
           'national : une ligne sans officine qui cherche (A et C regroupées)';
    ASSERT (SELECT officine_cherche FROM reseau_consultation_jour WHERE jour = v_jour AND officine_consultee = b AND niveau = 7) IS NULL, 'hors groupe : officine qui cherche jamais gardée';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_consultation_jour WHERE jour = v_jour AND officine_consultee = a), 'lignes de l''officine qui cherche hors du résumé des consultations';
    -- Recherches de A : 5 recherches, 1 comptée, refus limite 1, rafale 1, stocks lus 4
    ASSERT (SELECT format('%s/%s/%s/%s/%s/%s', recherches, recherches_comptees, refus_limite, refus_rafale, refus_essais, officines_lues)
            FROM reseau_recherche_jour WHERE jour = v_jour AND officine_cherche = a) = '5/1/1/1/0/4', 'recherches de A résumées (5 recherches dont 1 comptée, refus limite et rafale, 4 stocks lus)';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reseau_journal_purge' AND detail LIKE '%' || to_char(v_jour, 'DD/MM/YYYY') || '%9 ligne%'),
           'purge notée au journal de sécurité';
    -- Rejoué : rien de plus
    SELECT * INTO r FROM cloud_reseau_journal_entretenir();
    ASSERT r.partitions_supprimees = 0 AND r.lignes_rangees = 0, 'entretien rejoué : rien de plus';
END $$;

-- ---- Résumés : 6 ans comptés jusqu'à la fin de l'année civile ; ajout seul hors purge ----
DO $$
DECLARE r record; v_annee int := extract(year FROM now() AT TIME ZONE 'Africa/Algiers')::int; refus int := 0;
        b uuid := 'a0000000-0000-0000-0000-000000000692';
BEGIN
    ASSERT cloud_reseau_journal_resume_limite() = make_date(v_annee - 6, 1, 1), 'premier jour gardé : 1er janvier de l''année - 6';
    INSERT INTO reseau_consultation_jour (officine_consultee, officine_cherche, jour, niveau, quantite, disponible, indisponible, limite, plafond, exclu) VALUES
        (b, NULL, make_date(v_annee - 7, 12, 31), 7, 0, 1, 0, 0, 0, 0),
        (b, NULL, make_date(v_annee - 6, 1, 1), 7, 0, 1, 0, 0, 0, 0);
    INSERT INTO reseau_recherche_jour (officine_cherche, jour, recherches, recherches_comptees, refus_limite, refus_rafale, refus_essais, officines_lues)
    VALUES (b, make_date(v_annee - 7, 6, 1), 1, 1, 0, 0, 0, 1);
    BEGIN DELETE FROM reseau_consultation_jour WHERE officine_consultee = b; EXCEPTION WHEN raise_exception THEN refus := refus + 1; END;
    BEGIN UPDATE reseau_recherche_jour SET recherches = 2 WHERE officine_cherche = b; EXCEPTION WHEN raise_exception THEN refus := refus + 1; END;
    ASSERT refus = 2, 'résumés : ni modification ni suppression hors purge';
    SELECT * INTO r FROM cloud_reseau_journal_entretenir();
    ASSERT r.resumes_supprimes = 2, format('année civile terminée depuis plus de 6 ans purgée (%s)', r);
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_consultation_jour WHERE officine_consultee = b AND jour = make_date(v_annee - 7, 12, 31)), '31/12 de l''année - 7 : purgé';
    ASSERT EXISTS (SELECT 1 FROM reseau_consultation_jour WHERE officine_consultee = b AND jour = make_date(v_annee - 6, 1, 1)), '1er janvier de l''année - 6 : gardé';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'reseau_journal_purge' AND detail LIKE '%plus de 6 ans%'), 'purge des résumés notée';
END $$;

-- ---- Vue de compatibilité : ajout à l'ancienne (anciens tests), refus d'un réseau inconnu ----
DO $$
DECLARE refuse boolean := false;
BEGIN
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau)
    VALUES ('a0000000-0000-0000-0000-000000000691', 'a0000000-0000-0000-0000-000000000692', 'zone', 'N:V69', 1, 'disponible', 'defaut:region');
    ASSERT (SELECT niveau = 6 AND resultat = 2 FROM reseau_consultation_detail d JOIN reseau_journal_produit p ON p.id = d.produit WHERE p.cle = 'N:V69'), 'ajout par la vue : identifiants';
    BEGIN
        INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau)
        VALUES ('a0000000-0000-0000-0000-000000000691', 'a0000000-0000-0000-0000-000000000692', 'sous_reseaux', 'N:V69', 1, 'disponible', 'defaut:region');
    EXCEPTION WHEN raise_exception THEN refuse := true;
    END;
    ASSERT refuse, 'cercle incompatible avec le réseau : refusé';
END $$;

\echo 'Tests 069 : tous réussis (transaction annulée)'
ROLLBACK;
