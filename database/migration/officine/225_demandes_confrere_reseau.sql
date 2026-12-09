-- =====================================================================
-- 225 -- Demande d'un produit à un confrère par le central (lot 2c, « go lot 2c » du titulaire du 2026-12-09 ; script central 109)
--   * confrere.officine_reseau : officine du groupe du titulaire (identifiant au central) à laquelle la fiche est reliée. Fiche reliée :
--     la demande part par le central ; fiche non reliée (pharmacie hors Tracodex) : circuit local inchangé (appel, registre).
--   * demande_confrere : canal (« local » ou « reseau »), identifiant de la demande au central, état au central (a_envoyer tant que
--     le central n'a pas répondu, puis envoyee, acceptee, refusee, remise, annulee, expiree, recue), raison du confrère, quantités
--     accordées et lots remis (copiés de la relève).
--   * demande_confrere_recue : demandes reçues d'une officine du groupe (relevées au central), à traiter par l'officine : accepter ou
--     refuser, puis préparer et valider l'échange donné (echange_id) et annoncer la remise. Nom de l'employé qui demande gardé
--     (décision du titulaire) ; aucune donnée du patient.
--   * Liste réglable « refus_demande_confrere » (raison du refus d'une demande reçue ; « Autre » avec texte, non désactivable).
--   * confrere_releve : date de la dernière modification relevée au central (curseur de la relève).
--   * Protection des demandes (redéfinie) : canal fixe ; sur une demande close, seul l'état au central change encore (relève).
--   Tables et colonnes locales, jamais envoyées au central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/225_demandes_confrere_reseau_retour.sql. Idempotent et rejouable. A exécuter après 224.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.demande_confrere') IS NULL OR NOT EXISTS (SELECT 1 FROM information_schema.columns
            WHERE table_name = 'parametre_caisse' AND column_name = 'attente_max_par_poste') THEN
        RAISE EXCEPTION 'Passer 224_attente_max_par_poste.sql avant 225. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Fiche de confrère reliée à une officine du groupe ----
ALTER TABLE confrere ADD COLUMN IF NOT EXISTS officine_reseau uuid;
CREATE UNIQUE INDEX IF NOT EXISTS ux_confrere_officine_reseau ON confrere (officine_reseau) WHERE officine_reseau IS NOT NULL;
COMMENT ON COLUMN confrere.officine_reseau IS 'Script 225 : officine du groupe du titulaire (identifiant au central) ; reliée : demandes par le central ; vide : pharmacie hors Tracodex, circuit local';

-- ---- 2. Demande envoyée : canal et état au central ----
ALTER TABLE demande_confrere ADD COLUMN IF NOT EXISTS canal text NOT NULL DEFAULT 'local';
ALTER TABLE demande_confrere ADD COLUMN IF NOT EXISTS central_id uuid;
ALTER TABLE demande_confrere ADD COLUMN IF NOT EXISTS central_etat text;
ALTER TABLE demande_confrere ADD COLUMN IF NOT EXISTS central_raison text;
ALTER TABLE demande_confrere ADD COLUMN IF NOT EXISTS central_reponse jsonb;
ALTER TABLE demande_confrere ADD COLUMN IF NOT EXISTS central_remise jsonb;
ALTER TABLE demande_confrere ADD COLUMN IF NOT EXISTS central_maj timestamptz;
DO $contraintes_demande$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_demande_confrere_canal') THEN
        ALTER TABLE demande_confrere ADD CONSTRAINT ck_demande_confrere_canal CHECK (canal IN ('local', 'reseau')
            AND (canal = 'reseau') = (central_etat IS NOT NULL)
            AND (central_etat IS NULL OR central_etat IN ('a_envoyer', 'envoyee', 'acceptee', 'refusee', 'remise', 'annulee', 'expiree', 'recue'))
            AND (central_raison IS NULL OR char_length(central_raison) <= 200)
            AND (central_reponse IS NULL OR jsonb_typeof(central_reponse) = 'array')
            AND (central_remise IS NULL OR jsonb_typeof(central_remise) = 'array'));
    END IF;
END $contraintes_demande$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_demande_confrere_central ON demande_confrere (central_id) WHERE central_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_demande_confrere_a_envoyer ON demande_confrere (cree_le) WHERE central_etat = 'a_envoyer';
COMMENT ON COLUMN demande_confrere.canal IS 'Script 225 : local (confrère appelé, hors Tracodex compris) ou reseau (demande envoyée par le central à une officine du groupe)';
COMMENT ON COLUMN demande_confrere.central_etat IS 'Script 225 : état au central (a_envoyer, envoyee, acceptee, refusee, remise, annulee, expiree, recue), copié à la relève';

-- Protection (redéfinie depuis 223) : le canal ne change pas ; sur une demande close, seul l'état au central (relève) change encore
CREATE OR REPLACE FUNCTION proteger_demande_confrere() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    fixes text[] := ARRAY['id', 'numero', 'vente_libelle', 'confrere_id', 'patient_attend', 'expire_le', 'utilisateur_id', 'cree_le', 'canal'];
    centrales text[] := ARRAY['central_id', 'central_etat', 'central_raison', 'central_reponse', 'central_remise', 'central_maj'];
    a jsonb;
    n jsonb;
    k text;
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'Demandes à un confrère : % ne se supprime pas (annuler la demande)', TG_TABLE_NAME;
    END IF;
    IF TG_TABLE_NAME = 'demande_confrere_ligne' THEN
        RAISE EXCEPTION 'Demandes à un confrère : les produits demandés ne se modifient pas';
    END IF;
    a := to_jsonb(OLD);
    n := to_jsonb(NEW);
    FOREACH k IN ARRAY fixes LOOP
        IF a -> k IS DISTINCT FROM n -> k THEN
            RAISE EXCEPTION 'Demandes à un confrère : la colonne % ne se modifie pas', k;
        END IF;
    END LOOP;
    -- Vente en attente supprimée (lien remis à vide par la clé étrangère) : permis quel que soit le statut
    IF (n - 'panier_attente_id') = (a - 'panier_attente_id') AND n ->> 'panier_attente_id' IS NULL THEN
        RETURN NEW;
    END IF;
    -- État au central copié par la relève : permis quel que soit le statut (script 225)
    IF (n - centrales) = (a - centrales) THEN
        RETURN NEW;
    END IF;
    IF OLD.statut <> 'ouverte' THEN
        RAISE EXCEPTION 'Demandes à un confrère : la demande % est close, elle ne change plus', OLD.numero;
    END IF;
    RETURN NEW;
END $$;

-- ---- 3. Demandes reçues d'une officine du groupe ----
CREATE TABLE IF NOT EXISTS demande_confrere_recue (
    id                  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    central_id          uuid        NOT NULL UNIQUE,
    numero              text        NOT NULL CHECK (numero ~ '^DEM-[0-9]{4}-[0-9]{5,}$'),
    officine_reseau     uuid        NOT NULL,
    confrere_id         bigint      REFERENCES confrere (id),
    officine_nom        text        NOT NULL CHECK (char_length(officine_nom) BETWEEN 1 AND 200),
    officine_telephone  text        CHECK (officine_telephone IS NULL OR char_length(officine_telephone) <= 40),
    officine_wilaya     text        CHECK (officine_wilaya IS NULL OR char_length(officine_wilaya) <= 4),
    employe             text        NOT NULL CHECK (char_length(employe) BETWEEN 2 AND 80),
    patient_attend      boolean     NOT NULL,
    lignes              jsonb       NOT NULL CHECK (jsonb_typeof(lignes) = 'array'),
    etat                text        NOT NULL CHECK (etat IN ('envoyee', 'acceptee', 'refusee', 'remise', 'annulee', 'expiree', 'recue')),
    raison              text        CHECK (raison IS NULL OR char_length(raison) <= 200),
    reponse             jsonb       CHECK (reponse IS NULL OR jsonb_typeof(reponse) = 'array'),
    remise              jsonb       CHECK (remise IS NULL OR jsonb_typeof(remise) = 'array'),
    echeance            timestamptz NOT NULL,
    envoyee_le          timestamptz NOT NULL,
    central_maj         timestamptz NOT NULL,
    recue_le            timestamptz NOT NULL DEFAULT now(),
    repondue_par        bigint      REFERENCES utilisateur (id),
    repondue_le         timestamptz,
    echange_id          bigint      UNIQUE REFERENCES echange_officine (id),
    remise_par          bigint      REFERENCES utilisateur (id),
    remise_le           timestamptz
);
CREATE INDEX IF NOT EXISTS ix_demande_confrere_recue_etat ON demande_confrere_recue (etat, echeance);
CREATE INDEX IF NOT EXISTS ix_demande_confrere_recue_date ON demande_confrere_recue (recue_le);
COMMENT ON TABLE demande_confrere_recue IS 'Demandes d''un produit reçues d''une officine du groupe par le central (script 225, lot 2c) ; à accepter ou refuser, puis échange donné ; aucune donnée du patient ; jamais supprimée';

-- ---- 4. Curseur de la relève ----
CREATE TABLE IF NOT EXISTS confrere_releve (
    id      smallint    PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    depuis  timestamptz,
    maj_le  timestamptz NOT NULL DEFAULT now()
);
INSERT INTO confrere_releve (id) VALUES (1) ON CONFLICT (id) DO NOTHING;
COMMENT ON TABLE confrere_releve IS 'Relève des demandes entre officines au central (script 225) : dernière modification relevée';

-- ---- 5. Raisons du refus d'une demande reçue (liste réglable « refus_demande_confrere », « Autre » avec texte) ----
DO $garde$
DECLARE
    c        text;
    def      text;
    valeurs  text[];
BEGIN
    SELECT conname, pg_get_constraintdef(oid) INTO c, def FROM pg_constraint
    WHERE conrelid = 'motif_reglable'::regclass AND contype = 'c' AND conname = 'ck_motif_reglable_liste';
    IF def ~ '[''{,]refus_demande_confrere[''},]' THEN
        RETURN;
    END IF;
    SELECT array_agg(DISTINCT v ORDER BY v) INTO valeurs FROM (
        SELECT (regexp_matches(COALESCE(def, ''), '[''{,]([a-z0-9_]+)(?=[''},])', 'g'))[1] AS v
        UNION SELECT liste FROM motif_reglable
        UNION SELECT 'refus_demande_confrere'
    ) x;
    IF c IS NOT NULL THEN
        EXECUTE format('ALTER TABLE motif_reglable DROP CONSTRAINT %I', c);
    END IF;
    EXECUTE format('ALTER TABLE motif_reglable ADD CONSTRAINT ck_motif_reglable_liste CHECK (liste = ANY (%L::text[]))', valeurs);
END $garde$;

INSERT INTO motif_reglable (liste, code, libelle, systeme, ordre) VALUES
    ('refus_demande_confrere', 'plus_en_stock',         'Plus en stock',                                    false, 10),
    ('refus_demande_confrere', 'stock_reserve',         'Stock réservé à nos patients',                     false, 20),
    ('refus_demande_confrere', 'peremption_courte',     'Péremption trop courte',                           false, 30),
    ('refus_demande_confrere', 'produit_different',     'Produit différent (dosage, boîte)',                false, 40),
    ('refus_demande_confrere', 'personne_disponible',   'Personne pour préparer la remise',                 false, 50),
    ('refus_demande_confrere', 'autre',                 'Autre (préciser)',                                 true,  999)
ON CONFLICT (liste, code) DO NOTHING;

INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('demande_confrere_recue', 'jamais', '{}', '{}', false, 'Demandes reçues d''une officine du groupe par le central, script 225'),
    ('confrere_releve', 'jamais', '{}', '{}', false, 'Curseur de la relève des demandes entre officines, script 225')
ON CONFLICT (nom_table) DO NOTHING;
