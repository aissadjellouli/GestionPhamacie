-- =====================================================================
-- 238 -- Petit lot du 2026-12-12 (recommandations des lots 3 à 5, point 4 de la relecture, H2-1 et H2-6 validés par le titulaire)
--   A. Prise en instance d'ordonnance (script 229) : raison du lot servi quand un lot plus ancien est en stock, comme à la vente
--      (vente_instance_ligne.raison_lot : peremption vérifiée, introuvable, abimee, demande_client).
--   B. Inventaire, saisie à la main : le produit « ouvert » par un employé (saisie touchée sur le poste ou le téléphone) est noté
--      (ligne_inventaire_ouverture) ; les mouvements de stock de ses lots sont notés dès cette ouverture, plus seulement au premier compte
--      enregistré (déclencheur trg_mouvement_pendant_comptage du script 234 redéfini).
--   C. Inventaire complet « pharmacie fermée » : contrôle DANS la transaction de chaque écriture de stock (déclencheur
--      trg_mouvement_pharmacie_fermee, avant l'ajout d'un mouvement de stock) : la campagne en cours et fermée est relue FOR SHARE ;
--      seul l'ajustement d'un lot compté dans cette campagne passe. Le lancement de la campagne verrouille la table des campagnes
--      (CampagnesInventaireSql) : une écriture de stock commencée avant le lancement se termine d'abord, une écriture commencée après
--      voit la campagne. Erreur P0001 « Inventaire complet en cours, pharmacie fermée : … ».
--   D. Fiche confrère (script 235) : relation_conflit_id, autre fiche déjà reliée à la même officine légère quand une mise en relation
--      acceptée n'a pas pu être appliquée (message clair sur la fiche).
--   E. Reprise de la version légère (script 237) : legere_reprise.geles, nombre de mouvements « à confirmer » ou « contestés » gelés hors
--      du solde d'ouverture, lu au central (script central 129) et affiché avant la reprise.
--   Tables locales, jamais envoyées au central (sync_table « jamais »). Aucune donnée existante modifiée ni supprimée.
--   Retour : retour/238_raison_lot_instance_ouverture_comptage_pharmacie_fermee_retour.sql. Idempotent et rejouable sur une base plus
--   récente. A exécuter après 237.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.legere_reprise') IS NULL OR to_regclass('public.ligne_inventaire_mouvement') IS NULL
       OR to_regclass('public.vente_instance_ligne') IS NULL OR to_regclass('public.campagne_inventaire') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'confrere' AND column_name = 'relation_legere') THEN
        RAISE EXCEPTION 'Passer 237_reprise_officine_legere.sql (et 229, 234, 235) avant 238. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- A. Raison du lot servi à la prise en instance
-- ---------------------------------------------------------------------
ALTER TABLE vente_instance_ligne ADD COLUMN IF NOT EXISTS raison_lot text;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_vente_instance_ligne_raison_lot' AND conrelid = 'vente_instance_ligne'::regclass) THEN
        ALTER TABLE vente_instance_ligne ADD CONSTRAINT ck_vente_instance_ligne_raison_lot
            CHECK (raison_lot IS NULL OR raison_lot IN ('peremption', 'introuvable', 'abimee', 'demande_client'));
    END IF;
END $garde$;
COMMENT ON COLUMN vente_instance_ligne.raison_lot IS 'Script 238 : lot plus récent pris en instance alors qu''un lot plus ancien est en stock : peremption (vérifiée), introuvable, abimee, demande_client';

