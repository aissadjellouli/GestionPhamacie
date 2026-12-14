-- Tests du 009 (transaction annulée) : carnet des opérations écrit par la base (compte, consentement, ordonnance, demande), origine et motif
-- précisés par la transaction, empreinte HMAC seulement, ajout seul (mise à jour, suppression, TRUNCATE refusés), droits du rôle applicatif
-- (insertion seule), purge désactivée par défaut puis active sur les seules lignes échues, rejeu sans ligne en double, retour puis aller.
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;
\ir ../009_carnet_operations.sql
CREATE TEMP TABLE t009_avant AS SELECT count(*) AS n FROM journal_operation WHERE operation = 'carnet_reglage';
\ir ../009_carnet_operations.sql
DO $t$ BEGIN
    IF (SELECT count(*) FROM journal_operation WHERE operation = 'carnet_reglage') <> (SELECT n FROM t009_avant) THEN RAISE EXCEPTION '009 : le rejeu écrit au carnet'; END IF;
    IF (SELECT purge_active FROM reglage_carnet WHERE id = 1) IS NOT FALSE OR (SELECT conservation_annees FROM reglage_carnet WHERE id = 1) <> 6 THEN
        RAISE EXCEPTION '009 : purge non désactivée par défaut ou durée proposée absente';
    END IF;
    INSERT INTO texte_consentement (type, version, langue, texte, empreinte) VALUES ('compte', 'essai-009', 'fr', 'Texte d''essai 009', repeat('0', 64));
END $t$;
CREATE TEMP TABLE t009 (cle text PRIMARY KEY, id uuid NOT NULL);
INSERT INTO t009 VALUES ('compte', gen_random_uuid()), ('ordonnance', gen_random_uuid()), ('ordonnance2', gen_random_uuid()), ('lien', gen_random_uuid()), ('depot', gen_random_uuid());
GRANT SELECT ON t009 TO qarib_patient_app;

-- Le service (rôle applicatif) travaille : la base écrit le carnet
SET LOCAL ROLE qarib_patient_app;
DO $t$
DECLARE c uuid := (SELECT id FROM t009 WHERE cle = 'compte'); o uuid := (SELECT id FROM t009 WHERE cle = 'ordonnance'); o2 uuid := (SELECT id FROM t009 WHERE cle = 'ordonnance2');
        l uuid := (SELECT id FROM t009 WHERE cle = 'lien'); d uuid := (SELECT id FROM t009 WHERE cle = 'depot');
