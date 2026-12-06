-- =====================================================================
-- 217 -- Tracodex Qarib : journal des événements pour les statistiques (lot 1 du chantier « statistiques Qarib », go du titulaire du 2026-12-06)
--   * patient_qarib_evenement : une ligne par étape d'un dossier Qarib (reçue, conforme, non conforme, signalée, déclinée, réservée, retirée,
--     annulée, échue), en AJOUT SEUL, SANS donnée du patient : ni pseudonyme, ni prénom, ni photo, ni produit, ni texte libre. Le dossier et la
--     réservation ne sont gardés que sous forme d'empreinte salée (sha256 du sel du poste et de l'identifiant central) : on relie les étapes d'un
--     même dossier sans pouvoir retrouver l'identifiant du serveur central.
--   * patient_qarib_sel : le sel du poste (une ligne, créée à la première utilisation ; jamais envoyée ailleurs, jamais dans l'init).
--   * Alimentation par l'application seule (patient_qarib_evenement_noter) : l'auteur d'une annulation n'est dans aucune autre table.
--   * Conservation : 6 ans, fin d'année civile (une ligne de l'année A n'est supprimable qu'à partir du 1er janvier de A+7), par patient_qarib_evenement_purger
--     (par lots), seule suppression permise ; elle est appelée par l'API (lot 3), pas par ce script. Rien n'est purgé ici.
--   * Reprise de ce qui existe encore dans patient_ordonnance_locale, patient_ordonnance_ouverture (signalements), patient_refus_reception_locale,
--     patient_stock_reserve, patient_retrait_local et journal_audit (patient_reservation_annulee) : lecture seule de ces tables, aucune donnée
--     modifiée ni supprimée. Historique partiel : les dossiers déjà purgés ne se reconstituent pas. Annulation sans auteur connu : auteur « inconnu ».
--   Jamais synchronisée (classée « jamais »), sauvegardée avec la base. Retour : retour/217_qarib_statistiques_retour.sql. Idempotent et rejouable.
--   A exécuter après 216. (213 est réservé aux promotions Tracodex Qarib.)
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.patient_refus_reception_locale') IS NULL OR to_regclass('public.patient_stock_reserve') IS NULL
       OR to_regclass('public.patient_retrait_local') IS NULL OR to_regclass('public.patient_ordonnance_ouverture') IS NULL
       OR to_regclass('public.patient_ordonnance_locale') IS NULL OR to_regclass('public.journal_audit') IS NULL
       OR to_regclass('public.sync_table') IS NULL OR to_regclass('public.vente') IS NULL OR to_regclass('public.utilisateur') IS NULL THEN
        RAISE EXCEPTION 'Passer 216_qarib_refus_reception.sql avant 217. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- Sel du poste (une seule ligne, jamais modifiée ni supprimée)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS patient_qarib_sel (
    id      smallint    NOT NULL,
    sel     text        NOT NULL,
    cree_le timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT patient_qarib_sel_pkey PRIMARY KEY (id),
    CONSTRAINT ck_patient_qarib_sel_unique CHECK (id = 1),
    CONSTRAINT ck_patient_qarib_sel_longueur CHECK (char_length(sel) >= 64)
);
COMMENT ON TABLE patient_qarib_sel IS 'Tracodex Qarib (script 217) : sel local de l''empreinte des dossiers du journal statistique ; une ligne créée à la première utilisation ; jamais synchronisée ni modifiée';

CREATE OR REPLACE FUNCTION patient_qarib_sel_immuable() RETURNS trigger
    LANGUAGE plpgsql
AS $f$
BEGIN
    RAISE EXCEPTION 'Tracodex Qarib : le sel des empreintes du journal statistique ne peut ni changer ni être supprimé.' USING ERRCODE = 'P0001';
END $f$;

DROP TRIGGER IF EXISTS trg_patient_qarib_sel_immuable ON patient_qarib_sel;
CREATE TRIGGER trg_patient_qarib_sel_immuable BEFORE UPDATE OR DELETE ON patient_qarib_sel
    FOR EACH ROW EXECUTE FUNCTION patient_qarib_sel_immuable();
DROP TRIGGER IF EXISTS trg_patient_qarib_sel_vidage ON patient_qarib_sel;
CREATE TRIGGER trg_patient_qarib_sel_vidage BEFORE TRUNCATE ON patient_qarib_sel
    FOR EACH STATEMENT EXECUTE FUNCTION patient_qarib_sel_immuable();

