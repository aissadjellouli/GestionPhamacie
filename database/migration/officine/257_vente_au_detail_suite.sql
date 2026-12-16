-- =====================================================================
-- 257 -- Vente au détail, suite (« go » du titulaire du 2026-12-15 sur les points 1 à 8 ; docs/regles-metier.md « Vente au détail ») :
--   * Droit propre « catalogue.vente_detail » (autoriser un produit à la vente au détail), donné au titulaire seul ; il l'accorde à
--     d'autres dans les rôles. Remplace le droit des réglages pour cette case de la fiche produit.
--   * Inventaire : ligne_inventaire compte aussi les unités des boîtes ouvertes du lot (compte_unites, theorique_unites relu au
--     comptage) ; l'écart en unités (ecart_unites, valeur_ecart_unites au prix d'achat d'une unité) est ajusté avec la ligne.
--   * mouvement_detail : nouveaux types « inventaire », « perime », « casse » (sortie des unités entamées), et boite_id (boîte
--     identifiée d'où viennent ou où retournent les unités).
--   * Boîte identifiée ouverte pour la vente au détail : statut « entamee », unites_par_boite (contenance à l'ouverture) et
--     unites_restantes ; chaque vente au détail la met à jour (événements « ouverture_detail » et « vente_detail ») ; épuisée, elle
--     passe « vendue ». Sérialisation nationale : sortie déclarée quand la boîte est épuisée (entamee -> vendue), réactivée si une
--     annulation la rouvre (vendue -> entamee) ; rien à l'ouverture.
--   Aucune donnée existante modifiée ni supprimée (listes de valeurs élargies sans en perdre).
--   Retour : retour/257_vente_au_detail_suite_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 256.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.mouvement_detail') IS NULL OR to_regclass('public.produit_vente_detail') IS NULL
       OR NOT EXISTS (SELECT 1 FROM role WHERE code = 'titulaire') THEN
        RAISE EXCEPTION 'Passer 256_vente_au_detail.sql avant 257. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- 1. Droit « catalogue.vente_detail » : titulaire seul, créé une seule fois (modèle du script 253)
-- ---------------------------------------------------------------------
DO $droit$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM permission WHERE code = 'catalogue.vente_detail') THEN
        INSERT INTO permission (code, module, libelle, sensible)
        VALUES ('catalogue.vente_detail', 'Stock', 'Autoriser un produit à la vente au détail (comprimé, flacon)', true)
        ON CONFLICT DO NOTHING;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id
                   WHERE r.code = 'titulaire' AND rp.permission_code = 'catalogue.vente_detail') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'catalogue.vente_detail' FROM role r WHERE r.code = 'titulaire'
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
END $droit$;

-- ---------------------------------------------------------------------
-- 2. Inventaire : unités des boîtes ouvertes
-- ---------------------------------------------------------------------
ALTER TABLE ligne_inventaire ADD COLUMN IF NOT EXISTS compte_unites integer;
ALTER TABLE ligne_inventaire ADD COLUMN IF NOT EXISTS theorique_unites integer;
ALTER TABLE ligne_inventaire ADD COLUMN IF NOT EXISTS ecart_unites integer;
ALTER TABLE ligne_inventaire ADD COLUMN IF NOT EXISTS valeur_ecart_unites numeric(12,2);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_ligne_inventaire_compte_unites') THEN
        ALTER TABLE ligne_inventaire ADD CONSTRAINT ck_ligne_inventaire_compte_unites CHECK (compte_unites IS NULL OR compte_unites >= 0);
    END IF;
END $garde$;
COMMENT ON COLUMN ligne_inventaire.compte_unites IS 'Script 257 : unités comptées dans les boîtes ouvertes du lot (vente au détail) ; null : non comptées';
COMMENT ON COLUMN ligne_inventaire.theorique_unites IS 'Script 257 : unités entamées du lot (lot.unites_entamees) relues au comptage des unités';
COMMENT ON COLUMN ligne_inventaire.ecart_unites IS 'Script 257 : écart en unités à la clôture (compte_unites - theorique_unites)';
COMMENT ON COLUMN ligne_inventaire.valeur_ecart_unites IS 'Script 257 : valeur de l''écart en unités (prix d''achat de la boîte ÷ contenance)';

