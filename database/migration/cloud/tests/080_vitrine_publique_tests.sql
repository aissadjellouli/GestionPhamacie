-- =====================================================================
-- Tests du script 080 (Tracodex Qarib, vitrine publique : base centrale), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/080_vitrine_publique_tests.sql
-- Droits (aucun droit direct ; API : instantané, envoi, poste ; écrans : éditeur seulement) ; valeurs par défaut (interrupteur coupé,
-- charte 1, seuils) ; classement des miroirs ; interrupteur coupé => etat « fermee » sans officine ; activation refusée sans « conditions
-- levées » et code de confirmation ; chaque motif de publication (sans_accord, charte_ancienne, charte_incoherente, fiche_incomplete,
-- sans_commune, donnees_invalides, silencieuse après 15 jours, exclue, resiliee) ; LISTE FERMÉE des clés JSON de l'instantané (et aucune
-- donnée interne : valeurs « canari ») ; officine de garde sans accord (données minimales) ; id public stable, distinct de l'uuid et non
-- reconstructible sans la clé ; exclusion et levée ; charte (nouvelle version avec ou sans obligation) ; jours fériés ; journal des
-- envois ; état pour le poste ; clés publiques (identifiant calculé) ; listes des écrans ; lignes absentes ignorées ; officine posée rendue.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

CREATE TEMP SEQUENCE t080_n;

-- ---- Outils (schéma temporaire, annulés avec la transaction) ----
CREATE FUNCTION pg_temp.cles(j jsonb) RETURNS text LANGUAGE sql AS $$ SELECT string_agg(k, ',' ORDER BY k COLLATE "C") FROM jsonb_object_keys(j) k $$;
CREATE FUNCTION pg_temp.code_action(p_jeton text) RETURNS text LANGUAGE sql AS $$
    INSERT INTO code_second_facteur (compte_id, session_id, objet, empreinte_code, canal, expire_le)
    SELECT s.compte_id, s.id, 'action', repeat('c', 64), 'fichier', now() + interval '10 minutes' FROM session_distante s WHERE s.empreinte_jeton = p_jeton;
    SELECT repeat('c', 64);
$$;
CREATE FUNCTION pg_temp.sans_code(p_jeton text) RETURNS void LANGUAGE sql AS $$
    UPDATE code_second_facteur k SET annule_le = now() FROM session_distante s
    WHERE s.id = k.session_id AND s.empreinte_jeton = p_jeton AND k.utilise_le IS NULL AND k.annule_le IS NULL;
$$;
CREATE FUNCTION pg_temp.pub(p_off uuid, p_nom text, p_adresse text, p_t1 text, p_t2 text, p_feries text, p_accord boolean, p_cv int, p_emp text) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO vitrine_publication (officine_id, id, sync_epoque, sync_numero, sync_recu_le, nom_public, adresse_publique, telephone_1, telephone_2, feries,
                                     accord, charte_version, charte_empreinte, accord_le, accord_par, modifie_le)
    VALUES (p_off, 1, 1, nextval('t080_n'), now(), p_nom, p_adresse, p_t1, p_t2, p_feries, p_accord, p_cv, p_emp,
            CASE WHEN p_accord THEN now() END, CASE WHEN p_accord THEN 1 END, '2026-12-01 08:12:00+00');
    PERFORM set_config('app.officine_id', '', true);
END $$;
CREATE FUNCTION pg_temp.hor(p_off uuid, p_jour int, p_plage int, p_debut int, p_fin int) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO vitrine_horaire (officine_id, jour, plage, sync_epoque, sync_numero, sync_recu_le, debut_min, fin_min, modifie_le)
    VALUES (p_off, p_jour, p_plage, 1, nextval('t080_n'), now(), p_debut, p_fin, '2026-12-01 08:10:00+00');
    PERFORM set_config('app.officine_id', '', true);
END $$;
CREATE FUNCTION pg_temp.exc(p_off uuid, p_id bigint, p_du date, p_au date, p_nature text, p_plages smallint[]) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    INSERT INTO vitrine_exception (officine_id, id, sync_epoque, sync_numero, sync_recu_le, du, au, nature, plages, cree_le, cree_par)
    VALUES (p_off, p_id, 1, nextval('t080_n'), now(), p_du, p_au, p_nature, p_plages, '2026-12-01 08:11:00+00', 1);
    PERFORM set_config('app.officine_id', '', true);
END $$;
CREATE FUNCTION pg_temp.epq(p_off uuid, p_jours numeric) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    PERFORM set_config('app.officine_id', p_off::text, true);
    DELETE FROM officine_epoque WHERE officine_id = p_off;
    INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES (p_off, 1, 5, now() - p_jours * interval '1 day');
    PERFORM set_config('app.officine_id', '', true);
END $$;
CREATE FUNCTION pg_temp.motif(p_off uuid) RETURNS text LANGUAGE sql AS $$ SELECT motif FROM cloud_vitrine_evaluer(p_off) $$;
CREATE FUNCTION pg_temp.nb_officines() RETURNS int LANGUAGE sql AS $$ SELECT jsonb_array_length(cloud_vitrine_instantane() -> 'officines') $$;

-- ---- Comptes, sessions, certificat ----
DO $$ BEGIN
    PERFORM cloud_compte_distant_creer('editeur.e801', 'Éditeur 0801', 'editeur', '$2a$12$' || repeat('e', 53), NULL, 'e801@exemple.invalid', 'tests 080');
    PERFORM cloud_compte_distant_creer('titulaire.t801', 'Titulaire 0801', 'titulaire', '$2a$12$' || repeat('t', 53), NULL, 't801@exemple.invalid', 'tests 080');
END $$;
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT x.jeton, c.id, 'ouverte', now() + interval '2 hours'
FROM (VALUES ('editeur.e801', repeat('8e', 32)), ('titulaire.t801', repeat('8b', 32))) x(identifiant, jeton) JOIN compte_distant c ON c.identifiant = x.identifiant;

-- ---- Officines d'essai ----
-- 01 A publiée (tout bon) ; 02 B sans accord ; 03 C fiche incomplète ; 04 D sans commune ; 05 E données invalides (balise) ; 06 F silencieuse ;
-- 07 G charte incohérente ; 08 H publiée aussi (accord de la version 1, sans horaires) ; 09 I résiliée ; 10 J gardes seulement ; 11 K horaires qui se chevauchent
INSERT INTO officine (id, libelle) VALUES
    ('00000001-0000-0000-0000-000000000801', 'Essai 0801 A'), ('00000002-0000-0000-0000-000000000801', 'Essai 0801 B'),
    ('00000003-0000-0000-0000-000000000801', 'Essai 0801 C'), ('00000004-0000-0000-0000-000000000801', 'Essai 0801 D'),
    ('00000005-0000-0000-0000-000000000801', 'Essai 0801 E'), ('00000006-0000-0000-0000-000000000801', 'Essai 0801 F'),
    ('00000007-0000-0000-0000-000000000801', 'Essai 0801 G'), ('00000008-0000-0000-0000-000000000801', 'Essai 0801 H'),
    ('00000009-0000-0000-0000-000000000801', 'Essai 0801 I'), ('0000000a-0000-0000-0000-000000000801', 'Essai 0801 J'),
    ('0000000b-0000-0000-0000-000000000801', 'Essai 0801 K');
UPDATE officine SET resiliee_le = now() WHERE id = '00000009-0000-0000-0000-000000000801';
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES (repeat('a', 63) || '8', '00000001-0000-0000-0000-000000000801', 'principal', '8011', now() + interval '1 year'),
       (repeat('b', 63) || '8', '00000002-0000-0000-0000-000000000801', 'principal', '8012', now() + interval '1 year');
-- Résumé réseau (nom, téléphone, adresse, localisation) : commune 557 (Bab El Oued, wilaya 16) sauf D ; A passe par le miroir pharmacie (canaris)
INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse)
SELECT o.id, 'Pharmacie 0801 ' || upper(substr(o.libelle, 12)), '021-00-00-0' || substr(o.libelle, 12, 0), '16', 'Bab El Oued', 557, '5 rue des <Oliviers>'
FROM officine o WHERE o.libelle LIKE 'Essai 0801 %' AND o.id <> '00000001-0000-0000-0000-000000000801';
UPDATE reseau_officine SET commune_id = NULL, commune = NULL WHERE officine_id = '00000004-0000-0000-0000-000000000801';
UPDATE reseau_officine SET telephone = '021.00.00.045' WHERE officine_id = '0000000a-0000-0000-0000-000000000801';
-- Miroir pharmacie de A : identité interne avec des valeurs « canari » qui ne doivent JAMAIS sortir dans l'instantané
DO $$
BEGIN
    PERFORM set_config('app.officine_id', '00000001-0000-0000-0000-000000000801', true);
    INSERT INTO pharmacie (officine_id, id, sync_epoque, sync_numero, nom, titulaire, adresse, telephone, nif, rc, nis, article_imposition, wilaya_code, commune, commune_id)
    VALUES ('00000001-0000-0000-0000-000000000801', 1, 1, nextval('t080_n'), 'CANARI nom interne', 'CANARI titulaire', 'CANARI adresse interne', '0299999999',
            'CANARI-NIF', 'CANARI-RC', 'CANARI-NIS', 'CANARI-ART', '16', 'Bab El Oued', 557);
    PERFORM set_config('app.officine_id', '', true);
END $$;
-- Le déclencheur du miroir a repris l'identité interne dans le résumé réseau : valeurs d'essai rétablies pour A (les autres tests les lisent)
UPDATE reseau_officine SET nom = 'Pharmacie 0801 A', telephone = '021-00-00-01', adresse = '5 rue des <Oliviers>' WHERE officine_id = '00000001-0000-0000-0000-000000000801';

