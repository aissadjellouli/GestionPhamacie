-- =====================================================================
-- 247 -- Droit de timbre des quittances payées en espèces (lot « petits correctifs », décision du titulaire du 2026-12-13 ;
--        docs/veille-reglementaire.md § 8, point I1 bis)
--   Texte (lu) : code du timbre, art. 100 et 258 quinquies, rédaction de la loi de finances pour 2025 (art. 46 et 47) : quittance
--   d'une somme payée EN ESPÈCES ; par tranche de 100 DA ou fraction : 1 DA (somme de 301 à 30 000 DA), 1,5 DA (30 001 à
--   100 000 DA), 2 DA (au-delà) ; minimum 5 DA ; rien jusqu'à 300 DA ; paiement électronique dispensé.
--   DÉSACTIVÉ PAR DÉFAUT. Réglage :
--     * valeur par défaut de l'éditeur : élément descendant du central reglage_central / « reglage_editeur » (script central 135 :
--       pour toutes les officines ou une officine ; deux cases « factures » et « tickets » ; barème réglable) ;
--     * choix du titulaire pour son officine : parametre_droit_timbre (NULL = suivre l'éditeur), journalisé par l'application.
--   Calcul sur la seule part payée en espèces (paiements « especes » de la vente : en tiers payant, la part espèces du patient).
--   Le montant encaissé n'est pas changé (le droit est calculé, imprimé et totalisé « à reverser » ; l'ajouter au prix payé par le
--   client est [À VÉRIFIER avec le comptable] : cela changerait le tiroir de caisse, les annulations et les retours).
--   Journal : le journal fiscal des ventes (journal_vente) est chaîné et ses colonnes protégées sont FIGÉES au registre
--   chaine_integrite (script 111 : ni changement ni ajout) ; une colonne ajoutée à journal_vente ne serait pas protégée. Voie sûre :
--   journal chaîné SÉPARÉ journal_droit_timbre (integrite_activer, ajout seul, vérifié chaque nuit comme les autres), une ligne par
--   ticket ou facture soumis ; l'écran du journal fiscal et les récapitulatifs le lisent à côté du journal des ventes.
--     * ticket : déclencheur DIFFÉRÉ sur vente (validée) : paiements en espèces lus à la fin de la transaction ;
--     * facture : droit_timbre_facture(id), appelée par l'application dans la transaction d'émission : espèces des ventes facturées
--       (part du patient) qui n'ont pas déjà un droit sur leur ticket (jamais deux fois la même quittance).
--   Rien n'est écrit quand le réglage est désactivé ou que le droit est nul (aucune ligne à 0).
--   Tables locales, jamais envoyées au central (sync_table « jamais ») [À VÉRIFIER : remonter le journal au central avec le journal
--   fiscal]. Aucune donnée existante modifiée. Retour : retour/247_droit_de_timbre_retour.sql (journal chaîné journal_droit_timbre toujours gardé :
--   les droits notés ne sont jamais effacés).
--   Idempotent. A exécuter après 246.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.facture_version_interdite()') IS NULL OR to_regprocedure('public.integrite_activer(text,text,text[],text)') IS NULL THEN
        RAISE EXCEPTION 'Passer 246_conservation_dix_ans_factures_remplacement.sql (et 111) avant 247. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Choix du titulaire (NULL : valeur de l'éditeur) ----
