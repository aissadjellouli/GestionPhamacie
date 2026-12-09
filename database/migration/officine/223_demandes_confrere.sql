-- =====================================================================
-- 223 -- Honorer l'ordonnance avec un confrère (décisions du titulaire du 2026-12-09, O1 à O3, « ok 1 2 3 »)
--   Le produit manque : la vente est mise en attente (motif « Demandé à un confrère ») et le produit est demandé à un confrère.
--   * demande_confrere        : une demande par vente en attente (une seule ouverte à la fois), au confrère choisi ; le patient
--                               attend ou revient (O1) ; valable 24 heures (O2) : au-delà elle est « expirée » à la lecture (statut
--                               toujours « ouverte »), la vente reste en attente. Numéro DEM-AAAA-NNNNN sans trou par année.
--                               Close : « recue » (arrivée par un échange reçu ou par un achat au confrère) ou « annulee » (à la main,
--                               relancée chez un autre confrère, ou vente en attente encaissée ou supprimée). Jamais supprimée.
--   * demande_confrere_ligne  : produits demandés et quantités (ajout seul).
--   * parametre_echange.entree_demande : réglage du titulaire (1) : arrivée par échange reçu, par achat, ou au choix du vendeur à
--                               chaque arrivée (défaut).
--   * confrere.fournisseur_id : fiche fournisseur du confrère (2), créée à son premier achat, jamais proposée aux commandes.
--   * Motif de mise en attente « Demandé à un confrère » (liste « attente », désactivable par le titulaire).
--   * Règlement d'échange en espèces (décision du titulaire du 2026-12-09) : l'argent versé au confrère ou reçu de lui passe par
--                               le tiroir de la caisse ouverte du poste (bon de sortie BS-, attendu de la caisse) ou par le coffre
--                               (mouvement « règlement d'un confrère », solde du coffre ; versement : complément possible du tiroir,
--                               d'abord porté au coffre). Annulation tracée : contre-règlement en sens inverse (annule_id, motif),
--                               jamais de suppression ; l'argent repart dans l'autre sens.
--   Demande malgré le stock (décision du 2026-12-09) : liste réglable « demande_malgre_stock » (motif_reglable), colonnes
--                               demande_confrere.raison_malgre_stock et stock_vu (raison obligatoire si un produit est en stock vendable).
--   Tables locales, jamais envoyées au serveur central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée
--   (les listes de valeurs de mouvement_tiroir.detail et mouvement_tresorerie.nature sont élargies, sans perdre de valeur).
--   Retour : retour/223_demandes_confrere_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 222.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.confrere') IS NULL OR to_regclass('public.echange_officine') IS NULL OR to_regclass('public.parametre_echange') IS NULL
       OR to_regclass('public.panier_attente') IS NULL THEN
        RAISE EXCEPTION 'Passer 222_echanges_entre_officines.sql avant 223. Rien n''a été modifié.';
    END IF;
    IF to_regclass('public.mouvement_tiroir') IS NULL OR to_regclass('public.mouvement_tresorerie') IS NULL OR to_regclass('public.session_caisse') IS NULL THEN
        RAISE EXCEPTION 'Tables du tiroir et de la trésorerie absentes (scripts 030 et 096). Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Réglage du titulaire et fiche fournisseur du confrère
-- ---------------------------------------------------------------------
ALTER TABLE parametre_echange ADD COLUMN IF NOT EXISTS entree_demande text NOT NULL DEFAULT 'choix';
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_parametre_echange_entree_demande') THEN
        ALTER TABLE parametre_echange ADD CONSTRAINT ck_parametre_echange_entree_demande CHECK (entree_demande IN ('echange', 'achat', 'choix'));
    END IF;
END $garde$;
COMMENT ON COLUMN parametre_echange.entree_demande IS 'Script 223 : arrivée d''un produit demandé à un confrère : echange (échange reçu), achat, choix (du vendeur à chaque arrivée)';

ALTER TABLE confrere ADD COLUMN IF NOT EXISTS fournisseur_id bigint REFERENCES fournisseur (id);
CREATE UNIQUE INDEX IF NOT EXISTS ux_confrere_fournisseur ON confrere (fournisseur_id) WHERE fournisseur_id IS NOT NULL;
COMMENT ON COLUMN confrere.fournisseur_id IS 'Script 223 : fiche fournisseur du confrère (achat d''un produit demandé), jamais proposée aux commandes';

-- ---------------------------------------------------------------------
-- 2. Motif de mise en attente
-- ---------------------------------------------------------------------
INSERT INTO motif_reglable (liste, code, libelle, systeme, ordre)
VALUES ('attente', 'demande_confrere', 'Demandé à un confrère', false, 15)
ON CONFLICT (liste, code) DO NOTHING;

-- ---------------------------------------------------------------------
-- 3. Demandes et lignes
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS demande_confrere (
    id                  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    numero              text        NOT NULL UNIQUE,
    panier_attente_id   bigint      REFERENCES panier_attente (id) ON DELETE SET NULL,
    vente_libelle       text        NOT NULL CHECK (length(vente_libelle) BETWEEN 1 AND 80),
    confrere_id         bigint      NOT NULL REFERENCES confrere (id),
    patient_attend      boolean     NOT NULL,
    statut              text        NOT NULL DEFAULT 'ouverte' CHECK (statut IN ('ouverte', 'recue', 'annulee')),
    expire_le           timestamptz NOT NULL,
    arrivee             text        CHECK (arrivee IN ('echange', 'achat')),
    echange_id          bigint      UNIQUE REFERENCES echange_officine (id),
    reception_id        bigint      UNIQUE REFERENCES reception (id),
    raison_annulation   text        CHECK (raison_annulation IS NULL OR length(raison_annulation) <= 200),
    utilisateur_id      bigint      NOT NULL REFERENCES utilisateur (id),
    cree_le             timestamptz NOT NULL DEFAULT now(),
    cloturee_le         timestamptz,
    cloturee_par        bigint      REFERENCES utilisateur (id),
    CONSTRAINT ck_demande_confrere_recue CHECK ((statut = 'recue') = (arrivee IS NOT NULL)
        AND (arrivee IS DISTINCT FROM 'echange' OR echange_id IS NOT NULL)
        AND (arrivee IS DISTINCT FROM 'achat' OR reception_id IS NOT NULL)),
    CONSTRAINT ck_demande_confrere_annulee CHECK ((statut = 'annulee') = (raison_annulation IS NOT NULL)),
    CONSTRAINT ck_demande_confrere_close CHECK ((statut = 'ouverte') = (cloturee_le IS NULL)),
    CONSTRAINT ck_demande_confrere_expire CHECK (expire_le > cree_le)
);
COMMENT ON TABLE demande_confrere IS 'Produit demandé à un confrère pour honorer une vente en attente (script 223) ; 24 h ; jamais supprimée';
-- Une seule demande ouverte par vente en attente
CREATE UNIQUE INDEX IF NOT EXISTS ux_demande_confrere_ouverte ON demande_confrere (panier_attente_id) WHERE statut = 'ouverte';
CREATE INDEX IF NOT EXISTS ix_demande_confrere_statut ON demande_confrere (statut, expire_le);
CREATE INDEX IF NOT EXISTS ix_demande_confrere_date ON demande_confrere (cree_le);
CREATE INDEX IF NOT EXISTS ix_demande_confrere_confrere ON demande_confrere (confrere_id, cree_le);

CREATE TABLE IF NOT EXISTS demande_confrere_ligne (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    demande_id  bigint  NOT NULL REFERENCES demande_confrere (id),
    produit_id  bigint  NOT NULL REFERENCES produit (id),
    quantite    integer NOT NULL CHECK (quantite BETWEEN 1 AND 100000),
    CONSTRAINT ux_demande_confrere_ligne UNIQUE (demande_id, produit_id)
);

-- Numéro DEM-AAAA-NNNNN sans trou par année (sous verrou)
CREATE OR REPLACE FUNCTION numeroter_demande_confrere() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE v_annee text := to_char(NEW.cree_le, 'YYYY');
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('demande_confrere_numero'));
    SELECT 'DEM-' || v_annee || '-' || lpad((coalesce(max(substr(numero, 10)::int), 0) + 1)::text, 5, '0')
      INTO NEW.numero FROM demande_confrere WHERE numero LIKE 'DEM-' || v_annee || '-%';
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_demande_confrere_numero ON demande_confrere;
CREATE TRIGGER trg_demande_confrere_numero BEFORE INSERT ON demande_confrere FOR EACH ROW EXECUTE FUNCTION numeroter_demande_confrere();

