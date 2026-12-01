-- =====================================================================
-- Tests du script 207 (Tracodex Qarib, vitrine publique : horaires, fiche publique, accord) et de son retour arrière, en transaction
-- ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 001 à 206 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/tests/207_vitrine_publique_tests.sql
-- Rejeu sans erreur ; aucune ligne créée par le script ; contraintes de la fiche (nom, adresse, téléphones, jours fériés) ; accord
-- incomplet refusé ; accord d'un non-titulaire refusé par la base ; plages qui se chevauchent refusées (semaine type et exceptions) ;
-- exceptions qui se recouvrent, trop longues ou déjà terminées refusées ; classement sync_table (montante, clés), déclencheurs de sortie
-- posés et note locale jamais envoyée ; droit « vitrine.regler » au titulaire ; aller, retour, aller.
-- Données fabriquées (aucune donnée réelle) : employé « essai207 », annulé avec la transaction.
-- =====================================================================
BEGIN;

\ir ../migration/207_vitrine_publique.sql
\ir ../migration/207_vitrine_publique.sql

DO $$ BEGIN
    ASSERT (SELECT count(*) FROM vitrine_publication) = 0 AND (SELECT count(*) FROM vitrine_horaire) = 0
           AND (SELECT count(*) FROM vitrine_exception) = 0, 'aucune ligne créée par le script : rien n''est publié sans saisie ni accord';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table LIKE 'vitrine_%' AND sens = 'montante') = 3, 'trois tables montantes';
    ASSERT (SELECT cle_colonnes FROM sync_table WHERE nom_table = 'vitrine_horaire') = '{jour,plage}', 'clé de la semaine type';
    ASSERT (SELECT cle_colonnes FROM sync_table WHERE nom_table = 'vitrine_publication') = '{id}', 'clé de la publication';
    ASSERT (SELECT colonnes_exclues FROM sync_table WHERE nom_table = 'vitrine_exception') = '{note}', 'note locale jamais envoyée';
    ASSERT (SELECT count(*) FROM information_schema.columns WHERE table_name IN ('vitrine_publication', 'vitrine_horaire', 'vitrine_exception')
            AND column_name = 'officine_id' AND data_type = 'uuid') = 3, 'code officine sur les trois tables';
    ASSERT EXISTS (SELECT 1 FROM permission WHERE code = 'vitrine.regler' AND sensible), 'droit vitrine.regler';
    ASSERT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id WHERE r.code = 'titulaire' AND rp.permission_code = 'vitrine.regler'),
           'droit accordé au titulaire';
    ASSERT (SELECT count(*) FROM role_permission WHERE permission_code = 'vitrine.regler') = 1, 'aucun autre rôle ne reçoit le droit d''office';
END $$;

-- Employé non titulaire fabriqué (annulé avec la transaction)
INSERT INTO utilisateur (nom_complet, identifiant, mot_de_passe_hash, role_id)
SELECT 'Essai 207', 'essai207', 'x', r.id FROM role r WHERE NOT r.systeme ORDER BY r.id LIMIT 1;
SELECT (SELECT u.id FROM utilisateur u JOIN role r ON r.id = u.role_id WHERE r.systeme AND u.actif ORDER BY u.id LIMIT 1) AS titulaire,
       (SELECT id FROM utilisateur WHERE identifiant = 'essai207') AS employe \gset

-- ---- Fiche publique ----
DO $$ BEGIN
    BEGIN INSERT INTO vitrine_publication (id) VALUES (2); RAISE EXCEPTION 'deuxième ligne acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_publication (nom_public) VALUES ('X'); RAISE EXCEPTION 'nom d''un caractère accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_publication (nom_public) VALUES ('Pharmacie <b>Essai</b>'); RAISE EXCEPTION 'balise acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_publication (nom_public) VALUES ('Pharmacie' || chr(10) || 'Essai'); RAISE EXCEPTION 'nom sur deux lignes accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_publication (adresse_publique) VALUES ('  rue  de l''essai '); RAISE EXCEPTION 'espaces non réduits acceptés'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_publication (adresse_publique) VALUES (repeat('a', 301)); RAISE EXCEPTION 'adresse de 301 caractères acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_publication (telephone_1) VALUES ('021 00 00 00'); RAISE EXCEPTION 'téléphone non nettoyé accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_publication (telephone_1) VALUES ('12345678'); RAISE EXCEPTION 'téléphone sans 0 initial accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_publication (telephone_2) VALUES ('05000000000'); RAISE EXCEPTION 'téléphone de 11 chiffres accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_publication (feries) VALUES ('ouvert'); RAISE EXCEPTION 'règle des fériés inconnue acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_publication (charte_empreinte) VALUES ('ABC'); RAISE EXCEPTION 'empreinte mal formée acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
END $$;
INSERT INTO vitrine_publication (nom_public, adresse_publique, telephone_1, telephone_2, modifie_par)
VALUES ('Pharmacie Essai 207', '1 rue de l''Essai, Alger', '021000000', '0550000000', :titulaire);
DO $$ BEGIN
    ASSERT (SELECT feries = 'ferme' AND NOT accord FROM vitrine_publication), 'fermée les jours fériés et sans accord par défaut';
