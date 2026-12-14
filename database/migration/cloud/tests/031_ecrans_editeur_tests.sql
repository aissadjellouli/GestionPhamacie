-- =====================================================================
-- Tests du script 031 (écrans de l'éditeur), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/031_ecrans_editeur_tests.sql
-- Rien sans session ni pour un titulaire ; liste filtrée et paginée ; fiche après ouverture par la base (poser app.officine_id
-- soi-même ne donne rien) ; aucune colonne ni valeur interdite (données d'ordre, détail d'anomalie, contenu de lot, codes,
-- motif de révocation) ; actions : contrôles avant le code, code faux compté, confirmation, journaux des accès et de sécurité.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

-- Aucune fonction des écrans ne rend une colonne interdite (hors connexion : empreinte BCrypt et contact du compte lui-même)
DO $$ BEGIN
    ASSERT NOT EXISTS (
        SELECT 1 FROM pg_proc p, unnest(p.proargnames) WITH ORDINALITY AS a(nom, n)
        WHERE p.pronamespace = 'public'::regnamespace AND has_function_privilege('pharma_cloud_ecrans', p.oid, 'EXECUTE')
          AND p.proname NOT IN ('cloud_ecran_debut_connexion', 'cloud_ecran_creer_code', 'cloud_ecran_session',
                                -- Script 037 : nouveau code (contact du compte lui-même, pour l'envoi) ; comptes vus par l'éditeur (contact MASQUÉ)
                                'cloud_ecran_facteur_demander_code', 'cloud_ecran_facteur_comptes',
                                -- Script 065 : nouveau code avec son action (même contact rendu pour l'envoi que le 037)
                                'cloud_ecran_code_avec_action',
                                -- Script 040 : comptes vus par l'éditeur avec l'état du mot de passe (contact MASQUÉ)
                                'cloud_ecran_comptes_liste',
                                -- Script 089 : la même liste avec ses filtres (mêmes colonnes, contact MASQUÉ)
                                'cloud_ecran_comptes_liste_filtre',
                                -- Script 040 : contact d'un compte remis à zéro il y a 2 minutes au plus (envoi de l'identifiant)
                                'cloud_ecran_comptes_destinataire_remise',
                                -- Script 063 (pharmacies de garde) : liste des responsables de zone, ÉDITEUR seulement (identifiant et nom du compte titulaire
                                -- désigné, comme la liste des comptes) ; script 064 : motif de rejet d'une liste, saisi par l'éditeur (3 à 300 caractères, sans balise)
                                'cloud_ecran_garde_responsables', 'cloud_ecran_garde_import_lots',
                                -- Script 063 : tableau de garde de la zone vu par le titulaire de l'officine : nom, adresse et téléphone des pharmacies de garde,
                                -- informations publiques destinées aux patients (jamais un patient, un employé ni un compte)
                                'cloud_ecran_titulaire_garde_tableau',
                                -- Script 080 (Tracodex Qarib) : liste des officines pour l'ÉDITEUR seulement : nom public ou du résumé réseau, motif de publication (liste
                                -- fermée : ok, sans_accord, silencieuse…) ; décompte par motif ; aucun patient, employé ni compte
                                'cloud_ecran_vitrine_officines', 'cloud_ecran_vitrine_motifs',
                                -- Script 083 (Tracodex Qarib, lot C3) : exclusions pour l'ÉDITEUR seulement : nom de l'officine et motif saisi par l'éditeur (3 à 300
                                -- caractères, une ligne, sans balise) ; aucun patient, employé ni compte
                                'cloud_ecran_vitrine_exclusions',
                                -- Script 106 (service matériel, lot 4) : comptes techniciens actifs (id et nom), ÉDITEUR seulement, pour affecter une intervention
                                'cloud_ecran_matinter_techniciens',
                                -- Script 132 (engagement de confidentialité) : le technicien voit le nom de SON compte et l'empreinte SHA-256 du texte qu'il
                                -- accepte (intégrité du texte, pas un secret) ; l'éditeur voit le nom des techniciens actifs et leur version acceptée
                                'cloud_ecran_techengagement_etat', 'cloud_ecran_techengagement_texte', 'cloud_ecran_engagement_techniciens',
                                -- Script 108 (service matériel, lot 5) : demandes des postes, ÉDITEUR seulement ; motif saisi par l'éditeur en classant une
                                -- demande sans suite (3 à 300 caractères, une ligne, sans balise), vu aussi par l'officine ; aucun patient, employé ni compte
                                'cloud_ecran_matdemande_liste',
                                -- Scripts 110 et 111 (version légère), ÉDITEUR seulement : nom, adresse et téléphone professionnels de l'officine légère
                                -- (saisis par l'éditeur) ; contact du compte du titulaire MASQUÉ dans la fiche (script 111) ; courriel du titulaire rendu
                                -- par la liste des destinataires pour l'envoi seulement (comme cloud_ecran_comptes_destinataire_remise)
                                'cloud_ecran_legere_liste', 'cloud_ecran_legere_fiche', 'cloud_ecran_legere_destinataires',
                                -- Script 113 (première demande), ÉDITEUR seulement, lecture notée : champs saisis par le demandeur (officine, titulaire,
                                -- téléphones, adresse du lien) pour la vérification par appel et la création pré-remplie ; jamais la pièce
                                'cloud_ecran_legere_demande_fiche',
                                -- Script 110 : le titulaire voit la fiche de SA propre officine légère (nom, adresse, téléphone professionnels)
                                'cloud_ecran_titulaire_legere',
                                -- Script 115 : demandes de démonstration, ÉDITEUR seulement : téléphone professionnel de l'officine (rappel) et motif de
                                -- traitement saisi par l'éditeur ; jamais le message du titulaire dans le journal
                                'cloud_ecran_legere_passage_liste',
                                -- Script 121 (H2-1) : le titulaire d'une officine légère voit le nom et le téléphone PROFESSIONNELS de l'officine équipée
                                -- qui lui demande une mise en relation (pour décider) ; aucun patient, employé ni compte
                                'cloud_ecran_titulaire_legere_relations',
                                -- Script 122 (H2-2) : demandes reçues par SA légère : nom et téléphone professionnels de l'officine qui demande, n° DEM et nom
                                -- de l'employé qui demande (Q5, comme pour un confrère du groupe) ; aucune donnée du patient
                                'cloud_ecran_titulaire_legere_demandes',
                                -- Script 125 (H2-0) : référentiel des produits, ÉDITEUR seulement : identifiant de l'auteur d'un fichier gardé ou d'un
                                -- chargement, et contenu d'un fichier de la nomenclature (lu par le serveur des écrans, jamais affiché)
                                'cloud_ecran_editeur_referentiel_fichiers', 'cloud_ecran_editeur_referentiel_fichier_contenu',
                                'cloud_ecran_editeur_referentiel_produits_etat',
                                -- Script 126 (H2-5) : demandes envoyées par SA légère : nom et téléphone professionnels du confrère destinataire ;
                                -- aucune donnée du patient
                                'cloud_ecran_titulaire_legere_demandes_envoyees',
                                -- Script 128 (H2-7) : invitations des postes, ÉDITEUR seulement : nom et téléphone de l'OFFICINE invitée (confirmé
                                -- « de l'officine » au poste) pour la rappeler ; aucun patient, employé ni compte
                                'cloud_ecran_editeur_legere_invitations')
          AND p.proargmodes IS NOT NULL AND p.proargmodes[a.n] IN ('o', 't')
          AND a.nom IN ('donnees', 'contenu', 'attendu', 'trouve', 'cle_ligne', 'empreinte_code', 'code', 'empreinte', 'motif_revocation',
                        'motif', 'cible', 'auteur', 'fins_chaine', 'titulaire_id', 'montant_ttc', 'telephone', 'email', 'nom',
                        'empreinte_mot_de_passe', 'ligne', 'ancienne', 'identifiant')),
        'colonne interdite rendue par une fonction des écrans';
    ASSERT (SELECT count(*) FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND has_function_privilege('pharma_cloud_ecrans', p.oid, 'EXECUTE')
            AND p.proname LIKE 'cloud\_ecran\_%'
            -- Fonctions du titulaire (script 032) et des lignes absentes (script 036) comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_titulaire\_%' AND p.proname <> 'cloud_ecran_rattacher'
            AND p.proname NOT LIKE 'cloud\_ecran\_lignes\_absentes%'
            -- Nouveau code avec son action (script 065) : compté par son propre test
            AND p.proname <> 'cloud_ecran_code_avec_action'
            -- Envoi des codes et comptes (script 037) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_facteur\_%'
            -- Remise à zéro d'un mot de passe par l'éditeur (script 038) : comptée par son propre test
            AND p.proname <> 'cloud_ecran_remise_mot_de_passe'
            -- Création d'un compte par l'éditeur (script 039) : comptée par son propre test
            AND p.proname <> 'cloud_ecran_compte_creer'
            -- Import de comptes et durée du mot de passe provisoire (script 040) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_comptes\_%' AND p.proname NOT LIKE 'cloud\_ecran\_provisoire\_%'
            AND p.proname NOT LIKE 'cloud\_ecran\_inactivite\_%'
            -- Noms refusés et référence des référentiels (script 052) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_nomrefuse\_%' AND p.proname NOT LIKE 'cloud\_ecran\_reference\_%'
            -- Dossiers des réseaux par défaut décidés par l'éditeur (script 053) : comptés par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_editeur\_reseau\_%'
            -- Pharmacies de garde (scripts 063 et 064) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_garde\_%'
            -- Tracodex Qarib (script 080) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_vitrine\_%'
            -- Tracodex Qarib « ordonnance et réservation » (script 091) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_patient\_%'
            -- Service matériel (script 102) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_materiel\_%'
            -- Service matériel, commandes (script 103) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_matcommande\_%'
            -- Service matériel, référentiel des marques et modèles (script 104) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_matref\_%'
            -- Service matériel, parc installé et garanties (script 105) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_matparc\_%'
            -- Service matériel, interventions et compte technicien (script 106) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_matinter\_%' AND p.proname NOT LIKE 'cloud\_ecran\_techinter\_%'
            -- Service matériel, demandes des postes (script 108) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_matdemande\_%'
            AND p.proname <> 'cloud_ecran_technicien'
            -- Engagement de confidentialité du technicien (script 132) et rappel de la nomenclature (script 133) : comptées par leurs propres tests
            AND p.proname NOT LIKE 'cloud\_ecran\_techengagement\_%' AND p.proname <> 'cloud_ecran_engagement_techniciens' AND p.proname <> 'cloud_ecran_nomenclature_rappel'
            -- Droit sur les prix d'achat (script 107) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_prixachat\_%'
            -- Journaux avec le motif (script 139, carnet des opérations) : comptés par leur propre test
            AND p.proname NOT IN ('cloud_ecran_mon_journal_motif', 'cloud_ecran_journal_securite_motif', 'cloud_ecran_journaliser_lecture', 'cloud_ecran_journal_canonique_v2')
            -- Listes filtrées (script 089) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_%\_filtre'
            -- Référentiel des wilayas (script 090) : compté par son propre test
            AND p.proname <> 'cloud_ecran_wilayas'
            -- Référentiel des produits au central (script 125, H2-0) : compté par son propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_editeur\_referentiel\_%'
            -- Invitations des postes (script 128, H2-7) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_editeur\_legere\_invitation%'
            -- Version légère (scripts 110 et 111) : comptées par leur propre test
            AND p.proname NOT LIKE 'cloud\_ecran\_legere\_%'
            AND p.proname NOT IN ('cloud_ecran_officine_agrement', 'cloud_ecran_officines_types', 'cloud_ecran_officine_identite', 'cloud_ecran_communes')
            -- Déconnexion avec motif (script 042, seconde signature) : comptée par son propre test
            AND p.oid IS DISTINCT FROM to_regprocedure('public.cloud_ecran_deconnexion(text,text)')) = 27, 'fonctions des écrans : 8 (030) + 19 (031)';
END $$;

-- Données d'essai : deux officines (A active avec un lot, une anomalie et un ordre ; B en attente), un éditeur et un titulaire
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000000032', 'Essai 032 A'), ('bbbbbbbb-0000-0000-0000-000000000032', 'Essai 032 B');
INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
VALUES ('abcdef012345' || repeat('e', 52), 'aaaaaaaa-0000-0000-0000-000000000032', 'principal', '32', now() + interval '1 year'),
       ('fedcba012345' || repeat('f', 52), 'aaaaaaaa-0000-0000-0000-000000000032', 'second', '33', now() + interval '1 year');
INSERT INTO code_activation (empreinte_code, officine_id, serveur, expire_le)
VALUES (repeat('c', 64), 'bbbbbbbb-0000-0000-0000-000000000032', 'principal', now() + interval '1 day');
SET LOCAL ROLE pharma_cloud_api;
SELECT set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000032', true) \g /dev/null
SELECT cloud_appliquer_lot(1, 1, repeat('a', 64), 'sync-v1', convert_to(
    '{"lignes":[{"n":1,"table":"vente","id":"1","op":"creation","donnees":{"id":1,"numero":"T-NOMINATIF032"}}]}', 'UTF8')) \g /dev/null
RESET ROLE;
SELECT set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000032', true) \g /dev/null
INSERT INTO cloud_anomalie_integrite (officine_id, journal, cle_chaine, rang, cle_ligne, nature, detail, attendu, trouve)
VALUES ('aaaaaaaa-0000-0000-0000-000000000032', 'journal_vente', 'global', 7, 'NOMINATIF032', 'chainage_rompu', 'NOMINATIF032', 'NOMINATIF032', 'NOMINATIF032');
INSERT INTO ordre_central (officine_id, type, cible, donnees, auteur, expire_le)
VALUES ('aaaaaaaa-0000-0000-0000-000000000032', 'essai', 'NOMINATIF032', '{"nom":"NOMINATIF032"}', 'NOMINATIF032', now() + interval '7 days');
SELECT set_config('app.officine_id', '', true) \g /dev/null
SELECT cloud_compte_distant_creer('editeur.032', 'Éditeur 032', 'editeur', '$2a$12$' || repeat('a', 53), NULL, 'e032@exemple.invalid', 'tests 032') \g /dev/null
SELECT cloud_compte_distant_creer('titulaire.032', 'Titulaire 032', 'titulaire', '$2a$12$' || repeat('a', 53), NULL, 't032@exemple.invalid', 'tests 032') \g /dev/null
UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant IN ('editeur.032', 'titulaire.032');
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('e', 64), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'editeur.032';
INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le)
SELECT repeat('d', 64), id, 'ouverte', now() + interval '2 hours' FROM compte_distant WHERE identifiant = 'titulaire.032';

