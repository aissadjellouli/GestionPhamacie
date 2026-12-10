-- =====================================================================
-- Tests du script 110 (version légère, socle) et de son retour, en transaction ANNULÉE, sur une base où les scripts centraux jusqu'au 110
-- sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/110_version_legere_socle_tests.sql
-- Droits ; création (refus de forme, doublon d'agrément, code exigé) ; compte du titulaire (consulter seulement) ; garde-fous (code
-- d'activation, certificat, code de rattachement, 2e compte, type figé) ; interrupteurs à deux niveaux et état de l'officine ; fiche
-- (éditeur seul, anciennes valeurs au journal) ; agrément d'une officine équipée ; écrans du titulaire (son officine seulement) ;
-- résiliation ; retour refusé puis retour et aller deux fois.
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
-- Vrai si l'instruction est refusée (droit insuffisant, code 42501)
CREATE FUNCTION pg_temp.refuse(p_sql text) RETURNS boolean LANGUAGE plpgsql AS $$
BEGIN
    EXECUTE p_sql;
    RETURN false;
EXCEPTION WHEN insufficient_privilege THEN
    RETURN true;
END $$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e110', 'Éditeur 110', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e110@exemple.invalid', 'tests 110');
    PERFORM cloud_compte_distant_creer('titulaire.autre110', 'Autre titulaire 110', 'titulaire', '$2a$12$' || repeat('b', 53), NULL, 'x110@exemple.invalid', 'tests 110');
END $$;
SELECT pg_temp.session('editeur.e110', repeat('e1', 32));
SELECT pg_temp.session('titulaire.autre110', repeat('a1', 32));
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000110', 'Officine équipée 110');

DO $$
DECLARE ee text := repeat('e1', 32); ea text := repeat('a1', 32); et text := repeat('b2', 32); s text; x record; fn text;
        w text; c int; c_autre int; off uuid; cpt uuid; eq uuid := 'aaaaaaaa-0000-0000-0000-000000000110'; mdp text := '$2a$12$' || repeat('m', 53);
