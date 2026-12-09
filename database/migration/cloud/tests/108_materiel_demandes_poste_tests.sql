-- =====================================================================
-- Tests du script 108 (service matériel, lot 5 : écran « Matériel et service » du poste) et de son retour, en transaction ANNULÉE, sur une
-- base où les scripts centraux jusqu'au 108 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/108_materiel_demandes_poste_tests.sql
-- Droits (poste à l'API des postes, écrans aux écrans, internes à personne, tables fermées), certificat exigé et cloisonnement par officine,
-- offre (articles essayés d'un fournisseur actif, formules complètes, prix de vente seulement), parc et suivi (jamais un devis brouillon),
-- demande de devis (contrôles, limite de 3, numéro DM-AAAA-NNNN, libellés et prix copiés), panne signalée (intervention ouverte d'origine
-- « officine », limite de 5), écrans de l'éditeur (alerte, liste, lignes, devis créé avec les formules dépliées, classement sans suite, code
-- exigé), retour puis aller de nouveau.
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
    PERFORM cloud_compte_distant_creer('editeur.e108', 'Éditeur Demandes', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e108@exemple.invalid', 'tests 108');
    PERFORM cloud_compte_distant_creer('titulaire.t108', 'Titulaire 108', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't108@exemple.invalid', 'tests 108');
END $$;
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.e108', 'titulaire.t108');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT j, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES (repeat('a8', 32), 'editeur.e108'), (repeat('b8', 32), 'titulaire.t108')) v(j, i) JOIN compte_distant c ON c.identifiant = v.i;
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000108', 'Essai 108 A'), ('bbbbbbbb-0000-0000-0000-000000000108', 'Essai 108 B');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '8', 'aaaaaaaa-0000-0000-0000-000000000108', 'principal', '1081', now() + interval '1 year'),
       (repeat('b', 63) || '8', 'bbbbbbbb-0000-0000-0000-000000000108', 'principal', '1082', now() + interval '1 year');
INSERT INTO materiel_fournisseur (raison_sociale, mode_vente, statut) VALUES ('Fournisseur Actif 108', 'revente', 'actif'), ('Fournisseur Arrêté 108', 'revente', 'arrete');
-- Articles : PC et onduleur essayés (fournisseur actif), imprimante non essayée, douchette d'un fournisseur arrêté, afficheur inactif
INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois, essaye_le, actif)
SELECT t.ty, 'Marque108', t.mo, f.id, t.prix, 'montant', 200, 12, t.essai, t.actif
FROM (VALUES ('ordinateur', 'PC-108', 'Fournisseur Actif 108', 1000, current_date - 10, true),
             ('onduleur', 'OND-108', 'Fournisseur Actif 108', 300, current_date - 10, true),
             ('imprimante_ticket', 'IMP-108', 'Fournisseur Actif 108', 400, NULL::date, true),
             ('scanner_douchette', 'DOU-108', 'Fournisseur Arrêté 108', 100, current_date - 10, true),
             ('afficheur_client', 'AFF-108', 'Fournisseur Actif 108', 100, current_date - 10, false)) t(ty, mo, fo, prix, essai, actif)
JOIN materiel_fournisseur f ON f.raison_sociale = t.fo;
-- Formules : complète (2 PC + 1 onduleur), avec un article non essayé, inactive
INSERT INTO materiel_formule (type_formule, libelle, active) VALUES ('poste_caisse', 'Caisse complète 108', true), ('poste_gestion', 'Gestion incomplète 108', true),
                                                                    ('serveur', 'Serveur inactif 108', false);
INSERT INTO materiel_formule_ligne (formule_id, article_id, quantite)
SELECT f.id, a.id, t.q FROM (VALUES ('Caisse complète 108', 'PC-108', 2), ('Caisse complète 108', 'OND-108', 1), ('Gestion incomplète 108', 'PC-108', 1),
                                    ('Gestion incomplète 108', 'IMP-108', 1), ('Serveur inactif 108', 'PC-108', 1)) t(fo, mo, q)
JOIN materiel_formule f ON f.libelle = t.fo JOIN materiel_article a ON a.modele = t.mo;
-- Parc : un PC et un onduleur chez A, un PC retiré chez A, un PC chez B
INSERT INTO materiel_parc (officine_id, emplacement, modele_id, article_id, numero_serie, pose_le, etat, retire_le, garant_pharmacien, garantie_pharmacien_mois,
                           fournisseur_id, garantie_fournisseur_mois)
SELECT t.off::uuid, 'Caisse 1', a.modele_id, a.id, t.serie, current_date - 100, t.etat, t.retire, 'fournisseur', 24, a.fournisseur_id, 12
FROM (VALUES ('aaaaaaaa-0000-0000-0000-000000000108', 'PC-108', 'SN-A-PC-108', 'en_service', NULL::date),
             ('aaaaaaaa-0000-0000-0000-000000000108', 'OND-108', 'SN-A-OND-108', 'en_service', NULL::date),
             ('aaaaaaaa-0000-0000-0000-000000000108', 'PC-108', 'SN-A-RET-108', 'retire', current_date - 5),
             ('bbbbbbbb-0000-0000-0000-000000000108', 'PC-108', 'SN-B-PC-108', 'en_service', NULL::date)) t(off, mo, serie, etat, retire)
JOIN materiel_article a ON a.modele = t.mo;
-- Devis de A : un brouillon (jamais montré au poste) et un envoyé
INSERT INTO materiel_commande (numero, officine_id, mode_vente, valide_jusqu_au, etape, envoye_le)
VALUES ('D-2026-9801', 'aaaaaaaa-0000-0000-0000-000000000108', 'revente', current_date + 30, 'brouillon', NULL),
       ('D-2026-9802', 'aaaaaaaa-0000-0000-0000-000000000108', 'revente', current_date + 30, 'envoye', current_date);
INSERT INTO materiel_commande_ligne (commande_id, article_id, fournisseur_id, designation, quantite, prix_achat, marge_type, marge_valeur, garantie_mois)
SELECT c.id, a.id, a.fournisseur_id, 'Marque108 OND-108', 2, 300, 'montant', 200, 12 FROM materiel_commande c, materiel_article a
WHERE c.numero IN ('D-2026-9801', 'D-2026-9802') AND a.modele = 'OND-108';

DO $$
DECLARE ca text := repeat('a', 63) || '8'; cb text := repeat('b', 63) || '8'; e text := repeat('a8', 32); ti text := repeat('b8', 32);
        oa uuid := 'aaaaaaaa-0000-0000-0000-000000000108'; ob uuid := 'bbbbbbbb-0000-0000-0000-000000000108';
        pc bigint; ond bigint; imp bigint; dou bigint; aff bigint; fc bigint; fg bigint; fs bigint; pa bigint; pond bigint; pret bigint; pb bigint;
        brouillon bigint; envoye bigint; x record; s text; fn regprocedure; n bigint; d1 bigint; d2 bigint; cmd bigint;
BEGIN
    SELECT id INTO pc FROM materiel_article WHERE modele = 'PC-108';
    SELECT id INTO ond FROM materiel_article WHERE modele = 'OND-108';
    SELECT id INTO imp FROM materiel_article WHERE modele = 'IMP-108';
    SELECT id INTO dou FROM materiel_article WHERE modele = 'DOU-108';
    SELECT id INTO aff FROM materiel_article WHERE modele = 'AFF-108';
    SELECT id INTO fc FROM materiel_formule WHERE libelle = 'Caisse complète 108';
    SELECT id INTO fg FROM materiel_formule WHERE libelle = 'Gestion incomplète 108';
    SELECT id INTO fs FROM materiel_formule WHERE libelle = 'Serveur inactif 108';
    SELECT id INTO pa FROM materiel_parc WHERE numero_serie = 'SN-A-PC-108';
    SELECT id INTO pond FROM materiel_parc WHERE numero_serie = 'SN-A-OND-108';
    SELECT id INTO pret FROM materiel_parc WHERE numero_serie = 'SN-A-RET-108';
    SELECT id INTO pb FROM materiel_parc WHERE numero_serie = 'SN-B-PC-108';
    SELECT id INTO brouillon FROM materiel_commande WHERE numero = 'D-2026-9801';
    SELECT id INTO envoye FROM materiel_commande WHERE numero = 'D-2026-9802';

    -- ---- Droits ----
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_poste\_materiel\_%') = 7, 'sept fonctions du poste';
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matdemande\_%') = 6, 'six fonctions de l''éditeur';
    FOR fn IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_poste\_materiel\_%' LOOP
        ASSERT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE') AND NOT has_function_privilege('public', fn, 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_etat', fn, 'EXECUTE'), 'API des postes seulement : ' || fn;
        ASSERT (SELECT p.prosecdef AND p.proconfig::text LIKE '%search_path=public, pg_temp%' FROM pg_proc p WHERE p.oid = fn), 'SECURITY DEFINER et search_path : ' || fn;
    END LOOP;
    FOR fn IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_ecran\_matdemande\_%' LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('public', fn, 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;
    FOREACH s IN ARRAY ARRAY['cloud_materiel_article_propose(bigint)', 'cloud_materiel_formule_proposee(bigint)', 'cloud_materiel_formule_prix(bigint)'] LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_ecrans', s, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', s, 'EXECUTE')
               AND NOT has_function_privilege('public', s, 'EXECUTE'), 'interne : ' || s;
    END LOOP;
    FOREACH s IN ARRAY ARRAY['materiel_demande', 'materiel_demande_ligne'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_ecrans', s, 'SELECT, INSERT, UPDATE, DELETE') AND NOT has_table_privilege('pharma_cloud_api', s, 'SELECT, INSERT')
               AND NOT has_table_privilege('public', s, 'SELECT'), 'aucun droit direct : ' || s;
        ASSERT (SELECT relrowsecurity FROM pg_class WHERE oid = ('public.' || s)::regclass), 'sécurité par ligne : ' || s;
    END LOOP;

    -- ---- Certificat exigé ----
    PERFORM set_config('app.officine_id', oa::text, true);
    BEGIN PERFORM cloud_poste_materiel_offre(cb); ASSERT false, 'certificat d''une autre officine refusé'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN PERFORM cloud_poste_materiel_parc(NULL); ASSERT false, 'certificat absent refusé'; EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN PERFORM * FROM cloud_poste_materiel_demander_devis(cb, 1, 'Bonjour', '[]'); ASSERT false, 'écriture avec un autre certificat refusée';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;

    -- ---- Offre : articles essayés d'un fournisseur actif ; formules complètes et actives ; prix de vente ----
    ASSERT (SELECT array_agg(id ORDER BY id) FROM cloud_poste_materiel_offre(ca) WHERE genre = 'article' AND libelle LIKE 'Marque108%')
        = (SELECT array_agg(u.n ORDER BY u.n) FROM unnest(ARRAY[pc, ond]) AS u(n)), 'articles proposés : PC et onduleur (n° triés : l''ordre d''insertion n''est pas garanti)';
    ASSERT (SELECT array_agg(id) FROM cloud_poste_materiel_offre(ca) WHERE genre = 'formule' AND libelle LIKE '%108') = ARRAY[fc], 'seule la formule complète et active';
    SELECT * INTO x FROM cloud_poste_materiel_offre(ca) WHERE genre = 'formule' AND id = fc;
    ASSERT x.prix_vente = 2 * 1200 + 500, 'prix de vente de la formule : ' || x.prix_vente;
    ASSERT x.composition = '1 × Marque108 OND-108 ; 2 × Marque108 PC-108', 'composition triée par type : ' || x.composition;
    ASSERT (SELECT prix_vente FROM cloud_poste_materiel_offre(ca) WHERE genre = 'article' AND id = pc) = 1200, 'prix de vente d''un article';
    ASSERT (SELECT count(*) FROM information_schema.routines r JOIN information_schema.parameters p ON p.specific_name = r.specific_name
            WHERE r.routine_name LIKE 'cloud\_poste\_materiel\_%' AND p.parameter_mode = 'OUT' AND p.parameter_name IN ('prix_achat', 'marge_type', 'marge_valeur', 'fournisseur')) = 0,
        'ni prix d''achat, ni marge, ni fournisseur d''article rendus au poste';

    -- ---- Parc : non retiré, de l'officine seulement ----
    ASSERT (SELECT array_agg(id ORDER BY id) FROM cloud_poste_materiel_parc(ca)) = (SELECT array_agg(u.n ORDER BY u.n) FROM unnest(ARRAY[pa, pond]) AS u(n)), 'parc de A sans le retiré ni celui de B';
    SELECT * INTO x FROM cloud_poste_materiel_parc(ca) WHERE id = pa;
    ASSERT x.fin_garantie = (current_date - 100 + interval '24 months')::date AND x.garant = 'fournisseur' AND x.garant_nom = 'Fournisseur Actif 108'
           AND x.intervention IS NULL AND x.materiel = 'Marque108 PC-108', 'garantie due au pharmacien et garant';

    -- ---- Suivi : devis envoyé, jamais le brouillon ----
    ASSERT (SELECT array_agg(id) FROM cloud_poste_materiel_suivi(ca) WHERE genre = 'devis') = ARRAY[envoye], 'devis envoyé seulement';
    ASSERT (SELECT montant FROM cloud_poste_materiel_suivi(ca) WHERE genre = 'devis') = 1000, 'montant au prix de vente';
    ASSERT (SELECT count(*) FROM cloud_poste_materiel_devis_lignes(ca, brouillon)) = 0, 'lignes d''un brouillon : aucune';
    ASSERT (SELECT total_vente FROM cloud_poste_materiel_devis_lignes(ca, envoye)) = 1000, 'lignes d''un devis envoyé';
    PERFORM set_config('app.officine_id', ob::text, true);
    ASSERT (SELECT count(*) FROM cloud_poste_materiel_devis_lignes(cb, envoye)) = 0, 'B ne lit pas le devis de A';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_materiel_suivi(cb)), 'B : rien à suivre';
    PERFORM set_config('app.officine_id', oa::text, true);

    -- ---- Demande de devis : contrôles ----
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 0, 'Bonjour', '[]')) = 'auteur', 'auteur';
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, NULL, '{"a": 1}')) = 'lignes', 'pas un tableau';
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, NULL, (SELECT jsonb_agg(jsonb_build_object('genre', 'article', 'id', g, 'quantite', 1)) FROM generate_series(1, 21) g))) = 'lignes', 'plus de 20 lignes';
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, NULL, '[{"genre": "autre", "id": 1, "quantite": 1}]')) = 'lignes', 'genre inconnu';
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, NULL, '[{"genre": "article", "id": "1", "quantite": 1}]')) = 'lignes', 'identifiant en texte';
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, NULL, jsonb_build_array(jsonb_build_object('genre', 'article', 'id', pc, 'quantite', 1),
            jsonb_build_object('genre', 'article', 'id', pc, 'quantite', 2)))) = 'lignes', 'ligne en double';
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, NULL, jsonb_build_array(jsonb_build_object('genre', 'article', 'id', pc, 'quantite', 21)))) = 'quantite', 'quantité 21';
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, NULL, jsonb_build_array(jsonb_build_object('genre', 'article', 'id', pc, 'quantite', 0)))) = 'quantite', 'quantité 0';
    FOREACH n IN ARRAY ARRAY[imp, dou, aff] LOOP
        ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, NULL, jsonb_build_array(jsonb_build_object('genre', 'article', 'id', n, 'quantite', 1)))) = 'offre', 'article non proposé ' || n;
    END LOOP;
    FOREACH n IN ARRAY ARRAY[fg, fs] LOOP
        ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, NULL, jsonb_build_array(jsonb_build_object('genre', 'formule', 'id', n, 'quantite', 1)))) = 'offre', 'formule non proposée ' || n;
    END LOOP;
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, 'ab', '[]')) = 'message', 'message trop court';
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, 'Avec <b>balise</b>', '[]')) = 'message', 'balise refusée';
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, '   ', '[]')) = 'vide', 'ni ligne ni message';
    ASSERT NOT EXISTS (SELECT 1 FROM materiel_demande WHERE officine_id = oa), 'aucune demande enregistrée après les refus';
    ASSERT (SELECT count(*) FROM journal_securite WHERE officine_id = oa AND evenement = 'materiel_devis_demande_refusee') >= 1, 'refus journalisé';

    -- ---- Demande de devis acceptée : numéro, libellés et prix copiés ----
    SELECT * INTO x FROM cloud_poste_materiel_demander_devis(ca, 7, '  Deux postes   pour la caisse  ', jsonb_build_array(
        jsonb_build_object('genre', 'formule', 'id', fc, 'quantite', 2), jsonb_build_object('genre', 'article', 'id', ond, 'quantite', 1)));
    ASSERT x.statut = 'ok' AND x.numero ~ ('^DM-' || to_char(current_date, 'YYYY') || '-[0-9]{4,}$'), 'demande enregistrée : ' || x.statut;
    SELECT id INTO d1 FROM materiel_demande WHERE numero = x.numero;
    ASSERT (SELECT message || '|' || demande_par_employe || '|' || statut FROM materiel_demande WHERE id = d1) = 'Deux postes pour la caisse|7|nouvelle', 'message nettoyé, employé, statut';
    ASSERT (SELECT array_agg(libelle || ':' || quantite || ':' || prix_vente ORDER BY genre DESC) FROM cloud_poste_materiel_demande_lignes(ca, d1))
           = ARRAY['Caisse complète 108:2:2900.00', 'Marque108 OND-108:1:500.00'], 'lignes de la demande';
    ASSERT (SELECT montant || '|' || etat || '|' || objet FROM cloud_poste_materiel_suivi(ca) WHERE genre = 'demande' AND id = d1) = '6300.00|nouvelle|2', 'suivi de la demande';
    PERFORM set_config('app.officine_id', ob::text, true);
    ASSERT (SELECT count(*) FROM cloud_poste_materiel_demande_lignes(cb, d1)) = 0, 'B ne lit pas la demande de A';
    PERFORM set_config('app.officine_id', oa::text, true);
    -- Limite : 3 demandes non traitées
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, 'Deuxième demande', '[]')) = 'ok', 'deuxième';
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, 'Troisième demande', '[]')) = 'ok', 'troisième';
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, 'Quatrième demande', '[]')) = 'limite', 'quatrième refusée';

    -- ---- Panne signalée ----
    -- Premier appel de la session SANS matériel (cas du poste) : l'enregistrement du matériel doit être affecté même sans ligne
    -- (constaté le 2026-12-08 en démo : « l'enregistrement x n'est pas encore affecté » quand aucun appel avec matériel ne l'avait précédé)
    ASSERT (SELECT statut FROM cloud_poste_materiel_signaler(ca, 7, NULL, 'panne', 'ab', NULL)) = 'description', 'premier appel sans matériel';
    ASSERT (SELECT statut FROM cloud_poste_materiel_signaler(ca, NULL, pa, 'panne', 'Écran noir', NULL)) = 'auteur', 'auteur';
    ASSERT (SELECT statut FROM cloud_poste_materiel_signaler(ca, 7, pa, 'casse', 'Écran noir', NULL)) = 'nature', 'nature';
    ASSERT (SELECT statut FROM cloud_poste_materiel_signaler(ca, 7, pb, 'panne', 'Écran noir', NULL)) = 'parc', 'matériel de B';
    ASSERT (SELECT statut FROM cloud_poste_materiel_signaler(ca, 7, pret, 'panne', 'Écran noir', NULL)) = 'parc', 'matériel retiré';
    ASSERT (SELECT statut FROM cloud_poste_materiel_signaler(ca, 7, pond, 'remplacement_poste', 'Écran noir', NULL)) = 'parc', 'remplacement : pas un ordinateur';
    ASSERT (SELECT statut FROM cloud_poste_materiel_signaler(ca, 7, NULL, 'remplacement_poste', 'Écran noir', NULL)) = 'parc', 'remplacement sans matériel';
    ASSERT (SELECT statut FROM cloud_poste_materiel_signaler(ca, 7, pa, 'panne', 'ab', NULL)) = 'description', 'description';
    ASSERT (SELECT statut FROM cloud_poste_materiel_signaler(ca, 7, pa, 'panne', 'Écran noir', 'x')) = 'contact', 'contact';
    SELECT * INTO x FROM cloud_poste_materiel_signaler(ca, 7, pa, 'panne', '  Écran noir au démarrage  ', ' M. Kaci 0550000000 ');
    ASSERT x.statut = 'ok' AND x.numero ~ ('^I-' || to_char(current_date, 'YYYY') || '-[0-9]{4,}$'), 'panne enregistrée';
    ASSERT (SELECT statut || '|' || origine || '|' || demande_par_employe || '|' || (technicien_id IS NULL) || '|' || (cree_par IS NULL) || '|' || description || '|' || contact
            FROM materiel_intervention WHERE numero = x.numero) = 'ouverte|officine|7|true|true|Écran noir au démarrage|M. Kaci 0550000000', 'intervention ouverte d''origine officine';
    ASSERT (SELECT detail FROM materiel_intervention_suivi s JOIN materiel_intervention i ON i.id = s.intervention_id WHERE i.numero = x.numero)
           = 'signalée depuis le poste de l''officine, employé n° 7', 'historique';
    ASSERT (SELECT intervention FROM cloud_poste_materiel_parc(ca) WHERE id = pa) = x.numero, 'intervention en cours montrée au parc';
    ASSERT (SELECT etat || '|' || objet || '|' || detail FROM cloud_poste_materiel_suivi(ca) WHERE genre = 'intervention' AND numero = x.numero)
           = 'ouverte|panne|Marque108 PC-108 · n° SN-A-PC-108', 'suivi de l''intervention';
    -- Sans matériel désigné : permis ; limite de 5
    FOR n IN 2..5 LOOP
        ASSERT (SELECT statut FROM cloud_poste_materiel_signaler(ca, 7, NULL, 'reinstallation', 'Logiciel à réinstaller', NULL)) = 'ok', 'signalement ' || n;
    END LOOP;
    ASSERT (SELECT statut FROM cloud_poste_materiel_signaler(ca, 7, NULL, 'panne', 'Sixième panne', NULL)) = 'limite', 'sixième refusée';
    PERFORM set_config('app.officine_id', '', true);

    -- ---- Écrans de l'éditeur ----
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_matdemande_alerte(%L)', ti)), 'titulaire refusé';
    SELECT * INTO x FROM cloud_ecran_matdemande_alerte(e);
    ASSERT x.demandes_nouvelles >= 3 AND x.pannes_a_affecter >= 5, 'alerte';
    ASSERT (SELECT count(*) FROM cloud_ecran_matdemande_liste(e, 'Essai 108 A', 'nouvelle', 1, 20)) = 3, 'liste filtrée';
    ASSERT (SELECT count(*) FROM cloud_ecran_matdemande_pannes(e, 'en_cours', 1, 100) WHERE officine = 'Essai 108 A') = 5, 'pannes signalées';
    ASSERT (SELECT bool_and(proposee) FROM cloud_ecran_matdemande_lignes(e, d1)), 'lignes encore proposées';
    -- Devis : contrôles avant le code
    ASSERT (SELECT statut FROM cloud_ecran_matdemande_devis(e, -1, 'revente', current_date + 30, NULL)) = 'inconnu', 'inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_matdemande_devis(e, d1, 'autre', current_date + 30, NULL)) = 'mode', 'mode';
    ASSERT (SELECT statut FROM cloud_ecran_matdemande_devis(e, d1, 'revente', current_date - 1, NULL)) = 'validite', 'validité';
    SELECT id INTO d2 FROM materiel_demande WHERE officine_id = oa AND message = 'Deuxième demande';
    ASSERT (SELECT statut FROM cloud_ecran_matdemande_devis(e, d2, 'revente', current_date + 30, NULL)) = 'offre', 'demande sans ligne : pas de devis automatique';
    ASSERT (SELECT statut FROM cloud_ecran_matdemande_devis(e, d1, 'revente', current_date + 30, NULL)) <> 'ok', 'code exigé';
    -- Article retiré entre-temps : refusé
    UPDATE materiel_article SET actif = false WHERE id = ond;
    ASSERT (SELECT statut FROM cloud_ecran_matdemande_devis(e, d1, 'revente', current_date + 30, pg_temp.code_action(e))) = 'offre', 'article retiré';
    ASSERT NOT (SELECT bool_and(proposee) FROM cloud_ecran_matdemande_lignes(e, d1)), 'ligne signalée non proposée';
    UPDATE materiel_article SET actif = true WHERE id = ond;
    SELECT * INTO x FROM cloud_ecran_matdemande_devis(e, d1, 'mise_en_relation', current_date + 30, pg_temp.code_action(e));
    ASSERT x.statut = 'ok', 'devis créé : ' || x.statut;
    cmd := x.commande;
    ASSERT (SELECT etape || '|' || mode_vente || '|' || officine_id FROM materiel_commande WHERE id = cmd) = 'brouillon|mise_en_relation|' || oa, 'brouillon de A';
    -- Formule dépliée : 2 × (2 PC + 1 onduleur) + 1 onduleur = 4 PC, 3 onduleurs
    ASSERT (SELECT array_agg(designation || ':' || quantite ORDER BY designation) FROM materiel_commande_ligne WHERE commande_id = cmd)
           = ARRAY['Marque108 OND-108:3', 'Marque108 PC-108:4'], 'formule dépliée et quantités additionnées';
    ASSERT (SELECT statut || '|' || commande_id FROM materiel_demande WHERE id = d1) = 'devis|' || cmd, 'demande reliée au devis';
    ASSERT (SELECT commande FROM cloud_ecran_matdemande_liste(e, NULL, 'devis', 1, 20) WHERE id = d1) = (SELECT numero FROM materiel_commande WHERE id = cmd), 'n° du devis dans la liste';
    ASSERT (SELECT statut FROM cloud_ecran_matdemande_devis(e, d1, 'revente', current_date + 30, pg_temp.code_action(e))) = 'fige', 'déjà traitée';
    PERFORM set_config('app.officine_id', oa::text, true);
    ASSERT (SELECT etat || '|' || detail FROM cloud_poste_materiel_suivi(ca) WHERE genre = 'demande' AND id = d1) = 'devis|' || (SELECT numero FROM materiel_commande WHERE id = cmd),
        'le poste voit le n° du devis';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_poste_materiel_suivi(ca) WHERE genre = 'devis' AND id = cmd), 'le brouillon reste caché au poste';
    PERFORM set_config('app.officine_id', '', true);
    -- Classement sans suite
    ASSERT (SELECT statut FROM cloud_ecran_matdemande_classer(e, d2, 'ab', pg_temp.code_action(e))) = 'motif', 'motif';
    ASSERT (SELECT statut FROM cloud_ecran_matdemande_classer(e, d2, 'Déjà équipée', NULL)) <> 'ok', 'code exigé';
    ASSERT (SELECT statut FROM cloud_ecran_matdemande_classer(e, d2, 'Déjà équipée', pg_temp.code_action(e))) = 'ok', 'classée';
    ASSERT (SELECT statut FROM cloud_ecran_matdemande_classer(e, d2, 'Encore', pg_temp.code_action(e))) = 'fige', 'déjà classée';
    PERFORM set_config('app.officine_id', oa::text, true);
    ASSERT (SELECT etat || '|' || detail FROM cloud_poste_materiel_suivi(ca) WHERE genre = 'demande' AND id = d2) = 'sans_suite|Déjà équipée', 'motif vu au poste';
    -- Une demande traitée libère la limite
    ASSERT (SELECT statut FROM cloud_poste_materiel_demander_devis(ca, 7, 'Nouvelle demande', '[]')) = 'ok', 'limite libérée';
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- Retour puis aller de nouveau ----
\ir ../retour/108_materiel_demandes_poste_retour.sql
\ir ../retour/108_materiel_demandes_poste_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.materiel_demande') IS NULL AND to_regclass('public.materiel_demande_ligne') IS NULL, 'tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
                       AND (p.proname LIKE 'cloud\_poste\_materiel\_%' OR p.proname LIKE 'cloud\_ecran\_matdemande\_%')), 'fonctions retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'materiel_intervention' AND column_name IN ('origine', 'demande_par_employe')),
        'colonnes retirées';
    ASSERT EXISTS (SELECT 1 FROM materiel_intervention WHERE description = 'Écran noir au démarrage'), 'interventions gardées';
END $$;
\ir ../108_materiel_demandes_poste.sql
\ir ../108_materiel_demandes_poste.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_poste\_materiel\_%') = 7, 'aller rejoué';
    ASSERT (SELECT origine FROM materiel_intervention WHERE description = 'Écran noir au démarrage') = 'editeur', 'origine perdue au retour (documenté)';
END $$;
\echo 'Tests 108 : tous réussis (transaction annulée)'
ROLLBACK;
