-- =====================================================================
-- 234 -- Boîtes identifiées dans une instance d'ordonnance ; mouvements de stock pendant le comptage d'un inventaire
--   (décisions du titulaire du 2026-12-11)
--   A. Instance d'ordonnance (script 229), « garder les boîtes » : les boîtes scannées à la prise (Data Matrix ou étiquette de la
--      pharmacie) sont enregistrées avec la ligne d'instance et sortent du stock comme boîtes (statut « en_instance ») ; à la reprise elles
--      sont rattachées à la ligne de vente (statut « vendue ») ; rendu intact ou annulation : de nouveau « en_stock » ; perte : « perdue ».
--      * vente_instance_boite : boîtes de chaque ligne d'instance (ajout seul, garde l'historique).
--      * boite.statut : + « en_instance », « perdue » ; boite_evenement.type : + « instance ».
--   B. Inventaire en cours (complet « pharmacie ouverte » ou tournant) : tout mouvement de stock d'un lot dont la ligne est en cours de
--      comptage (premier compte ou scan déjà fait, inventaire en cours) est noté sur la ligne : quantité nette par transaction (une
--      reprise d'instance, boîtes remises puis vendues dans la même transaction, s'annule), heure, types, boîtes identifiées. L'employé
--      dit à l'enregistrement du compte s'il les avait comptées (oui, non, en partie) ; la réponse corrige le calcul de l'écart.
--      * ligne_inventaire_mouvement ; déclencheur trg_mouvement_pendant_comptage sur mouvement_stock (sauf ajustement d'inventaire).
--   Tables locales, jamais envoyées au central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/234_boites_instance_mouvements_inventaire_retour.sql. Idempotent et rejouable sur une base plus récente.
--   A exécuter après 233.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.delivrance_ancienne_ordonnance') IS NULL OR to_regclass('public.vente_instance_ligne') IS NULL
       OR to_regclass('public.ligne_inventaire_compte') IS NULL OR to_regclass('public.sync_table') IS NULL THEN
        RAISE EXCEPTION 'Passer 233_delivrance_ancienne_ordonnance.sql avant 234. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Statuts de boîte et type d'événement (listes refaites seulement si la valeur du script manque)
-- ---------------------------------------------------------------------
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_statut_check' AND pg_get_constraintdef(oid) LIKE '%''en_instance''%') THEN
        ALTER TABLE boite DROP CONSTRAINT IF EXISTS boite_statut_check;
        ALTER TABLE boite ADD CONSTRAINT boite_statut_check CHECK (statut = ANY (ARRAY['en_stock', 'vendue', 'retournee_fournisseur', 'detruite',
            'retour_client', 'donnee', 'manquante', 'cedee', 'en_instance', 'perdue']));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_evenement_type_check' AND pg_get_constraintdef(oid) LIKE '%''instance''%') THEN
        ALTER TABLE boite_evenement DROP CONSTRAINT IF EXISTS boite_evenement_type_check;
        ALTER TABLE boite_evenement ADD CONSTRAINT boite_evenement_type_check CHECK (type = ANY (ARRAY['reception', 'vente', 'retour_client',
            'retour_fournisseur', 'destruction', 'blocage', 'correction', 'inventaire', 'echantillon', 'manquant_reception', 'echange', 'instance']));
    END IF;
END $garde$;

-- ---------------------------------------------------------------------
-- 2. Boîtes d'une ligne d'instance
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS vente_instance_boite (
    ligne_id    bigint NOT NULL REFERENCES vente_instance_ligne (id),
    boite_id    bigint NOT NULL REFERENCES boite (id),
    PRIMARY KEY (ligne_id, boite_id)
);
COMMENT ON TABLE vente_instance_boite IS 'Boîtes identifiées prises en instance d''ordonnance (script 234) : statut « en_instance » jusqu''à la reprise (vendue), au rendu (en stock) ou à la perte (perdue)';
CREATE INDEX IF NOT EXISTS idx_vente_instance_boite_boite ON vente_instance_boite (boite_id);

-- ---------------------------------------------------------------------
-- 3. Mouvements de stock pendant le comptage d'une ligne d'inventaire
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS ligne_inventaire_mouvement (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    ligne_id        bigint NOT NULL REFERENCES ligne_inventaire (id) ON DELETE CASCADE,
    transaction_id  bigint NOT NULL,
    le              timestamptz NOT NULL DEFAULT clock_timestamp(),
    quantite        integer NOT NULL,
    types           text[] NOT NULL,
    mouvements      bigint[] NOT NULL,
    boites          bigint[] NOT NULL DEFAULT '{}',
    reponse         text CHECK (reponse IN ('comptees', 'non_comptees', 'en_partie')),
    comptees        integer CHECK (comptees >= 0),
    automatique     boolean NOT NULL DEFAULT false,
    repondu_par     bigint REFERENCES utilisateur (id),
    repondu_le      timestamptz,
    CONSTRAINT ck_ligne_inventaire_mouvement_reponse CHECK ((reponse IS NULL) = (comptees IS NULL) AND (reponse IS NULL) = (repondu_le IS NULL))
);
COMMENT ON TABLE ligne_inventaire_mouvement IS 'Mouvements de stock d''un lot pendant son comptage (script 234) : quantité nette par transaction (négatif : sortie), réponse de l''employé (boîtes comptées ou non) qui corrige l''écart';
CREATE UNIQUE INDEX IF NOT EXISTS uq_ligne_inventaire_mouvement_transaction ON ligne_inventaire_mouvement (ligne_id, transaction_id);
-- Heure réelle du mouvement (clock_timestamp, pas le début de la transaction) : comparée à l'heure réelle du compte (relecture du 2026-12-11)
ALTER TABLE ligne_inventaire_mouvement ALTER COLUMN le SET DEFAULT clock_timestamp();

CREATE OR REPLACE FUNCTION noter_mouvement_pendant_comptage() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    v_ligne  bigint;
    v_boites bigint[];
    v_id     bigint;
    v_q      integer;
BEGIN
    IF NEW.type = 'ajustement_inventaire' OR NEW.quantite = 0 THEN
        RETURN NULL;
    END IF;
    -- Lot verrouillé (même verrou que la mise à jour de son stock) avant de lire la ligne et l'heure : un comptage qui relit le stock
    -- (lot FOR SHARE) passe soit avant ce mouvement (heure du mouvement après le compte : déjà hors du stock relu, pas de question),
    -- soit après sa validation (stock relu sans ces boîtes, heure avant le compte : question). Jamais compté deux fois (relecture du 2026-12-11).
    PERFORM 1 FROM lot WHERE id = NEW.lot_id FOR NO KEY UPDATE;
    -- Ligne du lot en cours de comptage : inventaire en cours, premier compte ou scan déjà fait (un lot n'est que dans un inventaire en cours)
    SELECT li.id INTO v_ligne
    FROM ligne_inventaire li JOIN inventaire i ON i.id = li.inventaire_id
    WHERE li.lot_id = NEW.lot_id AND i.statut = 'en_cours' AND li.compte IS NOT NULL
    ORDER BY li.id LIMIT 1;
    IF v_ligne IS NULL THEN
        RETURN NULL;
    END IF;
    -- Boîtes identifiées du lot touchées par la même transaction (vente, instance, retour, échange…), hors scans d'inventaire
    SELECT coalesce(array_agg(DISTINCT e.boite_id), '{}') INTO v_boites
    FROM boite_evenement e JOIN boite b ON b.id = e.boite_id
    WHERE b.lot_id = NEW.lot_id AND e.cree_le = now() AND e.type <> 'inventaire';
    INSERT INTO ligne_inventaire_mouvement AS m (ligne_id, transaction_id, le, quantite, types, mouvements, boites)
    VALUES (v_ligne, txid_current(), clock_timestamp(), NEW.quantite, ARRAY[NEW.type], ARRAY[NEW.id], v_boites)
    ON CONFLICT (ligne_id, transaction_id) DO UPDATE
        SET quantite = m.quantite + EXCLUDED.quantite,
            types = (SELECT array_agg(DISTINCT t ORDER BY t) FROM unnest(m.types || EXCLUDED.types) t),
            mouvements = m.mouvements || EXCLUDED.mouvements,
            boites = (SELECT coalesce(array_agg(DISTINCT x ORDER BY x), '{}') FROM unnest(m.boites || EXCLUDED.boites) x)
    RETURNING id, quantite INTO v_id, v_q;
    -- Mouvements de la même transaction qui s'annulent (reprise d'une instance : boîtes remises puis vendues ; boîtes rendues puis
    -- détruites) : jamais revenues en rayon, rien à demander
    IF v_q = 0 THEN
        DELETE FROM ligne_inventaire_mouvement WHERE id = v_id;
    END IF;
    RETURN NULL;
END $$;
DROP TRIGGER IF EXISTS trg_mouvement_pendant_comptage ON mouvement_stock;
CREATE TRIGGER trg_mouvement_pendant_comptage AFTER INSERT ON mouvement_stock
    FOR EACH ROW EXECUTE FUNCTION noter_mouvement_pendant_comptage();

-- ---------------------------------------------------------------------
-- 4. Synchronisation : tables locales, jamais envoyées au central
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('vente_instance_boite', 'jamais', '{ligne_id,boite_id}', '{}', '{}', false, 'Instance d''ordonnance : boîtes identifiées prises en instance, script 234'),
    ('ligne_inventaire_mouvement', 'jamais', '{id}', '{}', '{}', false, 'Inventaire : mouvements de stock pendant le comptage d''une ligne, script 234')
ON CONFLICT (nom_table) DO NOTHING;