-- Crée le sel s'il n'existe pas (au premier événement) : aucune valeur n'est fixée dans le dépôt ni dans l'init.
CREATE OR REPLACE FUNCTION patient_qarib_sel_assurer() RETURNS void
    LANGUAGE sql
    SET search_path TO 'public', 'pg_temp'
AS $f$
    INSERT INTO patient_qarib_sel (id, sel) VALUES (1, gen_random_uuid()::text || gen_random_uuid()::text) ON CONFLICT (id) DO NOTHING
$f$;
COMMENT ON FUNCTION patient_qarib_sel_assurer() IS 'Tracodex Qarib (script 217) : crée le sel local des empreintes s''il n''existe pas';

CREATE OR REPLACE FUNCTION patient_qarib_empreinte(p_identifiant text) RETURNS text
    LANGUAGE plpgsql STABLE
    SET search_path TO 'public', 'pg_temp'
AS $f$
DECLARE v_sel text;
BEGIN
    SELECT sel INTO v_sel FROM patient_qarib_sel WHERE id = 1;
    IF v_sel IS NULL THEN
        RAISE EXCEPTION 'Tracodex Qarib : sel des empreintes absent (appeler patient_qarib_sel_assurer).' USING ERRCODE = 'P0001';
    END IF;
    RETURN encode(sha256(convert_to(v_sel || ':' || p_identifiant, 'UTF8')), 'hex');
END $f$;
COMMENT ON FUNCTION patient_qarib_empreinte(text) IS 'Tracodex Qarib (script 217) : empreinte salée (sha256 hexadécimal) d''un identifiant de dossier ou de réservation du central';

-- ---------------------------------------------------------------------
-- Journal des événements (ajout seul)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS patient_qarib_evenement (
    id              bigint          GENERATED ALWAYS AS IDENTITY,
    dossier_cle     text            NOT NULL,
    reservation_cle text,
    evenement       text            NOT NULL,
    motif           text,
    auteur          text,
    utilisateur_id  bigint,
    vente_id        bigint,
    montant_annonce numeric(12,2),
    survenu_le      timestamptz     NOT NULL DEFAULT now(),
    origine         text            NOT NULL DEFAULT 'direct',
    source_table    text,
    source_id       bigint,
    CONSTRAINT patient_qarib_evenement_pkey PRIMARY KEY (id),
    CONSTRAINT ck_patient_qarib_evenement_dossier CHECK (dossier_cle ~ '^[0-9a-f]{64}$'),
    CONSTRAINT ck_patient_qarib_evenement_reservation CHECK (reservation_cle IS NULL OR reservation_cle ~ '^[0-9a-f]{64}$'),
    CONSTRAINT ck_patient_qarib_evenement_evenement CHECK (evenement IN ('recue', 'conforme', 'non_conforme', 'signalee', 'declinee', 'reservee', 'retiree', 'annulee', 'echue')),
    CONSTRAINT ck_patient_qarib_evenement_motif CHECK (
        (evenement = 'non_conforme' AND (motif IS NULL OR motif IN ('illisible', 'expiree', 'incomplete', 'psychotrope_sensible', 'falsification')))
        OR (evenement = 'declinee' AND motif IS NOT NULL AND motif IN ('pas_de_pharmacien', 'fermeture', 'surcharge', 'autre'))
        OR (evenement NOT IN ('non_conforme', 'declinee') AND motif IS NULL)),
    CONSTRAINT ck_patient_qarib_evenement_auteur CHECK (
        (evenement IN ('recue', 'reservee') AND auteur IS NULL AND utilisateur_id IS NULL)
        OR (evenement IN ('conforme', 'non_conforme', 'signalee', 'declinee', 'retiree') AND auteur IS NOT NULL AND auteur = 'employe' AND utilisateur_id IS NOT NULL)
        OR (evenement = 'annulee' AND auteur IS NOT NULL AND auteur IN ('patient', 'employe', 'central', 'inconnu') AND ((auteur = 'employe') = (utilisateur_id IS NOT NULL)))
        OR (evenement = 'echue' AND auteur IS NOT NULL AND auteur = 'echeance' AND utilisateur_id IS NULL)),
    CONSTRAINT ck_patient_qarib_evenement_vente CHECK (vente_id IS NULL OR evenement = 'retiree'),
    CONSTRAINT ck_patient_qarib_evenement_montant CHECK (montant_annonce IS NULL OR (evenement IN ('reservee', 'annulee', 'echue') AND montant_annonce >= 0)),
    CONSTRAINT ck_patient_qarib_evenement_origine CHECK (
        (origine = 'direct' AND source_table IS NULL AND source_id IS NULL)
        OR (origine = 'reprise' AND source_table IS NOT NULL AND source_id IS NOT NULL)),
    CONSTRAINT fk_patient_qarib_evenement_utilisateur FOREIGN KEY (utilisateur_id) REFERENCES utilisateur (id),
    CONSTRAINT fk_patient_qarib_evenement_vente FOREIGN KEY (vente_id) REFERENCES vente (id)
);
CREATE INDEX IF NOT EXISTS ix_patient_qarib_evenement_date ON patient_qarib_evenement (survenu_le);
CREATE INDEX IF NOT EXISTS ix_patient_qarib_evenement_type ON patient_qarib_evenement (evenement, survenu_le);
CREATE INDEX IF NOT EXISTS ix_patient_qarib_evenement_utilisateur ON patient_qarib_evenement (utilisateur_id, survenu_le) WHERE utilisateur_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_patient_qarib_evenement_dossier ON patient_qarib_evenement (dossier_cle, survenu_le);
CREATE INDEX IF NOT EXISTS ix_patient_qarib_evenement_vente ON patient_qarib_evenement (vente_id) WHERE vente_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_patient_qarib_evenement_reprise ON patient_qarib_evenement (source_table, source_id, evenement) WHERE origine = 'reprise';

