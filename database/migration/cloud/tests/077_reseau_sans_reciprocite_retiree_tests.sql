-- =====================================================================
-- Tests du script 077 (détection « sans réciprocité » retirée), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/077_reseau_sans_reciprocite_retiree_tests.sql
-- Une officine membre qui cherche sans partager n'est jamais signalée ; le fait « sans réciprocité » vaut 0 (détection et plainte) ;
-- les limites restent signalées ; un ancien signalement « sans_reciprocite » est gardé mais ne compte plus dans les paliers ; rejeu du 077
-- et du 062 sans ramener les anciennes définitions.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

\ir ../077_reseau_sans_reciprocite_retiree.sql
\ir ../077_reseau_sans_reciprocite_retiree.sql

DO $$ BEGIN
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_palier(bigint)', 'EXECUTE'), 'paliers : fonction interne';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_faits(uuid, text)', 'EXECUTE'), 'faits : fonction interne';
    ASSERT (SELECT bool_and(p.prosecdef AND p.proconfig::text LIKE '%search_path=public, pg_temp%') FROM pg_proc p
            WHERE p.proname IN ('cloud_reseau_detecter', 'cloud_reseau_faits', 'cloud_reseau_faits_plainte', 'cloud_reseau_palier')), 'SECURITY DEFINER, search_path fixé';
END $$;

-- A (cherche, ne partage rien) et B (partage) membres du réseau d'entraide P
INSERT INTO officine (id, libelle) VALUES ('a0000000-0000-0000-0000-000000000771', 'Essai 077 A'), ('a0000000-0000-0000-0000-000000000772', 'Essai 077 B');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('c', 63) || '7', 'a0000000-0000-0000-0000-000000000771', 'principal', '7701', now() + interval '1 year');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t77', 'Titulaire 077', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't77@exemple.invalid', 'tests 077');
END $$;
INSERT INTO reseau_officine (officine_id, nom, wilaya_code, commune) VALUES
    ('a0000000-0000-0000-0000-000000000771', 'Pharmacie A', '16', 'Kouba'), ('a0000000-0000-0000-0000-000000000772', 'Pharmacie B', '16', 'Kouba');
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c WHERE o.libelle LIKE 'Essai 077 %' AND c.identifiant = 'titulaire.t77';
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, 'sous_reseaux', o.libelle = 'Essai 077 B', 'oui_non', true, true, 5, NULL, 50 FROM officine o WHERE o.libelle LIKE 'Essai 077 %';
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT 'b0000000-0000-0000-0000-000000000770', 'Entraide 077 P', 'entraide077p', 'prive', 'a0000000-0000-0000-0000-000000000771', c.id
FROM compte_distant c WHERE c.identifiant = 'titulaire.t77';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT 'b0000000-0000-0000-0000-000000000770', o.id, c.id FROM officine o, compte_distant c WHERE c.identifiant = 'titulaire.t77' AND o.libelle LIKE 'Essai 077 %';
INSERT INTO reseau_disponibilite (officine_id, cle, quantite, stock_minimum, psychotrope, sensible)
VALUES ('a0000000-0000-0000-0000-000000000772', 'N:T77', 9, 2, false, false);
UPDATE reseau_rs4_reglage SET active = true, limite_minute = 100, limite_jour = 1000, essais_quantites = 5 WHERE id = 1;

-- ---- A cherche sans partager : trouvée, jamais signalée ; fait « sans réciprocité » = 0 ----
DO $$
DECLARE c text := repeat('c', 63) || '7'; r text := 'entraide:b0000000-0000-0000-0000-000000000770'; a uuid := 'a0000000-0000-0000-0000-000000000771'; s text;
BEGIN
    PERFORM set_config('app.officine_id', a::text, true);
    SELECT string_agg(z.statut || ':' || coalesce(z.nom, '-'), ',') INTO s FROM cloud_poste_reseau_zone(c, r, 'T77', NULL, 2) z;
    ASSERT s = 'ok:Pharmacie B', format('A cherche sans partager : %s', s);
    PERFORM cloud_poste_reseau_zone(c, r, 'T77', NULL, 3);
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_signalement WHERE officine_id = a), 'A jamais signalée';
    ASSERT (SELECT sans_reciprocite FROM cloud_reseau_faits(a, r)) = 0, 'faits : 0';
    ASSERT (SELECT reel_sans + neuf_sans FROM cloud_reseau_faits_plainte(a, r)) = 0, 'faits de plainte : 0';
    -- Les autres règles restent : trois jours à la limite → signalement « limites »
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, le)
    SELECT a, 'a0000000-0000-0000-0000-000000000772', 'sous_reseaux', 'N:L77', 1, 'limite', r, now() - make_interval(days => k) FROM generate_series(0, 2) k;
    ASSERT (SELECT count(*) FROM reseau_signalement WHERE officine_id = a AND regle = 'limites') = 1, 'limites : toujours signalées';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_signalement WHERE officine_id = a AND regle = 'sans_reciprocite'), 'jamais « sans réciprocité »';
END $$;

-- ---- Ancien signalement « sans_reciprocite » : gardé, hors du compte des paliers ----
DO $$
DECLARE r text := 'entraide:b0000000-0000-0000-0000-000000000770'; b uuid := 'a0000000-0000-0000-0000-000000000772'; v bigint;
BEGIN
    -- Deux anciens signalements « sans_reciprocite » (enregistrés avant le 077), puis un signalement « limites »
    INSERT INTO reseau_signalement (reseau, officine_id, regle, faits, nombre, jour, palier)
    VALUES (r, b, 'sans_reciprocite', 'ancien', 1, current_date - 2, 'rappel'), (r, b, 'sans_reciprocite', 'ancien', 1, current_date - 1, 'suspension');
    v := cloud_reseau_signaler(r, b, 'limites', 'trois jours', 3, current_date, NULL);
    ASSERT (SELECT palier FROM reseau_signalement WHERE id = v) = 'rappel', 'premier signalement compté : rappel (les « sans_reciprocite » ne comptent plus)';
    ASSERT (SELECT count(*) FROM reseau_signalement WHERE officine_id = b AND regle = 'sans_reciprocite') = 2, 'anciens signalements gardés';
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- Rejeu du 062 : la définition des paliers du 077 reste ----
SET client_min_messages = warning;
\ir ../062_reseau_rs4_zone_entraide.sql
RESET client_min_messages;
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND prosrc LIKE '%Script 077%'
            AND proname IN ('cloud_reseau_detecter', 'cloud_reseau_faits', 'cloud_reseau_faits_plainte', 'cloud_reseau_palier')) = 4,
        'rejeu du 062 : définitions du 077 gardées';
END $$;

\echo 'Tests 077 : tous réussis (transaction annulée)'
ROLLBACK;
