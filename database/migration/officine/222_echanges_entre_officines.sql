-- =====================================================================
-- 222 -- Registre des échanges entre officines (décisions du titulaire du 2026-12-09, E1 à E5, H1)
--   Une officine donne ou reçoit des produits d'une autre pharmacie (dépannage entre confrères) ; tout est tracé et un solde est
--   tenu par confrère (au jour, au mois, à l'année ou sur une période).
--   * confrere          : fiche de la pharmacie partenaire, équipée de Tracodex ou non (H1) : nom, pharmacien, adresse, wilaya,
--                         commune, téléphone, e-mail, note. Jamais supprimée (désactivée).
--   * echange_officine  : un échange = un sens (« donne » ou « recu »), une valeur choisie (E1 : prix d'achat, prix public ou montant
--                         libre), un numéro ECH-AAAA-NNNNN sans trou par année, l'employé, la date. Ajout seul : un échange ne se
--                         modifie pas, il se corrige par un échange en sens inverse. Seule la date de notification à la commission
--                         de wilaya (psychotropes, décret 19-379 art. 29) se renseigne après coup, une fois.
--   * echange_ligne     : lot, boîtes, valeur unitaire, mouvement de stock. Un échange reçu crée une réception et un lot (ou ajoute
--                         au lot identique) chez le grossiste technique « Échanges entre officines », comme la reprise de stock.
--   * echange_reglement : règlement en argent du solde (E2), reçu du confrère ou versé au confrère ; le règlement en produits est un
--                         échange en sens inverse. Ajout seul.
--   * parametre_echange : réglages du titulaire : psychotropes et stupéfiants échangeables (E3, NON par défaut), valeur proposée par
--                         défaut, grossiste technique.
--   * Types ajoutés : mouvement_stock « echange_donne » (−) et « echange_recu » (+) ; registre des psychotropes « echange_donne »
--     (sortie) et « echange_recu » (entrée) ; boîte « cedee » et événement « echange ».
--   * Droit « stock.echanger » (E4) : titulaire et pharmacien assistant au départ.
--   Tables locales, jamais envoyées au serveur central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/222_echanges_entre_officines_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 221.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.patient_refus_reception_locale') IS NULL OR to_regclass('public.vente_duree') IS NULL
       OR to_regclass('public.sync_table') IS NULL OR to_regclass('public.commune') IS NULL THEN
        RAISE EXCEPTION 'Passer 221_qarib_refus_retenu_motif.sql avant 222. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Types de mouvement, de registre et de boîte (listes refaites seulement si la valeur du script manque)
-- ---------------------------------------------------------------------
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'mouvement_stock_type_check' AND pg_get_constraintdef(oid) LIKE '%''echange_recu''%') THEN
        ALTER TABLE mouvement_stock DROP CONSTRAINT IF EXISTS mouvement_stock_type_check;
        ALTER TABLE mouvement_stock ADD CONSTRAINT mouvement_stock_type_check CHECK (type = ANY (ARRAY['entree', 'vente', 'retour_client',
            'retour_fournisseur', 'perime', 'casse', 'ajustement_inventaire', 'destruction', 'echantillon', 'manquant_reception',
            'echange_donne', 'echange_recu']));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'registre_psychotrope_type_mouvement_check' AND pg_get_constraintdef(oid) LIKE '%''echange_recu''%') THEN
        ALTER TABLE registre_psychotrope DROP CONSTRAINT IF EXISTS registre_psychotrope_type_mouvement_check;
        ALTER TABLE registre_psychotrope ADD CONSTRAINT registre_psychotrope_type_mouvement_check CHECK (type_mouvement IN (
            'ouverture', 'entree', 'retour_client', 'retour_refuse', 'ecart_plus', 'echange_recu',                  -- entrées
            'sortie', 'retour_fournisseur', 'destruction', 'casse', 'ecart_moins', 'echange_donne'));               -- sorties
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_statut_check' AND pg_get_constraintdef(oid) LIKE '%''cedee''%') THEN
        ALTER TABLE boite DROP CONSTRAINT IF EXISTS boite_statut_check;
        ALTER TABLE boite ADD CONSTRAINT boite_statut_check CHECK (statut = ANY (ARRAY['en_stock', 'vendue', 'retournee_fournisseur', 'detruite',
            'retour_client', 'donnee', 'manquante', 'cedee']));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_evenement_type_check' AND pg_get_constraintdef(oid) LIKE '%''echange''%') THEN
        ALTER TABLE boite_evenement DROP CONSTRAINT IF EXISTS boite_evenement_type_check;
        ALTER TABLE boite_evenement ADD CONSTRAINT boite_evenement_type_check CHECK (type = ANY (ARRAY['reception', 'vente', 'retour_client',
            'retour_fournisseur', 'destruction', 'blocage', 'correction', 'inventaire', 'echantillon', 'manquant_reception', 'echange']));
    END IF;