-- Jamais supprimée ; une demande close ne change plus ; une demande ouverte ne change que pour se clore (seule la vente en attente
-- peut disparaître, ON DELETE SET NULL) ; les lignes ne changent pas
CREATE OR REPLACE FUNCTION proteger_demande_confrere() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    fixes text[] := ARRAY['id', 'numero', 'vente_libelle', 'confrere_id', 'patient_attend', 'expire_le', 'utilisateur_id', 'cree_le'];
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
    IF OLD.statut <> 'ouverte' THEN
        RAISE EXCEPTION 'Demandes à un confrère : la demande % est close, elle ne change plus', OLD.numero;
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_demande_confrere_protege ON demande_confrere;
CREATE TRIGGER trg_demande_confrere_protege BEFORE UPDATE OR DELETE ON demande_confrere FOR EACH ROW EXECUTE FUNCTION proteger_demande_confrere();
DROP TRIGGER IF EXISTS trg_demande_confrere_ligne_protege ON demande_confrere_ligne;
CREATE TRIGGER trg_demande_confrere_ligne_protege BEFORE UPDATE OR DELETE ON demande_confrere_ligne FOR EACH ROW EXECUTE FUNCTION proteger_demande_confrere();

-- Vente en attente encaissée ou supprimée : sa demande encore ouverte est annulée (avant la suppression : le lien est encore là)
CREATE OR REPLACE FUNCTION clore_demande_confrere_panier() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    UPDATE demande_confrere SET statut = 'annulee', raison_annulation = 'Vente en attente encaissée ou supprimée', cloturee_le = now()
    WHERE panier_attente_id = OLD.id AND statut = 'ouverte';
    RETURN OLD;