BEGIN
    PERFORM set_config('qarib.origine', 'patient', true), set_config('qarib.motif', 'inscription', true);
    INSERT INTO compte (id, pseudonyme, telephone_chiffre, telephone_hmac, prenom, langue, etat, cree_le, derniere_activite_le)
    VALUES (c, md5(c::text), decode(repeat('00', 40), 'hex'), decode(repeat('ab', 32), 'hex'), 'Essai', 'fr', 'a_activer', now(), now());
    INSERT INTO consentement (compte_id, type, version, langue) VALUES (c, 'compte', 'essai-009', 'fr');
    PERFORM set_config('qarib.origine', 'comptoir', true), set_config('qarib.motif', 'activation_comptoir', true), set_config('qarib.destinataire', 'officine-essai', true);
    UPDATE compte SET etat = 'actif' WHERE id = c;
    PERFORM set_config('qarib.origine', 'patient', true), set_config('qarib.motif', 'retrait_patient', true), set_config('qarib.destinataire', '', true);
    UPDATE consentement SET retire_le = now() WHERE compte_id = c;
    UPDATE consentement SET retire_le = now() WHERE compte_id = c;   -- déjà retiré : aucune seconde ligne
    PERFORM set_config('qarib.motif', 'depot_ordonnance', true);
    INSERT INTO ordonnance (id, compte_id, nb_pages, version_ordonnance, version_avertissement, cree_le, efface_avant) VALUES (o, c, 1, 'v1', 'v1', now(), now() + interval '7 days');
    INSERT INTO ordonnance_choix (ordonnance_id, ordre, officine_id, taille, morceaux) VALUES (o, 1, 'officine-a', 200, 1), (o, 2, 'officine-b', 200, 1);
    UPDATE ordonnance SET statut = 'complete', complete_le = now() WHERE id = o;
    INSERT INTO ordonnance (id, compte_id, nb_pages, version_ordonnance, version_avertissement, cree_le, efface_avant) VALUES (o2, c, 1, 'v1', 'v1', now(), now() + interval '7 days');
    PERFORM set_config('qarib.origine', 'relais', true), set_config('qarib.motif', 'accuse_central', true);
    UPDATE ordonnance SET statut = 'relevee', releve_le = now() WHERE id = o;
    PERFORM set_config('qarib.origine', 'entretien', true), set_config('qarib.motif', 'conservation_7_jours', true);
    UPDATE ordonnance SET statut = 'effacee', efface_le = now() WHERE id = o;
    PERFORM set_config('qarib.motif', 'envoi_incomplet', true);
    DELETE FROM ordonnance WHERE id = o2;
    -- Motif mal formé : ignoré, l'opération passe (motif par défaut)
    PERFORM set_config('qarib.origine', 'inconnue', true), set_config('qarib.motif', 'Motif Libre !', true);
    INSERT INTO lien_demande (id, jeton_sha256, code_empreinte, indice, cle_id, cle_publique, expire_le)
    VALUES (l, sha256('j009'::bytea), repeat('a', 64), 'p***@exemple.dz', repeat('b', 16), repeat('C', 87), now() + interval '7 days');
    PERFORM set_config('qarib.origine', 'demandeur', true), set_config('qarib.motif', 'depot_demande', true);
    INSERT INTO demande_depot (id, lien_id, secret_sha256, formule, champs, version_consentement, taille, morceaux)
    VALUES (d, l, sha256('s'::bytea), 'legere', '{"nom":"Essai"}', 'v1', 200, 1);
    UPDATE demande_depot SET statut = 'complete', complete_le = now() WHERE id = d;
    PERFORM set_config('qarib.origine', 'relais', true), set_config('qarib.motif', 'accuse_central', true);
    DELETE FROM demande_depot WHERE id = d;
    PERFORM set_config('qarib.origine', 'patient', true), set_config('qarib.motif', 'demande_patient', true);
    DELETE FROM compte WHERE id = c;
    -- Insertion seule : ni lecture, ni mise à jour, ni suppression du carnet ; réglage en lecture seule
    BEGIN PERFORM 1 FROM journal_operation LIMIT 1; RAISE EXCEPTION '009 : carnet lisible par le rôle applicatif';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN UPDATE journal_operation SET motif = 'x'; RAISE EXCEPTION '009 : carnet modifiable par le rôle applicatif';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN DELETE FROM journal_operation; RAISE EXCEPTION '009 : carnet supprimable par le rôle applicatif';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    BEGIN UPDATE reglage_carnet SET purge_active = true; RAISE EXCEPTION '009 : réglage modifiable par le rôle applicatif';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    IF qarib_carnet_purger() <> 0 THEN RAISE EXCEPTION '009 : purge active par défaut'; END IF;
END $t$;
RESET ROLE;

DO $t$
DECLARE c uuid := (SELECT id FROM t009 WHERE cle = 'compte'); o uuid := (SELECT id FROM t009 WHERE cle = 'ordonnance'); o2 uuid := (SELECT id FROM t009 WHERE cle = 'ordonnance2');
        l uuid := (SELECT id FROM t009 WHERE cle = 'lien'); d uuid := (SELECT id FROM t009 WHERE cle = 'depot'); ps text := md5(c::text); j journal_operation;
