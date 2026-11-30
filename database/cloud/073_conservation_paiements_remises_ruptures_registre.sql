-- =====================================================================
-- 073 -- Conservation au central : paiements sans vente, remises automatiques, ruptures chez les grossistes ; registre des psychotropes
--   gardé (décisions du titulaire du 2026-11-30, « ok recommandations 071 »). AU CENTRAL SEULEMENT : les bases des officines ne changent pas.
--   Même limite que 070 et 071 (cloud_journal_conservation_limite : 1er janvier de (année courante - 6), heure d'Algérie) ; même verrou
--   (purge_miroir_active, fermé par défaut), même service (janvier), même console (--purger-miroir [--simulation]).
--   Décisions :
--   1. Paiement sans vente (paiement.vente_id vide : encaissement de dette, reçu « RC- ») : purgé 6 ans civils sur sa date cree_le, par
--      une passe propre de la table paiement (colonne ordre_sans_mere du catalogue ; un paiement de vente part toujours avec sa vente).
--      Gardé, par PRÉSENCE au central comme au 071 : tant qu'un mouvement de crédit du patient daté au plus tard du paiement est présent
--      (le crédit n'a pas été soldé après lui, avant la limite : même exception que credit_mouvement), tant qu'un mouvement d'avoir le
--      cite (avoir non consommé), et, pour un chèque, tant qu'il n'est pas sur une remise datée avant la limite (chèque non remis).
--      Passe après les avoirs (10), le crédit (20) et les ventes (30), avant la remise de chèques (60) ; la remise de chèques attend
--      désormais TOUS ses paiements (avec ou sans vente) : sa fille remise_cheque_paiement ne part jamais avant le paiement qu'elle cite.
--      Aucune clé étrangère au central (constaté) : seuls les liens logiques comptent ; avoir_mouvement et remise_cheque_paiement gardent
--      les règles du 071.
--   2. remise_automatique : purgée 6 ans civils après sa fin réelle = LEAST(date_fin, jour d'Algérie de arretee_le) ; une remise en cours
--      ou à venir n'est jamais purgée (sa fin réelle est après la limite). Aucune ligne ne la cite (aucune fille). La mutualisation du
--      central (010, 011) lit ses propres modèles et reglage_mutualise, jamais la copie remise_automatique.
--   3. rupture_grossiste : purgée 6 ans civils après fin ; rupture en cours (fin vide) toujours gardée. Les commandes saisonnières
--      (scripts officine 191, 193 ; Application/Domain RegleSaisonniere) calculent dans l'OFFICINE, sur les ruptures des 1 095 derniers
--      jours au plus ; aucun calcul du central ne lit rupture_grossiste (constaté le 2026-11-30).
--   4. Registre des psychotropes : PLUS AUCUNE PURGE tant que la durée légale n'est pas confirmée (À VÉRIFIER, docs/mise-en-production.md
--      § 7.3). Par configuration : registre_psychotrope, annulation_registre et forcage_alerte_psychotrope passent « gardés » au catalogue
--      (filtres de renvoi retirés : une ligne renvoyée est reçue normalement) ; journal_registre_psychotrope passe « gardé » et
--      cloud_journal_purge_borne (070) renvoie 0 pour un journal qui n'est pas « journal » au catalogue (rien n'est purgé, la simulation
--      compte ses lignes anciennes comme gardées ; aucune ancre n'est jamais écrite, donc aucun renvoi n'est ignoré). Le script refuse de
--      passer si le registre a déjà été purgé au central (décision à prendre, À VÉRIFIER). Réactivation : un script remet les règles au
--      catalogue et appelle cloud_conservation_miroir_appliquer().
--   5. Patients inactifs : aucun changement (fiches gardées, avis juridique à venir).
--   Redéfinitions (gardes de rejeu ajoutées aux scripts 070 et 071 ; marqueur : colonne cloud_conservation_miroir.ordre_sans_mere) :
--   cloud_journal_purge_borne (070), cloud_miroir_regle, cloud_purger_miroir_lot, cloud_purger_miroir_simulation,
--   cloud_miroir_renvoi_filtre (071) ; la mise à jour du catalogue du 071 n'écrase plus les règles du 073.
--   Index : aucun nouvel index (conditions en NOT EXISTS / EXISTS lues par anti-jointure ou par les index ix_conservation_* du 071 ;
--   mesure : lot de 5 000 paiements sans vente en 0,10 à 0,15 s, docs/conception-synchronisation.md § 14.2 quater).
--   Prérequis : 071. Retour : retour/073_…_retour.sql. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
DECLARE v_purge boolean := false; o record;
BEGIN
    IF to_regclass('public.cloud_conservation_miroir') IS NULL OR to_regprocedure('public.cloud_miroir_regle(text)') IS NULL THEN
        RAISE EXCEPTION 'Script 071 absent : le passer avant 073. Rien n''a été modifié.';
    END IF;
    IF current_setting('server_version_num')::int < 180000 THEN
        RAISE EXCEPTION 'PostgreSQL 18 exigé. Rien n''a été modifié.';
    END IF;
    -- Premier passage seulement : le registre des psychotropes ne doit avoir jamais été purgé au central (ancres du 070 et du 071)
    IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = 'public.cloud_conservation_miroir'::regclass AND attname = 'ordre_sans_mere' AND NOT attisdropped) THEN
        PERFORM set_config('cloud.miroir_purge_globale', 'oui', true);
        SELECT EXISTS (SELECT 1 FROM cloud_miroir_ancre a WHERE a.nom_table IN ('registre_psychotrope', 'annulation_registre', 'forcage_alerte_psychotrope')
                       AND a.lignes_purgees > 0) INTO v_purge;
        PERFORM set_config('cloud.miroir_purge_globale', '', true);
        FOR o IN SELECT f.id FROM officine f LOOP
            EXIT WHEN v_purge;
            PERFORM set_config('app.officine_id', o.id::text, true);
            SELECT EXISTS (SELECT 1 FROM cloud_journal_ancre a WHERE a.officine_id = o.id AND a.journal = 'journal_registre_psychotrope' AND a.lignes_purgees > 0) INTO v_purge;
        END LOOP;
        PERFORM set_config('app.officine_id', '', true);
        IF v_purge THEN
            RAISE EXCEPTION 'Script 073 refusé : le registre des psychotropes a déjà été purgé au central (ancres de conservation) ; garder le registre sans limite demande une décision du titulaire (À VÉRIFIER : lignes renvoyées, vérification de la chaîne). Rien n''a été modifié.';
        END IF;
    END IF;