END $$;

-- ---- Accord : incomplet refusé, non-titulaire refusé, titulaire accepté ; retrait ----
UPDATE vitrine_publication SET charte_version = 1 WHERE id = 1;
DO $$ BEGIN
    BEGIN UPDATE vitrine_publication SET accord = true WHERE id = 1; RAISE EXCEPTION 'accord sans date, auteur ni empreinte accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
END $$;
DO $$ BEGIN
    BEGIN
        UPDATE vitrine_publication SET accord = true, charte_empreinte = repeat('a', 64), accord_le = now(),
               accord_par = (SELECT id FROM utilisateur WHERE identifiant = 'essai207') WHERE id = 1;
        RAISE EXCEPTION 'accord d''un employé non titulaire accepté';
    EXCEPTION WHEN raise_exception THEN NULL; END;
    BEGIN
        UPDATE vitrine_publication SET accord = true, charte_empreinte = repeat('a', 64), accord_le = now(), accord_par = (
                   SELECT u.id FROM utilisateur u JOIN role r ON r.id = u.role_id WHERE r.systeme AND u.actif ORDER BY u.id LIMIT 1),
               telephone_1 = NULL WHERE id = 1;
        RAISE EXCEPTION 'accord sans téléphone accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
END $$;
UPDATE vitrine_publication SET accord = true, charte_empreinte = repeat('a', 64), accord_le = now(), accord_par = :titulaire WHERE id = 1;
-- Modifier la fiche d'une officine publiée reste possible (sans repasser par le contrôle du titulaire)
UPDATE vitrine_publication SET nom_public = 'Pharmacie Essai 207 bis', modifie_par = :employe WHERE id = 1;
UPDATE vitrine_publication SET accord = false, retrait_le = now() WHERE id = 1;
DO $$ BEGIN
    ASSERT (SELECT NOT accord AND retrait_le IS NOT NULL AND accord_par IS NOT NULL FROM vitrine_publication), 'retrait daté, dernier accord gardé';
END $$;

-- ---- Semaine type ----
DO $$ BEGIN
    BEGIN INSERT INTO vitrine_horaire (jour, plage, debut_min, fin_min) VALUES (8, 1, 480, 720); RAISE EXCEPTION 'jour 8 accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_horaire (jour, plage, debut_min, fin_min) VALUES (1, 4, 480, 720); RAISE EXCEPTION 'quatrième plage acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_horaire (jour, plage, debut_min, fin_min) VALUES (1, 1, 720, 720); RAISE EXCEPTION 'plage vide acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_horaire (jour, plage, debut_min, fin_min) VALUES (1, 1, 480, 1441); RAISE EXCEPTION 'fin après minuit acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN
        SET CONSTRAINTS ex_vitrine_horaire_chevauchement IMMEDIATE;
        INSERT INTO vitrine_horaire (jour, plage, debut_min, fin_min) VALUES (1, 1, 480, 780), (1, 2, 720, 1080);
        RAISE EXCEPTION 'plages qui se chevauchent acceptées';
    EXCEPTION WHEN exclusion_violation THEN NULL; END;
END $$;
SET CONSTRAINTS ex_vitrine_horaire_chevauchement DEFERRED;
-- Plages bout à bout, mêmes heures un autre jour, minuit (1440) : acceptées
INSERT INTO vitrine_horaire (jour, plage, debut_min, fin_min) VALUES (1, 1, 480, 720), (1, 2, 720, 1080), (2, 1, 480, 720), (5, 1, 1200, 1440);
-- Semaine réécrite : les états intermédiaires (plages échangées) ne sont contrôlés qu'en fin de transaction
UPDATE vitrine_horaire SET debut_min = 900, fin_min = 1080 WHERE jour = 1 AND plage = 1;
UPDATE vitrine_horaire SET debut_min = 480, fin_min = 720 WHERE jour = 1 AND plage = 2;
SET CONSTRAINTS ex_vitrine_horaire_chevauchement IMMEDIATE;
SET CONSTRAINTS ex_vitrine_horaire_chevauchement DEFERRED;
DO $$ BEGIN ASSERT (SELECT count(*) FROM vitrine_horaire) = 4, 'quatre plages'; END $$;

