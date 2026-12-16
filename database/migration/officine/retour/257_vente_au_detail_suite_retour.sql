-- =====================================================================
-- Retour du script 257 : retire la suite de la vente au détail (droit « catalogue.vente_detail », unités à l'inventaire, types de
-- mouvements d'unités « inventaire », « perime », « casse », boîte identifiée ouverte au détail, quantités en boîtes équivalentes) et
-- remet les définitions d'avant (v_consommation, verifier_tracabilite_vente, ventes_lot, lots_delaisses, mettre_en_file_serialisation).
-- Refusé s'il existe une boîte ouverte au détail, un mouvement d'unités de ces types ou rattaché à une boîte, ou des unités comptées à
-- l'inventaire : les supprimer fausserait le stock. Dans ce cas, restaurer la sauvegarde prise avant le 257. Perte sinon : les rôles
-- qui avaient reçu le droit « catalogue.vente_detail ». Idempotent. A lancer seul, hors de la suite numérotée.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
DECLARE v_existe boolean := false;
BEGIN
    -- EXECUTE : les colonnes peuvent ne pas exister (257 non passé), la requête n'est préparée qu'ici
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'boite' AND column_name = 'unites_restantes') THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM boite WHERE unites_restantes IS NOT NULL OR statut = ''entamee'')' INTO v_existe;
    END IF;
    IF NOT v_existe AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'mouvement_detail' AND column_name = 'boite_id') THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM mouvement_detail WHERE boite_id IS NOT NULL OR type IN (''inventaire'', ''perime'', ''casse''))' INTO v_existe;
    END IF;
    IF NOT v_existe AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'ligne_inventaire' AND column_name = 'compte_unites') THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM ligne_inventaire WHERE compte_unites IS NOT NULL OR ecart_unites IS NOT NULL)' INTO v_existe;
    END IF;
    IF v_existe THEN
        RAISE EXCEPTION 'Retour du 257 refusé : des boîtes ouvertes au détail, des mouvements d''unités ou des unités comptées à l''inventaire existent. Restaurer la sauvegarde prise avant le 257. Rien n''a été modifié.';
    END IF;
END $verif$;

-- Quantités vendues : définitions d'avant le 257
CREATE OR REPLACE VIEW v_consommation AS
 WITH prm AS (
         SELECT parametre_alerte.fenetre_conso_jours AS f
           FROM parametre_alerte
          WHERE parametre_alerte.id = 1
        ), ventes AS (
         SELECT lv.produit_id,
            sum(lv.quantite) AS qte
           FROM ligne_vente lv
             JOIN vente v ON v.id = lv.vente_id
             CROSS JOIN prm prm_1
          WHERE v.statut = 'validee'::text AND v.date_vente >= (now() - make_interval(days => prm_1.f)) AND lv.produit_id IS NOT NULL
          GROUP BY lv.produit_id
        )
 SELECT p.id AS produit_id,
    COALESCE(ventes.qte, 0::bigint)::numeric / prm.f::numeric AS conso_jour
   FROM produit p
     CROSS JOIN prm
     LEFT JOIN ventes ON ventes.produit_id = p.id;
