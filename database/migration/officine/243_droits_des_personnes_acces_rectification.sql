-- =====================================================================
-- 243 -- Droits des patients : accès et rectification gratuits sous 10 jours (loi 18-07, art. 35 ; docs/veille-reglementaire.md § 8, point I5)
--   * demande_droit_personne : une ligne par demande d'un patient (accès à ses données ou rectification) : reçue le, échéance (reçue le + 10 jours
--     calendaires : le texte lu dit « 10 jours » sans préciser ouvrables ou calendaires, jours calendaires retenus, À CONFIRMER), comment
--     l'identité a été vérifiée, statut (reçue, traitée, refusée), traitée le / par, ce qui a été rectifié, refus motivé. Jamais effacée ni vidée
--     (déclencheurs) ; une demande close ne se modifie plus ; les champs de départ ne changent jamais.
--   * droit « patients.droits_personnes » (sensible) : TITULAIRE seul à la création, délégable dans Administration › Utilisateurs et droits.
--     Créé une seule fois : une réexécution ne le rend à aucun rôle auquel il a été retiré ; le titulaire l'a toujours.
--   Table locale, jamais envoyée au central (sync_table « jamais ») : l'identité de la personne et ce qui a été rectifié restent dans l'officine.
--   La purge des patients inactifs n'est PAS codée (durée non décidée). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/243_droits_des_personnes_acces_rectification_retour.sql. Idempotent. A exécuter après 242.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.patient') IS NULL OR to_regclass('public.utilisateur') IS NULL OR to_regclass('public.sync_table') IS NULL
       OR to_regclass('public.permission') IS NULL OR to_regclass('public.role_permission') IS NULL
       OR NOT EXISTS (SELECT 1 FROM role WHERE code = 'titulaire') THEN
        RAISE EXCEPTION 'Passer 242_produit_numero_attestation_classification.sql (et la suite des scripts) avant 243. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS demande_droit_personne (
    id                bigserial   PRIMARY KEY,
    patient_id        bigint      NOT NULL REFERENCES patient (id),
    nature            text        NOT NULL,
    recue_le          date        NOT NULL,
    echeance_le       date        NOT NULL,
    identite_verifiee text        NOT NULL,
    objet             text        NULL,
    statut            text        NOT NULL DEFAULT 'recue',
    acces_edite_le    timestamptz NULL,
    traitee_le        timestamptz NULL,
    traitee_par       bigint      NULL REFERENCES utilisateur (id),
    rectification     text        NULL,
    refus_motif       text        NULL,
    cree_le           timestamptz NOT NULL DEFAULT now(),
    cree_par          bigint      NOT NULL REFERENCES utilisateur (id),
    CONSTRAINT ck_demande_droit_personne_nature CHECK (nature IN ('acces', 'rectification')),
    CONSTRAINT ck_demande_droit_personne_statut CHECK (statut IN ('recue', 'traitee', 'refusee')),
    CONSTRAINT ck_demande_droit_personne_echeance CHECK (echeance_le >= recue_le),
    CONSTRAINT ck_demande_droit_personne_identite CHECK (btrim(identite_verifiee) <> '' AND char_length(identite_verifiee) <= 300),
    CONSTRAINT ck_demande_droit_personne_objet CHECK (objet IS NULL OR (btrim(objet) <> '' AND char_length(objet) <= 1000)),
    CONSTRAINT ck_demande_droit_personne_cloture CHECK (
        (statut = 'recue' AND traitee_le IS NULL AND traitee_par IS NULL)
        OR (statut <> 'recue' AND traitee_le IS NOT NULL AND traitee_par IS NOT NULL)),
    CONSTRAINT ck_demande_droit_personne_refus CHECK (
        (statut = 'refusee') = (refus_motif IS NOT NULL) AND (refus_motif IS NULL OR (btrim(refus_motif) <> '' AND char_length(refus_motif) <= 1000))),
    CONSTRAINT ck_demande_droit_personne_rectification CHECK (
        (rectification IS NULL OR (nature = 'rectification' AND statut = 'traitee' AND btrim(rectification) <> '' AND char_length(rectification) <= 2000))
        AND NOT (nature = 'rectification' AND statut = 'traitee' AND rectification IS NULL)),
    CONSTRAINT ck_demande_droit_personne_acces CHECK (NOT (nature = 'acces' AND statut = 'traitee' AND acces_edite_le IS NULL))
);
COMMENT ON TABLE demande_droit_personne IS 'Script 243 : demande d''accès ou de rectification d''un patient (loi 18-07, art. 35), gratuite, sous 10 jours ; jamais effacée';
COMMENT ON COLUMN demande_droit_personne.echeance_le IS 'Reçue le + 10 jours calendaires (À CONFIRMER : ouvrables ou calendaires)';
COMMENT ON COLUMN demande_droit_personne.identite_verifiee IS 'Comment l''identité de la personne a été vérifiée (pièce présentée…), sans recopier le numéro de la pièce';
COMMENT ON COLUMN demande_droit_personne.acces_edite_le IS 'Dernière édition du PDF de toutes ses données remis à la personne (nature acces)';
CREATE INDEX IF NOT EXISTS ix_demande_droit_personne_suivi ON demande_droit_personne (statut, echeance_le);
CREATE INDEX IF NOT EXISTS ix_demande_droit_personne_patient ON demande_droit_personne (patient_id, recue_le DESC);

