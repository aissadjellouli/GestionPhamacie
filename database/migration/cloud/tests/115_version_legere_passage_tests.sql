-- =====================================================================
-- Tests du script 115 (passage en douceur vers le logiciel complet) et de son retour, en transaction ANNULÉE, sur une base où les scripts
-- centraux jusqu'au 115 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/115_version_legere_passage_tests.sql
-- Droits ; demande du titulaire (refus : autre officine, éditeur, créneau, message, code, déjà ouverte, 3 sur 30 jours, résiliée) ; message
-- jamais journalisé ; liste et traitement par l'éditeur ; texte d'offre (vide = retiré, inchangé, journal sans le texte) ; retour.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.session(p_identifiant text, p_jeton text) RETURNS void LANGUAGE sql AS $$
    UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant = p_identifiant;
    INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
    SELECT p_jeton, c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = p_identifiant;
$$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e115', 'Éditeur 115', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e115@exemple.invalid', 'tests 115');
END $$;
SELECT pg_temp.session('editeur.e115', repeat('e5', 32));

DO $$
DECLARE ee text := repeat('e5', 32); el text := repeat('15', 32); em text := repeat('16', 32); w text; c int; off1 uuid; off2 uuid; x record; n int;
        d uuid; fn text;
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;

    -- ---- Droits ----
    FOREACH fn IN ARRAY ARRAY['cloud_ecran_titulaire_legere_passage(text,uuid)', 'cloud_ecran_titulaire_legere_passage_demander(text,text,uuid,text,text)',
                              'cloud_ecran_legere_passage_liste(text,text,integer,integer)', 'cloud_ecran_legere_passage_traiter(text,text,uuid,text)',
                              'cloud_ecran_legere_passage_reglage(text)', 'cloud_ecran_legere_passage_offre(text,text,text,text)'] LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'legere_passage_demande', 'SELECT')
           AND NOT has_table_privilege('pharma_cloud_ecrans', 'legere_passage_reglage', 'SELECT'), 'tables : aucun droit direct';

    -- Deux officines légères à deux titulaires
    SELECT y.officine INTO off1 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-115-1', true, 'Pharmacie Légère 115',
        '1 rue des Essais', '0550000115', w, c, 'titulaire.l115', 'Titulaire Légère', NULL, 'legere115@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    SELECT y.officine INTO off2 FROM cloud_ecran_legere_creer(ee, pg_temp.code_action(ee), 'vérifié par appel', 'AG-L-115-2', true, 'Pharmacie Légère 115 bis',
        '2 rue des Essais', '0550000116', w, c, 'titulaire.m115', 'Titulaire Légère bis', NULL, 'legere115b@exemple.invalid', '$2a$12$' || repeat('m', 53)) y;
    ASSERT off1 IS NOT NULL AND off2 IS NOT NULL, 'officines légères créées';
    PERFORM pg_temp.session('titulaire.l115', el);
    PERFORM pg_temp.session('titulaire.m115', em);

    -- ---- Lecture du titulaire : une ligne, sans offre ni demande ; rien pour l'officine d'un autre ----
    SELECT count(*) INTO n FROM cloud_ecran_titulaire_legere_passage(el, off1);
    ASSERT n = 1, 'une ligne pour son officine : ' || n;
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_passage(el, off1);
    ASSERT x.texte_offre IS NULL AND x.demandee_le IS NULL, 'ni offre ni demande au départ';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_passage(el, off2)), 'officine d''un autre : rien';

    -- ---- Refus de la demande ----
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, pg_temp.code_action(el), off2, 'matin', NULL) = 'refuse', 'officine d''un autre';
    BEGIN
        PERFORM cloud_ecran_titulaire_legere_passage_demander(ee, pg_temp.code_action(ee), off1, 'matin', NULL);
        RAISE EXCEPTION 'éditeur accepté comme titulaire';
    EXCEPTION WHEN insufficient_privilege OR invalid_authorization_specification THEN NULL;
    END;
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, pg_temp.code_action(el), off1, 'soir', NULL) = 'creneau', 'créneau hors liste';
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, pg_temp.code_action(el), off1, 'matin', repeat('x', 301)) = 'message', 'message trop long';
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, pg_temp.code_action(el), off1, 'matin', 'a' || chr(7) || 'b') = 'message', 'caractère de contrôle';
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, repeat('f', 64), off1, 'matin', NULL) <> 'ok', 'code faux';
    ASSERT NOT EXISTS (SELECT 1 FROM legere_passage_demande), 'aucun refus n''écrit de demande';

    -- ---- Demande acceptée ; message jamais au journal ----
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, pg_temp.code_action(el), off1, 'apres_midi', '  Appelez-moi après 15 h, secret-115  ') = 'ok', 'demande';
    SELECT * INTO x FROM legere_passage_demande WHERE officine_id = off1;
    ASSERT x.etat = 'ouverte' AND x.creneau = 'apres_midi' AND x.message = 'Appelez-moi après 15 h, secret-115', 'demande enregistrée, message nettoyé';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.detail LIKE '%secret-115%')
           AND NOT EXISTS (SELECT 1 FROM journal_acces_distant j WHERE j.objet LIKE '%secret-115%'), 'message jamais au journal';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.detail LIKE '%demande de démonstration du logiciel complet par le titulaire (créneau : apres_midi ; avec message)%'),
        'demande journalisée';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_passage(el, off1);
    ASSERT x.demandee_le IS NOT NULL AND x.creneau = 'apres_midi', 'demande ouverte visible du titulaire';
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, pg_temp.code_action(el), off1, 'matin', NULL) = 'deja', 'une seule ouverte';

    -- ---- Éditeur : liste, traitement ----
    SELECT count(*) INTO n FROM cloud_ecran_legere_passage_liste(ee, 'ouverte', 1, 20);
    ASSERT n = 1, 'liste des ouvertes : ' || n;
    SELECT * INTO x FROM cloud_ecran_legere_passage_liste(ee, NULL, 1, 20);
    ASSERT x.officine = 'Pharmacie Légère 115' AND x.wilaya_code = w AND x.wilaya IS NOT NULL AND x.telephone = '0550000115' AND x.total = 1, 'ligne de la liste';
    d := x.id;
    SELECT * INTO x FROM cloud_ecran_legere_passage_reglage(ee);
    ASSERT x.ouvertes = 1, 'une demande ouverte comptée';
    ASSERT cloud_ecran_legere_passage_traiter(ee, pg_temp.code_action(ee), d, '') = 'motif', 'motif exigé';
    ASSERT cloud_ecran_legere_passage_traiter(ee, pg_temp.code_action(ee), gen_random_uuid(), 'appelé') = 'inconnue', 'demande inconnue';
    ASSERT cloud_ecran_legere_passage_traiter(ee, repeat('f', 64), d, 'appelé') <> 'ok', 'code faux';
    ASSERT cloud_ecran_legere_passage_traiter(ee, pg_temp.code_action(ee), d, 'démonstration fixée au 15') = 'ok', 'traitée';
    ASSERT cloud_ecran_legere_passage_traiter(ee, pg_temp.code_action(ee), d, 'encore') = 'deja_traitee', 'déjà traitée';
    SELECT * INTO x FROM cloud_ecran_legere_passage_liste(ee, 'traitee', 1, 20);
    ASSERT x.etat = 'traitee' AND x.traitee_par = 'editeur.e115' AND x.motif = 'démonstration fixée au 15', 'traitement visible';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_passage(el, off1);
    ASSERT x.demandee_le IS NULL, 'plus de demande ouverte pour le titulaire';

    -- ---- 3 demandes sur 30 jours au plus ----
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, pg_temp.code_action(el), off1, 'matin', NULL) = 'ok', '2e demande';
    UPDATE legere_passage_demande SET etat = 'traitee' WHERE officine_id = off1;
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, pg_temp.code_action(el), off1, 'indifferent', NULL) = 'ok', '3e demande';
    UPDATE legere_passage_demande SET etat = 'traitee' WHERE officine_id = off1;
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, pg_temp.code_action(el), off1, 'matin', NULL) = 'trop', '4e en 30 jours : refus';
    UPDATE legere_passage_demande SET demandee_le = now() - interval '31 days' WHERE officine_id = off1;
    ASSERT cloud_ecran_titulaire_legere_passage_demander(el, pg_temp.code_action(el), off1, 'matin', NULL) = 'ok', 'après 30 jours : de nouveau';

    -- ---- Officine résiliée : refus ----
    ASSERT (SELECT y FROM cloud_ecran_legere_etat(ee, pg_temp.code_action(ee), off2, 'resiliee', 'fin d''essai') y) = 'ok', 'officine 2 résiliée';
    ASSERT cloud_ecran_titulaire_legere_passage_demander(em, pg_temp.code_action(em), off2, 'matin', NULL) IN ('resiliee', 'refuse'), 'résiliée : refus';
    ASSERT NOT EXISTS (SELECT 1 FROM legere_passage_demande WHERE officine_id = off2), 'rien écrit pour la résiliée';

    -- ---- Texte d'offre ----
    ASSERT cloud_ecran_legere_passage_offre(ee, pg_temp.code_action(ee), 'Reprise offerte', '') = 'motif', 'motif exigé';
    ASSERT cloud_ecran_legere_passage_offre(ee, pg_temp.code_action(ee), repeat('o', 301), 'trop long') = 'texte', 'texte trop long';
    ASSERT cloud_ecran_legere_passage_offre(ee, pg_temp.code_action(ee), '', 'rien') = 'inchange', 'vide sur vide : inchangé';
    ASSERT cloud_ecran_legere_passage_offre(ee, pg_temp.code_action(ee), '  Reprise des données offerte-115  ', 'offre du trimestre') = 'ok', 'offre réglée';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_passage(el, off1);
    ASSERT x.texte_offre = 'Reprise des données offerte-115', 'offre visible du titulaire';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.detail LIKE '%offerte-115%'), 'texte jamais au journal';
    ASSERT EXISTS (SELECT 1 FROM journal_securite j WHERE j.detail LIKE '%texte d''offre de passage réglé (31 caractères) ; motif : offre du trimestre%'), 'offre journalisée';
    ASSERT cloud_ecran_legere_passage_offre(ee, pg_temp.code_action(ee), 'Reprise des données offerte-115', 'même') = 'inchange', 'même texte : inchangé';
    ASSERT cloud_ecran_legere_passage_offre(ee, pg_temp.code_action(ee), '', 'fin de l''offre') = 'ok', 'offre retirée';
    SELECT * INTO x FROM cloud_ecran_titulaire_legere_passage(el, off1);
    ASSERT x.texte_offre IS NULL, 'offre retirée pour le titulaire';
    ASSERT cloud_ecran_legere_passage_offre(ee, pg_temp.code_action(ee), 'De nouveau-115', 'reprise') = 'ok', 'offre remise (pour le retour)';