-- Charte v1 : empreinte du texte français
CREATE TEMP TABLE t080_c AS SELECT empreinte_fr AS emp, empreinte_ar AS emp_ar FROM vitrine_charte WHERE version = 1;
DO $$ BEGIN PERFORM pg_temp.pub('00000001-0000-0000-0000-000000000801', 'Pharmacie Aube 0801', '12 rue de la Paix', '0210000001', '0560000002', 'ferme', true, 1, (SELECT emp FROM t080_c)); END $$;
DO $$ BEGIN PERFORM pg_temp.pub('00000002-0000-0000-0000-000000000801', 'Pharmacie Brise 0801', '1 rue B', '0210000002', NULL, 'normal', false, NULL, NULL); END $$;
DO $$ BEGIN PERFORM pg_temp.pub('00000003-0000-0000-0000-000000000801', NULL, '1 rue C', '0210000003', NULL, 'normal', true, 1, (SELECT emp FROM t080_c)); END $$;
DO $$ BEGIN PERFORM pg_temp.pub('00000004-0000-0000-0000-000000000801', 'Pharmacie Dune 0801', '1 rue D', '0210000004', NULL, 'normal', true, 1, (SELECT emp FROM t080_c)); END $$;
DO $$ BEGIN PERFORM pg_temp.pub('00000005-0000-0000-0000-000000000801', 'Pharmacie <b>Écume</b>', '1 rue E', '0210000005', NULL, 'normal', true, 1, (SELECT emp FROM t080_c)); END $$;
DO $$ BEGIN PERFORM pg_temp.pub('00000006-0000-0000-0000-000000000801', 'Pharmacie Flore 0801', '1 rue F', '0210000006', NULL, 'normal', true, 1, (SELECT emp FROM t080_c)); END $$;
DO $$ BEGIN PERFORM pg_temp.pub('00000007-0000-0000-0000-000000000801', 'Pharmacie Givre 0801', '1 rue G', '0210000007', NULL, 'normal', true, 1, repeat('0', 64)); END $$;
DO $$ BEGIN PERFORM pg_temp.pub('00000008-0000-0000-0000-000000000801', 'Pharmacie Houle 0801', '1 rue H', '0210000008', NULL, 'normal', true, 1, (SELECT emp FROM t080_c)); END $$;
DO $$ BEGIN PERFORM pg_temp.pub('0000000b-0000-0000-0000-000000000801', 'Pharmacie Kiosque 0801', '1 rue K', '0210000011', NULL, 'normal', true, 1, (SELECT emp FROM t080_c)); END $$;
-- Horaires de A : lundi 8h-12h30 et 14h-19h, dimanche (7) 9h-13h ; exceptions de A : une passée, une fermeture à venir, des horaires particuliers à venir
DO $$ BEGIN PERFORM pg_temp.hor('00000001-0000-0000-0000-000000000801', 1, 2, 840, 1140), pg_temp.hor('00000001-0000-0000-0000-000000000801', 1, 1, 480, 750),
       pg_temp.hor('00000001-0000-0000-0000-000000000801', 7, 1, 540, 780); END $$;
DO $$ BEGIN PERFORM pg_temp.exc('00000001-0000-0000-0000-000000000801', 1, current_date - 20, current_date - 15, 'fermee', NULL); END $$;
DO $$ BEGIN PERFORM pg_temp.exc('00000001-0000-0000-0000-000000000801', 2, current_date + 5, current_date + 7, 'fermee', NULL); END $$;
DO $$ BEGIN PERFORM pg_temp.exc('00000001-0000-0000-0000-000000000801', 3, current_date + 10, current_date + 10, 'horaires', ARRAY[540, 780]::smallint[]); END $$;
-- K : deux plages du même jour qui se chevauchent (copie altérée)
DO $$ BEGIN PERFORM pg_temp.hor('0000000b-0000-0000-0000-000000000801', 2, 1, 480, 780), pg_temp.hor('0000000b-0000-0000-0000-000000000801', 2, 2, 700, 900); END $$;
-- Lots reçus : tous récents sauf F (20 jours)
DO $$ BEGIN PERFORM pg_temp.epq(o.id, CASE WHEN o.id = '00000006-0000-0000-0000-000000000801' THEN 20 ELSE 0.5 END) FROM officine o WHERE o.libelle LIKE 'Essai 0801 %'; END $$;

-- Gardes : A (nuit, commune), J (sans accord ; wilaya), D (sans commune), J retirée, ancienne, trop lointaine, I (résiliée), H (exclue plus loin)
INSERT INTO garde (officine_id, zone_niveau, zone_code, type, debut, fin, source, retiree_le) VALUES
    ('00000001-0000-0000-0000-000000000801', 'commune', '557', 'nuit', now() - interval '2 hours', now() + interval '10 hours', 'saisie', NULL),
    ('0000000a-0000-0000-0000-000000000801', 'commune', '557', 'week_end', now() + interval '1 day', now() + interval '2 days', 'saisie', NULL),
    ('0000000a-0000-0000-0000-000000000801', 'wilaya', '16', 'ferie', now() + interval '3 days', now() + interval '4 days', 'import', NULL),
    ('00000004-0000-0000-0000-000000000801', 'commune', '557', 'nuit', now(), now() + interval '12 hours', 'saisie', NULL),
    ('0000000a-0000-0000-0000-000000000801', 'commune', '557', 'nuit', now() + interval '5 days', now() + interval '5 days 10 hours', 'saisie', now()),
    ('0000000a-0000-0000-0000-000000000801', 'commune', '557', 'nuit', now() - interval '4 days', now() - interval '3 days', 'saisie', NULL),
    ('0000000a-0000-0000-0000-000000000801', 'commune', '557', 'nuit', now() + interval '9 days', now() + interval '10 days', 'saisie', NULL),
    ('00000009-0000-0000-0000-000000000801', 'commune', '557', 'nuit', now(), now() + interval '12 hours', 'saisie', NULL),
    ('00000008-0000-0000-0000-000000000801', 'commune', '557', 'nuit', now() + interval '1 hour', now() + interval '9 hours', 'saisie', NULL);

