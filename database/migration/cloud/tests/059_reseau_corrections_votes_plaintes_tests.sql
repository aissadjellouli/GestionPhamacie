-- =====================================================================
-- Tests du script 059 (réseaux d'officines : signalements, votes secrets, plaintes, corrections des revues), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/059_reseau_corrections_votes_plaintes_tests.sql
-- Droits ; migration des bulletins (rien de perdu, résultat identique, table vidée) ; vote : votants séparés des compteurs, décompte
-- publié seulement à 4 votants possibles au moins (F4) ; signalements sans répétition d'un jour à l'autre (B1) ; plaintes : seuil de
-- 3 jours, fait déjà retenu non recompté, plafond d'une plainte comptée par cible et par réseau tous les 7 jours, aucun chiffre ni nom
-- de plaignant rendus (M1, F5), NULL dans les faits ; exclusion qui relance les demandes d'entrée (I5) ; verrou de clôture (I4).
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
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_vote_votant', 'SELECT'), 'votants : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'reseau_vote_decompte', 'SELECT'), 'compteurs : aucun droit direct';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'reseau_fait_retenu', 'SELECT'), 'périodes retenues : aucun droit direct';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_reseau_votes_migrer_bulletins()', 'EXECUTE'), 'migration : interne';
    ASSERT NOT has_function_privilege('public', 'cloud_ecran_titulaire_reseau_voter(text, uuid, bigint, text, text)', 'EXECUTE'), 'fermée à PUBLIC';
    ASSERT (SELECT count(*) FROM information_schema.columns WHERE table_name = 'reseau_vote_votant') = 2, 'votants : vote et officine seulement (aucun horodatage, aucun choix)';
    ASSERT (SELECT count(*) FROM information_schema.columns WHERE table_name = 'reseau_vote_decompte' AND column_name IN ('officine_id', 'le')) = 0, 'compteurs : aucun lien avec une officine';
    ASSERT pg_get_functiondef('cloud_reseau_clore_votes()'::regprocedure) LIKE '%pg_advisory_xact_lock%reseau_entraide%', 'clôture sous le verrou des décisions (I4)';
    ASSERT NOT pg_get_functiondef('cloud_reseau_detecter()'::regprocedure) LIKE '%SQLERRM%', 'aucun message d''erreur SQL au journal (F8)';
    ASSERT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reseau_suspension_reseau'), 'format du réseau contrôlé';
END $$;

INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000591', 'Essai 0591 A'), ('bbbbbbbb-0000-0000-0000-000000000591', 'Essai 0591 B'),
    ('cccccccc-0000-0000-0000-000000000591', 'Essai 0591 C'), ('dddddddd-0000-0000-0000-000000000591', 'Essai 0591 D'),
    ('eeeeeeee-0000-0000-0000-000000000591', 'Essai 0591 E'), ('ffffffff-0000-0000-0000-000000000591', 'Essai 0591 F');
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('titulaire.t591', 'Titulaire 0591', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't591@exemple.invalid', 'tests 059');
END $$;
INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
SELECT c.id, o.id, 'tests 059', ARRAY['consulter', 'journal_acces', 'ordres', 'reseaux'] FROM compte_distant c, officine o
WHERE c.identifiant = 'titulaire.t591' AND o.libelle LIKE 'Essai 0591 %';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('59', 32), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.t591';
INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee)
SELECT o.id, (SELECT max(version) FROM reseau_charte), c.id, true FROM officine o, compte_distant c WHERE o.libelle LIKE 'Essai 0591 %' AND c.identifiant = 'titulaire.t591';
-- X : A à E ; W : A, B, C ; Z : A à D
INSERT INTO reseau_entraide (id, intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
SELECT x.id::uuid, x.nom, x.cle, 'public', 'aaaaaaaa-0000-0000-0000-000000000591', c.id
FROM compte_distant c, (VALUES ('11111111-0000-0000-0000-000000000591', 'Essai X 591', 'essaix591'), ('22222222-0000-0000-0000-000000000591', 'Essai W 591', 'essaiw591'),
     ('33333333-0000-0000-0000-000000000591', 'Essai Z 591', 'essaiz591')) x(id, nom, cle) WHERE c.identifiant = 'titulaire.t591';
INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id)
SELECT m.r::uuid, o.id, c.id FROM compte_distant c, officine o,
    (VALUES ('11111111-0000-0000-0000-000000000591', 'A'), ('11111111-0000-0000-0000-000000000591', 'B'), ('11111111-0000-0000-0000-000000000591', 'C'),
            ('11111111-0000-0000-0000-000000000591', 'D'), ('11111111-0000-0000-0000-000000000591', 'E'),
            ('22222222-0000-0000-0000-000000000591', 'A'), ('22222222-0000-0000-0000-000000000591', 'B'), ('22222222-0000-0000-0000-000000000591', 'C'),
            ('33333333-0000-0000-0000-000000000591', 'A'), ('33333333-0000-0000-0000-000000000591', 'B'), ('33333333-0000-0000-0000-000000000591', 'C'),
            ('33333333-0000-0000-0000-000000000591', 'D')) m(r, l)
