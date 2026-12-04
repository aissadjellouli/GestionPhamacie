-- =====================================================================
-- Tests du script 212 (Tracodex Qarib, ordonnance et réservation : réception locale des ordonnances) et de son retour arrière, en
-- transaction ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 001 à 211 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/212_ordonnances_patients_reception_locale_tests.sql
-- Rejeu sans erreur ; aucune ligne créée ; accord incomplet refusé, accord d'un non-titulaire refusé par la base, jamais actif sans accord ;
-- validité d'une réservation (2 h à 48 h) ; clé publique : forme, point, identifiant dérivé de la clé, une seule clé en service ; ordonnance
-- reçue : forme, 7 jours au plus, enveloppe présente tant que le dossier n'est pas effacé, effacement immédiat et purge ; journal des ouvertures
-- en ajout seul ; file de rattrapage ; classement sync_table ; droits ; aller, retour, aller.
-- Données fabriquées (aucune donnée réelle), annulées avec la transaction. Clé de test : celle des vecteurs docs/qarib-vecteurs-enveloppe-v1.json.
-- =====================================================================
BEGIN;

\ir ../212_ordonnances_patients_reception_locale.sql
\ir ../212_ordonnances_patients_reception_locale.sql

DO $$ BEGIN
    ASSERT (SELECT count(*) FROM patient_reglage) = 0 AND (SELECT count(*) FROM patient_cle) = 0 AND (SELECT count(*) FROM patient_ordonnance_locale) = 0
           AND (SELECT count(*) FROM patient_ordonnance_ouverture) = 0 AND (SELECT count(*) FROM patient_retrait_local) = 0, 'aucune ligne créée par le script';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table LIKE 'patient\_%' AND sens = 'montante') = 2, 'deux tables montantes (réglage, clé publique)';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table IN ('patient_ordonnance_locale', 'patient_ordonnance_ouverture', 'patient_retrait_local') AND sens = 'jamais') = 3,
           'trois tables locales classées « jamais »';
    ASSERT (SELECT cle_colonnes FROM sync_table WHERE nom_table = 'patient_cle') = '{cle_id}', 'clé de la clé publique';
    ASSERT (SELECT count(*) FROM information_schema.columns WHERE table_name IN ('patient_reglage', 'patient_cle') AND column_name = 'officine_id' AND data_type = 'uuid') = 2,
           'code officine sur les deux tables montantes';
    ASSERT (SELECT count(*) FROM permission WHERE code IN ('patients.consulter', 'patients.juger', 'patients.signaler', 'patients.completer', 'patients.retirer', 'patients.activer')) = 6,
           'six droits';
    ASSERT (SELECT count(DISTINCT rp.permission_code) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE r.code = 'titulaire' AND rp.permission_code LIKE 'patients.%') = 6, 'six droits au titulaire';
    ASSERT (SELECT count(DISTINCT r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id WHERE rp.permission_code = 'patients.juger') = 2,
           'titulaire et pharmacien assistant seulement';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_trigger t WHERE t.tgrelid IN ('patient_ordonnance_locale'::regclass, 'patient_retrait_local'::regclass) AND NOT t.tgisinternal),
           'aucun déclencheur de sortie sur les tables locales';
END $$;

-- Employé non titulaire fabriqué
INSERT INTO utilisateur (nom_complet, identifiant, mot_de_passe_hash, role_id)
SELECT 'Essai 212', 'essai212', 'x', r.id FROM role r WHERE NOT r.systeme ORDER BY r.id LIMIT 1;
SELECT (SELECT u.id FROM utilisateur u JOIN role r ON r.id = u.role_id WHERE r.systeme AND u.actif ORDER BY u.id LIMIT 1) AS titulaire,
       (SELECT id FROM utilisateur WHERE identifiant = 'essai212') AS employe \gset
-- Les variables psql ne se développent pas dans les blocs DO : copiées en réglages de session
SELECT set_config('t.titulaire', :'titulaire', false), set_config('t.employe', :'employe', false) \gset

-- ---- Réglage et accord ----
DO $$ BEGIN
    BEGIN INSERT INTO patient_reglage (id) VALUES (2); RAISE EXCEPTION 'deuxième ligne acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO patient_reglage (delai_retrait_minutes) VALUES (119); RAISE EXCEPTION '119 minutes acceptées'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO patient_reglage (delai_retrait_minutes) VALUES (2881); RAISE EXCEPTION '2881 minutes acceptées'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO patient_reglage (reserve_boites) VALUES (1000); RAISE EXCEPTION 'réserve de 1000 acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO patient_reglage (active) VALUES (true); RAISE EXCEPTION 'actif sans accord accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO patient_reglage (accord) VALUES (true); RAISE EXCEPTION 'accord sans charte accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO patient_reglage (charte_version, charte_empreinte) VALUES (1, 'ABC'); RAISE EXCEPTION 'empreinte invalide acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