-- ---- 1. Droits : aucun droit direct ; API : instantané, envoi, poste ; écrans : éditeur seulement ----
DO $$
DECLARE t text; f record;
BEGIN
    FOREACH t IN ARRAY ARRAY['vitrine_charte', 'vitrine_reglage', 'vitrine_jour_ferie', 'vitrine_exclusion', 'vitrine_envoi', 'vitrine_envoi_essai', 'vitrine_cle_publique', 'vitrine_cle_id_public'] LOOP
        ASSERT NOT has_table_privilege('pharma_cloud_api', t, 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', t, 'SELECT')
               AND NOT has_table_privilege('pharma_cloud_etat', t, 'SELECT') AND NOT has_table_privilege('public', t, 'SELECT'), t || ' : aucun droit direct (lecture)';
        ASSERT NOT has_table_privilege('pharma_cloud_api', t, 'INSERT') AND NOT has_table_privilege('pharma_cloud_ecrans', t, 'INSERT')
               AND NOT has_table_privilege('pharma_cloud_api', t, 'UPDATE') AND NOT has_table_privilege('pharma_cloud_api', t, 'DELETE'), t || ' : aucune écriture directe';
    END LOOP;
    ASSERT NOT has_sequence_privilege('pharma_cloud_api', 'vitrine_envoi_numero_seq', 'USAGE'), 'séquence des envois : aucun droit direct';
    ASSERT (SELECT bool_and(c.relrowsecurity) FROM pg_class c WHERE c.relname IN ('vitrine_charte', 'vitrine_reglage', 'vitrine_jour_ferie', 'vitrine_exclusion', 'vitrine_envoi', 'vitrine_envoi_essai', 'vitrine_cle_publique', 'vitrine_cle_id_public')), 'RLS activée';

    -- API des postes : instantané, numéro, journal d'envoi, dernier appliqué, poste ; jamais les écrans
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_instantane()', 'EXECUTE'), 'instantané : API';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_numero_suivant()', 'EXECUTE'), 'numéro : API';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_envoi_noter(bigint, timestamptz, text, text, int, int, bigint, text, int, int)', 'EXECUTE'), 'journal d''envoi : API';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_dernier_applique()', 'EXECUTE'), 'dernier appliqué : API';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_poste_vitrine_etat(text)', 'EXECUTE') AND has_function_privilege('pharma_cloud_api', 'cloud_poste_vitrine_charte(text, text)', 'EXECUTE'), 'poste : API';
    ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_vitrine_instantane()', 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_poste_vitrine_etat(text)', 'EXECUTE'), 'API seulement';
    ASSERT NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_vitrine_regler(text, boolean, boolean, text)', 'EXECUTE')
           AND NOT has_function_privilege('pharma_cloud_api', 'cloud_ecran_vitrine_exclure(text, uuid, text, text)', 'EXECUTE'), 'écrans fermés à l''API';
    ASSERT has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_regler(text, boolean, boolean, text)', 'EXECUTE')
           AND has_function_privilege('pharma_cloud_ecrans', 'cloud_ecran_vitrine_officines(text, text, integer, text, text, int, int)', 'EXECUTE'), 'écrans : éditeur (rôle des écrans)';
    -- Internes et console : à personne, rien pour PUBLIC ; toute fonction vitrine est SECURITY DEFINER à search_path fixé (sauf utilitaires purs et déclencheurs)
    FOR f IN SELECT p.oid, p.oid::regprocedure::text AS sig, p.proname, p.prosecdef, p.proconfig::text AS cfg, p.prorettype FROM pg_proc p
             WHERE p.pronamespace = 'public'::regnamespace AND (p.proname LIKE 'cloud\_vitrine\_%' OR p.proname LIKE 'cloud\_ecran\_vitrine\_%' OR p.proname LIKE 'cloud\_poste\_vitrine\_%') LOOP
        ASSERT NOT has_function_privilege('public', f.oid, 'EXECUTE'), f.sig || ' : fermée à PUBLIC';
        IF f.proname IN ('cloud_vitrine_evaluer', 'cloud_vitrine_publiable', 'cloud_vitrine_evaluer_toutes', 'cloud_vitrine_id_public',
                         'cloud_vitrine_cle_enregistrer', 'cloud_vitrine_cle_retirer', 'cloud_vitrine_texte_valide', 'cloud_vitrine_texte_propre', 'cloud_vitrine_telephone',
                         'cloud_vitrine_plages_valides') OR f.proname LIKE 'cloud\_vitrine\_%garde' OR f.proname = 'cloud_vitrine_charte_ajout_seul' THEN
            ASSERT NOT has_function_privilege('pharma_cloud_api', f.oid, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', f.oid, 'EXECUTE'), f.sig || ' : interne, accordée à personne';
        END IF;
        -- Purge du journal des envois : réservée au propriétaire par le 080, accordée à l'API par le 082 (lot C2) s'il est passé
        IF f.proname = 'cloud_vitrine_envoi_purger' THEN
            ASSERT NOT has_function_privilege('pharma_cloud_ecrans', f.oid, 'EXECUTE'), f.sig || ' : jamais aux écrans';
            ASSERT has_function_privilege('pharma_cloud_api', f.oid, 'EXECUTE') = (to_regprocedure('public.cloud_poste_vitrine_publiee_depuis(text)') IS NOT NULL),
                   f.sig || ' : à l''API seulement si le 082 est passé';
        END IF;
        IF f.prorettype <> 'trigger'::regtype AND f.proname NOT IN ('cloud_vitrine_texte_valide', 'cloud_vitrine_texte_propre', 'cloud_vitrine_telephone', 'cloud_vitrine_plages_valides',
                                                                                                  'cloud_vitrine_mention_normaliser', 'cloud_vitrine_mention_valide') THEN
            ASSERT f.prosecdef, f.sig || ' : SECURITY DEFINER';
            ASSERT f.cfg LIKE '%search_path=public, pg_temp%', f.sig || ' : search_path fixé';
        END IF;
    END LOOP;
END $$;

-- ---- 2. Valeurs par défaut, charte, classement, index ----
DO $$
DECLARE r vitrine_reglage; refuse boolean := false;
BEGIN
    SELECT * INTO r FROM vitrine_reglage;
    ASSERT (SELECT count(*) FROM vitrine_reglage) = 1 AND r.id = 1, 'une seule ligne de réglage';
    ASSERT NOT r.active AND NOT r.conditions_levees AND r.active_le IS NULL, 'interrupteur COUPÉ par défaut, conditions non levées';
    ASSERT r.charte_version_exigee = 1 AND r.gardes_validite_heures = 6 AND r.officine_silence_jours = 15, 'valeurs par défaut : charte 1, gardes 6 h, silence 15 jours';
    BEGIN UPDATE vitrine_reglage SET active = true; EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'activation sans conditions refusée par la table elle-même'; refuse := false;
    BEGIN UPDATE vitrine_reglage SET officine_silence_jours = 2; EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'silence : 3 jours au moins (table)'; refuse := false;
    BEGIN INSERT INTO vitrine_reglage (id) VALUES (2); EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'une seule ligne de réglage (id = 1)';

    ASSERT (SELECT count(*) FROM vitrine_charte) = 1 AND (SELECT version FROM vitrine_charte) = 1, 'charte : version 1';
    ASSERT (SELECT empreinte_fr = encode(sha256(convert_to(texte_fr, 'UTF8')), 'hex') AND empreinte_ar = encode(sha256(convert_to(texte_ar, 'UTF8')), 'hex')
                   AND empreinte_en = encode(sha256(convert_to(texte_en, 'UTF8')), 'hex') FROM vitrine_charte WHERE version = 1), 'empreintes SHA-256 des trois textes';
    ASSERT (SELECT texte_fr LIKE '%provisoire%' AND texte_ar <> texte_fr AND texte_en <> texte_fr AND char_length(texte_ar) > 200 FROM vitrine_charte WHERE version = 1), 'charte 1 : trois langues, texte provisoire';
    BEGIN UPDATE vitrine_charte SET ajoute_obligation = true; EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'charte : modification refusée (ajout seul)'; refuse := false;
    BEGIN DELETE FROM vitrine_charte; EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'charte : suppression refusée (ajout seul)';
    BEGIN INSERT INTO vitrine_charte (version, texte_fr, texte_ar, texte_en, empreinte_fr, empreinte_ar, empreinte_en)
          VALUES (2, repeat('a', 30), repeat('b', 30), repeat('c', 30), repeat('0', 64), repeat('0', 64), repeat('0', 64)); EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'charte : empreinte fausse refusée';

    -- Conservation : les 3 miroirs sont classés « garde » ; toutes les tables miroir sont classées ; index des lignes absentes posés
    ASSERT (SELECT count(*) FROM cloud_conservation_miroir WHERE nom_table IN ('vitrine_publication', 'vitrine_horaire', 'vitrine_exception') AND regle = 'garde') = 3, '3 miroirs classés gardés';
    ASSERT NOT EXISTS (SELECT m.nom_table FROM cloud_table_miroir m EXCEPT SELECT k.nom_table FROM cloud_conservation_miroir k), 'toutes les tables miroir classées';
    ASSERT (SELECT count(*) FROM pg_indexes WHERE schemaname = 'public' AND tablename IN ('vitrine_publication', 'vitrine_horaire', 'vitrine_exception') AND indexname LIKE 'ix\_abs\_%') = 3, 'index ix_abs_ des 3 miroirs';
    ASSERT (SELECT count(*) FROM pg_indexes WHERE schemaname = 'public' AND indexname IN ('ix_vitrine_exclusion_officine', 'ix_vitrine_envoi_essai_numero', 'ix_vitrine_charte_publiee_par', 'ix_vitrine_exclusion_exclue_par')) = 4, 'index des clés étrangères et des tris';
END $$;

-- ---- 3. Motifs de publication (un test par motif), avant toute exclusion ----
DO $$
BEGIN
    ASSERT pg_temp.motif('00000001-0000-0000-0000-000000000801') = 'ok', 'A : ok';
    ASSERT pg_temp.motif('00000002-0000-0000-0000-000000000801') = 'sans_accord', 'B : sans accord (accord faux)';
    ASSERT pg_temp.motif('00000003-0000-0000-0000-000000000801') = 'fiche_incomplete', 'C : fiche incomplète (nom absent)';
    ASSERT pg_temp.motif('00000004-0000-0000-0000-000000000801') = 'sans_commune', 'D : sans commune';
    ASSERT pg_temp.motif('00000005-0000-0000-0000-000000000801') = 'donnees_invalides', 'E : nom avec balise = données invalides';
    ASSERT pg_temp.motif('00000006-0000-0000-0000-000000000801') = 'silencieuse', 'F : aucun lot depuis 20 jours (seuil 15) = silencieuse';
    ASSERT pg_temp.motif('00000007-0000-0000-0000-000000000801') = 'charte_incoherente', 'G : empreinte de charte inconnue';
    ASSERT pg_temp.motif('00000009-0000-0000-0000-000000000801') = 'resiliee', 'I : résiliée';
    ASSERT pg_temp.motif('0000000a-0000-0000-0000-000000000801') = 'sans_accord', 'J : aucune ligne de publication = sans accord';
    ASSERT pg_temp.motif('0000000b-0000-0000-0000-000000000801') = 'donnees_invalides', 'K : plages qui se chevauchent = données invalides';
    ASSERT pg_temp.motif('ffffffff-0000-0000-0000-000000000801') = 'resiliee', 'officine inconnue : jamais publiée';
    ASSERT cloud_vitrine_publiable('00000001-0000-0000-0000-000000000801') = 'ok' AND cloud_vitrine_publiable('00000002-0000-0000-0000-000000000801') = 'sans_accord', 'cloud_vitrine_publiable';
    ASSERT (SELECT id_public FROM cloud_vitrine_evaluer('00000002-0000-0000-0000-000000000801')) IS NULL
           AND (SELECT fiche FROM cloud_vitrine_evaluer('00000002-0000-0000-0000-000000000801')) IS NULL, 'rien à publier pour une officine écartée';
END $$;
-- Lignes absentes (marquées par un chargement complet) : ignorées (la fiche de A devient « sans accord », puis revient)
DO $$
BEGIN
    PERFORM set_config('app.officine_id', '00000001-0000-0000-0000-000000000801', true);
    UPDATE vitrine_publication SET sync_absente_le = now();
    PERFORM set_config('app.officine_id', '', true);
    ASSERT pg_temp.motif('00000001-0000-0000-0000-000000000801') = 'sans_accord', 'fiche absente (chargement complet) : sans accord';
    PERFORM set_config('app.officine_id', '00000001-0000-0000-0000-000000000801', true);
    UPDATE vitrine_publication SET sync_absente_le = NULL;
    UPDATE vitrine_horaire SET sync_absente_le = now() WHERE jour = 7;
    PERFORM set_config('app.officine_id', '', true);
    ASSERT pg_temp.motif('00000001-0000-0000-0000-000000000801') = 'ok', 'fiche revenue : ok';
    ASSERT (SELECT jsonb_array_length(fiche -> 'semaine') FROM cloud_vitrine_evaluer('00000001-0000-0000-0000-000000000801')) = 1, 'horaire absent ignoré (seul le lundi reste)';
    PERFORM set_config('app.officine_id', '00000001-0000-0000-0000-000000000801', true);
    UPDATE vitrine_horaire SET sync_absente_le = NULL;
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- 4. Interrupteur coupé : état « fermee », aucune officine ni garde ----
DO $$
DECLARE j jsonb := cloud_vitrine_instantane();
BEGIN
    ASSERT j ->> 'etat' = 'fermee' AND j ->> 'format' = 'vitrine-v1' AND j ->> 'fuseau' = 'Africa/Algiers' AND (j ->> 'numero')::int = 0, 'en-tête de l''instantané fermé';
    ASSERT jsonb_array_length(j -> 'officines') = 0 AND jsonb_array_length(j -> 'gardes') = 0, 'interrupteur coupé : aucune officine ni garde (même avec des données publiables)';
    ASSERT jsonb_array_length(j -> 'referentiel' -> 'wilayas') = 69 AND jsonb_array_length(j -> 'referentiel' -> 'communes') >= 1541, 'référentiel présent (le contrôle de la vitrine l''exige)';
    ASSERT j ->> 'genereLe' ~ '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$', 'genereLe : AAAA-MM-JJTHH:MM:SSZ';
END $$;

-- ---- 5. Activation : conditions levées et code de confirmation ----
DO $$
DECLARE e text := repeat('8e', 32); t text := repeat('8b', 32); refuse boolean := false; n_journal bigint; g vitrine_reglage;
BEGIN
    BEGIN PERFORM cloud_ecran_vitrine_etat(t); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'écran réservé à l''éditeur (titulaire refusé)'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_regler(repeat('0', 64), true, true, repeat('c', 64)); EXCEPTION WHEN invalid_authorization_specification THEN refuse := true; END;
    ASSERT refuse, 'jeton inconnu refusé';

    ASSERT (SELECT statut FROM cloud_ecran_vitrine_regler(e, NULL, true, repeat('c', 64))) = 'format', 'valeur absente';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_regler(e, false, false, repeat('c', 64))) = 'inchange', 'déjà coupé : inchangé, aucun code consommé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_regler(e, true, false, pg_temp.code_action(e))) = 'conditions', 'activation refusée sans « conditions levées »';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_regler(e, true, NULL, pg_temp.code_action(e))) = 'conditions', 'conditions absentes = non levées';
    ASSERT NOT (SELECT active FROM vitrine_reglage), 'toujours coupé';
    PERFORM pg_temp.sans_code(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_regler(e, true, true, repeat('d', 64))) = 'aucun', 'code exigé (aucun code demandé)';
    PERFORM pg_temp.code_action(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_regler(e, true, true, repeat('f', 64))) = 'faux', 'code faux refusé';
    ASSERT NOT (SELECT active FROM vitrine_reglage), 'toujours coupé après les refus';
    SELECT count(*) INTO n_journal FROM journal_acces_distant WHERE evenement = 'vitrine_interrupteur' AND resultat = 'refus';
    ASSERT n_journal >= 5, 'refus notés au journal des accès';

    ASSERT (SELECT statut FROM cloud_ecran_vitrine_regler(e, true, true, pg_temp.code_action(e))) = 'ok', 'activation : conditions levées + code';
    SELECT * INTO g FROM vitrine_reglage;
    ASSERT g.active AND g.conditions_levees AND g.active_le IS NOT NULL AND g.active_par IS NOT NULL, 'interrupteur actif, conditions levées, date et auteur';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'vitrine_activee'), 'activation au journal de sécurité';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'vitrine_interrupteur' AND resultat = 'ok' AND objet = 'active'), 'activation au journal des accès';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_regler(e, true, true, repeat('c', 64))) = 'inchange', 'déjà actif : inchangé';
    ASSERT (SELECT a.active AND a.conditions_levees AND a.charte_version_exigee = 1 AND a.dernier_numero IS NULL AND NOT a.alerte_envoi FROM cloud_ecran_vitrine_etat(e) a), 'tuile : état';