END $garde$;

-- Registre des psychotropes : un échange est une entrée ou une sortie (décret 19-379, art. 29 : décharge, nature et quantité)
CREATE OR REPLACE FUNCTION inscrire_mouvement_registre() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
    v_type  text;
    v_solde int;
BEGIN
    IF NEW.type = 'vente' OR NEW.quantite = 0 OR NOT coalesce(est_sous_registre(NEW.lot_id), false) THEN
        RETURN NEW;
    END IF;
    IF NEW.utilisateur_id IS NULL THEN
        RAISE EXCEPTION 'Mouvement d''un produit sous registre sans employé : inscription au registre impossible';
    END IF;
    v_type := CASE NEW.type
        WHEN 'entree'                THEN 'entree'
        WHEN 'retour_client'         THEN 'retour_client'
        WHEN 'retour_fournisseur'    THEN CASE WHEN NEW.quantite < 0 THEN 'retour_fournisseur' ELSE 'retour_refuse' END
        WHEN 'perime'                THEN 'destruction'
        WHEN 'destruction'           THEN 'destruction'
        WHEN 'casse'                 THEN 'casse'
        WHEN 'ajustement_inventaire' THEN CASE WHEN NEW.quantite < 0 THEN 'ecart_moins' ELSE 'ecart_plus' END
        WHEN 'manquant_reception'    THEN 'ecart_moins'
        WHEN 'echange_donne'         THEN 'echange_donne'
        WHEN 'echange_recu'          THEN 'echange_recu'
    END;
    IF v_type IS NULL THEN
        RAISE EXCEPTION 'Type de mouvement % non prévu au registre des psychotropes', NEW.type;
    END IF;
    SELECT greatest(quantite_disponible, 0) INTO v_solde FROM lot WHERE id = NEW.lot_id;
    INSERT INTO registre_psychotrope (lot_id, mouvement_id, type_mouvement, quantite, solde_apres, utilisateur_id, reference, cree_le)
    VALUES (NEW.lot_id, NEW.id, v_type, abs(NEW.quantite), coalesce(v_solde, 0), NEW.utilisateur_id, NEW.reference, NEW.cree_le);
    RETURN NEW;
END $$;

-- Lecture du registre : l'échange reçu est une entrée (mêmes colonnes que la vue du script 024, seul le signe change)
CREATE OR REPLACE VIEW v_registre_psychotrope AS
WITH base AS (
    SELECT r.id, r.lot_id, r.ligne_vente_id, r.type_mouvement, r.quantite, r.solde_apres, r.patient_id, r.medecin_id, r.ordonnance_id,
           r.utilisateur_id, r.cree_le, r.mouvement_id, r.reference, r.porteur_nom, r.porteur_adresse, r.porteur_piece, r.numero_ordre, l.produit_id, l.numero_lot,
           CASE WHEN r.type_mouvement IN ('ouverture', 'entree', 'retour_client', 'retour_refuse', 'ecart_plus', 'echange_recu')
                THEN r.quantite ELSE -r.quantite END AS signe,
           min(r.numero_ordre) FILTER (WHERE r.type_mouvement = 'ouverture') OVER (PARTITION BY l.produit_id) AS ouverture_id
    FROM registre_psychotrope r JOIN lot l ON l.id = r.lot_id
)
SELECT b.numero_ordre AS numero, b.cree_le, b.produit_id,
       p.nom_commercial AS produit, p.classe,
       b.lot_id, b.numero_lot, b.type_mouvement,
       CASE WHEN b.signe > 0 THEN b.quantite END AS entree,
       CASE WHEN b.signe < 0 THEN b.quantite END AS sortie,
       CASE WHEN b.numero_ordre >= coalesce(b.ouverture_id, 0)
            THEN sum(CASE WHEN b.numero_ordre >= coalesce(b.ouverture_id, 0) THEN b.signe ELSE 0 END)
                 OVER (PARTITION BY b.produit_id ORDER BY b.numero_ordre) END::int AS solde_produit,
       b.solde_apres AS solde_lot,
       b.patient_id, trim(concat_ws(' ', pa.nom, pa.prenom)) AS patient,
       m.nom AS medecin, o.numero AS ordonnance, o.date_prescription,
       f.raison_sociale AS fournisseur,
       coalesce(v.numero, b.reference) AS reference,
       b.porteur_nom, b.porteur_adresse, b.porteur_piece,
       u.nom_complet AS employe
