-- =====================================================================
-- Tests du script 066 (exceptions de réglage par réseau, liste de tous les réseaux, départ depuis le poste), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/066_reseau_exceptions_poste_tests.sql
-- Droits (API des postes seulement, fonctions internes fermées) ; résumé des exceptions tenu par déclencheur (valeurs hors bornes ignorées,
-- clé invalide, ligne absente, suppression) ; réglage effectif (exception sinon catégorie) ; recherche dans un réseau avec l'exception du réseau
-- concerné (activé, plafond, réserve, limite de recherches comptée réseau par réseau, entraide) ; réciprocité de l'officine qui cherche selon son
-- réglage effectif (jamais un signalement injuste) ; état « prêt » ; liste de tous les réseaux (rejoints ou non, motif d'indisponibilité) ; départ
-- depuis le poste avec les règles des écrans (réseau par défaut, entraide : dissolution, demande conclue sans le partant, vote annulé), journal
-- « depuis le poste » avec le numéro d'employé seulement, refus (clé, auteur, non-membre, certificat d'une autre officine).
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_liste(text)', 'EXECUTE'), 'liste : API des postes';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_reseau_quitter(text, text, bigint)', 'EXECUTE'), 'départ : API des postes';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_reseau_liste(text)', 'EXECUTE'), 'liste : fermée aux écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_reseau_quitter(text, text, bigint)', 'EXECUTE'), 'départ : fermé aux écrans';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_reseau_quitter(text, text, bigint)', 'EXECUTE'), 'départ : fermé à PUBLIC';
    ASSERT NOT has_function_privilege('public', 'cloud_poste_reseau_liste(text)', 'EXECUTE'), 'liste : fermée à PUBLIC';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_reglage(uuid, text)', 'EXECUTE'), 'réglage effectif : fonction interne';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_actif(uuid, text)', 'EXECUTE'), 'actif effectif : fonction interne';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_reseau_reglage(uuid, text)', 'EXECUTE'), 'réglage effectif : fermé aux écrans';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_exception_change()', 'EXECUTE'), 'déclencheur : fonction interne';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'reseau_exception_cercle', 'SELECT'), 'résumé : aucun droit direct (API)';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_exception_cercle', 'SELECT'), 'résumé : aucun droit direct (écrans)';
    ASSERT (SELECT bool_and(p.prosecdef) FROM pg_proc p WHERE p.proname IN ('cloud_poste_reseau_liste', 'cloud_poste_reseau_quitter', 'cloud_reseau_reglage', 'cloud_reseau_actif', 'cloud_reseau_exception_change')),
        'SECURITY DEFINER';
    ASSERT (SELECT bool_and(p.proconfig::text LIKE '%search_path=public, pg_temp%') FROM pg_proc p
            WHERE p.proname IN ('cloud_poste_reseau_liste', 'cloud_poste_reseau_quitter', 'cloud_reseau_reglage', 'cloud_reseau_actif', 'cloud_reseau_exception_change')), 'search_path fixé';
    -- Les recherches et les faits vérifiables utilisent le réglage effectif (plus jamais la seule catégorie)
    ASSERT pg_get_functiondef('cloud_poste_reseau_zone(text, text, text, text, integer)'::regprocedure) LIKE '%cloud_reseau_reglage%', 'recherche : réglage effectif';
    -- Script 076 : « prêt » ne dépend plus du partage de l'officine qui cherche (cloud_poste_reseau_rs4_etat sans cloud_reseau_actif)
    -- Script 077 : faits sans « sans réciprocité » (cloud_reseau_faits et cloud_reseau_faits_plainte ne lisent plus le réglage effectif)
END $$;