COMMENT ON TABLE patient_qarib_evenement IS 'Tracodex Qarib (script 217) : journal en ajout seul des étapes d''un dossier Qarib pour les statistiques (reçue, jugée, signalée, déclinée, réservée, retirée, annulée, échue) ; empreintes salées à la place des identifiants du central ; aucune donnée du patient ; conservé 6 ans (fin d''année civile) ; jamais synchronisé, sauvegardé avec la base';
COMMENT ON COLUMN patient_qarib_evenement.dossier_cle IS 'Empreinte salée du dossier (patient_qarib_empreinte) : relie les étapes d''un même dossier sans permettre de retrouver l''identifiant du central';
COMMENT ON COLUMN patient_qarib_evenement.reservation_cle IS 'Empreinte salée de la réservation (réservation principale ou complément), si l''étape la concerne';
COMMENT ON COLUMN patient_qarib_evenement.motif IS 'non_conforme : motif de jugement (liste du poste) ; declinee : motif de déclin (liste du poste) ; jamais le commentaire libre';
COMMENT ON COLUMN patient_qarib_evenement.auteur IS 'employe (avec utilisateur_id), patient, central ou inconnu pour une annulation ; echeance pour une réservation échue ; employe pour les étapes faites par un employé ; NULL pour reçue et réservée';
COMMENT ON COLUMN patient_qarib_evenement.montant_annonce IS 'Montant annoncé au patient (indicatif) : « montant annoncé non vendu » pour une réservation annulée ou échue ; jamais une perte, la boîte reste en stock';
COMMENT ON COLUMN patient_qarib_evenement.origine IS 'direct : écrit par l''application ; reprise : reconstitué par le script 217 depuis une table locale encore présente (source_table, source_id)';

-- Ajout seul : ni modification, ni vidage ; suppression permise seulement pour la purge (patient_qarib_evenement_purger) et seulement
-- pour une ligne dont l'année civile + 6 ans est terminée.
CREATE OR REPLACE FUNCTION patient_qarib_evenement_ajout_seul() RETURNS trigger
    LANGUAGE plpgsql
AS $f$
BEGIN
    IF TG_OP = 'DELETE'
       AND current_setting('pharma.qarib_purge', true) = 'on'
       AND OLD.survenu_le < date_trunc('year', now()) - interval '6 years' THEN
        RETURN OLD;
    END IF;
    RAISE EXCEPTION 'Tracodex Qarib : le journal des événements statistiques est en ajout seul (suppression permise seulement par la purge de plus de 6 ans civils).' USING ERRCODE = 'P0001';
END $f$;

DROP TRIGGER IF EXISTS trg_patient_qarib_evenement_ajout_seul ON patient_qarib_evenement;
CREATE TRIGGER trg_patient_qarib_evenement_ajout_seul BEFORE UPDATE OR DELETE ON patient_qarib_evenement
    FOR EACH ROW EXECUTE FUNCTION patient_qarib_evenement_ajout_seul();