END $$;

DO $$ BEGIN
    BEGIN
        INSERT INTO patient_reglage (accord, charte_version, charte_empreinte, accord_le, accord_par)
        VALUES (true, 1, repeat('a', 64), now(), current_setting('t.employe')::bigint);
        RAISE EXCEPTION 'accord d''un non-titulaire accepté';
    EXCEPTION WHEN SQLSTATE 'P0001' THEN NULL; END;
END $$;
INSERT INTO patient_reglage (accord, active, charte_version, charte_empreinte, accord_le, accord_par)
VALUES (true, true, 1, repeat('a', 64), now(), :titulaire);
DO $$ BEGIN
    ASSERT (SELECT delai_retrait_minutes FROM patient_reglage) = 1440, 'validité par défaut 24 h';
    ASSERT (SELECT reserve_boites FROM patient_reglage) IS NULL, 'réserve vide par défaut';
END $$;

-- ---- Clé publique ----
DO $$ BEGIN
    BEGIN INSERT INTO patient_cle (cle_id, cle_publique, version) VALUES ('0000000000000000', 'court', 1); RAISE EXCEPTION 'clé trop courte acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    -- Bonne forme, mais identifiant qui ne vient pas de la clé
    BEGIN INSERT INTO patient_cle (cle_id, cle_publique, version) VALUES ('0000000000000000', 'BFFcPW6545a5BNP-yn9U_c0MwemXvzddylFa0KbDtANfRTa-OlDzGPv5pUdZAqIhUCvvDVfgjFOyzApW8X2fk1Q', 1);
        RAISE EXCEPTION 'identifiant faux accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    -- Premier octet différent de 0x04 (point compressé)
    BEGIN INSERT INTO patient_cle (cle_id, cle_publique, version) VALUES ('0000000000000000', 'AFFcPW6545a5BNP-yn9U_c0MwemXvzddylFa0KbDtANfRTa-OlDzGPv5pUdZAqIhUCvvDVfgjFOyzApW8X2fk1Q', 1);
        RAISE EXCEPTION 'point non 0x04 accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
END $$;
INSERT INTO patient_cle (cle_id, cle_publique, version, cree_par)
VALUES ('4269889431e31319', 'BFFcPW6545a5BNP-yn9U_c0MwemXvzddylFa0KbDtANfRTa-OlDzGPv5pUdZAqIhUCvvDVfgjFOyzApW8X2fk1Q', 1, :titulaire);
DO $$ BEGIN
    -- Une seule clé en service : une 2e clé n'est acceptée qu'après le retrait de la 1re (version et identifiant distincts)
    BEGIN INSERT INTO patient_cle (cle_id, cle_publique, version) VALUES ('0000000000000001', 'x', 2); RAISE EXCEPTION 'forme ignorée'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO patient_cle (cle_id, cle_publique, version) VALUES ('4269889431e31319', 'BFFcPW6545a5BNP-yn9U_c0MwemXvzddylFa0KbDtANfRTa-OlDzGPv5pUdZAqIhUCvvDVfgjFOyzApW8X2fk1Q', 2);
        RAISE EXCEPTION 'même clé acceptée deux fois'; EXCEPTION WHEN unique_violation THEN NULL; END;
END $$;

