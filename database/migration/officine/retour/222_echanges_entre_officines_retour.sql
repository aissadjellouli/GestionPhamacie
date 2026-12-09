-- =====================================================================
-- Retour arrière du script 222 (registre des échanges entre officines)
--   REFUSÉ dès qu'un échange ou un règlement est enregistré : ses mouvements de stock, ses lots reçus et ses lignes du registre des
--   psychotropes (immuable, chaîné) en dépendent ; le seul retour est alors la restauration de la sauvegarde d'avant le 222.
--   Sans échange ni règlement : supprime les tables confrere, parametre_echange, echange_officine, echange_ligne, echange_reglement,
--   leurs fonctions et leur classement de synchronisation ; remet les listes de types (mouvement, registre, boîte, événement de boîte),
--   la fonction inscrire_mouvement_registre et la vue v_registre_psychotrope d'avant le 222 ; retire le droit « stock.echanger » à
--   tous les rôles (le droit est supprimé si le journal ne le cite pas) ; supprime le grossiste technique « Échanges entre officines »
--   s'il n'a aucune réception.
--   PERDU : les fiches des confrères et les réglages des échanges.
--   A faire avec une API d'avant le 222. Sans effet si le 222 n'est pas passé. Un seul bloc DO par étape, sans BEGIN ni COMMIT.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE
    v_existe     boolean := false;
    v_fournisseur bigint;
BEGIN
    -- EXECUTE : les tables peuvent ne pas exister (222 non passé), la requête n'est préparée qu'ici
    IF to_regclass('public.echange_officine') IS NOT NULL AND to_regclass('public.echange_reglement') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM echange_officine) OR EXISTS (SELECT 1 FROM echange_reglement)' INTO v_existe;
    END IF;
    IF v_existe THEN
        RAISE EXCEPTION 'Retour du 222 refusé : des échanges ou des règlements sont enregistrés (stock et registre des psychotropes en dépendent). Restaurer la sauvegarde d''avant le 222. Rien n''a été modifié.';
    END IF;
    IF EXISTS (SELECT 1 FROM mouvement_stock WHERE type IN ('echange_donne', 'echange_recu'))
       OR EXISTS (SELECT 1 FROM registre_psychotrope WHERE type_mouvement IN ('echange_donne', 'echange_recu'))
       OR EXISTS (SELECT 1 FROM boite WHERE statut = 'cedee') OR EXISTS (SELECT 1 FROM boite_evenement WHERE type = 'echange') THEN
        RAISE EXCEPTION 'Retour du 222 refusé : des mouvements, lignes du registre ou boîtes portent un type « échange ». Restaurer la sauvegarde d''avant le 222. Rien n''a été modifié.';
    END IF;

    IF to_regclass('public.parametre_echange') IS NOT NULL THEN
        SELECT fournisseur_id INTO v_fournisseur FROM parametre_echange WHERE id = 1;
    END IF;
    DELETE FROM sync_table WHERE nom_table IN ('confrere', 'parametre_echange', 'echange_officine', 'echange_ligne', 'echange_reglement');
    DROP TABLE IF EXISTS echange_ligne;
    DROP TABLE IF EXISTS echange_reglement;
    DROP TABLE IF EXISTS echange_officine;
    DROP TABLE IF EXISTS parametre_echange;
    DROP TABLE IF EXISTS confrere;
    DROP FUNCTION IF EXISTS numeroter_echange();
    DROP FUNCTION IF EXISTS proteger_echange();
    DROP FUNCTION IF EXISTS echange_solde(bigint, timestamptz);
    IF v_fournisseur IS NOT NULL AND NOT EXISTS (SELECT 1 FROM reception WHERE fournisseur_id = v_fournisseur)
       AND NOT EXISTS (SELECT 1 FROM lot WHERE fournisseur_id = v_fournisseur) THEN
        DELETE FROM fournisseur WHERE id = v_fournisseur AND raison_sociale = 'Échanges entre officines';
    END IF;

    -- Listes de types d'avant le 222
    ALTER TABLE mouvement_stock DROP CONSTRAINT IF EXISTS mouvement_stock_type_check;
    ALTER TABLE mouvement_stock ADD CONSTRAINT mouvement_stock_type_check CHECK (type = ANY (ARRAY['entree', 'vente', 'retour_client',
        'retour_fournisseur', 'perime', 'casse', 'ajustement_inventaire', 'destruction', 'echantillon', 'manquant_reception']));
    ALTER TABLE registre_psychotrope DROP CONSTRAINT IF EXISTS registre_psychotrope_type_mouvement_check;
    ALTER TABLE registre_psychotrope ADD CONSTRAINT registre_psychotrope_type_mouvement_check CHECK (type_mouvement IN (
        'ouverture', 'entree', 'retour_client', 'retour_refuse', 'ecart_plus',
        'sortie', 'retour_fournisseur', 'destruction', 'casse', 'ecart_moins'));
    ALTER TABLE boite DROP CONSTRAINT IF EXISTS boite_statut_check;
    ALTER TABLE boite ADD CONSTRAINT boite_statut_check CHECK (statut = ANY (ARRAY['en_stock', 'vendue', 'retournee_fournisseur', 'detruite',
        'retour_client', 'donnee', 'manquante']));
    ALTER TABLE boite_evenement DROP CONSTRAINT IF EXISTS boite_evenement_type_check;
    ALTER TABLE boite_evenement ADD CONSTRAINT boite_evenement_type_check CHECK (type = ANY (ARRAY['reception', 'vente', 'retour_client',
        'retour_fournisseur', 'destruction', 'blocage', 'correction', 'inventaire', 'echantillon', 'manquant_reception']));

    -- Droit
    IF EXISTS (SELECT 1 FROM permission WHERE code = 'stock.echanger') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM role_permission WHERE permission_code = 'stock.echanger';
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
        IF NOT EXISTS (SELECT 1 FROM journal_audit WHERE permission_code = 'stock.echanger') THEN
            DELETE FROM permission WHERE code = 'stock.echanger';
        END IF;
    END IF;