END $$;

-- ---- 6. Instantané ouvert : liste fermée de clés, valeurs, gardes ----
DO $$
DECLARE j jsonb := cloud_vitrine_instantane(); o jsonb; g jsonb; v_id text; n int;
BEGIN
    ASSERT j ->> 'etat' = 'ouverte', 'état ouvert';
    ASSERT pg_temp.cles(j) = 'etat,feries,format,fuseau,gardes,genereLe,mentions,numero,officines,referentiel', 'clés du niveau supérieur : liste fermée';
    ASSERT pg_temp.cles(j -> 'referentiel') = 'communes,version,wilayas', 'clés du référentiel';
    ASSERT (SELECT count(DISTINCT pg_temp.cles(w)) FROM jsonb_array_elements(j -> 'referentiel' -> 'wilayas') w) = 1
           AND (SELECT DISTINCT pg_temp.cles(w) FROM jsonb_array_elements(j -> 'referentiel' -> 'wilayas') w) = 'code,nom,nomAr', 'clés des wilayas';
    ASSERT (SELECT count(DISTINCT pg_temp.cles(c)) FROM jsonb_array_elements(j -> 'referentiel' -> 'communes') c) = 1
           AND (SELECT DISTINCT pg_temp.cles(c) FROM jsonb_array_elements(j -> 'referentiel' -> 'communes') c) = 'approchee,daira,id,lat,lon,nom,nomAr,wilaya', 'clés des communes';
    ASSERT j -> 'referentiel' ->> 'version' ~ '^[A-Za-z0-9._-]{1,40}$', 'version du référentiel acceptée par la vitrine';
    ASSERT (SELECT bool_and(jsonb_typeof(c -> 'lat') = 'number' AND jsonb_typeof(c -> 'lon') = 'number' AND (c ->> 'lat')::float8 BETWEEN 18 AND 38 AND (c ->> 'lon')::float8 BETWEEN -9 AND 12
                            AND jsonb_typeof(c -> 'approchee') = 'boolean') FROM jsonb_array_elements(j -> 'referentiel' -> 'communes') c), 'positions dans les bornes de la vitrine';

    ASSERT (SELECT bool_and(cloud_vitrine_texte_valide(c ->> 'nom', 1, 100) AND (c -> 'nomAr' = 'null'::jsonb OR cloud_vitrine_texte_valide(c ->> 'nomAr', 1, 100)))
            FROM jsonb_array_elements(j -> 'referentiel' -> 'communes') c), 'noms des communes sans espace en bord ni caractère interdit (même si le référentiel en a)';
    ASSERT (SELECT bool_and(cloud_vitrine_texte_valide(w ->> 'nom', 1, 100)) FROM jsonb_array_elements(j -> 'referentiel' -> 'wilayas') w), 'noms des wilayas valides';

    -- Officines publiées : A seulement (B à K écartées, F silencieuse, E balise, K chevauchement…)
    ASSERT jsonb_array_length(j -> 'officines') = 2, 'deux officines publiées (A et H) ; les autres sont écartées';
    SELECT x INTO o FROM jsonb_array_elements(j -> 'officines') x WHERE x ->> 'nom' = 'Pharmacie Aube 0801';
    ASSERT o IS NOT NULL AND (SELECT count(*) FROM jsonb_array_elements(j -> 'officines') x WHERE x ->> 'nom' = 'Pharmacie Houle 0801') = 1, 'A et H publiées';
    ASSERT pg_temp.cles(o) = 'adresse,commune,exceptions,feries,id,majLe,nom,semaine,telephones', 'clés d''une officine : liste fermée';
    ASSERT o ->> 'id' ~ '^[a-z2-7]{12}$' AND o ->> 'nom' = 'Pharmacie Aube 0801' AND o ->> 'adresse' = '12 rue de la Paix', 'fiche publique de A (pas le miroir pharmacie)';
    ASSERT o -> 'telephones' = '["0210000001", "0560000002"]'::jsonb, 'téléphones dans l''ordre de la fiche';
    ASSERT (o ->> 'commune')::int = 557 AND o ->> 'feries' = 'ferme', 'commune et règle des fériés';
    ASSERT o ->> 'majLe' = '2026-12-01T08:12:00Z', 'majLe : plus récente modification (UTC, à la seconde)';
    ASSERT o -> 'semaine' = '[{"jour": 1, "plages": [[480, 750], [840, 1140]]}, {"jour": 7, "plages": [[540, 780]]}]'::jsonb, 'semaine : plages triées par début, jours triés';
    ASSERT (SELECT count(DISTINCT pg_temp.cles(s)) FROM jsonb_array_elements(o -> 'semaine') s) = 1 AND (SELECT DISTINCT pg_temp.cles(s) FROM jsonb_array_elements(o -> 'semaine') s) = 'jour,plages', 'clés des jours';
    ASSERT jsonb_array_length(o -> 'exceptions') = 2, 'exceptions : la terminée depuis 15 jours n''est pas envoyée';
    ASSERT (SELECT count(DISTINCT pg_temp.cles(x)) FROM jsonb_array_elements(o -> 'exceptions') x) = 1 AND (SELECT DISTINCT pg_temp.cles(x) FROM jsonb_array_elements(o -> 'exceptions') x) = 'au,du,nature,plages', 'clés des exceptions';
    ASSERT (o -> 'exceptions' -> 0 ->> 'nature') = 'fermee' AND o -> 'exceptions' -> 0 -> 'plages' = '[]'::jsonb AND (o -> 'exceptions' -> 0 ->> 'du') = to_char(current_date + 5, 'YYYY-MM-DD'), 'fermeture : plages vides';
    ASSERT (o -> 'exceptions' -> 1 ->> 'nature') = 'horaires' AND o -> 'exceptions' -> 1 -> 'plages' = '[[540, 780]]'::jsonb, 'horaires particuliers';

    -- Aucune donnée interne : valeurs « canari » du miroir pharmacie, textes d'autres officines et colonnes jamais listées
    ASSERT position('CANARI' IN j::text) = 0, 'aucun canari (nom, titulaire, NIF, RC, NIS, article, adresse internes) dans l''instantané';
    ASSERT position('0299999999' IN j::text) = 0 AND position('Pharmacie 0801 A' IN j::text) = 0, 'ni téléphone interne ni résumé réseau d''une officine publiée';
    ASSERT position('Brise' IN j::text) = 0 AND position('Flore' IN j::text) = 0 AND position('Kiosque' IN j::text) = 0 AND position('<b>' IN j::text) = 0, 'officines écartées absentes';
    ASSERT (j - 'mentions')::text !~ '"(accord|accord_le|accord_par|charte_version|charte_empreinte|note|nif|rc|nis|titulaire|officine_id|sync_[a-z_]+|modifie_par|cree_par)"', 'aucune clé interne (hors « mentions » de l''éditeur : rc et nif y sont les siens, script 085)';

    -- Gardes : A (id public), J ×2 sans accord (données minimales), D sans commune écartée, retirée / passée / lointaine / résiliée écartées, H garde sans lien
    ASSERT jsonb_array_length(j -> 'gardes') = 4, 'quatre gardes : A, J (commune), J (wilaya) et H ; D, I, la retirée, la passée et la lointaine écartées';
    ASSERT (SELECT count(DISTINCT pg_temp.cles(x)) FROM jsonb_array_elements(j -> 'gardes') x) = 1
           AND (SELECT DISTINCT pg_temp.cles(x) FROM jsonb_array_elements(j -> 'gardes') x) = 'adresse,commune,debut,fin,nom,officine,telephone,type,zone', 'clés d''une garde : liste fermée';
    SELECT x INTO g FROM jsonb_array_elements(j -> 'gardes') x WHERE x ->> 'nom' = 'Pharmacie Aube 0801';
    ASSERT g ->> 'officine' = o ->> 'id' AND g ->> 'nom' = 'Pharmacie Aube 0801' AND g ->> 'adresse' = '12 rue de la Paix' AND g ->> 'telephone' = '0210000001' AND g ->> 'zone' = 'commune',
           'garde d''une officine publiée : lien par l''id public, fiche publique';
    SELECT x INTO g FROM jsonb_array_elements(j -> 'gardes') x WHERE x ->> 'type' = 'week_end';
    ASSERT g -> 'officine' = 'null'::jsonb, 'officine de garde SANS accord : aucun lien (jamais dans l''annuaire)';
    ASSERT g ->> 'nom' = 'Pharmacie 0801 J' AND g ->> 'adresse' = '5 rue des Oliviers' AND g ->> 'telephone' = '0210000045' AND (g ->> 'commune')::int = 557,
           'garde sans accord : nom, adresse nettoyée (balises), téléphone normalisé, commune';
    SELECT x INTO g FROM jsonb_array_elements(j -> 'gardes') x WHERE x ->> 'type' = 'ferie';
    ASSERT g ->> 'zone' = 'wilaya' AND g -> 'officine' = 'null'::jsonb, 'garde de wilaya';
    ASSERT NOT EXISTS (SELECT 1 FROM jsonb_array_elements(j -> 'gardes') x WHERE x ->> 'nom' IN ('Pharmacie 0801 D', 'Pharmacie 0801 I')), 'garde sans commune ou d''une officine résiliée : écartée';
    SELECT x INTO g FROM jsonb_array_elements(j -> 'gardes') x WHERE x ->> 'nom' = 'Pharmacie Houle 0801';
    ASSERT g IS NOT NULL AND g ->> 'officine' = (SELECT x ->> 'id' FROM jsonb_array_elements(j -> 'officines') x WHERE x ->> 'nom' = 'Pharmacie Houle 0801'), 'garde de H : lien par son id public';
    ASSERT (SELECT bool_and(x ->> 'debut' ~ '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$' AND x ->> 'fin' ~ '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$' AND (x ->> 'fin') > (x ->> 'debut')) FROM jsonb_array_elements(j -> 'gardes') x), 'dates des gardes en UTC';
    ASSERT (SELECT bool_and(x ->> 'telephone' ~ '^0[0-9]{8,9}$') FROM jsonb_array_elements(j -> 'gardes') x), 'téléphones valides pour la vitrine';

    -- Fériés : aucun encore
    ASSERT jsonb_array_length(j -> 'feries') = 0, 'aucun férié par défaut';
    -- Même instantané à l'identique d'un appel à l'autre (hors genereLe) : détection de changement par C2
    ASSERT (cloud_vitrine_instantane() - 'genereLe') = (j - 'genereLe'), 'instantané stable hors genereLe';