-- ---- Ordonnance reçue ----
INSERT INTO patient_ordonnance_locale (dossier_id, rang_choix, cle_id, pseudonyme, prenom, enveloppe, enveloppe_empreinte, taille_octets, efface_avant)
VALUES ('D-001', 1, '4269889431e31319', 'Patient 4F2A', 'Fatima', decode(repeat('ab', 150), 'hex'), repeat('b', 64), 150, now() + interval '3 days');
DO $$ BEGIN
    ASSERT (SELECT etat FROM patient_ordonnance_locale WHERE dossier_id = 'D-001') = 'a_juger', 'état de départ « à juger »';
    BEGIN INSERT INTO patient_ordonnance_locale (dossier_id, rang_choix, cle_id, pseudonyme, prenom, enveloppe, enveloppe_empreinte, taille_octets, efface_avant)
        VALUES ('D-001', 1, '4269889431e31319', 'P', 'F', decode(repeat('ab', 150), 'hex'), repeat('b', 64), 150, now() + interval '1 day');
        RAISE EXCEPTION 'dossier en double accepté'; EXCEPTION WHEN unique_violation THEN NULL; END;
    -- Plus de 7 jours : refusé
    BEGIN INSERT INTO patient_ordonnance_locale (dossier_id, rang_choix, cle_id, pseudonyme, prenom, enveloppe, enveloppe_empreinte, taille_octets, efface_avant)
        VALUES ('D-002', 1, '4269889431e31319', 'P', 'F', decode(repeat('ab', 150), 'hex'), repeat('b', 64), 150, now() + interval '7 days 1 minute');
        RAISE EXCEPTION 'effacement à plus de 7 jours accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    -- Identifiant de dossier invalide, rang 4, clé inconnue, taille incohérente
    BEGIN INSERT INTO patient_ordonnance_locale (dossier_id, rang_choix, cle_id, pseudonyme, prenom, enveloppe, enveloppe_empreinte, taille_octets, efface_avant)
        VALUES ('D 3;', 1, '4269889431e31319', 'P', 'F', decode(repeat('ab', 150), 'hex'), repeat('b', 64), 150, now() + interval '1 day');
        RAISE EXCEPTION 'dossier invalide accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO patient_ordonnance_locale (dossier_id, rang_choix, cle_id, pseudonyme, prenom, enveloppe, enveloppe_empreinte, taille_octets, efface_avant)
        VALUES ('D-004', 4, '4269889431e31319', 'P', 'F', decode(repeat('ab', 150), 'hex'), repeat('b', 64), 150, now() + interval '1 day');
        RAISE EXCEPTION 'rang 4 accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN INSERT INTO patient_ordonnance_locale (dossier_id, rang_choix, cle_id, pseudonyme, prenom, enveloppe, enveloppe_empreinte, taille_octets, efface_avant)
        VALUES ('D-005', 1, '0000000000000000', 'P', 'F', decode(repeat('ab', 150), 'hex'), repeat('b', 64), 150, now() + interval '1 day');
        RAISE EXCEPTION 'clé inconnue acceptée'; EXCEPTION WHEN foreign_key_violation THEN NULL; END;
    BEGIN INSERT INTO patient_ordonnance_locale (dossier_id, rang_choix, cle_id, pseudonyme, prenom, enveloppe, enveloppe_empreinte, taille_octets, efface_avant)
        VALUES ('D-006', 1, '4269889431e31319', 'P', 'F', decode(repeat('ab', 150), 'hex'), repeat('b', 64), 151, now() + interval '1 day');
        RAISE EXCEPTION 'taille incohérente acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    -- Verrou : les trois colonnes ensemble ou aucune
    BEGIN UPDATE patient_ordonnance_locale SET pris_par = current_setting('t.employe')::bigint WHERE dossier_id = 'D-001'; RAISE EXCEPTION 'prise incomplète acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    -- Un état « effacee » sans enveloppe, une enveloppe sans cet état : cohérence exigée
    BEGIN UPDATE patient_ordonnance_locale SET enveloppe = NULL WHERE dossier_id = 'D-001'; RAISE EXCEPTION 'enveloppe retirée sans effacement'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN UPDATE patient_ordonnance_locale SET motif_refus = 'illisible' WHERE dossier_id = 'D-001'; RAISE EXCEPTION 'motif sans jugement accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN UPDATE patient_ordonnance_locale SET jugement = 'non_conforme', motif_refus = 'trafic' WHERE dossier_id = 'D-001'; RAISE EXCEPTION 'motif inconnu accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
END $$;
UPDATE patient_ordonnance_locale SET etat = 'prise', pris_par = :employe, pris_le = now(), prise_jusqua = now() + interval '15 minutes' WHERE dossier_id = 'D-001';

-- Effacement immédiat : l'enveloppe disparaît, la ligne reste, la prise est levée
DO $$ BEGIN
    ASSERT patient_ordonnance_effacer('D-001'), 'effacement : vrai la première fois';
    ASSERT NOT patient_ordonnance_effacer('D-001'), 'effacement : faux la seconde fois';
    ASSERT NOT patient_ordonnance_effacer('inconnu'), 'effacement : faux pour un dossier inconnu';
    ASSERT (SELECT enveloppe IS NULL AND etat = 'effacee' AND efface_le IS NOT NULL AND pris_par IS NULL FROM patient_ordonnance_locale WHERE dossier_id = 'D-001'),
           'enveloppe effacée, état « effacee », prise levée';
END $$;

-- Purge : échéance dépassée effacée ; ligne effacée depuis plus de 30 jours supprimée ; ligne à venir intacte
INSERT INTO patient_ordonnance_locale (dossier_id, rang_choix, cle_id, pseudonyme, prenom, enveloppe, enveloppe_empreinte, taille_octets, recu_le, efface_avant)
VALUES ('D-ECHUE', 2, '4269889431e31319', 'Patient 1', 'Samir', decode(repeat('cd', 120), 'hex'), repeat('c', 64), 120, now() - interval '8 days', now() - interval '1 day'),
       ('D-VIVANTE', 1, '4269889431e31319', 'Patient 2', 'Nadia', decode(repeat('ef', 120), 'hex'), repeat('d', 64), 120, now(), now() + interval '7 days');