WHERE c.identifiant = 'titulaire.t591' AND o.libelle = 'Essai 0591 ' || m.l;
INSERT INTO reseau_cercle (officine_id, cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour)
SELECT o.id, 'sous_reseaux', true, 'oui_non', true, true, 5, NULL, 50 FROM officine o WHERE o.libelle LIKE 'Essai 0591 %';

CREATE FUNCTION pg_temp.code(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.textes(p_officine uuid, p_sujet text) RETURNS text LANGUAGE plpgsql AS $$
DECLARE t text;
BEGIN
    PERFORM set_config('app.officine_id', p_officine::text, true);
    SELECT string_agg(o.donnees ->> 'texte', ' | ') INTO t FROM ordre_central o WHERE o.officine_id = p_officine AND o.type = 'reseau_message' AND o.donnees ->> 'sujet' = p_sujet;
    PERFORM set_config('app.officine_id', '', true);
    RETURN coalesce(t, '');
END $$;

-- ---- M2 : migration des bulletins (votes en cours d'avant le 059) ----
INSERT INTO reseau_vote (id, entraide_id, objet, valeur, origine, echeance)
OVERRIDING SYSTEM VALUE VALUES (900591, '11111111-0000-0000-0000-000000000591', 'visibilite', 'prive', 'membre', now() + interval '1 day');
INSERT INTO reseau_vote_bulletin (vote_id, officine_id, choix) VALUES
    (900591, 'aaaaaaaa-0000-0000-0000-000000000591', 'pour'), (900591, 'bbbbbbbb-0000-0000-0000-000000000591', 'pour'),
    (900591, 'cccccccc-0000-0000-0000-000000000591', 'contre'), (900591, 'dddddddd-0000-0000-0000-000000000591', 'abstention'),
    (900591, 'ffffffff-0000-0000-0000-000000000591', 'pour');   -- F n'est plus membre : sa voix ne comptait déjà pas
DO $$
DECLARE n integer;
BEGIN
    n := cloud_reseau_votes_migrer_bulletins();
    ASSERT n = 5, 'cinq bulletins migrés : ' || n;
    ASSERT (SELECT count(*) FROM reseau_vote_bulletin) = 0, 'ancienne table vidée';
    ASSERT (SELECT count(*) FROM reseau_vote_votant WHERE vote_id = 900591) = 5, 'tous les votants gardés (a_vote exact)';
    ASSERT (SELECT pour || '/' || contre || '/' || abstentions FROM reseau_vote_decompte WHERE vote_id = 900591) = '2/1/1', 'voix des membres actuels : résultat identique à l''ancienne clôture';
    ASSERT cloud_reseau_votes_migrer_bulletins() = 0, 'rejeu sans effet';
    UPDATE reseau_vote SET echeance = now() - interval '1 second' WHERE id = 900591;
    PERFORM cloud_reseau_clore_votes();
    ASSERT (SELECT statut || ':' || pour || '/' || contre || '/' || votants_possibles FROM reseau_vote WHERE id = 900591) = 'rejete:2/1/5', 'clôture sur les compteurs migrés (2 pour sur 5 : pas de majorité)';
END $$;

-- ---- Vote secret et F4 ----
DO $$
DECLARE j text := repeat('59', 32); a uuid := 'aaaaaaaa-0000-0000-0000-000000000591'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000591'; c uuid := 'cccccccc-0000-0000-0000-000000000591';
        d uuid := 'dddddddd-0000-0000-0000-000000000591'; e uuid := 'eeeeeeee-0000-0000-0000-000000000591'; v bigint; x record; w bigint;
BEGIN
    -- X : 5 membres, vote de visibilité
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, b, '11111111-0000-0000-0000-000000000591', 'visibilite', NULL, 'prive', NULL, NULL, pg_temp.code(j))) = 'ok', 'proposition';
    SELECT id INTO v FROM reseau_vote WHERE entraide_id = '11111111-0000-0000-0000-000000000591' AND objet = 'visibilite' AND statut = 'ouvert';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_voter(j, a, v, 'pour', pg_temp.code(j))) = 'ok', 'A pour';
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_voter(j, a, v, 'contre', pg_temp.code(j))) = 'deja_vote', 'une seule voix par officine';
    PERFORM cloud_ecran_titulaire_reseau_voter(j, b, v, 'pour', pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_reseau_voter(j, c, v, 'pour', pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_reseau_voter(j, d, v, 'contre', pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_reseau_voter(j, e, v, 'abstention', pg_temp.code(j));
    ASSERT (SELECT pour || '/' || contre || '/' || abstentions FROM reseau_vote_decompte WHERE vote_id = v) = '3/1/1', 'compteurs';
    ASSERT (SELECT count(*) FROM reseau_vote_votant WHERE vote_id = v) = 5, 'cinq votants notés (sans choix)';
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_votes(j, a) y WHERE y.vote_id = v;
    ASSERT x.pour IS NULL AND x.a_vote AND NOT x.peut_voter, 'vote ouvert : aucun total, a_vote lu dans les votants';
    UPDATE reseau_vote SET echeance = now() - interval '1 second' WHERE id = v;
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_votes(j, a) y WHERE y.vote_id = v;
    ASSERT x.statut = 'adopte' AND x.pour = 3 AND x.contre = 1 AND x.abstentions = 1 AND x.votants_possibles = 5, '5 votants possibles : décompte publié';
    -- W : 3 membres (moins de 4 votants possibles) : seulement « adopté » ou « rejeté »
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, a, '22222222-0000-0000-0000-000000000591', 'visibilite', NULL, 'prive', NULL, NULL, pg_temp.code(j))) = 'ok', 'vote à trois';
    SELECT id INTO w FROM reseau_vote WHERE entraide_id = '22222222-0000-0000-0000-000000000591' AND objet = 'visibilite' AND statut = 'ouvert';
    PERFORM cloud_ecran_titulaire_reseau_voter(j, a, w, 'pour', pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_reseau_voter(j, b, w, 'pour', pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_reseau_voter(j, c, w, 'contre', pg_temp.code(j));
    UPDATE reseau_vote SET echeance = now() - interval '1 second' WHERE id = w;
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_votes(j, a) y WHERE y.vote_id = w;
    ASSERT x.statut = 'adopte' AND x.pour IS NULL AND x.contre IS NULL AND x.abstentions IS NULL AND x.votants_possibles = 3, 'moins de 4 votants possibles : aucun décompte rendu';
    -- Expulsion de C dans W : refusée sans rappel préalable (060), puis rejetée ; la notification n'a aucun décompte
    INSERT INTO reseau_signalement (reseau, officine_id, regle, faits, nombre, jour, palier, cree_le)
    VALUES ('entraide:22222222-0000-0000-0000-000000000591', c, 'limites', 'essai', 3, current_date - 40, 'rappel', now() - interval '40 days');
    ASSERT (SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote(j, a, '22222222-0000-0000-0000-000000000591', 'expulsion', c, NULL, 'accord_non_respecte', 'Accord non tenu', pg_temp.code(j))) = 'ok', 'expulsion proposée';
    SELECT id INTO w FROM reseau_vote WHERE entraide_id = '22222222-0000-0000-0000-000000000591' AND objet = 'expulsion' AND statut = 'ouvert';
    PERFORM cloud_ecran_titulaire_reseau_voter(j, a, w, 'pour', pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_reseau_voter(j, b, w, 'contre', pg_temp.code(j));
    UPDATE reseau_vote SET echeance = now() - interval '1 second' WHERE id = w;
    PERFORM cloud_reseau_clore_votes();
    ASSERT (SELECT statut FROM reseau_vote WHERE id = w) = 'rejete', 'expulsion rejetée';
    ASSERT pg_temp.textes(c, 'resultat_vote') LIKE '%rejeté%' AND pg_temp.textes(c, 'resultat_vote') !~ '(pour|contre|abstention)', 'notification sans décompte : ' || pg_temp.textes(c, 'resultat_vote');
END $$;

-- ---- B1 : un fait déjà signalé n'est pas signalé de nouveau ----
DO $$
DECLARE r text := 'entraide:11111111-0000-0000-0000-000000000591'; a uuid := 'aaaaaaaa-0000-0000-0000-000000000591'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000591';
        c uuid := 'cccccccc-0000-0000-0000-000000000591'; d uuid := 'dddddddd-0000-0000-0000-000000000591';
        v_hier timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers' - interval '1 hour';
        v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date; f record;
BEGIN
    -- essais_quantites : quatre quantités d'HIER ne comptent pas aujourd'hui
    PERFORM pg_temp.detection(false);
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, le)
    SELECT a, b, 'sous_reseaux', 'N:H591', q, 'indisponible', r, v_hier FROM generate_series(1, 4) q;
    PERFORM pg_temp.detection(true);
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau) VALUES (a, b, 'sous_reseaux', 'N:J591', 1, 'indisponible', r);
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_signalement WHERE officine_id = a AND regle = 'essais_quantites'), 'les essais d''hier ne sont pas resignalés aujourd''hui';
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau)
    SELECT a, b, 'sous_reseaux', 'N:K591', q, 'indisponible', r FROM generate_series(1, 4) q;
    ASSERT (SELECT count(*) FROM reseau_signalement WHERE officine_id = a AND regle = 'essais_quantites') = 1, 'quatre quantités aujourd''hui : un signalement';
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau)
    SELECT a, b, 'sous_reseaux', 'N:L591', q, 'indisponible', r FROM generate_series(1, 5) q;
    ASSERT (SELECT count(*) FROM reseau_signalement WHERE officine_id = a AND regle = 'essais_quantites') = 1, 'même jour : jamais un second signalement';
    ASSERT (SELECT jusqu_au FROM reseau_fait_retenu WHERE reseau = r AND officine_id = a AND regle = 'essais_quantites') = v_jour, 'période retenue mémorisée';
    -- sans_reciprocite : seules les recherches du jour comptent
    UPDATE reseau_cercle SET actif = false WHERE officine_id = c AND cercle = 'sous_reseaux';
    PERFORM pg_temp.detection(false);
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, le) VALUES (c, b, 'sous_reseaux', 'N:M591', 1, 'indisponible', r, v_hier);
    PERFORM pg_temp.detection(true);
    SELECT * INTO f FROM cloud_reseau_faits(c, r);
    ASSERT f.sans_reciprocite = 0, 'recherche d''hier sans réciprocité : rien aujourd''hui';
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau) VALUES (c, b, 'sous_reseaux', 'N:M591', 1, 'indisponible', r);
    ASSERT (SELECT count(*) FROM reseau_signalement WHERE officine_id = c AND regle = 'sans_reciprocite') = 0, 'recherche du jour : aucun signalement (script 077)';
    -- limites : trois jours à la limite signalés une fois ; seuls les jours suivants comptent ensuite
    PERFORM pg_temp.detection(false);
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, le)
    SELECT d, b, 'sous_reseaux', 'N:P591', 1, 'limite', r, now() - make_interval(days => k) FROM generate_series(8, 10) k;
    PERFORM pg_temp.detection(true);
    PERFORM cloud_reseau_signaler(r, d, 'limites', 'trois jours', 3, v_jour - 8, NULL);   -- signalement d'il y a 8 jours
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau) VALUES (d, b, 'sous_reseaux', 'N:Q591', 1, 'indisponible', r);
    ASSERT (SELECT count(*) FROM reseau_signalement WHERE officine_id = d AND regle = 'limites') = 1, 'mêmes jours à la limite : jamais resignalés';
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, le)
    SELECT d, b, 'sous_reseaux', 'N:P591', 1, 'limite', r, now() - make_interval(days => k) FROM generate_series(1, 3) k;
    ASSERT (SELECT count(*) FROM reseau_signalement WHERE officine_id = d AND regle = 'limites') = 2, 'trois nouveaux jours à la limite : nouveau signalement';
    ASSERT (SELECT count(*) FROM journal_securite WHERE evenement = 'reseau_detection_erreur') = 0, 'aucune erreur de détection';