CREATE TABLE IF NOT EXISTS parametre_droit_timbre (
    id               smallint    NOT NULL DEFAULT 1 PRIMARY KEY CONSTRAINT ck_parametre_droit_timbre_id CHECK (id = 1),
    factures_especes boolean     NULL,
    tickets_especes  boolean     NULL,
    modifie_le       timestamptz NULL,
    modifie_par      bigint      NULL REFERENCES utilisateur (id)
);
COMMENT ON TABLE parametre_droit_timbre IS 'Script 247 : droit de timbre choisi par le titulaire pour son officine (NULL = valeur de l''éditeur reçue du central, sinon désactivé) ; changements au journal des actions';
INSERT INTO parametre_droit_timbre (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

-- ---- 2. Barème et réglage en vigueur ----
-- Barème de la LF 2025 (valeur de départ ; l'éditeur peut le changer au central)
CREATE OR REPLACE FUNCTION droit_timbre_bareme_defaut() RETURNS jsonb
LANGUAGE sql IMMUTABLE AS $$
    SELECT '{"seuil": 300, "tranche": 100, "minimum": 5, "paliers": [{"jusqua": 30000, "taux": 1}, {"jusqua": 100000, "taux": 1.5}, {"jusqua": null, "taux": 2}]}'::jsonb
$$;

-- Droit d'une somme payée en espèces : 0 jusqu'au seuil ; sinon tranches commencées × taux du palier de la somme, minimum compris.
-- Barème illisible : barème de départ.
CREATE OR REPLACE FUNCTION droit_timbre_calculer(p_montant numeric, p_bareme jsonb DEFAULT NULL) RETURNS numeric
LANGUAGE plpgsql IMMUTABLE SET search_path = 'public', 'pg_temp' AS $$
DECLARE b jsonb := coalesce(p_bareme, droit_timbre_bareme_defaut()); v_seuil numeric; v_tranche numeric; v_min numeric; v_taux numeric; p jsonb;
BEGIN
    BEGIN
        v_seuil := (b ->> 'seuil')::numeric; v_tranche := (b ->> 'tranche')::numeric; v_min := (b ->> 'minimum')::numeric;
        IF v_seuil IS NULL OR v_seuil < 0 OR v_tranche IS NULL OR v_tranche <= 0 OR v_min IS NULL OR v_min < 0
           OR jsonb_typeof(b -> 'paliers') IS DISTINCT FROM 'array' OR jsonb_array_length(b -> 'paliers') = 0 THEN
            RAISE EXCEPTION 'barème';
        END IF;
    EXCEPTION WHEN OTHERS THEN
        b := droit_timbre_bareme_defaut();
        v_seuil := 300; v_tranche := 100; v_min := 5;
    END;
    IF p_montant IS NULL OR p_montant <= v_seuil THEN RETURN 0; END IF;
    FOR p IN SELECT x FROM jsonb_array_elements(b -> 'paliers') x LOOP
        IF p ->> 'jusqua' IS NULL OR p_montant <= (p ->> 'jusqua')::numeric THEN
            v_taux := (p ->> 'taux')::numeric;
            EXIT;
        END IF;
    END LOOP;
    IF v_taux IS NULL THEN RETURN 0; END IF;
    RETURN round(greatest(v_min, ceil(p_montant / v_tranche) * v_taux), 2);
END $$;

-- Réglage en vigueur : choix du titulaire, sinon valeur de l'éditeur (reglage_central « reglage_editeur »), sinon désactivé
CREATE OR REPLACE FUNCTION droit_timbre_reglage(OUT factures boolean, OUT tickets boolean, OUT bareme jsonb)
LANGUAGE sql STABLE SET search_path = 'public', 'pg_temp' AS $$
    SELECT coalesce(p.factures_especes, CASE WHEN jsonb_typeof(e.valeur -> 'droit_timbre' -> 'factures') = 'boolean'
                                             THEN (e.valeur -> 'droit_timbre' ->> 'factures')::boolean END, false),
           coalesce(p.tickets_especes, CASE WHEN jsonb_typeof(e.valeur -> 'droit_timbre' -> 'tickets') = 'boolean'
                                            THEN (e.valeur -> 'droit_timbre' ->> 'tickets')::boolean END, false),
           CASE WHEN jsonb_typeof(e.valeur -> 'droit_timbre' -> 'bareme') = 'object' THEN e.valeur -> 'droit_timbre' -> 'bareme'
                ELSE droit_timbre_bareme_defaut() END
    FROM (SELECT 1) x
    LEFT JOIN parametre_droit_timbre p ON p.id = 1
    LEFT JOIN reglage_central e ON e.cle = 'reglage_editeur'
$$;

-- ---- 3. Journal chaîné des droits de timbre (ajout seul) ----
CREATE TABLE IF NOT EXISTS journal_droit_timbre (
    id              bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    nature          text          NOT NULL,
    vente_id        bigint        NULL REFERENCES vente (id),
    facture_id      bigint        NULL REFERENCES facture_client (id),
    numero          text          NOT NULL,
    survenu_le      timestamptz   NOT NULL,
    montant_especes numeric(12,2) NOT NULL,
    droit_timbre    numeric(12,2) NOT NULL,
    bareme          text          NOT NULL,
    cree_le         timestamptz   NOT NULL DEFAULT now(),
    CONSTRAINT ck_journal_droit_timbre_nature CHECK (nature IN ('ticket', 'facture')),
    CONSTRAINT ck_journal_droit_timbre_piece CHECK ((nature = 'ticket' AND vente_id IS NOT NULL AND facture_id IS NULL) OR (nature = 'facture' AND facture_id IS NOT NULL AND vente_id IS NULL)),
    CONSTRAINT ck_journal_droit_timbre_montants CHECK (montant_especes > 0 AND droit_timbre > 0)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_journal_droit_timbre_vente ON journal_droit_timbre (vente_id) WHERE vente_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_journal_droit_timbre_facture ON journal_droit_timbre (facture_id) WHERE facture_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_journal_droit_timbre_survenu ON journal_droit_timbre (survenu_le);
COMMENT ON TABLE journal_droit_timbre IS 'Script 247 : droit de timbre de chaque ticket ou facture payé en espèces (réglage activé, droit non nul), journal chaîné en ajout seul ; montant à reverser';
SELECT integrite_activer('journal_droit_timbre', 'Droits de timbre (quittances en espèces)', ARRAY[
    'id', 'nature', 'vente_id', 'facture_id', 'numero', 'survenu_le', 'montant_especes', 'droit_timbre', 'bareme', 'cree_le']);

-- Ticket : à la validation de la vente (fin de transaction, paiements écrits)
CREATE OR REPLACE FUNCTION droit_timbre_depuis_vente() RETURNS trigger
LANGUAGE plpgsql SET search_path = 'public', 'pg_temp' AS $$
DECLARE r record; v_especes numeric; v_droit numeric; v_statut text;
BEGIN
    SELECT v.statut INTO v_statut FROM vente v WHERE v.id = NEW.id;
    IF v_statut IS DISTINCT FROM 'validee' THEN RETURN NULL; END IF;
    SELECT * INTO r FROM droit_timbre_reglage();
    IF NOT r.tickets THEN RETURN NULL; END IF;
    IF EXISTS (SELECT 1 FROM journal_droit_timbre j WHERE j.vente_id = NEW.id) THEN RETURN NULL; END IF;
    SELECT coalesce(sum(p.montant), 0) INTO v_especes FROM paiement p WHERE p.vente_id = NEW.id AND p.mode = 'especes';
    v_droit := droit_timbre_calculer(v_especes, r.bareme);
    IF v_droit > 0 THEN
        INSERT INTO journal_droit_timbre (nature, vente_id, numero, survenu_le, montant_especes, droit_timbre, bareme)
        VALUES ('ticket', NEW.id, NEW.numero, NEW.date_vente, v_especes, v_droit, r.bareme::text);
    END IF;
    RETURN NULL;
END $$;
DROP TRIGGER IF EXISTS trg_droit_timbre_vente ON vente;
CREATE CONSTRAINT TRIGGER trg_droit_timbre_vente AFTER INSERT OR UPDATE OF statut ON vente DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW WHEN (NEW.statut = 'validee') EXECUTE FUNCTION droit_timbre_depuis_vente();

-- Facture : espèces des ventes facturées (part du patient) sans droit déjà noté sur leur ticket ; renvoie le droit noté (0 sinon)
CREATE OR REPLACE FUNCTION droit_timbre_facture(p_facture_id bigint) RETURNS numeric
LANGUAGE plpgsql SET search_path = 'public', 'pg_temp' AS $$
DECLARE r record; f record; v_especes numeric; v_droit numeric;
BEGIN
    SELECT x.id, x.type, x.numero, x.date_facture, x.cree_le INTO f FROM facture_client x WHERE x.id = p_facture_id;
    IF NOT FOUND OR f.type <> 'facture' THEN RETURN 0; END IF;
    SELECT j.droit_timbre INTO v_droit FROM journal_droit_timbre j WHERE j.facture_id = p_facture_id;
    IF FOUND THEN RETURN v_droit; END IF;
    SELECT * INTO r FROM droit_timbre_reglage();
    IF NOT r.factures THEN RETURN 0; END IF;
    SELECT coalesce(sum(p.montant), 0) INTO v_especes
    FROM paiement p
    WHERE p.mode = 'especes'
      AND p.vente_id IN (SELECT DISTINCT l.vente_id FROM facture_client_ligne l
                         WHERE l.facture_id = p_facture_id AND l.part = 'patient' AND l.vente_id IS NOT NULL)
      AND NOT EXISTS (SELECT 1 FROM journal_droit_timbre j WHERE j.vente_id = p.vente_id);
    v_droit := droit_timbre_calculer(v_especes, r.bareme);
    IF v_droit <= 0 THEN RETURN 0; END IF;
    INSERT INTO journal_droit_timbre (nature, facture_id, numero, survenu_le, montant_especes, droit_timbre, bareme)
    VALUES ('facture', p_facture_id, f.numero, f.cree_le, v_especes, v_droit, r.bareme::text);
    RETURN v_droit;
END $$;

-- Total à reverser d'une période (jours locaux du fuseau fiscal) : tickets de ventes non annulées, factures non remplacées
CREATE OR REPLACE FUNCTION droit_timbre_total(p_du date, p_au date) RETURNS TABLE (pieces bigint, especes numeric, droit numeric)
LANGUAGE sql STABLE SET search_path = 'public', 'pg_temp' AS $$
    SELECT count(*), coalesce(sum(j.montant_especes), 0), coalesce(sum(j.droit_timbre), 0)
    FROM journal_droit_timbre j
    LEFT JOIN vente v ON v.id = j.vente_id
    LEFT JOIN facture_client f ON f.id = j.facture_id
    WHERE (j.survenu_le AT TIME ZONE coalesce((SELECT fuseau FROM parametre_fiscal WHERE id = 1), 'Africa/Algiers'))::date BETWEEN p_du AND p_au
      AND (j.vente_id IS NULL OR v.statut = 'validee')
      AND (j.facture_id IS NULL OR f.statut <> 'remplacee')
$$;

-- ---- 4. Synchronisation : tables locales ----
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('parametre_droit_timbre', 'jamais', '{}', '{}', false, 'Choix du titulaire pour le droit de timbre (local), script 247'),
    ('journal_droit_timbre', 'jamais', '{}', '{}', false, 'Journal chaîné des droits de timbre (local), script 247')
ON CONFLICT (nom_table) DO NOTHING;
