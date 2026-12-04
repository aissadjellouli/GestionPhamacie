-- =====================================================================
-- Tests du script 084 (Tracodex Qarib, chantier « Diffusion » : adresse officielle, QR des tickets, textes) et de son retour,
-- en transaction ANNULÉE, sur une base où les scripts centraux jusqu'au 084 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/084_vitrine_diffusion_tests.sql
-- Valeurs par défaut (option coupée, adresse vide, textes) ; éditeur seulement (titulaire et jeton inconnu refusés) ; droits (écrans pour
-- l'éditeur, API pour le poste, ni PUBLIC) ; contrôles de forme AVANT le code (adresse, textes, QR sans adresse, inchangé) ; code exigé ;
-- réglage enregistré (barre finale retirée, espaces réduits) et journalisé ; poste : certificat exigé, identifiant public rendu
-- SEULEMENT si l'officine est publiée ; retour arrière puis aller de nouveau.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

CREATE TEMP SEQUENCE t084_n;
CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.sans_code(p_jeton text) RETURNS void LANGUAGE sql AS $$
    UPDATE code_second_facteur k SET annule_le = now() FROM session_distante s
    WHERE s.id = k.session_id AND s.empreinte_jeton = p_jeton AND k.utilise_le IS NULL AND k.annule_le IS NULL;
$$;

DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e841', 'Éditeur 0841', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e841@exemple.invalid', 'tests 084');
    PERFORM cloud_compte_distant_creer('titulaire.t841', 'Titulaire 0841', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't841@exemple.invalid', 'tests 084');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT x.jeton, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES ('editeur.e841', repeat('4e', 32)), ('titulaire.t841', repeat('4b', 32))) x(identifiant, jeton) JOIN compte_distant c ON c.identifiant = x.identifiant;

-- Officine A publiable (même montage que le test 080 : commune 557, accord de la charte exigée, horaires, lot récent) ; officine B sans accord
INSERT INTO officine (id, libelle) VALUES ('00000001-0000-0000-0000-000000000841', 'Essai 0841 A'), ('00000002-0000-0000-0000-000000000841', 'Essai 0841 B');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '4', '00000001-0000-0000-0000-000000000841', 'principal', '8411', now() + interval '1 year'),
       (repeat('b', 63) || '4', '00000002-0000-0000-0000-000000000841', 'principal', '8412', now() + interval '1 year');
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse)
SELECT o.id, 'Pharmacie 0841', '021-00-00-01', '16', 'Bab El Oued', 557, '5 rue des Oliviers' FROM officine o WHERE o.libelle LIKE 'Essai 0841 %';
DO $$
DECLARE a uuid := '00000001-0000-0000-0000-000000000841'; v_v int := (SELECT charte_version_exigee FROM vitrine_reglage); v_e text;
BEGIN
    SELECT empreinte_fr INTO v_e FROM vitrine_charte WHERE version = v_v;
    PERFORM set_config('app.officine_id', a::text, true);
    INSERT INTO vitrine_publication (officine_id, id, sync_epoque, sync_numero, sync_recu_le, nom_public, adresse_publique, telephone_1, feries, accord, charte_version,
                                     charte_empreinte, accord_le, accord_par, modifie_le)
    VALUES (a, 1, 1, nextval('t084_n'), now(), 'Pharmacie Aube 0841', '12 rue de la Paix', '0210000001', 'ferme', true, v_v, v_e, now(), 1, now());
    INSERT INTO vitrine_horaire (officine_id, jour, plage, sync_epoque, sync_numero, sync_recu_le, debut_min, fin_min, modifie_le)
    VALUES (a, 1, 1, 1, nextval('t084_n'), now(), 480, 750, now());
    DELETE FROM officine_epoque WHERE officine_id = a;
    INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES (a, 1, 5, now());
    PERFORM set_config('app.officine_id', '', true);
END $$;

DO $$
DECLARE e text := repeat('4e', 32); t text := repeat('4b', 32); refuse boolean := false; d record; v_ok text := 'https://qarib.exemple.dz';
        ca text := repeat('a', 63) || '4'; cb text := repeat('b', 63) || '4';