END $$;

-- ---- 7. Identifiant public : stable, distinct de l'uuid, propre à la clé du central ----
DO $$
DECLARE a uuid := '00000001-0000-0000-0000-000000000801'; b uuid := '00000008-0000-0000-0000-000000000801'; v_cle bytea; v_id text; v_avant text;
BEGIN
    v_id := cloud_vitrine_id_public(a);
    ASSERT v_id ~ '^[a-z2-7]{12}$', 'id public : 12 caractères base32 minuscules';
    ASSERT v_id = cloud_vitrine_id_public(a) AND v_id = (SELECT id_public FROM cloud_vitrine_evaluer(a)), 'id public stable';
    ASSERT position(v_id IN replace(a::text, '-', '')) = 0 AND v_id <> left(a::text, 12), 'id public distinct de l''uuid';
    ASSERT cloud_vitrine_id_public(b) <> v_id AND cloud_vitrine_id_public(b) ~ '^[a-z2-7]{12}$', 'deux officines : deux ids';
    ASSERT (SELECT count(DISTINCT cloud_vitrine_id_public(o.id)) FROM officine o) = (SELECT count(*) FROM officine), 'aucune collision sur toutes les officines';
    -- Dépend de la clé secrète : une autre clé donne d'autres identifiants
    SELECT cle INTO v_cle FROM vitrine_cle_id_public WHERE id = 1;
    ASSERT octet_length(v_cle) = 32, 'clé de 32 octets';
    v_avant := v_id;
    UPDATE vitrine_cle_id_public SET cle = decode(repeat('ab', 32), 'hex') WHERE id = 1;
    ASSERT cloud_vitrine_id_public(a) <> v_avant, 'autre clé : autre identifiant';
    UPDATE vitrine_cle_id_public SET cle = v_cle WHERE id = 1;
    ASSERT cloud_vitrine_id_public(a) = v_avant, 'clé rétablie : même identifiant';
    ASSERT (SELECT count(*) FROM vitrine_cle_id_public) = 1, 'une seule clé';
END $$;

-- ---- 8. Exclusion par l'éditeur ----
DO $$
DECLARE e text := repeat('8e', 32); t text := repeat('8b', 32); a uuid := '00000001-0000-0000-0000-000000000801'; refuse boolean := false; n_avant int;
BEGIN
    n_avant := pg_temp.nb_officines();
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_exclure(e, gen_random_uuid(), 'Informations fausses', repeat('c', 64))) = 'officine', 'officine inconnue';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_exclure(e, '00000009-0000-0000-0000-000000000801', 'Informations fausses', repeat('c', 64))) = 'officine', 'officine résiliée';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_exclure(e, a, 'ab', repeat('c', 64))) = 'motif', 'motif trop court';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_exclure(e, a, 'Texte <script>', repeat('c', 64))) = 'motif', 'motif avec balise';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_exclure(e, a, repeat('x', 301), repeat('c', 64))) = 'motif', 'motif trop long';
    PERFORM pg_temp.sans_code(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_exclure(e, a, 'Informations fausses', repeat('d', 64))) = 'aucun', 'code de confirmation exigé';
    ASSERT NOT EXISTS (SELECT 1 FROM vitrine_exclusion), 'rien exclu après les refus';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_lever(e, a, repeat('c', 64))) = 'aucune', 'rien à lever';
    BEGIN PERFORM cloud_ecran_vitrine_exclure(t, a, 'Informations fausses', repeat('c', 64)); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'le titulaire n''exclut pas'; refuse := false;

    ASSERT (SELECT statut FROM cloud_ecran_vitrine_exclure(e, a, '  Informations   fausses  ', pg_temp.code_action(e))) = 'ok', 'exclusion';
    ASSERT (SELECT motif FROM vitrine_exclusion WHERE officine_id = a) = 'Informations fausses', 'motif nettoyé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_exclure(e, a, 'Autre motif', repeat('c', 64))) = 'existe', 'déjà exclue';
    ASSERT pg_temp.motif(a) = 'exclue', 'A exclue : motif « exclue » avant tout autre';
    ASSERT pg_temp.nb_officines() = n_avant - 1, 'exclue : absente de l''instantané';
    ASSERT NOT EXISTS (SELECT 1 FROM jsonb_array_elements(cloud_vitrine_instantane() -> 'officines') x WHERE x ->> 'nom' = 'Pharmacie Aube 0801'), 'A absente';
    ASSERT (SELECT x -> 'officine' FROM jsonb_array_elements(cloud_vitrine_instantane() -> 'gardes') x WHERE x ->> 'nom' = 'Pharmacie 0801 A') = 'null'::jsonb,
           'garde de l''officine exclue : conservée (sécurité des patients) mais sans lien ni fiche';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'vitrine_exclusion' AND officine_id = a), 'exclusion au journal de sécurité';
    ASSERT NOT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'vitrine_exclusion' AND detail LIKE '%fausses%'), 'motif jamais au journal de sécurité';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'vitrine_exclusion' AND resultat = 'ok'), 'exclusion au journal des accès';
    BEGIN UPDATE vitrine_exclusion SET motif = 'Modifié'; EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'exclusion : motif non modifiable'; refuse := false;
    BEGIN DELETE FROM vitrine_exclusion; EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'exclusion : suppression refusée (ajout seul)'; refuse := false;
    BEGIN INSERT INTO vitrine_exclusion (officine_id, motif) VALUES (a, 'Doublon actif'); EXCEPTION WHEN unique_violation THEN refuse := true; END;
    ASSERT refuse, 'une seule exclusion active par officine';

    PERFORM pg_temp.sans_code(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_lever(e, a, repeat('d', 64))) = 'aucun', 'levée : code exigé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_lever(e, a, pg_temp.code_action(e))) = 'ok', 'levée';
    ASSERT (SELECT levee_le IS NOT NULL AND levee_par IS NOT NULL FROM vitrine_exclusion WHERE officine_id = a), 'levée datée, auteur noté';
    ASSERT pg_temp.motif(a) = 'ok' AND pg_temp.nb_officines() = n_avant, 'levée : A de nouveau publiée';
    BEGIN UPDATE vitrine_exclusion SET levee_le = now() + interval '1 day'; EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'levée écrite une seule fois'; refuse := false;
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_exclure(e, a, 'Nouvelle exclusion après levée', pg_temp.code_action(e))) = 'ok', 'nouvelle exclusion possible après la levée';
    ASSERT (SELECT count(*) FROM vitrine_exclusion WHERE officine_id = a) = 2, 'historique : deux lignes';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_lever(e, a, pg_temp.code_action(e))) = 'ok', 'levée de nouveau';
END $$;