DROP TRIGGER IF EXISTS trg_patient_qarib_evenement_vidage ON patient_qarib_evenement;
CREATE TRIGGER trg_patient_qarib_evenement_vidage BEFORE TRUNCATE ON patient_qarib_evenement
    FOR EACH STATEMENT EXECUTE FUNCTION patient_qarib_evenement_ajout_seul();

-- Écriture d'un événement par l'application : calcule les empreintes, laisse les contraintes valider. Renvoie l'identifiant de la ligne.
CREATE OR REPLACE FUNCTION patient_qarib_evenement_noter(
    p_dossier_id text, p_reservation_id text, p_evenement text, p_motif text DEFAULT NULL, p_auteur text DEFAULT NULL,
    p_utilisateur_id bigint DEFAULT NULL, p_vente_id bigint DEFAULT NULL, p_montant numeric DEFAULT NULL, p_survenu_le timestamptz DEFAULT now())
    RETURNS bigint
    LANGUAGE plpgsql
    SET search_path TO 'public', 'pg_temp'
AS $f$
DECLARE v_id bigint;
BEGIN
    IF p_dossier_id IS NULL OR p_dossier_id !~ '^[A-Za-z0-9_-]{1,64}$' THEN
        RAISE EXCEPTION 'Tracodex Qarib : identifiant de dossier invalide pour le journal statistique.' USING ERRCODE = '22023';
    END IF;
    IF p_reservation_id IS NOT NULL AND p_reservation_id !~ '^[A-Za-z0-9_-]{1,64}$' THEN
        RAISE EXCEPTION 'Tracodex Qarib : identifiant de réservation invalide pour le journal statistique.' USING ERRCODE = '22023';
    END IF;
    PERFORM patient_qarib_sel_assurer();
    INSERT INTO patient_qarib_evenement (dossier_cle, reservation_cle, evenement, motif, auteur, utilisateur_id, vente_id, montant_annonce, survenu_le)
    VALUES (patient_qarib_empreinte(p_dossier_id), CASE WHEN p_reservation_id IS NULL THEN NULL ELSE patient_qarib_empreinte(p_reservation_id) END,
            p_evenement, p_motif, p_auteur, p_utilisateur_id, p_vente_id, p_montant, COALESCE(p_survenu_le, now()))
    RETURNING id INTO v_id;
    RETURN v_id;
END $f$;
COMMENT ON FUNCTION patient_qarib_evenement_noter(text, text, text, text, text, bigint, bigint, numeric, timestamptz) IS 'Tracodex Qarib (script 217) : écrit une étape d''un dossier dans le journal statistique (empreintes calculées ici, contraintes de la table appliquées) ; renvoie l''identifiant';

-- Purge de conservation : supprime au plus p_lot lignes dont l'année civile + 6 ans est terminée ; renvoie le nombre supprimé (rappeler jusqu'à 0).
-- Ne touche que ce journal.
CREATE OR REPLACE FUNCTION patient_qarib_evenement_purger(p_lot integer DEFAULT 5000) RETURNS integer
    LANGUAGE plpgsql
    SET search_path TO 'public', 'pg_temp'
AS $f$
DECLARE n integer;
BEGIN
    IF p_lot IS NULL OR p_lot < 1 OR p_lot > 100000 THEN
        RAISE EXCEPTION 'Tracodex Qarib : taille de lot de purge invalide (1 à 100000).' USING ERRCODE = '22023';
    END IF;
    PERFORM set_config('pharma.qarib_purge', 'on', true);
    DELETE FROM patient_qarib_evenement
    WHERE id IN (SELECT id FROM patient_qarib_evenement
                 WHERE survenu_le < date_trunc('year', now()) - interval '6 years'
                 ORDER BY id LIMIT p_lot);
    GET DIAGNOSTICS n = ROW_COUNT;
    PERFORM set_config('pharma.qarib_purge', 'off', true);
    RETURN n;
END $f$;
COMMENT ON FUNCTION patient_qarib_evenement_purger(integer) IS 'Tracodex Qarib (script 217) : supprime par lots les événements dont l''année civile + 6 ans est terminée ; appelée par l''API ; renvoie le nombre supprimé';

-- ---------------------------------------------------------------------
-- Classement de la synchronisation : jamais
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('patient_qarib_evenement', 'jamais', '{}', '{}', false, 'Tracodex Qarib : journal des étapes des dossiers pour les statistiques, sans donnée du patient, script 217'),
    ('patient_qarib_sel', 'jamais', '{}', '{}', false, 'Tracodex Qarib : sel local des empreintes du journal statistique, script 217')
ON CONFLICT (nom_table) DO NOTHING;