-- ---- Exceptions ----
DO $$ BEGIN
    ASSERT vitrine_plages_valides('{480,720}') AND vitrine_plages_valides('{480,720,900,1140,1200,1440}'), 'plages valides';
    ASSERT NOT vitrine_plages_valides('{480}') AND NOT vitrine_plages_valides('{480,720,700,900}') AND NOT vitrine_plages_valides('{720,480}')
           AND NOT vitrine_plages_valides('{0,60,120,180,240,300,360,420}') AND NOT vitrine_plages_valides('{480,1441}')
           AND NOT vitrine_plages_valides('{900,1000,480,720}') AND NOT vitrine_plages_valides(NULL), 'plages invalides';
    BEGIN INSERT INTO vitrine_exception (du, au, nature, plages, cree_par)
          SELECT current_date + 1, current_date + 1, 'fermee', '{480,720}', min(id) FROM utilisateur;
          RAISE EXCEPTION 'fermeture avec plages acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_exception (du, au, nature, cree_par) SELECT current_date + 1, current_date + 1, 'horaires', min(id) FROM utilisateur;
          RAISE EXCEPTION 'horaires sans plage acceptés'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_exception (du, au, nature, cree_par) SELECT current_date + 1, current_date + 62, 'fermee', min(id) FROM utilisateur;
          RAISE EXCEPTION 'exception de 62 jours acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_exception (du, au, nature, cree_par) SELECT current_date + 2, current_date + 1, 'fermee', min(id) FROM utilisateur;
          RAISE EXCEPTION 'fin avant le début acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO vitrine_exception (du, au, nature, cree_par) SELECT current_date - 10, current_date - 2, 'fermee', min(id) FROM utilisateur;
          RAISE EXCEPTION 'exception terminée acceptée'; EXCEPTION WHEN raise_exception THEN NULL; END;
    BEGIN INSERT INTO vitrine_exception (du, au, nature, note, cree_par) SELECT current_date + 1, current_date + 1, 'fermee', '  ', min(id) FROM utilisateur;
          RAISE EXCEPTION 'note vide acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
END $$;
INSERT INTO vitrine_exception (du, au, nature, cree_par) VALUES (current_date - 1, current_date + 3, 'fermee', :titulaire);
INSERT INTO vitrine_exception (du, au, nature, plages, cree_par) VALUES (current_date + 4, current_date + 4, 'horaires', '{480,720}', :titulaire);
DO $$ BEGIN
    BEGIN INSERT INTO vitrine_exception (du, au, nature, cree_par) SELECT current_date + 3, current_date + 5, 'fermee', min(id) FROM utilisateur;
          RAISE EXCEPTION 'exceptions qui se recouvrent acceptées'; EXCEPTION WHEN exclusion_violation THEN NULL; END;
END $$;

-- ---- Synchronisation : déclencheurs de sortie (activée le temps de la transaction), note jamais envoyée ----
UPDATE sync_parametre SET active = true WHERE id = 1;
DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
DO $$ BEGIN
    ASSERT (SELECT count(DISTINCT c.relname) FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid
            WHERE c.relname IN ('vitrine_publication', 'vitrine_horaire', 'vitrine_exception') AND t.tgname = 'zz_sync_sortie') = 3,
           'déclencheur de sortie sur les trois tables';
END $$;
SELECT max(id) AS sortie_avant FROM sync_sortie \gset
INSERT INTO vitrine_exception (du, au, nature, note, cree_par) VALUES (current_date + 10, current_date + 12, 'fermee', 'Congé annuel (note locale)', :titulaire);
UPDATE vitrine_horaire SET fin_min = 1100 WHERE jour = 1 AND plage = 1;
UPDATE vitrine_publication SET feries = 'normal' WHERE id = 1;
SELECT count(DISTINCT nom_table) = 3 AS ok FROM sync_sortie WHERE id > coalesce(NULLIF(:'sortie_avant', '')::bigint, 0) AND nom_table LIKE 'vitrine_%' \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'les trois tables doivent partir au serveur central'; END $$;
\endif
SELECT bool_and(NOT (donnees ? 'note')) AND count(*) = 1 AS ok FROM sync_sortie
WHERE id > coalesce(NULLIF(:'sortie_avant', '')::bigint, 0) AND nom_table = 'vitrine_exception' \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'la note locale d''une exception ne doit jamais partir au serveur central'; END $$;
\endif
SELECT id_local = '1|1' AS ok FROM sync_sortie WHERE id > coalesce(NULLIF(:'sortie_avant', '')::bigint, 0) AND nom_table = 'vitrine_horaire' \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'clé de la semaine type envoyée : jour|plage'; END $$;
\endif

-- ---- Retour arrière (rejouable), puis aller de nouveau ----
\ir ../migration/retour/207_vitrine_publique_retour.sql
\ir ../migration/retour/207_vitrine_publique_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('vitrine_publication') IS NULL AND to_regclass('vitrine_horaire') IS NULL AND to_regclass('vitrine_exception') IS NULL,
           'retour : tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table LIKE 'vitrine_%'), 'retour : sync_table nettoyée';
    ASSERT to_regprocedure('vitrine_plages_valides(smallint[])') IS NULL AND to_regprocedure('vitrine_publication_accord_titulaire()') IS NULL
           AND to_regprocedure('vitrine_exception_saisie()') IS NULL, 'retour : fonctions retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM role_permission WHERE permission_code = 'vitrine.regler'), 'retour : droit retiré des rôles';
    ASSERT NOT EXISTS (SELECT 1 FROM permission WHERE code = 'vitrine.regler'), 'retour : droit supprimé (jamais cité au journal)';
END $$;
\ir ../migration/207_vitrine_publique.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM vitrine_publication) = 0, 'aller après retour : aucune ligne';
    ASSERT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id WHERE r.code = 'titulaire' AND rp.permission_code = 'vitrine.regler'),
           'aller après retour : droit du titulaire rétabli';
END $$;

\echo 'Tests 207 : OK (transaction annulée)'
ROLLBACK;