-- Aides : une exception « arrivée par la synchronisation » (miroir de l'officine, cloisonné), et sa suppression
CREATE FUNCTION pg_temp.exc(o uuid, r text, a boolean, psy boolean, sens boolean, pl integer, re integer, rj integer) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', o::text, true);
    INSERT INTO reseau_exception (officine_id, reseau, sync_epoque, sync_numero, actif, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
    VALUES (o, r, 1, 1, a, psy, sens, pl, re, rj)
    ON CONFLICT (officine_id, reseau) DO UPDATE SET actif = EXCLUDED.actif, exclure_psychotropes = EXCLUDED.exclure_psychotropes,
        exclure_sensibles = EXCLUDED.exclure_sensibles, plafond_boites = EXCLUDED.plafond_boites, reserve_boites = EXCLUDED.reserve_boites,
        recherches_jour = EXCLUDED.recherches_jour, sync_absente_le = NULL;
END $$;
CREATE FUNCTION pg_temp.sans_exc(o uuid, r text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', o::text, true);
    DELETE FROM reseau_exception WHERE officine_id = o AND reseau = r;
END $$;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000661', 'Essai 0661 A'), ('bbbbbbbb-0000-0000-0000-000000000661', 'Essai 0661 B'),
    ('cccccccc-0000-0000-0000-000000000661', 'Essai 0661 C'), ('dddddddd-0000-0000-0000-000000000661', 'Essai 0661 D'),
    ('eeeeeeee-0000-0000-0000-000000000661', 'Essai 0661 E'), ('ffffffff-0000-0000-0000-000000000661', 'Essai 0661 F'),
    ('99999999-0000-0000-0000-000000000661', 'Essai 0661 G'), ('77777777-0000-0000-0000-000000000661', 'Essai 0661 H');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '9', 'aaaaaaaa-0000-0000-0000-000000000661', 'principal', '6611', now() + interval '1 year'),
       (repeat('b', 63) || '9', 'bbbbbbbb-0000-0000-0000-000000000661', 'principal', '6612', now() + interval '1 year'),
       (repeat('d', 63) || '9', 'dddddddd-0000-0000-0000-000000000661', 'principal', '6613', now() + interval '1 year'),
       (repeat('7', 63) || '9', '77777777-0000-0000-0000-000000000661', 'principal', '6614', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t661', 'Titulaire 0661', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't661@exemple.invalid', 'tests 066');
END $$;

-- Localisation : A à Kouba (Alger), B, C, D, E, F, G aussi ; H sans aucune localisation
DO $$
DECLARE k int := (SELECT id FROM ref_commune WHERE wilaya_code = '16' AND nom = 'Kouba');
BEGIN
    ASSERT k IS NOT NULL, 'commune du référentiel trouvée';
    INSERT INTO reseau_officine (officine_id, nom, telephone, adresse, wilaya_code, commune, commune_id) VALUES
        ('aaaaaaaa-0000-0000-0000-000000000661', 'Pharmacie A', '021000001', '1 rue A', '16', 'Kouba', k),
        ('bbbbbbbb-0000-0000-0000-000000000661', 'Pharmacie B', '021000002', '2 rue B', '16', 'Kouba', k),
        ('cccccccc-0000-0000-0000-000000000661', 'Pharmacie C', '021000003', '3 rue C', '16', 'Kouba', k),
        ('dddddddd-0000-0000-0000-000000000661', 'Pharmacie D', '021000004', '4 rue D', '16', 'Kouba', k),
        ('eeeeeeee-0000-0000-0000-000000000661', 'Pharmacie E', '021000005', NULL, '16', 'Kouba', k),
        ('ffffffff-0000-0000-0000-000000000661', 'Pharmacie F', '021000006', NULL, '16', 'Kouba', k),
        ('99999999-0000-0000-0000-000000000661', 'Pharmacie G', '021000007', NULL, '16', 'Kouba', k),
        ('77777777-0000-0000-0000-000000000661', 'Pharmacie H', '021000008', NULL, NULL, NULL, NULL);
END $$;
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c
WHERE o.libelle LIKE 'Essai 0661 %' AND c.identifiant = 'titulaire.t661';
-- Réseau national : A à G ; réseau de la wilaya : A, B
INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
SELECT o.id, 'national', 'dz', (SELECT max(version) FROM reseau_charte), c.id FROM officine o, compte_distant c
WHERE o.libelle IN ('Essai 0661 A', 'Essai 0661 B', 'Essai 0661 C', 'Essai 0661 D', 'Essai 0661 E', 'Essai 0661 F', 'Essai 0661 G') AND c.identifiant = 'titulaire.t661';
INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id)
SELECT o.id, 'wilaya', '16', (SELECT max(version) FROM reseau_charte), c.id FROM officine o, compte_distant c
WHERE o.libelle IN ('Essai 0661 A', 'Essai 0661 B') AND c.identifiant = 'titulaire.t661';
-- Catégories : « zone » actif pour tous sauf D ; « sous_reseaux » actif pour A, B, E ; plafond, réserve et limite de la catégorie : vides
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, 'zone', o.libelle <> 'Essai 0661 D', 'oui_non', true, true, NULL, NULL, NULL FROM officine o WHERE o.libelle LIKE 'Essai 0661 %';
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, 'sous_reseaux', o.libelle IN ('Essai 0661 A', 'Essai 0661 B', 'Essai 0661 E'), 'oui_non', true, true, NULL, NULL, NULL FROM officine o WHERE o.libelle LIKE 'Essai 0661 %';
-- Stocks du produit T66A : B 10 (minimum 2), C 4, D 6, E 6, F 6, G 2 ; produit psychotrope T66P chez B
INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible) VALUES
    ('bbbbbbbb-0000-0000-0000-000000000661', 'N:T66A', 10, 2, false, false), ('cccccccc-0000-0000-0000-000000000661', 'N:T66A', 4, 2, false, false),
    ('dddddddd-0000-0000-0000-000000000661', 'N:T66A', 6, 2, false, false), ('eeeeeeee-0000-0000-0000-000000000661', 'N:T66A', 6, 2, false, false),
    ('ffffffff-0000-0000-0000-000000000661', 'N:T66A', 6, 2, false, false), ('99999999-0000-0000-0000-000000000661', 'N:T66A', 2, 2, false, false),
    ('bbbbbbbb-0000-0000-0000-000000000661', 'N:T66P', 10, 2, true, false);
-- Réseaux d'entraide : E1 (A, B, E) ; Q1 (A, B) ; Q4 (A, B, D)
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT x.id::uuid, x.nom, x.cle, x.visib, 'aaaaaaaa-0000-0000-0000-000000000661', c.id
FROM compte_distant c, (VALUES ('11111111-0000-0000-0000-000000000661', 'Entraide 0661 E1', 'entraide0661e1', 'public'),
                               ('22222222-0000-0000-0000-000000000661', 'Entraide 0661 Q1', 'entraide0661q1', 'prive'),
                               ('44444444-0000-0000-0000-000000000661', 'Entraide 0661 Q4', 'entraide0661q4', 'public')) x(id, nom, cle, visib)
WHERE c.identifiant = 'titulaire.t661';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT m.r::uuid, o.id, c.id FROM compte_distant c, officine o,
    (VALUES ('11111111-0000-0000-0000-000000000661', 'A'), ('11111111-0000-0000-0000-000000000661', 'B'), ('11111111-0000-0000-0000-000000000661', 'E'),
            ('22222222-0000-0000-0000-000000000661', 'A'), ('22222222-0000-0000-0000-000000000661', 'B'),
            ('44444444-0000-0000-0000-000000000661', 'A'), ('44444444-0000-0000-0000-000000000661', 'B'), ('44444444-0000-0000-0000-000000000661', 'D')) m(r, l)
WHERE c.identifiant = 'titulaire.t661' AND o.libelle = 'Essai 0661 ' || m.l;
-- RS4 activé (interrupteur de l'éditeur) pour la durée du test
UPDATE reseau_rs4_reglage SET active = true WHERE id = 1;

-- ---- Résumé des exceptions : déclencheur sur le miroir ----
DO $$
DECLARE a uuid := 'aaaaaaaa-0000-0000-0000-000000000661'; r record;
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_exception_cercle WHERE officine_id = a), 'aucune exception au départ';
    -- Valeurs hors bornes ignorées (le central ne se fie pas au poste) ; valeurs vides gardées vides
    PERFORM pg_temp.exc(a, 'defaut:commune', true, NULL, NULL, 99, 5000, 0);
    SELECT * INTO r FROM reseau_exception_cercle WHERE officine_id = a AND reseau = 'defaut:commune';
    ASSERT r.actif AND r.exclure_psychotropes IS NULL AND r.plafond_boites IS NULL AND r.reserve_boites IS NULL AND r.recherches_jour IS NULL, 'hors bornes : ignoré';
    PERFORM pg_temp.exc(a, 'defaut:commune', NULL, false, NULL, 3, 0, 20);
    SELECT * INTO r FROM reseau_exception_cercle WHERE officine_id = a AND reseau = 'defaut:commune';
    ASSERT r.actif IS NULL AND r.exclure_psychotropes = false AND r.plafond_boites = 3 AND r.reserve_boites = 0 AND r.recherches_jour = 20, 'valeurs dans les bornes copiées, mise à jour';
    -- Clé invalide (le groupe n'a pas d'exception) : aucune ligne de résumé
    PERFORM pg_temp.exc(a, 'groupe', true, NULL, NULL, NULL, NULL, NULL);
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_exception_cercle WHERE officine_id = a AND reseau = 'groupe'), 'clé invalide : pas de résumé';
    -- Ligne absente de l'officine (chargement complet) : plus d'exception
    UPDATE reseau_exception SET sync_absente_le = now() WHERE officine_id = a AND reseau = 'defaut:commune';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_exception_cercle WHERE officine_id = a AND reseau = 'defaut:commune'), 'ligne absente : exception retirée';
    PERFORM pg_temp.exc(a, 'defaut:commune', true, NULL, NULL, NULL, NULL, NULL);
    ASSERT EXISTS (SELECT 1 FROM reseau_exception_cercle WHERE officine_id = a AND reseau = 'defaut:commune'), 'exception revenue';
    PERFORM pg_temp.sans_exc(a, 'defaut:commune');
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_exception_cercle WHERE officine_id = a), 'suppression : exception retirée du résumé';
END $$;