-- ---- 9. Charte : nouvelle version avec ou sans obligation ----
DO $$
DECLARE e text := repeat('8e', 32); a uuid := '00000001-0000-0000-0000-000000000801'; v2 text := repeat('Texte de la version deux de la charte. ', 3); r record; v_emp text;
BEGIN
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_charte_publier(e, NULL, v2, v2, false, repeat('c', 64))) = 'format', 'texte absent';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_charte_publier(e, 'trop court', v2, v2, false, repeat('c', 64))) = 'texte', 'texte trop court';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_charte_publier(e, v2 || E'\u0001', v2, v2, false, repeat('c', 64))) = 'texte', 'caractère de contrôle refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_charte_publier(e, (SELECT texte_fr FROM vitrine_charte WHERE version = 1), (SELECT texte_ar FROM vitrine_charte WHERE version = 1),
                                                                  (SELECT texte_en FROM vitrine_charte WHERE version = 1), true, repeat('c', 64))) = 'identique', 'identique à la version courante';
    PERFORM pg_temp.sans_code(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_charte_publier(e, v2, v2 || 'ar', v2 || 'en', false, repeat('d', 64))) = 'aucun', 'code exigé';
    ASSERT (SELECT count(*) FROM vitrine_charte) = 1, 'rien publié après les refus';

    -- Version 2 SANS nouvelle obligation : l'accord de A (version 1) reste valable
    SELECT * INTO r FROM cloud_ecran_vitrine_charte_publier(e, v2, v2 || 'ar', v2 || 'en', false, pg_temp.code_action(e));
    ASSERT r.statut = 'ok' AND r.version = 2, 'version 2 publiée';
    ASSERT (SELECT charte_version_exigee FROM vitrine_reglage) = 1, 'exigée inchangée (pas d''obligation ajoutée)';
    ASSERT pg_temp.motif(a) = 'ok', 'accord antérieur toujours valable';
    ASSERT pg_temp.motif('00000008-0000-0000-0000-000000000801') = 'ok', 'H aussi';
    ASSERT (SELECT empreinte_fr = encode(sha256(convert_to(texte_fr, 'UTF8')), 'hex') AND NOT ajoute_obligation AND publiee_par IS NOT NULL FROM vitrine_charte WHERE version = 2), 'version 2 : empreintes, auteur';

    -- Version 3 AVEC obligation : A (accord v1) sort ; elle revient en acceptant la version 3 (empreinte du texte français)
    SELECT * INTO r FROM cloud_ecran_vitrine_charte_publier(e, v2 || ' 3', v2 || 'ar 3', v2 || 'en 3', true, pg_temp.code_action(e));
    ASSERT r.statut = 'ok' AND r.version = 3, 'version 3 publiée';
    ASSERT (SELECT charte_version_exigee FROM vitrine_reglage) = 3, 'exigée = 3';
    ASSERT pg_temp.motif(a) = 'charte_ancienne' AND pg_temp.motif('00000008-0000-0000-0000-000000000801') = 'charte_ancienne', 'accords de la version 1 (A et H) : charte ancienne';
    SELECT empreinte_fr INTO v_emp FROM vitrine_charte WHERE version = 3;
    PERFORM set_config('app.officine_id', a::text, true);
    UPDATE vitrine_publication SET charte_version = 3, charte_empreinte = v_emp;
    PERFORM set_config('app.officine_id', '', true);
    ASSERT pg_temp.motif(a) = 'ok', 'accord de la version 3 : ok';
    PERFORM set_config('app.officine_id', a::text, true);
    UPDATE vitrine_publication SET charte_empreinte = (SELECT empreinte_ar FROM vitrine_charte WHERE version = 3);
    PERFORM set_config('app.officine_id', '', true);
    ASSERT pg_temp.motif(a) = 'ok', 'l''empreinte de n''importe laquelle des trois langues est acceptée';
    PERFORM set_config('app.officine_id', a::text, true);
    UPDATE vitrine_publication SET charte_empreinte = (SELECT empreinte_fr FROM vitrine_charte WHERE version = 2);
    PERFORM set_config('app.officine_id', '', true);
    ASSERT pg_temp.motif(a) = 'charte_incoherente', 'empreinte d''une autre version : incohérente';
    PERFORM set_config('app.officine_id', a::text, true);
    UPDATE vitrine_publication SET charte_empreinte = v_emp;
    PERFORM set_config('app.officine_id', '', true);
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_chartes(e)) = 3 AND (SELECT version FROM cloud_ecran_vitrine_chartes(e) LIMIT 1) = 3
           AND (SELECT exigee FROM cloud_ecran_vitrine_chartes(e) WHERE version = 3) AND NOT (SELECT exigee FROM cloud_ecran_vitrine_chartes(e) WHERE version = 1), 'liste des versions';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'vitrine_charte_publiee' AND detail LIKE '%obligation ajoutée%'), 'publication au journal de sécurité';
END $$;

-- ---- 10. Jours fériés ----
DO $$
DECLARE e text := repeat('8e', 32); j date := (now() AT TIME ZONE 'Africa/Algiers')::date + 40; refuse boolean := false;
BEGIN
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_ajouter(e, NULL, 'Fête', 'عيد', 'Holiday', repeat('c', 64))) = 'jour', 'date absente';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_ajouter(e, j - 100, 'Fête', 'عيد', 'Holiday', repeat('c', 64))) = 'jour', 'date passée';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_ajouter(e, j + 2000, 'Fête', 'عيد', 'Holiday', repeat('c', 64))) = 'jour', 'date trop lointaine';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_ajouter(e, j, '', 'عيد', 'Holiday', repeat('c', 64))) = 'libelle', 'libellé vide';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_ajouter(e, j, 'Fête <b>', 'عيد', 'Holiday', repeat('c', 64))) = 'libelle', 'libellé avec balise';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_ajouter(e, j, 'Fête', 'عيد', repeat('x', 101), repeat('c', 64))) = 'libelle', 'libellé de plus de 100 caractères';
    PERFORM pg_temp.sans_code(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_ajouter(e, j, 'Fête', 'عيد', 'Holiday', repeat('d', 64))) = 'aucun', 'code exigé';
    ASSERT NOT EXISTS (SELECT 1 FROM vitrine_jour_ferie), 'rien d''ajouté après les refus';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_ajouter(e, j, ' Aïd  el-Fitr ', 'عيد الفطر', 'Eid al-Fitr', pg_temp.code_action(e))) = 'ok', 'ajout';
    ASSERT (SELECT libelle_fr FROM vitrine_jour_ferie WHERE jour = j) = 'Aïd el-Fitr', 'libellé nettoyé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_ajouter(e, j, 'Autre', 'عيد', 'Holiday', repeat('c', 64))) = 'existe', 'doublon';
    ASSERT (SELECT x -> 'ar' FROM jsonb_array_elements(cloud_vitrine_instantane() -> 'feries') x) = '"عيد الفطر"'::jsonb
           AND (SELECT x ->> 'jour' FROM jsonb_array_elements(cloud_vitrine_instantane() -> 'feries') x) = to_char(j, 'YYYY-MM-DD'), 'férié dans l''instantané (trois langues)';
    ASSERT (SELECT count(DISTINCT pg_temp.cles(x)) FROM jsonb_array_elements(cloud_vitrine_instantane() -> 'feries') x) = 1
           AND (SELECT DISTINCT pg_temp.cles(x) FROM jsonb_array_elements(cloud_vitrine_instantane() -> 'feries') x) = 'ar,en,fr,jour', 'clés d''un férié';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_feries(e, extract(year FROM j)::int, 1, 20) WHERE jour = j) = 1, 'liste par année';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_feries(e, extract(year FROM j)::int + 10, 1, 20)) = 0, 'autre année : vide';
    BEGIN DELETE FROM vitrine_jour_ferie; EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'jamais effacé'; refuse := false;
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_retirer(e, j + 1, repeat('c', 64))) = 'inconnu', 'retrait d''un jour inconnu';
    PERFORM pg_temp.sans_code(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_retirer(e, j, repeat('d', 64))) = 'aucun', 'retrait : code exigé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_retirer(e, j, pg_temp.code_action(e))) = 'ok', 'retrait';
    ASSERT jsonb_array_length(cloud_vitrine_instantane() -> 'feries') = 0, 'retiré : absent de l''instantané';
    ASSERT (SELECT retire_le IS NOT NULL FROM cloud_ecran_vitrine_feries(e, extract(year FROM j)::int, 1, 20) WHERE jour = j), 'retiré : daté, toujours listé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_ajouter(e, j, 'Aïd (corrigé)', 'عيد', 'Eid', pg_temp.code_action(e))) = 'ok', 'jour retiré : se rajoute';
    ASSERT (SELECT retire_le IS NULL AND libelle_fr = 'Aïd (corrigé)' FROM vitrine_jour_ferie WHERE jour = j), 'libellés remplacés, retrait annulé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_ferie_retirer(e, j, pg_temp.code_action(e))) = 'ok', 'retrait final';
END $$;

-- ---- 11. Seuils et silence (15 jours) ----
DO $$
DECLARE e text := repeat('8e', 32); f uuid := '00000006-0000-0000-0000-000000000801';
BEGIN
    -- F a accepté la version 3 de la charte (sinon « charte_ancienne » passerait avant « silencieuse »)
    PERFORM set_config('app.officine_id', f::text, true);
    UPDATE vitrine_publication SET charte_version = 3, charte_empreinte = (SELECT empreinte_fr FROM vitrine_charte WHERE version = 3);
    PERFORM set_config('app.officine_id', '', true);
    ASSERT pg_temp.motif(f) = 'silencieuse', 'F : 20 jours sans lot : retirée de la publication';
    PERFORM pg_temp.epq(f, 14.5);
    ASSERT pg_temp.motif(f) = 'ok', 'F : 14,5 jours : encore publiée';
    PERFORM pg_temp.epq(f, 15.5);
    ASSERT pg_temp.motif(f) = 'silencieuse', 'F : 15,5 jours : silencieuse (seuil 15)';
    ASSERT NOT EXISTS (SELECT 1 FROM jsonb_array_elements(cloud_vitrine_instantane() -> 'officines') x WHERE x ->> 'nom' = 'Pharmacie Flore 0801'), 'silencieuse : absente de l''instantané';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_seuils(e, NULL, 15, repeat('c', 64))) = 'format', 'valeur absente';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_seuils(e, 0, 15, repeat('c', 64))) = 'gardes', 'gardes : 1 à 48 heures';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_seuils(e, 49, 15, repeat('c', 64))) = 'gardes', 'gardes : 49 refusé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_seuils(e, 6, 2, repeat('c', 64))) = 'silence', 'silence : 3 jours au moins';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_seuils(e, 6, 91, repeat('c', 64))) = 'silence', 'silence : 90 jours au plus';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_seuils(e, 6, 15, repeat('c', 64))) = 'inchange', 'aucune valeur changée : aucun code consommé';
    PERFORM pg_temp.sans_code(e);
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_seuils(e, 12, 30, repeat('d', 64))) = 'aucun', 'code exigé';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_seuils(e, 12, 30, pg_temp.code_action(e))) = 'ok', 'seuils changés';
    ASSERT (SELECT gardes_validite_heures = 12 AND officine_silence_jours = 30 FROM vitrine_reglage), 'seuils enregistrés';
    ASSERT pg_temp.motif(f) = 'ok', 'silence 30 jours : F publiée de nouveau';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_seuils(e, 6, 15, pg_temp.code_action(e))) = 'ok', 'seuils rétablis';
    ASSERT pg_temp.motif(f) = 'silencieuse', 'seuil rétabli : F silencieuse';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'vitrine_seuils'), 'seuils au journal de sécurité';