DROP FUNCTION IF EXISTS boites_vendues(integer, integer);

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

    -- Boîtes scannées : lignes produit seulement (une prestation n'a pas de boîte, script 105)
    IF prm.boite_obligatoire AND EXISTS (
        SELECT 1 FROM ligne_vente lv
        WHERE lv.vente_id = NEW.id AND lv.lot_id IS NOT NULL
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

CREATE OR REPLACE FUNCTION public.ventes_lot(p_produit_id bigint, p_numero_lot text)
 RETURNS TABLE(o_patient text, o_telephone text, o_date_vente timestamp with time zone, o_ticket text, o_boites bigint)
 LANGUAGE sql
 STABLE
AS $function$

    -- Aussi les ventes d'avant l'étiquetage par boîte ; une vente dont toutes les boîtes du lot ont été rendues est masquée

    SELECT COALESCE(NULLIF(btrim(COALESCE(pt.nom, '') || ' ' || COALESCE(pt.prenom, '')), ''),

                    'Vente anonyme'),

           pt.telephone, v.date_vente, v.numero, SUM(greatest(lv.quantite - COALESCE(rd.rendues, 0), 0))::bigint

    FROM ligne_vente lv

    JOIN vente v     ON v.id = lv.vente_id

    JOIN lot l       ON l.id = lv.lot_id

    LEFT JOIN patient pt ON pt.id = v.patient_id

    LEFT JOIN LATERAL (SELECT sum(rl.quantite) AS rendues

                       FROM retour_client_ligne rl WHERE rl.ligne_vente_id = lv.id) rd ON true

    WHERE l.produit_id = p_produit_id AND l.numero_lot = p_numero_lot

      AND v.statut = 'validee'

    GROUP BY pt.nom, pt.prenom, pt.telephone, v.date_vente, v.numero

    HAVING SUM(greatest(lv.quantite - COALESCE(rd.rendues, 0), 0)) > 0

    ORDER BY v.date_vente DESC;

$function$
;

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

        SELECT pa.a_id, v.utilisateur_id, sum(lv.quantite)::int AS boites, bool_or(lv.raison_lot = 'introuvable') AS introuvable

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
    ELSIF OLD.statut = 'en_stock' AND NEW.statut = 'vendue' THEN
        v_operation := 'decommissionner';
    ELSIF OLD.statut = 'vendue' AND NEW.statut = 'en_stock' THEN
        v_operation := 'reactiver';
    ELSE
        RETURN NULL;
    END IF;
    INSERT INTO verification_serialisation (boite_id, operation) VALUES (NEW.id, v_operation);
    RETURN NULL;
END;
$$;

-- Boîte identifiée ouverte au détail
DROP INDEX IF EXISTS ix_boite_entamee;
ALTER TABLE boite DROP CONSTRAINT IF EXISTS ck_boite_unites_detail;
ALTER TABLE boite DROP COLUMN IF EXISTS unites_restantes;
ALTER TABLE boite DROP COLUMN IF EXISTS unites_par_boite;
DO $garde$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_statut_check' AND pg_get_constraintdef(oid) LIKE '%''entamee''%') THEN
        ALTER TABLE boite DROP CONSTRAINT boite_statut_check;
        ALTER TABLE boite ADD CONSTRAINT boite_statut_check CHECK (statut = ANY (ARRAY['en_stock', 'vendue', 'retournee_fournisseur',
            'detruite', 'retour_client', 'donnee', 'manquante', 'cedee', 'en_instance', 'perdue']));
    END IF;
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'boite_evenement_type_check' AND pg_get_constraintdef(oid) LIKE '%''vente_detail''%') THEN
        ALTER TABLE boite_evenement DROP CONSTRAINT boite_evenement_type_check;
        ALTER TABLE boite_evenement ADD CONSTRAINT boite_evenement_type_check CHECK (type = ANY (ARRAY['reception', 'vente', 'retour_client',
            'retour_fournisseur', 'destruction', 'blocage', 'correction', 'inventaire', 'echantillon', 'manquant_reception', 'echange',
            'instance']));
    END IF;
END $garde$;

-- Mouvements d'unités
DROP INDEX IF EXISTS ix_mouvement_detail_boite;
ALTER TABLE mouvement_detail DROP COLUMN IF EXISTS boite_id;
DO $garde$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'mouvement_detail_type_check' AND pg_get_constraintdef(oid) LIKE '%''inventaire''%') THEN
        ALTER TABLE mouvement_detail DROP CONSTRAINT mouvement_detail_type_check;
        ALTER TABLE mouvement_detail ADD CONSTRAINT mouvement_detail_type_check
            CHECK (type IN ('ouverture', 'vente', 'annulation_vente', 'retour_client'));
    END IF;
END $garde$;

-- Inventaire
ALTER TABLE ligne_inventaire DROP CONSTRAINT IF EXISTS ck_ligne_inventaire_compte_unites;
ALTER TABLE ligne_inventaire DROP COLUMN IF EXISTS valeur_ecart_unites;
ALTER TABLE ligne_inventaire DROP COLUMN IF EXISTS ecart_unites;
ALTER TABLE ligne_inventaire DROP COLUMN IF EXISTS theorique_unites;
ALTER TABLE ligne_inventaire DROP COLUMN IF EXISTS compte_unites;

-- Droit
DO $droit$
BEGIN
    IF EXISTS (SELECT 1 FROM permission WHERE code = 'catalogue.vente_detail') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM role_permission WHERE permission_code = 'catalogue.vente_detail';
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
        -- Le journal garde les autorisations déjà inscrites : le droit reste alors défini, donné à aucun rôle
        DELETE FROM permission WHERE code = 'catalogue.vente_detail'
          AND NOT EXISTS (SELECT 1 FROM journal_audit WHERE permission_code = 'catalogue.vente_detail');
    END IF;
END $droit$;

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