END $$;
DROP TRIGGER IF EXISTS trg_panier_attente_demande_confrere ON panier_attente;
CREATE TRIGGER trg_panier_attente_demande_confrere BEFORE DELETE ON panier_attente FOR EACH ROW EXECUTE FUNCTION clore_demande_confrere_panier();

-- ---------------------------------------------------------------------
-- 5. Règlement d'échange en espèces : tiroir ou coffre (décision du titulaire du 2026-12-09)
-- ---------------------------------------------------------------------
-- Valeurs admises élargies sans perdre celles ajoutées par d'autres scripts (comme le 078)
DO $listes$
DECLARE
    c record;
    existantes text[];
    toutes text[];
BEGIN
    FOR c IN SELECT * FROM (VALUES
        ('mouvement_tiroir', 'mouvement_tiroir_detail_check', 'detail', ARRAY['confrere']),
        ('mouvement_tresorerie', 'mouvement_tresorerie_nature_check', 'nature', ARRAY['reglement_confrere'])) AS t(tab, nom, col, nouvelles)
    LOOP
        SELECT array_agg(v.m[1]) INTO existantes
        FROM pg_constraint k
        CROSS JOIN LATERAL regexp_matches(pg_get_constraintdef(k.oid), '''([a-z_]+)''', 'g') AS v(m)
        WHERE k.conname = c.nom AND k.conrelid = c.tab::regclass;
        IF existantes IS NULL THEN
            RAISE NOTICE 'Contrainte % absente : aucune liste à élargir sur %.%', c.nom, c.tab, c.col;
        ELSIF NOT existantes @> c.nouvelles THEN
            toutes := existantes || ARRAY(SELECT unnest(c.nouvelles) EXCEPT SELECT unnest(existantes));
            EXECUTE format('ALTER TABLE %I DROP CONSTRAINT %I', c.tab, c.nom);
            EXECUTE format('ALTER TABLE %I ADD CONSTRAINT %I CHECK (%I IN (%s))', c.tab, c.nom, c.col,
                           (SELECT string_agg(quote_literal(x), ', ') FROM unnest(toutes) AS x));
        END IF;
    END LOOP;
