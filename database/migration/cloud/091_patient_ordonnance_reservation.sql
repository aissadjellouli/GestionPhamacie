-- =====================================================================
-- 091 -- Tracodex Qarib, étape « Ordonnance et réservation », lot C4 : dossiers d'ordonnance tenus au central
--   (« go vague 2 » du titulaire, 2026-12-04 ; plan docs/taches/2026-12-01-application-patient/plan-p1-p2.md, § 5.3 ; décisions T1 à T17, D1 à D14).
--   Le central est MAÎTRE du dossier (D1) : états, choix ordonnés, délais, jugements, réservations virtuelles, codes, refus comptés, sanctions,
--   signalements, recours. Le service patient (autre machine) ne garde que l'identité : le central ne connaît qu'un PSEUDONYME (jamais le téléphone).
--   * patient_reglage_editeur (une ligne) : interrupteur UNIQUE de l'éditeur (coupé par défaut), 5 cases préalables (R1 CNOP, R4 hébergeur, R7,
--     avis du juriste loi 18-07, déclaration ANPDP : toutes exigées pour l'activer), délais (30 / 15 / 30 / 30 min), refus avant « voir au comptoir » (3),
--     seuil (5) et période (30 j) des refus comptés, blocages (2 ans, 1 an), alerte des signalements infirmés (3 en 90 j), recours (7 j), renvois (2),
--     photo 7 jours au plus, horaires par défaut 8 h - 20 h (Q3), conservation des dossiers clos, limite des codes faux.
--   * patient_charte : charte Qarib « ordonnance et réservation » versionnée en 3 langues, AJOUT SEUL. AUCUN TEXTE POSÉ par ce script (jamais de texte
--     fictif en production) : l'éditeur publie la version 1 (écran) ; sans charte exigée, l'interrupteur ne s'allume pas.
--   * patient_dossier (+ _choix, _ligne), patient_etat_transition (machine à états FERMÉE, déclencheur : toute transition absente est refusée),
--     patient_enveloppe (photo chiffrée en octets : illisible pour le central, effacée à l'accusé de l'officine, à l'ordre d'effacement ou à 7 jours),
--     patient_jugement (AUCUNE image), patient_reservation (+ _ligne : mise de côté VIRTUELLE, aucun mouvement de stock ; code stocké en HMAC),
--     patient_complement (+ _ligne : propositions et confirmations, créées et utilisées par le script 092), patient_refus_compte (date + motif SEULEMENT),
--     patient_sanction, patient_signalement, patient_recours, patient_activation, patient_relais_file (file des messages vers le service patient),
--     patient_effacement_officine (ordres d'effacement vers les officines), patient_code_essai, patient_cle_code (clé secrète des codes : tirée au sort
--     ici, jamais dans le dépôt ; l'init la tire dans 03_complements_central.sql).
--   * Fonctions : cloud_patient_* (service patient, via le relais du central : rôle pharma_cloud_api), cloud_poste_patient_* (postes : certificat de
--     l'officine), cloud_ecran_patient_* (éditeur : session ouverte de l'éditeur, code de confirmation pour toute modification). Toutes SECURITY DEFINER,
--     search_path fixé, rien pour PUBLIC. Aucun droit direct sur les tables.
--   * Refus comptés et blocage du numéro : le central compte sur le pseudonyme et DIT au service patient (file « sanction »), qui bloque le numéro (Q1).
--   Aucune donnée de santé dans le journal de sécurité ni dans le journal des écrans (jamais de produit, de motif de refus rattaché à une personne ni de
--   commentaire de signalement). Wilaya toujours rendue avec son code ET son nom.
--   Aucune donnée existante modifiée. Retour : retour/091_patient_ordonnance_reservation_retour.sql. Prérequis : 090 et miroirs patient_* (002). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_ecran_wilayas(text)') IS NULL OR to_regclass('public.vitrine_reglage') IS NULL
       OR to_regprocedure('public.cloud_reseau_exiger_certificat(text)') IS NULL OR to_regprocedure('public.cloud_ecran_editeur(text)') IS NULL
       OR to_regclass('public.cloud_conservation_miroir') IS NULL OR to_regprocedure('public.cloud_vitrine_texte_valide(text,integer,integer)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 001 à 090 exigés avant 091. Rien n''a été modifié.';
    END IF;
    IF to_regclass('public.patient_reglage') IS NULL OR to_regclass('public.patient_cle') IS NULL THEN
        RAISE EXCEPTION 'Miroirs patient_reglage et patient_cle absents (script 002 régénéré, lot L1). Rien n''a été modifié.';
    END IF;
    IF current_setting('server_version_num')::int < 180000 THEN
        RAISE EXCEPTION 'PostgreSQL 18 exigé. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Charte Qarib (ajout seul) et réglage de l'éditeur (une ligne) ----
CREATE TABLE IF NOT EXISTS patient_charte (
    version             integer     PRIMARY KEY CONSTRAINT ck_patient_charte_version CHECK (version >= 1),
    texte_fr            text        NOT NULL CONSTRAINT ck_patient_charte_fr CHECK (char_length(texte_fr) BETWEEN 20 AND 20000),
    texte_ar            text        NOT NULL CONSTRAINT ck_patient_charte_ar CHECK (char_length(texte_ar) BETWEEN 20 AND 20000),
    texte_en            text        NOT NULL CONSTRAINT ck_patient_charte_en CHECK (char_length(texte_en) BETWEEN 20 AND 20000),
    empreinte_fr        text        NOT NULL,
    empreinte_ar        text        NOT NULL,
    empreinte_en        text        NOT NULL,
    ajoute_obligation   boolean     NOT NULL DEFAULT false,
    publiee_le          timestamptz NOT NULL DEFAULT now(),
    publiee_par         uuid        REFERENCES compte_distant (id),
    CONSTRAINT ck_patient_charte_empreinte_fr CHECK (empreinte_fr = encode(sha256(convert_to(texte_fr, 'UTF8')), 'hex')),
    CONSTRAINT ck_patient_charte_empreinte_ar CHECK (empreinte_ar = encode(sha256(convert_to(texte_ar, 'UTF8')), 'hex')),
    CONSTRAINT ck_patient_charte_empreinte_en CHECK (empreinte_en = encode(sha256(convert_to(texte_en, 'UTF8')), 'hex'))
);
CREATE INDEX IF NOT EXISTS ix_patient_charte_publiee_par ON patient_charte (publiee_par) WHERE publiee_par IS NOT NULL;
COMMENT ON TABLE patient_charte IS 'Tracodex Qarib (script 091) : charte « ordonnance et réservation » versionnée en trois langues (le français fait foi), ajout seul ; empreinte SHA-256 de chaque texte = celle que le poste enregistre à l''accord (patient_reglage.charte_empreinte) ; aucun texte posé par le script ; aucun droit direct.';

CREATE OR REPLACE FUNCTION cloud_patient_charte_ajout_seul() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'patient_charte : une version publiée ne se modifie ni ne s''efface (publier une nouvelle version).' USING ERRCODE = '23514';
END $$;
DROP TRIGGER IF EXISTS trg_patient_charte_ajout_seul ON patient_charte;
CREATE TRIGGER trg_patient_charte_ajout_seul BEFORE UPDATE OR DELETE ON patient_charte FOR EACH ROW EXECUTE FUNCTION cloud_patient_charte_ajout_seul();

CREATE TABLE IF NOT EXISTS patient_reglage_editeur (
    id                          smallint    PRIMARY KEY CONSTRAINT ck_patient_reglage_editeur_id CHECK (id = 1),
    active                      boolean     NOT NULL DEFAULT false,
    case_r1                     boolean     NOT NULL DEFAULT false,
    case_r4                     boolean     NOT NULL DEFAULT false,
    case_r7                     boolean     NOT NULL DEFAULT false,
    case_juriste                boolean     NOT NULL DEFAULT false,
    case_anpdp                  boolean     NOT NULL DEFAULT false,
    active_le                   timestamptz,
    active_par                  uuid        REFERENCES compte_distant (id),
    charte_version_exigee       integer     REFERENCES patient_charte (version),
    delai_choix_minutes         integer     NOT NULL DEFAULT 30 CONSTRAINT ck_patient_reglage_editeur_choix CHECK (delai_choix_minutes BETWEEN 5 AND 240),
    delai_proposition_minutes   integer     NOT NULL DEFAULT 15 CONSTRAINT ck_patient_reglage_editeur_proposition CHECK (delai_proposition_minutes BETWEEN 1 AND 120),
    delai_confirmation_minutes  integer     NOT NULL DEFAULT 30 CONSTRAINT ck_patient_reglage_editeur_confirmation CHECK (delai_confirmation_minutes BETWEEN 5 AND 240),
    delai_accord_minutes        integer     NOT NULL DEFAULT 30 CONSTRAINT ck_patient_reglage_editeur_accord CHECK (delai_accord_minutes BETWEEN 5 AND 240),
    refus_confirmation_max      smallint    NOT NULL DEFAULT 3 CONSTRAINT ck_patient_reglage_editeur_refus_conf CHECK (refus_confirmation_max BETWEEN 1 AND 5),
    refus_seuil_cloture         smallint    NOT NULL DEFAULT 5 CONSTRAINT ck_patient_reglage_editeur_seuil CHECK (refus_seuil_cloture BETWEEN 3 AND 20),
    refus_periode_jours         integer     NOT NULL DEFAULT 30 CONSTRAINT ck_patient_reglage_editeur_periode CHECK (refus_periode_jours BETWEEN 1 AND 365),
    blocage_signalement_jours   integer     NOT NULL DEFAULT 730 CONSTRAINT ck_patient_reglage_editeur_blocage_sig CHECK (blocage_signalement_jours BETWEEN 30 AND 3650),
    blocage_cloture_jours       integer     NOT NULL DEFAULT 365 CONSTRAINT ck_patient_reglage_editeur_blocage_clo CHECK (blocage_cloture_jours BETWEEN 30 AND 3650),
    infirmes_seuil              smallint    NOT NULL DEFAULT 3 CONSTRAINT ck_patient_reglage_editeur_infirmes CHECK (infirmes_seuil BETWEEN 1 AND 50),
    infirmes_jours              integer     NOT NULL DEFAULT 90 CONSTRAINT ck_patient_reglage_editeur_infirmes_j CHECK (infirmes_jours BETWEEN 7 AND 365),
    recours_jours               smallint    NOT NULL DEFAULT 7 CONSTRAINT ck_patient_reglage_editeur_recours CHECK (recours_jours BETWEEN 1 AND 60),
    renvois_max                 smallint    NOT NULL DEFAULT 2 CONSTRAINT ck_patient_reglage_editeur_renvois CHECK (renvois_max BETWEEN 0 AND 5),
    photo_jours_max             smallint    NOT NULL DEFAULT 7 CONSTRAINT ck_patient_reglage_editeur_photo CHECK (photo_jours_max BETWEEN 1 AND 7),
    horaire_defaut_debut_min    smallint    NOT NULL DEFAULT 480 CONSTRAINT ck_patient_reglage_editeur_hdeb CHECK (horaire_defaut_debut_min BETWEEN 0 AND 1439),
    horaire_defaut_fin_min      smallint    NOT NULL DEFAULT 1200 CONSTRAINT ck_patient_reglage_editeur_hfin CHECK (horaire_defaut_fin_min BETWEEN 1 AND 1440),
    conservation_dossier_jours  integer     NOT NULL DEFAULT 30 CONSTRAINT ck_patient_reglage_editeur_conservation CHECK (conservation_dossier_jours BETWEEN 7 AND 365),
    code_faux_max               smallint    NOT NULL DEFAULT 10 CONSTRAINT ck_patient_reglage_editeur_codes CHECK (code_faux_max BETWEEN 3 AND 100),
    code_faux_minutes           smallint    NOT NULL DEFAULT 15 CONSTRAINT ck_patient_reglage_editeur_codes_min CHECK (code_faux_minutes BETWEEN 1 AND 240),
    modifie_le                  timestamptz NOT NULL DEFAULT now(),
    modifie_par                 uuid        REFERENCES compte_distant (id),
    CONSTRAINT ck_patient_reglage_editeur_cases CHECK (NOT active OR (case_r1 AND case_r4 AND case_r7 AND case_juriste AND case_anpdp)),
    CONSTRAINT ck_patient_reglage_editeur_charte CHECK (NOT active OR charte_version_exigee IS NOT NULL),
    CONSTRAINT ck_patient_reglage_editeur_horaires CHECK (horaire_defaut_fin_min > horaire_defaut_debut_min)
);
CREATE INDEX IF NOT EXISTS ix_patient_reglage_editeur_active_par ON patient_reglage_editeur (active_par) WHERE active_par IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_patient_reglage_editeur_modifie_par ON patient_reglage_editeur (modifie_par) WHERE modifie_par IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_patient_reglage_editeur_charte ON patient_reglage_editeur (charte_version_exigee) WHERE charte_version_exigee IS NOT NULL;
COMMENT ON TABLE patient_reglage_editeur IS 'Tracodex Qarib (script 091) : interrupteur UNIQUE de l''éditeur « ordonnance et réservation » (FAUX par défaut ; l''activation exige les 5 cases R1, R4, R7, juriste (loi 18-07), ANPDP, une charte exigée et un code de confirmation), délais (T7, T8, T12 : 30 / 15 / 30 min), refus comptés (T14 : seuil 5 en 30 jours, rappel au seuil-2, dernier avertissement au seuil-1), blocages (T13 : 2 ans ; T14 : 1 an), alerte des signalements infirmés (Q6), recours (Q4), renvois (Q5), photo 7 jours au plus ; une seule ligne ; aucun droit direct.';
COMMENT ON COLUMN patient_reglage_editeur.photo_jours_max IS 'Durée de vie d''une enveloppe chiffrée au central : 1 à 7 jours (jamais plus, D12)';
COMMENT ON COLUMN patient_reglage_editeur.horaire_defaut_debut_min IS 'Q3 : l''officine sans horaire publié est comptée ouverte de 8 h à 20 h (minutes depuis minuit, heure d''Algérie)';
INSERT INTO patient_reglage_editeur (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

-- ---- 2. Clé secrète des codes de retrait (aucun droit, tirée au premier passage ; l'init la tire dans 03_complements_central.sql) ----
CREATE TABLE IF NOT EXISTS patient_cle_code (
    id       smallint    PRIMARY KEY CONSTRAINT ck_patient_cle_code_id CHECK (id = 1),
    cle      bytea       NOT NULL CONSTRAINT ck_patient_cle_code_cle CHECK (octet_length(cle) = 32),
    cree_le  timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE patient_cle_code IS 'Tracodex Qarib (script 091) : clé secrète du HMAC des codes de retrait (D9) ; tirée une seule fois, jamais rendue, jamais dans le dépôt ; la changer invalide tous les codes en cours.';
INSERT INTO patient_cle_code (id, cle) VALUES (1, gen_random_bytes(32)) ON CONFLICT (id) DO NOTHING;

-- ---- 3. Machine à états du dossier (fermée) ----
CREATE TABLE IF NOT EXISTS patient_etat_transition (
    de    text NOT NULL,
    vers  text NOT NULL,
    PRIMARY KEY (de, vers)
);
COMMENT ON TABLE patient_etat_transition IS 'Tracodex Qarib (script 091) : transitions permises du dossier d''ordonnance (§ 4.2 du plan) ; toute autre est refusée par le déclencheur trg_patient_dossier_garde ; un état sans sortie est final ; aucun droit direct.';
INSERT INTO patient_etat_transition (de, vers) VALUES
    ('recu', 'chez_choix'), ('recu', 'annule'),
    ('chez_choix', 'juge_conforme'), ('chez_choix', 'refuse_illisible'), ('chez_choix', 'refuse_motif'), ('chez_choix', 'refuse_psychotrope'),
    ('chez_choix', 'signale'), ('chez_choix', 'sans_reponse'), ('chez_choix', 'annule'),
    ('juge_conforme', 'complement_en_proposition'), ('juge_conforme', 'reserve'), ('juge_conforme', 'reserve_partiel'), ('juge_conforme', 'refuse_psychotrope'),
    ('juge_conforme', 'signale'), ('juge_conforme', 'sans_reponse'), ('juge_conforme', 'annule'),
    ('complement_en_proposition', 'complement_en_attente_patient'), ('complement_en_proposition', 'complement_en_confirmation'),
    ('complement_en_proposition', 'reserve'), ('complement_en_proposition', 'reserve_partiel'), ('complement_en_proposition', 'signale'),
    ('complement_en_proposition', 'annule'), ('complement_en_proposition', 'expire'),
    ('complement_en_attente_patient', 'complement_en_confirmation'), ('complement_en_attente_patient', 'reserve'), ('complement_en_attente_patient', 'reserve_partiel'),
    ('complement_en_attente_patient', 'signale'), ('complement_en_attente_patient', 'annule'), ('complement_en_attente_patient', 'expire'),
    ('complement_en_confirmation', 'complement_en_attente_patient'), ('complement_en_confirmation', 'reserve'), ('complement_en_confirmation', 'reserve_partiel'),
    ('complement_en_confirmation', 'signale'), ('complement_en_confirmation', 'annule'), ('complement_en_confirmation', 'expire'),
    ('reserve', 'retire'), ('reserve', 'expire'), ('reserve', 'annule'), ('reserve', 'signale'),
    ('reserve_partiel', 'retire'), ('reserve_partiel', 'expire'), ('reserve_partiel', 'annule'), ('reserve_partiel', 'signale'),
    ('reserve_partiel', 'complement_en_attente_patient'), ('reserve_partiel', 'complement_en_confirmation')
ON CONFLICT (de, vers) DO NOTHING;

-- ---- 4. Dossier, choix ordonnés, enveloppes chiffrées, lignes ----
CREATE TABLE IF NOT EXISTS patient_dossier (
    id                      uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    ref_externe             text        NOT NULL CONSTRAINT ck_patient_dossier_ref CHECK (ref_externe ~ '^[A-Za-z0-9_-]{1,64}$'),
    pseudonyme              text        NOT NULL CONSTRAINT ck_patient_dossier_pseudonyme CHECK (pseudonyme ~ '^[A-Za-z0-9_-]{8,64}$'),
    prenom                  text        NOT NULL CONSTRAINT ck_patient_dossier_prenom CHECK (char_length(prenom) BETWEEN 1 AND 60 AND prenom !~ '[<>[:cntrl:]]'),
    langue                  text        NOT NULL DEFAULT 'fr' CONSTRAINT ck_patient_dossier_langue CHECK (langue IN ('fr', 'ar', 'en')),
    etat                    text        NOT NULL DEFAULT 'recu' CONSTRAINT ck_patient_dossier_etat CHECK (etat IN
        ('recu', 'chez_choix', 'juge_conforme', 'complement_en_proposition', 'complement_en_attente_patient', 'complement_en_confirmation',
         'reserve', 'reserve_partiel', 'retire', 'expire', 'annule', 'refuse_illisible', 'refuse_motif', 'refuse_psychotrope', 'signale', 'sans_reponse')),
    nb_choix                smallint    NOT NULL CONSTRAINT ck_patient_dossier_nb_choix CHECK (nb_choix BETWEEN 1 AND 3),
    choix_courant           smallint    CONSTRAINT ck_patient_dossier_choix CHECK (choix_courant BETWEEN 1 AND 3),
    echeance                timestamptz,
    wilaya_ok_hors          boolean     NOT NULL DEFAULT false,
    nb_refus_confirmation   smallint    NOT NULL DEFAULT 0 CONSTRAINT ck_patient_dossier_refus CHECK (nb_refus_confirmation >= 0),
    tour_complement         smallint    NOT NULL DEFAULT 0 CONSTRAINT ck_patient_dossier_tour CHECK (tour_complement BETWEEN 0 AND 2),
    avertissement_version   integer     NOT NULL CONSTRAINT ck_patient_dossier_avertissement CHECK (avertissement_version >= 1),
    origine_id              uuid        REFERENCES patient_dossier (id),
    renvois                 smallint    NOT NULL DEFAULT 0 CONSTRAINT ck_patient_dossier_renvois CHECK (renvois >= 0),
    motif_fin               text        CONSTRAINT ck_patient_dossier_motif_fin CHECK (motif_fin IS NULL OR motif_fin IN
        ('illisible', 'expiree', 'incomplete', 'psychotrope_sensible', 'falsification', 'annule_patient', 'annule_signalement', 'sans_reponse', 'expire', 'retire')),
    cree_le                 timestamptz NOT NULL DEFAULT now(),
    modifie_le              timestamptz NOT NULL DEFAULT now(),
    clos_le                 timestamptz,
    efface_avant            timestamptz NOT NULL,
    CONSTRAINT uq_patient_dossier_ref UNIQUE (ref_externe),
    CONSTRAINT ck_patient_dossier_clos CHECK ((etat IN ('retire', 'expire', 'annule', 'refuse_illisible', 'refuse_motif', 'refuse_psychotrope', 'signale', 'sans_reponse'))
                                              = (clos_le IS NOT NULL)),
    CONSTRAINT ck_patient_dossier_7_jours CHECK (efface_avant > cree_le AND extract(epoch FROM (efface_avant - cree_le)) <= 604800)
);
CREATE INDEX IF NOT EXISTS ix_patient_dossier_pseudonyme ON patient_dossier (pseudonyme, cree_le DESC);
CREATE INDEX IF NOT EXISTS ix_patient_dossier_echeance ON patient_dossier (echeance) WHERE echeance IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_patient_dossier_etat ON patient_dossier (etat, modifie_le DESC);
CREATE INDEX IF NOT EXISTS ix_patient_dossier_origine ON patient_dossier (origine_id) WHERE origine_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_patient_dossier_clos ON patient_dossier (clos_le) WHERE clos_le IS NOT NULL;
COMMENT ON TABLE patient_dossier IS 'Tracodex Qarib (script 091) : dossier d''ordonnance (D1), maître au central ; ni photo, ni téléphone, ni nom : un pseudonyme et un prénom ; machine à états fermée (patient_etat_transition) ; chaque minute, cloud_patient_minuteurs lit les échéances ; aucun droit direct.';
COMMENT ON COLUMN patient_dossier.ref_externe IS 'Identifiant donné par le service patient (idempotence de la relève) : 1 à 64 caractères A-Z a-z 0-9 _ - ; l''identifiant du dossier VU des officines est id (uuid, accepté par le contrôle local ck_patient_ordonnance_locale_dossier)';
COMMENT ON COLUMN patient_dossier.pseudonyme IS 'Identifiant stable du patient donné par le service patient (8 à 64 caractères) : sert aux refus comptés et aux sanctions ; jamais montré à une officine (elle voit « Patient 4F2A », propre à chaque officine)';
COMMENT ON COLUMN patient_dossier.choix_courant IS 'Rang du choix qui détient la demande (puis qui l''a jugée)';

CREATE TABLE IF NOT EXISTS patient_dossier_choix (
    dossier_id   uuid        NOT NULL REFERENCES patient_dossier (id) ON DELETE CASCADE,
    rang         smallint    NOT NULL CONSTRAINT ck_patient_dossier_choix_rang CHECK (rang BETWEEN 1 AND 3),
    officine_id  uuid        NOT NULL REFERENCES officine (id),
    etat         text        NOT NULL DEFAULT 'en_attente' CONSTRAINT ck_patient_dossier_choix_etat CHECK (etat IN
        ('en_attente', 'ouvert', 'accuse', 'jugee', 'sans_reponse', 'ecarte')),
    ouvert_le    timestamptz,
    echeance     timestamptz,
    accuse_le    timestamptz,
    pris_par     bigint,
    pris_le      timestamptz,
    prise_jusqua timestamptz,
    PRIMARY KEY (dossier_id, rang),
    CONSTRAINT uq_patient_dossier_choix_officine UNIQUE (dossier_id, officine_id),
    CONSTRAINT ck_patient_dossier_choix_prise CHECK ((pris_par IS NULL) = (pris_le IS NULL) AND (pris_par IS NULL) = (prise_jusqua IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_patient_dossier_choix_officine ON patient_dossier_choix (officine_id, etat);
COMMENT ON TABLE patient_dossier_choix IS 'Tracodex Qarib (script 091) : 1 à 3 officines choisies par le patient, par ordre (T2) ; une seule voit la demande à la fois (D4) ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS patient_enveloppe (
    dossier_id    uuid        NOT NULL,
    rang          smallint    NOT NULL,
    cle_id        text        NOT NULL CONSTRAINT ck_patient_enveloppe_cle CHECK (cle_id ~ '^[0-9a-f]{16}$'),
    contenu       bytea,
    empreinte     text        NOT NULL CONSTRAINT ck_patient_enveloppe_empreinte CHECK (empreinte ~ '^[0-9a-f]{64}$'),
    taille_octets integer     NOT NULL CONSTRAINT ck_patient_enveloppe_taille CHECK (taille_octets BETWEEN 100 AND 40000000),
    recu_le       timestamptz NOT NULL DEFAULT now(),
    efface_avant  timestamptz NOT NULL,
    efface_le     timestamptz,
    efface_motif  text        CONSTRAINT ck_patient_enveloppe_motif CHECK (efface_motif IS NULL OR efface_motif IN
        ('accuse', 'refus', 'annule', 'signale', 'retire', 'expire', 'sans_reponse', 'echeance')),
    PRIMARY KEY (dossier_id, rang),
    CONSTRAINT fk_patient_enveloppe_choix FOREIGN KEY (dossier_id, rang) REFERENCES patient_dossier_choix (dossier_id, rang) ON DELETE CASCADE,
    CONSTRAINT ck_patient_enveloppe_contenu CHECK (contenu IS NULL OR octet_length(contenu) = taille_octets),
    CONSTRAINT ck_patient_enveloppe_efface CHECK ((contenu IS NULL) = (efface_le IS NOT NULL)),
    CONSTRAINT ck_patient_enveloppe_efface_motif CHECK ((efface_le IS NULL) = (efface_motif IS NULL)),
    CONSTRAINT ck_patient_enveloppe_7_jours CHECK (efface_avant > recu_le AND extract(epoch FROM (efface_avant - recu_le)) <= 604800)
);
CREATE INDEX IF NOT EXISTS ix_patient_enveloppe_echeance ON patient_enveloppe (efface_avant) WHERE contenu IS NOT NULL;
COMMENT ON TABLE patient_enveloppe IS 'Tracodex Qarib (script 091) : photo d''ordonnance CHIFFRÉE dans le téléphone pour UNE officine (D3) ; le central ne peut pas la lire ; effacée (contenu vidé) à l''accusé de l''officine, à l''ordre d''effacement ou au plus tard à 7 jours (ck_patient_enveloppe_7_jours) ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS patient_dossier_ligne (
    dossier_id  uuid        NOT NULL REFERENCES patient_dossier (id) ON DELETE CASCADE,
    ligne       smallint    NOT NULL CONSTRAINT ck_patient_dossier_ligne_ligne CHECK (ligne BETWEEN 1 AND 30),
    libelle     text        NOT NULL CONSTRAINT ck_patient_dossier_ligne_libelle CHECK (char_length(libelle) BETWEEN 1 AND 200 AND libelle !~ '[<>[:cntrl:]]'),
    quantite    integer     NOT NULL CONSTRAINT ck_patient_dossier_ligne_quantite CHECK (quantite BETWEEN 1 AND 999),
    produit_id  bigint,
    cle         text,
    etat        text        NOT NULL CONSTRAINT ck_patient_dossier_ligne_etat CHECK (etat IN
        ('disponible', 'manquant', 'a_voir_comptoir', 'complement_reserve', 'manquant_partout')),
    PRIMARY KEY (dossier_id, ligne),
    CONSTRAINT ck_patient_dossier_ligne_cle CHECK (cle IS NULL OR produit_id IS NOT NULL)
);
COMMENT ON TABLE patient_dossier_ligne IS 'Tracodex Qarib (script 091) : lignes de l''ordonnance désignées par le pharmacien 1 (D6) ; cle = clé produit commune (cloud_reseau_cle), vide = « à voir au comptoir » (T10) ; ce sont des données de santé liées à un pseudonyme : jamais dans un journal, effacées par la purge de conservation ; aucun droit direct.';

-- ---- 5. Jugements (aucune image), réservations virtuelles, compléments ----
CREATE TABLE IF NOT EXISTS patient_jugement (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    dossier_id  uuid        NOT NULL REFERENCES patient_dossier (id) ON DELETE CASCADE,
    officine_id uuid        NOT NULL REFERENCES officine (id),
    rang        smallint    NOT NULL CONSTRAINT ck_patient_jugement_rang CHECK (rang BETWEEN 1 AND 3),
    employe_id  bigint      NOT NULL,
    decision    text        NOT NULL CONSTRAINT ck_patient_jugement_decision CHECK (decision IN ('conforme', 'non_conforme')),
    motif       text        CONSTRAINT ck_patient_jugement_motif CHECK (motif IS NULL OR motif IN ('illisible', 'expiree', 'incomplete', 'psychotrope_sensible', 'falsification')),
    compte      boolean     NOT NULL DEFAULT false,
    bascule_auto boolean    NOT NULL DEFAULT false,
    juge_le     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_patient_jugement_coherent CHECK ((decision = 'conforme') = (motif IS NULL)),
    CONSTRAINT ck_patient_jugement_compte CHECK (compte = (motif IN ('expiree', 'incomplete', 'psychotrope_sensible', 'falsification'))),
    CONSTRAINT ck_patient_jugement_bascule CHECK (NOT bascule_auto OR motif = 'psychotrope_sensible')
);
CREATE INDEX IF NOT EXISTS ix_patient_jugement_dossier ON patient_jugement (dossier_id);
CREATE INDEX IF NOT EXISTS ix_patient_jugement_officine ON patient_jugement (officine_id, juge_le DESC);
COMMENT ON TABLE patient_jugement IS 'Tracodex Qarib (script 091) : jugement de l''ordonnance par un pharmacien (officine, identifiant d''employé local, décision, motif) ; AUCUNE image ; ajout seul ; aucun droit direct.';

CREATE OR REPLACE FUNCTION cloud_patient_ajout_seul() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' AND coalesce(current_setting('cloud.patient_purge', true), '') = 'on' THEN RETURN OLD; END IF;
    RAISE EXCEPTION '% : table en ajout seul (ni modification ni effacement).', TG_TABLE_NAME USING ERRCODE = '23514';
END $$;
DROP TRIGGER IF EXISTS trg_patient_jugement_ajout_seul ON patient_jugement;
CREATE TRIGGER trg_patient_jugement_ajout_seul BEFORE UPDATE OR DELETE ON patient_jugement FOR EACH ROW EXECUTE FUNCTION cloud_patient_ajout_seul();

CREATE TABLE IF NOT EXISTS patient_complement (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    dossier_id    uuid        NOT NULL REFERENCES patient_dossier (id) ON DELETE CASCADE,
    rang          smallint    NOT NULL CONSTRAINT ck_patient_complement_rang CHECK (rang >= 1),
    tour          smallint    NOT NULL DEFAULT 1 CONSTRAINT ck_patient_complement_tour CHECK (tour BETWEEN 1 AND 2),
    officine_id   uuid        NOT NULL REFERENCES officine (id),
    origine       text        NOT NULL CONSTRAINT ck_patient_complement_origine CHECK (origine IN ('pharmacien', 'choix_patient', 'cascade', 'ajout_patient')),
    etat          text        NOT NULL CONSTRAINT ck_patient_complement_etat CHECK (etat IN
        ('attente_patient', 'en_confirmation', 'confirme', 'refuse', 'sans_reponse', 'refuse_patient', 'annule')),
    accord_requis text        CONSTRAINT ck_patient_complement_accord CHECK (accord_requis IS NULL OR accord_requis IN ('proposition', 'hors_wilaya')),
    hors_wilaya   boolean     NOT NULL DEFAULT false,
    proposee_le   timestamptz NOT NULL DEFAULT now(),
    echeance      timestamptz,
    repondue_le   timestamptz,
    motif_refus   text        CONSTRAINT ck_patient_complement_motif CHECK (motif_refus IS NULL OR motif_refus IN ('rupture', 'ferme', 'autre')),
    employe_id    bigint,
    CONSTRAINT uq_patient_complement_officine UNIQUE (dossier_id, officine_id),
    CONSTRAINT ck_patient_complement_attente CHECK ((etat = 'attente_patient') = (accord_requis IS NOT NULL))
);
CREATE INDEX IF NOT EXISTS ix_patient_complement_officine ON patient_complement (officine_id, etat);
CREATE INDEX IF NOT EXISTS ix_patient_complement_echeance ON patient_complement (echeance) WHERE etat IN ('attente_patient', 'en_confirmation');
COMMENT ON TABLE patient_complement IS 'Tracodex Qarib (script 091, utilisée par le 092) : officine qui complète les lignes manquantes (proposée par le pharmacien, choix du patient, cascade centrale ou ajout du patient) ; elle ne voit JAMAIS la photo (T9, D3) ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS patient_complement_ligne (
    complement_id bigint   NOT NULL REFERENCES patient_complement (id) ON DELETE CASCADE,
    ligne         smallint NOT NULL CONSTRAINT ck_patient_complement_ligne_ligne CHECK (ligne BETWEEN 1 AND 30),
    PRIMARY KEY (complement_id, ligne)
);
COMMENT ON TABLE patient_complement_ligne IS 'Tracodex Qarib (script 091) : lignes du dossier demandées à l''officine du complément ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS patient_reservation (
    id            uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    dossier_id    uuid        NOT NULL REFERENCES patient_dossier (id) ON DELETE CASCADE,
    officine_id   uuid        NOT NULL REFERENCES officine (id),
    role          text        NOT NULL CONSTRAINT ck_patient_reservation_role CHECK (role IN ('principale', 'complement')),
    complement_id bigint      REFERENCES patient_complement (id),
    code_hmac     bytea       NOT NULL CONSTRAINT ck_patient_reservation_code CHECK (octet_length(code_hmac) = 32),
    etat          text        NOT NULL DEFAULT 'active' CONSTRAINT ck_patient_reservation_etat CHECK (etat IN ('active', 'retiree', 'expiree', 'annulee')),
    cree_le       timestamptz NOT NULL DEFAULT now(),
    expire_le     timestamptz NOT NULL,
    retiree_le    timestamptz,
    retrait_ref   text        CONSTRAINT ck_patient_reservation_ref CHECK (retrait_ref IS NULL OR retrait_ref ~ '^[A-Za-z0-9_.:-]{1,64}$'),
    CONSTRAINT uq_patient_reservation_code UNIQUE (code_hmac),
    CONSTRAINT uq_patient_reservation_officine UNIQUE (dossier_id, officine_id),
    CONSTRAINT ck_patient_reservation_retiree CHECK ((etat = 'retiree') = (retiree_le IS NOT NULL)),
    CONSTRAINT ck_patient_reservation_complement CHECK ((role = 'complement') = (complement_id IS NOT NULL))
);
CREATE INDEX IF NOT EXISTS ix_patient_reservation_officine ON patient_reservation (officine_id, etat);
CREATE INDEX IF NOT EXISTS ix_patient_reservation_expiration ON patient_reservation (expire_le) WHERE etat = 'active';
CREATE INDEX IF NOT EXISTS ix_patient_reservation_complement ON patient_reservation (complement_id) WHERE complement_id IS NOT NULL;
COMMENT ON TABLE patient_reservation IS 'Tracodex Qarib (script 091) : mise de côté VIRTUELLE chez une officine (T1 : aucun mouvement de stock), un code par officine (D9 : 8 caractères, 40 bits, stocké en HMAC, usage unique) ; le code n''existe en clair que dans le message au patient ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS patient_reservation_ligne (
    reservation_id uuid          NOT NULL REFERENCES patient_reservation (id) ON DELETE CASCADE,
    ligne          smallint      NOT NULL,
    produit_id     bigint        NOT NULL,
    cle            text,
    quantite       integer       NOT NULL CONSTRAINT ck_patient_reservation_ligne_quantite CHECK (quantite BETWEEN 1 AND 999),
    prix_annonce   numeric(12,2) NOT NULL CONSTRAINT ck_patient_reservation_ligne_prix CHECK (prix_annonce >= 0),
    PRIMARY KEY (reservation_id, ligne)
);
CREATE INDEX IF NOT EXISTS ix_patient_reservation_ligne_cle ON patient_reservation_ligne (cle) WHERE cle IS NOT NULL;
COMMENT ON TABLE patient_reservation_ligne IS 'Tracodex Qarib (script 091) : lignes mises de côté (identifiant du produit DANS L''OFFICINE, clé commune, quantité, prix annoncé par ce pharmacien : T11) ; aucun droit direct.';

-- ---- 6. Refus comptés, sanctions, signalements, recours, activations ----
CREATE TABLE IF NOT EXISTS patient_refus_compte (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    pseudonyme  text        NOT NULL CONSTRAINT ck_patient_refus_compte_pseudonyme CHECK (pseudonyme ~ '^[A-Za-z0-9_-]{8,64}$'),
    le          timestamptz NOT NULL DEFAULT now(),
    motif       text        NOT NULL CONSTRAINT ck_patient_refus_compte_motif CHECK (motif IN ('expiree', 'incomplete', 'psychotrope_sensible', 'falsification'))
);
CREATE INDEX IF NOT EXISTS ix_patient_refus_compte_pseudonyme ON patient_refus_compte (pseudonyme, le DESC);
COMMENT ON TABLE patient_refus_compte IS 'Tracodex Qarib (script 091) : trace des refus comptés (T14) : pseudonyme, date, motif SEULEMENT (ni dossier, ni officine, ni produit) ; « illisible » n''y entre jamais ; effacée à la fin de la clôture (cloud_patient_purger) ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS patient_sanction (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    pseudonyme   text        NOT NULL CONSTRAINT ck_patient_sanction_pseudonyme CHECK (pseudonyme ~ '^[A-Za-z0-9_-]{8,64}$'),
    type         text        NOT NULL CONSTRAINT ck_patient_sanction_type CHECK (type IN ('rappel', 'dernier', 'cloture', 'suspension_signalement', 'blocage_signalement')),
    debut        timestamptz NOT NULL DEFAULT now(),
    fin          timestamptz,
    signalement_id bigint,
    levee_le     timestamptz,
    levee_motif  text        CONSTRAINT ck_patient_sanction_levee_motif CHECK (levee_motif IS NULL OR levee_motif IN ('infirme', 'recours', 'decision')),
    CONSTRAINT ck_patient_sanction_fin CHECK ((type IN ('cloture', 'blocage_signalement')) = (fin IS NOT NULL)),
    CONSTRAINT ck_patient_sanction_duree CHECK (fin IS NULL OR fin > debut),
    CONSTRAINT ck_patient_sanction_levee CHECK ((levee_le IS NULL) = (levee_motif IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_patient_sanction_pseudonyme ON patient_sanction (pseudonyme, type);
CREATE INDEX IF NOT EXISTS ix_patient_sanction_fin ON patient_sanction (fin) WHERE fin IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_patient_sanction_signalement ON patient_sanction (signalement_id) WHERE signalement_id IS NOT NULL;
COMMENT ON TABLE patient_sanction IS 'Tracodex Qarib (script 091) : rappel et dernier avertissement (informatifs), clôture (blocage du compte et du numéro, 1 an), suspension puis blocage décidés sur signalement (2 ans) ; le service patient applique le blocage du numéro (Q1) ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS patient_signalement (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    dossier_id    uuid        REFERENCES patient_dossier (id) ON DELETE SET NULL,
    officine_id   uuid        NOT NULL REFERENCES officine (id),
    employe_id    bigint      NOT NULL,
    pseudonyme    text        NOT NULL CONSTRAINT ck_patient_signalement_pseudonyme CHECK (pseudonyme ~ '^[A-Za-z0-9_-]{8,64}$'),
    motif         text        NOT NULL CONSTRAINT ck_patient_signalement_motif CHECK (motif IN ('falsification', 'trafic', 'menace', 'autre')),
    commentaire   text        NOT NULL CONSTRAINT ck_patient_signalement_commentaire CHECK (char_length(commentaire) BETWEEN 3 AND 500 AND commentaire !~ '[<>[:cntrl:]]'),
    etat          text        NOT NULL DEFAULT 'ouvert' CONSTRAINT ck_patient_signalement_etat CHECK (etat IN ('ouvert', 'confirme', 'infirme')),
    signale_le    timestamptz NOT NULL DEFAULT now(),
    decision_le   timestamptz,
    decision_par  uuid        REFERENCES compte_distant (id),
    decision_texte text       CONSTRAINT ck_patient_signalement_texte CHECK (decision_texte IS NULL OR (char_length(decision_texte) BETWEEN 3 AND 500 AND decision_texte !~ '[<>[:cntrl:]]')),
    CONSTRAINT ck_patient_signalement_decision CHECK ((etat = 'ouvert') = (decision_le IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_patient_signalement_etat ON patient_signalement (etat, signale_le DESC);
CREATE INDEX IF NOT EXISTS ix_patient_signalement_officine ON patient_signalement (officine_id, etat, decision_le);
CREATE INDEX IF NOT EXISTS ix_patient_signalement_dossier ON patient_signalement (dossier_id);
CREATE INDEX IF NOT EXISTS ix_patient_signalement_decision_par ON patient_signalement (decision_par) WHERE decision_par IS NOT NULL;
COMMENT ON TABLE patient_signalement IS 'Tracodex Qarib (script 091) : signalement par un pharmacien (le dossier est effacé par la purge, le signalement décidé reste le temps du compteur des infirmés) (D11 : motif d''une liste fermée, commentaire libre de 500 caractères, SANS la photo ; l''interface avertit « ne recopiez pas l''ordonnance ») ; décision de l''éditeur (confirme : blocage 2 ans ; infirme : compte rétabli, signalement compté contre l''officine) ; le commentaire n''est jamais journalisé ; aucun droit direct.';

DO $fk$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_patient_sanction_signalement' AND conrelid = 'patient_sanction'::regclass) THEN
        ALTER TABLE patient_sanction ADD CONSTRAINT fk_patient_sanction_signalement FOREIGN KEY (signalement_id) REFERENCES patient_signalement (id) ON DELETE SET NULL;
    END IF;
END $fk$;

CREATE TABLE IF NOT EXISTS patient_recours (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    sanction_id  bigint      NOT NULL REFERENCES patient_sanction (id) ON DELETE CASCADE,
    pseudonyme   text        NOT NULL CONSTRAINT ck_patient_recours_pseudonyme CHECK (pseudonyme ~ '^[A-Za-z0-9_-]{8,64}$'),
    texte        text        NOT NULL CONSTRAINT ck_patient_recours_texte CHECK (char_length(texte) BETWEEN 3 AND 500 AND texte !~ '[<>[:cntrl:]]'),
    depose_le    timestamptz NOT NULL DEFAULT now(),
    echeance     timestamptz NOT NULL,
    etat         text        NOT NULL DEFAULT 'ouvert' CONSTRAINT ck_patient_recours_etat CHECK (etat IN ('ouvert', 'accepte', 'rejete')),
    reponse      text        CONSTRAINT ck_patient_recours_reponse CHECK (reponse IS NULL OR (char_length(reponse) BETWEEN 3 AND 500 AND reponse !~ '[<>[:cntrl:]]')),
    decide_le    timestamptz,
    decide_par   uuid        REFERENCES compte_distant (id),
    CONSTRAINT uq_patient_recours_sanction UNIQUE (sanction_id),
    CONSTRAINT ck_patient_recours_decision CHECK ((etat = 'ouvert') = (decide_le IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_patient_recours_etat ON patient_recours (etat, echeance);
CREATE INDEX IF NOT EXISTS ix_patient_recours_decide_par ON patient_recours (decide_par) WHERE decide_par IS NOT NULL;
COMMENT ON TABLE patient_recours IS 'Tracodex Qarib (script 091) : recours du patient après une suspension, un blocage ou une clôture (Q4 : l''éditeur tranche en 7 jours, réponse motivée, UN recours par décision) ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS patient_activation (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    officine_id  uuid        NOT NULL REFERENCES officine (id),
    employe_id   bigint      NOT NULL,
    etat         text        NOT NULL DEFAULT 'en_attente' CONSTRAINT ck_patient_activation_etat CHECK (etat IN ('en_attente', 'actif', 'refuse', 'expire')),
    demandee_le  timestamptz NOT NULL DEFAULT now(),
    resultat_le  timestamptz,
    CONSTRAINT ck_patient_activation_resultat CHECK ((etat = 'en_attente') = (resultat_le IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_patient_activation_officine ON patient_activation (officine_id, demandee_le DESC);
COMMENT ON TABLE patient_activation IS 'Tracodex Qarib (script 091) : activation d''un compte au comptoir (QR scanné par un employé) ; le jeton du QR n''est gardé nulle part (il part dans la file du relais jusqu''à l''accusé) ; le service patient répond (actif, refusé, expiré) ; aucun droit direct.';

-- ---- 7. Files : messages vers le service patient, ordres d'effacement vers les officines, essais de codes ----
CREATE TABLE IF NOT EXISTS patient_relais_file (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    dossier_id  uuid        REFERENCES patient_dossier (id) ON DELETE CASCADE,
    pseudonyme  text        CONSTRAINT ck_patient_relais_pseudonyme CHECK (pseudonyme IS NULL OR pseudonyme ~ '^[A-Za-z0-9_-]{8,64}$'),
    type        text        NOT NULL CONSTRAINT ck_patient_relais_type CHECK (type IN
        ('dossier', 'code', 'message', 'sanction', 'sanction_levee', 'effacement', 'activation', 'recours')),
    charge      jsonb       NOT NULL DEFAULT '{}'::jsonb CONSTRAINT ck_patient_relais_charge CHECK (jsonb_typeof(charge) = 'object'),
    cree_le     timestamptz NOT NULL DEFAULT now(),
    envoye_le   timestamptz,
    essais      smallint    NOT NULL DEFAULT 0 CONSTRAINT ck_patient_relais_essais CHECK (essais >= 0),
    accuse_le   timestamptz
);
CREATE INDEX IF NOT EXISTS ix_patient_relais_a_envoyer ON patient_relais_file (id) WHERE accuse_le IS NULL;
CREATE INDEX IF NOT EXISTS ix_patient_relais_dossier ON patient_relais_file (dossier_id) WHERE dossier_id IS NOT NULL;
COMMENT ON TABLE patient_relais_file IS 'Tracodex Qarib (script 091) : messages à remettre au service patient (le central l''appelle : connexions initiées par le central) ; état du dossier (résumé), code en clair UNE fois (vidé à l''accusé), messages, sanctions, ordres d''effacement ; ni téléphone ni photo ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS patient_effacement_officine (
    dossier_id   uuid        NOT NULL REFERENCES patient_dossier (id) ON DELETE CASCADE,
    officine_id  uuid        NOT NULL REFERENCES officine (id),
    ordonne_le   timestamptz NOT NULL DEFAULT now(),
    accuse_le    timestamptz,
    PRIMARY KEY (dossier_id, officine_id)
);
CREATE INDEX IF NOT EXISTS ix_patient_effacement_officine ON patient_effacement_officine (officine_id) WHERE accuse_le IS NULL;
COMMENT ON TABLE patient_effacement_officine IS 'Tracodex Qarib (script 091) : ordres d''effacement de la photo vers une officine (refus, annulation, signalement, retrait) ; l''officine accuse quand c''est fait ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS patient_code_essai (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    officine_id  uuid        NOT NULL REFERENCES officine (id),
    le           timestamptz NOT NULL DEFAULT now(),
    resultat     text        NOT NULL CONSTRAINT ck_patient_code_essai_resultat CHECK (resultat IN ('faux', 'limite'))
);
CREATE INDEX IF NOT EXISTS ix_patient_code_essai ON patient_code_essai (officine_id, le DESC);
COMMENT ON TABLE patient_code_essai IS 'Tracodex Qarib (script 091, utilisée par le 092) : codes de retrait faux par officine (D9 : devinette) ; jamais le code saisi ; aucun droit direct.';

-- ---- 8. Aucun droit direct sur ces tables ; classement des deux miroirs dans la conservation (071) ----
DO $droits$
DECLARE t text; r text;
BEGIN
    FOREACH t IN ARRAY ARRAY['patient_charte', 'patient_reglage_editeur', 'patient_cle_code', 'patient_etat_transition', 'patient_dossier', 'patient_dossier_choix',
                             'patient_enveloppe', 'patient_dossier_ligne', 'patient_jugement', 'patient_complement', 'patient_complement_ligne', 'patient_reservation',
                             'patient_reservation_ligne', 'patient_refus_compte', 'patient_sanction', 'patient_signalement', 'patient_recours', 'patient_activation',
                             'patient_relais_file', 'patient_effacement_officine', 'patient_code_essai'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', t);
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON %I FROM %I', t, r); END IF;
        END LOOP;
    END LOOP;
    FOREACH t IN ARRAY ARRAY['patient_jugement', 'patient_complement', 'patient_refus_compte', 'patient_sanction', 'patient_signalement', 'patient_recours',
                             'patient_activation', 'patient_relais_file', 'patient_code_essai'] LOOP
        EXECUTE format('REVOKE ALL ON SEQUENCE %s FROM PUBLIC', pg_get_serial_sequence(t, 'id'));
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON SEQUENCE %s FROM %I', pg_get_serial_sequence(t, 'id'), r); END IF;
        END LOOP;
    END LOOP;
END $droits$;

INSERT INTO cloud_conservation_miroir (nom_table, regle, mere, lien, ordre, colonne_date, motif) VALUES
    ('patient_cle',     'garde', NULL, NULL, NULL, NULL, 'paramètre : clé publique Qarib de l''officine (ordonnance et réservation), une ligne par version (script 212 ; classée au script 091)'),
    ('patient_reglage', 'garde', NULL, NULL, NULL, NULL, 'paramètre : réglage et accord Qarib « ordonnance et réservation » de l''officine, une ligne par officine (script 212 ; classé au script 091)')
ON CONFLICT (nom_table) DO UPDATE SET regle = EXCLUDED.regle, mere = EXCLUDED.mere, lien = EXCLUDED.lien, ordre = EXCLUDED.ordre,
    colonne_date = EXCLUDED.colonne_date, motif = EXCLUDED.motif;

-- Index partiels des lignes absentes (036) pour les deux miroirs patient_* (même règle que le script 080)
DO $index$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['patient_cle', 'patient_reglage'] LOOP
        EXECUTE format('CREATE INDEX IF NOT EXISTS %I ON public.%I (officine_id, sync_absente_le) WHERE sync_absente_le IS NOT NULL',
                       'ix_abs_' || left(t, 47) || '_' || left(md5(t), 8), t);
    END LOOP;
END $index$;

-- ---- 9. Garde du dossier : machine à états fermée, identité immuable, effacement par la purge seulement ----
CREATE OR REPLACE FUNCTION cloud_patient_dossier_garde() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF coalesce(current_setting('cloud.patient_purge', true), '') <> 'on' THEN
            RAISE EXCEPTION 'patient_dossier : un dossier ne s''efface que par la purge de conservation.' USING ERRCODE = '23514';
        END IF;
        RETURN OLD;
    END IF;
    IF NEW.id IS DISTINCT FROM OLD.id OR NEW.ref_externe IS DISTINCT FROM OLD.ref_externe OR NEW.pseudonyme IS DISTINCT FROM OLD.pseudonyme
       OR NEW.cree_le IS DISTINCT FROM OLD.cree_le OR NEW.nb_choix IS DISTINCT FROM OLD.nb_choix OR NEW.origine_id IS DISTINCT FROM OLD.origine_id THEN
        RAISE EXCEPTION 'patient_dossier : identité du dossier immuable.' USING ERRCODE = '23514';
    END IF;
    IF NEW.etat IS DISTINCT FROM OLD.etat AND NOT EXISTS (SELECT 1 FROM patient_etat_transition t WHERE t.de = OLD.etat AND t.vers = NEW.etat) THEN
        RAISE EXCEPTION 'patient_dossier : transition interdite % -> %', OLD.etat, NEW.etat USING ERRCODE = '23514';
    END IF;
    NEW.modifie_le := now();
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_patient_dossier_garde ON patient_dossier;
CREATE TRIGGER trg_patient_dossier_garde BEFORE UPDATE OR DELETE ON patient_dossier FOR EACH ROW EXECUTE FUNCTION cloud_patient_dossier_garde();

-- ---- 10. Outils internes (jamais accordés) ----
-- Le service patient est-il ouvert ? (interrupteur allumé et charte exigée)
CREATE OR REPLACE FUNCTION cloud_patient_ouvert() RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce((SELECT g.active AND g.charte_version_exigee IS NOT NULL FROM patient_reglage_editeur g WHERE g.id = 1), false)
$$;
COMMENT ON FUNCTION cloud_patient_ouvert() IS 'Tracodex Qarib (script 091) : interrupteur de l''éditeur allumé ET charte exigée ; faux par défaut.';

-- Libellé « Patient 4F2A » vu d'UNE officine : propre à chaque officine (aucun recoupement entre officines)
CREATE OR REPLACE FUNCTION cloud_patient_libelle(p_pseudonyme text, p_officine uuid) RETURNS text
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT 'Patient ' || upper(substr(encode(sha256(convert_to(p_pseudonyme || ':' || p_officine::text, 'UTF8')), 'hex'), 1, 4))
$$;

-- Officine adhérente à « ordonnance et réservation » : accord de la charte exigée donné et non retiré, réglage local actif, clé Qarib en service,
-- non résiliée, non exclue par l'éditeur, non silencieuse (dernier lot reçu depuis moins de officine_silence_jours, seuil de la vitrine : script 080) (miroirs cloisonnés : l'officine est posée le temps de la lecture, puis rétablie)
CREATE OR REPLACE FUNCTION cloud_patient_officine_adherente(p_officine uuid) RETURNS boolean
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_prec text := current_setting('app.officine_id', true); v_ok boolean; v_exigee integer; v_silence integer;
BEGIN
    IF p_officine IS NULL THEN RETURN false; END IF;
    IF NOT EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NULL)
       OR EXISTS (SELECT 1 FROM vitrine_exclusion x WHERE x.officine_id = p_officine AND x.levee_le IS NULL) THEN
        RETURN false;
    END IF;
    SELECT g.charte_version_exigee INTO v_exigee FROM patient_reglage_editeur g WHERE g.id = 1;
    SELECT v.officine_silence_jours INTO v_silence FROM vitrine_reglage v WHERE v.id = 1;
    PERFORM set_config('app.officine_id', p_officine::text, true);
    SELECT EXISTS (SELECT 1 FROM patient_reglage r WHERE r.officine_id = p_officine AND r.id = 1 AND r.sync_absente_le IS NULL
                   AND coalesce(r.active, false) AND coalesce(r.accord, false) AND r.retrait_le IS NULL AND r.charte_version >= coalesce(v_exigee, 1))
       AND EXISTS (SELECT 1 FROM patient_cle c WHERE c.officine_id = p_officine AND c.sync_absente_le IS NULL AND c.retiree_le IS NULL)
       AND EXISTS (SELECT 1 FROM officine_epoque e WHERE e.officine_id = p_officine AND e.dernier_recu_le >= now() - make_interval(days => coalesce(v_silence, 15)))
    INTO v_ok;
    PERFORM set_config('app.officine_id', coalesce(v_prec, ''), true);
    RETURN coalesce(v_ok, false);
END $$;
COMMENT ON FUNCTION cloud_patient_officine_adherente(uuid) IS 'Tracodex Qarib (script 091) : l''officine a-t-elle accepté la charte exigée, activé « ordonnance et réservation » et publié sa clé Qarib (D14) ? Lecture des miroirs patient_reglage et patient_cle.';

-- Échéance : p_minutes d'OUVERTURE à partir de p_depuis (T12, Q3) ; semaine type vitrine_horaire, exceptions vitrine_exception, jours fériés si la fiche
-- les ferme ; officine sans horaire publié : horaires par défaut du réglage (8 h - 20 h) ; heure d'Algérie ; au plus 21 jours d'avance
CREATE OR REPLACE FUNCTION cloud_patient_echeance_ouverture(p_officine uuid, p_depuis timestamptz, p_minutes integer) RETURNS timestamptz
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE
    v_prec text := current_setting('app.officine_id', true); g patient_reglage_editeur;
    v_reste numeric := greatest(coalesce(p_minutes, 0), 0); v_loc timestamp := p_depuis AT TIME ZONE 'Africa/Algiers';
    v_jour date; v_depart numeric; i int; k int; v_a numeric; v_b numeric; v_dispo numeric; v_plages smallint[]; v_nature text;
    v_sans boolean; v_ferie boolean; v_res timestamptz := NULL; v_pub_ferme boolean;
BEGIN
    IF v_reste = 0 THEN RETURN p_depuis; END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    PERFORM set_config('app.officine_id', p_officine::text, true);
    v_sans := NOT EXISTS (SELECT 1 FROM vitrine_horaire h WHERE h.officine_id = p_officine AND h.sync_absente_le IS NULL);
    SELECT coalesce(bool_or(x.feries = 'ferme'), false) INTO v_pub_ferme FROM vitrine_publication x WHERE x.officine_id = p_officine AND x.id = 1 AND x.sync_absente_le IS NULL;
    FOR i IN 0..21 LOOP
        v_jour := v_loc::date + i;
        v_depart := CASE WHEN i = 0 THEN extract(epoch FROM (v_loc - v_loc::date::timestamp)) / 60 ELSE 0 END;
        v_plages := NULL; v_nature := NULL;
        SELECT x.nature, x.plages INTO v_nature, v_plages FROM vitrine_exception x
        WHERE x.officine_id = p_officine AND x.sync_absente_le IS NULL AND v_jour BETWEEN x.du AND x.au ORDER BY x.id DESC LIMIT 1;
        IF v_nature = 'fermee' THEN
            v_plages := NULL;
        ELSIF v_nature = 'horaires' THEN
            NULL;
        ELSE
            v_ferie := v_pub_ferme AND EXISTS (SELECT 1 FROM vitrine_jour_ferie f WHERE f.jour = v_jour AND f.retire_le IS NULL);
            IF v_ferie THEN
                v_plages := NULL;
            ELSIF v_sans THEN
                v_plages := ARRAY[g.horaire_defaut_debut_min, g.horaire_defaut_fin_min]::smallint[];
            ELSE
                SELECT array_agg(p ORDER BY o) INTO v_plages FROM (
                    SELECT h.debut_min AS p, h.debut_min * 2 AS o FROM vitrine_horaire h
                    WHERE h.officine_id = p_officine AND h.sync_absente_le IS NULL AND h.jour = extract(isodow FROM v_jour)::int
                    UNION ALL
                    SELECT h.fin_min, h.debut_min * 2 + 1 FROM vitrine_horaire h
                    WHERE h.officine_id = p_officine AND h.sync_absente_le IS NULL AND h.jour = extract(isodow FROM v_jour)::int) z;
            END IF;
        END IF;
        IF v_plages IS NOT NULL THEN
            FOR k IN 1..cardinality(v_plages) BY 2 LOOP
                v_a := greatest(v_plages[k], v_depart); v_b := v_plages[k + 1];
                IF v_b > v_a THEN
                    v_dispo := v_b - v_a;
                    IF v_dispo >= v_reste THEN
                        v_res := (v_jour::timestamp + ((v_a + v_reste)::double precision * interval '1 minute')) AT TIME ZONE 'Africa/Algiers';
                        EXIT;
                    END IF;
                    v_reste := v_reste - v_dispo;
                END IF;
            END LOOP;
        END IF;
        EXIT WHEN v_res IS NOT NULL;
    END LOOP;
    PERFORM set_config('app.officine_id', coalesce(v_prec, ''), true);
    RETURN coalesce(v_res, p_depuis + interval '21 days');
END $$;
COMMENT ON FUNCTION cloud_patient_echeance_ouverture(uuid, timestamptz, integer) IS 'Tracodex Qarib (script 091) : fin d''un délai compté en minutes d''OUVERTURE de l''officine (T12) ; horaires publiés (semaine type, exceptions, jours fériés) sinon 8 h - 20 h (Q3) ; heure d''Algérie ; au plus 21 jours.';

-- Code de retrait : 8 caractères (alphabet de Crockford, 40 bits), HMAC-SHA256 avec la clé secrète du central
CREATE OR REPLACE FUNCTION cloud_patient_code_normaliser(p_code text) RETURNS text
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT translate(upper(regexp_replace(coalesce(p_code, ''), '[\s-]', '', 'g')), 'OIL', '011')
$$;
CREATE OR REPLACE FUNCTION cloud_patient_code_hmac(p_code text) RETURNS bytea
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT hmac(convert_to(cloud_patient_code_normaliser(p_code), 'UTF8'), k.cle, 'sha256') FROM patient_cle_code k WHERE k.id = 1
$$;
CREATE OR REPLACE FUNCTION cloud_patient_code_tirer(OUT code text, OUT empreinte bytea)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE b bytea; n bigint; i int; s text; h bytea;
BEGIN
    LOOP
        b := gen_random_bytes(5); n := 0;
        FOR i IN 0..4 LOOP n := (n << 8) | get_byte(b, i); END LOOP;
        s := '';
        FOR i IN REVERSE 7..0 LOOP s := s || substr('0123456789ABCDEFGHJKMNPQRSTVWXYZ', ((n >> (5 * i)) & 31)::int + 1, 1); END LOOP;
        h := cloud_patient_code_hmac(s);
        IF h IS NULL THEN RAISE EXCEPTION 'Clé des codes absente (script 091 à repasser).'; END IF;
        IF NOT EXISTS (SELECT 1 FROM patient_reservation r WHERE r.code_hmac = h) THEN code := s; empreinte := h; RETURN; END IF;
    END LOOP;
END $$;

-- File des messages vers le service patient
CREATE OR REPLACE FUNCTION cloud_patient_relais_noter(p_dossier uuid, p_pseudonyme text, p_type text, p_charge jsonb) RETURNS bigint
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_id bigint;
BEGIN
    INSERT INTO patient_relais_file (dossier_id, pseudonyme, type, charge) VALUES (p_dossier, p_pseudonyme, p_type, coalesce(p_charge, '{}'::jsonb)) RETURNING id INTO v_id;
    RETURN v_id;
END $$;

-- Dernier état d'une sanction qui BLOQUE le compte (suspension sur signalement, blocage, clôture) : une ligne ou aucune
CREATE OR REPLACE FUNCTION cloud_patient_sanction_active(p_pseudonyme text, OUT sanction_id bigint, OUT type text, OUT fin timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT s.id, s.type, s.fin FROM patient_sanction s
    WHERE s.pseudonyme = p_pseudonyme AND s.type IN ('suspension_signalement', 'blocage_signalement', 'cloture') AND s.levee_le IS NULL AND (s.fin IS NULL OR s.fin > now())
    ORDER BY CASE s.type WHEN 'blocage_signalement' THEN 1 WHEN 'cloture' THEN 2 ELSE 3 END, s.id DESC LIMIT 1
$$;

-- Résumé d'un dossier pour le patient (sans le code, sans la photo) ; officines rendues avec wilaya « code » ET « nom »
-- Garde de rejeu (revue du 2026-12-14) : définition remplacée par le script central 137 (Qarib sans prix, psychotrope reconnu par sa
-- classe) ; rejouer ce script après 137 ne la ramène pas en arrière (marqueur : « Script 137 » dans la définition).
DO $rejeu137$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_patient_dossier_resume(uuid)')) LIKE '%Script 137%' THEN
        RAISE NOTICE 'cloud_patient_dossier_resume : définition plus récente (script 137) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_patient_dossier_resume(p_dossier uuid) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT jsonb_build_object(
        'id', d.id, 'ref', d.ref_externe, 'etat', d.etat, 'choixCourant', d.choix_courant, 'echeance', d.echeance, 'horsWilayaAccord', d.wilaya_ok_hors,
        'renvois', d.renvois, 'motifFin', d.motif_fin, 'majLe', d.modifie_le,
        'renvoiPossible', d.etat = 'refuse_illisible' AND d.renvois < (SELECT g.renvois_max FROM patient_reglage_editeur g WHERE g.id = 1),
        'choix', coalesce((SELECT jsonb_agg(jsonb_build_object('rang', c.rang, 'officine', c.officine_id, 'etat', c.etat) ORDER BY c.rang)
                           FROM patient_dossier_choix c WHERE c.dossier_id = d.id), '[]'::jsonb),
        'lignes', coalesce((SELECT jsonb_agg(jsonb_build_object('ligne', l.ligne, 'libelle', l.libelle, 'quantite', l.quantite, 'etat', l.etat) ORDER BY l.ligne)
                            FROM patient_dossier_ligne l WHERE l.dossier_id = d.id), '[]'::jsonb),
        'reservations', coalesce((SELECT jsonb_agg(jsonb_build_object(
                'id', r.id, 'role', r.role, 'etat', r.etat, 'expireLe', r.expire_le,
                'officine', jsonb_build_object('id', r.officine_id, 'nom', o.nom, 'adresse', o.adresse, 'commune', o.commune, 'telephone', o.telephone,
                                               'wilayaCode', o.wilaya_code, 'wilayaNom', w.nom),
                'lignes', coalesce((SELECT jsonb_agg(jsonb_build_object('ligne', x.ligne, 'quantite', x.quantite, 'prix', x.prix_annonce) ORDER BY x.ligne)
                                    FROM patient_reservation_ligne x WHERE x.reservation_id = r.id), '[]'::jsonb)) ORDER BY r.cree_le)
            FROM patient_reservation r LEFT JOIN reseau_officine o ON o.officine_id = r.officine_id LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
            WHERE r.dossier_id = d.id), '[]'::jsonb),
        'complement', (SELECT jsonb_build_object('id', c.id, 'etat', c.etat, 'accordRequis', c.accord_requis, 'horsWilaya', c.hors_wilaya, 'echeance', c.echeance,
                'officine', jsonb_build_object('id', c.officine_id, 'nom', o.nom, 'adresse', o.adresse, 'commune', o.commune, 'wilayaCode', o.wilaya_code, 'wilayaNom', w.nom))
            FROM patient_complement c LEFT JOIN reseau_officine o ON o.officine_id = c.officine_id LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
            WHERE c.dossier_id = d.id AND c.etat IN ('attente_patient', 'en_confirmation') ORDER BY c.id DESC LIMIT 1))
    FROM patient_dossier d WHERE d.id = p_dossier
$$;
$def$;
    END IF;
END $rejeu137$;
COMMENT ON FUNCTION cloud_patient_dossier_resume(uuid) IS 'Tracodex Qarib (script 091) : résumé d''un dossier remis au service patient (états, lignes, réservations avec prix de chaque officine, complément en cours) ; jamais le code, jamais la photo ; wilaya avec code et nom.';

-- Effacement de toutes les photos d'un dossier : enveloppes du central vidées, ordre d'effacement à chaque officine qui a pu la recevoir, message au service patient
CREATE OR REPLACE FUNCTION cloud_patient_effacer_dossier(p_dossier uuid, p_motif text) RETURNS integer
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE n integer; v_ps text;
BEGIN
    UPDATE patient_enveloppe SET contenu = NULL, efface_le = now(), efface_motif = p_motif WHERE dossier_id = p_dossier AND contenu IS NOT NULL;
    GET DIAGNOSTICS n = ROW_COUNT;
    INSERT INTO patient_effacement_officine (dossier_id, officine_id)
    SELECT c.dossier_id, c.officine_id FROM patient_dossier_choix c WHERE c.dossier_id = p_dossier AND c.etat IN ('ouvert', 'accuse', 'jugee')
    ON CONFLICT (dossier_id, officine_id) DO NOTHING;
    UPDATE patient_dossier_choix SET etat = 'ecarte' WHERE dossier_id = p_dossier AND etat = 'en_attente';
    SELECT d.pseudonyme INTO v_ps FROM patient_dossier d WHERE d.id = p_dossier;
    PERFORM cloud_patient_relais_noter(p_dossier, v_ps, 'effacement', jsonb_build_object('dossier', p_dossier, 'motif', p_motif));
    RETURN n;
END $$;

-- Un refus compté (T14) : trace (date + motif seulement), puis rappel au seuil-2, dernier avertissement au seuil-1, clôture au seuil
CREATE OR REPLACE FUNCTION cloud_patient_refus_enregistrer(p_pseudonyme text, p_motif text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE g patient_reglage_editeur; n integer; v_fin timestamptz; v_res text := 'compte';
BEGIN
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    PERFORM pg_advisory_xact_lock(hashtextextended('patient_refus:' || p_pseudonyme, 0));
    INSERT INTO patient_refus_compte (pseudonyme, motif) VALUES (p_pseudonyme, p_motif);
    SELECT count(*) INTO n FROM patient_refus_compte r WHERE r.pseudonyme = p_pseudonyme AND r.le > now() - make_interval(days => g.refus_periode_jours);
    IF n >= g.refus_seuil_cloture THEN
        IF NOT EXISTS (SELECT 1 FROM patient_sanction s WHERE s.pseudonyme = p_pseudonyme AND s.type = 'cloture' AND s.levee_le IS NULL AND s.fin > now()) THEN
            v_fin := now() + make_interval(days => g.blocage_cloture_jours);
            INSERT INTO patient_sanction (pseudonyme, type, debut, fin) VALUES (p_pseudonyme, 'cloture', now(), v_fin);
            PERFORM cloud_patient_relais_noter(NULL, p_pseudonyme, 'sanction', jsonb_build_object('type', 'cloture', 'fin', v_fin));
        END IF;
        v_res := 'cloture';
    ELSIF n = g.refus_seuil_cloture - 1 THEN
        INSERT INTO patient_sanction (pseudonyme, type, debut) VALUES (p_pseudonyme, 'dernier', now());
        PERFORM cloud_patient_relais_noter(NULL, p_pseudonyme, 'message', jsonb_build_object('code', 'refus_dernier_avertissement', 'restants', 1, 'refus', n));
        v_res := 'dernier';
    ELSIF n = g.refus_seuil_cloture - 2 THEN
        INSERT INTO patient_sanction (pseudonyme, type, debut) VALUES (p_pseudonyme, 'rappel', now());
        PERFORM cloud_patient_relais_noter(NULL, p_pseudonyme, 'message', jsonb_build_object('code', 'refus_rappel', 'restants', g.refus_seuil_cloture - n, 'refus', n));
        v_res := 'rappel';
    END IF;
    RETURN v_res;
END $$;
COMMENT ON FUNCTION cloud_patient_refus_enregistrer(text, text) IS 'Tracodex Qarib (script 091) : enregistre un refus compté (expiree, incomplete, psychotrope_sensible, falsification ; jamais illisible) et applique rappel, dernier avertissement ou clôture (T14) ; interne.';

-- Ouvre le choix p_rang : le dossier passe (ou reste) chez ce choix, échéance en minutes d'ouverture de CETTE officine (T12), jamais au-delà de l'effacement de la photo
CREATE OR REPLACE FUNCTION cloud_patient_choix_ouvrir(p_dossier uuid, p_rang smallint) RETURNS timestamptz
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE g patient_reglage_editeur; v_off uuid; d patient_dossier; v_e timestamptz;
BEGIN
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier;
    SELECT c.officine_id INTO v_off FROM patient_dossier_choix c WHERE c.dossier_id = p_dossier AND c.rang = p_rang;
    v_e := least(cloud_patient_echeance_ouverture(v_off, now(), g.delai_choix_minutes), d.efface_avant);
    UPDATE patient_dossier_choix SET etat = 'ouvert', ouvert_le = now(), echeance = v_e WHERE dossier_id = p_dossier AND rang = p_rang;
    UPDATE patient_dossier SET etat = 'chez_choix', choix_courant = p_rang, echeance = v_e WHERE id = p_dossier;
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
    RETURN v_e;
END $$;

-- Le choix courant ne répond pas : on passe au suivant ; sans choix restant, le dossier est clos « sans_reponse » (photos effacées, patient prévenu)
CREATE OR REPLACE FUNCTION cloud_patient_choix_suivant(p_dossier uuid) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d patient_dossier; v_next smallint;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    UPDATE patient_dossier_choix SET etat = 'sans_reponse' WHERE dossier_id = p_dossier AND rang = d.choix_courant AND etat IN ('ouvert', 'accuse', 'jugee');
    SELECT min(c.rang) INTO v_next FROM patient_dossier_choix c WHERE c.dossier_id = p_dossier AND c.etat = 'en_attente' AND c.rang > coalesce(d.choix_courant, 0);
    IF v_next IS NOT NULL THEN
        PERFORM cloud_patient_choix_ouvrir(p_dossier, v_next);
        RETURN 'suivant';
    END IF;
    PERFORM cloud_patient_effacer_dossier(p_dossier, 'sans_reponse');
    UPDATE patient_dossier SET etat = 'sans_reponse', echeance = NULL, clos_le = now(), motif_fin = 'sans_reponse' WHERE id = p_dossier;
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'message', jsonb_build_object('code', 'sans_reponse', 'dossier', p_dossier));
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
    RETURN 'sans_reponse';
END $$;

-- Annulation commune (patient, signalement) : réservations annulées, compléments annulés, photos effacées, dossier clos
CREATE OR REPLACE FUNCTION cloud_patient_dossier_annuler(p_dossier uuid, p_etat text, p_motif_fin text, p_motif_efface text) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d patient_dossier;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    UPDATE patient_reservation SET etat = 'annulee' WHERE dossier_id = p_dossier AND etat = 'active';
    UPDATE patient_complement SET etat = 'annule', accord_requis = NULL, repondue_le = now() WHERE dossier_id = p_dossier AND etat IN ('attente_patient', 'en_confirmation');
    PERFORM cloud_patient_effacer_dossier(p_dossier, p_motif_efface);
    UPDATE patient_dossier SET etat = p_etat, echeance = NULL, clos_le = now(), motif_fin = p_motif_fin WHERE id = p_dossier;
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
END $$;

-- ---- 11. Service patient (relais du central, rôle pharma_cloud_api) ----
-- Réception d'une ordonnance : choix ordonnés (1 à 3), une enveloppe chiffrée par choix, avertissement accepté (version tracée). Idempotente (ref_externe).
-- Statuts : ok, deja_recu, ferme, format, officine_inactive, compte_suspendu, compte_clos, renvoi_refuse.
CREATE OR REPLACE FUNCTION cloud_patient_ordonnance_recevoir(p_ref_externe text, p_pseudonyme text, p_prenom text, p_langue text, p_officines uuid[],
    p_cle_ids text[], p_enveloppes bytea[], p_avertissement integer, p_origine uuid DEFAULT NULL)
RETURNS TABLE (statut text, dossier_id uuid)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE g patient_reglage_editeur; v_id uuid; n int; i int; s record; o patient_dossier; v_renvois smallint := 0; v_efface timestamptz;
BEGIN
    IF p_ref_externe IS NULL OR p_ref_externe !~ '^[A-Za-z0-9_-]{1,64}$' THEN RETURN QUERY SELECT 'format'::text, NULL::uuid; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('patient_recevoir:' || p_ref_externe, 0));
    SELECT d.id INTO v_id FROM patient_dossier d WHERE d.ref_externe = p_ref_externe;
    IF v_id IS NOT NULL THEN RETURN QUERY SELECT 'deja_recu'::text, v_id; RETURN; END IF;
    IF NOT cloud_patient_ouvert() THEN RETURN QUERY SELECT 'ferme'::text, NULL::uuid; RETURN; END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    n := coalesce(cardinality(p_officines), 0);
    IF p_pseudonyme IS NULL OR p_pseudonyme !~ '^[A-Za-z0-9_-]{8,64}$' OR p_prenom IS NULL OR char_length(p_prenom) NOT BETWEEN 1 AND 60 OR p_prenom ~ '[<>[:cntrl:]]'
       OR p_langue IS NULL OR p_langue NOT IN ('fr', 'ar', 'en') OR p_avertissement IS NULL OR p_avertissement < 1
       OR n NOT BETWEEN 1 AND 3 OR cardinality(p_cle_ids) IS DISTINCT FROM n OR cardinality(p_enveloppes) IS DISTINCT FROM n
       OR array_position(p_officines, NULL) IS NOT NULL OR array_position(p_cle_ids, NULL) IS NOT NULL OR array_position(p_enveloppes, NULL) IS NOT NULL
       OR (SELECT count(DISTINCT x) FROM unnest(p_officines) x) <> n THEN
        RETURN QUERY SELECT 'format'::text, NULL::uuid; RETURN;
    END IF;
    FOR i IN 1..n LOOP
        IF p_cle_ids[i] !~ '^[0-9a-f]{16}$' OR octet_length(p_enveloppes[i]) NOT BETWEEN 100 AND 40000000 THEN RETURN QUERY SELECT 'format'::text, NULL::uuid; RETURN; END IF;
    END LOOP;
    SELECT * INTO s FROM cloud_patient_sanction_active(p_pseudonyme);
    IF s.sanction_id IS NOT NULL THEN
        RETURN QUERY SELECT CASE WHEN s.type = 'cloture' THEN 'compte_clos' ELSE 'compte_suspendu' END, NULL::uuid; RETURN;
    END IF;
    FOR i IN 1..n LOOP
        IF NOT cloud_patient_officine_adherente(p_officines[i]) THEN RETURN QUERY SELECT 'officine_inactive'::text, NULL::uuid; RETURN; END IF;
    END LOOP;
    IF p_origine IS NOT NULL THEN
        SELECT * INTO o FROM patient_dossier x WHERE x.id = p_origine;
        IF NOT FOUND OR o.pseudonyme <> p_pseudonyme OR o.etat <> 'refuse_illisible' OR o.renvois >= g.renvois_max OR n <> 1
           OR NOT EXISTS (SELECT 1 FROM patient_dossier_choix c WHERE c.dossier_id = o.id AND c.rang = o.choix_courant AND c.officine_id = p_officines[1])
           OR EXISTS (SELECT 1 FROM patient_dossier x WHERE x.origine_id = o.id) THEN
            RETURN QUERY SELECT 'renvoi_refuse'::text, NULL::uuid; RETURN;
        END IF;
        v_renvois := o.renvois + 1;
    END IF;
    v_efface := now() + make_interval(days => g.photo_jours_max);
    INSERT INTO patient_dossier (ref_externe, pseudonyme, prenom, langue, nb_choix, avertissement_version, origine_id, renvois, efface_avant)
    VALUES (p_ref_externe, p_pseudonyme, p_prenom, p_langue, n, p_avertissement, p_origine, v_renvois, v_efface) RETURNING id INTO v_id;
    FOR i IN 1..n LOOP
        INSERT INTO patient_dossier_choix (dossier_id, rang, officine_id) VALUES (v_id, i, p_officines[i]);
        INSERT INTO patient_enveloppe (dossier_id, rang, cle_id, contenu, empreinte, taille_octets, efface_avant)
        VALUES (v_id, i, p_cle_ids[i], p_enveloppes[i], encode(sha256(p_enveloppes[i]), 'hex'), octet_length(p_enveloppes[i]), v_efface);
    END LOOP;
    PERFORM cloud_patient_choix_ouvrir(v_id, 1::smallint);
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Annulation par le patient : tout est annulé, toutes les photos effacées. Statuts : ok, inconnu, final.
CREATE OR REPLACE FUNCTION cloud_patient_ordonnance_annuler(p_pseudonyme text, p_dossier uuid) RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d patient_dossier;
BEGIN
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier AND x.pseudonyme = p_pseudonyme FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text; RETURN; END IF;
    IF NOT EXISTS (SELECT 1 FROM patient_etat_transition t WHERE t.de = d.etat AND t.vers = 'annule') THEN RETURN QUERY SELECT 'final'::text; RETURN; END IF;
    PERFORM cloud_patient_dossier_annuler(p_dossier, 'annule', 'annule_patient', 'annule');
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- État du compte vu du central (le service patient applique le blocage du numéro). etat : ok, suspendu, bloque, clos.
CREATE OR REPLACE FUNCTION cloud_patient_compte_etat(p_pseudonyme text)
RETURNS TABLE (etat text, fin timestamptz, refus_periode integer, refus_restants integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE g patient_reglage_editeur; s record; n integer;
BEGIN
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT * INTO s FROM cloud_patient_sanction_active(p_pseudonyme);
    SELECT count(*) INTO n FROM patient_refus_compte r WHERE r.pseudonyme = p_pseudonyme AND r.le > now() - make_interval(days => g.refus_periode_jours);
    RETURN QUERY SELECT CASE s.type WHEN 'cloture' THEN 'clos' WHEN 'blocage_signalement' THEN 'bloque' WHEN 'suspension_signalement' THEN 'suspendu' ELSE 'ok' END,
                        s.fin, n, greatest(g.refus_seuil_cloture - n, 0);
END $$;

-- Recours (Q4) : un seul par décision. Statuts : ok, inconnu, deja, inactive, format.
CREATE OR REPLACE FUNCTION cloud_patient_recours_deposer(p_pseudonyme text, p_sanction bigint, p_texte text) RETURNS TABLE (statut text, recours_id bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE g patient_reglage_editeur; s patient_sanction; v_id bigint;
BEGIN
    IF p_texte IS NULL OR char_length(p_texte) NOT BETWEEN 3 AND 500 OR p_texte ~ '[<>[:cntrl:]]' THEN RETURN QUERY SELECT 'format'::text, NULL::bigint; RETURN; END IF;
    SELECT * INTO s FROM patient_sanction x WHERE x.id = p_sanction AND x.pseudonyme = p_pseudonyme
        AND x.type IN ('suspension_signalement', 'blocage_signalement', 'cloture') FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text, NULL::bigint; RETURN; END IF;
    IF s.levee_le IS NOT NULL OR (s.fin IS NOT NULL AND s.fin <= now()) THEN RETURN QUERY SELECT 'inactive'::text, NULL::bigint; RETURN; END IF;
    IF EXISTS (SELECT 1 FROM patient_recours r WHERE r.sanction_id = p_sanction) THEN RETURN QUERY SELECT 'deja'::text, NULL::bigint; RETURN; END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    INSERT INTO patient_recours (sanction_id, pseudonyme, texte, echeance) VALUES (p_sanction, p_pseudonyme, p_texte, now() + make_interval(days => g.recours_jours))
    RETURNING id INTO v_id;
    PERFORM cloud_journaliser(NULL, NULL, 'patient_recours_depose', 'recours déposé par un patient (pseudonyme seulement dans la base)');
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Résultat d'une activation au comptoir, rendu par le service patient (actif, refuse, expire)
CREATE OR REPLACE FUNCTION cloud_patient_activation_resultat(p_activation bigint, p_resultat text) RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF p_resultat IS NULL OR p_resultat NOT IN ('actif', 'refuse', 'expire') THEN RETURN QUERY SELECT 'format'::text; RETURN; END IF;
    UPDATE patient_activation SET etat = p_resultat, resultat_le = now() WHERE id = p_activation AND etat = 'en_attente';
    IF NOT FOUND THEN RETURN QUERY SELECT CASE WHEN EXISTS (SELECT 1 FROM patient_activation WHERE id = p_activation) THEN 'deja' ELSE 'inconnu' END; RETURN; END IF;
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- File du relais : messages non accusés, du plus ancien au plus récent ; le service patient accuse ce qu'il a traité (le code en clair est alors vidé)
CREATE OR REPLACE FUNCTION cloud_patient_relais_prochains(p_max integer DEFAULT 100)
RETURNS TABLE (id bigint, dossier_id uuid, pseudonyme text, type text, charge jsonb, cree_le timestamptz, essais smallint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    RETURN QUERY
        WITH pris AS (
            SELECT f.id FROM patient_relais_file f WHERE f.accuse_le IS NULL ORDER BY f.id LIMIT least(greatest(coalesce(p_max, 100), 1), 500) FOR UPDATE SKIP LOCKED),
        maj AS (
            UPDATE patient_relais_file f SET envoye_le = now(), essais = f.essais + 1 FROM pris WHERE f.id = pris.id
            RETURNING f.id, f.dossier_id, f.pseudonyme, f.type, f.charge, f.cree_le, f.essais)
        SELECT m.id, m.dossier_id, m.pseudonyme, m.type, m.charge, m.cree_le, m.essais FROM maj m ORDER BY m.id;
END $$;

CREATE OR REPLACE FUNCTION cloud_patient_relais_accuser(p_ids bigint[]) RETURNS integer
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE n integer;
BEGIN
    -- Le jeton d'activation et le code de retrait en clair ne restent pas une fois remis
    UPDATE patient_relais_file SET accuse_le = now(), charge = CASE WHEN type IN ('code', 'activation') THEN '{}'::jsonb ELSE charge END
    WHERE id = ANY (p_ids) AND accuse_le IS NULL;
    GET DIAGNOSTICS n = ROW_COUNT;
    RETURN n;
END $$;

-- ---- 12. Postes (certificat de l'officine) ----
-- État : service ouvert, charte exigée et courante, officine adhérente
CREATE OR REPLACE FUNCTION cloud_poste_patient_etat(p_certificat text)
RETURNS TABLE (service_ouvert boolean, charte_version_exigee integer, charte_version_courante integer, officine_adherente boolean,
               delai_choix_minutes integer, delai_proposition_minutes integer, delai_confirmation_minutes integer)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g patient_reglage_editeur;
BEGIN
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    RETURN QUERY SELECT cloud_patient_ouvert(), g.charte_version_exigee, (SELECT max(c.version) FROM patient_charte c), cloud_patient_officine_adherente(v_off),
                        g.delai_choix_minutes, g.delai_proposition_minutes, g.delai_confirmation_minutes;
END $$;

CREATE OR REPLACE FUNCTION cloud_poste_patient_charte(p_certificat text, p_langue text)
RETURNS TABLE (version integer, langue text, texte text, empreinte text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_langue text := CASE WHEN p_langue IN ('ar', 'en') THEN p_langue ELSE 'fr' END;
BEGIN
    RETURN QUERY
        SELECT c.version, v_langue, CASE v_langue WHEN 'ar' THEN c.texte_ar WHEN 'en' THEN c.texte_en ELSE c.texte_fr END,
               CASE v_langue WHEN 'ar' THEN c.empreinte_ar WHEN 'en' THEN c.empreinte_en ELSE c.empreinte_fr END
        FROM patient_charte c ORDER BY c.version DESC LIMIT 1;
END $$;

-- File de l'officine : demandes à juger, propositions en cours, compléments à confirmer, retraits attendus, effacements à faire.
-- Les dossiers modifiés depuis p_depuis ; les ordres d'effacement non accusés sont toujours rendus.
CREATE OR REPLACE FUNCTION cloud_poste_patient_file(p_certificat text, p_depuis timestamptz DEFAULT NULL)
RETURNS TABLE (type text, dossier_id uuid, complement_id bigint, reservation_id uuid, libelle_patient text, prenom text, rang_choix smallint, cle_id text,
               enveloppe_empreinte text, taille_octets integer, efface_avant timestamptz, etat text, echeance timestamptz, modifie_le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
    SELECT * FROM (
        -- Demandes (choix ouvert ou accusé, tant que le dossier est chez ce choix ou en désignation)
        SELECT 'ordonnance'::text, d.id, NULL::bigint, NULL::uuid, cloud_patient_libelle(d.pseudonyme, v_off), d.prenom, c.rang, e.cle_id, e.empreinte, e.taille_octets,
               e.efface_avant, d.etat, coalesce(c.echeance, d.echeance), d.modifie_le
        FROM patient_dossier_choix c JOIN patient_dossier d ON d.id = c.dossier_id LEFT JOIN patient_enveloppe e ON e.dossier_id = c.dossier_id AND e.rang = c.rang
        WHERE c.officine_id = v_off AND c.etat IN ('ouvert', 'accuse', 'jugee') AND d.etat IN ('chez_choix', 'juge_conforme') AND c.rang = d.choix_courant
        UNION ALL
        -- Proposition de complément à faire (pharmacien 1, avant la cascade centrale)
        SELECT 'proposition'::text, d.id, NULL::bigint, NULL::uuid, cloud_patient_libelle(d.pseudonyme, v_off), d.prenom, c.rang, NULL::text, NULL::text, NULL::integer,
               NULL::timestamptz, d.etat, d.echeance, d.modifie_le
        FROM patient_dossier_choix c JOIN patient_dossier d ON d.id = c.dossier_id
        WHERE c.officine_id = v_off AND c.rang = d.choix_courant AND c.etat IN ('accuse', 'jugee') AND d.etat IN ('complement_en_proposition', 'complement_en_attente_patient', 'complement_en_confirmation')
        UNION ALL
        -- Compléments à confirmer : pas de photo, le prénom seulement (T9)
        SELECT 'complement'::text, d.id, k.id, NULL::uuid, cloud_patient_libelle(d.pseudonyme, v_off), d.prenom, NULL::smallint, NULL::text, NULL::text, NULL::integer,
               NULL::timestamptz, k.etat, k.echeance, greatest(d.modifie_le, k.proposee_le)
        FROM patient_complement k JOIN patient_dossier d ON d.id = k.dossier_id
        WHERE k.officine_id = v_off AND k.etat = 'en_confirmation'
        UNION ALL
        -- Retraits attendus
        SELECT 'retrait'::text, d.id, NULL::bigint, r.id, cloud_patient_libelle(d.pseudonyme, v_off), d.prenom, NULL::smallint, NULL::text, NULL::text, NULL::integer,
               NULL::timestamptz, r.etat, r.expire_le, greatest(d.modifie_le, r.cree_le)
        FROM patient_reservation r JOIN patient_dossier d ON d.id = r.dossier_id
        WHERE r.officine_id = v_off AND r.etat = 'active'
        UNION ALL
        -- Ordres d'effacement non accusés : toujours rendus
        SELECT 'effacement'::text, f.dossier_id, NULL::bigint, NULL::uuid, NULL::text, NULL::text, NULL::smallint, NULL::text, NULL::text, NULL::integer,
               NULL::timestamptz, 'a_effacer'::text, NULL::timestamptz, f.ordonne_le
        FROM patient_effacement_officine f WHERE f.officine_id = v_off AND f.accuse_le IS NULL
    ) x(type, dossier_id, complement_id, reservation_id, libelle_patient, prenom, rang_choix, cle_id, enveloppe_empreinte, taille_octets, efface_avant, etat, echeance, modifie_le)
    WHERE p_depuis IS NULL OR x.modifie_le > p_depuis OR x.type = 'effacement'
    ORDER BY x.modifie_le, x.dossier_id LIMIT 500;
END $$;

-- Enveloppe chiffrée destinée à l'officine (jamais celle d'un autre) tant qu'elle n'est pas accusée
CREATE OR REPLACE FUNCTION cloud_poste_patient_enveloppe(p_certificat text, p_dossier uuid)
RETURNS TABLE (statut text, contenu bytea, empreinte text, taille_octets integer, cle_id text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); e patient_enveloppe; c patient_dossier_choix;
BEGIN
    SELECT * INTO c FROM patient_dossier_choix x WHERE x.dossier_id = p_dossier AND x.officine_id = v_off;
    IF NOT FOUND OR c.etat NOT IN ('ouvert', 'accuse', 'jugee') THEN RETURN QUERY SELECT 'inconnu'::text, NULL::bytea, NULL::text, NULL::integer, NULL::text; RETURN; END IF;
    SELECT * INTO e FROM patient_enveloppe x WHERE x.dossier_id = p_dossier AND x.rang = c.rang;
    IF e.contenu IS NULL THEN RETURN QUERY SELECT 'efface'::text, NULL::bytea, NULL::text, NULL::integer, NULL::text; RETURN; END IF;
    RETURN QUERY SELECT 'ok'::text, e.contenu, e.empreinte, e.taille_octets, e.cle_id;
END $$;

-- Accusé : l'officine a reçu et gardé l'enveloppe ; le central EFFACE la sienne. Statuts : ok, inconnu, empreinte, deja.
CREATE OR REPLACE FUNCTION cloud_poste_patient_accuser(p_certificat text, p_dossier uuid, p_empreinte text) RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); c patient_dossier_choix; e patient_enveloppe;
BEGIN
    SELECT * INTO c FROM patient_dossier_choix x WHERE x.dossier_id = p_dossier AND x.officine_id = v_off FOR UPDATE;
    IF NOT FOUND OR c.etat NOT IN ('ouvert', 'accuse', 'jugee') THEN RETURN QUERY SELECT 'inconnu'::text; RETURN; END IF;
    SELECT * INTO e FROM patient_enveloppe x WHERE x.dossier_id = p_dossier AND x.rang = c.rang FOR UPDATE;
    IF e.contenu IS NULL THEN RETURN QUERY SELECT 'deja'::text; RETURN; END IF;
    IF p_empreinte IS DISTINCT FROM e.empreinte THEN RETURN QUERY SELECT 'empreinte'::text; RETURN; END IF;
    UPDATE patient_enveloppe SET contenu = NULL, efface_le = now(), efface_motif = 'accuse' WHERE dossier_id = p_dossier AND rang = c.rang;
    UPDATE patient_dossier_choix SET etat = 'accuse', accuse_le = now() WHERE dossier_id = p_dossier AND rang = c.rang AND etat = 'ouvert';
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Accusé d'un ordre d'effacement : la photo locale est effacée
CREATE OR REPLACE FUNCTION cloud_poste_patient_effacement_accuser(p_certificat text, p_dossier uuid) RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    UPDATE patient_effacement_officine SET accuse_le = now() WHERE dossier_id = p_dossier AND officine_id = v_off AND accuse_le IS NULL;
    IF NOT FOUND THEN
        RETURN QUERY SELECT CASE WHEN EXISTS (SELECT 1 FROM patient_effacement_officine f WHERE f.dossier_id = p_dossier AND f.officine_id = v_off) THEN 'deja' ELSE 'inconnu' END;
        RETURN;
    END IF;
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Verrou : le pharmacien « prend » le dossier (15 min, renouvelable par le même employé). Statuts : ok, prise, etat, inconnu.
CREATE OR REPLACE FUNCTION cloud_poste_patient_prendre(p_certificat text, p_dossier uuid, p_employe bigint) RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); c patient_dossier_choix; d patient_dossier;
BEGIN
    IF p_employe IS NULL THEN RETURN QUERY SELECT 'format'::text; RETURN; END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    SELECT * INTO c FROM patient_dossier_choix x WHERE x.dossier_id = p_dossier AND x.officine_id = v_off;
    IF NOT FOUND OR d.id IS NULL THEN RETURN QUERY SELECT 'inconnu'::text; RETURN; END IF;
    IF d.etat <> 'chez_choix' OR c.rang IS DISTINCT FROM d.choix_courant OR c.etat NOT IN ('ouvert', 'accuse') THEN RETURN QUERY SELECT 'etat'::text; RETURN; END IF;
    IF c.prise_jusqua IS NOT NULL AND c.prise_jusqua > now() AND c.pris_par IS DISTINCT FROM p_employe THEN RETURN QUERY SELECT 'prise'::text; RETURN; END IF;
    UPDATE patient_dossier_choix SET pris_par = p_employe, pris_le = now(), prise_jusqua = now() + interval '15 minutes' WHERE dossier_id = p_dossier AND rang = c.rang;
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Jugement de l'ordonnance (T4, T5, T14). Statuts : ok, format, inconnu, etat, prise.
--   conforme : le dossier attend la désignation des lignes (délai du choix, en heures d'ouverture).
--   illisible : dossier clos « refuse_illisible », NON compté, renvoi possible, photos effacées.
--   expiree, incomplete : dossier clos « refuse_motif », COMPTÉ, photos effacées.
--   psychotrope_sensible : dossier clos « refuse_psychotrope », COMPTÉ, ordonnance ENTIÈRE refusée, photos effacées tout de suite, rien n'est transmis.
--   falsification : comme « incomplete » + SIGNALEMENT automatique (commentaire exigé) : dossier « signale », compte suspendu immédiatement.
CREATE OR REPLACE FUNCTION cloud_poste_patient_juger(p_certificat text, p_dossier uuid, p_decision text, p_motif text, p_employe bigint,
    p_bascule_auto boolean DEFAULT false, p_commentaire text DEFAULT NULL)
RETURNS TABLE (statut text, etat_dossier text, compte boolean)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE
    v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g patient_reglage_editeur; d patient_dossier; c patient_dossier_choix;
    v_compte boolean; v_etat text; v_sig bigint; v_comm text := nullif(btrim(coalesce(p_commentaire, '')), '');
BEGIN
    IF p_employe IS NULL OR p_decision IS NULL OR p_decision NOT IN ('conforme', 'non_conforme')
       OR (p_decision = 'conforme' AND (p_motif IS NOT NULL OR coalesce(p_bascule_auto, false)))
       OR (p_decision = 'non_conforme' AND (p_motif IS NULL OR p_motif NOT IN ('illisible', 'expiree', 'incomplete', 'psychotrope_sensible', 'falsification')))
       OR (coalesce(p_bascule_auto, false) AND p_motif IS DISTINCT FROM 'psychotrope_sensible')
       OR (p_motif = 'falsification' AND (v_comm IS NULL OR char_length(v_comm) NOT BETWEEN 3 AND 500 OR v_comm ~ '[<>[:cntrl:]]')) THEN
        RETURN QUERY SELECT 'format'::text, NULL::text, NULL::boolean; RETURN;
    END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    SELECT * INTO c FROM patient_dossier_choix x WHERE x.dossier_id = p_dossier AND x.officine_id = v_off;
    IF NOT FOUND OR d.id IS NULL THEN RETURN QUERY SELECT 'inconnu'::text, NULL::text, NULL::boolean; RETURN; END IF;
    IF d.etat <> 'chez_choix' OR c.rang IS DISTINCT FROM d.choix_courant OR c.etat NOT IN ('ouvert', 'accuse') THEN
        RETURN QUERY SELECT 'etat'::text, d.etat, NULL::boolean; RETURN;
    END IF;
    IF c.prise_jusqua IS NOT NULL AND c.prise_jusqua > now() AND c.pris_par IS DISTINCT FROM p_employe THEN
        RETURN QUERY SELECT 'prise'::text, d.etat, NULL::boolean; RETURN;
    END IF;
    v_compte := p_motif IN ('expiree', 'incomplete', 'psychotrope_sensible', 'falsification');
    INSERT INTO patient_jugement (dossier_id, officine_id, rang, employe_id, decision, motif, compte, bascule_auto)
    VALUES (p_dossier, v_off, c.rang, p_employe, p_decision, p_motif, coalesce(v_compte, false), coalesce(p_bascule_auto, false));
    UPDATE patient_dossier_choix SET etat = 'jugee', pris_par = NULL, pris_le = NULL, prise_jusqua = NULL WHERE dossier_id = p_dossier AND rang = c.rang;

    IF p_decision = 'conforme' THEN
        v_etat := 'juge_conforme';
        UPDATE patient_dossier SET etat = v_etat, echeance = least(cloud_patient_echeance_ouverture(v_off, now(), g.delai_choix_minutes), d.efface_avant) WHERE id = p_dossier;
        PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
        RETURN QUERY SELECT 'ok'::text, v_etat, false; RETURN;
    END IF;

    -- Refus : photos effacées partout, tout de suite (D5)
    PERFORM cloud_patient_effacer_dossier(p_dossier, CASE p_motif WHEN 'illisible' THEN 'refus' WHEN 'falsification' THEN 'signale' ELSE 'refus' END);
    IF p_motif = 'falsification' THEN
        v_etat := 'signale';
        INSERT INTO patient_signalement (dossier_id, officine_id, employe_id, pseudonyme, motif, commentaire) VALUES (p_dossier, v_off, p_employe, d.pseudonyme, 'falsification', v_comm)
        RETURNING id INTO v_sig;
        INSERT INTO patient_sanction (pseudonyme, type, debut, signalement_id) VALUES (d.pseudonyme, 'suspension_signalement', now(), v_sig);
        PERFORM cloud_patient_relais_noter(NULL, d.pseudonyme, 'sanction', jsonb_build_object('type', 'suspension_signalement', 'fin', NULL));
        UPDATE patient_dossier SET etat = v_etat, echeance = NULL, clos_le = now(), motif_fin = 'falsification' WHERE id = p_dossier;
    ELSE
        v_etat := CASE p_motif WHEN 'illisible' THEN 'refuse_illisible' WHEN 'psychotrope_sensible' THEN 'refuse_psychotrope' ELSE 'refuse_motif' END;
        UPDATE patient_dossier SET etat = v_etat, echeance = NULL, clos_le = now(), motif_fin = p_motif WHERE id = p_dossier;
    END IF;
    IF v_compte THEN PERFORM cloud_patient_refus_enregistrer(d.pseudonyme, p_motif); END IF;
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'message', jsonb_build_object('code', 'refus_' || p_motif, 'dossier', p_dossier, 'compte', v_compte,
        'renvoiPossible', p_motif = 'illisible' AND d.renvois < g.renvois_max));
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
    PERFORM cloud_journaliser(v_off, NULL, 'patient_jugement', 'ordonnance jugée non conforme par un pharmacien (motif jamais journalisé)');
    RETURN QUERY SELECT 'ok'::text, v_etat, v_compte;
END $$;

-- Désignation des lignes (D6) : un tableau JSON de 1 à 30 objets {libelle, quantite, produit_id|null, disponible, prix|null}.
-- Produit identifié dans le catalogue de l'officine : sa clé commune est lue dans le miroir ; un produit psychotrope ou sensible refuse l'ordonnance ENTIÈRE
-- (garde du central, en plus de la bascule automatique du poste). Ce qui est disponible est mis de côté (code 1, sans mouvement de stock, prix de ce pharmacien) ;
-- les manquants avec clé partent vers le complément (proposition 15 min) ; sans clé ou sans produit : « à voir au comptoir » (T10).
-- Statuts : ok, format, prix, inconnu, etat, psychotrope.
-- Garde de rejeu (revue du 2026-12-14) : définition remplacée par le script central 137 (Qarib sans prix, psychotrope reconnu par sa
-- classe) ; rejouer ce script après 137 ne la ramène pas en arrière (marqueur : « Script 137 » dans la définition).
DO $rejeu137$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_poste_patient_designer_lignes(text,uuid,jsonb,bigint)')) LIKE '%Script 137%' THEN
        RAISE NOTICE 'cloud_poste_patient_designer_lignes : définition plus récente (script 137) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_patient_designer_lignes(p_certificat text, p_dossier uuid, p_lignes jsonb, p_employe bigint)
RETURNS TABLE (statut text, etat_dossier text, nb_disponibles integer, nb_manquants integer, nb_a_voir_comptoir integer)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE
    v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g patient_reglage_editeur; d patient_dossier; j record; l jsonb; i int := 0;
    v_lib text; v_qte int; v_prod bigint; v_disp boolean; v_prix numeric; v_cle text; v_psy boolean; v_trouve boolean; v_etat text;
    v_nb_disp int := 0; v_nb_man int := 0; v_nb_vc int := 0; v_res uuid; v_code record; v_delai int; v_dossier_etat text; v_psychotrope boolean := false;
BEGIN
    IF p_employe IS NULL OR p_lignes IS NULL OR jsonb_typeof(p_lignes) <> 'array' OR jsonb_array_length(p_lignes) NOT BETWEEN 1 AND 30 THEN
        RETURN QUERY SELECT 'format'::text, NULL::text, NULL::int, NULL::int, NULL::int; RETURN;
    END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text, NULL::text, NULL::int, NULL::int, NULL::int; RETURN; END IF;
    IF d.etat <> 'juge_conforme' OR NOT EXISTS (SELECT 1 FROM patient_jugement x WHERE x.dossier_id = p_dossier AND x.officine_id = v_off AND x.decision = 'conforme') THEN
        RETURN QUERY SELECT 'etat'::text, d.etat, NULL::int, NULL::int, NULL::int; RETURN;
    END IF;

    -- Contrôle de forme de TOUTES les lignes avant toute écriture
    FOR l IN SELECT * FROM jsonb_array_elements(p_lignes) LOOP
        IF jsonb_typeof(l) <> 'object' OR (l - ARRAY['libelle', 'quantite', 'produit_id', 'disponible', 'prix']) <> '{}'::jsonb
           OR jsonb_typeof(l -> 'libelle') IS DISTINCT FROM 'string' OR char_length(l ->> 'libelle') NOT BETWEEN 1 AND 200 OR (l ->> 'libelle') ~ '[<>[:cntrl:]]'
           OR jsonb_typeof(l -> 'quantite') IS DISTINCT FROM 'number' OR (l ->> 'quantite') !~ '^[0-9]{1,3}$' OR (l ->> 'quantite')::int NOT BETWEEN 1 AND 999
           OR jsonb_typeof(l -> 'disponible') IS DISTINCT FROM 'boolean'
           OR (l ? 'produit_id' AND jsonb_typeof(l -> 'produit_id') NOT IN ('null', 'number'))
           OR (l ? 'produit_id' AND jsonb_typeof(l -> 'produit_id') = 'number' AND (l ->> 'produit_id') !~ '^[0-9]{1,18}$')
           OR ((l -> 'disponible')::text = 'true' AND coalesce(jsonb_typeof(l -> 'produit_id'), 'null') <> 'number') THEN
            RETURN QUERY SELECT 'format'::text, NULL::text, NULL::int, NULL::int, NULL::int; RETURN;
        END IF;
        IF (l -> 'disponible')::text = 'true' AND NOT coalesce(CASE WHEN jsonb_typeof(l -> 'prix') = 'number'
               THEN (l ->> 'prix')::numeric BETWEEN 0 AND 9999999.99 AND (l ->> 'prix')::numeric = round((l ->> 'prix')::numeric, 2) END, false) THEN
            RETURN QUERY SELECT 'prix'::text, NULL::text, NULL::int, NULL::int, NULL::int; RETURN;
        END IF;
    END LOOP;

    -- Psychotrope ou produit sensible dans le catalogue de l'officine : l'ordonnance entière est refusée
    FOR l IN SELECT * FROM jsonb_array_elements(p_lignes) LOOP
        IF jsonb_typeof(l -> 'produit_id') = 'number' THEN
            SELECT coalesce(nullif(btrim(p.liste_psychotrope), '') IS NOT NULL OR coalesce(p.sensible, false), false) INTO v_psy FROM produit p
            WHERE p.officine_id = v_off AND p.id = (l ->> 'produit_id')::bigint AND p.sync_absente_le IS NULL;
            IF coalesce(v_psy, false) THEN v_psychotrope := true; EXIT; END IF;
        END IF;
    END LOOP;
    IF v_psychotrope THEN
        INSERT INTO patient_jugement (dossier_id, officine_id, rang, employe_id, decision, motif, compte, bascule_auto)
        VALUES (p_dossier, v_off, d.choix_courant, p_employe, 'non_conforme', 'psychotrope_sensible', true, true);
        PERFORM cloud_patient_effacer_dossier(p_dossier, 'refus');
        UPDATE patient_dossier SET etat = 'refuse_psychotrope', echeance = NULL, clos_le = now(), motif_fin = 'psychotrope_sensible' WHERE id = p_dossier;
        PERFORM cloud_patient_refus_enregistrer(d.pseudonyme, 'psychotrope_sensible');
        PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'message', jsonb_build_object('code', 'refus_psychotrope_sensible', 'dossier', p_dossier, 'compte', true, 'renvoiPossible', false));
        PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
        PERFORM cloud_journaliser(v_off, NULL, 'patient_jugement', 'ordonnance refusée à la désignation des lignes (motif jamais journalisé)');
        RETURN QUERY SELECT 'psychotrope'::text, 'refuse_psychotrope'::text, 0, 0, 0; RETURN;
    END IF;

    -- Lignes de l'ordonnance
    DELETE FROM patient_dossier_ligne WHERE dossier_id = p_dossier;
    FOR l IN SELECT * FROM jsonb_array_elements(p_lignes) LOOP
        i := i + 1;
        v_lib := l ->> 'libelle'; v_qte := (l ->> 'quantite')::int; v_disp := (l -> 'disponible')::text = 'true';
        v_prod := CASE WHEN jsonb_typeof(l -> 'produit_id') = 'number' THEN (l ->> 'produit_id')::bigint END;
        v_prix := CASE WHEN jsonb_typeof(l -> 'prix') = 'number' THEN (l ->> 'prix')::numeric END;
        v_cle := NULL; v_trouve := false;
        IF v_prod IS NOT NULL THEN
            SELECT true, cloud_reseau_cle(p.num_enregistrement, p.code_barre) INTO v_trouve, v_cle FROM produit p
            WHERE p.officine_id = v_off AND p.id = v_prod AND p.sync_absente_le IS NULL;
        END IF;
        v_etat := CASE WHEN v_prod IS NULL THEN 'a_voir_comptoir' WHEN v_disp THEN 'disponible' WHEN v_cle IS NULL THEN 'a_voir_comptoir' ELSE 'manquant' END;
        INSERT INTO patient_dossier_ligne (dossier_id, ligne, libelle, quantite, produit_id, cle, etat) VALUES (p_dossier, i, v_lib, v_qte, v_prod, v_cle, v_etat);
        IF v_etat = 'disponible' THEN v_nb_disp := v_nb_disp + 1; ELSIF v_etat = 'manquant' THEN v_nb_man := v_nb_man + 1; ELSE v_nb_vc := v_nb_vc + 1; END IF;
    END LOOP;

    -- Mise de côté virtuelle chez le pharmacien 1 : code 1, valable selon le réglage de l'officine (Q2 : 2 h à 48 h, 24 h par défaut)
    IF v_nb_disp > 0 THEN
        SELECT coalesce(max(r.delai_retrait_minutes), 1440) INTO v_delai FROM (SELECT 1) un
            LEFT JOIN LATERAL (SELECT x.delai_retrait_minutes FROM patient_reglage x WHERE x.officine_id = v_off AND x.id = 1 AND x.sync_absente_le IS NULL) r ON true;
        SELECT * INTO v_code FROM cloud_patient_code_tirer();
        INSERT INTO patient_reservation (dossier_id, officine_id, role, code_hmac, expire_le)
        VALUES (p_dossier, v_off, 'principale', v_code.empreinte, now() + make_interval(mins => v_delai)) RETURNING id INTO v_res;
        INSERT INTO patient_reservation_ligne (reservation_id, ligne, produit_id, cle, quantite, prix_annonce)
        SELECT v_res, i2.ligne, i2.produit_id, i2.cle, i2.quantite, (j.l ->> 'prix')::numeric
        FROM patient_dossier_ligne i2 JOIN LATERAL (SELECT p_lignes -> (i2.ligne - 1)::int AS l) j ON true
        WHERE i2.dossier_id = p_dossier AND i2.etat = 'disponible';
    END IF;

    v_dossier_etat := CASE WHEN v_nb_man > 0 THEN 'complement_en_proposition' WHEN v_nb_vc > 0 OR v_nb_disp = 0 THEN 'reserve_partiel' ELSE 'reserve' END;
    UPDATE patient_dossier SET etat = v_dossier_etat,
        echeance = CASE WHEN v_nb_man > 0 THEN now() + make_interval(mins => g.delai_proposition_minutes)
                        ELSE now() + make_interval(mins => coalesce(v_delai, 1440)) END
    WHERE id = p_dossier;
    IF v_res IS NOT NULL THEN
        PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'code', jsonb_build_object('dossier', p_dossier, 'reservation', v_res, 'officine', v_off, 'code', v_code.code));
    END IF;
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
    RETURN QUERY SELECT 'ok'::text, v_dossier_etat, v_nb_disp, v_nb_man, v_nb_vc;
END $$;
$def$;
    END IF;
END $rejeu137$;

-- Signalement par un pharmacien (T13, D11) : compte SUSPENDU partout immédiatement, ordonnance annulée partout, photos effacées ; l'éditeur tranche.
-- Statuts : ok, format, inconnu, deja (un signalement ouvert existe déjà pour ce dossier).
CREATE OR REPLACE FUNCTION cloud_poste_patient_signaler(p_certificat text, p_dossier uuid, p_motif text, p_commentaire text, p_employe bigint)
RETURNS TABLE (statut text, signalement_id bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); d patient_dossier; v_comm text := nullif(btrim(coalesce(p_commentaire, '')), ''); v_id bigint;
BEGIN
    IF p_employe IS NULL OR p_motif IS NULL OR p_motif NOT IN ('falsification', 'trafic', 'menace', 'autre')
       OR v_comm IS NULL OR char_length(v_comm) NOT BETWEEN 3 AND 500 OR v_comm ~ '[<>[:cntrl:]]' THEN
        RETURN QUERY SELECT 'format'::text, NULL::bigint; RETURN;
    END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    IF NOT FOUND OR NOT (EXISTS (SELECT 1 FROM patient_dossier_choix c WHERE c.dossier_id = p_dossier AND c.officine_id = v_off AND c.etat IN ('ouvert', 'accuse', 'jugee'))
                         OR EXISTS (SELECT 1 FROM patient_reservation r WHERE r.dossier_id = p_dossier AND r.officine_id = v_off)
                         OR EXISTS (SELECT 1 FROM patient_complement k WHERE k.dossier_id = p_dossier AND k.officine_id = v_off AND k.etat IN ('en_confirmation', 'confirme'))) THEN
        RETURN QUERY SELECT 'inconnu'::text, NULL::bigint; RETURN;
    END IF;
    IF EXISTS (SELECT 1 FROM patient_signalement s WHERE s.dossier_id = p_dossier AND s.etat = 'ouvert') THEN RETURN QUERY SELECT 'deja'::text, NULL::bigint; RETURN; END IF;
    INSERT INTO patient_signalement (dossier_id, officine_id, employe_id, pseudonyme, motif, commentaire) VALUES (p_dossier, v_off, p_employe, d.pseudonyme, p_motif, v_comm)
    RETURNING id INTO v_id;
    INSERT INTO patient_sanction (pseudonyme, type, debut, signalement_id) VALUES (d.pseudonyme, 'suspension_signalement', now(), v_id);
    PERFORM cloud_patient_relais_noter(NULL, d.pseudonyme, 'sanction', jsonb_build_object('type', 'suspension_signalement', 'fin', NULL));
    IF EXISTS (SELECT 1 FROM patient_etat_transition t WHERE t.de = d.etat AND t.vers = 'signale') THEN
        PERFORM cloud_patient_dossier_annuler(p_dossier, 'signale', 'annule_signalement', 'signale');
    ELSE
        PERFORM cloud_patient_effacer_dossier(p_dossier, 'signale');
    END IF;
    -- Jamais le commentaire ni le motif dans le journal de sécurité
    PERFORM cloud_journaliser(v_off, NULL, 'patient_signalement', 'signalement d''une ordonnance par un pharmacien (décision de l''éditeur attendue)');
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Activation d'un compte au comptoir : le jeton lu dans le QR part vers le service patient, qui répond (cloud_patient_activation_resultat).
-- Statuts : ok (avec le numéro), format.
CREATE OR REPLACE FUNCTION cloud_poste_patient_activer(p_certificat text, p_jeton text, p_employe bigint) RETURNS TABLE (statut text, activation_id bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_id bigint;
BEGIN
    IF p_employe IS NULL OR p_jeton IS NULL OR p_jeton !~ '^[A-Za-z0-9_-]{16,128}$' THEN RETURN QUERY SELECT 'format'::text, NULL::bigint; RETURN; END IF;
    IF NOT cloud_patient_ouvert() THEN RETURN QUERY SELECT 'ferme'::text, NULL::bigint; RETURN; END IF;
    INSERT INTO patient_activation (officine_id, employe_id) VALUES (v_off, p_employe) RETURNING id INTO v_id;
    PERFORM cloud_patient_relais_noter(NULL, NULL, 'activation', jsonb_build_object('activation', v_id, 'jeton', p_jeton, 'officine', v_off));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

CREATE OR REPLACE FUNCTION cloud_poste_patient_activation_etat(p_certificat text, p_activation bigint) RETURNS TABLE (statut text, etat text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); a patient_activation;
BEGIN
    SELECT * INTO a FROM patient_activation x WHERE x.id = p_activation AND x.officine_id = v_off;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text, NULL::text; RETURN; END IF;
    RETURN QUERY SELECT 'ok'::text, CASE WHEN a.etat = 'en_attente' AND a.demandee_le < now() - interval '10 minutes' THEN 'expire' ELSE a.etat END;
END $$;

-- ---- 13. Écrans de l'éditeur (session de l'éditeur exigée, contrôles AVANT le code de confirmation) ----
-- Colonnes rendues : jamais « motif », « nom », « code »… (liste interdite du test 031) ; aucun pseudonyme, aucun produit, aucune photo.
-- Garde (2026-12-05, rejeu) : le 096 recrée cette fonction avec plus de colonnes ; rejouée sur une base à jour, cette version ne la remplace pas
DO $garde$ BEGIN
IF NOT EXISTS (SELECT 1 FROM pg_proc p WHERE p.proname = 'cloud_ecran_patient_etat' AND p.pronamespace = 'public'::regnamespace AND coalesce(array_length(p.proargnames, 1), 0) > 36) THEN
EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_patient_etat(p_empreinte_jeton text)
RETURNS TABLE (active boolean, case_r1 boolean, case_r4 boolean, case_r7 boolean, case_juriste boolean, case_anpdp boolean, active_le timestamptz, active_par_libelle text,
               charte_version_exigee integer, charte_version_courante integer,
               delai_choix_minutes integer, delai_proposition_minutes integer, delai_confirmation_minutes integer, delai_accord_minutes integer,
               refus_confirmation_max integer, refus_seuil_cloture integer, refus_periode_jours integer, blocage_signalement_jours integer, blocage_cloture_jours integer,
               infirmes_seuil integer, infirmes_jours integer, recours_jours integer, renvois_max integer, photo_jours_max integer,
               horaire_defaut_debut_min integer, horaire_defaut_fin_min integer, conservation_dossier_jours integer, code_faux_max integer, code_faux_minutes integer,
               modifie_le timestamptz, enveloppes_perimees bigint, dossiers_en_cours bigint, signalements_ouverts bigint, recours_ouverts bigint, officines_en_alerte bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $fn$
#variable_conflict use_column
DECLARE v record; g patient_reglage_editeur; v_par text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT c.nom INTO v_par FROM compte_distant c WHERE c.id = g.active_par;
    RETURN QUERY SELECT g.active, g.case_r1, g.case_r4, g.case_r7, g.case_juriste, g.case_anpdp, g.active_le, v_par, g.charte_version_exigee, (SELECT max(c.version) FROM patient_charte c),
        g.delai_choix_minutes, g.delai_proposition_minutes, g.delai_confirmation_minutes, g.delai_accord_minutes, g.refus_confirmation_max::int, g.refus_seuil_cloture::int,
        g.refus_periode_jours, g.blocage_signalement_jours, g.blocage_cloture_jours, g.infirmes_seuil::int, g.infirmes_jours, g.recours_jours::int, g.renvois_max::int,
        g.photo_jours_max::int, g.horaire_defaut_debut_min::int, g.horaire_defaut_fin_min::int, g.conservation_dossier_jours, g.code_faux_max::int, g.code_faux_minutes::int, g.modifie_le,
        -- Alerte « photos de plus de 7 jours » : doit rester à 0
        (SELECT count(*) FROM patient_enveloppe e WHERE e.contenu IS NOT NULL AND e.efface_avant < now()),
        (SELECT count(*) FROM patient_dossier d WHERE d.clos_le IS NULL),
        (SELECT count(*) FROM patient_signalement s WHERE s.etat = 'ouvert'),
        (SELECT count(*) FROM patient_recours r WHERE r.etat = 'ouvert'),
        (SELECT count(*) FROM (SELECT s.officine_id FROM patient_signalement s WHERE s.etat = 'infirme' AND s.decision_le > now() - make_interval(days => g.infirmes_jours)
                               GROUP BY s.officine_id HAVING count(*) >= g.infirmes_seuil) z);
END $fn$
$def$;
END IF;
END $garde$;

-- Interrupteur et cases. Statuts : ok, format, charte (aucune charte exigée : publier la version 1), conditions (activation sans les 5 cases), inchange, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_patient_regler(p_empreinte_jeton text, p_active boolean, p_r1 boolean, p_r4 boolean, p_r7 boolean, p_juriste boolean, p_anpdp boolean,
                                                      p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; g patient_reglage_editeur;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('patient_reglage_editeur', 0));
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    r := CASE WHEN p_active IS NULL OR p_r1 IS NULL OR p_r4 IS NULL OR p_r7 IS NULL OR p_juriste IS NULL OR p_anpdp IS NULL THEN 'format'
              WHEN p_active AND g.charte_version_exigee IS NULL THEN 'charte'
              WHEN p_active AND NOT (p_r1 AND p_r4 AND p_r7 AND p_juriste AND p_anpdp) THEN 'conditions'
              WHEN p_active = g.active AND p_r1 = g.case_r1 AND p_r4 = g.case_r4 AND p_r7 = g.case_r7 AND p_juriste = g.case_juriste AND p_anpdp = g.case_anpdp THEN 'inchange' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_interrupteur', 'refus', 'reglage:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE patient_reglage_editeur SET active = p_active, case_r1 = p_r1, case_r4 = p_r4, case_r7 = p_r7, case_juriste = p_juriste, case_anpdp = p_anpdp,
        active_le = CASE WHEN p_active AND NOT g.active THEN now() WHEN p_active THEN active_le END,
        active_par = CASE WHEN p_active AND NOT g.active THEN v.compte_id WHEN p_active THEN active_par END,
        modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_interrupteur', 'ok', CASE WHEN p_active THEN 'active' ELSE 'desactive' END);
    PERFORM cloud_journaliser(NULL, NULL, CASE WHEN p_active THEN 'patient_active' ELSE 'patient_desactive' END,
        CASE WHEN p_active THEN 'Tracodex Qarib « ordonnance et réservation » activé par l''éditeur, les 5 conditions déclarées levées' ELSE 'Tracodex Qarib « ordonnance et réservation » désactivé ou réglé par l''éditeur' END);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Délais et seuils : objet JSON à clés FERMÉES (une clé absente garde sa valeur). Statuts : ok, format, bornes, inchange, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_patient_delais(p_empreinte_jeton text, p_valeurs jsonb, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE
    v record; r text; g patient_reglage_editeur; n patient_reglage_editeur; k text; v_cles text[] := ARRAY['delai_choix_minutes', 'delai_proposition_minutes', 'delai_confirmation_minutes',
        'delai_accord_minutes', 'refus_confirmation_max', 'refus_seuil_cloture', 'refus_periode_jours', 'blocage_signalement_jours', 'blocage_cloture_jours', 'infirmes_seuil',
        'infirmes_jours', 'recours_jours', 'renvois_max', 'photo_jours_max', 'horaire_defaut_debut_min', 'horaire_defaut_fin_min', 'conservation_dossier_jours',
        'code_faux_max', 'code_faux_minutes'];
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('patient_reglage_editeur', 0));
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    n := g;
    IF p_valeurs IS NULL OR jsonb_typeof(p_valeurs) <> 'object' OR p_valeurs = '{}'::jsonb OR (p_valeurs - v_cles) <> '{}'::jsonb THEN
        r := 'format';
    ELSE
        FOREACH k IN ARRAY v_cles LOOP
            IF p_valeurs ? k AND (jsonb_typeof(p_valeurs -> k) <> 'number' OR (p_valeurs ->> k) !~ '^[0-9]{1,4}$') THEN r := 'format'; EXIT; END IF;
        END LOOP;
        IF r IS NULL THEN
            n.delai_choix_minutes := coalesce((p_valeurs ->> 'delai_choix_minutes')::int, g.delai_choix_minutes);
            n.delai_proposition_minutes := coalesce((p_valeurs ->> 'delai_proposition_minutes')::int, g.delai_proposition_minutes);
            n.delai_confirmation_minutes := coalesce((p_valeurs ->> 'delai_confirmation_minutes')::int, g.delai_confirmation_minutes);
            n.delai_accord_minutes := coalesce((p_valeurs ->> 'delai_accord_minutes')::int, g.delai_accord_minutes);
            n.refus_confirmation_max := coalesce((p_valeurs ->> 'refus_confirmation_max')::int, g.refus_confirmation_max);
            n.refus_seuil_cloture := coalesce((p_valeurs ->> 'refus_seuil_cloture')::int, g.refus_seuil_cloture);
            n.refus_periode_jours := coalesce((p_valeurs ->> 'refus_periode_jours')::int, g.refus_periode_jours);
            n.blocage_signalement_jours := coalesce((p_valeurs ->> 'blocage_signalement_jours')::int, g.blocage_signalement_jours);
            n.blocage_cloture_jours := coalesce((p_valeurs ->> 'blocage_cloture_jours')::int, g.blocage_cloture_jours);
            n.infirmes_seuil := coalesce((p_valeurs ->> 'infirmes_seuil')::int, g.infirmes_seuil);
            n.infirmes_jours := coalesce((p_valeurs ->> 'infirmes_jours')::int, g.infirmes_jours);
            n.recours_jours := coalesce((p_valeurs ->> 'recours_jours')::int, g.recours_jours);
            n.renvois_max := coalesce((p_valeurs ->> 'renvois_max')::int, g.renvois_max);
            n.photo_jours_max := coalesce((p_valeurs ->> 'photo_jours_max')::int, g.photo_jours_max);
            n.horaire_defaut_debut_min := coalesce((p_valeurs ->> 'horaire_defaut_debut_min')::int, g.horaire_defaut_debut_min);
            n.horaire_defaut_fin_min := coalesce((p_valeurs ->> 'horaire_defaut_fin_min')::int, g.horaire_defaut_fin_min);
            n.conservation_dossier_jours := coalesce((p_valeurs ->> 'conservation_dossier_jours')::int, g.conservation_dossier_jours);
            n.code_faux_max := coalesce((p_valeurs ->> 'code_faux_max')::int, g.code_faux_max);
            n.code_faux_minutes := coalesce((p_valeurs ->> 'code_faux_minutes')::int, g.code_faux_minutes);
            r := CASE WHEN n.delai_choix_minutes NOT BETWEEN 5 AND 240 OR n.delai_proposition_minutes NOT BETWEEN 1 AND 120 OR n.delai_confirmation_minutes NOT BETWEEN 5 AND 240
                           OR n.delai_accord_minutes NOT BETWEEN 5 AND 240 OR n.refus_confirmation_max NOT BETWEEN 1 AND 5 OR n.refus_seuil_cloture NOT BETWEEN 3 AND 20
                           OR n.refus_periode_jours NOT BETWEEN 1 AND 365 OR n.blocage_signalement_jours NOT BETWEEN 30 AND 3650 OR n.blocage_cloture_jours NOT BETWEEN 30 AND 3650
                           OR n.infirmes_seuil NOT BETWEEN 1 AND 50 OR n.infirmes_jours NOT BETWEEN 7 AND 365 OR n.recours_jours NOT BETWEEN 1 AND 60
                           OR n.renvois_max NOT BETWEEN 0 AND 5 OR n.photo_jours_max NOT BETWEEN 1 AND 7 OR n.horaire_defaut_debut_min NOT BETWEEN 0 AND 1439
                           OR n.horaire_defaut_fin_min NOT BETWEEN 1 AND 1440 OR n.horaire_defaut_fin_min <= n.horaire_defaut_debut_min
                           OR n.conservation_dossier_jours NOT BETWEEN 7 AND 365 OR n.code_faux_max NOT BETWEEN 3 AND 100 OR n.code_faux_minutes NOT BETWEEN 1 AND 240 THEN 'bornes'
                      WHEN (n.delai_choix_minutes, n.delai_proposition_minutes, n.delai_confirmation_minutes, n.delai_accord_minutes, n.refus_confirmation_max, n.refus_seuil_cloture,
                            n.refus_periode_jours, n.blocage_signalement_jours, n.blocage_cloture_jours, n.infirmes_seuil, n.infirmes_jours, n.recours_jours, n.renvois_max,
                            n.photo_jours_max, n.horaire_defaut_debut_min, n.horaire_defaut_fin_min, n.conservation_dossier_jours, n.code_faux_max, n.code_faux_minutes)
                           IS NOT DISTINCT FROM
                           (g.delai_choix_minutes, g.delai_proposition_minutes, g.delai_confirmation_minutes, g.delai_accord_minutes, g.refus_confirmation_max, g.refus_seuil_cloture,
                            g.refus_periode_jours, g.blocage_signalement_jours, g.blocage_cloture_jours, g.infirmes_seuil, g.infirmes_jours, g.recours_jours, g.renvois_max,
                            g.photo_jours_max, g.horaire_defaut_debut_min, g.horaire_defaut_fin_min, g.conservation_dossier_jours, g.code_faux_max, g.code_faux_minutes) THEN 'inchange' END;
        END IF;
    END IF;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_delais', 'refus', 'reglage:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE patient_reglage_editeur SET delai_choix_minutes = n.delai_choix_minutes, delai_proposition_minutes = n.delai_proposition_minutes,
        delai_confirmation_minutes = n.delai_confirmation_minutes, delai_accord_minutes = n.delai_accord_minutes, refus_confirmation_max = n.refus_confirmation_max,
        refus_seuil_cloture = n.refus_seuil_cloture, refus_periode_jours = n.refus_periode_jours, blocage_signalement_jours = n.blocage_signalement_jours,
        blocage_cloture_jours = n.blocage_cloture_jours, infirmes_seuil = n.infirmes_seuil, infirmes_jours = n.infirmes_jours, recours_jours = n.recours_jours,
        renvois_max = n.renvois_max, photo_jours_max = n.photo_jours_max, horaire_defaut_debut_min = n.horaire_defaut_debut_min, horaire_defaut_fin_min = n.horaire_defaut_fin_min,
        conservation_dossier_jours = n.conservation_dossier_jours, code_faux_max = n.code_faux_max, code_faux_minutes = n.code_faux_minutes,
        modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_delais', 'ok', 'reglage');
    PERFORM cloud_journaliser(NULL, NULL, 'patient_delais', 'délais et seuils de Tracodex Qarib « ordonnance et réservation » changés par l''éditeur');
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Chartes : liste, publication (comme la charte de la vitrine). Statuts de publication : ok, format, texte, identique, puis ceux du code.
-- Première version : elle devient la charte EXIGÉE ; ensuite, seule une version « avec obligation » devient la charte exigée.
CREATE OR REPLACE FUNCTION cloud_ecran_patient_chartes(p_empreinte_jeton text)
RETURNS TABLE (version integer, publiee_le timestamptz, par text, ajoute_obligation boolean, exigee boolean, empreinte_fr text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT c.version, c.publiee_le, coalesce(a.nom, 'script d''installation'), c.ajoute_obligation,
               c.version IS NOT DISTINCT FROM (SELECT g.charte_version_exigee FROM patient_reglage_editeur g WHERE g.id = 1), c.empreinte_fr
        FROM patient_charte c LEFT JOIN compte_distant a ON a.id = c.publiee_par ORDER BY c.version DESC;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_patient_charte_publier(p_empreinte_jeton text, p_fr text, p_ar text, p_en text, p_ajoute_obligation boolean, p_empreinte_code text)
RETURNS TABLE (statut text, version integer)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; n integer; c patient_charte;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('patient_charte', 0));
    SELECT * INTO c FROM patient_charte x ORDER BY x.version DESC LIMIT 1;
    r := CASE WHEN p_fr IS NULL OR p_ar IS NULL OR p_en IS NULL OR p_ajoute_obligation IS NULL THEN 'format'
              WHEN NOT (char_length(p_fr) BETWEEN 20 AND 20000 AND char_length(p_ar) BETWEEN 20 AND 20000 AND char_length(p_en) BETWEEN 20 AND 20000)
                   OR p_fr ~ '[\x01-\x08\x0B\x0C\x0E-\x1F\x7F]' OR p_ar ~ '[\x01-\x08\x0B\x0C\x0E-\x1F\x7F]' OR p_en ~ '[\x01-\x08\x0B\x0C\x0E-\x1F\x7F]' THEN 'texte'
              WHEN c.version IS NOT NULL AND p_fr = c.texte_fr AND p_ar = c.texte_ar AND p_en = c.texte_en THEN 'identique' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_charte', 'refus', 'publication:' || r);
        RETURN QUERY SELECT r, NULL::integer; RETURN;
    END IF;
    n := coalesce(c.version, 0) + 1;
    INSERT INTO patient_charte (version, texte_fr, texte_ar, texte_en, empreinte_fr, empreinte_ar, empreinte_en, ajoute_obligation, publiee_par)
    VALUES (n, p_fr, p_ar, p_en, encode(sha256(convert_to(p_fr, 'UTF8')), 'hex'), encode(sha256(convert_to(p_ar, 'UTF8')), 'hex'),
            encode(sha256(convert_to(p_en, 'UTF8')), 'hex'), p_ajoute_obligation OR n = 1, v.compte_id);
    IF p_ajoute_obligation OR n = 1 THEN
        UPDATE patient_reglage_editeur SET charte_version_exigee = n, modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_charte', 'ok', 'version:' || n);
    PERFORM cloud_journaliser(NULL, NULL, 'patient_charte_publiee', left(format('charte « ordonnance et réservation » : version %s publiée par l''éditeur', n), 500));
    RETURN QUERY SELECT 'ok'::text, n;
END $$;

-- Signalements à décider (état : ouvert, confirme, infirme ou vide = tous), paginés. Rend le commentaire du pharmacien (l'éditeur le lit : l'interface
-- avertit « ne recopiez pas l'ordonnance ») ; jamais le pseudonyme, jamais un produit.
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_patient_signalements(text,text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_patient_signalements : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_patient_signalements(p_empreinte_jeton text, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, signalement_id bigint, signale_le timestamptz, officine_nom text, wilaya_code text, wilaya_nom text, motif_signalement text,
               commentaire_pharmacien text, etat text, decision_le timestamptz, decision_texte text, signalements_infirmes bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000); g patient_reglage_editeur;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    RETURN QUERY
        SELECT count(*) OVER (), s.id, s.signale_le, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, s.motif, s.commentaire, s.etat, s.decision_le, s.decision_texte,
               (SELECT count(*) FROM patient_signalement i WHERE i.officine_id = s.officine_id AND i.etat = 'infirme' AND i.decision_le > now() - make_interval(days => g.infirmes_jours))
        FROM patient_signalement s JOIN officine f ON f.id = s.officine_id LEFT JOIN reseau_officine o ON o.officine_id = s.officine_id LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
        WHERE nullif(p_etat, '') IS NULL OR s.etat = p_etat
        ORDER BY (s.etat = 'ouvert') DESC, s.signale_le DESC, s.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Décision de l'éditeur sur un signalement ouvert (T13). Statuts : ok, format, inconnu, deja (déjà décidé), puis ceux du code.
--   confirme : blocage du compte (et du numéro, par le service patient) pour la durée du réglage (2 ans) ; recours possible.
--   infirme : compte rétabli, signalement compté contre le pharmacien (alerte à l'éditeur au seuil).
CREATE OR REPLACE FUNCTION cloud_ecran_patient_signalement_decider(p_empreinte_jeton text, p_signalement bigint, p_decision text, p_texte text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; s patient_signalement; g patient_reglage_editeur; v_texte text := nullif(btrim(coalesce(p_texte, '')), ''); v_fin timestamptz;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT * INTO s FROM patient_signalement x WHERE x.id = p_signalement FOR UPDATE;
    r := CASE WHEN p_signalement IS NULL OR p_decision IS NULL OR p_decision NOT IN ('confirme', 'infirme')
                   OR v_texte IS NULL OR char_length(v_texte) NOT BETWEEN 3 AND 500 OR v_texte ~ '[<>[:cntrl:]]' THEN 'format'
              WHEN s.id IS NULL THEN 'inconnu'
              WHEN s.etat <> 'ouvert' THEN 'deja' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_signalement', 'refus', 'decision:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE patient_signalement SET etat = p_decision, decision_le = now(), decision_par = v.compte_id, decision_texte = v_texte WHERE id = s.id;
    IF p_decision = 'confirme' THEN
        v_fin := now() + make_interval(days => g.blocage_signalement_jours);
        UPDATE patient_sanction SET levee_le = now(), levee_motif = 'decision' WHERE signalement_id = s.id AND type = 'suspension_signalement' AND levee_le IS NULL;
        INSERT INTO patient_sanction (pseudonyme, type, debut, fin, signalement_id) VALUES (s.pseudonyme, 'blocage_signalement', now(), v_fin, s.id);
        PERFORM cloud_patient_relais_noter(NULL, s.pseudonyme, 'sanction', jsonb_build_object('type', 'blocage_signalement', 'fin', v_fin));
    ELSE
        UPDATE patient_sanction SET levee_le = now(), levee_motif = 'infirme' WHERE signalement_id = s.id AND type = 'suspension_signalement' AND levee_le IS NULL;
        PERFORM cloud_patient_relais_noter(NULL, s.pseudonyme, 'sanction_levee', jsonb_build_object('type', 'suspension_signalement'));
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, s.officine_id, 'patient_signalement', 'ok', 'decision:' || p_decision);
    PERFORM cloud_journaliser(s.officine_id, NULL, 'patient_signalement_decide', left(format('signalement %s : %s par l''éditeur', s.id, p_decision), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Recours à trancher, paginés (état : ouvert, accepte, rejete ou vide). Le texte du patient (500 caractères, pas d'ordonnance) est rendu à l'éditeur seul.
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_patient_recours(text,text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_patient_recours : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_patient_recours(p_empreinte_jeton text, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, recours_id bigint, depose_le timestamptz, echeance timestamptz, type_sanction text, texte_patient text, etat text, reponse text, decide_le timestamptz)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), r.id, r.depose_le, r.echeance, s.type, r.texte, r.etat, r.reponse, r.decide_le
        FROM patient_recours r JOIN patient_sanction s ON s.id = r.sanction_id
        WHERE nullif(p_etat, '') IS NULL OR r.etat = p_etat
        ORDER BY (r.etat = 'ouvert') DESC, r.echeance, r.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Décision sur un recours (Q4) : réponse motivée rendue au patient. Statuts : ok, format, inconnu, deja, puis ceux du code.
--   accepte : la sanction est levée (compte rétabli) ; pour une clôture, les refus comptés sont effacés.
CREATE OR REPLACE FUNCTION cloud_ecran_patient_recours_decider(p_empreinte_jeton text, p_recours bigint, p_decision text, p_reponse text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; x patient_recours; s patient_sanction; v_rep text := nullif(btrim(coalesce(p_reponse, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO x FROM patient_recours y WHERE y.id = p_recours FOR UPDATE;
    r := CASE WHEN p_recours IS NULL OR p_decision IS NULL OR p_decision NOT IN ('accepte', 'rejete')
                   OR v_rep IS NULL OR char_length(v_rep) NOT BETWEEN 3 AND 500 OR v_rep ~ '[<>[:cntrl:]]' THEN 'format'
              WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.etat <> 'ouvert' THEN 'deja' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_recours', 'refus', 'decision:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE patient_recours SET etat = p_decision, reponse = v_rep, decide_le = now(), decide_par = v.compte_id WHERE id = x.id;
    IF p_decision = 'accepte' THEN
        SELECT * INTO s FROM patient_sanction y WHERE y.id = x.sanction_id FOR UPDATE;
        UPDATE patient_sanction SET levee_le = now(), levee_motif = 'recours' WHERE id = s.id AND levee_le IS NULL;
        IF s.type = 'cloture' THEN DELETE FROM patient_refus_compte WHERE pseudonyme = s.pseudonyme; END IF;
        PERFORM cloud_patient_relais_noter(NULL, s.pseudonyme, 'sanction_levee', jsonb_build_object('type', s.type));
    END IF;
    PERFORM cloud_patient_relais_noter(NULL, x.pseudonyme, 'recours', jsonb_build_object('recours', x.id, 'decision', p_decision, 'reponse', v_rep));
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'patient_recours', 'ok', 'decision:' || p_decision);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Sanctions en cours (blocages, suspensions, clôtures) : types et dates SEULEMENT, jamais le pseudonyme ; rappel et dernier avertissement comptés à part
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_patient_sanctions(text,text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_patient_sanctions : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_patient_sanctions(p_empreinte_jeton text, p_type text, p_page int, p_taille int)
RETURNS TABLE (total bigint, sanction_id bigint, type_sanction text, debut timestamptz, fin timestamptz, levee_le timestamptz, recours_etat text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), s.id, s.type, s.debut, s.fin, s.levee_le, r.etat
        FROM patient_sanction s LEFT JOIN patient_recours r ON r.sanction_id = s.id
        WHERE (nullif(p_type, '') IS NULL AND s.type IN ('cloture', 'suspension_signalement', 'blocage_signalement')) OR s.type = p_type
        ORDER BY (s.levee_le IS NULL AND (s.fin IS NULL OR s.fin > now())) DESC, s.debut DESC, s.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Journal du relais : nombres par type et par état (jamais le contenu des messages)
CREATE OR REPLACE FUNCTION cloud_ecran_patient_relais(p_empreinte_jeton text)
RETURNS TABLE (type_message text, en_attente bigint, accuses bigint, plus_ancien timestamptz, essais_max integer)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT f.type, count(*) FILTER (WHERE f.accuse_le IS NULL), count(*) FILTER (WHERE f.accuse_le IS NOT NULL), min(f.cree_le) FILTER (WHERE f.accuse_le IS NULL),
               coalesce(max(f.essais), 0)::int
        FROM patient_relais_file f GROUP BY f.type ORDER BY f.type;
END $$;

-- ---- 14. Droits : rien pour PUBLIC ; l'API n'exécute que le relais et les postes ; les écrans, leurs fonctions ----
REVOKE ALL ON FUNCTION cloud_patient_charte_ajout_seul(), cloud_patient_ajout_seul(), cloud_patient_dossier_garde(), cloud_patient_ouvert(), cloud_patient_libelle(text, uuid),
    cloud_patient_officine_adherente(uuid), cloud_patient_echeance_ouverture(uuid, timestamptz, integer), cloud_patient_code_normaliser(text), cloud_patient_code_hmac(text),
    cloud_patient_code_tirer(), cloud_patient_relais_noter(uuid, text, text, jsonb), cloud_patient_sanction_active(text), cloud_patient_dossier_resume(uuid),
    cloud_patient_effacer_dossier(uuid, text), cloud_patient_refus_enregistrer(text, text), cloud_patient_choix_ouvrir(uuid, smallint), cloud_patient_choix_suivant(uuid),
    cloud_patient_dossier_annuler(uuid, text, text, text),
    cloud_patient_ordonnance_recevoir(text, text, text, text, uuid[], text[], bytea[], integer, uuid), cloud_patient_ordonnance_annuler(text, uuid), cloud_patient_compte_etat(text),
    cloud_patient_recours_deposer(text, bigint, text), cloud_patient_activation_resultat(bigint, text), cloud_patient_relais_prochains(integer), cloud_patient_relais_accuser(bigint[]),
    cloud_poste_patient_etat(text), cloud_poste_patient_charte(text, text), cloud_poste_patient_file(text, timestamptz), cloud_poste_patient_enveloppe(text, uuid),
    cloud_poste_patient_accuser(text, uuid, text), cloud_poste_patient_effacement_accuser(text, uuid), cloud_poste_patient_prendre(text, uuid, bigint),
    cloud_poste_patient_juger(text, uuid, text, text, bigint, boolean, text), cloud_poste_patient_designer_lignes(text, uuid, jsonb, bigint),
    cloud_poste_patient_signaler(text, uuid, text, text, bigint), cloud_poste_patient_activer(text, text, bigint), cloud_poste_patient_activation_etat(text, bigint),
    cloud_ecran_patient_etat(text), cloud_ecran_patient_regler(text, boolean, boolean, boolean, boolean, boolean, boolean, text), cloud_ecran_patient_delais(text, jsonb, text),
    cloud_ecran_patient_chartes(text), cloud_ecran_patient_charte_publier(text, text, text, text, boolean, text), cloud_ecran_patient_signalements(text, text, int, int),
    cloud_ecran_patient_signalement_decider(text, bigint, text, text, text), cloud_ecran_patient_recours(text, text, int, int),
    cloud_ecran_patient_recours_decider(text, bigint, text, text, text), cloud_ecran_patient_sanctions(text, text, int, int), cloud_ecran_patient_relais(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_patient_ordonnance_recevoir(text, text, text, text, uuid[], text[], bytea[], integer, uuid), cloud_patient_ordonnance_annuler(text, uuid),
    cloud_patient_compte_etat(text), cloud_patient_recours_deposer(text, bigint, text), cloud_patient_activation_resultat(bigint, text), cloud_patient_relais_prochains(integer),
    cloud_patient_relais_accuser(bigint[]), cloud_patient_dossier_resume(uuid), cloud_patient_ouvert(),
    cloud_poste_patient_etat(text), cloud_poste_patient_charte(text, text), cloud_poste_patient_file(text, timestamptz), cloud_poste_patient_enveloppe(text, uuid),
    cloud_poste_patient_accuser(text, uuid, text), cloud_poste_patient_effacement_accuser(text, uuid), cloud_poste_patient_prendre(text, uuid, bigint),
    cloud_poste_patient_juger(text, uuid, text, text, bigint, boolean, text), cloud_poste_patient_designer_lignes(text, uuid, jsonb, bigint),
    cloud_poste_patient_signaler(text, uuid, text, text, bigint), cloud_poste_patient_activer(text, text, bigint), cloud_poste_patient_activation_etat(text, bigint) TO pharma_cloud_api;
GRANT EXECUTE ON FUNCTION cloud_ecran_patient_etat(text), cloud_ecran_patient_regler(text, boolean, boolean, boolean, boolean, boolean, boolean, text),
    cloud_ecran_patient_delais(text, jsonb, text), cloud_ecran_patient_chartes(text), cloud_ecran_patient_charte_publier(text, text, text, text, boolean, text),
    cloud_ecran_patient_signalements(text, text, int, int), cloud_ecran_patient_signalement_decider(text, bigint, text, text, text),
    cloud_ecran_patient_recours(text, text, int, int), cloud_ecran_patient_recours_decider(text, bigint, text, text, text),
    cloud_ecran_patient_sanctions(text, text, int, int), cloud_ecran_patient_relais(text) TO pharma_cloud_ecrans;

COMMENT ON FUNCTION cloud_patient_ordonnance_recevoir(text, text, text, text, uuid[], text[], bytea[], integer, uuid) IS 'Tracodex Qarib (script 091) : crée le dossier d''une ordonnance (1 à 3 officines ordonnées, une enveloppe chiffrée par officine, avertissement accepté) ; idempotente sur la référence du service patient ; renvoi après « illisible » avec p_origine ; statuts ok, deja_recu, ferme, format, officine_inactive, compte_suspendu, compte_clos, renvoi_refuse.';
COMMENT ON FUNCTION cloud_poste_patient_juger(text, uuid, text, text, bigint, boolean, text) IS 'Tracodex Qarib (script 091) : jugement de l''ordonnance par le pharmacien du choix courant (T4, T5, T14) ; illisible non compté ; psychotrope : ordonnance entière refusée, photos effacées tout de suite ; falsification : signalement automatique.';
COMMENT ON FUNCTION cloud_poste_patient_designer_lignes(text, uuid, jsonb, bigint) IS 'Tracodex Qarib (script 091) : désignation des lignes (D6), mise de côté virtuelle (code 1, prix du pharmacien), manquants vers le complément, garde du central contre un produit psychotrope ou sensible.';
COMMENT ON FUNCTION cloud_poste_patient_signaler(text, uuid, text, text, bigint) IS 'Tracodex Qarib (script 091) : signalement (T13) : compte suspendu partout tout de suite, ordonnance annulée, photos effacées ; le commentaire n''est jamais journalisé.';