SET LOCAL ROLE pharma_cloud_ecrans;
-- Rien sans session ; rien pour un titulaire (écrans de l'éditeur) ; titulaire sans officine rattachée : ouverture refusée
DO $$ BEGIN
    BEGIN PERFORM cloud_ecran_officines(repeat('0', 64), NULL, NULL, 1, 20); RAISE EXCEPTION 'liste sans session';
    EXCEPTION WHEN invalid_authorization_specification THEN NULL; END;
    BEGIN PERFORM cloud_ecran_officines(repeat('d', 64), NULL, NULL, 1, 20); RAISE EXCEPTION 'liste pour un titulaire';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    ASSERT NOT cloud_ecran_ouvrir(repeat('d', 64), 'aaaaaaaa-0000-0000-0000-000000000032'), 'titulaire sans rattachement : refus';
    -- Officine posée à la main : les fonctions revérifient le jeton
    PERFORM set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000000032', true);
    BEGIN PERFORM cloud_ecran_lots(repeat('d', 64)); RAISE EXCEPTION 'lots pour un titulaire';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN PERFORM cloud_ecran_lots(repeat('0', 64)); RAISE EXCEPTION 'lots sans session';
    EXCEPTION WHEN invalid_authorization_specification THEN NULL; END;
    PERFORM set_config('app.officine_id', '', true);
    BEGIN PERFORM cloud_ecran_fiche(repeat('e', 64)); RAISE EXCEPTION 'fiche sans officine ouverte';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    ASSERT NOT cloud_ecran_ouvrir(repeat('e', 64), gen_random_uuid()), 'officine inconnue : refus';
END $$;

-- Liste : filtre, état, page, total
DO $$
DECLARE r record;
BEGIN
    SELECT * INTO r FROM cloud_ecran_officines(repeat('e', 64), 'essai 032 a', 'toutes', 1, 20) WHERE id IS NOT NULL;
    ASSERT r.libelle = 'Essai 032 A' AND r.etat = 'active' AND r.total = 1, 'filtre sur le libellé (casse ignorée)';
    ASSERT r.dernier_lot = 1 AND r.derniere_epoque = 1 AND r.anomalies = 1 AND NOT r.chargement_en_cours, 'éléments cloisonnés lus officine par officine';
    ASSERT r.echeance_certificat > now() AND NOT r.en_retard, 'échéance et retard';
    ASSERT (SELECT etat FROM cloud_ecran_officines(repeat('e', 64), 'Essai 032 B', 'en_attente', 1, 20) WHERE id IS NOT NULL) = 'en_attente', 'état en attente';
    ASSERT (SELECT count(*) FROM cloud_ecran_officines(repeat('e', 64), 'Essai 032', 'partie', 1, 20) WHERE id IS NOT NULL) = 0, 'aucune officine partie';
    ASSERT (SELECT total FROM cloud_ecran_officines(repeat('e', 64), 'Essai 032', 'partie', 1, 20)) = 0, 'page vide : total quand même';
    ASSERT (SELECT count(*) FROM cloud_ecran_officines(repeat('e', 64), 'Essai 032', NULL, 2, 10) WHERE id IS NOT NULL) = 0, 'page 2 vide';
    ASSERT current_setting('app.officine_id', true) = '', 'officine courante rendue après la liste';
    BEGIN PERFORM cloud_ecran_officines(repeat('e', 64), NULL, 'nimporte', 1, 20); RAISE EXCEPTION 'état inconnu accepté';
    EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
END $$;

-- Fiche de A : chaque sous-rubrique, aucune valeur interdite
DO $$
DECLARE tout text;
BEGIN
    ASSERT cloud_ecran_ouvrir(repeat('e', 64), 'aaaaaaaa-0000-0000-0000-000000000032'), 'ouverture par la base';
    ASSERT current_setting('app.officine_id') = 'aaaaaaaa-0000-0000-0000-000000000032', 'officine posée par la base';
    ASSERT (SELECT count(*) FROM cloud_ecran_lots(repeat('e', 64))) = 1, 'lot de A';
    ASSERT (SELECT count(*) FROM cloud_ecran_certificats(repeat('e', 64))) = 2, 'certificats de A';
    ASSERT (SELECT empreinte_courte FROM cloud_ecran_certificats(repeat('e', 64)) WHERE serveur = 'principal') = 'abcdef012345', 'début d''empreinte';
    ASSERT (SELECT count(*) FROM cloud_ecran_anomalies(repeat('e', 64), 1, 20)) = 1, 'anomalie de A';
    ASSERT (SELECT count(*) FROM cloud_ecran_ordres(repeat('e', 64), 1, 20)) = 1, 'ordre de A';
    ASSERT (SELECT count(*) FROM cloud_ecran_epoques(repeat('e', 64))) = 1, 'époque de A';
    ASSERT (SELECT count(*) FROM cloud_ecran_codes_activation(repeat('e', 64))) = 0, 'aucun code de B vu depuis A';
    SELECT concat_ws(' ', (SELECT string_agg(f::text, ' ') FROM cloud_ecran_fiche(repeat('e', 64)) f),
                     (SELECT string_agg(c::text, ' ') FROM cloud_ecran_certificats(repeat('e', 64)) c),
                     (SELECT string_agg(l::text, ' ') FROM cloud_ecran_lots(repeat('e', 64)) l),
                     (SELECT string_agg(a::text, ' ') FROM cloud_ecran_anomalies(repeat('e', 64), 1, 20) a),
                     (SELECT string_agg(o::text, ' ') FROM cloud_ecran_ordres(repeat('e', 64), 1, 20) o),
                     (SELECT string_agg(j::text, ' ') FROM cloud_ecran_journal_securite(repeat('e', 64), 1, 20) j),
                     (SELECT string_agg(x::text, ' ') FROM cloud_ecran_chargements(repeat('e', 64)) x),
                     (SELECT string_agg(x::text, ' ') FROM cloud_ecran_volumes(repeat('e', 64)) x),
                     (SELECT string_agg(x::text, ' ') FROM cloud_ecran_integrite_chaines(repeat('e', 64)) x),
                     (SELECT string_agg(x::text, ' ') FROM cloud_ecran_restaurations(repeat('e', 64)) x),
                     (SELECT string_agg(x::text, ' ') FROM cloud_ecran_changements_epoque(repeat('e', 64)) x)) INTO tout;
    ASSERT tout NOT LIKE '%NOMINATIF032%', 'valeur interdite rendue : ' || left(tout, 300);
    ASSERT tout NOT LIKE '%' || repeat('e', 52) || '%', 'empreinte complète d''un certificat rendue';
    -- Une autre officine ouverte : rien de A
    ASSERT cloud_ecran_ouvrir(repeat('e', 64), 'bbbbbbbb-0000-0000-0000-000000000032'), 'ouverture de B';
    ASSERT (SELECT count(*) FROM cloud_ecran_lots(repeat('e', 64))) = 0, 'B : aucun lot de A';
    ASSERT (SELECT count(*) FROM cloud_ecran_anomalies(repeat('e', 64), 1, 20)) = 0, 'B : aucune anomalie de A';
    ASSERT (SELECT count(*) FROM cloud_ecran_codes_activation(repeat('e', 64))) = 1, 'B : son code (sans le code)';
END $$;

-- Actions : un code d'action d'abord
DO $$ BEGIN
    ASSERT (SELECT statut FROM cloud_ecran_creer_code(repeat('e', 64), 'action', repeat('b', 64), 'fichier')) = 'envoye', 'code d''action';
    -- Créer une officine : contrôles de saisie AVANT le code (aucun essai consommé)
    ASSERT (SELECT statut FROM cloud_ecran_creer_officine(repeat('e', 64), repeat('b', 64), 'bref', 'Nouvelle 032', 'Nouvelle 032', 'principal', repeat('1', 64))) = 'motif', 'motif trop court';
    ASSERT (SELECT statut FROM cloud_ecran_creer_officine(repeat('e', 64), repeat('b', 64), 'Ouverture du réseau', 'Nouvelle 032', 'Nouvelle', 'principal', repeat('1', 64))) = 'confirmation', 'confirmation fausse';
    ASSERT (SELECT statut FROM cloud_ecran_creer_officine(repeat('e', 64), repeat('b', 64), 'Ouverture du réseau', 'Nouvelle 032', 'Nouvelle 032', 'tiers', repeat('1', 64))) = 'serveur', 'serveur inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_creer_officine(repeat('e', 64), repeat('f', 64), 'Ouverture du réseau', 'Nouvelle 032', 'Nouvelle 032', 'principal', repeat('1', 64))) = 'faux', 'code faux';
    ASSERT (SELECT statut FROM cloud_ecran_creer_officine(repeat('e', 64), repeat('b', 64), 'Ouverture du réseau', 'Nouvelle 032', 'Nouvelle 032', 'principal', repeat('1', 64))) = 'ok', 'officine créée';
    ASSERT (SELECT statut FROM cloud_ecran_creer_officine(repeat('e', 64), repeat('b', 64), 'Ouverture du réseau', 'Nouvelle 032 bis', 'Nouvelle 032 bis', 'principal', repeat('2', 64))) = 'aucun', 'code à usage unique';
END $$;
RESET ROLE;
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM code_activation a JOIN officine o ON o.id = a.officine_id WHERE o.libelle = 'Nouvelle 032' AND a.empreinte_code = repeat('1', 64)
            AND a.serveur = 'principal' AND a.expire_le > now() + interval '23 hours') = 1, 'code d''activation de 24 h';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'officine_creee_ecran' AND detail LIKE '%Ouverture du réseau%'), 'journal de sécurité avec le motif';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'officine_creee_ecran' AND resultat = 'ok' AND objet = 'principal'), 'journal des accès';
    ASSERT EXISTS (SELECT 1 FROM journal_acces_distant WHERE evenement = 'officine_creee_ecran' AND resultat = 'refus' AND objet = 'faux'), 'refus journalisé';
    ASSERT (SELECT premiere_rupture FROM cloud_ecran_verifier_journal_acces()) IS NULL, 'chaîne intacte';