-- ---- Réglage effectif : l'exception, sinon la catégorie ----
DO $$
DECLARE a uuid := 'aaaaaaaa-0000-0000-0000-000000000661'; d uuid := 'dddddddd-0000-0000-0000-000000000661'; r record;
BEGIN
    SELECT * INTO r FROM cloud_reseau_reglage(a, 'defaut:national');
    ASSERT r.actif AND r.exclure_psychotropes AND r.plafond_boites IS NULL AND NOT r.recherches_propre, 'sans exception : la catégorie';
    PERFORM pg_temp.exc(a, 'defaut:national', NULL, false, NULL, 3, NULL, 10);
    SELECT * INTO r FROM cloud_reseau_reglage(a, 'defaut:national');
    ASSERT r.actif AND NOT r.exclure_psychotropes AND r.exclure_sensibles AND r.plafond_boites = 3 AND r.reserve_boites IS NULL AND r.recherches_jour = 10 AND r.recherches_propre,
        'exception partielle : ses valeurs, le reste suit la catégorie';
    ASSERT (SELECT count(*) = 1 AND NOT bool_or(x.recherches_propre) FROM cloud_reseau_reglage(a, 'defaut:wilaya') x), 'une exception ne touche que son réseau';
    PERFORM pg_temp.sans_exc(a, 'defaut:national');
    ASSERT NOT cloud_reseau_actif(d, 'defaut:national'), 'D : catégorie inactive';
    PERFORM pg_temp.exc(d, 'defaut:national', true, NULL, NULL, NULL, NULL, NULL);
    ASSERT cloud_reseau_actif(d, 'defaut:national'), 'D : exception active malgré la catégorie inactive';
    ASSERT NOT cloud_reseau_actif(d, 'defaut:wilaya'), 'D : autre réseau, catégorie';
    ASSERT NOT cloud_reseau_actif(d, 'n''importe quoi') AND NOT cloud_reseau_actif(d, 'groupe'), 'réseau inconnu ou sans cercle : inactif';
    PERFORM pg_temp.sans_exc(d, 'defaut:national');