-- ---------------------------------------------------------------------
-- 3. Mouvements d'unités : inventaire, sortie des unités périmées ou cassées, boîte identifiée
-- ---------------------------------------------------------------------
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'mouvement_detail_type_check' AND pg_get_constraintdef(oid) LIKE '%''inventaire''%') THEN
        ALTER TABLE mouvement_detail DROP CONSTRAINT IF EXISTS mouvement_detail_type_check;
        ALTER TABLE mouvement_detail ADD CONSTRAINT mouvement_detail_type_check
            CHECK (type IN ('ouverture', 'vente', 'annulation_vente', 'retour_client', 'inventaire', 'perime', 'casse'));
    END IF;
END $garde$;
ALTER TABLE mouvement_detail ADD COLUMN IF NOT EXISTS boite_id bigint REFERENCES boite (id);
CREATE INDEX IF NOT EXISTS ix_mouvement_detail_boite ON mouvement_detail (boite_id) WHERE boite_id IS NOT NULL;
COMMENT ON COLUMN mouvement_detail.boite_id IS 'Script 257 : boîte identifiée d''où viennent (ou où retournent) les unités ; null : boîte sans identité';

-- ---------------------------------------------------------------------
-- 4. Boîte identifiée ouverte pour la vente au détail
-- ---------------------------------------------------------------------
ALTER TABLE boite ADD COLUMN IF NOT EXISTS unites_par_boite integer;
ALTER TABLE boite ADD COLUMN IF NOT EXISTS unites_restantes integer;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_statut_check' AND pg_get_constraintdef(oid) LIKE '%''entamee''%') THEN
        ALTER TABLE boite DROP CONSTRAINT IF EXISTS boite_statut_check;
        ALTER TABLE boite ADD CONSTRAINT boite_statut_check CHECK (statut = ANY (ARRAY['en_stock', 'vendue', 'retournee_fournisseur',
            'detruite', 'retour_client', 'donnee', 'manquante', 'cedee', 'en_instance', 'perdue', 'entamee']));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_boite_unites_detail') THEN
        ALTER TABLE boite ADD CONSTRAINT ck_boite_unites_detail CHECK (
            (unites_restantes IS NULL OR (unites_par_boite BETWEEN 2 AND 10000 AND unites_restantes BETWEEN 0 AND unites_par_boite))
            AND (statut <> 'entamee' OR unites_restantes > 0));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_evenement_type_check' AND pg_get_constraintdef(oid) LIKE '%''vente_detail''%') THEN
        ALTER TABLE boite_evenement DROP CONSTRAINT IF EXISTS boite_evenement_type_check;
        ALTER TABLE boite_evenement ADD CONSTRAINT boite_evenement_type_check CHECK (type = ANY (ARRAY['reception', 'vente', 'retour_client',
            'retour_fournisseur', 'destruction', 'blocage', 'correction', 'inventaire', 'echantillon', 'manquant_reception', 'echange',
            'instance', 'ouverture_detail', 'vente_detail']));
    END IF;
END $garde$;
COMMENT ON COLUMN boite.unites_par_boite IS 'Script 257 : boîte ouverte pour la vente au détail, contenance à l''ouverture ; null : jamais ouverte';
COMMENT ON COLUMN boite.unites_restantes IS 'Script 257 : unités restantes d''une boîte ouverte pour la vente au détail (vendues = unites_par_boite - unites_restantes)';
CREATE INDEX IF NOT EXISTS ix_boite_entamee ON boite (lot_id) WHERE statut = 'entamee';