END $$;

SET LOCAL ROLE pharma_cloud_ecrans;
DO $$ BEGIN
    PERFORM cloud_ecran_creer_code(repeat('e', 64), 'action', repeat('b', 64), 'fichier');
    PERFORM cloud_ecran_ouvrir(repeat('e', 64), 'aaaaaaaa-0000-0000-0000-000000000032');
    -- Nouveau code d'activation : confirmation par le nom de l'officine
    ASSERT (SELECT statut FROM cloud_ecran_nouveau_code_activation(repeat('e', 64), repeat('b', 64), 'Poste remplacé', 'Essai 032', 'second', repeat('3', 64))) = 'confirmation', 'nom à ressaisir';
    ASSERT (SELECT statut FROM cloud_ecran_nouveau_code_activation(repeat('e', 64), repeat('b', 64), 'Poste remplacé', 'Essai 032 A', 'second', repeat('3', 64))) = 'ok', 'nouveau code';
    -- Révoquer un certificat : confirmation par le début d'empreinte
    PERFORM cloud_ecran_creer_code(repeat('e', 64), 'action', repeat('b', 64), 'fichier');
    ASSERT (SELECT statut FROM cloud_ecran_revoquer_certificat(repeat('e', 64), repeat('b', 64), 'Poste volé', '000000000000', '000000000000')) = 'inconnu', 'certificat inconnu';
    ASSERT (SELECT statut FROM cloud_ecran_revoquer_certificat(repeat('e', 64), repeat('b', 64), 'Poste volé', 'abcdef012345', 'abcdef01234')) = 'confirmation', 'empreinte à ressaisir';
    ASSERT (SELECT statut FROM cloud_ecran_revoquer_certificat(repeat('e', 64), repeat('b', 64), 'Poste volé', 'abcdef012345', 'ABCDEF012345')) = 'ok', 'certificat révoqué';
    -- Révoquer un serveur
    PERFORM cloud_ecran_creer_code(repeat('e', 64), 'action', repeat('b', 64), 'fichier');
    ASSERT (SELECT statut FROM cloud_ecran_revoquer_serveur(repeat('e', 64), repeat('b', 64), 'Serveur retiré', 'principal', 'Essai 032 A')) = 'inconnu', 'plus de certificat valable sur principal';
    ASSERT (SELECT revoques FROM cloud_ecran_revoquer_serveur(repeat('e', 64), repeat('b', 64), 'Serveur retiré', 'second', 'Essai 032 A')) = 1, 'serveur révoqué';