FROM base b
JOIN produit p ON p.id = b.produit_id
JOIN utilisateur u ON u.id = b.utilisateur_id
LEFT JOIN patient pa ON pa.id = b.patient_id
LEFT JOIN medecin m ON m.id = b.medecin_id
LEFT JOIN ordonnance o ON o.id = b.ordonnance_id
LEFT JOIN ligne_vente lv ON lv.id = b.ligne_vente_id
LEFT JOIN vente v ON v.id = lv.vente_id
LEFT JOIN mouvement_stock ms ON ms.id = b.mouvement_id
LEFT JOIN reception rc ON rc.id = ms.reception_id
LEFT JOIN fournisseur f ON f.id = rc.fournisseur_id;

-- ---------------------------------------------------------------------
-- 2. Confrères (pharmacies partenaires, équipées de Tracodex ou non)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS confrere (
    id               bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    nom              text        NOT NULL,
    pharmacien       text,
    adresse          text,
    wilaya_code      text        REFERENCES wilaya (code),
    commune_id       integer     REFERENCES commune (id),
    telephone        text,
    email            text,
    equipe_tracodex  boolean     NOT NULL DEFAULT false,
    note             text,
    actif            boolean     NOT NULL DEFAULT true,
    cree_le          timestamptz NOT NULL DEFAULT now(),
    cree_par         bigint      NOT NULL REFERENCES utilisateur (id),
    modifie_le       timestamptz,
    modifie_par      bigint      REFERENCES utilisateur (id),
    CONSTRAINT ck_confrere_textes CHECK (
        length(btrim(nom)) BETWEEN 2 AND 120
        AND (pharmacien IS NULL OR length(pharmacien) <= 120)
        AND (adresse IS NULL OR length(adresse) <= 300)
        AND (telephone IS NULL OR length(telephone) <= 30)
        AND (email IS NULL OR length(email) <= 200)
        AND (note IS NULL OR length(note) <= 500))
);
COMMENT ON TABLE confrere IS 'Pharmacie partenaire des échanges (script 222) ; équipée de Tracodex ou non ; jamais supprimée, désactivée';
-- Deux fiches du même nom dans la même wilaya : refusées (doublon)
CREATE UNIQUE INDEX IF NOT EXISTS ux_confrere_nom_wilaya ON confrere (lower(btrim(nom)), coalesce(wilaya_code, ''));