END $$;

-- ---- M1, F5 : plaintes ----
DO $$
DECLARE j text := repeat('59', 32); r text := 'entraide:11111111-0000-0000-0000-000000000591'; x record; n bigint;
        a uuid := 'aaaaaaaa-0000-0000-0000-000000000591'; b uuid := 'bbbbbbbb-0000-0000-0000-000000000591'; c uuid := 'cccccccc-0000-0000-0000-000000000591';
        d uuid := 'dddddddd-0000-0000-0000-000000000591'; e uuid := 'eeeeeeee-0000-0000-0000-000000000591'; en uuid := '11111111-0000-0000-0000-000000000591';
BEGIN
    -- E : trois jours à la limite chez E (détection suspendue : aucun signalement automatique de ces faits)
    PERFORM pg_temp.detection(false);
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, le)
    SELECT e, b, 'sous_reseaux', 'N:R591', 1, 'limite', r, now() - make_interval(days => k) FROM generate_series(0, 2) k;
    -- B : seulement deux jours à la limite
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau, le)
    SELECT b, c, 'sous_reseaux', 'N:S591', 1, 'limite', r, now() - make_interval(days => k) FROM generate_series(0, 1) k;
    PERFORM pg_temp.detection(true);
    -- Seuil de 3 jours (comme E1) : deux jours seulement, plainte infirmée
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_porter_plainte(j, a, en, b, ARRAY['limites'], NULL, pg_temp.code(j));
    ASSERT x.statut = 'ok' AND x.resultat = 'infirmee', 'deux jours à la limite : infirmée (seuil de 3 jours)';
    -- Éléments NULL retirés de la liste des faits
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_porter_plainte(j, c, en, a, ARRAY['sans_reciprocite', NULL]::text[], NULL, pg_temp.code(j));
    ASSERT x.statut = 'ok', 'NULL dans les faits : ignoré, plainte traitée';
    -- Confirmée et comptée : trois jours à la limite chez E
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_porter_plainte(j, a, en, e, ARRAY['limites'], 'Limites répétées', pg_temp.code(j));
    ASSERT x.statut = 'ok' AND x.resultat = 'confirmee', 'trois jours à la limite : confirmée';
    ASSERT (SELECT comptee FROM reseau_plainte WHERE plaignant = a AND mis_en_cause = e), 'plainte comptée';
    ASSERT (SELECT palier FROM reseau_signalement WHERE officine_id = e AND regle = 'plainte') = 'rappel', 'plainte confirmée : signalement (rappel)';
    ASSERT (SELECT jusqu_au FROM reseau_fait_retenu WHERE reseau = r AND officine_id = e AND regle = 'limites') = (now() AT TIME ZONE 'Africa/Algiers')::date, 'période retenue';
    -- Au plaignant : ni chiffre ni nom du mis en cause dans la notification
    ASSERT pg_temp.textes(a, 'plainte') LIKE '%confirmée%' AND pg_temp.textes(a, 'plainte') !~ 'jour|quantité|recherche', 'notification au plaignant sans chiffre : ' || pg_temp.textes(a, 'plainte');
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_plaintes(j, a) p WHERE p.sens = 'deposee' AND p.resultat = 'confirmee';
    ASSERT x.constats !~ '[0-9]', 'au plaignant : confirmée ou infirmée, sans chiffre : ' || x.constats;
    -- Le même fait, par une autre officine : confirmé pour elle, non recompté (fait déjà retenu)
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_porter_plainte(j, b, en, e, ARRAY['limites'], NULL, pg_temp.code(j));
    ASSERT x.statut = 'ok' AND x.resultat = 'confirmee', 'même fait : confirmé pour le plaignant';
    ASSERT NOT (SELECT comptee FROM reseau_plainte WHERE plaignant = b AND mis_en_cause = e), 'fait déjà retenu : non recompté';
    ASSERT (SELECT count(*) FROM reseau_signalement WHERE officine_id = e AND regle = 'plainte') = 1, 'un seul signalement';
    -- Autre fait neuf (quatre quantités d'hier... aujourd'hui) mais plafond d'une plainte comptée par cible et par réseau tous les 7 jours
    PERFORM pg_temp.detection(false);
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, reseau)
    SELECT e, b, 'sous_reseaux', 'N:T591', q, 'indisponible', r FROM generate_series(1, 4) q;
    PERFORM pg_temp.detection(true);
    SELECT * INTO x FROM cloud_ecran_titulaire_reseau_porter_plainte(j, c, en, e, ARRAY['essais_quantites'], NULL, pg_temp.code(j));
    ASSERT x.statut = 'ok' AND x.resultat = 'confirmee', 'quatre quantités : confirmée';
    ASSERT NOT (SELECT comptee FROM reseau_plainte WHERE plaignant = c AND mis_en_cause = e), 'plafond : une plainte comptée par cible et par réseau tous les 7 jours';
    ASSERT (SELECT count(*) FROM reseau_signalement WHERE officine_id = e AND regle = 'plainte') = 1, 'toujours un seul signalement de plainte';
    -- F5 : le mis en cause voit les plaintes confirmées sans jamais voir le plaignant
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_reseau_plaintes(j, e) p WHERE p.sens = 'recue';
    ASSERT n = 3, 'E voit les trois plaintes confirmées reçues : ' || n;
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_reseau_plaintes(j, e) p WHERE p.sens = 'recue' AND p.autre_pharmacie IS NOT NULL), 'le plaignant n''est jamais révélé';
    ASSERT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_reseau_plaintes(j, a) p WHERE p.sens = 'deposee' AND p.autre_pharmacie IS NOT NULL), 'le plaignant voit sa propre plainte';