BEGIN
    SELECT * INTO j FROM journal_operation WHERE operation = 'compte_cree' AND objet_id = c;
    IF j.origine <> 'patient' OR j.motif <> 'inscription' OR j.compte_pseudonyme <> ps OR j.telephone_hmac <> decode(repeat('ab', 32), 'hex') OR j.role_base <> 'qarib_patient_app' THEN
        RAISE EXCEPTION '009 : création de compte mal tracée';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM journal_operation WHERE operation = 'consentement_donne' AND compte_pseudonyme = ps AND detail ->> 'version' = 'essai-009'
                   AND detail ->> 'texte_empreinte' = encode(sha256(convert_to('Texte d''essai 009', 'UTF8')), 'hex')) THEN RAISE EXCEPTION '009 : consentement donné'; END IF;
    IF (SELECT count(*) FROM journal_operation WHERE operation = 'consentement_retire' AND compte_pseudonyme = ps AND motif = 'retrait_patient') <> 1 THEN RAISE EXCEPTION '009 : retrait'; END IF;
    IF NOT EXISTS (SELECT 1 FROM journal_operation WHERE operation = 'compte_active' AND objet_id = c AND origine = 'comptoir' AND destinataire = 'officine-essai') THEN RAISE EXCEPTION '009 : activation'; END IF;
    IF NOT EXISTS (SELECT 1 FROM journal_operation WHERE operation = 'ordonnance_deposee' AND objet_id = o AND destinataire = 'officine-a' AND detail -> 'officines' = '["officine-a", "officine-b"]'::jsonb) THEN
        RAISE EXCEPTION '009 : dépôt d''ordonnance';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM journal_operation WHERE operation = 'ordonnance_transmise' AND objet_id = o AND destinataire = 'central' AND origine = 'relais') THEN RAISE EXCEPTION '009 : transmission'; END IF;
    IF NOT EXISTS (SELECT 1 FROM journal_operation WHERE operation = 'ordonnance_photos_effacees' AND objet_id = o AND origine = 'entretien' AND motif = 'conservation_7_jours') THEN RAISE EXCEPTION '009 : purge des photos'; END IF;
    IF NOT EXISTS (SELECT 1 FROM journal_operation WHERE operation = 'ordonnance_effacee' AND objet_id = o2 AND motif = 'envoi_incomplet') THEN RAISE EXCEPTION '009 : ordonnance effacée'; END IF;
    -- Ordonnance effacée avec son compte : comptée par « compte_efface », pas de ligne propre
    IF EXISTS (SELECT 1 FROM journal_operation WHERE operation = 'ordonnance_effacee' AND objet_id = o) THEN RAISE EXCEPTION '009 : cascade tracée en double'; END IF;
    SELECT * INTO j FROM journal_operation WHERE operation = 'compte_efface' AND objet_id = c;
    IF j.motif <> 'demande_patient' OR (j.detail ->> 'ordonnances_deposees')::int <> 1 OR j.telephone_hmac IS NULL THEN RAISE EXCEPTION '009 : effacement du compte'; END IF;
    SELECT * INTO j FROM journal_operation WHERE operation = 'demande_lien_recu' AND objet_id = l;
    IF j.origine <> 'service' OR j.motif IS NOT NULL THEN RAISE EXCEPTION '009 : précision mal formée non ignorée'; END IF;
    IF (SELECT count(*) FROM journal_operation WHERE objet_id = d AND operation IN ('demande_recue', 'demande_deposee', 'demande_effacee')) <> 3
       OR NOT EXISTS (SELECT 1 FROM journal_operation WHERE objet_id = d AND operation = 'demande_deposee' AND destinataire = 'editeur') THEN RAISE EXCEPTION '009 : première demande'; END IF;
    -- Aucune colonne en clair : seul l'empreinte du numéro
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'journal_operation' AND (column_name LIKE '%telephone%' AND column_name <> 'telephone_hmac' OR column_name IN ('prenom', 'texte', 'contenu', 'champs'))) THEN
        RAISE EXCEPTION '009 : colonne de donnée en clair';
    END IF;
    -- Ajout seul, même pour le propriétaire
    BEGIN UPDATE journal_operation SET motif = 'x' WHERE objet_id = c; RAISE EXCEPTION '009 : mise à jour acceptée';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM NOT LIKE 'Script 009%' THEN RAISE; END IF; END;
    BEGIN DELETE FROM journal_operation WHERE objet_id = c; RAISE EXCEPTION '009 : suppression acceptée';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM NOT LIKE 'Script 009%' THEN RAISE; END IF; END;
    BEGIN TRUNCATE journal_operation; RAISE EXCEPTION '009 : TRUNCATE accepté';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM NOT LIKE 'Script 009%' THEN RAISE; END IF; END;
    BEGIN DELETE FROM reglage_carnet; RAISE EXCEPTION '009 : réglage supprimé';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM NOT LIKE 'Script 009%' THEN RAISE; END IF; END;
    BEGIN UPDATE reglage_carnet SET conservation_annees = 2; RAISE EXCEPTION '009 : durée de moins de 6 ans acceptée';
    EXCEPTION WHEN check_violation THEN NULL; END;
    IF NOT has_table_privilege('qarib_patient_app', 'journal_operation', 'INSERT') OR has_table_privilege('qarib_patient_app', 'journal_operation', 'SELECT')
       OR has_table_privilege('qarib_patient_app', 'journal_operation', 'UPDATE') OR has_table_privilege('qarib_patient_app', 'journal_operation', 'DELETE')
       OR has_table_privilege('qarib_patient_app', 'journal_operation', 'TRUNCATE') OR has_table_privilege('qarib_patient_app', 'reglage_carnet', 'UPDATE') THEN
        RAISE EXCEPTION '009 : droits du rôle applicatif incorrects';
    END IF;