END $prerequis$;

BEGIN;

-- ---- 1. Catalogue : passe propre des lignes sans mère (marqueur des gardes de rejeu de 070 et 071) ----
ALTER TABLE cloud_conservation_miroir ADD COLUMN IF NOT EXISTS ordre_sans_mere integer;
COMMENT ON COLUMN cloud_conservation_miroir.ordre_sans_mere IS 'Fille dont les lignes SANS mère (lien vide) sont purgées par une passe propre, à cet ordre de passage, sur colonne_date (script 073 : paiement sans vente).';
DO $contrainte$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public.cloud_conservation_miroir'::regclass AND conname = 'ck_cloud_conservation_miroir_sans_mere') THEN
        ALTER TABLE cloud_conservation_miroir ADD CONSTRAINT ck_cloud_conservation_miroir_sans_mere
            CHECK (ordre_sans_mere IS NULL OR (regle = 'fille' AND colonne_date IS NOT NULL));
    END IF;
END $contrainte$;

-- ---- 2. Règles du 073 ----
INSERT INTO cloud_conservation_miroir (nom_table, regle, mere, lien, ordre, colonne_date, motif, ordre_sans_mere) VALUES
    ('paiement',                   'fille', 'vente', 'vente_id', NULL, 'cree_le',
     'part avec sa vente ; sans vente (encaissement de dette) : passe propre, cree_le, gardé tant que crédit non soldé, avoir non consommé ou chèque non remis (script 073)', 35),
    ('remise_cheques',             'mere', NULL, NULL, 60, 'date_remise',       'date_remise, après les ventes et les paiements sans vente de ses chèques (script 073)', NULL),
    ('remise_automatique',         'mere', NULL, NULL, 310, 'date_fin',         'fin réelle : LEAST(date_fin, jour de arretee_le) ; en cours ou à venir gardée (script 073)', NULL),
    ('rupture_grossiste',          'mere', NULL, NULL, 320, 'fin',              'fin ; rupture en cours (fin vide) gardée (script 073)', NULL),
    ('registre_psychotrope',       'garde', NULL, NULL, NULL, NULL,             'registre des psychotropes : gardé sans limite tant que la durée légale n''est pas confirmée (À VÉRIFIER, docs/mise-en-production.md § 7.3 ; script 073)', NULL),
    ('annulation_registre',        'garde', NULL, NULL, NULL, NULL,             'annulation d''une ligne du registre : gardée comme le registre (À VÉRIFIER, § 7.3 ; script 073)', NULL),
    ('forcage_alerte_psychotrope', 'garde', NULL, NULL, NULL, NULL,             'forçage d''une alerte psychotrope : gardé comme le registre (À VÉRIFIER, § 7.3 ; script 073)', NULL),
    ('journal_registre_psychotrope', 'garde', NULL, NULL, NULL, NULL,           'journal chaîné du registre : plus purgé par le 070 tant que la durée légale n''est pas confirmée (À VÉRIFIER, § 7.3 ; script 073)', NULL)
ON CONFLICT (nom_table) DO UPDATE SET regle = EXCLUDED.regle, mere = EXCLUDED.mere, lien = EXCLUDED.lien, ordre = EXCLUDED.ordre,
    colonne_date = EXCLUDED.colonne_date, motif = EXCLUDED.motif, ordre_sans_mere = EXCLUDED.ordre_sans_mere;