-- ---------------------------------------------------------------------
-- B. Produit ouvert à l'inventaire (saisie à la main) et mouvements notés dès l'ouverture
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS ligne_inventaire_ouverture (
    ligne_id        bigint      NOT NULL REFERENCES ligne_inventaire (id) ON DELETE CASCADE,
    utilisateur_id  bigint      NOT NULL REFERENCES utilisateur (id),
    ouvert_le       timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (ligne_id, utilisateur_id)
);
COMMENT ON TABLE ligne_inventaire_ouverture IS 'Script 238 : lot d''inventaire ouvert par un employé (saisie touchée) ; les mouvements de stock du lot sont notés dès la première ouverture';
CREATE INDEX IF NOT EXISTS idx_ligne_inventaire_ouverture_utilisateur ON ligne_inventaire_ouverture (utilisateur_id);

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
    -- Ligne du lot en cours de comptage : inventaire en cours, produit ouvert (script 238), premier compte ou scan déjà fait
    SELECT li.id INTO v_ligne
    FROM ligne_inventaire li JOIN inventaire i ON i.id = li.inventaire_id
    WHERE li.lot_id = NEW.lot_id AND i.statut = 'en_cours'
      AND (li.compte IS NOT NULL OR EXISTS (SELECT 1 FROM ligne_inventaire_ouverture o WHERE o.ligne_id = li.id))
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
-- C. Pharmacie fermée : contrôle dans la transaction de chaque écriture de stock
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION refuser_mouvement_pharmacie_fermee() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    v_campagne bigint;
BEGIN
    -- Campagne en cours et fermée relue FOR SHARE (le verrou de table pris par cette lecture attend un lancement en cours ; la ligne de
    -- la campagne ne peut plus changer d'état avant la fin de cette écriture)
    SELECT c.id INTO v_campagne FROM campagne_inventaire c WHERE c.statut = 'en_cours' AND c.mode = 'fermee' FOR SHARE;
    IF v_campagne IS NULL THEN
        RETURN NEW;
    END IF;
    -- Seul le comptage de la campagne ajuste le stock : ajustement d'un lot compté dans un rayon de cette campagne
    IF NEW.type = 'ajustement_inventaire' AND EXISTS (
        SELECT 1 FROM ligne_inventaire li JOIN inventaire i ON i.id = li.inventaire_id
        WHERE li.lot_id = NEW.lot_id AND i.campagne_id = v_campagne) THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'Inventaire complet en cours, pharmacie fermée : les mouvements de stock reprennent à la clôture de l''inventaire.'
        USING ERRCODE = 'P0001';
END $$;
DROP TRIGGER IF EXISTS trg_mouvement_pharmacie_fermee ON mouvement_stock;
CREATE TRIGGER trg_mouvement_pharmacie_fermee BEFORE INSERT ON mouvement_stock
    FOR EACH ROW EXECUTE FUNCTION refuser_mouvement_pharmacie_fermee();

-- ---------------------------------------------------------------------
-- D. Mise en relation acceptée non appliquée : autre fiche déjà reliée à la même officine légère
-- ---------------------------------------------------------------------
ALTER TABLE confrere ADD COLUMN IF NOT EXISTS relation_conflit_id bigint;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_confrere_relation_conflit' AND conrelid = 'confrere'::regclass) THEN
        ALTER TABLE confrere ADD CONSTRAINT fk_confrere_relation_conflit FOREIGN KEY (relation_conflit_id) REFERENCES confrere (id) ON DELETE SET NULL;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_confrere_relation_conflit' AND conrelid = 'confrere'::regclass) THEN
        ALTER TABLE confrere ADD CONSTRAINT ck_confrere_relation_conflit
            CHECK (relation_conflit_id IS NULL OR (relation_conflit_id <> id AND relation_legere IS NOT NULL AND NOT officine_legere));
    END IF;
END $garde$;
CREATE INDEX IF NOT EXISTS idx_confrere_relation_conflit ON confrere (relation_conflit_id) WHERE relation_conflit_id IS NOT NULL;
COMMENT ON COLUMN confrere.relation_conflit_id IS 'Script 238 : mise en relation acceptée par l''officine légère mais non appliquée, cette autre fiche étant déjà reliée à la même officine';

-- ---------------------------------------------------------------------
-- E. Mouvements gelés de la version légère, affichés avant la reprise
-- ---------------------------------------------------------------------
ALTER TABLE legere_reprise ADD COLUMN IF NOT EXISTS geles integer;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_legere_reprise_geles' AND conrelid = 'legere_reprise'::regclass) THEN
        ALTER TABLE legere_reprise ADD CONSTRAINT ck_legere_reprise_geles CHECK (geles IS NULL OR geles BETWEEN 0 AND 5000);
    END IF;
END $garde$;
COMMENT ON COLUMN legere_reprise.geles IS 'Script 238 : mouvements « à confirmer » ou « contestés » au central, gelés hors du solde d''ouverture (lus au central, script central 129)';

-- ---------------------------------------------------------------------
-- Synchronisation : table locale, jamais envoyée au central
-- ---------------------------------------------------------------------
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('ligne_inventaire_ouverture', 'jamais', '{ligne_id,utilisateur_id}', '{}', '{}', false, 'Inventaire : lot ouvert par un employé (saisie touchée), script 238')
ON CONFLICT (nom_table) DO NOTHING;