-- Sérialisation nationale : une boîte ouverte au détail sort quand elle est épuisée, et revient si une annulation la rouvre
CREATE OR REPLACE FUNCTION mettre_en_file_serialisation() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_operation text;
BEGIN
    IF NEW.gtin IS NULL OR NEW.numero_serie IS NULL THEN
        RETURN NULL;   -- étiquette interne : pas de sérialisation nationale
    END IF;
    IF NOT COALESCE((SELECT actif FROM parametre_serialisation WHERE id = 1), false) THEN
        RETURN NULL;
    END IF;
    IF TG_OP = 'INSERT' THEN
        v_operation := 'verifier';
    ELSIF OLD.statut IN ('en_stock', 'entamee') AND NEW.statut = 'vendue' THEN
        v_operation := 'decommissionner';   -- script 257 : boîte vendue au détail, épuisée
    ELSIF OLD.statut = 'vendue' AND NEW.statut IN ('en_stock', 'entamee') THEN
        v_operation := 'reactiver';
    ELSE
        RETURN NULL;
    END IF;
    INSERT INTO verification_serialisation (boite_id, operation) VALUES (NEW.id, v_operation);
    RETURN NULL;
END;
$$;

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;

-- ---------------------------------------------------------------------
-- 5. Quantités vendues au détail ramenées en boîtes (statistiques, seuils, commandes proposées, alertes)
-- ---------------------------------------------------------------------
-- Boîtes équivalentes d'une ligne de vente : quantite à la boîte, sinon unités ÷ contenance (7 comprimés d'une boîte de 30 : 0,2333)
CREATE OR REPLACE FUNCTION boites_vendues(p_quantite integer, p_unites_par_boite integer) RETURNS numeric
    LANGUAGE sql IMMUTABLE PARALLEL SAFE
    AS $$ SELECT p_quantite::numeric / COALESCE(NULLIF(p_unites_par_boite, 0), 1) $$;
COMMENT ON FUNCTION boites_vendues(integer, integer) IS 'Script 257 : boîtes équivalentes d''une ligne de vente (vente au détail : unités ÷ contenance)';

-- Consommation journalière en boîtes (seuils, stock cible, commandes proposées, alertes, risque de péremption)
CREATE OR REPLACE VIEW v_consommation AS
 WITH prm AS (
         SELECT parametre_alerte.fenetre_conso_jours AS f
           FROM parametre_alerte
          WHERE parametre_alerte.id = 1
        ), ventes AS (
         SELECT lv.produit_id,
            sum(boites_vendues(lv.quantite, lv.unites_par_boite)) AS qte
           FROM ligne_vente lv
             JOIN vente v ON v.id = lv.vente_id
             CROSS JOIN prm prm_1
          WHERE v.statut = 'validee'::text AND v.date_vente >= (now() - make_interval(days => prm_1.f)) AND lv.produit_id IS NOT NULL
          GROUP BY lv.produit_id
        )
 SELECT p.id AS produit_id,
    COALESCE(ventes.qte, 0::numeric) / prm.f::numeric AS conso_jour
   FROM produit p
     CROSS JOIN prm
     LEFT JOIN ventes ON ventes.produit_id = p.id;


-- Contrôle de traçabilité : les lignes vendues au détail ne comptent pas des boîtes scannées
CREATE OR REPLACE FUNCTION public.verifier_tracabilite_vente()
 RETURNS trigger
 LANGUAGE plpgsql
AS $function$
DECLARE
    prm record;