END $$;

-- ---- Recherche dans un réseau avec les exceptions ----
DO $$
DECLARE a uuid := 'aaaaaaaa-0000-0000-0000-000000000661'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000661'; c uuid := 'cccccccc-0000-0000-0000-000000000661';
        d uuid := 'dddddddd-0000-0000-0000-000000000661'; e uuid := 'eeeeeeee-0000-0000-0000-000000000661'; f uuid := 'ffffffff-0000-0000-0000-000000000661';
        g uuid := '99999999-0000-0000-0000-000000000661';
        ca text := repeat('a', 63) || '9'; cd text := repeat('d', 63) || '9'; noms text; n int;
BEGIN
    -- Exceptions du réseau national : D actif (catégorie inactive), E désactivé, F plafond 1, G réserve 0
    PERFORM pg_temp.exc(d, 'defaut:national', true, NULL, NULL, NULL, NULL, NULL);
    PERFORM pg_temp.exc(e, 'defaut:national', false, NULL, NULL, NULL, NULL, NULL);
    PERFORM pg_temp.exc(f, 'defaut:national', NULL, NULL, NULL, 1, NULL, NULL);
    PERFORM pg_temp.exc(g, 'defaut:national', NULL, NULL, NULL, NULL, 0, NULL);
    PERFORM set_config('app.officine_id', a::text, true);
    SELECT string_agg(z.nom, ',' ORDER BY z.nom) INTO noms FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T66A', NULL, 2) z WHERE z.statut = 'ok';
    ASSERT noms = 'Pharmacie B,Pharmacie C,Pharmacie D,Pharmacie G', 'avec les exceptions : B, C, D (activée), G (réserve 0) ; ni E (désactivée) ni F (plafond 1) : ' || coalesce(noms, '-');
    ASSERT EXISTS (SELECT 1 FROM reseau_consultation WHERE officine_cherche = a AND officine_consultee = f AND reseau = 'defaut:national' AND resultat = 'plafond'), 'F : plafond de l''exception journalisé';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_consultation WHERE officine_cherche = a AND officine_consultee = e), 'E désactivée : jamais interrogée';
    -- Sans exception : la catégorie seule (E, F répondent ; D inactive et G sans réserve nulle ne répondent pas)
    PERFORM pg_temp.sans_exc(d, 'defaut:national'); PERFORM pg_temp.sans_exc(e, 'defaut:national');
    PERFORM pg_temp.sans_exc(f, 'defaut:national'); PERFORM pg_temp.sans_exc(g, 'defaut:national');
    PERFORM set_config('app.officine_id', a::text, true);
    SELECT string_agg(z.nom, ',' ORDER BY z.nom) INTO noms FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T66A', NULL, 2) z WHERE z.statut = 'ok';
    ASSERT noms = 'Pharmacie B,Pharmacie C,Pharmacie E,Pharmacie F', 'sans exception : la catégorie : ' || coalesce(noms, '-');

    -- L'officine qui cherche : exception « désactivé » = non adhérente à ce réseau, bien que sa catégorie soit active
    PERFORM pg_temp.exc(a, 'defaut:national', false, NULL, NULL, NULL, NULL, NULL);
    PERFORM set_config('app.officine_id', a::text, true);
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(ca, 'defaut:national', 'T66A', NULL, 2) LIMIT 1) <> 'non_adherent', 'A : désactivée pour ce réseau, cherche quand même (076)';
    ASSERT (SELECT pret FROM cloud_poste_reseau_rs4_etat(ca) WHERE reseau = 'defaut:national') = true, 'état : A prête malgré son partage désactivé (076)';
    ASSERT (SELECT pret FROM cloud_poste_reseau_rs4_etat(ca) WHERE reseau = 'defaut:wilaya') = true, 'état : l''exception ne touche que son réseau';
    PERFORM pg_temp.sans_exc(a, 'defaut:national');
    PERFORM set_config('app.officine_id', a::text, true);
    ASSERT (SELECT pret FROM cloud_poste_reseau_rs4_etat(ca) WHERE reseau = 'defaut:national') = true, 'état : prête sans exception';

    -- Catégorie inactive, exception active : D cherche, sans signalement injuste ; sans l'exception : non adhérente
    PERFORM pg_temp.exc(d, 'defaut:national', true, NULL, NULL, NULL, NULL, NULL);
    PERFORM set_config('app.officine_id', d::text, true);
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_zone(cd, 'defaut:national', 'T66A', NULL, 2) z WHERE z.statut = 'ok') >= 1, 'D : cherche grâce à son exception';
    ASSERT (SELECT sans_reciprocite FROM cloud_reseau_faits(d, 'defaut:national')) = 0, 'faits : D réciproque (réglage effectif actif)';
    ASSERT (SELECT reel_sans FROM cloud_reseau_faits_plainte(d, 'defaut:national')) = 0, 'faits de plainte : D réciproque';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_signalement WHERE officine_id = d), 'aucun signalement injuste contre D';
    PERFORM pg_temp.sans_exc(d, 'defaut:national');
    PERFORM set_config('app.officine_id', d::text, true);
    ASSERT (SELECT statut FROM cloud_poste_reseau_zone(cd, 'defaut:national', 'T66A', NULL, 2) LIMIT 1) <> 'non_adherent', 'D sans exception : ne partage pas, cherche quand même (076)';
    -- Scripts 076 et 077 : la recherche de D (membre sans partage) est permise et n'est plus signalée « sans réciprocité »
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_signalement WHERE officine_id = d), 'sans exception : D jamais signalée (077)';
    ASSERT (SELECT sans_reciprocite FROM cloud_reseau_faits(d, 'defaut:national')) = 0, 'faits : « sans réciprocité » retiré (077)';
    ASSERT (SELECT reel_sans FROM cloud_reseau_faits_plainte(d, 'defaut:national')) = 0, 'faits de plainte : « sans réciprocité » retiré (077)';

    -- Limite de recherches d'une exception : comptée réseau par réseau (B interrogée plusieurs fois dans le réseau national sans effet)
    PERFORM pg_temp.exc(b, 'defaut:wilaya', NULL, NULL, NULL, NULL, NULL, 1);
    PERFORM set_config('app.officine_id', a::text, true);
    SELECT count(*) INTO n FROM reseau_consultation WHERE officine_cherche = a AND officine_consultee = b AND reseau = 'defaut:national' AND resultat IN ('disponible', 'indisponible');
    ASSERT n >= 2, 'B déjà interrogée dans le réseau national';
    SELECT string_agg(z.nom, ',') INTO noms FROM cloud_poste_reseau_zone(ca, 'defaut:wilaya', 'T66A', NULL, 2) z WHERE z.statut = 'ok';
    ASSERT noms = 'Pharmacie B', 'wilaya : première recherche, B répond (le réseau national ne compte pas) : ' || coalesce(noms, '-');
    SELECT count(*) INTO n FROM cloud_poste_reseau_zone(ca, 'defaut:wilaya', 'T66A', NULL, 2) z WHERE z.statut = 'ok';
    ASSERT n = 0, 'wilaya : deuxième recherche, B a atteint sa limite de 1 par jour dans ce réseau';
    ASSERT EXISTS (SELECT 1 FROM reseau_consultation WHERE officine_cherche = a AND officine_consultee = b AND reseau = 'defaut:wilaya' AND resultat = 'limite'), 'limite de l''exception journalisée';
    PERFORM pg_temp.sans_exc(b, 'defaut:wilaya');

    -- Réseau d'entraide : B désactive E1 par exception ; elle répond toujours dans le réseau national
    PERFORM pg_temp.exc(b, 'entraide:11111111-0000-0000-0000-000000000661', false, NULL, NULL, NULL, NULL, NULL);
    PERFORM set_config('app.officine_id', a::text, true);
    SELECT string_agg(z.nom, ',' ORDER BY z.nom) INTO noms FROM cloud_poste_reseau_zone(ca, 'entraide:11111111-0000-0000-0000-000000000661', 'T66A', NULL, 2) z WHERE z.statut = 'ok';
    ASSERT noms = 'Pharmacie E', 'E1 : B désactivée par exception, E répond (catégorie) : ' || coalesce(noms, '-');
    PERFORM pg_temp.sans_exc(b, 'entraide:11111111-0000-0000-0000-000000000661');
    PERFORM set_config('app.officine_id', a::text, true);
    SELECT string_agg(z.nom, ',' ORDER BY z.nom) INTO noms FROM cloud_poste_reseau_zone(ca, 'entraide:11111111-0000-0000-0000-000000000661', 'T66A', NULL, 3) z WHERE z.statut = 'ok';
    ASSERT noms = 'Pharmacie B,Pharmacie E', 'E1 sans exception : B et E : ' || coalesce(noms, '-');
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- Liste de tous les réseaux de l'officine ----
DO $$
DECLARE a uuid := 'aaaaaaaa-0000-0000-0000-000000000661'; ca text := repeat('a', 63) || '9'; ch text := repeat('7', 63) || '9'; h uuid := '77777777-0000-0000-0000-000000000661';
        r record; refuse boolean := false;
