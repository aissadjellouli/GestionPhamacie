-- =====================================================================
-- 250 -- Registre des psychotropes conforme au décret exécutif 19-379 du 31/12/2019 (JO n° 1 du 5/01/2020), modifié par le décret
--        exécutif 21-196 du 11/05/2021 (JO n° 36), à l'arrêté interministériel du 11/08/2021 (JO n° 61) et à la loi 23-05 (art. 5 bis 7)
--        (lot « registre des psychotropes », programme du 2026-12-13 ; docs/veille-reglementaire.md § 1 et § 1 bis)
--   1. Identité réglementaire de l'officine (art. 9 du 21-196) : n° d'agrément de l'officine et n° d'inscription à l'Ordre du pharmacien,
--      absents de la base de l'officine (seul le central avait officine.agrement_numero). Table locale identite_reglementaire (une ligne),
--      jamais envoyée au central (la table pharmacie est montante : elle n'est pas modifiée). Confrère : mêmes numéros sur sa fiche.
--   2. Psychotropes « à risque avéré d'abus, de pharmacodépendance et d'usage détourné » (arrêté du 11/08/2021, 24 présentations,
--      recopiées de l'annexe du JO n° 61) : référentiel psychotrope_risque_avere ; un produit l'est quand le code DCI de l'arrêté
--      figure dans son n° d'enregistrement (forme « NNN/03 F 047/MM/AA », vérifiée sur la nomenclature importée) ou quand le titulaire
--      l'a marqué (produit_risque_avere_marque : marquer ou démarquer, motif, journal des actions).
--   3. Éditions légales (art. 30 et 32) : registre des entrées (annexe 12), ordonnancier mensuel (annexe 13), impression quotidienne du
--      mouvement du registre, édition immédiate pour l'inspection, inventaire trimestriel, décharge, notification, bon de commande des
--      psychotropes, signalement à la DSP : chaque édition est tracée (edition_registre_legal, ajout seul : qui, quand, empreinte du PDF).
--      parametre_registre_legal : date à partir de laquelle les rappels comptent (jour du passage du script, jamais l'historique).
--   4. Inventaire trimestriel (art. 35) et écarts (art. 36) : justification obligatoire de chaque écart sur un psychotrope
--      (justification_ecart_psychotrope, ajout seul) ; dépôt de la copie à la commission de wilaya noté par trimestre
--      (depot_inventaire_psychotrope, ajout seul).
--   5. Échanges entre officines (art. 29) : décharge numérotée DEC-AAAA-NNNN sans trou par officine et par année
--      (decharge_psychotrope, créée dans la transaction de l'échange, n° repris dans la référence du registre) ; décharge marquée
--      signée une seule fois. La date de dépôt de la notification reste echange_officine.notifie_commission_le (script 222).
--   6. Réception (art. 11) : contrôle facture / bon de commande, lots, quantités, péremptions et mention « service fait »
--      (service_fait_reception, ajout seul : qui, quand, réserves).
--   7. Signalement à la DSP d'une ordonnance non conforme (loi 23-05, art. 5 bis 7) : signalement_dsp (ajout seul ; seule la date de
--      transmission se note, une fois).
--   8. Conservation (art. 34) : l'ordonnance d'une délivrance inscrite au registre ne se supprime pas et sa copie n'est pas retirée
--      avant deux ans (déclencheur ordonnance_psychotrope_conservee). Aucune purge n'existe : la garde est une protection en plus.
--   Toutes les tables sont locales (sync_table « jamais ») [À VÉRIFIER : remonter les éditions au central]. Aucune donnée existante
--   modifiée ni supprimée. Retour : retour/250_registre_psychotropes_conformite_decret_19_379_retour.sql. Idempotent.
--   A exécuter après 249.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.taux_tva') IS NULL OR to_regclass('public.echange_officine') IS NULL OR to_regclass('public.registre_psychotrope') IS NULL
       OR to_regprocedure('public.ajout_seul_refuser()') IS NULL THEN
        RAISE EXCEPTION 'Passer 249_bou_saada_familles_veterinaire_chimique_tva_9.sql (et 117, 222) avant 250. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Identité réglementaire de l'officine (art. 9 du décret 21-196) -----------------------------------------------------------
CREATE TABLE IF NOT EXISTS identite_reglementaire (
    id               smallint    NOT NULL DEFAULT 1 PRIMARY KEY CONSTRAINT ck_identite_reglementaire_id CHECK (id = 1),
    numero_agrement  text        NULL CONSTRAINT ck_identite_reglementaire_agrement CHECK (numero_agrement IS NULL OR (numero_agrement = btrim(numero_agrement) AND char_length(numero_agrement) BETWEEN 1 AND 60)),
    numero_ordre     text        NULL CONSTRAINT ck_identite_reglementaire_ordre CHECK (numero_ordre IS NULL OR (numero_ordre = btrim(numero_ordre) AND char_length(numero_ordre) BETWEEN 1 AND 40)),
    modifie_le       timestamptz NULL,
    modifie_par      bigint      NULL REFERENCES utilisateur (id)
);
COMMENT ON TABLE identite_reglementaire IS 'Script 250 : n° d''agrément de l''officine et n° d''inscription à l''Ordre du pharmacien (décret 19-379 art. 9, rédaction du 21-196) ; vide = « à compléter » sur les éditions ; titulaire seul, journalisé';
INSERT INTO identite_reglementaire (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

ALTER TABLE confrere ADD COLUMN IF NOT EXISTS numero_agrement text NULL;
ALTER TABLE confrere ADD COLUMN IF NOT EXISTS numero_ordre text NULL;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_confrere_numero_agrement') THEN
        ALTER TABLE confrere ADD CONSTRAINT ck_confrere_numero_agrement CHECK (numero_agrement IS NULL OR (numero_agrement = btrim(numero_agrement) AND char_length(numero_agrement) BETWEEN 1 AND 60));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_confrere_numero_ordre') THEN
        ALTER TABLE confrere ADD CONSTRAINT ck_confrere_numero_ordre CHECK (numero_ordre IS NULL OR (numero_ordre = btrim(numero_ordre) AND char_length(numero_ordre) BETWEEN 1 AND 40));
    END IF;
END $garde$;
COMMENT ON COLUMN confrere.numero_agrement IS 'Script 250 : n° d''agrément de l''officine du confrère, imprimé sur la décharge d''un échange de psychotropes (vide : « à compléter »)';
COMMENT ON COLUMN confrere.numero_ordre IS 'Script 250 : n° d''inscription à l''Ordre du pharmacien du confrère, imprimé sur la décharge (vide : « à compléter »)';

-- ---- 2. Psychotropes à risque avéré (arrêté interministériel du 11/08/2021, JO n° 61) ----------------------------------------
CREATE TABLE IF NOT EXISTS psychotrope_risque_avere (
    code    text NOT NULL PRIMARY KEY CONSTRAINT ck_psychotrope_risque_avere_code CHECK (code ~ '^[0-9]{2} [A-Z] [0-9]{3}$'),
    dci     text NOT NULL,
    dosage  text NOT NULL,
    forme   text NOT NULL,
    source  text NOT NULL
);
COMMENT ON TABLE psychotrope_risque_avere IS 'Script 250 : liste de l''arrêté interministériel du 11/08/2021 (JO n° 61) : code DCI, DCI, dosage et forme recopiés de l''annexe ; référentiel';
INSERT INTO psychotrope_risque_avere (code, dci, dosage, forme, source)
SELECT v.code, v.dci, v.dosage, v.forme, 'Arrêté interministériel du 11/08/2021 (JO n° 61 du 11/08/2021), annexe'
FROM (VALUES
    ('03 F 013', 'Buprénorphine', '0.3 mg/ml', 'Solution injectable'),
    ('03 F 047', 'Tramadol chlorhydrate exprimé en Tramadol', '50 mg', 'gélules'),
    ('03 F 049', 'Tramadol chlorhydrate exprimé en Tramadol', '100 mg', 'Suppo'),
    ('03 F 107', 'Tramadol chlorhydrate exprimé en Tramadol', '100 mg', 'Cp pell LP'),
    ('03 F 111', 'Tramadol chlorhydrate exprimé en Tramadol', '50 mg/ml', 'Solution injectable intraveineuse/perfusion intraveineuse'),
    ('03 F 115', 'Paracétamol / Tramadol chlorhydrate', '325 mg/37,5mg', 'Comp pell/ comp sec / gélules'),
    ('03 F 131', 'Tramadol hydrochloride', '300mg', 'Comp pell LP'),
    ('15 A 008', 'Clonazépam', '2 mg', 'Comp/comp quadri sec'),
    ('15 A 009', 'Clonazépam', '2.5 mg/ml', 'Solution buvable. Gouttes'),
    ('15 A 065', 'Prégabaline', '25 mg', 'Gélules'),
    ('15 A 066', 'Prégabaline', '50 mg', 'Gélules'),
    ('15 A 067', 'Prégabaline', '100 mg', 'Gélules'),
    ('15 A 068', 'Prégabaline', '150 mg', 'Gélules'),
    ('15 A 069', 'Prégabaline', '300 mg', 'Gélules'),
    ('15 A 101', 'Prégabaline', '75 mg', 'Gélules'),
    ('15 D 033', 'Trihexyphenidyle', '2 mg', 'Gélules LP'),
    ('15 D 034', 'Trihexyphenidyle', '5 mg', 'Gélules LP'),
    ('15 D 062', 'Trihexyphenidyle chlorhydrate', '5 mg', 'Comp /Comp sec'),
    ('15 D 093', 'Trihexyphenidyle chlorhydrate', '2 mg', 'Comp/Comp sec'),
    ('16 B 021', 'Clorazépate Dipotassique', '20 mg / 2ml', 'Lyophilisat injectable'),
    ('16 B 022', 'Clorazépate Dipotassique', '50 mg / 2,5ml', 'Lyophilisat injectable'),
    ('16 C 051', 'Midazolam', '5 mg / ml', 'Solution injectable et rectale'),
    ('16 C 152', 'Midazolam', '1mg / ml ou 5 mg / 5ml', 'Solution injectable et rectale'),
    ('16 C 095', 'Zolpidem', '10 mg', 'Comp pell sec')
) AS v (code, dci, dosage, forme)
ON CONFLICT (code) DO NOTHING;

CREATE TABLE IF NOT EXISTS produit_risque_avere_marque (
    produit_id      bigint      NOT NULL PRIMARY KEY REFERENCES produit (id),
    risque_avere    boolean     NOT NULL,
    motif           text        NOT NULL CONSTRAINT ck_produit_risque_avere_motif CHECK (char_length(btrim(motif)) BETWEEN 5 AND 300),
    utilisateur_id  bigint      NOT NULL REFERENCES utilisateur (id),
    modifie_le      timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE produit_risque_avere_marque IS 'Script 250 : choix du titulaire qui l''emporte sur la reconnaissance par le code DCI (marqué ou non « à risque avéré ») ; chaque changement au journal des actions';

-- Code DCI sans espaces, en majuscules (« 03 F 047 » → « 03F047 »)
CREATE OR REPLACE FUNCTION psychotrope_code_normalise(t text) RETURNS text
LANGUAGE sql IMMUTABLE AS $$
    SELECT upper(regexp_replace(coalesce(t, ''), '\s', '', 'g'))
$$;

-- Code de l'arrêté reconnu dans le n° d'enregistrement du produit (« 268/03 F 047/12/22 » contient « /03F047/ »), sinon NULL
CREATE OR REPLACE FUNCTION produit_risque_avere_code(p_produit_id bigint) RETURNS text
LANGUAGE sql STABLE SET search_path = 'public', 'pg_temp' AS $$
    SELECT r.code
    FROM produit p
    JOIN psychotrope_risque_avere r
      ON position('/' || psychotrope_code_normalise(r.code) || '/' IN '/' || psychotrope_code_normalise(p.num_enregistrement) || '/') > 0
    WHERE p.id = p_produit_id
    ORDER BY r.code
    LIMIT 1
$$;

-- À risque avéré : choix du titulaire, sinon code reconnu
CREATE OR REPLACE FUNCTION produit_risque_avere(p_produit_id bigint) RETURNS boolean
LANGUAGE sql STABLE SET search_path = 'public', 'pg_temp' AS $$
    SELECT coalesce((SELECT m.risque_avere FROM produit_risque_avere_marque m WHERE m.produit_id = p_produit_id),
                    produit_risque_avere_code(p_produit_id) IS NOT NULL)
$$;

-- ---- 3. Éditions légales tracées (art. 32) ---------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS edition_registre_legal (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    nature          text        NOT NULL CONSTRAINT ck_edition_registre_legal_nature CHECK (nature IN ('quotidienne', 'inspection', 'entrees', 'ordonnancier', 'inventaire_trimestriel', 'decharge', 'notification', 'recapitulatif_echanges', 'signalement_dsp', 'bon_commande_psychotropes')),
    jour            date        NULL,
    du              date        NULL,
    au              date        NULL,
    objet_id        bigint      NULL,
    lignes          integer     NOT NULL DEFAULT 0 CONSTRAINT ck_edition_registre_legal_lignes CHECK (lignes >= 0),
    empreinte       text        NOT NULL CONSTRAINT ck_edition_registre_legal_empreinte CHECK (empreinte ~ '^[0-9a-f]{64}$'),
    noms_abreges    boolean     NOT NULL DEFAULT false,
    utilisateur_id  bigint      NOT NULL REFERENCES utilisateur (id),
    poste           text        NULL CONSTRAINT ck_edition_registre_legal_poste CHECK (poste IS NULL OR char_length(poste) <= 100),
    cree_le         timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_edition_registre_legal_jour CHECK (nature <> 'quotidienne' OR jour IS NOT NULL),
    CONSTRAINT ck_edition_registre_legal_periode CHECK (du IS NULL OR au IS NULL OR du <= au)
);
CREATE INDEX IF NOT EXISTS ix_edition_registre_legal_nature_jour ON edition_registre_legal (nature, jour);
CREATE INDEX IF NOT EXISTS ix_edition_registre_legal_date ON edition_registre_legal (cree_le);
COMMENT ON TABLE edition_registre_legal IS 'Script 250 : chaque édition légale des psychotropes (impression quotidienne, inspection, annexes 12 et 13, inventaire trimestriel, décharge, notification, signalement DSP, bon de commande) : qui, quand, poste, empreinte SHA-256 du PDF ; ajout seul';
DROP TRIGGER IF EXISTS trg_edition_registre_legal_immuable ON edition_registre_legal;
CREATE TRIGGER trg_edition_registre_legal_immuable BEFORE UPDATE OR DELETE ON edition_registre_legal FOR EACH ROW EXECUTE FUNCTION ajout_seul_refuser();
DROP TRIGGER IF EXISTS trg_edition_registre_legal_non_vidable ON edition_registre_legal;
CREATE TRIGGER trg_edition_registre_legal_non_vidable BEFORE TRUNCATE ON edition_registre_legal FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();

CREATE TABLE IF NOT EXISTS parametre_registre_legal (
    id                     smallint    NOT NULL DEFAULT 1 PRIMARY KEY CONSTRAINT ck_parametre_registre_legal_id CHECK (id = 1),
    rappels_depuis         date        NOT NULL DEFAULT current_date,
    recapitulatif_mensuel  boolean     NOT NULL DEFAULT false,
    modifie_le             timestamptz NULL,
    modifie_par            bigint      NULL REFERENCES utilisateur (id)
);
COMMENT ON TABLE parametre_registre_legal IS 'Script 250 : rappels des obligations des psychotropes comptés à partir de rappels_depuis (jour du passage du script) ; récapitulatif mensuel des échanges en plus des notifications par échange (D1, désactivé par défaut)';
INSERT INTO parametre_registre_legal (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

-- ---- 4. Inventaire trimestriel et écarts (art. 35 et 36) -------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS justification_ecart_psychotrope (
    ligne_inventaire_id  bigint      NOT NULL PRIMARY KEY REFERENCES ligne_inventaire (id),
    justification        text        NOT NULL CONSTRAINT ck_justification_ecart_psychotrope_texte CHECK (char_length(btrim(justification)) BETWEEN 10 AND 1000),
    utilisateur_id       bigint      NOT NULL REFERENCES utilisateur (id),
    cree_le              timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE justification_ecart_psychotrope IS 'Script 250 : justification d''un écart d''inventaire sur un psychotrope (décret 19-379 art. 36, rédaction du 21-196), par le pharmacien titulaire ; ajout seul';
DROP TRIGGER IF EXISTS trg_justification_ecart_psy_immuable ON justification_ecart_psychotrope;
CREATE TRIGGER trg_justification_ecart_psy_immuable BEFORE UPDATE OR DELETE ON justification_ecart_psychotrope FOR EACH ROW EXECUTE FUNCTION ajout_seul_refuser();
DROP TRIGGER IF EXISTS trg_justification_ecart_psy_non_vidable ON justification_ecart_psychotrope;
CREATE TRIGGER trg_justification_ecart_psy_non_vidable BEFORE TRUNCATE ON justification_ecart_psychotrope FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();

CREATE TABLE IF NOT EXISTS depot_inventaire_psychotrope (
    annee           smallint    NOT NULL CONSTRAINT ck_depot_inventaire_psy_annee CHECK (annee BETWEEN 2020 AND 2100),
    trimestre       smallint    NOT NULL CONSTRAINT ck_depot_inventaire_psy_trimestre CHECK (trimestre BETWEEN 1 AND 4),
    depose_le       date        NOT NULL,
    utilisateur_id  bigint      NOT NULL REFERENCES utilisateur (id),
    cree_le         timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (annee, trimestre)
);
COMMENT ON TABLE depot_inventaire_psychotrope IS 'Script 250 : copie de l''inventaire trimestriel des psychotropes (et du signalement de ses écarts) déposée à la commission de wilaya (art. 35 et 36) ; ajout seul';
DROP TRIGGER IF EXISTS trg_depot_inventaire_psy_immuable ON depot_inventaire_psychotrope;
CREATE TRIGGER trg_depot_inventaire_psy_immuable BEFORE UPDATE OR DELETE ON depot_inventaire_psychotrope FOR EACH ROW EXECUTE FUNCTION ajout_seul_refuser();
DROP TRIGGER IF EXISTS trg_depot_inventaire_psy_non_vidable ON depot_inventaire_psychotrope;
CREATE TRIGGER trg_depot_inventaire_psy_non_vidable BEFORE TRUNCATE ON depot_inventaire_psychotrope FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();

-- ---- 5. Décharge d'un échange de psychotropes (art. 29) --------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS decharge_psychotrope (
    echange_id   bigint      NOT NULL PRIMARY KEY REFERENCES echange_officine (id),
    numero       text        NOT NULL CONSTRAINT ck_decharge_psychotrope_numero CHECK (numero ~ '^DEC-[0-9]{4}-[0-9]{4,}$'),
    signee_le    date        NULL,
    signee_par   bigint      NULL REFERENCES utilisateur (id),
    cree_le      timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_decharge_psychotrope_signature CHECK ((signee_le IS NULL) = (signee_par IS NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_decharge_psychotrope_numero ON decharge_psychotrope (numero);
COMMENT ON TABLE decharge_psychotrope IS 'Script 250 : décharge d''un échange de psychotropes (décret 19-379 art. 29), n° DEC-AAAA-NNNN sans trou par année, repris au registre ; seule la signature se note, une fois';

-- N° sans trou par année (sous verrou : la ligne disparaît avec la transaction de l'échange si elle échoue)
CREATE OR REPLACE FUNCTION numeroter_decharge_psychotrope() RETURNS trigger
LANGUAGE plpgsql SET search_path = 'public', 'pg_temp' AS $$
DECLARE v_annee text := to_char(coalesce(NEW.cree_le, now()), 'YYYY');
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('decharge_psychotrope_numero'));
    SELECT 'DEC-' || v_annee || '-' || lpad((coalesce(max(substr(d.numero, 10)::int), 0) + 1)::text, 4, '0')
      INTO NEW.numero FROM decharge_psychotrope d WHERE d.numero LIKE 'DEC-' || v_annee || '-%';
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_decharge_psychotrope_numero ON decharge_psychotrope;
CREATE TRIGGER trg_decharge_psychotrope_numero BEFORE INSERT ON decharge_psychotrope FOR EACH ROW EXECUTE FUNCTION numeroter_decharge_psychotrope();

-- Ajout seul : seule la signature (date et employé) se renseigne, une fois ; jamais de suppression
CREATE OR REPLACE FUNCTION proteger_decharge_psychotrope() RETURNS trigger
LANGUAGE plpgsql SET search_path = 'public', 'pg_temp' AS $$
BEGIN
    IF TG_OP = 'UPDATE' AND OLD.signee_le IS NULL AND NEW.signee_le IS NOT NULL
       AND NEW.echange_id = OLD.echange_id AND NEW.numero = OLD.numero AND NEW.cree_le = OLD.cree_le THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'Décharge d''échange de psychotropes : ni modification (hors signature, une fois) ni suppression';
END $$;
DROP TRIGGER IF EXISTS trg_decharge_psychotrope_protegee ON decharge_psychotrope;
CREATE TRIGGER trg_decharge_psychotrope_protegee BEFORE UPDATE OR DELETE ON decharge_psychotrope FOR EACH ROW EXECUTE FUNCTION proteger_decharge_psychotrope();
DROP TRIGGER IF EXISTS trg_decharge_psychotrope_non_vidable ON decharge_psychotrope;
CREATE TRIGGER trg_decharge_psychotrope_non_vidable BEFORE TRUNCATE ON decharge_psychotrope FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();

-- ---- 6. Réception : contrôle et « service fait » (art. 11) -----------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS service_fait_reception (
    reception_id           bigint      NOT NULL PRIMARY KEY REFERENCES reception (id),
    facture_conforme       boolean     NOT NULL,
    lots_conformes         boolean     NOT NULL,
    quantites_conformes    boolean     NOT NULL,
    peremptions_conformes  boolean     NOT NULL,
    observation            text        NULL CONSTRAINT ck_service_fait_observation_longueur CHECK (observation IS NULL OR char_length(btrim(observation)) BETWEEN 1 AND 500),
    utilisateur_id         bigint      NOT NULL REFERENCES utilisateur (id),
    cree_le                timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_service_fait_reserves CHECK ((facture_conforme AND lots_conformes AND quantites_conformes AND peremptions_conformes) OR observation IS NOT NULL)
);
COMMENT ON TABLE service_fait_reception IS 'Script 250 : contrôle d''une réception de psychotropes (décret 19-379 art. 11) : facture conforme au bon de commande, lots, quantités, péremptions ; tout conforme = « service fait », sinon réserves écrites ; ajout seul';
DROP TRIGGER IF EXISTS trg_service_fait_reception_immuable ON service_fait_reception;
CREATE TRIGGER trg_service_fait_reception_immuable BEFORE UPDATE OR DELETE ON service_fait_reception FOR EACH ROW EXECUTE FUNCTION ajout_seul_refuser();
DROP TRIGGER IF EXISTS trg_service_fait_reception_non_vidable ON service_fait_reception;
CREATE TRIGGER trg_service_fait_reception_non_vidable BEFORE TRUNCATE ON service_fait_reception FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();

-- ---- 7. Signalement à la DSP d'une ordonnance non conforme (loi 23-05, art. 5 bis 7) ---------------------------------------------
CREATE TABLE IF NOT EXISTS signalement_dsp (
    id                  bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    motif               text        NOT NULL CONSTRAINT ck_signalement_dsp_motif CHECK (motif IN ('falsification', 'mentions_manquantes', 'prescripteur_non_habilite', 'duree_depassee', 'quantite_excessive', 'ordonnance_expiree', 'exemplaires_manquants', 'autre')),
    description         text        NOT NULL CONSTRAINT ck_signalement_dsp_description CHECK (char_length(btrim(description)) BETWEEN 10 AND 2000),
    numero_ordonnance   text        NULL CONSTRAINT ck_signalement_dsp_numero CHECK (numero_ordonnance IS NULL OR char_length(btrim(numero_ordonnance)) BETWEEN 1 AND 60),
    date_prescription   date        NULL,
    medecin_id          bigint      NULL REFERENCES medecin (id),
    prescripteur_texte  text        NULL CONSTRAINT ck_signalement_dsp_prescripteur CHECK (prescripteur_texte IS NULL OR char_length(btrim(prescripteur_texte)) BETWEEN 1 AND 200),
    patient_id          bigint      NULL REFERENCES patient (id),
    constate_le         timestamptz NOT NULL,
    utilisateur_id      bigint      NOT NULL REFERENCES utilisateur (id),
    transmis_le         date        NULL,
    transmis_par        bigint      NULL REFERENCES utilisateur (id),
    mode_transmission   text        NULL CONSTRAINT ck_signalement_dsp_mode CHECK (mode_transmission IS NULL OR mode_transmission IN ('depot', 'courrier', 'courriel', 'telephone')),
    cree_le             timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_signalement_dsp_transmission CHECK ((transmis_le IS NULL) = (transmis_par IS NULL) AND (transmis_le IS NULL) = (mode_transmission IS NULL))
);
CREATE INDEX IF NOT EXISTS ix_signalement_dsp_date ON signalement_dsp (cree_le);
COMMENT ON TABLE signalement_dsp IS 'Script 250 : ordonnance non conforme signalée aux services de santé (DSP) territorialement compétents (loi 23-05, art. 5 bis 7) ; ajout seul, seule la transmission se note, une fois';

CREATE OR REPLACE FUNCTION proteger_signalement_dsp() RETURNS trigger
LANGUAGE plpgsql SET search_path = 'public', 'pg_temp' AS $$
BEGIN
    IF TG_OP = 'UPDATE' AND OLD.transmis_le IS NULL AND NEW.transmis_le IS NOT NULL
       AND (to_jsonb(NEW) - ARRAY['transmis_le', 'transmis_par', 'mode_transmission']) = (to_jsonb(OLD) - ARRAY['transmis_le', 'transmis_par', 'mode_transmission']) THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'Signalement à la DSP : ni modification (hors transmission, une fois) ni suppression';
END $$;
DROP TRIGGER IF EXISTS trg_signalement_dsp_protege ON signalement_dsp;
CREATE TRIGGER trg_signalement_dsp_protege BEFORE UPDATE OR DELETE ON signalement_dsp FOR EACH ROW EXECUTE FUNCTION proteger_signalement_dsp();
DROP TRIGGER IF EXISTS trg_signalement_dsp_non_vidable ON signalement_dsp;
CREATE TRIGGER trg_signalement_dsp_non_vidable BEFORE TRUNCATE ON signalement_dsp FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();

-- ---- 8. Conservation de l'ordonnance d'une délivrance de psychotrope : 2 ans au moins (art. 34) ----------------------------------
CREATE OR REPLACE FUNCTION ordonnance_psychotrope_conservee() RETURNS trigger
LANGUAGE plpgsql SET search_path = 'public', 'pg_temp' AS $$
BEGIN
    IF OLD.cree_le > now() - interval '2 years'
       AND EXISTS (SELECT 1 FROM registre_psychotrope r WHERE r.ordonnance_id = OLD.id)
       AND (TG_OP = 'DELETE' OR (OLD.chemin_scan IS NOT NULL AND NEW.chemin_scan IS NULL)) THEN
        RAISE EXCEPTION 'Ordonnance d''un psychotrope : conservée deux ans au moins (décret 19-379, art. 34) ; ni suppression ni retrait de sa copie avant le %',
            to_char((OLD.cree_le + interval '2 years')::date, 'DD/MM/YYYY');
    END IF;
    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
END $$;
DROP TRIGGER IF EXISTS trg_ordonnance_psychotrope_conservee ON ordonnance;
CREATE TRIGGER trg_ordonnance_psychotrope_conservee BEFORE UPDATE OF chemin_scan OR DELETE ON ordonnance FOR EACH ROW EXECUTE FUNCTION ordonnance_psychotrope_conservee();

-- ---- 9. Synchronisation : tables locales ----------------------------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('identite_reglementaire', 'jamais', '{id}', '{}', '{}', false, 'N° d''agrément et n° d''Ordre de l''officine (local), script 250'),
    ('psychotrope_risque_avere', 'jamais', '{code}', '{}', '{}', false, 'Liste de l''arrêté du 11/08/2021 (référentiel posé par le script), script 250'),
    ('produit_risque_avere_marque', 'jamais', '{produit_id}', '{}', '{}', false, 'Marquage « à risque avéré » choisi par le titulaire (local), script 250'),
    ('edition_registre_legal', 'jamais', '{id}', '{}', '{}', false, 'Éditions légales des psychotropes (local), script 250'),
    ('parametre_registre_legal', 'jamais', '{id}', '{}', '{}', false, 'Réglages des rappels des psychotropes (local), script 250'),
    ('justification_ecart_psychotrope', 'jamais', '{ligne_inventaire_id}', '{}', '{}', false, 'Justification des écarts d''inventaire des psychotropes (local), script 250'),
    ('depot_inventaire_psychotrope', 'jamais', '{annee,trimestre}', '{}', '{}', false, 'Dépôt de l''inventaire trimestriel à la commission (local), script 250'),
    ('decharge_psychotrope', 'jamais', '{echange_id}', '{}', '{}', false, 'Décharges des échanges de psychotropes (local), script 250'),
    ('service_fait_reception', 'jamais', '{reception_id}', '{}', '{}', false, 'Service fait des réceptions de psychotropes (local), script 250'),
    ('signalement_dsp', 'jamais', '{id}', '{}', '{}', false, 'Signalements d''ordonnances non conformes à la DSP (local), script 250')
ON CONFLICT (nom_table) DO NOTHING;