END $listes$;

ALTER TABLE echange_reglement
    ADD COLUMN IF NOT EXISTS source                  text,
    ADD COLUMN IF NOT EXISTS session_caisse_id       bigint        REFERENCES session_caisse (id),
    ADD COLUMN IF NOT EXISTS part_tiroir             numeric(12,2) NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS mouvement_tiroir_id     bigint        REFERENCES mouvement_tiroir (id),
    ADD COLUMN IF NOT EXISTS mouvement_tresorerie_id bigint        REFERENCES mouvement_tresorerie (id),
    ADD COLUMN IF NOT EXISTS annule_id               bigint        REFERENCES echange_reglement (id),
    ADD COLUMN IF NOT EXISTS motif_annulation        text;
COMMENT ON COLUMN echange_reglement.source IS 'Espèces (script 223) : tiroir de la caisse ouverte du poste ou coffre ; vide pour les autres modes et les règlements d''avant le 223';
COMMENT ON COLUMN echange_reglement.part_tiroir IS 'Versement depuis le coffre : complément pris dans le tiroir, d''abord porté au coffre (attendu de la caisse diminué)';
COMMENT ON COLUMN echange_reglement.annule_id IS 'Contre-règlement : annule ce règlement (sens inverse, même montant) ; un règlement ne s''annule qu''une fois';

DO $contraintes$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_reglement_source' AND conrelid = 'echange_reglement'::regclass) THEN
        ALTER TABLE echange_reglement ADD CONSTRAINT ck_echange_reglement_source
            CHECK (source IS NULL OR (mode = 'especes' AND source IN ('tiroir', 'coffre')));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_reglement_tiroir' AND conrelid = 'echange_reglement'::regclass) THEN
        ALTER TABLE echange_reglement ADD CONSTRAINT ck_echange_reglement_tiroir
            CHECK (source IS DISTINCT FROM 'tiroir' OR (session_caisse_id IS NOT NULL AND mouvement_tiroir_id IS NOT NULL AND part_tiroir = 0));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_reglement_coffre' AND conrelid = 'echange_reglement'::regclass) THEN
        ALTER TABLE echange_reglement ADD CONSTRAINT ck_echange_reglement_coffre
            CHECK (source IS DISTINCT FROM 'coffre' OR (mouvement_tresorerie_id IS NOT NULL AND mouvement_tiroir_id IS NULL));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_reglement_part' AND conrelid = 'echange_reglement'::regclass) THEN
        ALTER TABLE echange_reglement ADD CONSTRAINT ck_echange_reglement_part
            CHECK (part_tiroir >= 0 AND part_tiroir <= montant
                   AND (part_tiroir = 0 OR (source = 'coffre' AND sens = 'verse' AND session_caisse_id IS NOT NULL)));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_reglement_annulation' AND conrelid = 'echange_reglement'::regclass) THEN
        ALTER TABLE echange_reglement ADD CONSTRAINT ck_echange_reglement_annulation
            CHECK ((annule_id IS NULL) = (motif_annulation IS NULL)
                   AND (motif_annulation IS NULL OR length(btrim(motif_annulation)) BETWEEN 3 AND 200));
    END IF;
END $contraintes$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_echange_reglement_annule ON echange_reglement (annule_id) WHERE annule_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_echange_reglement_tiroir ON echange_reglement (mouvement_tiroir_id) WHERE mouvement_tiroir_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_echange_reglement_tresorerie ON echange_reglement (mouvement_tresorerie_id) WHERE mouvement_tresorerie_id IS NOT NULL;

-- ---------------------------------------------------------------------
-- 6. Demande à un confrère malgré le stock (décisions du titulaire du 2026-12-09) : raison obligatoire quand un produit demandé est en
--    stock vendable (ni périmé ni bloqué) ; liste réglable « demande_malgre_stock » (« Autre » avec texte) ; raison et stock vu gardés
--    sur la demande et au journal (action demande_confrere_creee)
-- ---------------------------------------------------------------------
DO $garde$
DECLARE
    c        text;
    def      text;
    valeurs  text[];