DO $$ BEGIN
    ASSERT patient_ordonnance_purger() = 1, 'purge : une enveloppe échue effacée';
    ASSERT (SELECT etat FROM patient_ordonnance_locale WHERE dossier_id = 'D-ECHUE') = 'effacee', 'échue : effacée';
    ASSERT (SELECT enveloppe IS NOT NULL FROM patient_ordonnance_locale WHERE dossier_id = 'D-VIVANTE'), 'à venir : intacte';
    ASSERT patient_ordonnance_purger() = 0, 'purge rejouée : rien de plus';
    -- 31 jours plus tard : la ligne vivante est échue (effacée), les lignes effacées depuis plus de 30 jours sont supprimées
    ASSERT patient_ordonnance_purger(now() + interval '31 days') = 1, 'purge à 31 jours : la dernière enveloppe effacée';
    ASSERT NOT EXISTS (SELECT 1 FROM patient_ordonnance_locale WHERE dossier_id IN ('D-001', 'D-ECHUE')), 'lignes effacées depuis plus de 30 jours supprimées';
    ASSERT (SELECT etat FROM patient_ordonnance_locale WHERE dossier_id = 'D-VIVANTE') = 'effacee', 'la ligne effacée la veille reste';
END $$;

-- ---- Journal des ouvertures : ajout seul ----
INSERT INTO patient_ordonnance_ouverture (dossier_id, utilisateur_id, poste, action) VALUES ('D-VIVANTE', :titulaire, 'POSTE1', 'ouverture');
DO $$ BEGIN
    BEGIN UPDATE patient_ordonnance_ouverture SET action = 'effacement'; RAISE EXCEPTION 'modification acceptée'; EXCEPTION WHEN SQLSTATE 'P0001' THEN NULL; END;
    BEGIN DELETE FROM patient_ordonnance_ouverture; RAISE EXCEPTION 'suppression acceptée'; EXCEPTION WHEN SQLSTATE 'P0001' THEN NULL; END;
    BEGIN TRUNCATE patient_ordonnance_ouverture; RAISE EXCEPTION 'vidage accepté'; EXCEPTION WHEN SQLSTATE 'P0001' THEN NULL; END;
    BEGIN INSERT INTO patient_ordonnance_ouverture (dossier_id, utilisateur_id, action) VALUES ('D-VIVANTE', 1, 'copie'); RAISE EXCEPTION 'action inconnue acceptée'; EXCEPTION WHEN check_violation THEN NULL; END;
    ASSERT (SELECT count(*) FROM patient_ordonnance_ouverture) = 1, 'une entrée';
END $$;

-- ---- File de rattrapage ----
DO $$ BEGIN
    BEGIN INSERT INTO patient_retrait_local (reservation_id, vente_id, utilisateur_id) VALUES ('R-1', -1, 1); RAISE EXCEPTION 'vente inconnue acceptée'; EXCEPTION WHEN foreign_key_violation THEN NULL; END;
    BEGIN INSERT INTO patient_retrait_local (reservation_id, vente_id, utilisateur_id) SELECT 'bad id', id, 1 FROM vente LIMIT 1; RAISE EXCEPTION 'identifiant invalide accepté'; EXCEPTION WHEN check_violation THEN NULL; END;
END $$;

-- ---- Retour arrière (rejouable), puis aller de nouveau ----
\ir ../retour/212_ordonnances_patients_reception_locale_retour.sql
\ir ../retour/212_ordonnances_patients_reception_locale_retour.sql
DO $$ BEGIN
    ASSERT to_regclass('patient_reglage') IS NULL AND to_regclass('patient_cle') IS NULL AND to_regclass('patient_ordonnance_locale') IS NULL
       AND to_regclass('patient_ordonnance_ouverture') IS NULL AND to_regclass('patient_retrait_local') IS NULL, 'retour : cinq tables retirées';
    ASSERT to_regprocedure('patient_ordonnance_purger(timestamptz)') IS NULL AND to_regprocedure('patient_ordonnance_effacer(text)') IS NULL, 'retour : fonctions retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table LIKE 'patient\_%'), 'retour : sync_table nettoyée';
    ASSERT NOT EXISTS (SELECT 1 FROM permission WHERE code LIKE 'patients.%'), 'retour : droits retirés';
    ASSERT to_regclass('vitrine_diffusion_locale') IS NOT NULL, 'retour : tables du 209 intactes';
END $$;
\ir ../212_ordonnances_patients_reception_locale.sql
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM patient_reglage) = 0 AND (SELECT count(*) FROM patient_cle) = 0, 'aller après retour : aucune ligne';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table LIKE 'patient\_%') = 5, 'aller après retour : classement rétabli';
    ASSERT (SELECT count(*) FROM permission WHERE code LIKE 'patients.%') = 6, 'aller après retour : droits rétablis';
END $$;

\echo 'Tests 212 : OK (transaction annulée)'
ROLLBACK;
