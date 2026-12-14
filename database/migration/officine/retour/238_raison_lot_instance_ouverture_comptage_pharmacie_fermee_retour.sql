-- =====================================================================
-- Retour du script 238 : retire la raison du lot à la prise en instance, l'ouverture des lots d'inventaire (le déclencheur des mouvements
-- pendant le comptage reprend sa forme du script 234), le contrôle « pharmacie fermée » dans la transaction des écritures de stock, la
-- fiche en conflit d'une mise en relation et le nombre de mouvements gelés de la reprise. Refusé si une raison de lot a été enregistrée
-- sur une instance (la retirer effacerait une trace) ; restaurer plutôt la sauvegarde prise avant le 238. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'vente_instance_ligne' AND column_name = 'raison_lot') THEN
        IF EXISTS (SELECT 1 FROM vente_instance_ligne WHERE raison_lot IS NOT NULL) THEN
            RAISE EXCEPTION 'Retour 238 refusé : des raisons de lot sont enregistrées sur des instances. Rien n''a été modifié.';
        END IF;
    END IF;
END $verif$;

-- E. Mouvements gelés de la reprise
ALTER TABLE legere_reprise DROP CONSTRAINT IF EXISTS ck_legere_reprise_geles;
ALTER TABLE legere_reprise DROP COLUMN IF EXISTS geles;

-- D. Fiche en conflit
DROP INDEX IF EXISTS idx_confrere_relation_conflit;
ALTER TABLE confrere DROP CONSTRAINT IF EXISTS ck_confrere_relation_conflit;
ALTER TABLE confrere DROP CONSTRAINT IF EXISTS fk_confrere_relation_conflit;
ALTER TABLE confrere DROP COLUMN IF EXISTS relation_conflit_id;

-- C. Contrôle « pharmacie fermée » en base (le contrôle de l'application reste)
DROP TRIGGER IF EXISTS trg_mouvement_pharmacie_fermee ON mouvement_stock;
DROP FUNCTION IF EXISTS refuser_mouvement_pharmacie_fermee();

-- B. Déclencheur du script 234 rétabli, puis table des ouvertures retirée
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
DELETE FROM sync_table WHERE nom_table = 'ligne_inventaire_ouverture';
DROP TABLE IF EXISTS ligne_inventaire_ouverture;

-- A. Raison du lot à la prise en instance
ALTER TABLE vente_instance_ligne DROP CONSTRAINT IF EXISTS ck_vente_instance_ligne_raison_lot;
ALTER TABLE vente_instance_ligne DROP COLUMN IF EXISTS raison_lot;