BEGIN
    SELECT r.wilaya_code, r.id INTO w, c FROM ref_commune r ORDER BY r.id LIMIT 1;
    SELECT r.id INTO c_autre FROM ref_commune r WHERE r.wilaya_code <> w ORDER BY r.id LIMIT 1;
    ASSERT w IS NOT NULL AND c_autre IS NOT NULL, 'référentiel des communes chargé';

    -- ---- Droits ----
    FOR fn IN SELECT p.oid::regprocedure::text FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_legere\_%' LOOP
        ASSERT NOT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'interne : ' || fn;
    END LOOP;
    FOR fn IN SELECT p.oid::regprocedure::text FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
              AND (p.proname LIKE 'cloud\_ecran\_legere\_%' OR p.proname LIKE 'cloud\_ecran\_titulaire\_legere%'
                   OR p.proname IN ('cloud_ecran_officine_agrement', 'cloud_ecran_officines_types')) LOOP
        ASSERT has_function_privilege('pharma_cloud_ecrans', fn, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', fn, 'EXECUTE')
               AND NOT has_function_privilege('public', fn, 'EXECUTE'), 'écrans seulement : ' || fn;
    END LOOP;
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'officine_legere', 'SELECT') AND NOT has_table_privilege('pharma_cloud_api', 'legere_service', 'SELECT'),
        'aucun droit direct sur les tables';
    ASSERT (SELECT count(*) FROM legere_service WHERE NOT ouvert) = 7, 'sept services, fermés par défaut';
    ASSERT (SELECT type FROM officine WHERE id = eq) = 'equipee', 'type par défaut : équipée';

    -- ---- Création : refus avant le code ----
    ASSERT (SELECT statut FROM cloud_ecran_legere_creer(ee, NULL, 'abc', 'AG-110', true, 'Pharmacie Légère 110', '1 rue des Essais', '0550000110', w, c,
            'titulaire.l110', 'Titulaire Légère', NULL, 'l110@exemple.invalid', mdp)) = 'motif', 'motif exigé';
    ASSERT (SELECT statut FROM cloud_ecran_legere_creer(ee, NULL, 'vérifié par appel', 'A', true, 'Pharmacie Légère 110', '1 rue des Essais', '0550000110', w, c,
            'titulaire.l110', 'Titulaire Légère', NULL, 'l110@exemple.invalid', mdp)) = 'agrement', 'agrément trop court';
    ASSERT (SELECT statut FROM cloud_ecran_legere_creer(ee, NULL, 'vérifié par appel', 'AG-110', false, 'Pharmacie Légère 110', '1 rue des Essais', '0550000110', w, c,
            'titulaire.l110', 'Titulaire Légère', NULL, 'l110@exemple.invalid', mdp)) = 'rappel', 'rappel au numéro officiel exigé';
    ASSERT (SELECT statut FROM cloud_ecran_legere_creer(ee, NULL, 'vérifié par appel', 'AG-110', true, 'Pharmacie Légère 110', '1 rue des Essais', '0550000110', w, c_autre,
            'titulaire.l110', 'Titulaire Légère', NULL, 'l110@exemple.invalid', mdp)) = 'commune', 'commune d''une autre wilaya';
    ASSERT (SELECT statut FROM cloud_ecran_legere_creer(ee, NULL, 'vérifié par appel', 'AG-110', true, 'Pharmacie Légère 110', '1 rue des Essais', '12', w, c,
            'titulaire.l110', 'Titulaire Légère', NULL, 'l110@exemple.invalid', mdp)) = 'telephone', 'téléphone de l''officine';
    ASSERT (SELECT statut FROM cloud_ecran_legere_creer(ee, NULL, 'vérifié par appel', 'AG-110', true, 'Pharmacie Légère 110', '1 rue des Essais', '0550000110', w, c,
            'titulaire.l110', 'Titulaire Légère', '0550000111', NULL, mdp)) = 'email', 'courriel du titulaire exigé';
    ASSERT (SELECT statut FROM cloud_ecran_legere_creer(ee, NULL, 'vérifié par appel', 'AG-110', true, 'Pharmacie Légère 110', '1 rue des Essais', '0550000110', w, c,
            'titulaire.autre110', 'Titulaire Légère', NULL, 'l110@exemple.invalid', mdp)) = 'existe', 'identifiant déjà pris';
    ASSERT (SELECT statut FROM cloud_ecran_legere_creer(ee, NULL, 'vérifié par appel', 'AG-110', true, 'Pharmacie Légère 110', '1 rue des Essais', '0550000110', w, c,
            'titulaire.l110', 'Titulaire Légère', NULL, 'l110@exemple.invalid', mdp)) = 'aucun', 'code exigé';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_legere_creer(%L, NULL, ''vérifié par appel'', ''AG-110'', true, ''P'', ''1 rue des Essais'', ''0550000110'', %L, %s, ''t.x110'', ''T'', NULL, ''t@exemple.invalid'', %L)',
            ea, w, c, mdp)), 'un titulaire ne crée pas d''officine légère';
    ASSERT NOT EXISTS (SELECT 1 FROM officine WHERE type = 'legere' AND libelle = 'Pharmacie Légère 110'), 'rien de créé';

    -- ---- Création ----
    s := pg_temp.code_action(ee);
    SELECT * INTO x FROM cloud_ecran_legere_creer(ee, s, 'vérifié par appel', ' AG-110 ', true, 'Pharmacie Légère 110', '1 rue des Essais', '0550 000 110', w, c,
            'Titulaire.L110', 'Titulaire Légère', NULL, 'l110@exemple.invalid', mdp);
    ASSERT x.statut = 'ok' AND x.officine IS NOT NULL AND x.compte IS NOT NULL, 'officine légère créée';
    off := x.officine; cpt := x.compte;
    ASSERT (SELECT (type, agrement_numero, libelle) = ('legere'::text, 'AG-110'::text, 'Pharmacie Légère 110'::text) FROM officine WHERE id = off), 'officine : type, agrément';
    ASSERT (SELECT (telephone, etat, rappel_fait) = ('0550000110'::text, 'active'::text, true) FROM officine_legere WHERE officine_id = off), 'fiche et état';
    ASSERT (SELECT (role, identifiant, mot_de_passe_provisoire) = ('titulaire'::text, 'titulaire.l110'::text, true) FROM compte_distant WHERE id = cpt), 'compte titulaire provisoire';
    ASSERT (SELECT droits FROM compte_officine WHERE compte_id = cpt AND officine_id = off) = ARRAY['consulter'], 'droit consulter seulement';
    ASSERT (SELECT count(*) FROM legere_service_officine WHERE officine_id = off AND NOT ouvert) = 7, 'interrupteurs de l''officine fermés';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE officine_id = off AND evenement = 'legere_creee'), 'journal de sécurité';
    ASSERT (SELECT statut FROM cloud_ecran_legere_creer(ee, NULL, 'vérifié par appel', 'ag-110', true, 'Autre 110', '2 rue des Essais', '0550000112', w, c,
            'titulaire.n110', 'Titulaire N', NULL, 'n110@exemple.invalid', mdp)) = 'agrement_pris', 'doublon d''agrément (casse)';
    ASSERT (SELECT statut FROM cloud_ecran_legere_creer(ee, NULL, 'vérifié par appel', 'AG -110', true, 'Autre 110', '2 rue des Essais', '0550000112', w, c,
            'titulaire.n110', 'Titulaire N', NULL, 'n110@exemple.invalid', mdp)) = 'agrement_pris', 'doublon d''agrément (espaces)';

    -- ---- Garde-fous ----
    ASSERT pg_temp.refuse(format('INSERT INTO code_activation (empreinte_code, officine_id, serveur, expire_le) VALUES (%L, %L, ''principal'', now() + interval ''1 day'')',
            repeat('d', 64), off)), 'jamais de code d''activation';
    ASSERT pg_temp.refuse(format('INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance) VALUES (%L, %L, ''principal'', ''1'', now() + interval ''1 year'')',
            repeat('e', 64), off)), 'jamais de certificat';
    ASSERT pg_temp.refuse(format('INSERT INTO code_rattachement (empreinte_code, compte_id, officine_id, expire_le, cree_par) VALUES (%L, %L, %L, now() + interval ''1 day'', ''tests'')',
            repeat('f', 64), (SELECT id FROM compte_distant WHERE identifiant = 'titulaire.autre110'), off)), 'jamais de code de rattachement';
    ASSERT pg_temp.refuse(format('INSERT INTO compte_officine (compte_id, officine_id, accorde_par) VALUES (%L, %L, ''tests'')',
            (SELECT id FROM compte_distant WHERE identifiant = 'titulaire.autre110'), off)), 'un seul compte';
    ASSERT pg_temp.refuse(format('UPDATE officine SET type = ''equipee'' WHERE id = %L', off)), 'type figé (légère)';
    ASSERT pg_temp.refuse(format('UPDATE officine SET type = ''legere'' WHERE id = %L', eq)), 'type figé (équipée)';
    ASSERT NOT pg_temp.refuse(format('INSERT INTO code_activation (empreinte_code, officine_id, serveur, expire_le) VALUES (%L, %L, ''principal'', now() + interval ''1 day'')',
            repeat('9', 64), eq)), 'officine équipée : code d''activation inchangé';

    -- ---- Interrupteurs à deux niveaux ----
    ASSERT NOT cloud_legere_service_ouvert(off, 'reseaux'), 'fermé par défaut';
    ASSERT (SELECT statut FROM cloud_ecran_legere_service_regler(ee, NULL, NULL, 'inconnu', true, 'ouverture test')) = 'service', 'service inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_legere_service_regler(ee, NULL, NULL, 'reseaux', false, 'ouverture test')) = 'inchange', 'déjà fermé';
    ASSERT (SELECT statut FROM cloud_ecran_legere_service_regler(ee, NULL, NULL, 'reseaux', true, 'test')) = 'motif', 'motif exigé';
    ASSERT (SELECT statut FROM cloud_ecran_legere_service_regler(ee, NULL, NULL, 'reseaux', true, 'ouverture test')) = 'aucun', 'code exigé';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_legere_service_regler(%L, NULL, NULL, ''reseaux'', true, ''ouverture test'')', ea)), 'titulaire : refusé';
    s := pg_temp.code_action(ee);
    ASSERT (SELECT statut FROM cloud_ecran_legere_service_regler(ee, s, NULL, 'reseaux', true, 'ouverture test')) = 'ok', 'général ouvert';
    ASSERT NOT cloud_legere_service_ouvert(off, 'reseaux'), 'général seul : fermé';
    s := pg_temp.code_action(ee);
    ASSERT (SELECT statut FROM cloud_ecran_legere_service_regler(ee, s, off, 'reseaux', true, 'ouverture test')) = 'ok', 'officine ouverte';
    ASSERT cloud_legere_service_ouvert(off, 'reseaux'), 'les deux ouverts : ouvert';
    ASSERT NOT cloud_legere_service_ouvert(off, 'echanges'), 'autre service fermé';
    ASSERT NOT cloud_legere_service_ouvert(eq, 'reseaux'), 'officine équipée : jamais';
    s := pg_temp.code_action(ee);
    ASSERT (SELECT statut FROM cloud_ecran_legere_service_regler(ee, s, NULL, 'reseaux', false, 'fermeture test')) = 'ok', 'général fermé';
    ASSERT NOT cloud_legere_service_ouvert(off, 'reseaux'), 'officine seule : fermé';
    s := pg_temp.code_action(ee);
    PERFORM cloud_ecran_legere_service_regler(ee, s, NULL, 'reseaux', true, 'réouverture test');
    SELECT * INTO x FROM cloud_ecran_legere_services(ee, off) WHERE service = 'reseaux';
    ASSERT x.ouvert_general AND x.ouvert_officine AND x.change_par = 'Éditeur 110', 'lecture des interrupteurs';
    ASSERT (SELECT count(*) FROM cloud_ecran_legere_services(ee, NULL)) = 7, 'interrupteurs généraux';
    ASSERT (SELECT count(*) FROM cloud_ecran_legere_services(ee, eq)) = 0, 'officine équipée : aucun interrupteur';

    -- ---- État de l'officine ----
    ASSERT (SELECT statut FROM cloud_ecran_legere_etat(ee, NULL, off, 'active', 'rien à changer')) = 'inchange', 'déjà active';
    ASSERT (SELECT statut FROM cloud_ecran_legere_etat(ee, NULL, off, 'fermee', 'état inconnu')) = 'etat', 'état inconnu';
    s := pg_temp.code_action(ee);
    ASSERT (SELECT statut FROM cloud_ecran_legere_etat(ee, s, off, 'suspendue', 'suspension pour essai')) = 'ok', 'suspendue';
    ASSERT NOT cloud_legere_service_ouvert(off, 'reseaux'), 'officine suspendue : fermé';
    s := pg_temp.code_action(ee);
    ASSERT (SELECT statut FROM cloud_ecran_legere_etat(ee, s, off, 'active', 'reprise après essai')) = 'ok', 'réactivée';
    ASSERT cloud_legere_service_ouvert(off, 'reseaux'), 'réactivée : ouvert';

    -- ---- Fiche (éditeur seul) ----
    ASSERT (SELECT statut FROM cloud_ecran_legere_modifier(ee, NULL, off, 'changement adresse', 'Pharmacie Légère 110', '1 rue des Essais', '0550000110', w, c)) = 'inchange', 'rien de changé';
    ASSERT (SELECT statut FROM cloud_ecran_legere_modifier(ee, NULL, gen_random_uuid(), 'changement adresse', 'P', '1 rue des Essais', '0550000110', w, c)) = 'inconnue', 'officine inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_legere_modifier(ee, NULL, eq, 'changement adresse', 'P', '1 rue des Essais', '0550000110', w, c)) = 'inconnue', 'officine équipée : pas de fiche légère';
    s := pg_temp.code_action(ee);
    ASSERT (SELECT statut FROM cloud_ecran_legere_modifier(ee, s, off, 'changement adresse', 'Pharmacie Légère 110 bis', '9 rue Neuve', '0550000119', w, c)) = 'ok', 'fiche modifiée';
    ASSERT (SELECT (adresse, libelle) = ('9 rue Neuve'::text, 'Pharmacie Légère 110 bis'::text) FROM officine_legere l JOIN officine o ON o.id = l.officine_id WHERE l.officine_id = off), 'fiche et libellé';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE officine_id = off AND evenement = 'legere_fiche' AND detail LIKE '%avant : Pharmacie Légère 110 | 1 rue des Essais%'), 'anciennes valeurs au journal';
    SELECT * INTO x FROM cloud_ecran_legere_fiche(ee, off);
    ASSERT x.titulaire_identifiant = 'titulaire.l110' AND x.verifie_par = 'Éditeur 110' AND x.agrement = 'AG-110', 'fiche lue par l''éditeur';
    ASSERT EXISTS (SELECT 1 FROM cloud_ecran_legere_liste(ee, 'ag-110', NULL, NULL, 1, 20) l WHERE l.id = off AND l.services_ouverts = 1 AND l.titulaire = 'titulaire.l110'), 'liste filtrée';
    ASSERT EXISTS (SELECT 1 FROM cloud_ecran_legere_destinataires(ee, off) d WHERE d.email = 'l110@exemple.invalid'), 'destinataire';

    -- ---- Agrément d'une officine équipée ----
    ASSERT (SELECT statut FROM cloud_ecran_officine_agrement(ee, NULL, eq, 'ag-110', 'saisie de l''agrément')) = 'agrement_pris', 'doublon avec une légère';
    s := pg_temp.code_action(ee);
    ASSERT (SELECT statut FROM cloud_ecran_officine_agrement(ee, s, eq, 'EQ-110', 'saisie de l''agrément')) = 'ok', 'agrément d''une équipée';
    ASSERT (SELECT statut FROM cloud_ecran_officine_agrement(ee, NULL, eq, 'EQ-110', 'saisie de l''agrément')) = 'inchange', 'inchangé';

    -- ---- Titulaire : son officine seulement ----
    PERFORM pg_temp.session('titulaire.l110', et);
    ASSERT (SELECT nom FROM cloud_ecran_titulaire_legere(et, off)) = 'Pharmacie Légère 110 bis', 'le titulaire lit sa fiche';
    ASSERT (SELECT etat FROM cloud_ecran_titulaire_legere_services(et, off) WHERE service = 'reseaux') = 'ouvert', 'service ouvert';
    ASSERT (SELECT etat FROM cloud_ecran_titulaire_legere_services(et, off) WHERE service = 'echanges') = 'a_venir', 'service à venir';
    s := pg_temp.code_action(ee);
    PERFORM cloud_ecran_legere_service_regler(ee, s, NULL, 'echanges', true, 'ouverture test');
    ASSERT (SELECT etat FROM cloud_ecran_titulaire_legere_services(et, off) WHERE service = 'echanges') = 'suspendu', 'ouvert en général, fermé pour l''officine';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere(ea, off)), 'un autre titulaire ne lit rien';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere_services(ea, off)), 'ni ses services';
    ASSERT (SELECT type FROM cloud_ecran_officines_types(et, ARRAY[off, eq])) = 'legere' AND (SELECT count(*) FROM cloud_ecran_officines_types(et, ARRAY[off, eq])) = 1,
        'types : ses officines seulement';
    ASSERT (SELECT count(*) FROM cloud_ecran_officines_types(ee, ARRAY[off, eq])) = 2, 'types : toutes pour l''éditeur';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_legere_fiche(%L, %L)', et, off)), 'fiche de l''éditeur refusée au titulaire';
    ASSERT pg_temp.refuse(format('SELECT * FROM cloud_ecran_legere_modifier(%L, NULL, %L, ''changement adresse'', ''P'', ''1 rue des Essais'', ''0550000110'', %L, %s)', et, off, w, c)),
        'le titulaire ne modifie pas sa fiche';

    -- ---- Résiliation ----
    s := pg_temp.code_action(ee);
    ASSERT (SELECT statut FROM cloud_ecran_legere_etat(ee, s, off, 'resiliee', 'résiliation pour essai')) = 'ok', 'résiliée';
    ASSERT (SELECT resiliee_le IS NOT NULL FROM officine WHERE id = off), 'officine résiliée';
    ASSERT (SELECT retire_le IS NOT NULL FROM compte_officine WHERE compte_id = cpt AND officine_id = off), 'compte retiré';
    ASSERT NOT cloud_legere_service_ouvert(off, 'reseaux'), 'résiliée : fermé';
    ASSERT (SELECT statut FROM cloud_ecran_legere_etat(ee, NULL, off, 'active', 'reprise impossible')) = 'resiliee', 'résiliation définitive';
    ASSERT (SELECT statut FROM cloud_ecran_legere_service_regler(ee, NULL, off, 'reseaux', false, 'fermeture test')) = 'resiliee', 'interrupteurs figés';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_titulaire_legere(et, off)), 'le titulaire n''y a plus accès';

    -- ---- Journal : refus et réussites ----
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant j JOIN compte_distant e ON e.id = j.compte_id WHERE e.identifiant = 'editeur.e110' AND j.evenement = 'legere_creee' AND j.resultat = 'refus'),
        'refus journalisé';
    ASSERT (SELECT count(*) FROM journal_securite WHERE officine_id = off AND evenement = 'legere_service') = 1, 'interrupteur de l''officine au journal de sécurité';
    ASSERT (SELECT count(*) FROM journal_securite WHERE officine_id IS NULL AND evenement = 'legere_service' AND detail LIKE '%interrupteur général%') >= 4,
        'interrupteurs généraux au journal de sécurité';