-- ---------------------------------------------------------------------
-- Reprise de l'existant (lecture seule des tables sources ; rejouable : index unique ux_patient_qarib_evenement_reprise).
-- Une seule fois : dès que l'application a écrit un événement en direct, un rejeu ne reprend plus rien (sinon une étape notée en direct serait comptée deux fois)
-- ---------------------------------------------------------------------
DO $reprise$
DECLARE
    n integer;
    v_total integer := 0;
BEGIN
    IF NOT (EXISTS (SELECT 1 FROM patient_ordonnance_locale)
         OR EXISTS (SELECT 1 FROM patient_ordonnance_ouverture WHERE action = 'signalement')
         OR EXISTS (SELECT 1 FROM patient_refus_reception_locale)
         OR EXISTS (SELECT 1 FROM patient_stock_reserve WHERE reservation_id IS NOT NULL)
         OR EXISTS (SELECT 1 FROM patient_retrait_local)
         OR EXISTS (SELECT 1 FROM journal_audit WHERE action = 'patient_reservation_annulee')) THEN
        RETURN;   -- rien à reprendre : aucun sel créé sur une base sans historique
    END IF;
    IF EXISTS (SELECT 1 FROM patient_qarib_evenement WHERE origine = 'direct') THEN
        RETURN;   -- le poste a déjà noté en direct : la reprise a eu lieu au premier passage, la rejouer compterait deux fois
    END IF;
    PERFORM patient_qarib_sel_assurer();

    -- 1. Ordonnances reçues encore présentes
    INSERT INTO patient_qarib_evenement (dossier_cle, evenement, survenu_le, origine, source_table, source_id)
    SELECT patient_qarib_empreinte(o.dossier_id), 'recue', o.recu_le, 'reprise', 'patient_ordonnance_locale', o.id
    FROM patient_ordonnance_locale o
    ON CONFLICT (source_table, source_id, evenement) WHERE origine = 'reprise' DO NOTHING;
    GET DIAGNOSTICS n = ROW_COUNT; v_total := v_total + n;

    -- 2. Jugements (conforme / non conforme avec son motif) dont l'employé est connu
    INSERT INTO patient_qarib_evenement (dossier_cle, evenement, motif, auteur, utilisateur_id, survenu_le, origine, source_table, source_id)
    SELECT patient_qarib_empreinte(o.dossier_id), o.jugement, o.motif_refus, 'employe', o.juge_par, COALESCE(o.juge_le, o.recu_le), 'reprise', 'patient_ordonnance_locale', o.id
    FROM patient_ordonnance_locale o
    WHERE o.jugement IN ('conforme', 'non_conforme') AND o.juge_par IS NOT NULL
    ON CONFLICT (source_table, source_id, evenement) WHERE origine = 'reprise' DO NOTHING;
    GET DIAGNOSTICS n = ROW_COUNT; v_total := v_total + n;

    -- 3. Signalements (l'ouverture, le jugement et l'effacement de ce journal ne sont pas repris)
    INSERT INTO patient_qarib_evenement (dossier_cle, evenement, auteur, utilisateur_id, survenu_le, origine, source_table, source_id)
    SELECT patient_qarib_empreinte(p.dossier_id), 'signalee', 'employe', p.utilisateur_id, p.cree_le, 'reprise', 'patient_ordonnance_ouverture', p.id
    FROM patient_ordonnance_ouverture p
    WHERE p.action = 'signalement'
    ON CONFLICT (source_table, source_id, evenement) WHERE origine = 'reprise' DO NOTHING;
    GET DIAGNOSTICS n = ROW_COUNT; v_total := v_total + n;

    -- 4. Déclins à la réception (le commentaire libre n'est pas repris)
    INSERT INTO patient_qarib_evenement (dossier_cle, evenement, motif, auteur, utilisateur_id, survenu_le, origine, source_table, source_id)
    SELECT patient_qarib_empreinte(r.dossier_id), 'declinee', r.motif, 'employe', r.utilisateur_id, r.refuse_le, 'reprise', 'patient_refus_reception_locale', r.id
    FROM patient_refus_reception_locale r
    ON CONFLICT (source_table, source_id, evenement) WHERE origine = 'reprise' DO NOTHING;
    GET DIAGNOSTICS n = ROW_COUNT; v_total := v_total + n;

    -- 5. Réservations : une par (dossier, réservation) ; le montant annoncé n'est pas connu ici (jamais inventé)
    INSERT INTO patient_qarib_evenement (dossier_cle, reservation_cle, evenement, survenu_le, origine, source_table, source_id)
    SELECT patient_qarib_empreinte(g.dossier_id), patient_qarib_empreinte(g.reservation_id), 'reservee', g.cree, 'reprise', 'patient_stock_reserve', g.id
    FROM (SELECT dossier_id, reservation_id, min(id) AS id, min(cree_le) AS cree
          FROM patient_stock_reserve
          WHERE reservation_id IS NOT NULL
          GROUP BY dossier_id, reservation_id) g
    ON CONFLICT (source_table, source_id, evenement) WHERE origine = 'reprise' DO NOTHING;
    GET DIAGNOSTICS n = ROW_COUNT; v_total := v_total + n;

    -- 6. Annulations de réservations encore présentes : par un employé si le journal d'audit le dit, sinon auteur « inconnu »
    INSERT INTO patient_qarib_evenement (dossier_cle, reservation_cle, evenement, auteur, utilisateur_id, survenu_le, origine, source_table, source_id)
    SELECT patient_qarib_empreinte(g.dossier_id), patient_qarib_empreinte(g.reservation_id), 'annulee',
           CASE WHEN j.utilisateur_id IS NOT NULL THEN 'employe' ELSE 'inconnu' END, j.utilisateur_id,
           CASE WHEN j.utilisateur_id IS NOT NULL THEN j.cree_le ELSE g.maj END, 'reprise', 'patient_stock_reserve', g.id
    FROM (SELECT dossier_id, reservation_id, min(id) AS id, max(maj_le) AS maj
          FROM patient_stock_reserve
          WHERE reservation_id IS NOT NULL
          GROUP BY dossier_id, reservation_id
          HAVING bool_and(etat = 'annulee')) g
    LEFT JOIN LATERAL (SELECT a.utilisateur_id, a.cree_le FROM journal_audit a
                       WHERE a.action = 'patient_reservation_annulee' AND a.details ->> 'reservation' = g.reservation_id
                       ORDER BY a.id LIMIT 1) j ON true
    ON CONFLICT (source_table, source_id, evenement) WHERE origine = 'reprise' DO NOTHING;
    GET DIAGNOSTICS n = ROW_COUNT; v_total := v_total + n;

    -- 7. Annulations par l'officine dont la mise de côté n'existe plus au poste : seule la réservation est connue (empreinte aussi pour le dossier)
    INSERT INTO patient_qarib_evenement (dossier_cle, reservation_cle, evenement, auteur, utilisateur_id, survenu_le, origine, source_table, source_id)
    SELECT patient_qarib_empreinte(a.details ->> 'reservation'), patient_qarib_empreinte(a.details ->> 'reservation'), 'annulee',
           CASE WHEN a.utilisateur_id IS NOT NULL THEN 'employe' ELSE 'inconnu' END, a.utilisateur_id, a.cree_le, 'reprise', 'journal_audit', a.id
    FROM journal_audit a
    WHERE a.action = 'patient_reservation_annulee'
      AND a.details ->> 'reservation' ~ '^[A-Za-z0-9_-]{1,64}$'
      AND NOT EXISTS (SELECT 1 FROM patient_stock_reserve s WHERE s.reservation_id = a.details ->> 'reservation')
    ON CONFLICT (source_table, source_id, evenement) WHERE origine = 'reprise' DO NOTHING;
    GET DIAGNOSTICS n = ROW_COUNT; v_total := v_total + n;

    -- 8. Retraits (encaissements de réservation)
    INSERT INTO patient_qarib_evenement (dossier_cle, reservation_cle, evenement, auteur, utilisateur_id, vente_id, survenu_le, origine, source_table, source_id)
    SELECT patient_qarib_empreinte(COALESCE((SELECT s.dossier_id FROM patient_stock_reserve s WHERE s.reservation_id = r.reservation_id ORDER BY s.id LIMIT 1), r.reservation_id)),
           patient_qarib_empreinte(r.reservation_id), 'retiree', 'employe', r.utilisateur_id, r.vente_id, r.encaisse_le, 'reprise', 'patient_retrait_local', r.id
    FROM patient_retrait_local r
    ON CONFLICT (source_table, source_id, evenement) WHERE origine = 'reprise' DO NOTHING;
    GET DIAGNOSTICS n = ROW_COUNT; v_total := v_total + n;

    IF v_total > 0 THEN
        RAISE NOTICE '217 : % événement(s) Qarib repris de l''existant (historique partiel)', v_total;
    END IF;
END $reprise$;
