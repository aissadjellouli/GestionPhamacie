-- =====================================================================
-- 212 -- Tracodex Qarib, étape « Ordonnance et réservation », lot L1 : réception locale des ordonnances photographiées par les patients
--   (« go vague 1 » du titulaire du 2026-12-04 ; plan docs/taches/2026-12-01-application-patient/plan-p1-p2.md, § 5.2 ; décisions T1 à T17, D1 à D14).
--   Le serveur central tient le dossier (états, minuteurs, cascade, codes) ; l'officine ne garde ici que ce qui lui est propre :
--   * patient_reglage (UNE ligne, id = 1, créée au premier enregistrement) : interrupteur local « ordonnance et réservation » (coupé par défaut,
--     jamais actif sans l'accord du titulaire), durée de validité d'une réservation en minutes (2 h à 48 h, défaut 24 h : décision Q2 du plan),
--     réserve de boîtes jamais annoncées (vide : stock minimum du produit, sinon 2 ; même règle que le réseau d'officines), accord du titulaire
--     (version et empreinte SHA-256 de la charte Qarib lue, date, auteur) et dernier retrait. Même garde que le script 207 : l'accord n'est donné
--     que par un pharmacien titulaire (rôle système), contrôlé aussi par la base. Table MONTANTE (le central lit le niveau d'adhésion).
--   * patient_cle : CLÉ PUBLIQUE Qarib de l'officine (ECDH P-256, point non compressé de 65 octets en base64url sans remplissage, 87 caractères) et son
--     identifiant (16 premiers caractères hexadécimaux du SHA-256 des 65 octets : la base vérifie la cohérence). Une seule clé « en service »
--     (index unique partiel) ; les clés retirées restent le temps de lire les enveloppes déjà reçues. La CLÉ PRIVÉE n'est JAMAIS en base : fichier
--     protégé par DPAPI (Windows) ou DataProtection sur le PC serveur, comme la clé de synchronisation. Table MONTANTE (diffusée à la vitrine par le central).
--   * patient_ordonnance_locale : enveloppe chiffrée reçue (la photo n'est jamais en clair ici : ni en base, ni sur disque), effacement au plus
--     tard 7 jours après la réception (contrainte), verrou « pris par » du pharmacien, état. JAMAIS synchronisée (classée « jamais »), et
--     HORS SAUVEGARDES (décision Q13 du plan : l'export pg_dump de l'application exclut les données de cette table). Table ordinaire, pas UNLOGGED :
--     la réplication en continu vers le 2e serveur doit la porter (même raison que le script 186). Fonctions patient_ordonnance_effacer (effacement
--     immédiat : refus psychotrope, annulation) et patient_ordonnance_purger (échéance dépassée ; appelée chaque heure par l'API).
--   * patient_ordonnance_ouverture : journal EN AJOUT SEUL (aucune modification ni suppression, déclencheur) des ouvertures de photo, jugements et
--     effacements : qui, quand, depuis quel poste. Ni photo ni donnée de santé. Jamais synchronisé.
--   * patient_retrait_local : file de rattrapage de l'encaissement d'une réservation (le central est prévenu après la vente ; réessai si injoignable).
--     Jamais synchronisée. Utilisée par le lot E3.
--   * Droits : patients.consulter, patients.juger, patients.signaler, patients.completer, patients.retirer, patients.activer (titulaire et
--     pharmacien assistant par défaut, délégables ; l'accord et le retrait de l'accord restent au titulaire seul).
--   Aucune ligne créée dans les tables ; aucune donnée existante modifiée. Retour : retour/212_ordonnances_patients_reception_locale_retour.sql.
--   Idempotent et rejouable sur une base plus récente. A exécuter après 211_wilaya_nom_arabe.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.sync_table') IS NULL OR to_regprocedure('public.officine_courante()') IS NULL
       OR to_regprocedure('public.sync_installer_declencheurs()') IS NULL OR to_regclass('public.vente') IS NULL THEN
        RAISE EXCEPTION 'Synchronisation ou ventes absentes (scripts 001 à 211) : passer toute la suite avant 212. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Réglage local et accord du titulaire -------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS patient_reglage (
    id                     integer     NOT NULL DEFAULT 1,
    active                 boolean     NOT NULL DEFAULT false,
    delai_retrait_minutes  integer     NOT NULL DEFAULT 1440,
    reserve_boites         integer,
    accord                 boolean     NOT NULL DEFAULT false,
    charte_version         integer,
    charte_empreinte       text,
    accord_le              timestamptz,
    accord_par             bigint,
    retrait_le             timestamptz,
    modifie_le             timestamptz NOT NULL DEFAULT now(),
    modifie_par            bigint,
    officine_id            uuid        NOT NULL DEFAULT officine_courante(),
    CONSTRAINT patient_reglage_pkey PRIMARY KEY (id),
    CONSTRAINT ck_patient_reglage_id CHECK (id = 1),
    CONSTRAINT ck_patient_reglage_delai CHECK (delai_retrait_minutes BETWEEN 120 AND 2880),
    CONSTRAINT ck_patient_reglage_reserve CHECK (reserve_boites IS NULL OR reserve_boites BETWEEN 0 AND 999),
    CONSTRAINT ck_patient_reglage_charte CHECK ((charte_version IS NULL OR charte_version >= 1)
        AND (charte_empreinte IS NULL OR charte_empreinte ~ '^[0-9a-f]{64}$')),
    CONSTRAINT ck_patient_reglage_accord CHECK (NOT accord OR (charte_version IS NOT NULL AND charte_empreinte IS NOT NULL
        AND accord_le IS NOT NULL AND accord_par IS NOT NULL)),
    -- Jamais actif sans l'accord du titulaire
    CONSTRAINT ck_patient_reglage_active CHECK (NOT active OR accord),
    CONSTRAINT fk_patient_reglage_accord_par FOREIGN KEY (accord_par) REFERENCES utilisateur (id),
    CONSTRAINT fk_patient_reglage_modifie_par FOREIGN KEY (modifie_par) REFERENCES utilisateur (id)
);
CREATE INDEX IF NOT EXISTS ix_patient_reglage_accord_par ON patient_reglage (accord_par) WHERE accord_par IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_patient_reglage_modifie_par ON patient_reglage (modifie_par) WHERE modifie_par IS NOT NULL;
COMMENT ON TABLE patient_reglage IS 'Tracodex Qarib (script 212) : réglage local « ordonnance et réservation » (interrupteur, validité d''une réservation, réserve) et accord du titulaire sur la charte Qarib ; une ligne ; copiée au serveur central';
COMMENT ON COLUMN patient_reglage.delai_retrait_minutes IS 'Validité d''une réservation (codes 1 et 2), en minutes : 120 à 2880 (2 h à 48 h), défaut 1440 (décision Q2 du plan)';
COMMENT ON COLUMN patient_reglage.reserve_boites IS 'Boîtes jamais annoncées aux patients Qarib ; vide : stock minimum du produit, sinon 2 ; 0 : aucune réserve (même règle que reseau_adhesion)';
COMMENT ON COLUMN patient_reglage.accord_par IS 'Pharmacien titulaire (rôle système) qui a donné l''accord : contrôlé par l''application et par le déclencheur trg_patient_reglage_accord';

CREATE OR REPLACE FUNCTION patient_reglage_accord_titulaire() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.accord AND NEW.accord_par IS NOT NULL AND (TG_OP = 'INSERT' OR NOT OLD.accord OR NEW.accord_par IS DISTINCT FROM OLD.accord_par
                       OR NEW.charte_version IS DISTINCT FROM OLD.charte_version OR NEW.accord_le IS DISTINCT FROM OLD.accord_le) THEN
        IF NOT EXISTS (SELECT 1 FROM utilisateur u JOIN role r ON r.id = u.role_id WHERE u.id = NEW.accord_par AND u.actif AND r.systeme) THEN
            RAISE EXCEPTION 'Tracodex Qarib : l''accord « ordonnance et réservation » est donné par le pharmacien titulaire seulement.' USING ERRCODE = 'P0001';
        END IF;
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_patient_reglage_accord ON patient_reglage;
CREATE TRIGGER trg_patient_reglage_accord BEFORE INSERT OR UPDATE ON patient_reglage
    FOR EACH ROW EXECUTE FUNCTION patient_reglage_accord_titulaire();

-- ---- 2. Clé publique Qarib de l'officine (la clé privée reste hors base) -----------------------------------------------------------
CREATE TABLE IF NOT EXISTS patient_cle (
    cle_id         text        NOT NULL,
    cle_publique   text        NOT NULL,
    version        integer     NOT NULL,
    cree_le        timestamptz NOT NULL DEFAULT now(),
    cree_par       bigint,
    retiree_le     timestamptz,
    officine_id    uuid        NOT NULL DEFAULT officine_courante(),
    CONSTRAINT patient_cle_pkey PRIMARY KEY (cle_id),
    CONSTRAINT uq_patient_cle_version UNIQUE (version),
    CONSTRAINT ck_patient_cle_version CHECK (version >= 1),
    -- Point P-256 non compressé : 65 octets (premier octet 0x04) en base64url sans remplissage = 87 caractères
    CONSTRAINT ck_patient_cle_forme CHECK (cle_publique ~ '^[A-Za-z0-9_-]{87}$'),
    CONSTRAINT ck_patient_cle_point CHECK (octet_length(decode(translate(cle_publique, '-_', '+/') || '=', 'base64')) = 65
        AND get_byte(decode(translate(cle_publique, '-_', '+/') || '=', 'base64'), 0) = 4),
    -- Identifiant = 16 premiers caractères hexadécimaux du SHA-256 des 65 octets de la clé publique
    CONSTRAINT ck_patient_cle_identifiant CHECK (cle_id = substr(encode(sha256(decode(translate(cle_publique, '-_', '+/') || '=', 'base64')), 'hex'), 1, 16)),
    CONSTRAINT fk_patient_cle_cree_par FOREIGN KEY (cree_par) REFERENCES utilisateur (id)
);
-- Une seule clé en service à la fois
CREATE UNIQUE INDEX IF NOT EXISTS uq_patient_cle_en_service ON patient_cle ((true)) WHERE retiree_le IS NULL;
CREATE INDEX IF NOT EXISTS ix_patient_cle_cree_par ON patient_cle (cree_par) WHERE cree_par IS NOT NULL;
COMMENT ON TABLE patient_cle IS 'Tracodex Qarib (script 212) : clé PUBLIQUE de l''officine (ECDH P-256) qui sert aux patients à chiffrer la photo d''ordonnance ; la clé privée n''est jamais en base (fichier protégé du PC serveur) ; copiée au serveur central';
COMMENT ON COLUMN patient_cle.cle_publique IS 'Point non compressé P-256 (65 octets, premier octet 0x04) en base64url sans remplissage (87 caractères)';
COMMENT ON COLUMN patient_cle.cle_id IS '16 premiers caractères hexadécimaux du SHA-256 des 65 octets de la clé publique (vérifié par ck_patient_cle_identifiant)';
COMMENT ON COLUMN patient_cle.retiree_le IS 'Clé remplacée : plus proposée aux patients ; sa clé privée est gardée tant que des enveloppes reçues avec elle existent';

-- ---- 3. Ordonnances reçues (enveloppes chiffrées) : hors synchronisation, hors sauvegardes ----------------------------------------
CREATE TABLE IF NOT EXISTS patient_ordonnance_locale (
    id                  bigint      GENERATED ALWAYS AS IDENTITY,
    dossier_id          text        NOT NULL,
    rang_choix          smallint    NOT NULL,
    cle_id              text        NOT NULL,
    pseudonyme          text        NOT NULL,
    prenom              text        NOT NULL,
    enveloppe           bytea,
    enveloppe_empreinte text        NOT NULL,
    taille_octets       integer     NOT NULL,
    recu_le             timestamptz NOT NULL DEFAULT now(),
    efface_avant        timestamptz NOT NULL,
    echeance_reponse    timestamptz,
    etat                text        NOT NULL DEFAULT 'a_juger',
    pris_par            bigint,
    pris_le             timestamptz,
    prise_jusqua        timestamptz,
    juge_le             timestamptz,
    juge_par            bigint,
    jugement            text,
    motif_refus         text,
    efface_le           timestamptz,
    CONSTRAINT patient_ordonnance_locale_pkey PRIMARY KEY (id),
    CONSTRAINT uq_patient_ordonnance_locale_dossier UNIQUE (dossier_id),
    CONSTRAINT ck_patient_ordonnance_locale_dossier CHECK (dossier_id ~ '^[A-Za-z0-9_-]{1,64}$'),
    CONSTRAINT ck_patient_ordonnance_locale_rang CHECK (rang_choix BETWEEN 1 AND 3),
    CONSTRAINT ck_patient_ordonnance_locale_pseudonyme CHECK (char_length(pseudonyme) BETWEEN 1 AND 64 AND pseudonyme !~ '[<>[:cntrl:]]'),
    CONSTRAINT ck_patient_ordonnance_locale_prenom CHECK (char_length(prenom) BETWEEN 1 AND 60 AND prenom !~ '[<>[:cntrl:]]'),
    CONSTRAINT ck_patient_ordonnance_locale_empreinte CHECK (enveloppe_empreinte ~ '^[0-9a-f]{64}$'),
    CONSTRAINT ck_patient_ordonnance_locale_taille CHECK (taille_octets BETWEEN 100 AND 40000000),
    CONSTRAINT ck_patient_ordonnance_locale_enveloppe CHECK (enveloppe IS NULL OR octet_length(enveloppe) = taille_octets),
    CONSTRAINT ck_patient_ordonnance_locale_etat CHECK (etat IN ('a_juger', 'prise', 'jugee_conforme', 'effacee')),
    -- Enveloppe présente tant que le dossier n'est pas effacé, absente ensuite (un refus efface la photo : état « effacee » avec jugement et motif)
    CONSTRAINT ck_patient_ordonnance_locale_effacee CHECK ((etat = 'effacee') = (enveloppe IS NULL)),
    CONSTRAINT ck_patient_ordonnance_locale_efface_le CHECK ((etat = 'effacee') = (efface_le IS NOT NULL)),
    -- Effacement au plus tard 7 jours après la réception (plan, § 8 : « 7 jours au plus »)
    CONSTRAINT ck_patient_ordonnance_locale_7_jours CHECK (efface_avant > recu_le AND extract(epoch FROM (efface_avant - recu_le)) <= 604800),
    CONSTRAINT ck_patient_ordonnance_locale_prise CHECK ((pris_par IS NULL) = (pris_le IS NULL) AND (pris_par IS NULL) = (prise_jusqua IS NULL)),
    CONSTRAINT ck_patient_ordonnance_locale_jugement CHECK (jugement IS NULL OR jugement IN ('conforme', 'non_conforme')),
    CONSTRAINT ck_patient_ordonnance_locale_motif CHECK (motif_refus IS NULL OR motif_refus IN ('illisible', 'expiree', 'incomplete', 'psychotrope_sensible', 'falsification')),
    CONSTRAINT ck_patient_ordonnance_locale_motif_jugement CHECK (motif_refus IS NULL OR COALESCE(jugement, '') = 'non_conforme'),
    CONSTRAINT fk_patient_ordonnance_locale_cle FOREIGN KEY (cle_id) REFERENCES patient_cle (cle_id),
    CONSTRAINT fk_patient_ordonnance_locale_pris_par FOREIGN KEY (pris_par) REFERENCES utilisateur (id),
    CONSTRAINT fk_patient_ordonnance_locale_juge_par FOREIGN KEY (juge_par) REFERENCES utilisateur (id)
);
CREATE INDEX IF NOT EXISTS ix_patient_ordonnance_locale_cle ON patient_ordonnance_locale (cle_id);
CREATE INDEX IF NOT EXISTS ix_patient_ordonnance_locale_pris_par ON patient_ordonnance_locale (pris_par) WHERE pris_par IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_patient_ordonnance_locale_juge_par ON patient_ordonnance_locale (juge_par) WHERE juge_par IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_patient_ordonnance_locale_file ON patient_ordonnance_locale (etat, recu_le DESC);
CREATE INDEX IF NOT EXISTS ix_patient_ordonnance_locale_echeance ON patient_ordonnance_locale (efface_avant) WHERE enveloppe IS NOT NULL;
COMMENT ON TABLE patient_ordonnance_locale IS 'Tracodex Qarib (script 212) : enveloppes chiffrées d''ordonnances reçues du central (la photo n''est jamais en clair ici), verrou du pharmacien, état ; effacement 7 jours au plus ; JAMAIS synchronisée et HORS SAUVEGARDES (l''export pg_dump de l''application exclut ses données)';
COMMENT ON COLUMN patient_ordonnance_locale.dossier_id IS 'Identifiant du dossier au serveur central (1 à 64 caractères A-Z a-z 0-9 _ -) ; forme exacte à confirmer avec le lot C4';
COMMENT ON COLUMN patient_ordonnance_locale.pseudonyme IS 'Libellé « Patient 4F2A » donné par le central : jamais le nom ni le téléphone';
COMMENT ON COLUMN patient_ordonnance_locale.enveloppe IS 'Enveloppe chiffrée (format v1 : docs/qarib-vecteurs-enveloppe-v1.json) ; NULL une fois le dossier effacé';
COMMENT ON COLUMN patient_ordonnance_locale.efface_avant IS 'Échéance d''effacement de l''enveloppe : au plus 7 jours après la réception (ck_patient_ordonnance_locale_7_jours)';
COMMENT ON COLUMN patient_ordonnance_locale.echeance_reponse IS 'Fin du délai de réponse du pharmacien (30 min en horaire d''ouverture, fixé par le central) : compte à rebours de la file';

-- Effacement immédiat d'un dossier (refus psychotrope ou sensible, annulation, falsification) : l'enveloppe disparaît, la ligne reste sans photo
CREATE OR REPLACE FUNCTION patient_ordonnance_effacer(p_dossier_id text) RETURNS boolean
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE n integer;
BEGIN
    UPDATE patient_ordonnance_locale SET enveloppe = NULL, etat = 'effacee', efface_le = now(), pris_par = NULL, pris_le = NULL, prise_jusqua = NULL
    WHERE dossier_id = p_dossier_id AND enveloppe IS NOT NULL;
    GET DIAGNOSTICS n = ROW_COUNT;
    RETURN n > 0;
END $$;
COMMENT ON FUNCTION patient_ordonnance_effacer(text) IS 'Tracodex Qarib (script 212) : efface tout de suite l''enveloppe d''un dossier ; vrai si une enveloppe a été effacée';

-- Purge : enveloppes dont l'échéance est passée effacées ; lignes déjà effacées depuis plus de 30 jours supprimées. Renvoie le nombre d'enveloppes effacées.
CREATE OR REPLACE FUNCTION patient_ordonnance_purger(p_maintenant timestamptz DEFAULT now()) RETURNS integer
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE n integer;
BEGIN
    UPDATE patient_ordonnance_locale SET enveloppe = NULL, etat = 'effacee', efface_le = p_maintenant, pris_par = NULL, pris_le = NULL, prise_jusqua = NULL
    WHERE enveloppe IS NOT NULL AND efface_avant <= p_maintenant;
    GET DIAGNOSTICS n = ROW_COUNT;
    DELETE FROM patient_ordonnance_locale WHERE etat = 'effacee' AND efface_le < p_maintenant - interval '30 days';
    RETURN n;
END $$;
COMMENT ON FUNCTION patient_ordonnance_purger(timestamptz) IS 'Tracodex Qarib (script 212) : efface les enveloppes échues (7 jours au plus) et supprime les lignes effacées depuis plus de 30 jours ; appelée chaque heure par l''API';

-- ---- 4. Journal des ouvertures de photo : en ajout seul ------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS patient_ordonnance_ouverture (
    id              bigint      GENERATED ALWAYS AS IDENTITY,
    dossier_id      text        NOT NULL,
    utilisateur_id  bigint      NOT NULL,
    poste           text,
    action          text        NOT NULL,
    cree_le         timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT patient_ordonnance_ouverture_pkey PRIMARY KEY (id),
    CONSTRAINT ck_patient_ordonnance_ouverture_dossier CHECK (dossier_id ~ '^[A-Za-z0-9_-]{1,64}$'),
    CONSTRAINT ck_patient_ordonnance_ouverture_poste CHECK (poste IS NULL OR (char_length(poste) BETWEEN 1 AND 64 AND poste !~ '[<>[:cntrl:]]')),
    CONSTRAINT ck_patient_ordonnance_ouverture_action CHECK (action IN ('ouverture', 'jugement', 'effacement', 'signalement')),
    CONSTRAINT fk_patient_ordonnance_ouverture_utilisateur FOREIGN KEY (utilisateur_id) REFERENCES utilisateur (id)
);
CREATE INDEX IF NOT EXISTS ix_patient_ordonnance_ouverture_utilisateur ON patient_ordonnance_ouverture (utilisateur_id);
CREATE INDEX IF NOT EXISTS ix_patient_ordonnance_ouverture_dossier ON patient_ordonnance_ouverture (dossier_id, cree_le);
COMMENT ON TABLE patient_ordonnance_ouverture IS 'Tracodex Qarib (script 212) : journal en ajout seul des ouvertures de photo d''ordonnance, jugements, effacements et signalements (qui, quand, quel poste) ; ni photo ni donnée de santé ; jamais synchronisé';

CREATE OR REPLACE FUNCTION patient_ordonnance_ouverture_ajout_seul() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'Tracodex Qarib : le journal des ouvertures d''ordonnance est en ajout seul.' USING ERRCODE = 'P0001';
END $$;
DROP TRIGGER IF EXISTS trg_patient_ordonnance_ouverture_ajout_seul ON patient_ordonnance_ouverture;
CREATE TRIGGER trg_patient_ordonnance_ouverture_ajout_seul BEFORE UPDATE OR DELETE ON patient_ordonnance_ouverture
    FOR EACH ROW EXECUTE FUNCTION patient_ordonnance_ouverture_ajout_seul();
DROP TRIGGER IF EXISTS trg_patient_ordonnance_ouverture_vidage ON patient_ordonnance_ouverture;
CREATE TRIGGER trg_patient_ordonnance_ouverture_vidage BEFORE TRUNCATE ON patient_ordonnance_ouverture
    FOR EACH STATEMENT EXECUTE FUNCTION patient_ordonnance_ouverture_ajout_seul();

-- ---- 5. File de rattrapage de l'encaissement d'une réservation (lot E3) ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS patient_retrait_local (
    id              bigint      GENERATED ALWAYS AS IDENTITY,
    reservation_id  text        NOT NULL,
    vente_id        bigint      NOT NULL,
    utilisateur_id  bigint      NOT NULL,
    encaisse_le     timestamptz NOT NULL DEFAULT now(),
    envoye_le       timestamptz,
    tentatives      integer     NOT NULL DEFAULT 0,
    derniere_erreur text,
    CONSTRAINT patient_retrait_local_pkey PRIMARY KEY (id),
    CONSTRAINT uq_patient_retrait_local_reservation UNIQUE (reservation_id),
    CONSTRAINT ck_patient_retrait_local_reservation CHECK (reservation_id ~ '^[A-Za-z0-9_-]{1,64}$'),
    CONSTRAINT ck_patient_retrait_local_tentatives CHECK (tentatives >= 0),
    CONSTRAINT ck_patient_retrait_local_erreur CHECK (derniere_erreur IS NULL OR char_length(derniere_erreur) <= 200),
    CONSTRAINT fk_patient_retrait_local_vente FOREIGN KEY (vente_id) REFERENCES vente (id),
    CONSTRAINT fk_patient_retrait_local_utilisateur FOREIGN KEY (utilisateur_id) REFERENCES utilisateur (id)
);
CREATE INDEX IF NOT EXISTS ix_patient_retrait_local_vente ON patient_retrait_local (vente_id);
CREATE INDEX IF NOT EXISTS ix_patient_retrait_local_utilisateur ON patient_retrait_local (utilisateur_id);
CREATE INDEX IF NOT EXISTS ix_patient_retrait_local_a_envoyer ON patient_retrait_local (encaisse_le) WHERE envoye_le IS NULL;
COMMENT ON TABLE patient_retrait_local IS 'Tracodex Qarib (script 212) : file de rattrapage de l''encaissement d''une réservation (le central est prévenu après la vente, réessai tant qu''il ne répond pas) ; jamais synchronisée ; lot E3';

-- ---- 6. Synchronisation : deux tables montantes, trois locales ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('patient_reglage', 'montante', '{}', '{}', false, 'Tracodex Qarib : réglage « ordonnance et réservation » et accord du titulaire, script 212'),
    ('patient_cle', 'montante', '{}', '{}', false, 'Tracodex Qarib : clé publique Qarib de l''officine (la clé privée n''est jamais en base), script 212'),
    ('patient_ordonnance_locale', 'jamais', '{}', '{}', false, 'Tracodex Qarib : enveloppes chiffrées reçues, jamais synchronisées et hors sauvegardes, script 212'),
    ('patient_ordonnance_ouverture', 'jamais', '{}', '{}', false, 'Tracodex Qarib : journal local des ouvertures de photo, script 212'),
    ('patient_retrait_local', 'jamais', '{}', '{}', false, 'Tracodex Qarib : file de rattrapage de l''encaissement d''une réservation, script 212')
ON CONFLICT (nom_table) DO NOTHING;
UPDATE sync_table SET cle_colonnes = '{id}' WHERE nom_table = 'patient_reglage' AND cle_colonnes IS DISTINCT FROM '{id}';
UPDATE sync_table SET cle_colonnes = '{cle_id}' WHERE nom_table = 'patient_cle' AND cle_colonnes IS DISTINCT FROM '{cle_id}';
UPDATE sync_table SET cle_colonnes = '{id}' WHERE nom_table IN ('patient_ordonnance_locale', 'patient_ordonnance_ouverture', 'patient_retrait_local')
    AND cle_colonnes IS DISTINCT FROM '{id}';
DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;

-- ---- 7. Droits ------------------------------------------------------------------------------------------------------------------------
-- Chaque droit est créé une fois, avec ses premiers titulaires (titulaire et pharmacien assistant) ; une réexécution n'en donne ni n'en retire à aucun rôle.
DO $droits$
DECLARE d record;
BEGIN
    FOR d IN SELECT * FROM (VALUES
        ('patients.consulter', 'Voir la file des ordonnances Tracodex Qarib', false),
        ('patients.juger', 'Ouvrir et juger une ordonnance Tracodex Qarib (conforme, refus motivé), désigner les produits', true),
        ('patients.signaler', 'Signaler une ordonnance Tracodex Qarib (suspicion de falsification ou de trafic)', true),
        ('patients.completer', 'Confirmer ou refuser un complément d''ordonnance Tracodex Qarib', false),
        ('patients.retirer', 'Retirer une réservation Tracodex Qarib à la caisse par son code', false),
        ('patients.activer', 'Activer un compte patient Tracodex Qarib au comptoir', true)) AS v(code, libelle, sensible)
    LOOP
        IF NOT EXISTS (SELECT 1 FROM permission WHERE code = d.code) THEN
            INSERT INTO permission (code, module, libelle, sensible) VALUES (d.code, 'Patients', d.libelle, d.sensible) ON CONFLICT DO NOTHING;
            ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
            INSERT INTO role_permission (role_id, permission_code)
            SELECT r.id, d.code FROM role r WHERE r.code IN ('titulaire', 'assistant')
            ON CONFLICT DO NOTHING;
            ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
        END IF;
    END LOOP;
END $droits$;