BEGIN
    PERFORM set_config('app.officine_id', a::text, true);
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_liste(ca) x WHERE x.genre = 'defaut') = 5, 'cinq réseaux par défaut, rejoints ou non';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_liste(ca) x WHERE x.genre = 'defaut' AND x.rejoint) = 2, 'national et wilaya rejoints';
    SELECT * INTO r FROM cloud_poste_reseau_liste(ca) x WHERE x.reseau = 'defaut:national';
    ASSERT r.rejoint AND r.membres = 7 AND r.niveau = 'national' AND r.indisponible IS NULL AND r.visibilite IS NULL, 'national : rejoint, 7 officines';
    SELECT * INTO r FROM cloud_poste_reseau_liste(ca) x WHERE x.reseau = 'defaut:commune';
    ASSERT NOT r.rejoint AND r.membres IS NULL AND r.indisponible IS NULL AND r.libelle LIKE 'Commune de %', 'commune : proposée, non rejointe';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_liste(ca) x WHERE x.genre = 'entraide') = 3, 'trois réseaux d''entraide (E1, Q1, Q4)';
    SELECT * INTO r FROM cloud_poste_reseau_liste(ca) x WHERE x.reseau = 'entraide:22222222-0000-0000-0000-000000000661';
    ASSERT r.rejoint AND r.visibilite = 'prive' AND r.membres = 2 AND r.libelle = 'Entraide 0661 Q1' AND r.niveau IS NULL, 'entraide privée : intitulé, membres';
    -- Aucun nom d'officine ni de membre dans la liste
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_reseau_liste(ca) x WHERE x.libelle ~* 'Pharmacie|Essai 0661 [A-H]'), 'aucun nom d''officine';
    -- Officine sans localisation : les réseaux par défaut disent pourquoi on ne peut pas les rejoindre
    PERFORM set_config('app.officine_id', h::text, true);
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_liste(ch) x WHERE x.genre = 'defaut' AND NOT x.rejoint AND x.indisponible = 'wilaya') = 5, 'sans wilaya : motif « wilaya »';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_liste(ch) x WHERE x.genre = 'entraide') = 0, 'aucun réseau d''entraide';
    -- Certificat d'une autre officine : refusé
    PERFORM set_config('app.officine_id', a::text, true);
    BEGIN PERFORM * FROM cloud_poste_reseau_liste(ch); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'certificat d''une autre officine : refusé';
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- Quitter un réseau depuis le poste ----
-- Demande d'entrée de E dans Q4 (ouverte) ; vote d'expulsion contre A dans Q4
INSERT INTO reseau_entraide_demande (reseau_id, officine_id, compte_id, origine, expire_le)
SELECT '44444444-0000-0000-0000-000000000661', 'eeeeeeee-0000-0000-0000-000000000661', c.id, 'liste', now() + interval '7 days'
FROM compte_distant c WHERE c.identifiant = 'titulaire.t661';
INSERT INTO reseau_vote (entraide_id, objet, vise_officine, raison_categorie, raison_texte, origine, echeance)
VALUES ('44444444-0000-0000-0000-000000000661', 'expulsion', 'aaaaaaaa-0000-0000-0000-000000000661', 'autre', 'essai', 'paliers', now() + interval '1 day');
INSERT INTO reseau_entraide_reponse (demande_id, officine_id, accepte, compte_id)
SELECT d.id, o.id, true, c.id FROM reseau_entraide_demande d, officine o, compte_distant c
WHERE d.reseau_id = '44444444-0000-0000-0000-000000000661' AND o.libelle IN ('Essai 0661 B', 'Essai 0661 D') AND c.identifiant = 'titulaire.t661';

