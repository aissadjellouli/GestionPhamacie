-- =====================================================================
-- Tests du script 106 (service matériel, lot 4 : interventions et compte « technicien ») et de son retour, en transaction ANNULÉE, sur une base
-- où les scripts centraux jusqu'au 106 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/106_materiel_interventions_tests.sql
-- Droits (écrans seulement, tables fermées, fonctions internes à personne), rôle technicien (création, cloisonnement : ni écrans de l'éditeur,
-- ni interventions des autres), contrôles avant le code, numéro I-AAAA-NNNN, affectation, rapport (éditeur avec code, technicien sans),
-- renvoi au fournisseur hors garantie permis et noté, fin d'une panne, fin d'un remplacement d'ordinateur (composants installés et retirés,
-- ancien retiré au parc, nouveau ajouté), annulation, filtres et historique, journal sans texte saisi, retour puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.refuse(p_sql text) RETURNS boolean LANGUAGE plpgsql AS $$
BEGIN
    EXECUTE p_sql;
    RETURN false;
EXCEPTION WHEN insufficient_privilege THEN RETURN true;
END $$;
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e106', 'Éditeur Interventions', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e106@exemple.invalid', 'tests 106');
    PERFORM cloud_compte_distant_creer('titulaire.t106', 'Titulaire 106', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't106@exemple.invalid', 'tests 106');
    PERFORM cloud_compte_distant_creer('tech.a106', 'Technicien A', 'technicien', '$2a$12$' || repeat('a', 53), NULL, 'a106@exemple.invalid', 'tests 106');
    PERFORM cloud_compte_distant_creer('tech.b106', 'Technicien B', 'technicien', '$2a$12$' || repeat('b', 53), NULL, 'b106@exemple.invalid', 'tests 106');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.e106', 'titulaire.t106', 'tech.a106', 'tech.b106');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT j, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES (repeat('a6', 32), 'editeur.e106'), (repeat('b6', 32), 'titulaire.t106'), (repeat('c6', 32), 'tech.a106'), (repeat('d6', 32), 'tech.b106')) v(j, i)
JOIN compte_distant c ON c.identifiant = v.i;
-- Script 132 passé : un technicien n'ouvre ses écrans qu'après avoir accepté l'engagement de confidentialité (acceptation posée directement)
DO $$ BEGIN
    IF to_regclass('public.engagement_intervenant_acceptation') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO engagement_intervenant_acceptation (compte_id, version, societe, texte, empreinte)
                    SELECT c.id, e.version, 'Société 106', x.t, cloud_engagement_empreinte(x.t)
                    FROM compte_distant c JOIN engagement_intervenant_version e ON e.version = cloud_engagement_version_en_vigueur(),
                         LATERAL (SELECT cloud_engagement_remplir(e.texte, c.nom, 'Société 106', e.version) AS t) x
                    WHERE c.role = 'technicien' AND c.identifiant LIKE '%106'$q$;
    END IF;
END $$;
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000106', 'Essai 106 Active'), ('bbbbbbbb-0000-0000-0000-000000000106', 'Essai 106 Autre');
INSERT INTO materiel_fournisseur (raison_sociale, mode_vente, statut) VALUES ('Fournisseur Essai 106', 'revente', 'actif');
INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois, actif)
SELECT t.ty, 'Marque106', t.mo, f.id, 1000, 'montant', 0, 12, true FROM materiel_fournisseur f, (VALUES ('ordinateur', 'PC-106'), ('onduleur', 'OND-106')) t(ty, mo)
WHERE f.raison_sociale = 'Fournisseur Essai 106';
-- Parc de l'officine active : un ancien PC (posé il y a trois ans, garantie du fournisseur finie), un nouveau PC, un onduleur
INSERT INTO materiel_parc (officine_id, emplacement, modele_id, article_id, numero_serie, pose_le, garant_pharmacien, garantie_pharmacien_mois, fournisseur_id,
                           garantie_fournisseur_mois)
SELECT 'aaaaaaaa-0000-0000-0000-000000000106', t.emp, a.modele_id, a.id, t.serie, t.pose, 'fournisseur', 12, a.fournisseur_id, 12
FROM (VALUES ('PC-106', 'Caisse 1', 'SN-ANCIEN-106', current_date - 1100), ('PC-106', 'Caisse 1', 'SN-NOUVEAU-106', current_date),
             ('OND-106', 'Caisse 1', 'SN-OND-106', current_date - 30)) t(mo, emp, serie, pose)