END $$;

-- ---- Retour refusé tant qu'il existe des demandes (erreur attendue ci-dessous) ----
\set ON_ERROR_STOP 0
SAVEPOINT avant_retour_refuse;
\ir ../retour/115_version_legere_passage_retour.sql
ROLLBACK TO SAVEPOINT avant_retour_refuse;
\set ON_ERROR_STOP 1
DO $$ BEGIN
    ASSERT to_regclass('public.legere_passage_demande') IS NOT NULL, 'retour refusé : rien de retiré';
END $$;
SET LOCAL tracodex.retour_115_force = 'oui';
\ir ../retour/115_version_legere_passage_retour.sql
\ir ../retour/115_version_legere_passage_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.legere_passage_demande') IS NULL AND to_regclass('public.legere_passage_reglage') IS NULL
           AND to_regprocedure('public.cloud_ecran_legere_passage_offre(text,text,text,text)') IS NULL, 'retour : tout retiré';
END $$;
\ir ../115_version_legere_passage.sql
\ir ../115_version_legere_passage.sql
DO $$ BEGIN
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_titulaire_legere_passage_demander(text,text,uuid,text,text)', 'EXECUTE')
           AND (SELECT count(*) FROM legere_passage_reglage) = 1, 'aller rejoué deux fois, droits et réglage remis';
END $$;

\echo 'Tests 115 : tous réussis'
ROLLBACK;