-- ---- 3. Journaux chaînés (remplace la définition du 070) : un journal qui n'est pas « journal » au catalogue n'est jamais purgé ----
CREATE OR REPLACE FUNCTION cloud_journal_purge_borne(p_off uuid, p_journal text, p_cle text, p_verifie bigint) RETURNS bigint
LANGUAGE sql STABLE AS $$
    SELECT CASE WHEN EXISTS (SELECT 1 FROM cloud_conservation_miroir c WHERE c.nom_table = p_journal AND c.regle = 'journal')
           THEN least(coalesce(p_verifie, 0),
                      (SELECT min(b.rang_commun) FROM cloud_integrite_bifurcation b WHERE b.officine_id = p_off AND b.journal = p_journal AND b.cle_chaine = p_cle),
                      (SELECT min(d.rang) - 1 FROM cloud_ligne_divergente d WHERE d.officine_id = p_off AND d.nom_table = p_journal AND d.cle_chaine = p_cle))
           ELSE 0 END   -- script 073 : journal gardé (registre des psychotropes, durée légale À VÉRIFIER)
$$;

-- ---- 4. Règle de chaque table purgée (remplace la définition du 071 : paiement sans vente, remise de chèques, remises, ruptures) ----
CREATE OR REPLACE FUNCTION cloud_miroir_regle(p_table text, OUT mode text, OUT prefiltre text, OUT condition text, OUT reference text)
LANGUAGE plpgsql IMMUTABLE AS $$
BEGIN
    mode := 'curseur'; condition := 'true';
    CASE p_table
    WHEN 'avoir_mouvement' THEN
        mode := 'patient'; prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'credit_mouvement' THEN
        prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
        condition := 'x.id <= (SELECT max(z.id) FROM credit_mouvement z WHERE z.officine_id = $OFF AND z.patient_id = x.patient_id AND z.solde_apres = 0 AND z.cree_le < $LIM)';
    WHEN 'vente' THEN
        prefiltre := 'x.date_vente < $LIM'; reference := 'x.date_vente';
        condition := $c$NOT EXISTS (SELECT 1 FROM credit_mouvement c WHERE c.officine_id = $OFF AND c.vente_id = x.id)
            AND NOT EXISTS (SELECT 1 FROM credit_imputation c WHERE c.officine_id = $OFF AND c.vente_id = x.id)
            AND NOT EXISTS (SELECT 1 FROM avoir_mouvement a WHERE a.officine_id = $OFF AND a.vente_id = x.id)
            AND NOT EXISTS (SELECT 1 FROM paiement p WHERE p.officine_id = $OFF AND p.vente_id = x.id AND p.mode = 'cheque'
                            AND NOT EXISTS (SELECT 1 FROM remise_cheque_paiement r JOIN remise_cheques m ON m.officine_id = r.officine_id AND m.id = r.remise_id
                                            WHERE r.officine_id = $OFF AND r.paiement_id = p.id AND cloud_conservation_instant(m.date_remise) < $LIM))
            AND NOT EXISTS (SELECT 1 FROM facture_client_ligne l WHERE l.officine_id = $OFF AND l.vente_id = x.id
                            AND coalesce(cloud_miroir_facture_soldee_le($OFF, l.facture_id) < $LIM, false) = false)
            AND (x.statut IS DISTINCT FROM 'validee' OR coalesce(x.part_organisme, 0) <= 0
                 OR EXISTS (SELECT 1 FROM bordereau_vente b WHERE b.officine_id = $OFF AND b.vente_id = x.id AND cloud_miroir_bordereau_solde_le($OFF, b.bordereau_id) < $LIM)
                 OR (x.bordereau_id IS NOT NULL AND cloud_miroir_bordereau_solde_le($OFF, x.bordereau_id) < $LIM)
                 OR EXISTS (SELECT 1 FROM facture_client_ligne l WHERE l.officine_id = $OFF AND l.vente_id = x.id AND cloud_miroir_facture_soldee_le($OFF, l.facture_id) < $LIM))$c$;
    WHEN 'paiement' THEN
        -- Script 073 : paiement SANS vente seulement (passe propre) ; un paiement de vente part avec sa vente
        prefiltre := 'x.vente_id IS NULL AND x.cree_le < $LIM'; reference := 'x.cree_le';
        condition := $c$NOT EXISTS (SELECT 1 FROM credit_mouvement c WHERE c.officine_id = $OFF AND c.patient_id = x.patient_id AND c.cree_le <= x.cree_le)
            AND NOT EXISTS (SELECT 1 FROM avoir_mouvement a WHERE a.officine_id = $OFF AND a.paiement_id = x.id)
            AND (x.mode IS DISTINCT FROM 'cheque'
                 OR EXISTS (SELECT 1 FROM remise_cheque_paiement r JOIN remise_cheques m ON m.officine_id = r.officine_id AND m.id = r.remise_id
                            WHERE r.officine_id = $OFF AND r.paiement_id = x.id AND cloud_conservation_instant(m.date_remise) < $LIM))$c$;
    WHEN 'bordereau' THEN
        prefiltre := 'x.statut = ''solde'' AND cloud_conservation_instant(x.date_envoi) < $LIM';
        reference := 'cloud_miroir_bordereau_solde_le($OFF, x.id)';
        condition := $c$cloud_miroir_bordereau_solde_le($OFF, x.id) < $LIM
            AND NOT EXISTS (SELECT 1 FROM bordereau_vente b JOIN vente v ON v.officine_id = b.officine_id AND v.id = b.vente_id WHERE b.officine_id = $OFF AND b.bordereau_id = x.id)$c$;
    WHEN 'facture_client' THEN
        prefiltre := 'cloud_conservation_instant(x.date_facture) < $LIM';
        reference := 'cloud_miroir_facture_soldee_le($OFF, x.id)';
        condition := $c$cloud_miroir_facture_soldee_le($OFF, x.id) < $LIM
            AND NOT EXISTS (SELECT 1 FROM facture_client_ligne l JOIN vente v ON v.officine_id = l.officine_id AND v.id = l.vente_id WHERE l.officine_id = $OFF AND l.facture_id = x.id)
            AND (x.facture_origine_id IS NULL OR NOT EXISTS (SELECT 1 FROM facture_client o WHERE o.officine_id = $OFF AND o.id = x.facture_origine_id))$c$;
    WHEN 'remise_cheques' THEN
        -- Script 073 : la remise attend TOUS ses paiements (de vente, ou sans vente purgés par leur propre passe)
        prefiltre := 'cloud_conservation_instant(x.date_remise) < $LIM'; reference := 'cloud_conservation_instant(x.date_remise)';
        condition := $c$NOT EXISTS (SELECT 1 FROM remise_cheque_paiement r JOIN paiement p ON p.officine_id = r.officine_id AND p.id = r.paiement_id
                                    WHERE r.officine_id = $OFF AND r.remise_id = x.id)$c$;
    WHEN 'session_caisse' THEN prefiltre := 'x.fermee_le < $LIM'; reference := 'x.fermee_le';
    WHEN 'lot' THEN
        prefiltre := 'x.quantite_disponible <= 0';
        reference := '(SELECT max(m.cree_le) FROM mouvement_stock m WHERE m.officine_id = $OFF AND m.lot_id = x.id)';
        condition := $c$(SELECT max(m.cree_le) FROM mouvement_stock m WHERE m.officine_id = $OFF AND m.lot_id = x.id) < $LIM
            AND NOT EXISTS (SELECT 1 FROM mouvement_stock m WHERE m.officine_id = $OFF AND m.lot_id = x.id AND m.cree_le IS NULL)$c$;
    WHEN 'boite' THEN
        prefiltre := 'x.statut IS DISTINCT FROM ''en_stock''';
        reference := 'greatest(x.scannee_le, (SELECT max(e.cree_le) FROM boite_evenement e WHERE e.officine_id = $OFF AND e.boite_id = x.id))';
        condition := 'greatest(x.scannee_le, (SELECT max(e.cree_le) FROM boite_evenement e WHERE e.officine_id = $OFF AND e.boite_id = x.id)) < $LIM';
    WHEN 'mouvement_stock' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'commande_fournisseur' THEN prefiltre := 'x.date_commande < $LIM'; reference := 'x.date_commande';
    WHEN 'reception' THEN
        prefiltre := 'x.date_reception < $LIM';
        reference := $c$greatest(x.date_reception, (SELECT max(cloud_conservation_instant(g.date_reglement)) FROM reglement_facture f
            JOIN reglement_fournisseur g ON g.officine_id = f.officine_id AND g.id = f.reglement_id WHERE f.officine_id = $OFF AND f.reception_id = x.id AND g.statut = 'valide'))$c$;
        condition := $c$coalesce(x.montant_ttc, 0) - coalesce((SELECT sum(f.montant) FROM reglement_facture f JOIN reglement_fournisseur g ON g.officine_id = f.officine_id AND g.id = f.reglement_id
                                                           WHERE f.officine_id = $OFF AND f.reception_id = x.id AND g.statut = 'valide'), 0) <= 0
            AND coalesce((SELECT max(cloud_conservation_instant(g.date_reglement)) FROM reglement_facture f JOIN reglement_fournisseur g ON g.officine_id = f.officine_id AND g.id = f.reglement_id
                          WHERE f.officine_id = $OFF AND f.reception_id = x.id AND g.statut = 'valide'), '-infinity') < $LIM$c$;
    WHEN 'reglement_fournisseur' THEN
        prefiltre := 'cloud_conservation_instant(x.date_reglement) < $LIM'; reference := 'cloud_conservation_instant(x.date_reglement)';
        condition := $c$NOT EXISTS (SELECT 1 FROM reglement_facture f JOIN reception r ON r.officine_id = f.officine_id AND r.id = f.reception_id
                                    WHERE f.officine_id = $OFF AND f.reglement_id = x.id)$c$;
    WHEN 'retour_fournisseur' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'fournisseur_mouvement' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'mouvement_tresorerie' THEN prefiltre := 'cloud_conservation_instant(x.date_mouvement) < $LIM'; reference := 'cloud_conservation_instant(x.date_mouvement)';
    WHEN 'paiement_effet' THEN prefiltre := 'cloud_conservation_instant(x.date_paiement) < $LIM'; reference := 'cloud_conservation_instant(x.date_paiement)';
    WHEN 'remboursement_titulaire' THEN prefiltre := 'cloud_conservation_instant(x.date_remboursement) < $LIM'; reference := 'cloud_conservation_instant(x.date_remboursement)';
    WHEN 'utilisation_financement' THEN prefiltre := 'cloud_conservation_instant(x.date_usage) < $LIM'; reference := 'cloud_conservation_instant(x.date_usage)';
    WHEN 'pret_bancaire' THEN
        prefiltre := 'cloud_conservation_instant(x.date_pret) < $LIM';
        reference := $c$greatest(cloud_conservation_instant(x.date_pret),
            (SELECT max(cloud_conservation_instant(e.date_echeance)) FROM echeance_pret e WHERE e.officine_id = $OFF AND e.pret_id = x.id),
            (SELECT max(cloud_conservation_instant(p.date_paiement)) FROM echeance_pret e JOIN paiement_echeance_pret p ON p.officine_id = e.officine_id AND p.echeance_id = e.id
             WHERE e.officine_id = $OFF AND e.pret_id = x.id),
            (SELECT max(cloud_conservation_instant(r.date_paiement)) FROM remboursement_anticipe_pret r WHERE r.officine_id = $OFF AND r.pret_id = x.id))$c$;
        condition := reference || ' < $LIM';
    WHEN 'inventaire' THEN prefiltre := 'x.termine_le < $LIM'; reference := 'x.termine_le';
    WHEN 'campagne_inventaire' THEN prefiltre := 'x.cloture_le < $LIM'; reference := 'x.cloture_le';
    -- Registre : règle gardée pour une réactivation (gardé au catalogue par le script 073, durée légale À VÉRIFIER)
    WHEN 'registre_psychotrope' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'forcage_alerte_psychotrope' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'alerte' THEN
        prefiltre := 'x.statut IN (''traitee'', ''resolue'') AND greatest(x.cree_le, x.traitee_le, x.mise_a_jour_le) < $LIM';
        reference := 'greatest(x.cree_le, x.traitee_le, x.mise_a_jour_le)';
    WHEN 'alerte_surveillance' THEN
        prefiltre := 'x.statut = ''traitee'' AND greatest(x.cree_le, x.traitee_le, x.mise_a_jour_le) < $LIM';
        reference := 'greatest(x.cree_le, x.traitee_le, x.mise_a_jour_le)';
    WHEN 'connexion_employe' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'demande_patient' THEN
        prefiltre := 'x.statut IN (''servie'', ''annulee'') AND greatest(x.cree_le, x.prevenu_le, x.cloture_le) < $LIM';
        reference := 'greatest(x.cree_le, x.prevenu_le, x.cloture_le)';
    WHEN 'journal_sauvegarde' THEN prefiltre := 'greatest(x.debut, x.fin) < $LIM'; reference := 'greatest(x.debut, x.fin)';
    WHEN 'sync_ordre_resultat' THEN
        mode := 'direct'; prefiltre := 'x.statut IS DISTINCT FROM ''a_confirmer'' AND x.traite_le < $LIM'; reference := 'x.traite_le';
    WHEN 'remise_automatique' THEN
        -- Script 073 : fin réelle (arrêt anticipé compris, jour d'Algérie) ; une remise en cours ou à venir finit après la limite
        prefiltre := 'cloud_conservation_instant(LEAST(x.date_fin, (x.arretee_le AT TIME ZONE ''Africa/Algiers'')::date)) < $LIM';
        reference := 'cloud_conservation_instant(LEAST(x.date_fin, (x.arretee_le AT TIME ZONE ''Africa/Algiers'')::date))';
    WHEN 'rupture_grossiste' THEN
        -- Script 073 : rupture terminée ; en cours (fin vide) jamais purgée
        prefiltre := 'x.fin < $LIM'; reference := 'x.fin';
    ELSE
        RAISE EXCEPTION 'Table mère sans règle de conservation : %', p_table USING ERRCODE = 'P0001';
    END CASE;
END $$;

-- ---- 5. Un lot, toutes officines (remplace la définition du 071 : passes propres des lignes sans mère comprises) ----
CREATE OR REPLACE FUNCTION cloud_purger_miroir_lot(p_taille integer DEFAULT 5000)
RETURNS TABLE (statut text, officine_id uuid, nom_table text, meres bigint, lignes bigint, du timestamptz, au timestamptz, termine boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_lim timestamptz := cloud_journal_conservation_limite(); v_debut timestamptz := clock_timestamp(); w record; r record; v_trouve boolean;
BEGIN
    IF p_taille IS NULL OR p_taille NOT BETWEEN 1 AND 1000000 THEN
        RAISE EXCEPTION 'Taille de lot attendue entre 1 et 1 000 000 (demandé : %)', p_taille USING ERRCODE = '22023';
    END IF;
    IF NOT coalesce((SELECT p.purge_miroir_active FROM cloud_parametre p WHERE p.id = 1), false) THEN
        RETURN QUERY SELECT 'ferme'::text, NULL::uuid, NULL::text, 0::bigint, 0::bigint, NULL::timestamptz, NULL::timestamptz, true;
        RETURN;
    END IF;
    IF NOT pg_try_advisory_xact_lock(hashtextextended('cloud_miroir_conservation', 0)) THEN
        RETURN QUERY SELECT 'deja_en_cours'::text, NULL::uuid, NULL::text, 0::bigint, 0::bigint, NULL::timestamptz, NULL::timestamptz, false;
        RETURN;
    END IF;
    PERFORM set_config('lock_timeout', '10s', true);
    BEGIN
        LOOP
            -- Prochaine (officine, table) à traiter : mères et passes propres des lignes sans mère (script 073), dans l'ordre de passage
            PERFORM set_config('cloud.miroir_purge_globale', 'oui', true);
            SELECT o.id AS off, c.nom_table AS t INTO w FROM officine o CROSS JOIN cloud_conservation_miroir c
            WHERE (c.regle = 'mere' OR c.ordre_sans_mere IS NOT NULL) AND to_regclass('public.' || quote_ident(c.nom_table)) IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM cloud_miroir_ancre a WHERE a.officine_id = o.id AND a.nom_table = c.nom_table AND a.termine_pour = v_lim)
            ORDER BY o.id, coalesce(c.ordre, c.ordre_sans_mere) LIMIT 1;
            v_trouve := FOUND;
            PERFORM set_config('cloud.miroir_purge_globale', '', true);
            EXIT WHEN NOT v_trouve;
            PERFORM set_config('app.officine_id', w.off::text, true);
            SELECT * INTO r FROM cloud_miroir_purger_table(w.off, w.t, v_lim, p_taille);
            PERFORM set_config('app.officine_id', '', true);
            -- Rendre la main dès qu'un lot a été lu, ou après 2 secondes de passes vides (transaction courte)
            IF r.examinees > 0 OR clock_timestamp() - v_debut > interval '2 seconds' THEN
                RETURN QUERY SELECT 'lot'::text, w.off, w.t, r.meres, r.lignes, r.du, r.au, r.termine;
                RETURN;
            END IF;
        END LOOP;
    EXCEPTION WHEN lock_not_available THEN
        RETURN QUERY SELECT 'partiel'::text, NULL::uuid, NULL::text, 0::bigint, 0::bigint, NULL::timestamptz, NULL::timestamptz, false;
        RETURN;
    END;
    PERFORM set_config('app.officine_id', '', true);
    RETURN QUERY SELECT 'termine'::text, NULL::uuid, NULL::text, 0::bigint, 0::bigint, NULL::timestamptz, NULL::timestamptz, true;
END $$;

-- ---- 6. Simulation (remplace la définition du 071 : passes propres des lignes sans mère comprises) ----
CREATE OR REPLACE FUNCTION cloud_purger_miroir_simulation()
RETURNS TABLE (officine_id uuid, nom_table text, meres bigint, lignes bigint, du timestamptz, au timestamptz, gardees bigint)
LANGUAGE plpgsql AS $$
DECLARE v_lim timestamptz := cloud_journal_conservation_limite(); o record; c record; g record; v_ids bigint[]; v_n bigint; v_old bigint;
        v_du timestamptz; v_au timestamptz;
BEGIN
    FOR o IN SELECT f.id FROM officine f ORDER BY f.id LOOP
        PERFORM set_config('app.officine_id', o.id::text, true);
        FOR c IN SELECT m.nom_table AS t FROM cloud_conservation_miroir m
                 WHERE (m.regle = 'mere' OR m.ordre_sans_mere IS NOT NULL) AND to_regclass('public.' || quote_ident(m.nom_table)) IS NOT NULL
                 ORDER BY coalesce(m.ordre, m.ordre_sans_mere) LOOP
            SELECT * INTO g FROM cloud_miroir_regle(c.t);
            v_ids := NULL; v_du := NULL; v_au := NULL; v_n := 0;
            IF g.mode = 'patient' THEN
                EXECUTE $q$WITH s AS (SELECT a.id, a.patient_id, a.cree_le, sum(CASE WHEN a.sens = 'credit' THEN a.montant ELSE -a.montant END) OVER w AS solde,
                                             max(a.cree_le) OVER w AS dernier, bool_or(a.cree_le IS NULL) OVER w AS sans_date
                                      FROM avoir_mouvement a WHERE a.officine_id = $1 AND a.patient_id IS NOT NULL WINDOW w AS (PARTITION BY a.patient_id ORDER BY a.id)),
                                z AS (SELECT s.patient_id, max(s.id) AS za FROM s WHERE s.solde = 0 AND s.dernier < $2 AND NOT s.sans_date GROUP BY s.patient_id)
                           SELECT array_agg(s.id), min(s.cree_le), max(s.cree_le) FROM s JOIN z ON z.patient_id = s.patient_id AND s.id <= z.za$q$
                    INTO v_ids, v_du, v_au USING o.id, v_lim;
                EXECUTE 'SELECT count(*) FROM avoir_mouvement x WHERE x.officine_id = $1 AND x.cree_le < $2' INTO v_old USING o.id, v_lim;
                v_n := coalesce(cardinality(v_ids), 0);
            ELSIF g.mode = 'direct' THEN
                EXECUTE format('SELECT count(*), min((%s)::timestamptz), max((%s)::timestamptz) FROM public.%I x WHERE x.officine_id = $1 AND (%s)',
                               g.reference, g.reference, c.t, replace(g.prefiltre, '$LIM', '$2'))
                    INTO v_n, v_du, v_au USING o.id, v_lim;
                v_old := v_n;
            ELSE
                EXECUTE format('SELECT count(*) FROM public.%I x WHERE x.officine_id = $1 AND (%s)', c.t, replace(replace(g.prefiltre, '$OFF', '$1'), '$LIM', '$2'))
                    INTO v_old USING o.id, v_lim;
                IF v_old > 0 THEN
                    EXECUTE format('SELECT array_agg(x.id), min(q.r), max(q.r) FROM public.%I x, LATERAL (SELECT (%s)::timestamptz AS r) q
                                    WHERE x.officine_id = $1 AND (%s) AND (%s)', c.t, replace(replace(g.reference, '$OFF', '$1'), '$LIM', '$2'),
                                   replace(replace(g.prefiltre, '$OFF', '$1'), '$LIM', '$2'), replace(replace(g.condition, '$OFF', '$1'), '$LIM', '$2'))
                        INTO v_ids, v_du, v_au USING o.id, v_lim;
                    v_n := coalesce(cardinality(v_ids), 0);
                END IF;
            END IF;
            IF v_n > 0 OR v_old > 0 THEN
                officine_id := o.id; nom_table := c.t; meres := v_n;
                lignes := v_n + CASE WHEN g.mode = 'direct' THEN 0 ELSE cloud_miroir_compter(o.id, c.t, v_ids) END;
                du := v_du; au := v_au; gardees := greatest(v_old - v_n, 0);
                RETURN NEXT;
            END IF;
        END LOOP;
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
END $$;

-- ---- 7. Renvoi d'une ligne purgée (remplace la définition du 071 : fille sans mère purgée par sa propre passe, lue comme une mère) ----
-- Arguments : table mère ('' pour une mère), colonne de lien, colonne date propre, type de cette date (d = date, t = horodatage)
CREATE OR REPLACE FUNCTION cloud_miroir_renvoi_filtre() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := NEW.officine_id; an record; v jsonb; k bigint; d timestamptz; v_cle text[]; v_cond text; v_existe boolean; n bigint;
        v_mere boolean := TG_ARGV[0] = '';
BEGIN
    IF v_off IS DISTINCT FROM cloud_officine_courante() THEN RETURN NEW; END IF;
    -- Script 073 : fille avec une passe propre (colonne date donnée) reçue sans mère : lue comme une mère (ancre de sa table, date propre)
    IF NOT v_mere AND TG_ARGV[2] <> '' THEN
        v := to_jsonb(NEW);
        v_mere := (v ->> TG_ARGV[1]) IS NULL;
    END IF;
    SELECT * INTO an FROM cloud_miroir_ancre_lue(v_off, CASE WHEN v_mere THEN TG_TABLE_NAME ELSE TG_ARGV[0] END);
    IF an.purge_avant IS NULL THEN RETURN NEW; END IF;   -- chemin courant : rien de purgé pour cette officine
    v := coalesce(v, to_jsonb(NEW));
    SELECT m.cle INTO v_cle FROM cloud_table_miroir m WHERE m.nom_table = TG_TABLE_NAME;
    IF v_mere THEN
        -- Mère : identifiant au plus le plus grand purgé, date propre avant la limite de la purge
        IF v_cle = ARRAY['id'] THEN
            IF an.id_max IS NULL OR (v ->> 'id')::bigint > an.id_max THEN RETURN NEW; END IF;
        ELSIF TG_ARGV[2] = '' THEN
            RETURN NEW;
        END IF;
        IF TG_ARGV[2] <> '' THEN
            d := CASE TG_ARGV[3] WHEN 'd' THEN cloud_conservation_instant((v ->> TG_ARGV[2])::date) ELSE (v ->> TG_ARGV[2])::timestamptz END;
            IF d IS NULL OR d >= an.purge_avant THEN RETURN NEW; END IF;
        END IF;
    ELSE
        -- Fille : mère au plus la plus grande purgée, et absente
        k := (v ->> TG_ARGV[1])::bigint;
        IF k IS NULL OR an.id_max IS NULL OR k > an.id_max THEN RETURN NEW; END IF;
        EXECUTE format('SELECT EXISTS (SELECT 1 FROM public.%I p WHERE p.officine_id = $1 AND p.id = $2)', TG_ARGV[0]) INTO v_existe USING v_off, k;
        IF v_existe THEN RETURN NEW; END IF;
    END IF;
    -- Ligne encore présente (purge interrompue, exception) : chemin habituel
    SELECT string_agg(format('x.%I IS NOT DISTINCT FROM r.%I', c, c), ' AND ') INTO v_cond FROM unnest(v_cle) c;
    EXECUTE format('SELECT EXISTS (SELECT 1 FROM public.%1$I x, jsonb_populate_record(NULL::public.%1$I, $2) r WHERE x.officine_id = $1 AND %2$s)', TG_TABLE_NAME, v_cond)
        INTO v_existe USING v_off, v;
    IF v_existe THEN RETURN NEW; END IF;
    n := coalesce(nullif(current_setting('cloud.renvoi_ignore_' || TG_TABLE_NAME, true), ''), '0')::bigint;
    PERFORM set_config('cloud.renvoi_ignore_' || TG_TABLE_NAME, (n + 1)::text, true);
    RETURN NULL;
END $$;

-- ---- 8. Filtres de renvoi selon le catalogue : posés sur les tables purgées, retirés des autres (tables gardées, à vérifier) ----
CREATE OR REPLACE FUNCTION cloud_conservation_miroir_appliquer() RETURNS void
LANGUAGE plpgsql AS $$
DECLARE c record; v_type text;
BEGIN
    FOR c IN SELECT k.relname AS nom_table, t.tgname FROM pg_trigger t JOIN pg_class k ON k.oid = t.tgrelid AND k.relnamespace = 'public'::regnamespace
             JOIN cloud_conservation_miroir m ON m.nom_table = k.relname
             WHERE t.tgname IN ('trg_cloud_miroir_renvoi_filtre', 'trg_cloud_miroir_renvoi_compter') AND m.regle NOT IN ('mere', 'fille') LOOP
        EXECUTE format('DROP TRIGGER %I ON public.%I', c.tgname, c.nom_table);
    END LOOP;
    FOR c IN SELECT m.* FROM cloud_conservation_miroir m WHERE m.regle IN ('mere', 'fille') AND to_regclass('public.' || quote_ident(m.nom_table)) IS NOT NULL LOOP
        v_type := '';
        IF c.colonne_date IS NOT NULL THEN
            SELECT CASE WHEN a.atttypid = 'date'::regtype THEN 'd' ELSE 't' END INTO v_type FROM pg_attribute a
            WHERE a.attrelid = ('public.' || quote_ident(c.nom_table))::regclass AND a.attname = c.colonne_date AND NOT a.attisdropped;
            IF NOT FOUND THEN RAISE EXCEPTION 'Colonne date % absente de la table miroir %', c.colonne_date, c.nom_table; END IF;
        END IF;
        EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_miroir_renvoi_filtre ON public.%I', c.nom_table);
        EXECUTE format('CREATE TRIGGER trg_cloud_miroir_renvoi_filtre BEFORE INSERT ON public.%I FOR EACH ROW EXECUTE FUNCTION cloud_miroir_renvoi_filtre(%L, %L, %L, %L)',
                       c.nom_table, coalesce(c.mere, ''), coalesce(c.lien, ''), coalesce(c.colonne_date, ''), v_type);
        EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_miroir_renvoi_compter ON public.%I', c.nom_table);
        EXECUTE format('CREATE TRIGGER trg_cloud_miroir_renvoi_compter AFTER INSERT ON public.%I FOR EACH STATEMENT EXECUTE FUNCTION cloud_journal_renvoi_compter()', c.nom_table);
    END LOOP;
END $$;
DO $appliquer$ BEGIN PERFORM cloud_conservation_miroir_appliquer(); END $appliquer$;

-- ---- 9. Droits : rien de nouveau pour l'API (les définitions remplacées gardent leurs droits) ----
REVOKE ALL ON FUNCTION cloud_conservation_miroir_appliquer() FROM PUBLIC;
COMMENT ON FUNCTION cloud_conservation_miroir_appliquer() IS 'Conservation des tables miroir (script 073) : pose les filtres de renvoi sur les tables purgées du catalogue et les retire des autres ; à appeler après un changement de règle.';

COMMIT;