-- ---------------------------------------------------------------------
-- 3. Réglages du titulaire et grossiste technique
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS parametre_echange (
    id                      integer     PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    psychotropes_autorises  boolean     NOT NULL DEFAULT false,
    valorisation_defaut     text        NOT NULL DEFAULT 'achat' CHECK (valorisation_defaut IN ('achat', 'public', 'libre')),
    fournisseur_id          bigint      REFERENCES fournisseur (id),
    modifie_le              timestamptz,
    modifie_par             bigint      REFERENCES utilisateur (id)
);
COMMENT ON TABLE parametre_echange IS 'Échanges entre officines (script 222) : psychotropes échangeables (décision du titulaire, non par défaut), valeur proposée, grossiste technique des lots reçus';
INSERT INTO parametre_echange (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

-- Grossiste technique des lots reçus d'un confrère (comme « Reprise de stock (ancien logiciel) ») : inactif, jamais proposé aux commandes
DO $fournisseur$
DECLARE v_id bigint;
BEGIN
    IF (SELECT fournisseur_id FROM parametre_echange WHERE id = 1) IS NULL THEN
        SELECT id INTO v_id FROM fournisseur WHERE raison_sociale = 'Échanges entre officines' ORDER BY id LIMIT 1;
        IF v_id IS NULL THEN
            INSERT INTO fournisseur (raison_sociale, actif) VALUES ('Échanges entre officines', false) RETURNING id INTO v_id;
        END IF;
        UPDATE parametre_echange SET fournisseur_id = v_id WHERE id = 1;
    END IF;
END $fournisseur$;

-- ---------------------------------------------------------------------
-- 4. Échanges, lignes, règlements (ajout seul)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS echange_officine (
    id                      bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    numero                  text        NOT NULL UNIQUE,
    confrere_id             bigint      NOT NULL REFERENCES confrere (id),
    sens                    text        NOT NULL CHECK (sens IN ('donne', 'recu')),
    valorisation            text        NOT NULL CHECK (valorisation IN ('achat', 'public', 'libre')),
    commentaire             text        CHECK (commentaire IS NULL OR length(commentaire) <= 300),
    reception_id            bigint      REFERENCES reception (id),
    sous_registre           boolean     NOT NULL DEFAULT false,
    notifie_commission_le   date,
    notifie_par             bigint      REFERENCES utilisateur (id),
    utilisateur_id          bigint      NOT NULL REFERENCES utilisateur (id),
    cree_le                 timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_echange_reception CHECK ((sens = 'recu') = (reception_id IS NOT NULL)),
    CONSTRAINT ck_echange_notification CHECK ((notifie_commission_le IS NULL) = (notifie_par IS NULL))
);
COMMENT ON TABLE echange_officine IS 'Échange de produits avec un confrère (script 222) : ajout seul, corrigé par un échange en sens inverse';
CREATE INDEX IF NOT EXISTS ix_echange_confrere_date ON echange_officine (confrere_id, cree_le);
CREATE INDEX IF NOT EXISTS ix_echange_date ON echange_officine (cree_le);

CREATE TABLE IF NOT EXISTS echange_ligne (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    echange_id      bigint        NOT NULL REFERENCES echange_officine (id),
    lot_id          bigint        NOT NULL REFERENCES lot (id),
    quantite        integer       NOT NULL CHECK (quantite BETWEEN 1 AND 100000),
    prix_unitaire   numeric(12,2) NOT NULL CHECK (prix_unitaire >= 0 AND prix_unitaire <= 10000000),
    mouvement_id    bigint        UNIQUE REFERENCES mouvement_stock (id)
);
CREATE INDEX IF NOT EXISTS ix_echange_ligne_echange ON echange_ligne (echange_id);
CREATE INDEX IF NOT EXISTS ix_echange_ligne_lot ON echange_ligne (lot_id);

CREATE TABLE IF NOT EXISTS echange_reglement (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    confrere_id     bigint        NOT NULL REFERENCES confrere (id),
    sens            text          NOT NULL CHECK (sens IN ('recu', 'verse')),
    mode            text          NOT NULL CHECK (mode IN ('especes', 'cheque', 'virement', 'autre')),
    montant         numeric(12,2) NOT NULL CHECK (montant > 0 AND montant <= 100000000),
    reference       text          CHECK (reference IS NULL OR length(reference) <= 100),
    commentaire     text          CHECK (commentaire IS NULL OR length(commentaire) <= 300),
    utilisateur_id  bigint        NOT NULL REFERENCES utilisateur (id),
    cree_le         timestamptz   NOT NULL DEFAULT now()
);
COMMENT ON TABLE echange_reglement IS 'Règlement en argent du solde d''un confrère (script 222) : « recu » du confrère ou « verse » au confrère ; ajout seul';
CREATE INDEX IF NOT EXISTS ix_echange_reglement_confrere ON echange_reglement (confrere_id, cree_le);

-- Numéro ECH-AAAA-NNNNN sans trou par année (sous verrou)
CREATE OR REPLACE FUNCTION numeroter_echange() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE v_annee text := to_char(NEW.cree_le, 'YYYY');
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('echange_officine_numero'));
    SELECT 'ECH-' || v_annee || '-' || lpad((coalesce(max(substr(numero, 10)::int), 0) + 1)::text, 5, '0')
      INTO NEW.numero FROM echange_officine WHERE numero LIKE 'ECH-' || v_annee || '-%';
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_echange_numero ON echange_officine;
CREATE TRIGGER trg_echange_numero BEFORE INSERT ON echange_officine FOR EACH ROW EXECUTE FUNCTION numeroter_echange();