END $t$;

-- Purge activée : seules les lignes plus anciennes que la durée partent, et la purge s'inscrit au carnet (ligne ancienne posée garde levée)
ALTER TABLE journal_operation DISABLE TRIGGER journal_operation_garde_trg;
INSERT INTO journal_operation (survenu_le, operation, origine, motif) VALUES (now() - interval '7 years', 'compte_cree', 'administration', 'essai_009');
ALTER TABLE journal_operation ENABLE TRIGGER journal_operation_garde_trg;
DO $t$ BEGIN
    BEGIN DELETE FROM journal_operation WHERE motif = 'essai_009'; RAISE EXCEPTION '009 : ligne échue supprimée purge désactivée';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM NOT LIKE 'Script 009%' THEN RAISE; END IF; END;
    UPDATE reglage_carnet SET purge_active = true;
    IF NOT EXISTS (SELECT 1 FROM journal_operation WHERE operation = 'carnet_reglage' AND (detail ->> 'purge_active')::boolean) THEN RAISE EXCEPTION '009 : réglage non tracé'; END IF;
END $t$;
SET LOCAL ROLE qarib_patient_app;
DO $t$ BEGIN IF qarib_carnet_purger() <> 1 THEN RAISE EXCEPTION '009 : purge'; END IF; END $t$;
RESET ROLE;
DO $t$ BEGIN
    IF EXISTS (SELECT 1 FROM journal_operation WHERE motif = 'essai_009') OR NOT EXISTS (SELECT 1 FROM journal_operation WHERE operation = 'carnet_purge' AND (detail ->> 'lignes')::int = 1 AND origine = 'entretien') THEN
        RAISE EXCEPTION '009 : purge incomplète ou non tracée';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM journal_operation WHERE operation = 'compte_cree' AND objet_id = (SELECT id FROM t009 WHERE cle = 'compte')) THEN RAISE EXCEPTION '009 : purge de lignes récentes'; END IF;
END $t$;

\ir ../retour/009_carnet_operations_retour.sql
\ir ../retour/009_carnet_operations_retour.sql
DO $t$ BEGIN
    IF to_regclass('journal_operation') IS NOT NULL OR to_regclass('reglage_carnet') IS NOT NULL OR EXISTS (SELECT 1 FROM pg_proc WHERE proname LIKE 'qarib_carnet_%')
       OR EXISTS (SELECT 1 FROM pg_trigger WHERE tgname LIKE '%carnet%') THEN
        RAISE EXCEPTION '009 : retour incomplet';
    END IF;
END $t$;
\ir ../009_carnet_operations.sql
DO $t$ BEGIN IF to_regclass('journal_operation') IS NULL OR (SELECT count(*) FROM pg_trigger WHERE tgname LIKE '%carnet%') <> 13 THEN RAISE EXCEPTION '009 : aller après retour incomplet'; END IF; END $t$;
ROLLBACK;
\echo 'Tests 009 : tous réussis (transaction annulée)'
