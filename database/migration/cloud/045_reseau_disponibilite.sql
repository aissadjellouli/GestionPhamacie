-- =====================================================================
-- 045 -- Réseau d'officines, socle (lot RS1, décisions du titulaire des 2026-11-28 et 2026-11-29)
--   Résumé du stock de chaque officine, partageable avec les autres officines sans jamais exposer les tables miroir (prix
--   d'achat, fournisseur, lots, ventes) :
--   * cloud_reseau_cle(num_enregistrement, code_barre) : clé produit commune aux officines (n° d'enregistrement national
--     normalisé, sinon code-barres) ; un produit sans l'un ni l'autre n'est pas partagé.
--   * reseau_disponibilite : par officine et par clé, quantité utilisable (lots non bloqués, non périmés, quantité > 0, encore
--     présents dans l'officine, produit actif et vendable), péremption la plus proche, stock minimum (réserve protégée),
--     psychotrope ou produit sensible (exclusions réglées par chaque officine). AUCUN droit pour l'API ni les écrans : seules des
--     fonctions SECURITY DEFINER (lot RS2) la liront, en appliquant cercles, niveau, plafond, réserve et limites.
--   * Recalcul par déclencheurs sur les miroirs lot et produit (clé touchée seulement), à chaque lot reçu et au chargement complet ;
--     remplissage initial pour toutes les officines.
--   Les adhésions (miroir reseau_adhesion) et la localisation (miroir pharmacie) arrivent par le 002 régénéré (script officine 178).
--   Prérequis : 002 régénéré et repassé (tables reseau_adhesion et colonnes de localisation), puis 036 (index des lignes absentes).
-- Idempotent. À passer après 044.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_adhesion') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'pharmacie' AND column_name = 'wilaya_code') THEN
        RAISE EXCEPTION 'Miroirs du réseau absents : régénérer et repasser 002 (script officine 178), puis 036, avant 045.';
    END IF;
END $prerequis$;

-- ---- 1. Clé produit commune ----
CREATE OR REPLACE FUNCTION cloud_reseau_cle(p_num_enregistrement text, p_code_barre text) RETURNS text
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT coalesce('N:' || nullif(upper(regexp_replace(p_num_enregistrement, '[^0-9A-Za-z]', '', 'g')), ''),
                    'C:' || nullif(regexp_replace(p_code_barre, '[^0-9]', '', 'g'), ''))
$$;
COMMENT ON FUNCTION cloud_reseau_cle(text, text) IS 'Clé produit commune aux officines (script 045) : N:<n° d''enregistrement, lettres et chiffres seuls, en majuscules>, sinon C:<code-barres chiffres seuls>, sinon NULL (non partagé).';

-- ---- 2. Résumé partageable ----
CREATE TABLE IF NOT EXISTS reseau_disponibilite (
    officine_id        uuid NOT NULL REFERENCES officine (id),
    cle                text NOT NULL,
    quantite           integer NOT NULL CHECK (quantite > 0),
    peremption_proche  date,
    stock_minimum      integer,
    psychotrope        boolean NOT NULL DEFAULT false,
    sensible           boolean NOT NULL DEFAULT false,
    maj_le             timestamp with time zone NOT NULL DEFAULT now(),
    PRIMARY KEY (officine_id, cle)
);
COMMENT ON TABLE reseau_disponibilite IS 'Réseau d''officines (script 045) : stock utilisable par officine et par clé produit, recalculé à la réception ; aucun droit direct (lecture par fonctions SECURITY DEFINER seulement).';
CREATE INDEX IF NOT EXISTS ix_reseau_disponibilite_cle ON reseau_disponibilite (cle);
-- Aucun accès direct, pour personne d'autre que le propriétaire (RLS active sans politique, sans FORCE : le propriétaire et ses
-- fonctions SECURITY DEFINER lisent et écrivent ; tout autre rôle ne voit rien même avec un droit donné par erreur)
ALTER TABLE reseau_disponibilite ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON reseau_disponibilite FROM PUBLIC;
DO $droits$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE 'REVOKE ALL ON reseau_disponibilite FROM pharma_cloud_api'; END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE 'REVOKE ALL ON reseau_disponibilite FROM pharma_cloud_ecrans'; END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE 'REVOKE ALL ON reseau_disponibilite FROM pharma_cloud_etat'; END IF;
END $droits$;

-- Index de recalcul (miroirs) : produits d'une officine par clé, lots d'un produit
CREATE INDEX IF NOT EXISTS ix_reseau_produit_cle ON produit (officine_id, cloud_reseau_cle(num_enregistrement, code_barre));
CREATE INDEX IF NOT EXISTS ix_reseau_lot_produit ON lot (officine_id, produit_id);

-- ---- 3. Recalcul d'une clé d'une officine ----
-- Lit les miroirs sous l'officine posée (RLS forcée) : refuse une autre officine que celle de la transaction.
CREATE OR REPLACE FUNCTION cloud_reseau_recalculer_cle(p_officine uuid, p_cle text) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF p_cle IS NULL THEN RETURN; END IF;
    IF p_officine IS DISTINCT FROM cloud_officine_courante() THEN
        RAISE EXCEPTION 'Réseau : recalcul demandé pour une autre officine que celle de la transaction' USING ERRCODE = '42501';
    END IF;
    DELETE FROM reseau_disponibilite WHERE officine_id = p_officine AND cle = p_cle;
    INSERT INTO reseau_disponibilite (officine_id, cle, quantite, peremption_proche, stock_minimum, psychotrope, sensible, maj_le)
    SELECT p_officine, p_cle, sum(l.quantite_disponible)::int, min(l.date_peremption), max(p.stock_minimum),
           bool_or(nullif(btrim(p.liste_psychotrope), '') IS NOT NULL), bool_or(coalesce(p.sensible, false)), now()
    FROM produit p
    JOIN lot l ON l.officine_id = p.officine_id AND l.produit_id = p.id
    WHERE p.officine_id = p_officine
      AND cloud_reseau_cle(p.num_enregistrement, p.code_barre) = p_cle
      AND p.sync_absente_le IS NULL AND l.sync_absente_le IS NULL
      AND coalesce(p.actif, true) AND NOT coalesce(p.bloque_vente, false)
      AND NOT coalesce(l.bloque, false)
      AND coalesce(l.quantite_disponible, 0) > 0
      AND (l.date_peremption IS NULL OR l.date_peremption >= current_date)
    HAVING sum(l.quantite_disponible) > 0;
END $$;

-- ---- 4. Déclencheurs sur les miroirs ----
CREATE OR REPLACE FUNCTION cloud_reseau_lot_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_nouvelle text; v_ancienne text;
BEGIN
    IF TG_OP = 'UPDATE' AND (NEW.produit_id, NEW.quantite_disponible, NEW.bloque, NEW.date_peremption, NEW.sync_absente_le)
        IS NOT DISTINCT FROM (OLD.produit_id, OLD.quantite_disponible, OLD.bloque, OLD.date_peremption, OLD.sync_absente_le) THEN
        RETURN NULL;
    END IF;
    IF TG_OP <> 'DELETE' THEN
        SELECT cloud_reseau_cle(p.num_enregistrement, p.code_barre) INTO v_nouvelle FROM produit p WHERE p.officine_id = NEW.officine_id AND p.id = NEW.produit_id;
        PERFORM cloud_reseau_recalculer_cle(NEW.officine_id, v_nouvelle);
    END IF;
    IF TG_OP <> 'INSERT' THEN
        SELECT cloud_reseau_cle(p.num_enregistrement, p.code_barre) INTO v_ancienne FROM produit p WHERE p.officine_id = OLD.officine_id AND p.id = OLD.produit_id;
        IF v_ancienne IS DISTINCT FROM v_nouvelle THEN PERFORM cloud_reseau_recalculer_cle(OLD.officine_id, v_ancienne); END IF;
    END IF;
    RETURN NULL;
END $$;

CREATE OR REPLACE FUNCTION cloud_reseau_produit_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_nouvelle text; v_ancienne text;
BEGIN
    IF TG_OP <> 'DELETE' THEN v_nouvelle := cloud_reseau_cle(NEW.num_enregistrement, NEW.code_barre); END IF;
    IF TG_OP <> 'INSERT' THEN v_ancienne := cloud_reseau_cle(OLD.num_enregistrement, OLD.code_barre); END IF;
    IF TG_OP = 'UPDATE' AND v_nouvelle IS NOT DISTINCT FROM v_ancienne
       AND (NEW.actif, NEW.bloque_vente, NEW.liste_psychotrope, NEW.sensible, NEW.stock_minimum, NEW.sync_absente_le)
           IS NOT DISTINCT FROM (OLD.actif, OLD.bloque_vente, OLD.liste_psychotrope, OLD.sensible, OLD.stock_minimum, OLD.sync_absente_le) THEN
        RETURN NULL;
    END IF;
    IF TG_OP <> 'DELETE' THEN PERFORM cloud_reseau_recalculer_cle(NEW.officine_id, v_nouvelle); END IF;
    IF TG_OP <> 'INSERT' AND v_ancienne IS DISTINCT FROM v_nouvelle THEN PERFORM cloud_reseau_recalculer_cle(OLD.officine_id, v_ancienne); END IF;
    RETURN NULL;
END $$;

DROP TRIGGER IF EXISTS trg_reseau_lot ON lot;
CREATE TRIGGER trg_reseau_lot AFTER INSERT OR UPDATE OR DELETE ON lot FOR EACH ROW EXECUTE FUNCTION cloud_reseau_lot_change();
DROP TRIGGER IF EXISTS trg_reseau_produit ON produit;
CREATE TRIGGER trg_reseau_produit AFTER INSERT OR UPDATE OR DELETE ON produit FOR EACH ROW EXECUTE FUNCTION cloud_reseau_produit_change();

-- Fonctions internes : jamais accordées (seuls les déclencheurs et le propriétaire les appellent)
REVOKE EXECUTE ON FUNCTION cloud_reseau_recalculer_cle(uuid, text), cloud_reseau_lot_change(), cloud_reseau_produit_change() FROM PUBLIC;

-- ---- 5. Remplissage initial (toutes les officines, chacune sous son identifiant : RLS forcée des miroirs) ----
DO $remplissage$
DECLARE o uuid; c text;
BEGIN
    FOR o IN SELECT id FROM officine LOOP
        PERFORM set_config('app.officine_id', o::text, true);
        DELETE FROM reseau_disponibilite WHERE officine_id = o;
        FOR c IN SELECT DISTINCT cloud_reseau_cle(p.num_enregistrement, p.code_barre) FROM produit p WHERE p.officine_id = o LOOP
            PERFORM cloud_reseau_recalculer_cle(o, c);
        END LOOP;
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
END $remplissage$;