BEGIN
    SELECT conname, pg_get_constraintdef(oid) INTO c, def FROM pg_constraint
    WHERE conrelid = 'motif_reglable'::regclass AND contype = 'c' AND conname = 'ck_motif_reglable_liste';
    IF def ~ '[''{,]demande_malgre_stock[''},]' THEN
        RETURN;
    END IF;
    SELECT array_agg(DISTINCT v ORDER BY v) INTO valeurs FROM (
        SELECT (regexp_matches(COALESCE(def, ''), '[''{,]([a-z0-9_]+)(?=[''},])', 'g'))[1] AS v
        UNION SELECT liste FROM motif_reglable
        UNION SELECT 'demande_malgre_stock'
    ) x;
    IF c IS NOT NULL THEN
        EXECUTE format('ALTER TABLE motif_reglable DROP CONSTRAINT %I', c);
    END IF;
    EXECUTE format('ALTER TABLE motif_reglable ADD CONSTRAINT ck_motif_reglable_liste CHECK (liste = ANY (%L::text[]))', valeurs);
END $garde$;

INSERT INTO motif_reglable (liste, code, libelle, systeme, ordre) VALUES
    ('demande_malgre_stock', 'produit_introuvable',     'Produit introuvable en rayon (stock à vérifier)',      false, 10),
    ('demande_malgre_stock', 'produit_reserve',         'Produit réservé à un autre patient',                   false, 20),
    ('demande_malgre_stock', 'stock_insuffisant',       'Stock insuffisant pour l''ordonnance',                 false, 30),
    ('demande_malgre_stock', 'peremption_courte',       'Péremption trop courte pour le traitement',            false, 40),
    ('demande_malgre_stock', 'boites_abimees',          'Boîtes abîmées ou non conformes',                      false, 50),
    ('demande_malgre_stock', 'lot_rappele',             'Lot en attente de rappel ou de contrôle',              false, 60),
    ('demande_malgre_stock', 'conditionnement_different', 'Conditionnement prescrit différent (dosage, boîte)', false, 70),
    ('demande_malgre_stock', 'chaine_froid',            'Chaîne du froid douteuse',                             false, 80),
    ('demande_malgre_stock', 'stock_garde',             'Stock gardé pour un traitement en cours (chronique)',  false, 90),
    ('demande_malgre_stock', 'autre',                   'Autre (préciser)',                                     true,  999)
ON CONFLICT (liste, code) DO NOTHING;

ALTER TABLE demande_confrere
    ADD COLUMN IF NOT EXISTS raison_malgre_stock text,
    ADD COLUMN IF NOT EXISTS stock_vu            text;
COMMENT ON COLUMN demande_confrere.raison_malgre_stock IS 'Raison de demander un produit en stock vendable (liste demande_malgre_stock) ; vide : aucun produit demandé n''était en stock';
COMMENT ON COLUMN demande_confrere.stock_vu IS 'Stock vendable vu à la demande (« produit : n boîte(s) ; … »)';
DO $raison$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_demande_confrere_malgre_stock' AND conrelid = 'demande_confrere'::regclass) THEN
        ALTER TABLE demande_confrere ADD CONSTRAINT ck_demande_confrere_malgre_stock
            CHECK ((raison_malgre_stock IS NULL) = (stock_vu IS NULL)
                   AND (raison_malgre_stock IS NULL OR length(raison_malgre_stock) BETWEEN 3 AND 300)
                   AND (stock_vu IS NULL OR length(stock_vu) <= 300));
    END IF;
END $raison$;

-- ---------------------------------------------------------------------
-- 4. Synchronisation : tables locales, jamais envoyées au central
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('demande_confrere', 'jamais', '{}', '{}', false, 'Demandes de produits à un confrère (honorer l''ordonnance), script 223'),
    ('demande_confrere_ligne', 'jamais', '{}', '{}', false, 'Produits demandés à un confrère, script 223')
ON CONFLICT (nom_table) DO NOTHING;
