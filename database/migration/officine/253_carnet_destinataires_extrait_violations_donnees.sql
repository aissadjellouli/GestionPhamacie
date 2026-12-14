-- =====================================================================
-- 253 -- Carnet des opérations, second volet au poste (loi 18-07 art. 41 bis 3 et 41 bis 2, rédaction de la loi 25-11 ; lot « loi 25-11 »,
-- écarts E6, E7, E14 et inventaire des violations de données ; docs/etude-carnet-registre-loi-25-11.md § 9).
--   * journal_destinataire : à qui une opération communique des données (interne, central = sous-traitant, organisme, confrère, patient,
--     ANPDP) ; journal_destinataire_regle + journal_destinataire_deduit() : DÉDUIT de l'action comme le motif (script 252), jamais saisi,
--     jamais écrit dans journal_audit (la ligne et son chaînage ne changent pas). Un destinataire déclaré dans les détails (« destinataire »)
--     l'emporte s'il est dans la liste.
--   * Transmissions au central : chaque lot (sync_lot, déjà figé et jamais supprimé, script 126) est présenté dans le carnet comme une
--     « transmission au sous-traitant » ; AUCUNE ligne par lot dans journal_audit (volume). Index sur sync_lot.constitue_le pour la lecture.
--   * Droit « protection.donnees » (sensible) : TITULAIRE seul à la création, délégable (délégué à la protection des données) : écran
--     « Carnet des opérations » (lecture, extrait pour l'ANPDP) et inventaire des violations. Créé une seule fois.
--   * violation_donnees et violation_donnees_suivi : inventaire des violations de données, EN AJOUT SEUL (ni modification, ni suppression,
--     ni vidage) : découverte, nature, données et personnes touchées, conséquences, mesures ; suivi (notification à l'ANPDP, information des
--     personnes, mesure complémentaire, clôture). Échéance de la notification : découverte + 5 jours (registre des traitements, § 3).
--   * patient_ordonnance_purger_detail() : même purge que patient_ordonnance_purger() (script 212, inchangée) mais rend aussi le nombre de
--     lignes Qarib supprimées 30 jours après leur effacement, pour l'inscrire au carnet (purge_conservation).
--   * Règles de motif ajoutées (liste des patients en crédit, ticket et facture réimprimés).
--   Tables locales, jamais envoyées au central (sync_table « jamais ») : le miroir central ne change pas. Aucune donnée existante modifiée.
--   Retour : retour/253_carnet_destinataires_extrait_violations_donnees_retour.sql (refusé dès qu'une violation est inscrite).
--   Idempotent. A exécuter après 252.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.journal_motif_regle') IS NULL OR to_regclass('public.journal_audit_chaine') IS NULL
       OR to_regclass('public.sync_lot') IS NULL OR NOT EXISTS (SELECT 1 FROM role WHERE code = 'titulaire') THEN
        RAISE EXCEPTION 'Passer 252_carnet_operations_motif_chainage.sql avant 253. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Destinataires d'une opération ------------------------------------------------
CREATE TABLE IF NOT EXISTS journal_destinataire (
    code     text     PRIMARY KEY CONSTRAINT ck_journal_destinataire_code CHECK (code ~ '^[a-z_]{3,20}$'),
    libelle  text     NOT NULL CONSTRAINT ck_journal_destinataire_libelle CHECK (char_length(libelle) BETWEEN 3 AND 120),
    ordre    smallint NOT NULL DEFAULT 100
);
COMMENT ON TABLE journal_destinataire IS 'Script 253 : destinataires des opérations du carnet (loi 18-07 art. 41 bis 3) : interne, sous-traitant, organisme, confrère, patient, ANPDP';

INSERT INTO journal_destinataire (code, libelle, ordre) VALUES
    ('interne', 'Usage interne de l''officine', 10),
    ('central', 'Serveur central de l''éditeur (sous-traitant)', 20),
    ('organisme', 'Organisme de sécurité sociale', 30),
    ('confrere', 'Confrère (autre officine)', 40),
    ('patient', 'Patient ou personne concernée', 50),
    ('anpdp', 'ANPDP (autorité de protection des données)', 60)
ON CONFLICT (code) DO NOTHING;

CREATE TABLE IF NOT EXISTS journal_destinataire_regle (
    cle               text PRIMARY KEY CONSTRAINT ck_journal_destinataire_regle_cle CHECK (cle ~ '^[a-z_0-9]+(:[a-z_0-9]+)?%?$'),
    destinataire_code text NOT NULL REFERENCES journal_destinataire (code)
);
COMMENT ON TABLE journal_destinataire_regle IS 'Script 253 : déduction du destinataire d''une action du journal (exacte, action:objet ou préfixe xxx%) ; la règle la plus longue l''emporte ; à défaut « interne »';
CREATE INDEX IF NOT EXISTS ix_journal_destinataire_regle_code ON journal_destinataire_regle (destinataire_code);

INSERT INTO journal_destinataire_regle (cle, destinataire_code) VALUES
    -- Serveur central (sous-traitant)
    ('transmission_central%', 'central'), ('sync_lot%', 'central'),
    -- Organismes de sécurité sociale
    ('bordereau_depose', 'organisme'), ('export_nominatif:bordereau_chifa', 'organisme'), ('export_donnees:bordereau', 'organisme'),
    -- Confrères
    ('echange_donne', 'confrere'), ('echange_recu', 'confrere'), ('demande_confrere_creee', 'confrere'), ('demande_confrere_relancee', 'confrere'),
    -- Patients (document remis, avis envoyé)
    ('demande_patient_prevenue', 'patient'), ('formulaire_sms_imprime', 'patient'), ('droit_personne_acces_edite', 'patient'),
    ('export_nominatif:releve_credit', 'patient'), ('export_nominatif:recu_credit', 'patient'), ('export_nominatif:ticket', 'patient'),
    ('export_nominatif:facture_client', 'patient'),
    -- ANPDP
    ('carnet_extrait', 'anpdp'), ('violation_suivi:notification_anpdp', 'anpdp'), ('export_donnees:carnet', 'anpdp')
ON CONFLICT (cle) DO NOTHING;

-- Destinataire d'une action : déclaré dans les détails s'il est connu, sinon règle la plus longue (exacte, action:objet, préfixe), sinon « interne »
CREATE OR REPLACE FUNCTION journal_destinataire_deduit(p_action text, p_details jsonb) RETURNS text
LANGUAGE sql STABLE SET search_path = public, pg_temp AS $$
    SELECT coalesce(
        (SELECT d.code FROM journal_destinataire d WHERE jsonb_typeof(p_details -> 'destinataire') = 'string' AND d.code = p_details ->> 'destinataire'),
        (SELECT r.destinataire_code FROM journal_destinataire_regle r
         WHERE r.cle = p_action || ':' || coalesce(p_details ->> 'objet', p_details ->> 'type', '')),
        (SELECT r.destinataire_code FROM journal_destinataire_regle r WHERE r.cle = p_action),
        (SELECT r.destinataire_code FROM journal_destinataire_regle r
         WHERE right(r.cle, 1) = '%' AND p_action LIKE replace(r.cle, '_', '\_')
         ORDER BY char_length(r.cle) DESC, r.cle LIMIT 1),
        'interne');
$$;

-- Lecture des transmissions par période (carnet, extrait)
CREATE INDEX IF NOT EXISTS ix_sync_lot_constitue ON sync_lot (constitue_le);

-- ---- 2. Règles de motif ajoutées (script 252 : la règle la plus longue l'emporte) ------------------------------
INSERT INTO journal_motif_regle (cle, motif_code) VALUES
    ('patients_credit%', 'credits'), ('export_nominatif:ticket', 'delivrance'), ('export_nominatif:facture_client', 'facturation_fiscal'),
    ('medecins_consultes', 'gestion_patients'), ('ordonnance_scannee', 'delivrance'), ('medecin_cree', 'gestion_patients'),
    ('suivi_dettes%', 'credits'), ('export_donnees:carnet', 'protection_donnees')
ON CONFLICT (cle) DO NOTHING;

-- ---- 3. Inventaire des violations de données (ajout seul) ---------------------------------------
CREATE TABLE IF NOT EXISTS violation_donnees (
    id                  bigserial   PRIMARY KEY,
    decouverte_le       timestamptz NOT NULL,
    survenue_le         date        NULL,
    origine             text        NOT NULL,
    nature              text        NOT NULL,
    description         text        NOT NULL,
    donnees_touchees    text        NOT NULL,
    personnes_touchees  text        NOT NULL,
    nombre_personnes    integer     NULL,
    consequences        text        NULL,
    mesures             text        NOT NULL,
    cree_le             timestamptz NOT NULL DEFAULT now(),
    cree_par            bigint      NOT NULL REFERENCES utilisateur (id),
    CONSTRAINT ck_violation_donnees_origine CHECK (origine IN ('officine', 'editeur', 'tiers')),
    CONSTRAINT ck_violation_donnees_nature CHECK (nature IN ('confidentialite', 'integrite', 'disponibilite')),
    CONSTRAINT ck_violation_donnees_description CHECK (btrim(description) <> '' AND char_length(description) <= 2000),
    CONSTRAINT ck_violation_donnees_donnees CHECK (btrim(donnees_touchees) <> '' AND char_length(donnees_touchees) <= 1000),
    CONSTRAINT ck_violation_donnees_personnes CHECK (btrim(personnes_touchees) <> '' AND char_length(personnes_touchees) <= 1000),
    CONSTRAINT ck_violation_donnees_nombre CHECK (nombre_personnes IS NULL OR nombre_personnes BETWEEN 0 AND 10000000),
    CONSTRAINT ck_violation_donnees_consequences CHECK (consequences IS NULL OR (btrim(consequences) <> '' AND char_length(consequences) <= 2000)),
    CONSTRAINT ck_violation_donnees_mesures CHECK (btrim(mesures) <> '' AND char_length(mesures) <= 2000),
    CONSTRAINT ck_violation_donnees_survenue CHECK (survenue_le IS NULL OR survenue_le <= (decouverte_le AT TIME ZONE 'UTC')::date + 1)
);
COMMENT ON TABLE violation_donnees IS 'Script 253 : inventaire des violations de données (loi 18-07, rédaction de la loi 25-11), en ajout seul ; ANPDP prévenue sous 5 jours après la découverte';
COMMENT ON COLUMN violation_donnees.origine IS 'Qui l''a découverte : officine, editeur (sous-traitant, prévient sous 24 heures), tiers';
COMMENT ON COLUMN violation_donnees.nature IS 'confidentialite (accès ou divulgation non autorisés), integrite (altération), disponibilite (perte, destruction)';
CREATE INDEX IF NOT EXISTS ix_violation_donnees_decouverte ON violation_donnees (decouverte_le DESC);

CREATE TABLE IF NOT EXISTS violation_donnees_suivi (
    id            bigserial   PRIMARY KEY,
    violation_id  bigint      NOT NULL REFERENCES violation_donnees (id),
    type          text        NOT NULL,
    le            date        NOT NULL,
    texte         text        NULL,
    reference     text        NULL,
    cree_le       timestamptz NOT NULL DEFAULT now(),
    cree_par      bigint      NOT NULL REFERENCES utilisateur (id),
    CONSTRAINT ck_violation_donnees_suivi_type CHECK (type IN ('notification_anpdp', 'information_personnes', 'mesure', 'cloture')),
    CONSTRAINT ck_violation_donnees_suivi_texte CHECK (texte IS NULL OR (btrim(texte) <> '' AND char_length(texte) <= 2000)),
    CONSTRAINT ck_violation_donnees_suivi_mesure CHECK (type <> 'mesure' OR texte IS NOT NULL),
    CONSTRAINT ck_violation_donnees_suivi_reference CHECK (reference IS NULL OR (btrim(reference) <> '' AND char_length(reference) <= 200))
);
COMMENT ON TABLE violation_donnees_suivi IS 'Script 253 : suite d''une violation de données (notification à l''ANPDP, information des personnes, mesure, clôture), en ajout seul';
CREATE INDEX IF NOT EXISTS ix_violation_donnees_suivi_violation ON violation_donnees_suivi (violation_id, le);

DROP TRIGGER IF EXISTS trg_violation_donnees_ajout_seul ON violation_donnees;
CREATE TRIGGER trg_violation_donnees_ajout_seul BEFORE UPDATE OR DELETE ON violation_donnees FOR EACH ROW EXECUTE FUNCTION ajout_seul_refuser();
DROP TRIGGER IF EXISTS trg_violation_donnees_non_vidable ON violation_donnees;
CREATE TRIGGER trg_violation_donnees_non_vidable BEFORE TRUNCATE ON violation_donnees FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();
DROP TRIGGER IF EXISTS trg_violation_donnees_suivi_ajout_seul ON violation_donnees_suivi;
CREATE TRIGGER trg_violation_donnees_suivi_ajout_seul BEFORE UPDATE OR DELETE ON violation_donnees_suivi FOR EACH ROW EXECUTE FUNCTION ajout_seul_refuser();
DROP TRIGGER IF EXISTS trg_violation_donnees_suivi_non_vidable ON violation_donnees_suivi;
CREATE TRIGGER trg_violation_donnees_suivi_non_vidable BEFORE TRUNCATE ON violation_donnees_suivi FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();

-- ---- 4. Purge Qarib : nombre de lignes supprimées rendu pour le carnet ---------------------------------
-- Même travail que patient_ordonnance_purger (script 212, gardée telle quelle) : enveloppes échues effacées, lignes effacées depuis plus de
-- 30 jours supprimées ; rend les deux nombres
CREATE OR REPLACE FUNCTION patient_ordonnance_purger_detail(p_maintenant timestamptz DEFAULT now())
RETURNS TABLE (enveloppes integer, lignes integer)
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    UPDATE patient_ordonnance_locale SET enveloppe = NULL, etat = 'effacee', efface_le = p_maintenant, pris_par = NULL, pris_le = NULL, prise_jusqua = NULL
    WHERE enveloppe IS NOT NULL AND efface_avant <= p_maintenant;
    GET DIAGNOSTICS enveloppes = ROW_COUNT;
    DELETE FROM patient_ordonnance_locale WHERE etat = 'effacee' AND efface_le < p_maintenant - interval '30 days';
    GET DIAGNOSTICS lignes = ROW_COUNT;
    RETURN NEXT;
END $$;
COMMENT ON FUNCTION patient_ordonnance_purger_detail(timestamptz) IS 'Script 253 : purge Qarib (script 212) qui rend le nombre d''enveloppes effacées et de lignes supprimées, inscrits au carnet (purge_conservation)';

-- ---- 5. Synchronisation : tables locales, jamais envoyées au central -----------------------------------------
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('journal_destinataire', 'jamais', '{code}', '{}', '{}', false, 'Référentiel des destinataires du carnet des opérations, script 253'),
    ('journal_destinataire_regle', 'jamais', '{cle}', '{}', '{}', false, 'Règles de déduction du destinataire du carnet, script 253'),
    ('violation_donnees', 'jamais', '{id}', '{}', '{}', false, 'Inventaire des violations de données, script 253 : reste dans l''officine'),
    ('violation_donnees_suivi', 'jamais', '{id}', '{}', '{}', false, 'Suite des violations de données, script 253 : reste dans l''officine')
ON CONFLICT (nom_table) DO NOTHING;

-- ---- 6. Droit « protection.donnees » : titulaire seul, créé une seule fois (modèle des scripts 219 et 243) ------
DO $droit$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM permission WHERE code = 'protection.donnees') THEN
        INSERT INTO permission (code, module, libelle, sensible)
        VALUES ('protection.donnees', 'Administration', 'Lire le carnet des opérations, en remettre un extrait à l''ANPDP et tenir l''inventaire des violations de données (loi 18-07)', true)
        ON CONFLICT DO NOTHING;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id
                   WHERE r.code = 'titulaire' AND rp.permission_code = 'protection.donnees') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'protection.donnees' FROM role r WHERE r.code = 'titulaire'
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
END $droit$;