BEGIN
    -- Valeurs par défaut : option coupée, adresse vide, textes proposés
    SELECT * INTO d FROM vitrine_diffusion WHERE id = 1;
    ASSERT d.id = 1 AND NOT d.qr_ticket AND d.adresse_officielle IS NULL AND d.texte_fr = 'Pharmacies ouvertes et de garde près de chez vous'
           AND char_length(d.texte_ar) > 3, 'défauts : option coupée, adresse vide, textes proposés';

    -- Éditeur seulement
    BEGIN PERFORM cloud_ecran_vitrine_diffusion(t); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'lecture : le titulaire est refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_diffusion_regler(t, v_ok, false, 'Texte', 'نص طويل', repeat('c', 64)); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'réglage : le titulaire est refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_diffusion(repeat('0', 64)); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'lecture : jeton inconnu refusé'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_diffusion_regler(repeat('0', 64), v_ok, false, 'Texte', 'نص طويل', repeat('c', 64)); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'réglage : jeton inconnu refusé';

    -- Droits
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_diffusion(text)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_diffusion_regler(text, text, boolean, text, text, text)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_api', 'cloud_poste_vitrine_diffusion(text)', 'EXECUTE'), 'écrans pour l''éditeur, API pour le poste';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_vitrine_diffusion(text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_vitrine_diffusion_regler(text, text, boolean, text, text, text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_vitrine_diffusion(text)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_poste_vitrine_diffusion(text)', 'EXECUTE')
           AND NOT has_function_privilege('public', 'cloud_ecran_vitrine_diffusion(text)', 'EXECUTE'), 'ni l''autre rôle ni PUBLIC';
    ASSERT NOT has_table_privilege('pharma_cloud_api', 'vitrine_diffusion', 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', 'vitrine_diffusion', 'SELECT')
           AND NOT has_table_privilege('public', 'vitrine_diffusion', 'SELECT'), 'aucun droit direct sur la table';

    -- Contrôles de forme AVANT le code
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, v_ok, NULL, 'Texte', 'نص طويل', repeat('c', 64))) = 'format', 'option absente';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, 'http://qarib.exemple.dz', false, 'Texte', 'نص طويل', repeat('c', 64))) = 'adresse', 'http refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, 'https://qarib', false, 'Texte', 'نص طويل', repeat('c', 64))) = 'adresse', 'hôte sans point refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, 'https://qarib.exemple.dz/?a=1', false, 'Texte', 'نص طويل', repeat('c', 64))) = 'adresse', 'requête refusée';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, 'https://qarib.exemple.dz/#/x', false, 'Texte', 'نص طويل', repeat('c', 64))) = 'adresse', 'ancre refusée';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, 'https://qa rib.exemple.dz', false, 'Texte', 'نص طويل', repeat('c', 64))) = 'adresse', 'espace refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, 'https://u:p@qarib.exemple.dz', false, 'Texte', 'نص طويل', repeat('c', 64))) = 'adresse', 'identifiants refusés';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, 'https://' || repeat('a', 200) || '.dz', false, 'Texte', 'نص طويل', repeat('c', 64))) = 'adresse', 'adresse trop longue';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, NULL, true, 'Texte', 'نص طويل', repeat('c', 64))) = 'adresse_requise', 'QR des tickets sans adresse refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, v_ok, true, 'ab', 'نص طويل', repeat('c', 64))) = 'texte_fr', 'texte français trop court';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, v_ok, true, 'Texte <b>', 'نص طويل', repeat('c', 64))) = 'texte_fr', 'balise refusée';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, v_ok, true, repeat('x', 81), 'نص طويل', repeat('c', 64))) = 'texte_fr', 'texte français trop long';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, v_ok, true, 'Texte', '', repeat('c', 64))) = 'texte_ar', 'texte arabe vide';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, v_ok, true, 'Texte', repeat('ب', 81), repeat('c', 64))) = 'texte_ar', 'texte arabe trop long';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, NULL, false, d.texte_fr, d.texte_ar, repeat('c', 64))) = 'inchange', 'rien de changé : aucun code consommé';
    ASSERT (SELECT adresse_officielle IS NULL AND NOT qr_ticket FROM vitrine_diffusion), 'rien d''enregistré après les refus de forme';

    -- Code de confirmation
    PERFORM pg_temp.sans_code(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, v_ok, true, 'Texte français', 'نص عربي', repeat('d', 64))) = 'aucun', 'code exigé (aucun code demandé)';
    PERFORM pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, v_ok, true, 'Texte français', 'نص عربي', repeat('f', 64))) = 'faux', 'code faux refusé';
    ASSERT (SELECT adresse_officielle IS NULL AND NOT qr_ticket FROM vitrine_diffusion), 'rien d''enregistré après les refus du code';
    ASSERT (SELECT count(*) FROM journal_acces_distant WHERE evenement = 'vitrine_diffusion' AND resultat = 'refus') >= 12, 'refus notés au journal des accès';

    -- Réglage : barre finale retirée, espaces réduits
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, '  ' || v_ok || '/  ', true, '  Texte   français ', ' نص   عربي ', pg_temp.code_action(e))) = 'ok', 'réglage accepté';
    SELECT * INTO d FROM vitrine_diffusion WHERE id = 1;
    ASSERT d.adresse_officielle = v_ok AND d.qr_ticket AND d.texte_fr = 'Texte français' AND d.texte_ar = 'نص عربي' AND d.modifie_par IS NOT NULL, 'valeurs enregistrées normalisées';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'vitrine_diffusion' AND resultat = 'ok'), 'réglage au journal des accès';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'vitrine_diffusion'), 'réglage au journal de sécurité';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, v_ok, true, 'Texte français', 'نص عربي', repeat('c', 64))) = 'inchange', 'même réglage : inchangé';
    ASSERT (SELECT r.adresse_officielle = v_ok AND r.qr_ticket AND r.modifie_par IS NOT NULL FROM cloud_ecran_vitrine_diffusion(e) r), 'lecture de l''éditeur';
    -- Retirer l'adresse avec l'option active : refusé ; coupler les deux : accepté
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, '', true, 'Texte français', 'نص عربي', repeat('c', 64))) = 'adresse_requise', 'adresse retirée avec l''option active : refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_diffusion_regler(e, '', false, 'Texte français', 'نص عربي', pg_temp.code_action(e))) = 'ok', 'option coupée et adresse retirée : accepté';
    ASSERT (SELECT adresse_officielle IS NULL AND NOT qr_ticket FROM vitrine_diffusion), 'adresse retirée';
    PERFORM cloud_ecran_vitrine_diffusion_regler(e, v_ok || '/qarib', true, 'Texte français', 'نص عربي', pg_temp.code_action(e));
    ASSERT (SELECT adresse_officielle FROM vitrine_diffusion) = v_ok || '/qarib', 'adresse avec un chemin acceptée';
    PERFORM cloud_ecran_vitrine_diffusion_regler(e, v_ok, true, 'Texte français', 'نص عربي', pg_temp.code_action(e));