END $retour$;

-- Registre des psychotropes : fonction d'avant le 222 (script 057) ; seulement si le retour a eu lieu (tables supprimées)
DO $fonction$
BEGIN
IF to_regclass('public.echange_officine') IS NULL THEN
EXECUTE $sql$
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
    END;
    IF v_type IS NULL THEN
        RAISE EXCEPTION 'Type de mouvement % non prévu au registre des psychotropes', NEW.type;
    END IF;
    SELECT greatest(quantite_disponible, 0) INTO v_solde FROM lot WHERE id = NEW.lot_id;
    INSERT INTO registre_psychotrope (lot_id, mouvement_id, type_mouvement, quantite, solde_apres, utilisateur_id, reference, cree_le)
    VALUES (NEW.lot_id, NEW.id, v_type, abs(NEW.quantite), coalesce(v_solde, 0), NEW.utilisateur_id, NEW.reference, NEW.cree_le);
    RETURN NEW;
END $$
$sql$;
END IF;
END $fonction$;

-- Vue du registre d'avant le 222 (script 024) ; seulement si le retour a eu lieu
DO $vue$
BEGIN
IF to_regclass('public.echange_officine') IS NULL THEN
EXECUTE $sql$
CREATE OR REPLACE VIEW v_registre_psychotrope AS
WITH base AS (
    SELECT r.id, r.lot_id, r.ligne_vente_id, r.type_mouvement, r.quantite, r.solde_apres, r.patient_id, r.medecin_id, r.ordonnance_id,
           r.utilisateur_id, r.cree_le, r.mouvement_id, r.reference, r.porteur_nom, r.porteur_adresse, r.porteur_piece, r.numero_ordre, l.produit_id, l.numero_lot,
           CASE WHEN r.type_mouvement IN ('ouverture', 'entree', 'retour_client', 'retour_refuse', 'ecart_plus')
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
LEFT JOIN fournisseur f ON f.id = rc.fournisseur_id
$sql$;
END IF;
END $vue$;