END $$;
RESET ROLE;
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM certificat WHERE officine_id = 'aaaaaaaa-0000-0000-0000-000000000032' AND revoque_le IS NOT NULL) = 2, 'deux certificats révoqués';
    ASSERT (SELECT motif_revocation FROM certificat WHERE empreinte LIKE 'abcdef012345%') = 'écran éditeur : Poste volé', 'motif de révocation gardé';
    ASSERT EXISTS (SELECT 1 FROM journal_securite WHERE evenement = 'revocation' AND detail LIKE 'serveur second : écran éditeur : Serveur retiré%'), 'révocation du serveur au journal';
    ASSERT (SELECT count(*) FROM code_activation WHERE officine_id = 'aaaaaaaa-0000-0000-0000-000000000032' AND serveur = 'second') = 1, 'code du second serveur';
    ASSERT (SELECT premiere_rupture FROM cloud_ecran_verifier_journal_acces()) IS NULL, 'chaîne intacte après les actions';
END $$;

-- Mon journal : les accès du compte seulement
SET LOCAL ROLE pharma_cloud_ecrans;
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM cloud_ecran_mon_journal(repeat('e', 64), 1, 100)) >= 10, 'mon journal';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_ecran_mon_journal(repeat('d', 64), 1, 100) WHERE evenement LIKE '%ecran'), 'le titulaire ne voit pas les actions de l''éditeur';
END $$;
RESET ROLE;

ROLLBACK;
\echo '031 : tous réussis'