JOIN materiel_article a ON a.modele = t.mo AND a.marque = 'Marque106';

DO $$
DECLARE e text := repeat('a6', 32); ti text := repeat('b6', 32); ta text := repeat('c6', 32); tb text := repeat('d6', 32); s text;
        oa uuid := 'aaaaaaaa-0000-0000-0000-000000000106'; ob uuid := 'bbbbbbbb-0000-0000-0000-000000000106';
        ancien bigint; nouveau bigint; ond bigint; techa uuid; i1 bigint; i2 bigint; i3 bigint; x record; fn regprocedure; n bigint;
BEGIN
    SELECT id INTO ancien FROM materiel_parc WHERE numero_serie = 'SN-ANCIEN-106';
    SELECT id INTO nouveau FROM materiel_parc WHERE numero_serie = 'SN-NOUVEAU-106';
    SELECT id INTO ond FROM materiel_parc WHERE numero_serie = 'SN-OND-106';
    SELECT id INTO techa FROM compte_distant WHERE identifiant = 'tech.a106';

    -- ---- Droits ----
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matinter\_%') = 13, 'treize fonctions de l''éditeur';
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_techinter\_%') = 3, 'trois fonctions du technicien';
    FOR fn IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
              AND (p.proname LIKE 'cloud\_ecran\_matinter\_%' OR p.proname LIKE 'cloud\_ecran\_techinter\_%') LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('public', fn, 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_etat', fn, 'EXECUTE'), 'droits de ' || fn;
    END LOOP;
    FOREACH s IN ARRAY ARRAY['cloud_materiel_intervention_suivre(bigint, uuid, text, text)', 'cloud_materiel_parc_libelle(bigint)',
                             'cloud_materiel_rapport_refus(text, text, text, integer, text[])',
                             'cloud_materiel_rapport_ecrire(bigint, uuid, text, text, text, integer, text[], boolean, boolean, boolean)', 'cloud_ecran_technicien(text)'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_ecrans', s, 'EXECUTE') AND NOT has_function_privilege('public', s, 'EXECUTE'), 'interne : ' || s;
    END LOOP;
    FOREACH s IN ARRAY ARRAY['materiel_intervention', 'materiel_intervention_suivi'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_ecrans', s, 'SELECT, INSERT, UPDATE, DELETE') AND NOT has_table_privilege('pharma_cloud_api', s, 'SELECT')
               AND NOT has_table_privilege('public', s, 'SELECT'), 'aucun droit direct : ' || s;
        ASSERT (SELECT relrowsecurity FROM pg_class WHERE oid = ('public.' || s)::regclass), 'sécurité par ligne : ' || s;
    END LOOP;

    -- ---- Rôle technicien : création par l'éditeur, cloisonnement ----
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_compte_creer(e, s, 'tech.c106', 'Technicien C', 'technicien', NULL, 'c106@exemple.invalid', '$2a$12$' || repeat('c', 53))) = 'ok',
        'l''éditeur crée un compte technicien';
    ASSERT (SELECT statut FROM cloud_ecran_compte_creer(e, NULL, 'tech.d106', 'Technicien D', 'admin', NULL, 'd106@exemple.invalid', '$2a$12$' || repeat('d', 53))) = 'role',
        'rôle inconnu refusé';
    ASSERT (SELECT count(*) FROM cloud_ecran_comptes_liste_filtre(e, '106', 'technicien', NULL, 1, 20)) = 3, 'filtre des comptes par rôle technicien';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_matparc_liste(%L, NULL, NULL, NULL, NULL, 1, 20)', ta)), 'le technicien n''ouvre pas le parc';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_officines(%L, NULL, NULL, 1, 20)', ta)), 'le technicien n''ouvre pas les officines';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_matinter_liste(%L, NULL, NULL, NULL, NULL, NULL, 1, 20)', ta)), 'ni la liste de l''éditeur';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_matinter_liste(%L, NULL, NULL, NULL, NULL, NULL, 1, 20)', ti)), 'le titulaire non plus';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_techinter_liste(%L, NULL, 1, 20)', e)), 'l''éditeur n''ouvre pas l''écran du technicien';

    -- ---- Ouverture : contrôles avant le code ----
    ASSERT (SELECT statut FROM cloud_ecran_matinter_ouvrir(e, ob, ancien, 'panne', 'Écran noir', NULL, NULL)) = 'parc', 'matériel d''une autre officine';
    ASSERT (SELECT statut FROM cloud_ecran_matinter_ouvrir(e, oa, NULL, 'autre', 'Écran noir', NULL, NULL)) = 'nature', 'nature inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_matinter_ouvrir(e, oa, ond, 'remplacement_poste', 'Changer le PC', NULL, NULL)) = 'parc', 'remplacement : un ordinateur';
    ASSERT (SELECT statut FROM cloud_ecran_matinter_ouvrir(e, oa, NULL, 'remplacement_poste', 'Changer le PC', NULL, NULL)) = 'parc', 'remplacement : ancien obligatoire';
    ASSERT (SELECT statut FROM cloud_ecran_matinter_ouvrir(e, oa, ond, 'panne', 'x', NULL, NULL)) = 'description', 'description trop courte';
    ASSERT (SELECT statut FROM cloud_ecran_matinter_ouvrir(e, oa, ond, 'panne', 'Bip continu', '<b>', NULL)) = 'contact', 'contact refusé';
    ASSERT (SELECT statut FROM cloud_ecran_matinter_ouvrir(e, oa, ond, 'panne', 'Bip continu', NULL, NULL)) = 'aucun', 'code exigé';
    s := pg_temp.code_action(e);
    SELECT * INTO x FROM cloud_ecran_matinter_ouvrir(e, oa, ond, 'panne', 'Bip continu de l''onduleur', 'Mme Pharmacienne, 0550000000', s);
    ASSERT x.statut = 'ok', 'panne ouverte'; i1 := x.id;
    ASSERT (SELECT numero FROM materiel_intervention WHERE id = i1) ~ ('^I-' || to_char(current_date, 'YYYY') || '-[0-9]{4}$'), 'numéro I-AAAA-NNNN';
    ASSERT (SELECT statut FROM materiel_intervention WHERE id = i1) = 'ouverte', 'statut ouverte';

    -- ---- Affectation ----
    ASSERT (SELECT statut FROM cloud_ecran_matinter_affecter(e, i1, (SELECT id FROM compte_distant WHERE identifiant = 'editeur.e106'), NULL)) = 'technicien',
        'un éditeur n''est pas un technicien';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_affecter(e, i1, techa, s)) = 'ok', 'affectée au technicien A';
    ASSERT (SELECT statut FROM materiel_intervention WHERE id = i1) = 'prise_en_charge', 'prise en charge';

    -- ---- Technicien : ses interventions seulement ----
    ASSERT (SELECT count(*) FROM cloud_ecran_techinter_liste(ta, NULL, 1, 20)) = 1, 'A voit son intervention';
    ASSERT (SELECT count(*) FROM cloud_ecran_techinter_liste(tb, NULL, 1, 20)) = 0, 'B ne la voit pas';
    ASSERT (SELECT count(*) FROM cloud_ecran_techinter_fiche(tb, i1)) = 0, 'B n''ouvre pas sa fiche';
    ASSERT (SELECT statut FROM cloud_ecran_techinter_rapport(tb, i1, 'Constat', 'Travail', NULL, 30, '{}', true, false, false)) = 'inconnu', 'B ne remplit pas son rapport';
    ASSERT (SELECT count(*) FROM cloud_ecran_techinter_fiche(ta, i1)) = 1, 'A ouvre sa fiche';
    ASSERT (SELECT statut FROM cloud_ecran_techinter_rapport(ta, i1, 'x', 'Travail', NULL, 30, '{}', true, false, false)) = 'constat', 'constat trop court';
    ASSERT (SELECT statut FROM cloud_ecran_techinter_rapport(ta, i1, 'Batterie gonflée', 'Batterie changée', 'Batterie 12 V', 0, '{}', true, false, false)) = 'duree',
        'durée hors bornes';
    ASSERT (SELECT statut FROM cloud_ecran_techinter_rapport(ta, i1, 'Batterie gonflée', 'Batterie changée', 'Batterie 12 V', 45, '{onduleur,inconnu}', true, false, false))
        = 'essais', 'essai inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_techinter_rapport(ta, i1, 'Batterie gonflée', 'Batterie changée', 'Batterie 12 V', 45, '{onduleur}', false, false, false)) = 'ok',
        'rapport du technicien sans code';

    -- ---- Fin d'une panne : rapport fini exigé ----
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_terminer(e, i1, s)) = 'rapport', 'travail pas fini';
    ASSERT (SELECT statut FROM cloud_ecran_techinter_rapport(ta, i1, 'Batterie gonflée', 'Batterie changée', 'Batterie 12 V', 45, '{onduleur}', true, false, false)) = 'ok',
        'travail fini';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_terminer(e, i1, s)) = 'ok', 'panne terminée';
    ASSERT (SELECT statut FROM cloud_ecran_techinter_rapport(ta, i1, 'Batterie gonflée', 'Batterie changée', NULL, 45, '{}', true, false, false)) = 'etape',
        'plus de rapport après la fin';
    ASSERT (SELECT count(*) FROM cloud_ecran_techinter_liste(ta, NULL, 1, 20)) = 0 AND (SELECT count(*) FROM cloud_ecran_techinter_liste(ta, 'terminee', 1, 20)) = 1,
        'terminée : dans la liste des finies';

    -- ---- Renvoi au fournisseur hors garantie : permis, noté ----
    s := pg_temp.code_action(e);
    SELECT * INTO x FROM cloud_ecran_matinter_ouvrir(e, oa, ancien, 'panne', 'Ne démarre plus', NULL, s); i2 := x.id;
    s := pg_temp.code_action(e);
    SELECT * INTO x FROM cloud_ecran_matinter_renvoyer(e, i2, 'Envoyé par transporteur', s);
    ASSERT x.statut = 'ok' AND x.hors_garantie AND x.fin_garantie < current_date, 'renvoi hors garantie permis';
    ASSERT (SELECT renvoi_hors_garantie FROM materiel_intervention WHERE id = i2), 'hors garantie gardé';
    ASSERT EXISTS (SELECT 1 FROM cloud_ecran_matinter_suivi(e, i2) WHERE evenement = 'renvoyee' AND detail LIKE '%garantie du fournisseur finie le%'), 'avertissement au suivi';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_terminer(e, i2, s)) = 'etape', 'pas de fin chez le fournisseur';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_retour(e, i2, NULL, s)) = 'ok', 'retour du fournisseur';
    ASSERT (SELECT statut FROM materiel_intervention WHERE id = i2) = 'prise_en_charge', 'reprise en charge';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_annuler(e, i2, 'x', s)) = 'motif', 'motif trop court';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_annuler(e, i2, 'Remplacé par un nouvel ordinateur', s)) = 'ok', 'annulée';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_annuler(e, i2, 'Encore', s)) = 'fige', 'annulation définitive';

    -- ---- Remplacement d'un ordinateur : toutes les étapes exigées ----
    s := pg_temp.code_action(e);
    SELECT * INTO x FROM cloud_ecran_matinter_ouvrir(e, oa, ancien, 'remplacement_poste', 'Remplacer le PC de la caisse 1', NULL, s); i3 := x.id;
    s := pg_temp.code_action(e);
    PERFORM cloud_ecran_matinter_affecter(e, i3, techa, s);
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_rapport(e, i3, 'PC trop lent', 'Nouveau PC posé', NULL, 120, '{logiciel,impression}', true, false, false, s)) = 'ok',
        'rapport de l''éditeur avec code';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_terminer(e, i3, s)) = 'installes', 'composants pas installés';
    ASSERT (SELECT statut FROM cloud_ecran_techinter_rapport(ta, i3, 'PC trop lent', 'Nouveau PC posé', NULL, 120, '{logiciel}', true, true, false)) = 'ok', 'installés';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_terminer(e, i3, s)) = 'retires', 'composants pas retirés de l''ancien';
    ASSERT (SELECT statut FROM cloud_ecran_techinter_rapport(ta, i3, 'PC trop lent', 'Nouveau PC posé', NULL, 120, '{logiciel}', true, true, true)) = 'ok', 'retirés';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_terminer(e, i3, s)) = 'ancien', 'ancien pas retiré au parc';
    s := pg_temp.code_action(e);
    PERFORM cloud_ecran_matparc_etat(e, ancien, 'retire', current_date, s);
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_terminer(e, i3, s)) = 'nouveau', 'nouveau pas ajouté';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_nouveau_poste(e, i3, ond, s)) = 'parc', 'un onduleur n''est pas un ordinateur';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_nouveau_poste(e, i3, ancien, s)) = 'parc', 'pas l''ancien lui-même';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_nouveau_poste(e, i3, nouveau, s)) = 'ok', 'nouvel ordinateur noté';
    s := pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_matinter_terminer(e, i3, s)) = 'ok', 'remplacement terminé';
    ASSERT (SELECT nouveau_materiel FROM cloud_ecran_matinter_fiche(e, i3)) LIKE '%SN-NOUVEAU-106%', 'fiche : nouvel ordinateur';

    -- ---- Filtres et historique ----
    ASSERT (SELECT count(*) FROM cloud_ecran_matinter_liste(e, NULL, NULL, NULL, oa, NULL, 1, 20)) = 3, 'historique de l''officine';
    ASSERT (SELECT count(*) FROM cloud_ecran_matinter_liste(e, NULL, NULL, NULL, NULL, ancien, 1, 20)) = 2, 'historique d''un matériel';
    ASSERT (SELECT count(*) FROM cloud_ecran_matinter_liste(e, NULL, NULL, NULL, NULL, nouveau, 1, 20)) = 1, 'le nouvel ordinateur aussi';
    ASSERT (SELECT count(*) FROM cloud_ecran_matinter_liste(e, NULL, 'annulee', NULL, oa, NULL, 1, 20)) = 1, 'filtre du statut';
    ASSERT (SELECT count(*) FROM cloud_ecran_matinter_liste(e, NULL, NULL, 'remplacement_poste', oa, NULL, 1, 20)) = 1, 'filtre de la nature';
    ASSERT (SELECT count(*) FROM cloud_ecran_matinter_liste(e, 'Technicien A', NULL, NULL, oa, NULL, 1, 20)) = 2, 'recherche du technicien';
    ASSERT (SELECT count(*) FROM cloud_ecran_matinter_suivi(e, i3)) >= 7, 'historique de l''intervention';
    ASSERT (SELECT count(*) FROM cloud_ecran_matinter_techniciens(e) WHERE nom LIKE 'Technicien%') >= 3, 'techniciens actifs';
    ASSERT (SELECT count(*) FROM cloud_ecran_matinter_parc_officine(e, oa)) = 2, 'matériel non retiré de l''officine';

    -- ---- Journal : jamais le texte saisi ----
    SELECT count(*) INTO n FROM journal_acces_distant j JOIN compte_distant c ON c.id = j.compte_id
    WHERE c.identifiant = 'editeur.e106' AND j.evenement = 'materiel_intervention';
    ASSERT n >= 20, 'décisions et refus journalisés';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant j JOIN compte_distant c ON c.id = j.compte_id WHERE c.identifiant = 'tech.a106' AND j.evenement = 'technicien_rapport'),
        'rapport du technicien journalisé';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_acces_distant j JOIN compte_distant c ON c.id = j.compte_id
                       WHERE c.identifiant IN ('editeur.e106', 'tech.a106') AND (j.objet ILIKE '%batterie%' OR j.objet ILIKE '%SN-%' OR j.objet ILIKE '%0550%')),
        'aucun texte saisi au journal';