DO $$
DECLARE a uuid := 'aaaaaaaa-0000-0000-0000-000000000661'; ca text := repeat('a', 63) || '9'; cb text := repeat('b', 63) || '9'; x record; refuse boolean := false;
BEGIN
    PERFORM set_config('app.officine_id', a::text, true);
    -- Demandes refusées : clé invalide, auteur absent ou invalide, réseau dont l'officine n'est pas membre
    ASSERT (SELECT statut FROM cloud_poste_reseau_quitter(ca, 'groupe', 42)) = 'reseau', 'le groupe ne se quitte pas par cette voie';
    ASSERT (SELECT statut FROM cloud_poste_reseau_quitter(ca, 'defaut:pays', 42)) = 'reseau', 'niveau inconnu';
    ASSERT (SELECT statut FROM cloud_poste_reseau_quitter(ca, NULL, 42)) = 'reseau', 'réseau absent';
    ASSERT (SELECT statut FROM cloud_poste_reseau_quitter(ca, 'entraide:11111111-0000-0000-0000-00000000066', 42)) = 'reseau', 'identifiant tronqué';
    ASSERT (SELECT statut FROM cloud_poste_reseau_quitter(ca, 'defaut:wilaya', NULL)) = 'auteur', 'auteur absent';
    ASSERT (SELECT statut FROM cloud_poste_reseau_quitter(ca, 'defaut:wilaya', 0)) = 'auteur', 'auteur invalide';
    ASSERT (SELECT statut FROM cloud_poste_reseau_quitter(ca, 'defaut:commune', 42)) = 'non_membre', 'réseau par défaut non rejoint';
    ASSERT (SELECT statut FROM cloud_poste_reseau_quitter(ca, 'entraide:33333333-0000-0000-0000-000000000661', 42)) = 'non_membre', 'réseau d''entraide inconnu';
    ASSERT EXISTS (SELECT 1 FROM reseau_defaut_adhesion WHERE officine_id = a AND niveau = 'wilaya'), 'rien n''a changé';
    -- Certificat d'une autre officine : refusé
    BEGIN PERFORM * FROM cloud_poste_reseau_quitter(cb, 'defaut:wilaya', 42); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'certificat d''une autre officine : refusé';

    -- Réseau par défaut : retrait de l'adhésion, journal « depuis le poste » avec le numéro d'employé seulement
    SELECT * INTO x FROM cloud_poste_reseau_quitter(ca, 'defaut:wilaya', 42);
    ASSERT x.statut = 'ok' AND NOT x.dissous AND x.libelle LIKE 'Wilaya 16%', 'wilaya quittée : ' || x.statut || ' ' || coalesce(x.libelle, '-');
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_defaut_adhesion WHERE officine_id = a AND niveau = 'wilaya'), 'adhésion retirée';
    ASSERT EXISTS (SELECT 1 FROM reseau_defaut_adhesion WHERE officine_id = a AND niveau = 'national'), 'les autres réseaux ne changent pas';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE officine_id = a AND evenement = 'reseau_defaut_depart_poste' AND detail LIKE '%depuis le poste, employé n° 42%'), 'journal du central : action venue du poste';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE evenement IN ('reseau_defaut_depart_poste', 'entraide_depart_poste') AND detail ~* 'Pharmacie|Titulaire'), 'aucun nom dans le journal';
    ASSERT (SELECT statut FROM cloud_poste_reseau_quitter(ca, 'defaut:wilaya', 42)) = 'non_membre', 'deuxième départ : plus membre';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_liste(ca) y WHERE y.reseau = 'defaut:wilaya' AND NOT y.rejoint) = 1, 'la liste reflète le départ (le central seul fait foi)';

    -- Entraide Q1 (A, B) : A part, le réseau disparaît
    SELECT * INTO x FROM cloud_poste_reseau_quitter(ca, 'entraide:22222222-0000-0000-0000-000000000661', 7);
    ASSERT x.statut = 'ok' AND x.dissous AND x.libelle = 'Entraide 0661 Q1', 'Q1 dissous au départ de A';
    ASSERT (SELECT dissous_le FROM reseau_entraide WHERE id = '22222222-0000-0000-0000-000000000661') IS NOT NULL, 'Q1 marqué dissous';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_entraide_membre WHERE reseau_id = '22222222-0000-0000-0000-000000000661' AND officine_id = a), 'A n''est plus membre de Q1';
    ASSERT (SELECT statut FROM cloud_poste_reseau_quitter(ca, 'entraide:22222222-0000-0000-0000-000000000661', 7)) = 'non_membre', 'réseau dissous : plus membre';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE officine_id = a AND evenement = 'entraide_depart_poste' AND detail LIKE '%depuis le poste, employé n° 7%'), 'journal du central : départ d''entraide depuis le poste';

    -- Entraide Q4 (A, B, D) : B et D ont accepté l'entrée de E ; A part, la demande est conclue sans lui, le vote visant A est annulé
    ASSERT (SELECT statut FROM reseau_entraide_demande WHERE reseau_id = '44444444-0000-0000-0000-000000000661') = 'ouverte', 'A n''a pas répondu : demande ouverte';
    SELECT * INTO x FROM cloud_poste_reseau_quitter(ca, 'entraide:44444444-0000-0000-0000-000000000661', 7);
    ASSERT x.statut = 'ok' AND NOT x.dissous, 'Q4 reste (B, D)';
    ASSERT (SELECT statut FROM reseau_entraide_demande WHERE reseau_id = '44444444-0000-0000-0000-000000000661') = 'acceptee', 'demande conclue sans le partant';
    ASSERT EXISTS (SELECT 1 FROM reseau_entraide_membre WHERE reseau_id = '44444444-0000-0000-0000-000000000661' AND officine_id = 'eeeeeeee-0000-0000-0000-000000000661'), 'E membre de Q4';
    ASSERT (SELECT statut FROM reseau_vote WHERE entraide_id = '44444444-0000-0000-0000-000000000661') = 'annule', 'vote visant le partant annulé';

    -- E1 (A, B, E) : départ simple, le réseau reste
    SELECT * INTO x FROM cloud_poste_reseau_quitter(ca, 'entraide:11111111-0000-0000-0000-000000000661', 7);
    ASSERT x.statut = 'ok' AND NOT x.dissous AND (SELECT dissous_le FROM reseau_entraide WHERE id = '11111111-0000-0000-0000-000000000661') IS NULL, 'E1 reste (B, E)';
    ASSERT (SELECT count(*) FROM cloud_poste_reseau_liste(ca) y WHERE y.genre = 'entraide') = 0, 'plus aucun réseau d''entraide pour A';
    PERFORM set_config('app.officine_id', '', true);
END $$;

\echo 'Tests 066 : tous réussis (transaction annulée)'
ROLLBACK;