END $$;

-- ---- I5 : l'exclusion d'un membre relance les demandes d'entrée ouvertes (Z : A à D ; E demande ; B, C, D acceptent, A non) ----
INSERT INTO reseau_entraide_demande (reseau_id, officine_id, compte_id, origine, expire_le)
SELECT '33333333-0000-0000-0000-000000000591', 'eeeeeeee-0000-0000-0000-000000000591', c.id, 'liste', now() + interval '7 days' FROM compte_distant c WHERE c.identifiant = 'titulaire.t591';
DO $$
DECLARE j text := repeat('59', 32); dem bigint; a uuid := 'aaaaaaaa-0000-0000-0000-000000000591';
BEGIN
    SELECT id INTO dem FROM reseau_entraide_demande WHERE reseau_id = '33333333-0000-0000-0000-000000000591';
    PERFORM cloud_ecran_titulaire_entraide_repondre(j, 'bbbbbbbb-0000-0000-0000-000000000591', dem, true, pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_entraide_repondre(j, 'cccccccc-0000-0000-0000-000000000591', dem, true, pg_temp.code(j));
    PERFORM cloud_ecran_titulaire_entraide_repondre(j, 'dddddddd-0000-0000-0000-000000000591', dem, true, pg_temp.code(j));
    ASSERT (SELECT statut FROM reseau_entraide_demande WHERE id = dem) = 'ouverte', 'A n''a pas répondu';
    PERFORM cloud_reseau_exclure('entraide:33333333-0000-0000-0000-000000000591', a, 'vote', 'essai d''exclusion', NULL, NULL);
    ASSERT (SELECT statut FROM reseau_entraide_demande WHERE id = dem) = 'acceptee', 'exclusion de A : demande conclue sans lui';
    ASSERT cloud_reseau_membre('eeeeeeee-0000-0000-0000-000000000591', '33333333-0000-0000-0000-000000000591'), 'E est entrée';
    ASSERT NOT cloud_reseau_membre(a, '33333333-0000-0000-0000-000000000591'), 'A exclue';
END $$;

\echo 'Tests 059 : tous réussis (transaction annulée)'
ROLLBACK;