END $$;

-- ---- Poste : certificat exigé ; identifiant public seulement si l'officine est publiée ----
DO $$
DECLARE a uuid := '00000001-0000-0000-0000-000000000841'; b uuid := '00000002-0000-0000-0000-000000000841'; ca text := repeat('a', 63) || '4'; cb text := repeat('b', 63) || '4';
        r record; refuse boolean := false;
BEGIN
    UPDATE vitrine_reglage SET active = true, conditions_levees = true, active_le = now() WHERE id = 1;
    PERFORM set_config('app.officine_id', a::text, true);
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO r FROM cloud_poste_vitrine_diffusion(ca);
    ASSERT r.adresse_officielle = 'https://qarib.exemple.dz' AND r.qr_ticket AND r.texte_fr = 'Texte français' AND r.texte_ar = 'نص عربي', 'poste : adresse, option et textes';
    ASSERT r.service_ouvert AND r.publiee AND r.id_public ~ '^[a-z2-7]{12}$', 'poste : A publiée, identifiant public de 12 caractères';
    BEGIN PERFORM cloud_poste_vitrine_diffusion(cb); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'certificat d''une autre officine refusé'; refuse := false;
    BEGIN PERFORM cloud_poste_vitrine_diffusion(NULL); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'certificat absent refusé'; refuse := false;
    BEGIN PERFORM 1 FROM vitrine_diffusion; EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'l''API ne lit pas la table directement';
    RESET ROLE;
    PERFORM set_config('app.officine_id', b::text, true);
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO r FROM cloud_poste_vitrine_diffusion(cb);
    RESET ROLE;
    ASSERT r.service_ouvert AND NOT r.publiee AND r.id_public IS NULL AND r.adresse_officielle IS NOT NULL, 'poste : B sans accord, aucun identifiant public rendu';
    -- Interrupteur coupé : jamais d'identifiant public
    UPDATE vitrine_reglage SET active = false, conditions_levees = false WHERE id = 1;
    PERFORM set_config('app.officine_id', a::text, true);
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO r FROM cloud_poste_vitrine_diffusion(ca);
    RESET ROLE;
    ASSERT NOT r.service_ouvert AND NOT r.publiee AND r.id_public IS NULL, 'poste : interrupteur coupé, aucun identifiant public';
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- Rejeu et retour arrière ----
\ir ../084_vitrine_diffusion.sql
DO $$ BEGIN
    ASSERT (SELECT adresse_officielle FROM vitrine_diffusion) = 'https://qarib.exemple.dz', 'rejeu : valeur gardée';
END $$;
\ir ../retour/084_vitrine_diffusion_retour.sql
\ir ../retour/084_vitrine_diffusion_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('public.vitrine_diffusion') IS NULL AND to_regprocedure('public.cloud_poste_vitrine_diffusion(text)') IS NULL
           AND to_regprocedure('public.cloud_ecran_vitrine_diffusion(text)') IS NULL
           AND to_regprocedure('public.cloud_ecran_vitrine_diffusion_regler(text,text,boolean,text,text,text)') IS NULL, 'retour : table et fonctions retirées';
    ASSERT to_regprocedure('public.cloud_poste_vitrine_etat(text)') IS NOT NULL, 'retour : fonctions du 080 intactes';
END $$;
\ir ../084_vitrine_diffusion.sql
DO $$ BEGIN
    ASSERT (SELECT NOT qr_ticket AND adresse_officielle IS NULL FROM vitrine_diffusion) AND has_function_privilege('pharma_cloud_api', 'cloud_poste_vitrine_diffusion(text)', 'EXECUTE'),
           'aller après retour : ligne par défaut et droits rendus';
END $$;

\echo 'Tests 084 : tous réussis (transaction annulée)'
ROLLBACK;