END $$;

-- ---- 12. Journal des envois : numéro, essais, dernier appliqué, alerte, purge ----
DO $$
DECLARE e text := repeat('8e', 32); n1 bigint; n2 bigint; n3 bigint; d record; refuse boolean := false; s record;
        h1 text := repeat('1', 64); h2 text := repeat('2', 64);
BEGIN
    n1 := cloud_vitrine_numero_suivant(); n2 := cloud_vitrine_numero_suivant();
    ASSERT n1 >= 1 AND n2 > n1, 'numéros croissants';
    ASSERT (SELECT count(*) FROM cloud_vitrine_dernier_applique()) = 0, 'aucun envoi appliqué';
    PERFORM cloud_vitrine_envoi_noter(n1, now(), h1, 'ouverte', 1, 4, 1234, 'echec', NULL, 50);
    PERFORM cloud_vitrine_envoi_noter(n1, now(), h1, 'ouverte', 1, 4, 1234, 'refuse', 403, 70);
    ASSERT (SELECT count(*) FROM vitrine_envoi WHERE numero = n1) = 1 AND (SELECT count(*) FROM vitrine_envoi_essai WHERE numero = n1) = 2, 'un envoi, deux essais';
    BEGIN PERFORM cloud_vitrine_envoi_noter(n1, now(), h2, 'ouverte', 1, 4, 1234, 'applique', 200, 10); EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'autre empreinte pour le même numéro refusée'; refuse := false;
    BEGIN PERFORM cloud_vitrine_envoi_noter(n2, now(), 'abc', 'ouverte', 1, 4, 1234, 'applique', 200, 10); EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'empreinte mal formée refusée'; refuse := false;
    BEGIN PERFORM cloud_vitrine_envoi_noter(n2, now(), h2, 'ouverte', 1, 4, 1234, 'inconnu', 200, 10); EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'résultat hors liste refusé'; refuse := false;
    BEGIN PERFORM cloud_vitrine_envoi_noter(n2, now(), h2, 'ouverte', 1, 4, 1234, 'applique', 99, 10); EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'code HTTP hors bornes refusé';
    ASSERT (SELECT count(*) FROM vitrine_envoi WHERE numero = n2) = 0, 'refus : aucune ligne écrite';
    ASSERT (SELECT count(*) FROM cloud_vitrine_dernier_applique()) = 0, 'échecs : toujours aucun envoi appliqué';
    -- Alerte : dernier essai en échec et aucun succès depuis plus de 30 minutes
    SELECT * INTO s FROM cloud_ecran_vitrine_etat(e);
    ASSERT s.dernier_numero = n1 AND s.dernier_resultat = 'refuse' AND s.dernier_code_http = 403 AND s.dernier_nb_officines = 1 AND s.dernier_nb_gardes = 4 AND s.dernier_succes_le IS NULL, 'tuile : dernier envoi';
    ASSERT NOT s.alerte_envoi, 'pas d''alerte avant 30 minutes';
    ALTER TABLE vitrine_envoi DISABLE TRIGGER trg_vitrine_envoi_garde;
    UPDATE vitrine_envoi SET cree_le = now() - interval '2 hours' WHERE numero = n1;
    ALTER TABLE vitrine_envoi ENABLE TRIGGER trg_vitrine_envoi_garde;
    ASSERT (SELECT alerte_envoi FROM cloud_ecran_vitrine_etat(e)), 'alerte : échec depuis plus de 30 minutes';

    PERFORM cloud_vitrine_envoi_noter(n2, now(), h2, 'ouverte', 2, 5, 2000, 'applique', 200, 12);
    SELECT * INTO d FROM cloud_vitrine_dernier_applique();
    ASSERT d.numero = n2 AND d.empreinte = h2 AND d.etat = 'ouverte' AND d.applique_le IS NOT NULL, 'dernier appliqué';
    ASSERT NOT (SELECT alerte_envoi FROM cloud_ecran_vitrine_etat(e)), 'succès : plus d''alerte';
    PERFORM cloud_vitrine_envoi_noter(n2, now(), h2, 'ouverte', 2, 5, 2000, 'deja_recu', 200, 8);
    ASSERT (SELECT essais FROM cloud_ecran_vitrine_envois(e, 1, 10) WHERE numero = n2) = 2 AND (SELECT resultat FROM cloud_ecran_vitrine_envois(e, 1, 10) WHERE numero = n2) = 'deja_recu', 'journal : essais comptés, dernier résultat';
    ASSERT (SELECT empreinte_abregee FROM cloud_ecran_vitrine_envois(e, 1, 10) WHERE numero = n2) = repeat('2', 12), 'empreinte abrégée à 12 caractères';
    ASSERT (SELECT numero FROM cloud_ecran_vitrine_envois(e, 1, 10) LIMIT 1) = n2 AND (SELECT total FROM cloud_ecran_vitrine_envois(e, 1, 10) LIMIT 1) = 2, 'journal : plus récent d''abord, total';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_envois(e, 99999, 10)) = 0, 'page très grande bornée (vide)';

    -- Ajout seul et purge de 92 jours (le dernier appliqué est toujours gardé)
    BEGIN UPDATE vitrine_envoi SET nb_gardes = 9; EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'envoi : modification refusée'; refuse := false;
    BEGIN DELETE FROM vitrine_envoi_essai; EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'essai : suppression refusée'; refuse := false;
    BEGIN PERFORM cloud_vitrine_envoi_purger(10); EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'purge : 30 jours au moins'; refuse := false;
    n3 := cloud_vitrine_numero_suivant();
    PERFORM cloud_vitrine_envoi_noter(n3, now() - interval '100 days', repeat('3', 64), 'fermee', 0, 0, 10, 'refuse', 403, 5);
    ALTER TABLE vitrine_envoi DISABLE TRIGGER trg_vitrine_envoi_garde;
    UPDATE vitrine_envoi SET genere_le = now() - interval '100 days' WHERE numero IN (n1, n3);
    ALTER TABLE vitrine_envoi ENABLE TRIGGER trg_vitrine_envoi_garde;
    ASSERT cloud_vitrine_envoi_purger(92) = 2, 'purge : les envois de plus de 92 jours (n1 et n3) effacés';
    ASSERT (SELECT count(*) FROM vitrine_envoi) = 1 AND (SELECT numero FROM vitrine_envoi) = n2, 'le dernier appliqué (récent) reste';
    ASSERT (SELECT count(*) FROM vitrine_envoi_essai WHERE numero IN (n1, n3)) = 0, 'essais des envois purgés effacés';
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_vitrine_envoi_purger(integer)', 'EXECUTE') = (to_regprocedure('public.cloud_poste_vitrine_publiee_depuis(text)') IS NOT NULL),
           'purge : pas pour l''API avant le 082, pour l''API après le 082';
END $$;

-- ---- 13. Poste : état de publication et charte, par le certificat de l'officine ----
DO $$
DECLARE a uuid := '00000001-0000-0000-0000-000000000801'; b uuid := '00000002-0000-0000-0000-000000000801'; ca text := repeat('a', 63) || '8'; cb text := repeat('b', 63) || '8';
        r record; refuse boolean := false; c record; v_n bigint;
BEGIN
    PERFORM set_config('app.officine_id', a::text, true);
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO r FROM cloud_poste_vitrine_etat(ca);
    ASSERT r.service_ouvert AND r.publiee AND r.motif = 'ok' AND r.charte_version_exigee = 3 AND r.charte_version_courante = 3 AND r.dernier_envoi_numero IS NOT NULL, 'poste : A publiée';
    BEGIN PERFORM cloud_poste_vitrine_etat(cb); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'certificat d''une autre officine refusé'; refuse := false;
    BEGIN PERFORM cloud_poste_vitrine_etat(NULL); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'certificat absent refusé'; refuse := false;
    BEGIN PERFORM cloud_poste_vitrine_charte(cb, 'fr'); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'charte : certificat d''une autre officine refusé'; refuse := false;
    SELECT * INTO c FROM cloud_poste_vitrine_charte(ca, 'ar');
    ASSERT c.version = 3 AND c.langue = 'ar' AND c.texte LIKE '%ar 3' AND c.empreinte = encode(sha256(convert_to(c.texte, 'UTF8')), 'hex'), 'charte arabe : texte et empreinte SHA-256';
    SELECT * INTO c FROM cloud_poste_vitrine_charte(ca, 'en');
    ASSERT c.langue = 'en' AND c.texte LIKE '%en 3', 'charte anglaise';
    SELECT * INTO c FROM cloud_poste_vitrine_charte(ca, 'zz');
    ASSERT c.langue = 'fr' AND c.empreinte = encode(sha256(convert_to(c.texte, 'UTF8')), 'hex'), 'langue inconnue : français';
    BEGIN PERFORM 1 FROM vitrine_charte; EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'l''API ne lit pas la charte directement'; refuse := false;
    ASSERT jsonb_array_length(cloud_vitrine_instantane() -> 'officines') = 1, 'l''API obtient l''instantané (A seule : H est sortie à la version 3 de la charte)';
    ASSERT cloud_vitrine_numero_suivant() > 0, 'l''API obtient un numéro';
    RESET ROLE;
    ASSERT current_setting('app.officine_id') = a::text, 'officine posée par l''API rendue telle quelle après le calcul';

    -- B : sans accord ; le motif est rendu à SON poste seulement
    PERFORM set_config('app.officine_id', b::text, true);
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO r FROM cloud_poste_vitrine_etat(cb);
    RESET ROLE;
    ASSERT r.service_ouvert AND NOT r.publiee AND r.motif = 'sans_accord', 'poste : B sans accord';
    PERFORM set_config('app.officine_id', '', true);

    -- Interrupteur coupé : « service ouvert » faux, jamais publiée
    PERFORM cloud_ecran_vitrine_regler(repeat('8e', 32), false, false, pg_temp.code_action(repeat('8e', 32)));
    ASSERT NOT (SELECT active FROM vitrine_reglage) AND NOT (SELECT conditions_levees FROM vitrine_reglage), 'désactivation : case des conditions remise à faux';
    PERFORM set_config('app.officine_id', a::text, true);
    SET LOCAL ROLE pharma_cloud_api;
    SELECT * INTO r FROM cloud_poste_vitrine_etat(ca);
    RESET ROLE;
    PERFORM set_config('app.officine_id', '', true);
    ASSERT NOT r.service_ouvert AND NOT r.publiee AND r.motif = 'ok', 'poste : service fermé, aucune publication';
    ASSERT cloud_vitrine_instantane() ->> 'etat' = 'fermee' AND jsonb_array_length(cloud_vitrine_instantane() -> 'officines') = 0, 'interrupteur recoupé : instantané fermé';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'vitrine_desactivee'), 'désactivation au journal de sécurité';
    ASSERT (SELECT statut FROM cloud_ecran_vitrine_regler(repeat('8e', 32), true, false, pg_temp.code_action(repeat('8e', 32)))) = 'conditions', 'réactivation : la case doit être cochée de nouveau';