BEGIN
    IF NEW.statut <> 'validee' OR (TG_OP = 'UPDATE' AND OLD.statut = 'validee') THEN
        RETURN NULL;
    END IF;
    SELECT * INTO prm FROM parametre_tracabilite WHERE id = 1;
    -- Boîtes scannées : lignes produit seulement (une prestation n'a pas de boîte, script 105) ; une ligne vendue au détail
    -- (script 257) compte des unités, sa boîte ouverte est suivie par boite.unites_restantes
    IF prm.boite_obligatoire AND EXISTS (
        SELECT 1 FROM ligne_vente lv
        WHERE lv.vente_id = NEW.id AND lv.lot_id IS NOT NULL AND lv.unites_par_boite IS NULL
          AND lv.quantite <> (SELECT count(*) FROM boite b WHERE b.ligne_vente_id = lv.id)
    ) THEN
        RAISE EXCEPTION 'Chaque boîte vendue doit être scannée';
    END IF;
    IF NEW.patient_id IS NULL AND (
           prm.patient_obligatoire = 'toujours'
        OR (prm.patient_obligatoire = 'ordonnance' AND NEW.ordonnance_id IS NOT NULL)
        OR (prm.patient_obligatoire IN ('ordonnance', 'psychotrope') AND EXISTS (
                SELECT 1 FROM ligne_vente lv JOIN produit p ON p.id = lv.produit_id
                WHERE lv.vente_id = NEW.id AND p.classe IN ('psychotrope', 'stupefiant')))
    ) THEN
        RAISE EXCEPTION 'Le patient doit être identifié pour cette vente';
    END IF;
    RETURN NULL;
END;
$function$
;

-- Rappel de lot : boîtes par patient, une vente au détail compte ses boîtes entamées
CREATE OR REPLACE FUNCTION public.ventes_lot(p_produit_id bigint, p_numero_lot text)
 RETURNS TABLE(o_patient text, o_telephone text, o_date_vente timestamp with time zone, o_ticket text, o_boites bigint)
 LANGUAGE sql
 STABLE
AS $function$
    -- Aussi les ventes d'avant l'étiquetage par boîte ; une vente dont toutes les boîtes du lot ont été rendues est masquée ;
    -- vente au détail (script 257) : unités ramenées en boîtes entamées (7 comprimés d'une boîte de 30 : 1 boîte)
    SELECT COALESCE(NULLIF(btrim(COALESCE(pt.nom, '') || ' ' || COALESCE(pt.prenom, '')), ''),
                    'Vente anonyme'),
           pt.telephone, v.date_vente, v.numero, SUM(ceil(greatest(lv.quantite - COALESCE(rd.rendues, 0), 0)::numeric / COALESCE(lv.unites_par_boite, 1)))::bigint
    FROM ligne_vente lv
    JOIN vente v     ON v.id = lv.vente_id
    JOIN lot l       ON l.id = lv.lot_id
    LEFT JOIN patient pt ON pt.id = v.patient_id
    LEFT JOIN LATERAL (SELECT sum(rl.quantite) AS rendues
                       FROM retour_client_ligne rl WHERE rl.ligne_vente_id = lv.id) rd ON true
    WHERE l.produit_id = p_produit_id AND l.numero_lot = p_numero_lot
      AND v.statut = 'validee'
    GROUP BY pt.nom, pt.prenom, pt.telephone, v.date_vente, v.numero
    HAVING SUM(ceil(greatest(lv.quantite - COALESCE(rd.rendues, 0), 0)::numeric / COALESCE(lv.unites_par_boite, 1))) > 0
    ORDER BY v.date_vente DESC;
$function$
;

-- Lots délaissés : une vente au détail d'un lot plus récent compte la boîte ouverte
CREATE OR REPLACE FUNCTION public.lots_delaisses(p_produit_id bigint DEFAULT NULL::bigint)
 RETURNS TABLE(o_type text, o_niveau text, o_produit_id bigint, o_lot_id bigint, o_message text, o_valeur_dzd numeric)
 LANGUAGE sql
 STABLE
AS $function$
    WITH p AS (SELECT seuil_lot_delaisse AS seuil, seuil_lot_delaisse_collectif AS collectif, jours_rouge FROM parametre_alerte WHERE id = 1),
    lots AS (
        SELECT l.id, l.produit_id, l.numero_lot, l.date_peremption, l.quantite_disponible, l.prix_achat_ht, l.bloque, r.date_reception
        FROM lot l JOIN reception r ON r.id = l.reception_id
        WHERE p_produit_id IS NULL OR l.produit_id = p_produit_id
    ),
    -- Ancien lot A, encore en stock et vendable ; dernière vente validée d'une de ses boîtes
    delaisses AS (
        SELECT a.*,
               (SELECT max(t.traitee_le) FROM alerte t
                WHERE t.type = 'lot_delaisse' AND t.lot_id = a.id AND t.statut = 'traitee') AS traitee_le,
               (SELECT max(va.date_vente) FROM ligne_vente la JOIN vente va ON va.id = la.vente_id
                WHERE la.lot_id = a.id AND va.statut = 'validee') AS derniere_vente
        FROM lots a
        WHERE a.quantite_disponible > 0 AND a.date_peremption > current_date AND NOT a.bloque
    ),
    -- Lot B plus récent (reçu après, ou périmant après) qui ne périme pas avant A ; compté depuis l'arrivée
    -- des deux lots, la dernière alerte traitée par le titulaire ou la dernière vente d'une boîte de A
    paires AS (
        SELECT a.id AS a_id, b.id AS b_id,
               greatest(a.date_reception, b.date_reception, a.traitee_le, a.derniere_vente) AS depuis,
               a.derniere_vente
        FROM delaisses a
        JOIN lots b ON b.produit_id = a.produit_id AND b.id <> a.id
        WHERE (b.date_reception > a.date_reception OR b.date_peremption > a.date_peremption)
          AND b.date_peremption >= a.date_peremption
    ),
    ventes AS (
        SELECT pa.a_id, v.utilisateur_id, sum(ceil(lv.quantite::numeric / COALESCE(lv.unites_par_boite, 1)))::int AS boites,  -- détail (257) : boîte ouverte = 1
               bool_or(lv.raison_lot = 'introuvable') AS introuvable
        FROM paires pa
        JOIN ligne_vente lv ON lv.lot_id = pa.b_id
        JOIN vente v ON v.id = lv.vente_id AND v.statut = 'validee' AND v.date_vente >= pa.depuis
        WHERE lv.raison_lot IS DISTINCT FROM 'peremption'
          -- Strictement après la dernière vente de A (une vente qui contient aussi une boîte de A ne compte pas)
          AND (pa.derniere_vente IS NULL OR v.date_vente > pa.derniere_vente)
        GROUP BY pa.a_id, v.utilisateur_id
    ),
    -- Par ancien lot : seuil d'un vendeur atteint, ou seuil collectif atteint par plusieurs vendeurs
    par_lot AS (
        SELECT ve.a_id, max(ve.boites) AS max_vendeur, sum(ve.boites) AS total, count(*) AS vendeurs, bool_or(ve.introuvable) AS introuvable
        FROM ventes ve GROUP BY ve.a_id
    ),
    retenus AS (
        SELECT pl.*, (pl.vendeurs >= 2 AND pl.total >= p.collectif) AS collectif
        FROM par_lot pl, p
        WHERE pl.max_vendeur >= p.seuil OR (pl.vendeurs >= 2 AND pl.total >= p.collectif)
    )
    SELECT 'lot_delaisse'::text,
           CASE WHEN rt.collectif OR rt.introuvable OR a.date_peremption <= current_date + (SELECT jours_rouge FROM p) THEN 'urgent' ELSE 'attention' END,
           a.produit_id,
           a.id,
           format('%s, lot %s : %s boîte(s) en stock, délaissées : un lot plus récent est vendu à leur place. %s%s. Risque de péremption ou de perte des boîtes du lot %s : faites l''inventaire de ce produit.',
                  pr.nom_commercial, a.numero_lot, a.quantite_disponible,
                  CASE WHEN rt.collectif THEN format('%s vendeurs ont vendu ensemble %s boîte(s) d''un lot plus récent : ', rt.vendeurs, rt.total) ELSE '' END,
                  (SELECT string_agg(format('%s a vendu %s boîte(s) d''un lot plus récent%s', u.nom_complet, ve.boites,
                                            CASE WHEN ve.introuvable THEN ' (dont « boîte de l''ancien lot introuvable »)' ELSE '' END),
                                     ' ; ' ORDER BY ve.boites DESC)
                   FROM ventes ve JOIN utilisateur u ON u.id = ve.utilisateur_id WHERE ve.a_id = a.id),
                  a.numero_lot),
           round(a.quantite_disponible * a.prix_achat_ht, 2)
    FROM retenus rt
    JOIN delaisses a ON a.id = rt.a_id
    JOIN produit pr ON pr.id = a.produit_id;
$function$
;