-- Ajout seul : seule la notification à la commission de wilaya se renseigne, une fois ; jamais de suppression
CREATE OR REPLACE FUNCTION proteger_echange() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    a jsonb;
    n jsonb;
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'Échanges entre officines : % ne se supprime pas (corriger par un échange en sens inverse)', TG_TABLE_NAME;
    END IF;
    -- Lecture par jsonb : les colonnes diffèrent d'une table à l'autre
    a := to_jsonb(OLD);
    n := to_jsonb(NEW);
    IF TG_TABLE_NAME = 'echange_officine'
       AND a ->> 'notifie_commission_le' IS NULL AND n ->> 'notifie_commission_le' IS NOT NULL
       AND (n - ARRAY['notifie_commission_le', 'notifie_par']) = (a - ARRAY['notifie_commission_le', 'notifie_par']) THEN
        RETURN NEW;
    END IF;
    IF TG_TABLE_NAME = 'echange_ligne' AND a ->> 'mouvement_id' IS NULL AND n ->> 'mouvement_id' IS NOT NULL
       AND (n - 'mouvement_id') = (a - 'mouvement_id') THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'Échanges entre officines : % ne se modifie pas (corriger par un échange en sens inverse)', TG_TABLE_NAME;
END $$;
DROP TRIGGER IF EXISTS trg_echange_protege ON echange_officine;
CREATE TRIGGER trg_echange_protege BEFORE UPDATE OR DELETE ON echange_officine FOR EACH ROW EXECUTE FUNCTION proteger_echange();
DROP TRIGGER IF EXISTS trg_echange_ligne_protege ON echange_ligne;
CREATE TRIGGER trg_echange_ligne_protege BEFORE UPDATE OR DELETE ON echange_ligne FOR EACH ROW EXECUTE FUNCTION proteger_echange();
DROP TRIGGER IF EXISTS trg_echange_reglement_protege ON echange_reglement;
CREATE TRIGGER trg_echange_reglement_protege BEFORE UPDATE OR DELETE ON echange_reglement FOR EACH ROW EXECUTE FUNCTION proteger_echange();

-- Solde par confrère jusqu'à une date (exclue) : positif = le confrère nous doit ; négatif = nous lui devons
CREATE OR REPLACE FUNCTION echange_solde(p_confrere bigint, p_avant timestamptz) RETURNS numeric
LANGUAGE sql STABLE SET search_path = public, pg_temp AS $$
    SELECT coalesce((SELECT sum(CASE WHEN e.sens = 'donne' THEN 1 ELSE -1 END * l.quantite * l.prix_unitaire)
                     FROM echange_officine e JOIN echange_ligne l ON l.echange_id = e.id
                     WHERE e.confrere_id = p_confrere AND e.cree_le < p_avant), 0)
         - coalesce((SELECT sum(CASE WHEN r.sens = 'recu' THEN 1 ELSE -1 END * r.montant)
                     FROM echange_reglement r WHERE r.confrere_id = p_confrere AND r.cree_le < p_avant), 0)
$$;

-- ---------------------------------------------------------------------
-- 5. Droit « stock.echanger » (titulaire et pharmacien assistant au départ, créé une seule fois)
-- ---------------------------------------------------------------------
DO $droit$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM permission WHERE code = 'stock.echanger') THEN
        INSERT INTO permission (code, module, libelle, sensible)
        VALUES ('stock.echanger', 'Stock', 'Donner ou recevoir des produits d''un confrère (échanges entre officines) et régler le solde', true)
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'stock.echanger' FROM role r WHERE r.code IN ('titulaire', 'assistant')
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
    -- Le titulaire l'a toujours (cas d'un retour arrière qui a gardé le droit parce que le journal le cite)
    IF NOT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id
                   WHERE r.code = 'titulaire' AND rp.permission_code = 'stock.echanger') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'stock.echanger' FROM role r WHERE r.code = 'titulaire' ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
END $droit$;

-- ---------------------------------------------------------------------
-- 6. Synchronisation : tables locales, jamais envoyées au central
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('confrere', 'jamais', '{}', '{}', false, 'Échanges entre officines : fiches des confrères, script 222'),
    ('parametre_echange', 'jamais', '{}', '{}', false, 'Échanges entre officines : réglages du titulaire, script 222'),
    ('echange_officine', 'jamais', '{}', '{}', false, 'Échanges entre officines : échanges, script 222'),
    ('echange_ligne', 'jamais', '{}', '{}', false, 'Échanges entre officines : lignes des échanges, script 222'),
    ('echange_reglement', 'jamais', '{}', '{}', false, 'Échanges entre officines : règlements du solde, script 222')
ON CONFLICT (nom_table) DO NOTHING;