END $$;

-- ---- Retour : refusé tant qu'un compte technicien existe ; les comptes d'essai passent éditeurs (transaction annulée) ----
DO $$ BEGIN
    ASSERT EXISTS (SELECT 1 FROM compte_distant WHERE role = 'technicien'), 'comptes techniciens présents';
END $$;
UPDATE compte_distant SET role = 'editeur' WHERE role = 'technicien';
\ir ../retour/106_materiel_interventions_retour.sql
\ir ../retour/106_materiel_interventions_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.materiel_intervention') IS NULL AND to_regclass('public.materiel_intervention_suivi') IS NULL, 'tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
                       AND (p.proname LIKE 'cloud\_ecran\_matinter\_%' OR p.proname LIKE 'cloud\_ecran\_techinter\_%' OR p.proname = 'cloud_ecran_technicien')),
        'fonctions retirées';
    ASSERT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'compte_distant_role_check'), 'rôles d''avant rendus';
    ASSERT pg_get_functiondef('cloud_ecran_compte_creer(text, text, text, text, text, text, text, text)'::regprocedure) NOT LIKE '%technicien%', 'création de compte d''avant';
    ASSERT to_regclass('public.materiel_parc') IS NOT NULL, 'parc (105) intact';
END $$;
\ir ../106_materiel_interventions.sql
\ir ../106_materiel_interventions.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matinter\_%') = 13, 'aller rejoué';
    ASSERT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_distant_role'), 'rôle technicien rendu';
END $$;
\echo 'Tests 106 : tous réussis (transaction annulée)'
ROLLBACK;