END $$;

-- ---- Retour refusé tant qu'il existe une officine légère (erreur attendue ci-dessous, puis retour au point de sauvegarde) ----
\set ON_ERROR_STOP 0
SAVEPOINT avant_retour_refuse;
\ir ../retour/110_version_legere_socle_retour.sql
ROLLBACK TO SAVEPOINT avant_retour_refuse;
\set ON_ERROR_STOP 1
DO $$ BEGIN
    ASSERT to_regclass('public.officine_legere') IS NOT NULL AND EXISTS (SELECT 1 FROM officine_legere), 'retour refusé : rien de retiré';
    ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'officine' AND column_name = 'type'), 'colonne gardée';
END $$;
-- Données d'essai retirées (dans cette transaction annulée) pour essayer le retour
DELETE FROM legere_service_officine; DELETE FROM officine_legere;
DELETE FROM compte_officine WHERE officine_id IN (SELECT id FROM officine WHERE type = 'legere');
DELETE FROM officine WHERE type = 'legere';

-- Retours dans l'ordre inverse des scripts : ceux des scripts suivants d'abord (116 à 111), puis le 110
SET LOCAL tracodex.retour_114_force = 'oui';
SET LOCAL tracodex.retour_115_force = 'oui';
SET LOCAL tracodex.retour_116_force = 'oui';
\ir ../retour/116_version_legere_mise_a_niveau_retour.sql
\ir ../retour/115_version_legere_passage_retour.sql
\ir ../retour/114_version_legere_demande_modifier_retour.sql
\ir ../retour/113_version_legere_demandes_retour.sql
\ir ../retour/112_version_legere_titulaire_retour.sql
\ir ../retour/111_version_legere_ecrans_retour.sql
\ir ../retour/110_version_legere_socle_retour.sql
\ir ../retour/110_version_legere_socle_retour.sql
DO $$ BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
                       AND (p.proname LIKE 'cloud\_legere\_%' OR p.proname LIKE 'cloud\_ecran\_legere\_%' OR p.proname LIKE 'cloud\_ecran\_titulaire\_legere%'
                            OR p.proname IN ('cloud_ecran_officine_agrement', 'cloud_ecran_officines_types'))), 'fonctions retirées';
    ASSERT to_regclass('public.officine_legere') IS NULL AND to_regclass('public.legere_service') IS NULL, 'tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'officine' AND column_name IN ('type', 'agrement_numero')), 'colonnes retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname LIKE 'trg\_%legere%' OR tgname = 'trg_officine_type_fige'), 'déclencheurs retirés';
END $$;
\ir ../110_version_legere_socle.sql
\ir ../110_version_legere_socle.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM legere_service) = 7, 'aller rejoué';
    ASSERT NOT EXISTS (SELECT 1 FROM officine WHERE type <> 'equipee'), 'officines existantes : équipées';
END $$;
\echo 'Tests 110 : tous réussis (transaction annulée)'
ROLLBACK;