END $$;

-- ---- 14. Clés publiques de signature : identifiant calculé comme SignatureInstantane.IdentifiantCle ----
DO $$
DECLARE k1 text := 'MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEjHNSRMr1QLHDOGZMY3EWcCgEkyghMP1YiaLdgCK5OVgZLnCo0CGBdHBU7MTd20DcGRHGc4lx78kkuYB4qPjNxQ==';
        k2 text := 'MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEMNB8R3Qwxem1mp8KPerv2mVZj5duzlSKn6aI5GbRCTNBWEQ8UHBkb6FNyxSsefjp+NzzIZpJ1oceZaTg+oywjw=='; refuse boolean := false; v_id text;
BEGIN
    ASSERT cloud_vitrine_cle_enregistrer(k1, 'principale') = 'd1707077f8c245a7', 'identifiant = 16 premiers hexadécimaux du SHA-256 de la clé (calculé avec openssl)';
    ASSERT cloud_vitrine_cle_enregistrer(k1, 'principale') = 'd1707077f8c245a7' AND (SELECT count(*) FROM vitrine_cle_publique) = 1, 'même clé enregistrée deux fois : une seule ligne';
    BEGIN PERFORM cloud_vitrine_cle_enregistrer(k2, 'principale'); EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'une seule clé principale active'; refuse := false;
    ASSERT cloud_vitrine_cle_enregistrer(k2, 'secours') = '4d1b52c5e0861140', 'clé de secours';
    BEGIN PERFORM cloud_vitrine_cle_enregistrer('pas du base64 !', 'secours'); EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'clé illisible refusée'; refuse := false;
    BEGIN PERFORM cloud_vitrine_cle_enregistrer(k1, 'autre'); EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'rôle inconnu refusé'; refuse := false;
    BEGIN INSERT INTO vitrine_cle_publique (cle_id, cle_publique, role) VALUES ('0000000000000000', k2, 'secours'); EXCEPTION WHEN check_violation THEN refuse := true; END;
    ASSERT refuse, 'identifiant choisi à la main refusé (il est calculé)';
    ASSERT (SELECT cle_publique FROM vitrine_cle_publique WHERE cle_id = 'd1707077f8c245a7') = k1, 'clé gardée sans retour à la ligne';
    ASSERT cloud_vitrine_cle_retirer('d1707077f8c245a7') AND NOT cloud_vitrine_cle_retirer('d1707077f8c245a7') AND NOT cloud_vitrine_cle_retirer('inconnue'), 'retrait une seule fois';
    BEGIN PERFORM cloud_vitrine_cle_enregistrer(k1, 'principale'); EXCEPTION WHEN OTHERS THEN refuse := true; END;
    ASSERT refuse, 'une clé retirée ne se réutilise pas'; refuse := false;
    ASSERT cloud_vitrine_cle_enregistrer('MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE1A5HcaphrS45wntv0nxkFweFiW07AdhkzTSgHaSd6Z5hXN4OPOQm89dpTZsuR1BBYly62I8luJpSzSstrfAD2w==', 'principale') = '734c174d5d42e6fb',
           'une clé retirée libère le rôle : nouvelle principale';
    ASSERT (SELECT count(*) FROM vitrine_cle_publique WHERE retiree_le IS NULL) = 2, 'une principale et une secours actives';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'vitrine_cle_enregistree'), 'enregistrement au journal de sécurité';
END $$;

-- ---- 15. Listes des écrans : pagination, filtres, motifs ----
-- Les accords de la version 1 sont repassés à la version 3 (sauf H, qui reste « charte_ancienne », et G, dont l'empreinte reste fausse),
-- pour que chaque officine retrouve son motif propre
DO $$
DECLARE o record;
BEGIN
    FOR o IN SELECT f.id AS officine_id FROM officine f WHERE f.libelle LIKE 'Essai 0801 %' LOOP
        CONTINUE WHEN o.officine_id = '00000008-0000-0000-0000-000000000801';
        PERFORM set_config('app.officine_id', o.officine_id::text, true);
        UPDATE vitrine_publication SET charte_version = 3,
            charte_empreinte = CASE WHEN o.officine_id = '00000007-0000-0000-0000-000000000801' THEN repeat('0', 64) ELSE (SELECT empreinte_fr FROM vitrine_charte WHERE version = 3) END
        WHERE accord;
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
END $$;
DO $$
DECLARE e text := repeat('8e', 32); n_total bigint; x record; refuse boolean := false;
BEGIN
    SELECT total INTO n_total FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', NULL, 1, 10) LIMIT 1;
    ASSERT n_total = 11, 'filtre par nom : les 11 officines d''essai';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', NULL, 1, 10)) = 10 AND (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', NULL, 2, 10)) = 1, 'pagination : 10 puis 1';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', NULL, 1, 1)) = 10, 'taille minimale de 10';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', NULL, 1, 5000)) = 11, 'taille bornée à 100';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', NULL, 99999999, 10)) = 0, 'page bornée à 10 000 (vide)';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, '16', 557, 'pharmacie 0801', NULL, 1, 100)) = 10, 'filtre wilaya, commune et nom (D sans commune exclue)';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, '99', NULL, '0801', NULL, 1, 100)) = 0, 'wilaya sans officine';
    SELECT * INTO x FROM cloud_ecran_vitrine_officines(e, NULL, NULL, 'Pharmacie 0801 A', 'publiee', 1, 20);
    ASSERT x.officine_id = '00000001-0000-0000-0000-000000000801' AND x.motif = 'publiee' AND x.id_public ~ '^[a-z2-7]{12}$' AND x.nom = 'Pharmacie 0801 A' AND NOT x.exclue, 'ligne : publiée avec son id public';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', 'sans_accord', 1, 100)) = 2, 'filtre motif sans_accord : B et J';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', 'silencieuse', 1, 100)) = 1, 'filtre motif silencieuse : F';
    ASSERT (SELECT total FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', 'donnees_invalides', 1, 10) LIMIT 1) = 2, 'motif donnees_invalides : E et K, total';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', 'motif_inconnu', 1, 100)) = 0, 'motif hors liste : vide';
    ASSERT (SELECT motif FROM cloud_ecran_vitrine_officines(e, NULL, NULL, 'Pharmacie 0801 I', NULL, 1, 10)) = 'resiliee', 'résiliée listée, motif resiliee';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', 'charte_ancienne', 1, 100)) = 1, 'filtre motif charte_ancienne : H';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', 'charte_incoherente', 1, 100)) = 1, 'filtre motif charte_incoherente : G';
    ASSERT (SELECT bool_and(nom IS NOT NULL) FROM cloud_ecran_vitrine_officines(e, NULL, NULL, '0801', NULL, 1, 100)), 'nom toujours renseigné (repli sur le libellé)';
    ASSERT (SELECT nombre FROM cloud_ecran_vitrine_motifs(e) WHERE motif = 'publiee') >= 1 AND (SELECT nombre FROM cloud_ecran_vitrine_motifs(e) WHERE motif = 'silencieuse') >= 1, 'décompte par motif';
    ASSERT (SELECT count(*) FROM cloud_ecran_vitrine_motifs(e)) >= 7, 'plusieurs motifs comptés';
    BEGIN PERFORM cloud_ecran_vitrine_motifs(repeat('8b', 32)); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'décompte : éditeur seulement'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_officines(repeat('8b', 32), NULL, NULL, NULL, NULL, 1, 10); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'liste : éditeur seulement'; refuse := false;
    BEGIN PERFORM cloud_ecran_vitrine_envois(repeat('8b', 32), 1, 10); EXCEPTION WHEN insufficient_privilege THEN refuse := true; END;
    ASSERT refuse, 'envois : éditeur seulement'; refuse := false;
    ASSERT (SELECT gardes_sans_commune FROM cloud_ecran_vitrine_etat(e)) = 1, 'tuile : une garde sans commune (D)';
END $$;

-- ---- 16. Officine posée rendue telle qu'elle était, journal des accès intact ----
DO $$
DECLARE v_lignes bigint; v_rupture bigint;
BEGIN
    PERFORM set_config('app.officine_id', '00000002-0000-0000-0000-000000000801', true);
    PERFORM cloud_vitrine_evaluer('00000001-0000-0000-0000-000000000801');
    ASSERT current_setting('app.officine_id') = '00000002-0000-0000-0000-000000000801', 'officine posée conservée après l''évaluation d''une autre';
    PERFORM set_config('app.officine_id', '', true);
    PERFORM cloud_vitrine_evaluer('00000001-0000-0000-0000-000000000801');
    ASSERT coalesce(current_setting('app.officine_id', true), '') = '', 'aucune officine posée : rien laissé posé';
    SELECT lignes, premiere_rupture INTO v_lignes, v_rupture FROM cloud_ecran_verifier_journal_acces();
    ASSERT v_rupture IS NULL AND v_lignes > 0, 'chaîne du journal des accès intacte';
END $$;

\echo 'Tests 080 : tous réussis (transaction annulée)'
ROLLBACK;