-- Jamais effacée ni vidée ; départ jamais modifié ; une demande close ne se modifie plus
CREATE OR REPLACE FUNCTION demande_droit_personne_refuser_effacement() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    RAISE EXCEPTION 'demande_droit_personne : trace légale, ni effacée ni vidée (script 243)';
END $$;

CREATE OR REPLACE FUNCTION demande_droit_personne_controler_modification() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF (NEW.id, NEW.patient_id, NEW.nature, NEW.recue_le, NEW.echeance_le, NEW.identite_verifiee, NEW.objet, NEW.cree_le, NEW.cree_par)
       IS DISTINCT FROM (OLD.id, OLD.patient_id, OLD.nature, OLD.recue_le, OLD.echeance_le, OLD.identite_verifiee, OLD.objet, OLD.cree_le, OLD.cree_par) THEN
        RAISE EXCEPTION 'demande_droit_personne : les données de départ d''une demande ne se modifient pas (script 243)';
    END IF;
    IF OLD.statut <> 'recue' THEN
        RAISE EXCEPTION 'demande_droit_personne : une demande close ne se modifie plus (script 243)';
    END IF;
    RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS trg_demande_droit_personne_effacement ON demande_droit_personne;
CREATE TRIGGER trg_demande_droit_personne_effacement BEFORE DELETE ON demande_droit_personne
    FOR EACH ROW EXECUTE FUNCTION demande_droit_personne_refuser_effacement();
DROP TRIGGER IF EXISTS trg_demande_droit_personne_vidage ON demande_droit_personne;
CREATE TRIGGER trg_demande_droit_personne_vidage BEFORE TRUNCATE ON demande_droit_personne
    FOR EACH STATEMENT EXECUTE FUNCTION demande_droit_personne_refuser_effacement();
DROP TRIGGER IF EXISTS trg_demande_droit_personne_modification ON demande_droit_personne;
CREATE TRIGGER trg_demande_droit_personne_modification BEFORE UPDATE ON demande_droit_personne
    FOR EACH ROW EXECUTE FUNCTION demande_droit_personne_controler_modification();

-- Synchronisation : table locale, jamais envoyée au central
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('demande_droit_personne', 'jamais', '{id}', '{}', '{}', false, 'Droits des patients (accès, rectification), script 243 : reste dans l''officine')
ON CONFLICT (nom_table) DO NOTHING;

-- Droit « patients.droits_personnes » : titulaire seul, créé une seule fois (même modèle que le script 219)
DO $droit$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM permission WHERE code = 'patients.droits_personnes') THEN
        INSERT INTO permission (code, module, libelle, sensible)
        VALUES ('patients.droits_personnes', 'Patients', 'Traiter les demandes d''accès et de rectification des patients (loi 18-07, art. 35)', true)
        ON CONFLICT DO NOTHING;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id
                   WHERE r.code = 'titulaire' AND rp.permission_code = 'patients.droits_personnes') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'patients.droits_personnes' FROM role r WHERE r.code = 'titulaire'
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
END $droit$;
