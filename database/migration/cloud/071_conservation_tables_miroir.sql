-- =====================================================================
-- 071 -- Conservation au central des tables miroir (décisions du titulaire du 2026-11-30, « go 071 »)
--   Objet : copies centrales des tables métier des officines (tables miroir, script 002), AU CENTRAL SEULEMENT : les bases des
--   officines ne changent pas. Les journaux chaînés (journal_vente, journal_registre_psychotrope, journal_audit) restent au script 070.
--   Décisions :
--   1. Durée : 6 ans comptés jusqu'à la fin de l'année civile, même limite que le 070 (cloud_journal_conservation_limite : 1er janvier
--      de (année courante - 6), heure d'Algérie). Une colonne de type date est lue comme ce jour à minuit, heure d'Algérie.
--   2. Mères et filles : catalogue cloud_conservation_miroir (une ligne par table miroir, toutes classées : mère, fille, gardée sans
--      limite, à vérifier, journal du 070). La fille part avec sa mère (liens constatés dans le schéma des officines) ; la date de
--      référence est celle de la mère. Une fille sans mère (lien vide) n'est jamais purgée.
--   3. Exceptions « 6 ans à partir du solde », par PRÉSENCE au central (une mère attend que ce qui la tient soit lui-même purgé) :
--      crédit patient non soldé (relevé purgé seulement jusqu'au dernier passage du solde à 0 avant la limite ; une vente qui a encore
--      un mouvement de crédit ou une imputation au central est gardée), avoir non consommé (avoir purgé seulement jusqu'au dernier
--      passage du solde d'avoir à 0 avant la limite ; vente gardée tant qu'un mouvement d'avoir la cite), part organisme non réglée
--      (vente validée avec part organisme gardée tant que son bordereau n'est pas « soldé » ou sa facture réglée depuis 6 ans),
--      facture client non réglée (reste calculé comme v_facture_client, la part réglée à crédit comptée seulement quand le crédit de la
--      vente est purgé), bordereau non soldé, chèque non remis (vente gardée tant qu'un chèque n'est pas sur une remise datée avant la
--      limite). Prêt bancaire : 6 ans après la dernière échéance et le dernier paiement. Lot et boîte épuisés : 6 ans après le dernier
--      mouvement. Le bordereau, la facture et la remise de chèques attendent que leurs ventes soient purgées ; le règlement d'un
--      grossiste attend que ses factures (réceptions) le soient. Fiches et paramètres : gardés sans limite.
--   4. Mécanisme : PAS de partition (synchro générique, ON CONFLICT (officine_id, clé)) ; purge par lots (une transaction courte par
--      appel), filles avant mères ; curseur par (officine, table) pour ne pas relire les lignes gardées ; une passe complète par table
--      et par limite (termine_pour). Index btree sur les liens des filles volumineuses et sur les colonnes lues par les exceptions,
--      créés CONCURRENTLY hors transaction (fin du script).
--   5. Verrou : purge des tables miroir FERMÉE par défaut (cloud_parametre.purge_miroir_active), distinct de celui des journaux
--      (purge_journaux_active, 070) : le titulaire ouvre l'une sans l'autre ; console --purge-miroir activer|desactiver ;
--      --purger-miroir [--simulation] ; chaque purge au journal de sécurité (miroir_purge : officine, table, fiches, lignes liées,
--      période). Verrou consultatif propre (cloud_miroir_conservation) : un seul à la fois, service ou console.
--   6. Service PurgeConservation (API centrale) : cloud_purger_miroir_auto() en janvier, après les journaux ; jamais bloquant.
--   7. Renvoi : une ligne reçue (synchro ou chargement complet) d'une table déjà purgée pour cette officine, absente du central, dont
--      l'identifiant est au plus le plus grand purgé (et, pour une mère datée, datée avant la limite de la purge ; pour une fille, dont
--      la mère est absente et purgée) est ignorée sans erreur ; comptée et tracée comme au 070 (cloud_journal_renvoi_compter,
--      cloud_journal_renvoi_ignore, journal_renvoi_ignore). Lignes absentes (sync_absente_le) : inchangé (seules les lignes présentes
--      sont marquées).
--   8. Compléments du 070 : ajout seul sur journal_audit au central (purge de conservation et effacement d'une officine partie seuls
--      permis) ; cloud_journal_purger_audit pose l'autorisation AVANT de supprimer ; droit MAINTAIN de l'API sur les trois journaux
--      (REINDEX CONCURRENTLY des index BRIN par le service après la purge de janvier).
--   Redéfinitions (gardes de rejeu ajoutées aux scripts 020, 024 et 070 ; marqueur : table cloud_miroir_ancre) :
--   cloud_maximums_officine (020 : plus grand id purgé compris), cloud_dernier_ticket (024 : plus grand ticket purgé compris),
--   cloud_integrite_verifier_tickets (070 : n° purgés non signalés manquants), cloud_journal_purger_audit (070),
--   cloud_effacement_tables_techniques (070 : cloud_miroir_ancre effacée avec une officine partie).
--   Prérequis : 070. Retour : retour/071_…_retour.sql. Idempotent. Script 073 (paiements sans vente, remises automatiques, ruptures,
--   registre gardé) : gardes de rejeu ici sur cloud_miroir_regle, cloud_purger_miroir_lot, cloud_purger_miroir_simulation,
--   cloud_miroir_renvoi_filtre et sur les règles du catalogue qu'il remplace.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.cloud_journal_ancre') IS NULL OR to_regprocedure('public.cloud_journal_conservation_limite(timestamptz)') IS NULL THEN
        RAISE EXCEPTION 'Script 070 absent : le passer avant 071. Rien n''a été modifié.';
    END IF;
    IF current_setting('server_version_num')::int < 180000 THEN
        RAISE EXCEPTION 'PostgreSQL 18 exigé. Rien n''a été modifié.';
    END IF;
    IF to_regclass('public.vente') IS NULL OR to_regclass('public.ligne_vente') IS NULL THEN
        RAISE EXCEPTION 'Tables miroir absentes (script 002). Rien n''a été modifié.';
    END IF;
END $prerequis$;

BEGIN;

-- ---- 1. Verrou (fermé par défaut) ----
ALTER TABLE cloud_parametre ADD COLUMN IF NOT EXISTS purge_miroir_active boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN cloud_parametre.purge_miroir_active IS 'Purge de conservation des tables miroir (6 ans civils) ouverte ; fermée par défaut, ouverte par --purge-miroir activer (script 071).';

-- ---- 2. Instant de référence d'une date (minuit, heure d'Algérie) ----
CREATE OR REPLACE FUNCTION cloud_conservation_instant(p date) RETURNS timestamptz
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$ SELECT p::timestamp AT TIME ZONE 'Africa/Algiers' $$;
CREATE OR REPLACE FUNCTION cloud_conservation_instant(p timestamptz) RETURNS timestamptz
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$ SELECT p $$;

-- ---- 3. Catalogue : chaque table miroir classée ----
CREATE TABLE IF NOT EXISTS cloud_conservation_miroir (
    nom_table     text    PRIMARY KEY,
    regle         text    NOT NULL CONSTRAINT ck_cloud_conservation_miroir_regle CHECK (regle IN ('mere', 'fille', 'garde', 'a_verifier', 'journal')),
    mere          text,
    lien          text,
    ordre         integer,
    colonne_date  text,
    motif         text    NOT NULL,
    CONSTRAINT ck_cloud_conservation_miroir_fille CHECK ((regle = 'fille') = (mere IS NOT NULL AND lien IS NOT NULL)),
    CONSTRAINT ck_cloud_conservation_miroir_mere CHECK ((regle = 'mere') = (ordre IS NOT NULL))
);
COMMENT ON TABLE cloud_conservation_miroir IS 'Conservation des tables miroir (script 071) : règle de chaque table (mère purgée 6 ans civils, fille partie avec sa mère, gardée sans limite, à vérifier, journal du 070) ; ordre de passage des mères ; colonne date propre (filtre de renvoi). Tenue par les scripts.';
REVOKE ALL ON cloud_conservation_miroir FROM PUBLIC;

INSERT INTO cloud_conservation_miroir (nom_table, regle, mere, lien, ordre, colonne_date, motif) VALUES
    -- Mères, dans l'ordre de passage (ce qui tient une mère passe avant elle)
    ('avoir_mouvement',            'mere', NULL, NULL,  10, 'cree_le',          'avoir du patient : purgé jusqu''au dernier passage du solde à 0 avant la limite (avoir non consommé gardé)'),
    ('credit_mouvement',           'mere', NULL, NULL,  20, 'cree_le',          'relevé de crédit : purgé jusqu''au dernier solde à 0 avant la limite (crédit non soldé gardé)'),
    ('vente',                      'mere', NULL, NULL,  30, 'date_vente',       'date_vente ; gardée tant que crédit, avoir, chèque non remis, part organisme ou facture non réglés la tiennent'),
    ('bordereau',                  'mere', NULL, NULL,  40, 'date_envoi',       'bordereau « soldé », 6 ans après le dernier versement ou rejet, après ses ventes'),
    ('facture_client',             'mere', NULL, NULL,  50, 'date_facture',     'facture réglée (reste à 0), 6 ans après le dernier règlement ou avoir, après ses ventes'),
    ('remise_cheques',             'mere', NULL, NULL,  60, 'date_remise',      'date_remise, après les ventes de ses chèques'),
    ('session_caisse',             'mere', NULL, NULL,  70, 'fermee_le',        'session fermée : fermee_le'),
    ('lot',                        'mere', NULL, NULL,  80, NULL,               'lot épuisé : 6 ans après son dernier mouvement de stock'),
    ('boite',                      'mere', NULL, NULL,  90, NULL,               'boîte sortie du stock : 6 ans après son dernier événement'),
    ('mouvement_stock',            'mere', NULL, NULL, 100, 'cree_le',          'cree_le (après les lots)'),
    ('commande_fournisseur',       'mere', NULL, NULL, 110, 'date_commande',    'date_commande'),
    ('reception',                  'mere', NULL, NULL, 120, 'date_reception',   'facture du grossiste réglée, 6 ans après le dernier règlement'),
    ('reglement_fournisseur',      'mere', NULL, NULL, 130, 'date_reglement',   'date_reglement, après les réceptions qu''il règle'),
    ('retour_fournisseur',         'mere', NULL, NULL, 140, 'cree_le',          'cree_le'),
    ('fournisseur_mouvement',      'mere', NULL, NULL, 150, 'cree_le',          'cree_le'),
    ('mouvement_tresorerie',       'mere', NULL, NULL, 160, 'date_mouvement',   'date_mouvement'),
    ('paiement_effet',             'mere', NULL, NULL, 170, 'date_paiement',    'date_paiement'),
    ('remboursement_titulaire',    'mere', NULL, NULL, 180, 'date_remboursement', 'date_remboursement'),
    ('utilisation_financement',    'mere', NULL, NULL, 190, 'date_usage',       'date_usage'),
    ('pret_bancaire',              'mere', NULL, NULL, 200, 'date_pret',        '6 ans après la dernière échéance et le dernier paiement'),
    ('inventaire',                 'mere', NULL, NULL, 210, 'termine_le',       'termine_le'),
    ('campagne_inventaire',        'mere', NULL, NULL, 220, 'cloture_le',       'cloture_le'),
    ('registre_psychotrope',       'mere', NULL, NULL, 230, 'cree_le',          'cree_le (durée légale propre À VÉRIFIER, docs/mise-en-production.md § 7.3)'),
    ('forcage_alerte_psychotrope', 'mere', NULL, NULL, 240, 'cree_le',          'cree_le (aucun lien vers le registre : daté par lui-même)'),
    ('alerte',                     'mere', NULL, NULL, 250, 'cree_le',          'alerte traitée ou résolue : dernière date (création, traitement, mise à jour)'),
    ('alerte_surveillance',        'mere', NULL, NULL, 260, 'cree_le',          'alerte traitée : dernière date'),
    ('connexion_employe',          'mere', NULL, NULL, 270, 'cree_le',          'cree_le'),
    ('demande_patient',            'mere', NULL, NULL, 280, 'cree_le',          'demande servie ou annulée : dernière date'),
    ('journal_sauvegarde',         'mere', NULL, NULL, 290, 'debut',            'dernière date (début, fin)'),
    ('sync_ordre_resultat',        'mere', NULL, NULL, 300, 'traite_le',        'résultat traité (pas « a_confirmer ») : traite_le'),
    -- Filles (lien vers la mère, constaté dans le schéma des officines)
    ('ligne_vente',                'fille', 'vente', 'vente_id', NULL, NULL, 'part avec sa vente'),
    ('paiement',                   'fille', 'vente', 'vente_id', NULL, NULL, 'part avec sa vente ; paiement sans vente (encaissement de dette) gardé : À VÉRIFIER'),
    ('annulation_vente',           'fille', 'vente', 'vente_id', NULL, NULL, 'part avec sa vente'),
    ('retour_client',              'fille', 'vente', 'vente_id', NULL, NULL, 'part avec sa vente'),
    ('retour_client_ligne',        'fille', 'retour_client', 'retour_id', NULL, NULL, 'part avec son retour'),
    ('regularisation_part_organisme', 'fille', 'vente', 'vente_id', NULL, NULL, 'part avec sa vente'),
    ('vente_chifa_facture_conflit', 'fille', 'vente', 'vente_id', NULL, NULL, 'part avec sa vente'),
    ('credit_imputation',          'fille', 'credit_mouvement', 'credit_mouvement_id', NULL, NULL, 'part avec son mouvement de crédit'),
    ('versement_bordereau',        'fille', 'bordereau', 'bordereau_id', NULL, NULL, 'part avec son bordereau'),
    ('bordereau_vente',            'fille', 'bordereau', 'bordereau_id', NULL, NULL, 'part avec son bordereau'),
    ('facture_client_ligne',       'fille', 'facture_client', 'facture_id', NULL, NULL, 'part avec sa facture'),
    ('facture_client_version',     'fille', 'facture_client', 'facture_id', NULL, NULL, 'part avec sa facture'),
    ('reglement_facture_client',   'fille', 'facture_client', 'facture_id', NULL, NULL, 'part avec sa facture'),
    ('remise_cheque_paiement',     'fille', 'remise_cheques', 'remise_id', NULL, NULL, 'part avec sa remise'),
    ('comptage_caisse',            'fille', 'session_caisse', 'session_id', NULL, NULL, 'part avec sa session'),
    ('comptage_intermediaire',     'fille', 'session_caisse', 'session_caisse_id', NULL, NULL, 'part avec sa session'),
    ('evenement_caisse',           'fille', 'session_caisse', 'session_caisse_id', NULL, NULL, 'part avec sa session ; sans session : gardé'),
    ('mouvement_tiroir',           'fille', 'session_caisse', 'session_caisse_id', NULL, NULL, 'part avec sa session ; sans session : gardé'),
    ('ecart_caisse_vu',            'fille', 'session_caisse', 'session_id', NULL, NULL, 'part avec sa session'),
    ('boite_evenement',            'fille', 'boite', 'boite_id', NULL, NULL, 'part avec sa boîte (lien constaté boite_id ; aucun lien vers mouvement_stock)'),
    ('verification_serialisation', 'fille', 'boite', 'boite_id', NULL, NULL, 'part avec sa boîte (lien constaté boite_id ; aucun lien vers mouvement_stock)'),
    ('correction_lot',             'fille', 'mouvement_stock', 'mouvement_id', NULL, NULL, 'part avec son mouvement ; sans mouvement : gardée'),
    ('ligne_commande',             'fille', 'commande_fournisseur', 'commande_id', NULL, NULL, 'part avec sa commande'),
    ('reception_ligne',            'fille', 'reception', 'reception_id', NULL, NULL, 'part avec sa réception'),
    ('comptage_reception',         'fille', 'reception', 'reception_id', NULL, NULL, 'part avec sa réception ; sans réception : gardé'),
    ('comptage_reception_ligne',   'fille', 'comptage_reception', 'comptage_id', NULL, NULL, 'part avec son comptage'),
    ('reglement_facture',          'fille', 'reglement_fournisseur', 'reglement_id', NULL, NULL, 'part avec son règlement'),
    ('ligne_retour_fournisseur',   'fille', 'retour_fournisseur', 'retour_id', NULL, NULL, 'part avec son retour'),
    ('echeance_pret',              'fille', 'pret_bancaire', 'pret_id', NULL, NULL, 'part avec son prêt'),
    ('paiement_echeance_pret',     'fille', 'echeance_pret', 'echeance_id', NULL, NULL, 'part avec son échéance'),
    ('remboursement_anticipe_pret', 'fille', 'pret_bancaire', 'pret_id', NULL, NULL, 'part avec son prêt'),
    ('ligne_inventaire',           'fille', 'inventaire', 'inventaire_id', NULL, NULL, 'part avec son inventaire'),
    ('campagne_inventaire_ligne',  'fille', 'campagne_inventaire', 'campagne_id', NULL, NULL, 'part avec sa campagne'),
    ('annulation_registre',        'fille', 'registre_psychotrope', 'registre_id', NULL, NULL, 'part avec sa ligne de registre'),
    -- Journaux chaînés (script 070)
    ('journal_vente',              'journal', NULL, NULL, NULL, NULL, 'script 070'),
    ('journal_registre_psychotrope', 'journal', NULL, NULL, NULL, NULL, 'script 070'),
    ('journal_audit',              'journal', NULL, NULL, NULL, NULL, 'script 070'),
    -- Fiches et paramètres : gardés sans limite
    ('patient',                    'garde', NULL, NULL, NULL, NULL, 'fiche (même inactive ; décision juridique à vérifier)'),
    ('produit',                    'garde', NULL, NULL, NULL, NULL, 'fiche'),
    ('medecin',                    'garde', NULL, NULL, NULL, NULL, 'fiche'),
    ('fournisseur',                'garde', NULL, NULL, NULL, NULL, 'fiche'),
    ('utilisateur',                'garde', NULL, NULL, NULL, NULL, 'fiche'),
    ('client_facture',             'garde', NULL, NULL, NULL, NULL, 'fiche'),
    ('emplacement',                'garde', NULL, NULL, NULL, NULL, 'fiche'),
    ('pharmacie',                  'garde', NULL, NULL, NULL, NULL, 'fiche'),
    ('role',                       'garde', NULL, NULL, NULL, NULL, 'paramètre (role*)'),
    ('role_permission',            'garde', NULL, NULL, NULL, NULL, 'paramètre (role*)'),
    ('compte_tresorerie',          'garde', NULL, NULL, NULL, NULL, 'fiche (compte_*)'),
    ('compte_carte_periode',       'garde', NULL, NULL, NULL, NULL, 'paramètre (compte_*)'),
    ('compteur_ticket',            'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('credit_ouverture',           'garde', NULL, NULL, NULL, NULL, 'fiche'),
    ('cloture_fiscale',            'garde', NULL, NULL, NULL, NULL, 'clôture fiscale (ajout seul)'),
    ('sceau_integrite',            'garde', NULL, NULL, NULL, NULL, 'sceau (ajout seul)'),
    ('verification_integrite',     'garde', NULL, NULL, NULL, NULL, 'vérification (ajout seul)'),
    ('integrite_prise_acte',       'garde', NULL, NULL, NULL, NULL, 'prise d''acte d''intégrité'),
    ('reglage_mutualise',          'garde', NULL, NULL, NULL, NULL, 'réglage'),
    ('regle_alerte_psychotrope',   'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('motif_reglable',             'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('reseau_adhesion',            'garde', NULL, NULL, NULL, NULL, 'paramètre (reseau_*)'),
    ('reseau_exception',           'garde', NULL, NULL, NULL, NULL, 'paramètre (reseau_*)'),
    ('chifa_code_produit',         'garde', NULL, NULL, NULL, NULL, 'référentiel'),
    ('produit_indication',         'garde', NULL, NULL, NULL, NULL, 'référentiel'),
    ('substitution_liste_blanche', 'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('catalogue_grossiste',        'garde', NULL, NULL, NULL, NULL, 'référentiel du grossiste (dernier état)'),
    ('correspondance_echeancier',  'garde', NULL, NULL, NULL, NULL, 'paramètre d''import (clé compte_id, aucun lien vers un prêt)'),
    ('correspondance_echeancier_preteur', 'garde', NULL, NULL, NULL, NULL, 'paramètre d''import (clé preteur, aucun lien vers un prêt)'),
    ('parametre_alerte',           'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('parametre_caisse',           'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('parametre_fiscal',           'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('parametre_formulaire_sms',   'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('parametre_inventaire',       'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('parametre_notification',     'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('parametre_rapport',          'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('parametre_sauvegarde',       'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('parametre_serialisation',    'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('parametre_substitution',     'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('parametre_surveillance',     'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    ('parametre_tracabilite',      'garde', NULL, NULL, NULL, NULL, 'paramètre'),
    -- Hors de la liste validée : gardées en attendant une décision
    ('remise_automatique',         'a_verifier', NULL, NULL, NULL, NULL, 'remise automatique terminée (date_fin) : ni dans la liste à purger ni dans les fiches'),
    ('rupture_grossiste',          'a_verifier', NULL, NULL, NULL, NULL, 'historique des ruptures (debut, fin) : ni dans la liste à purger ni dans les fiches')
ON CONFLICT (nom_table) DO UPDATE SET regle = EXCLUDED.regle, mere = EXCLUDED.mere, lien = EXCLUDED.lien, ordre = EXCLUDED.ordre,
    colonne_date = EXCLUDED.colonne_date, motif = EXCLUDED.motif
-- Garde de rejeu (2026-11-30) : règles de ces tables remplacées par le script 073 ; rejouer ce script après 073 ne les ramène pas en
-- arrière (marqueur : colonne cloud_conservation_miroir.ordre_sans_mere, posée par 073)
WHERE NOT (cloud_conservation_miroir.nom_table IN ('paiement', 'remise_cheques', 'remise_automatique', 'rupture_grossiste', 'registre_psychotrope',
                                                   'annulation_registre', 'forcage_alerte_psychotrope', 'journal_registre_psychotrope')
           AND EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = to_regclass('public.cloud_conservation_miroir') AND attname = 'ordre_sans_mere' AND NOT attisdropped));

-- ---- 4. Ancres (par officine et table) : plus grand id purgé, limite, cumul, campagne en cours (aucun droit direct) ----
CREATE TABLE IF NOT EXISTS cloud_miroir_ancre (
    officine_id      uuid        NOT NULL,
    nom_table        text        NOT NULL,
    id_max           bigint,
    purge_avant      timestamptz,
    lignes_purgees   bigint      NOT NULL DEFAULT 0 CONSTRAINT ck_cloud_miroir_ancre_lignes CHECK (lignes_purgees >= 0),
    ticket_max       bigint,
    campagne_limite  timestamptz,
    curseur          bigint,
    campagne_meres   bigint      NOT NULL DEFAULT 0 CONSTRAINT ck_cloud_miroir_ancre_meres CHECK (campagne_meres >= 0),
    campagne_lignes  bigint      NOT NULL DEFAULT 0 CONSTRAINT ck_cloud_miroir_ancre_campagne CHECK (campagne_lignes >= 0),
    campagne_du      timestamptz,
    campagne_au      timestamptz,
    termine_pour     timestamptz,
    purge_le         timestamptz,
    PRIMARY KEY (officine_id, nom_table)
);
COMMENT ON TABLE cloud_miroir_ancre IS 'Conservation des tables miroir (script 071) : par officine et table, plus grand id purgé (filtre de renvoi, maximums), limite de la dernière purge, cumul, plus grand ticket purgé (vente) ; campagne en cours (curseur, cumul, période) et limite de la dernière passe complète ; modifiée par la purge seulement ; aucun droit direct.';
ALTER TABLE cloud_miroir_ancre ENABLE ROW LEVEL SECURITY;
ALTER TABLE cloud_miroir_ancre FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS cloisonnement ON cloud_miroir_ancre;
-- Lecture de toutes les officines par la seule purge (réglage local à sa transaction ; aucun autre rôle n'a de droit sur la table)
CREATE POLICY cloisonnement ON cloud_miroir_ancre
    USING (officine_id = cloud_officine_courante() OR coalesce(current_setting('cloud.miroir_purge_globale', true), '') = 'oui')
    WITH CHECK (officine_id = cloud_officine_courante());
REVOKE ALL ON cloud_miroir_ancre FROM PUBLIC;
DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON cloud_miroir_ancre FROM %I', r);
            EXECUTE format('REVOKE ALL ON cloud_conservation_miroir FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- Garde : écrite par la purge seulement (réglage cloud.miroir_purge) ; effacement d'une officine partie (021) seul
CREATE OR REPLACE FUNCTION cloud_miroir_ancre_garde() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF cloud_effacement_officine_en_cours(OLD.officine_id) THEN RETURN OLD; END IF;
    ELSIF coalesce(current_setting('cloud.miroir_purge', true), '') = NEW.officine_id::text THEN
        RETURN NEW;
    END IF;
    RAISE EXCEPTION 'cloud_miroir_ancre : modifiée par la purge de conservation seulement (script 071)';
END $$;
DROP TRIGGER IF EXISTS trg_cloud_miroir_ancre_garde ON cloud_miroir_ancre;
CREATE TRIGGER trg_cloud_miroir_ancre_garde BEFORE INSERT OR UPDATE OR DELETE ON cloud_miroir_ancre FOR EACH ROW EXECUTE FUNCTION cloud_miroir_ancre_garde();
DROP TRIGGER IF EXISTS trg_cloud_miroir_ancre_non_vidable ON cloud_miroir_ancre;
CREATE TRIGGER trg_cloud_miroir_ancre_non_vidable BEFORE TRUNCATE ON cloud_miroir_ancre FOR EACH STATEMENT EXECUTE FUNCTION cloud_ajout_seul();

-- ---- 5. Soldes calculés au central (mêmes règles que les vues de l'officine, sur les lignes présentes) ----
-- Crédit accordé d'une vente (v_credit_accorde de l'officine) ; 0 si aucun
-- Garde de rejeu (2026-12-16) : définition remplacée par le script 142 (chèque impayé rattaché à la vente) ; rejouer ce script après 142
-- ne la ramène pas en arrière (marqueur : corps de la fonction qui lit cheque_impaye_vente).
DO $rejeu142$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE oid = to_regprocedure('public.cloud_miroir_credit_accorde(uuid,bigint)') AND prosrc LIKE '%cheque_impaye_vente%') THEN
        RAISE NOTICE 'cloud_miroir_credit_accorde : définition plus récente (script 142) gardée';
    ELSE
        EXECUTE $def142$
CREATE OR REPLACE FUNCTION cloud_miroir_credit_accorde(p_off uuid, p_vente bigint) RETURNS numeric
LANGUAGE sql STABLE AS $$
    WITH v AS (SELECT x.statut, x.patient_id FROM vente x WHERE x.officine_id = p_off AND x.id = p_vente),
         r AS (SELECT coalesce(sum(rc.dette_avoir_retenu), 0) AS retenue, coalesce(sum(rc.montant_rembourse), 0) AS rembourse
               FROM retour_client rc WHERE rc.officine_id = p_off AND rc.vente_id = p_vente),
         m AS (SELECT coalesce((SELECT sum(p.montant) FROM paiement p WHERE p.officine_id = p_off AND p.vente_id = p_vente AND p.mode = 'credit'), 0)
                    + coalesce((SELECT sum(g.montant_patient) FROM regularisation_part_organisme g WHERE g.officine_id = p_off AND g.vente_id = p_vente
                                AND g.sort = 'charge_patient' AND g.statut = 'active'), 0)
                    + coalesce((SELECT sum(b.montant_rejete) FROM bordereau_vente b WHERE b.officine_id = p_off AND b.vente_id = p_vente AND b.suite = 'patient'), 0)
                    + (SELECT retenue FROM r) AS montant,
                      EXISTS (SELECT 1 FROM paiement p WHERE p.officine_id = p_off AND p.vente_id = p_vente AND p.mode = 'credit') AS a_credit)
    SELECT greatest(coalesce(CASE
        WHEN v.patient_id IS NULL THEN 0
        WHEN v.statut = 'validee' THEN m.montant - CASE WHEN m.a_credit THEN (SELECT rembourse FROM r)
            ELSE coalesce((SELECT sum(rl.montant_regularisation) FROM retour_client rc JOIN retour_client_ligne rl ON rl.officine_id = rc.officine_id AND rl.retour_id = rc.id
                           WHERE rc.officine_id = p_off AND rc.vente_id = p_vente), 0) END
        WHEN v.statut = 'annulee' THEN (SELECT retenue FROM r)
        ELSE 0 END, 0), 0)
    FROM v, m
$$
$def142$;
    END IF;
END $rejeu142$;

-- Instant où une facture client est réglée (reste à 0, calcul de v_facture_client) ; NULL si elle ne l'est pas ou est absente.
-- La part réglée à crédit d'une vente n'est comptée que si son crédit est purgé (soldé avant la limite) : sinon la facture reste due.
CREATE OR REPLACE FUNCTION cloud_miroir_facture_soldee_le(p_off uuid, p_facture bigint) RETURNS timestamptz
LANGUAGE sql STABLE AS $$
    SELECT CASE WHEN (CASE WHEN f.type = 'avoir' OR f.statut = 'remplacee' THEN 0
                           ELSE f.montant_ttc - coalesce(f.deja_paye, 0)
                                - coalesce((SELECT sum(a.montant_ttc - coalesce(a.part_credit, 0)) FROM facture_client a
                                            WHERE a.officine_id = p_off AND a.facture_origine_id = f.id AND a.type = 'avoir'), 0)
                                - coalesce((SELECT sum(r.montant - coalesce(r.part_credit, 0)) FROM reglement_facture_client r
                                            WHERE r.officine_id = p_off AND r.facture_id = f.id), 0)
                                - coalesce((SELECT sum(CASE WHEN EXISTS (SELECT 1 FROM credit_mouvement c WHERE c.officine_id = p_off AND c.vente_id = l.vente_id)
                                                              OR EXISTS (SELECT 1 FROM credit_imputation c WHERE c.officine_id = p_off AND c.vente_id = l.vente_id)
                                                            THEN 0 ELSE cloud_miroir_credit_accorde(p_off, l.vente_id) END)
                                            FROM (SELECT DISTINCT fl.vente_id FROM facture_client_ligne fl WHERE fl.officine_id = p_off AND fl.facture_id = f.id
                                                  AND fl.part = 'patient' AND fl.vente_id IS NOT NULL) l), 0) END) <= 0
                THEN greatest(cloud_conservation_instant(f.date_facture), f.cree_le,
                              (SELECT max(cloud_conservation_instant(a.date_facture)) FROM facture_client a
                               WHERE a.officine_id = p_off AND a.facture_origine_id = f.id AND a.type = 'avoir'),
                              (SELECT max(cloud_conservation_instant(m.date_mouvement)) FROM reglement_facture_client r
                               JOIN mouvement_tresorerie m ON m.officine_id = r.officine_id AND m.id = r.mouvement_id
                               WHERE r.officine_id = p_off AND r.facture_id = f.id)) END
    FROM facture_client f WHERE f.officine_id = p_off AND f.id = p_facture
$$;

-- Instant où un bordereau est soldé (statut « solde ») : dernier dépôt, versement, rejet ou suite ; NULL sinon
CREATE OR REPLACE FUNCTION cloud_miroir_bordereau_solde_le(p_off uuid, p_bordereau bigint) RETURNS timestamptz
LANGUAGE sql STABLE AS $$
    SELECT CASE WHEN b.statut = 'solde' THEN greatest(cloud_conservation_instant(b.date_envoi), b.depose_le,
        (SELECT max(greatest(v.rejete_le, v.suite_le)) FROM bordereau_vente v WHERE v.officine_id = p_off AND v.bordereau_id = b.id),
        (SELECT max(cloud_conservation_instant(m.date_mouvement)) FROM versement_bordereau x
         JOIN mouvement_tresorerie m ON m.officine_id = x.officine_id AND m.id = x.mouvement_id
         WHERE x.officine_id = p_off AND x.bordereau_id = b.id)) END
    FROM bordereau b WHERE b.officine_id = p_off AND b.id = p_bordereau
$$;

-- ---- 6. Règle de chaque mère ----
-- mode « curseur » : fenêtre de lignes (id > curseur, filtre rapide), puis condition complète sur la fenêtre ; « patient » (avoirs) ;
-- « direct » (clé non entière : tout ce qui passe le filtre est purgé). $OFF = officine, $LIM = limite (timestamptz).
-- Garde de rejeu (2026-11-30) : définition remplacée par le script 073 ; rejouer ce script après 073 ne la ramène pas en arrière
-- (marqueur : colonne cloud_conservation_miroir.ordre_sans_mere, posée par 073). Même garde pour la simulation, le lot et le renvoi.
DO $rejeu073$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = to_regclass('public.cloud_conservation_miroir') AND attname = 'ordre_sans_mere' AND NOT attisdropped) THEN
        RAISE NOTICE 'cloud_miroir_regle : définition plus récente (script 073) gardée';
    ELSE
        EXECUTE $def073$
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
        prefiltre := 'cloud_conservation_instant(x.date_remise) < $LIM'; reference := 'cloud_conservation_instant(x.date_remise)';
        condition := $c$NOT EXISTS (SELECT 1 FROM remise_cheque_paiement r JOIN paiement p ON p.officine_id = r.officine_id AND p.id = r.paiement_id
                                    WHERE r.officine_id = $OFF AND r.remise_id = x.id AND p.vente_id IS NOT NULL)$c$;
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
    ELSE
        RAISE EXCEPTION 'Table mère sans règle de conservation : %', p_table USING ERRCODE = 'P0001';
    END CASE;
END $$;
$def073$;
    END IF;
END $rejeu073$;

-- ---- 7. Suppression d'un ensemble de lignes et de leurs filles (filles d'abord), ancres de chaque table mises à jour ----
CREATE OR REPLACE FUNCTION cloud_miroir_supprimer(p_off uuid, p_table text, p_ids bigint[], p_limite timestamptz) RETURNS bigint
LANGUAGE plpgsql AS $$
DECLARE f record; v_f bigint[]; n bigint; v_m bigint; v_total bigint := 0;
BEGIN
    IF p_ids IS NULL OR cardinality(p_ids) = 0 THEN RETURN 0; END IF;
    FOR f IN SELECT c.nom_table, c.lien, (t.cle = ARRAY['id']) AS par_id FROM cloud_conservation_miroir c JOIN cloud_table_miroir t ON t.nom_table = c.nom_table
             WHERE c.regle = 'fille' AND c.mere = p_table AND to_regclass('public.' || quote_ident(c.nom_table)) IS NOT NULL ORDER BY c.nom_table LOOP
        IF f.par_id THEN
            EXECUTE format('SELECT array_agg(x.id) FROM public.%I x JOIN unnest($2::bigint[]) k(v) ON x.%I = k.v WHERE x.officine_id = $1', f.nom_table, f.lien)
                INTO v_f USING p_off, p_ids;
            v_total := v_total + cloud_miroir_supprimer(p_off, f.nom_table, v_f, p_limite);
        ELSE
            EXECUTE format('WITH d AS (DELETE FROM public.%I x USING unnest($2::bigint[]) k(v) WHERE x.officine_id = $1 AND x.%I = k.v RETURNING 1) SELECT count(*) FROM d',
                           f.nom_table, f.lien) INTO n USING p_off, p_ids;
            IF n > 0 THEN
                INSERT INTO cloud_miroir_ancre AS a (officine_id, nom_table, purge_avant, lignes_purgees, purge_le)
                VALUES (p_off, f.nom_table, p_limite, n, now())
                ON CONFLICT (officine_id, nom_table) DO UPDATE SET purge_avant = greatest(a.purge_avant, EXCLUDED.purge_avant),
                    lignes_purgees = a.lignes_purgees + EXCLUDED.lignes_purgees, purge_le = now();
                v_total := v_total + n;
            END IF;
            PERFORM set_config('cloud.miroir_ancre_' || f.nom_table, '', true);
        END IF;
    END LOOP;
    EXECUTE format('WITH d AS (DELETE FROM public.%I x USING unnest($2::bigint[]) k(v) WHERE x.officine_id = $1 AND x.id = k.v RETURNING x.id) SELECT count(*), max(d.id) FROM d',
                   p_table) INTO n, v_m USING p_off, p_ids;
    IF n > 0 THEN
        INSERT INTO cloud_miroir_ancre AS a (officine_id, nom_table, id_max, purge_avant, lignes_purgees, purge_le)
        VALUES (p_off, p_table, v_m, p_limite, n, now())
        ON CONFLICT (officine_id, nom_table) DO UPDATE SET id_max = greatest(a.id_max, EXCLUDED.id_max), purge_avant = greatest(a.purge_avant, EXCLUDED.purge_avant),
            lignes_purgees = a.lignes_purgees + EXCLUDED.lignes_purgees, purge_le = now();
    END IF;
    PERFORM set_config('cloud.miroir_ancre_' || p_table, '', true);
    RETURN v_total + n;
END $$;

-- Même parcours, en comptant seulement (simulation)
CREATE OR REPLACE FUNCTION cloud_miroir_compter(p_off uuid, p_table text, p_ids bigint[]) RETURNS bigint
LANGUAGE plpgsql STABLE AS $$
DECLARE f record; v_f bigint[]; n bigint; v_total bigint := 0;
BEGIN
    IF p_ids IS NULL OR cardinality(p_ids) = 0 THEN RETURN 0; END IF;
    FOR f IN SELECT c.nom_table, c.lien, (m.cle = ARRAY['id']) AS par_id FROM cloud_conservation_miroir c JOIN cloud_table_miroir m ON m.nom_table = c.nom_table
             WHERE c.regle = 'fille' AND c.mere = p_table AND to_regclass('public.' || quote_ident(c.nom_table)) IS NOT NULL ORDER BY c.nom_table LOOP
        IF f.par_id THEN
            EXECUTE format('SELECT array_agg(x.id) FROM public.%I x JOIN unnest($2::bigint[]) k(v) ON x.%I = k.v WHERE x.officine_id = $1', f.nom_table, f.lien)
                INTO v_f USING p_off, p_ids;
            v_total := v_total + coalesce(cardinality(v_f), 0) + cloud_miroir_compter(p_off, f.nom_table, v_f);
        ELSE
            EXECUTE format('SELECT count(*) FROM public.%I x JOIN unnest($2::bigint[]) k(v) ON x.%I = k.v WHERE x.officine_id = $1', f.nom_table, f.lien)
                INTO n USING p_off, p_ids;
            v_total := v_total + n;
        END IF;
    END LOOP;
    RETURN v_total;
END $$;

-- ---- 8. Un lot d'une table mère pour une officine (transaction de l'appelant) ----
-- examinees : lignes lues dans la fenêtre (0 = passe terminée) ; meres : lignes de la table purgées ; lignes : avec leurs filles.
CREATE OR REPLACE FUNCTION cloud_miroir_purger_table(p_off uuid, p_table text, p_limite timestamptz, p_taille integer,
    OUT examinees bigint, OUT meres bigint, OUT lignes bigint, OUT du timestamptz, OUT au timestamptz, OUT termine boolean)
LANGUAGE plpgsql AS $$
DECLARE
    g       record;
    a       cloud_miroir_ancre;
    v_cur   bigint;
    v_fen   bigint[];
    v_ids   bigint[];
    v_max   bigint;
    v_tk    bigint;
    v_pref  text;
BEGIN
    examinees := 0; meres := 0; lignes := 0; termine := false;
    SELECT * INTO g FROM cloud_miroir_regle(p_table);
    g.prefiltre := replace(replace(g.prefiltre, '$OFF', '$1'), '$LIM', '$4');
    PERFORM set_config('cloud.miroir_purge', p_off::text, true);
    SELECT * INTO a FROM cloud_miroir_ancre x WHERE x.officine_id = p_off AND x.nom_table = p_table FOR UPDATE;
    v_cur := CASE WHEN a.campagne_limite IS NOT DISTINCT FROM p_limite THEN a.curseur END;
    IF g.mode = 'curseur' THEN
        EXECUTE format('SELECT array_agg(q.id ORDER BY q.id), max(q.id) FROM (SELECT x.id FROM public.%I x WHERE x.officine_id = $1 AND x.id > $2 AND (%s)
                        ORDER BY x.id LIMIT $3) q', p_table, g.prefiltre)
            INTO v_fen, v_max USING p_off, coalesce(v_cur, -9223372036854775808), p_taille, p_limite;
        examinees := coalesce(cardinality(v_fen), 0);
        IF examinees > 0 THEN
            EXECUTE format('SELECT array_agg(x.id), min(q.r), max(q.r) FROM public.%I x JOIN unnest($2::bigint[]) k(v) ON x.id = k.v,
                            LATERAL (SELECT (%s)::timestamptz AS r) q WHERE x.officine_id = $1 AND (%s) AND (%s)',
                           p_table, replace(replace(g.reference, '$OFF', '$1'), '$LIM', '$3'),
                           replace(replace(g.prefiltre, '$1', '$1'), '$4', '$3'), replace(replace(g.condition, '$OFF', '$1'), '$LIM', '$3'))
                INTO v_ids, du, au USING p_off, v_fen, p_limite;
        END IF;
    ELSIF g.mode = 'patient' THEN
        -- Avoirs : préfixe entier de chaque patient (jusqu'au dernier passage du solde à 0, toutes ses lignes datées avant la limite),
        -- p_taille patients au plus ; une suppression partielle fausserait les soldes suivants
        EXECUTE $q$WITH s AS (SELECT a.id, a.patient_id, a.cree_le,
                                     sum(CASE WHEN a.sens = 'credit' THEN a.montant ELSE -a.montant END) OVER w AS solde,
                                     max(a.cree_le) OVER w AS dernier, bool_or(a.cree_le IS NULL) OVER w AS sans_date
                              FROM avoir_mouvement a WHERE a.officine_id = $1 AND a.patient_id IS NOT NULL
                              WINDOW w AS (PARTITION BY a.patient_id ORDER BY a.id)),
                        z AS (SELECT s.patient_id, max(s.id) AS za FROM s WHERE s.solde = 0 AND s.dernier < $2 AND NOT s.sans_date
                              GROUP BY s.patient_id ORDER BY s.patient_id LIMIT $3)
                   SELECT array_agg(s.id), min(s.cree_le), max(s.cree_le) FROM s JOIN z ON z.patient_id = s.patient_id AND s.id <= z.za$q$
            INTO v_ids, du, au USING p_off, p_limite, p_taille;
        examinees := coalesce(cardinality(v_ids), 0);
    ELSE
        -- Clé non entière (sync_ordre_resultat) : tout ce qui passe le filtre est purgé, p_taille au plus
        EXECUTE format('WITH d AS (DELETE FROM public.%1$I r WHERE r.officine_id = $1 AND r.ctid = ANY (ARRAY(SELECT x.ctid FROM public.%1$I x
                        WHERE x.officine_id = $1 AND (%2$s) LIMIT $3)) RETURNING (%3$s)::timestamptz AS le)
                        SELECT count(*), min(d.le), max(d.le) FROM d', p_table, g.prefiltre, replace(g.reference, 'x.', 'r.'))
            INTO examinees, du, au USING p_off, NULL::bigint, p_taille, p_limite;
        meres := examinees; lignes := examinees;
        IF lignes > 0 THEN
            INSERT INTO cloud_miroir_ancre AS x (officine_id, nom_table, purge_avant, lignes_purgees, purge_le)
            VALUES (p_off, p_table, p_limite, lignes, now())
            ON CONFLICT (officine_id, nom_table) DO UPDATE SET purge_avant = greatest(x.purge_avant, EXCLUDED.purge_avant),
                lignes_purgees = x.lignes_purgees + EXCLUDED.lignes_purgees, purge_le = now();
            PERFORM set_config('cloud.miroir_ancre_' || p_table, '', true);
        END IF;
    END IF;
    IF g.mode <> 'direct' AND v_ids IS NOT NULL AND cardinality(v_ids) > 0 THEN
        IF p_table = 'vente' THEN
            -- Plus grand n° de ticket purgé (préfixe du compteur reçu, « T- » par défaut ; même lecture que cloud_dernier_ticket)
            v_pref := coalesce(nullif((SELECT c.prefixe FROM compteur_ticket c WHERE c.officine_id = p_off AND c.id = 1), ''), 'T-');
            SELECT max(substr(v.numero, length(v_pref) + 1)::bigint) INTO v_tk FROM vente v JOIN unnest(v_ids) k(i) ON v.id = k.i
            WHERE v.officine_id = p_off AND left(v.numero, length(v_pref)) = v_pref AND substr(v.numero, length(v_pref) + 1) ~ '^[0-9]{1,18}$';
        END IF;
        meres := cardinality(v_ids);
        lignes := cloud_miroir_supprimer(p_off, p_table, v_ids, p_limite);
    END IF;
    termine := examinees = 0 OR (g.mode = 'direct' AND examinees < p_taille);
    INSERT INTO cloud_miroir_ancre AS x (officine_id, nom_table, ticket_max, campagne_limite, curseur, campagne_meres, campagne_lignes, campagne_du, campagne_au)
    VALUES (p_off, p_table, v_tk, p_limite, CASE WHEN g.mode = 'curseur' THEN greatest(v_cur, v_max) END, meres, lignes,
            CASE WHEN meres > 0 THEN du END, CASE WHEN meres > 0 THEN au END)
    ON CONFLICT (officine_id, nom_table) DO UPDATE SET ticket_max = greatest(x.ticket_max, EXCLUDED.ticket_max), curseur = EXCLUDED.curseur,
        campagne_meres = CASE WHEN x.campagne_limite IS NOT DISTINCT FROM EXCLUDED.campagne_limite THEN x.campagne_meres ELSE 0 END + EXCLUDED.campagne_meres,
        campagne_lignes = CASE WHEN x.campagne_limite IS NOT DISTINCT FROM EXCLUDED.campagne_limite THEN x.campagne_lignes ELSE 0 END + EXCLUDED.campagne_lignes,
        campagne_du = CASE WHEN x.campagne_limite IS NOT DISTINCT FROM EXCLUDED.campagne_limite THEN least(x.campagne_du, EXCLUDED.campagne_du) ELSE EXCLUDED.campagne_du END,
        campagne_au = CASE WHEN x.campagne_limite IS NOT DISTINCT FROM EXCLUDED.campagne_limite THEN greatest(x.campagne_au, EXCLUDED.campagne_au) ELSE EXCLUDED.campagne_au END,
        campagne_limite = EXCLUDED.campagne_limite;
    IF termine THEN
        PERFORM cloud_miroir_purge_clore(p_off, p_table, p_limite);
    END IF;
    PERFORM set_config('cloud.miroir_purge', '', true);
END $$;

-- Fin de la passe d'une table pour une officine : une ligne au journal de sécurité (si quelque chose a été purgé), campagne remise à zéro
CREATE OR REPLACE FUNCTION cloud_miroir_purge_clore(p_off uuid, p_table text, p_limite timestamptz) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE a cloud_miroir_ancre;
BEGIN
    SELECT * INTO a FROM cloud_miroir_ancre x WHERE x.officine_id = p_off AND x.nom_table = p_table;
    IF a.campagne_meres > 0 THEN
        INSERT INTO journal_securite (officine_id, evenement, detail)
        VALUES (p_off, 'miroir_purge', left(format('%s : %s fiche(s) purgée(s), %s ligne(s) avec les lignes liées, datées du %s au %s (conservation 6 ans civils : avant le %s)',
            p_table, a.campagne_meres, a.campagne_lignes, to_char(a.campagne_du AT TIME ZONE 'Africa/Algiers', 'DD/MM/YYYY'),
            to_char(a.campagne_au AT TIME ZONE 'Africa/Algiers', 'DD/MM/YYYY'), to_char(p_limite AT TIME ZONE 'Africa/Algiers', 'DD/MM/YYYY')), 500));
    END IF;
    PERFORM set_config('cloud.miroir_purge', p_off::text, true);
    UPDATE cloud_miroir_ancre x SET campagne_meres = 0, campagne_lignes = 0, campagne_du = NULL, campagne_au = NULL, curseur = NULL, termine_pour = p_limite
    WHERE x.officine_id = p_off AND x.nom_table = p_table;
END $$;

-- ---- 9. Un lot, toutes officines : la première table d'une officine dont la passe n'est pas faite pour la limite du jour ----
-- Statuts : « ferme », « deja_en_cours », « lot » (avancée : rappeler), « termine », « partiel » (verrou de ligne attendu plus de 10 s).
-- Garde de rejeu (2026-11-30) : définition remplacée par le script 073 (marqueur : colonne cloud_conservation_miroir.ordre_sans_mere).
DO $rejeu073$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = to_regclass('public.cloud_conservation_miroir') AND attname = 'ordre_sans_mere' AND NOT attisdropped) THEN
        RAISE NOTICE 'cloud_purger_miroir_lot : définition plus récente (script 073) gardée';
    ELSE
        EXECUTE $def073$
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
            -- Prochaine (officine, table) à traiter (lecture de toutes les ancres : réglage local à la transaction)
            PERFORM set_config('cloud.miroir_purge_globale', 'oui', true);
            SELECT o.id AS off, c.nom_table AS t INTO w FROM officine o CROSS JOIN cloud_conservation_miroir c
            WHERE c.regle = 'mere' AND to_regclass('public.' || quote_ident(c.nom_table)) IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM cloud_miroir_ancre a WHERE a.officine_id = o.id AND a.nom_table = c.nom_table AND a.termine_pour = v_lim)
            ORDER BY o.id, c.ordre LIMIT 1;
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
$def073$;
    END IF;
END $rejeu073$;

-- Service de fond de l'API centrale : en janvier seulement (heure d'Algérie) ; hors période : « hors_periode », rien n'est lu
CREATE OR REPLACE FUNCTION cloud_purger_miroir_auto(p_taille integer DEFAULT 5000)
RETURNS TABLE (statut text, officine_id uuid, nom_table text, meres bigint, lignes bigint, du timestamptz, au timestamptz, termine boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF NOT coalesce((SELECT p.purge_miroir_active FROM cloud_parametre p WHERE p.id = 1), false) THEN
        RETURN QUERY SELECT 'ferme'::text, NULL::uuid, NULL::text, 0::bigint, 0::bigint, NULL::timestamptz, NULL::timestamptz, true;
        RETURN;
    END IF;
    IF NOT cloud_journal_purge_periode() THEN
        RETURN QUERY SELECT 'hors_periode'::text, NULL::uuid, NULL::text, 0::bigint, 0::bigint, NULL::timestamptz, NULL::timestamptz, true;
        RETURN;
    END IF;
    RETURN QUERY SELECT * FROM cloud_purger_miroir_lot(p_taille);
END $$;

-- Simulation (console) : par officine et table mère, fiches purgeables à l'état présent, lignes liées, période, fiches datées avant la
-- limite gardées (exception, ou en attente d'une table qui passe avant : bordereau, facture, remise, règlement, lot). Rien n'est écrit.
-- Garde de rejeu (2026-11-30) : définition remplacée par le script 073 (marqueur : colonne cloud_conservation_miroir.ordre_sans_mere).
DO $rejeu073$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = to_regclass('public.cloud_conservation_miroir') AND attname = 'ordre_sans_mere' AND NOT attisdropped) THEN
        RAISE NOTICE 'cloud_purger_miroir_simulation : définition plus récente (script 073) gardée';
    ELSE
        EXECUTE $def073$
CREATE OR REPLACE FUNCTION cloud_purger_miroir_simulation()
RETURNS TABLE (officine_id uuid, nom_table text, meres bigint, lignes bigint, du timestamptz, au timestamptz, gardees bigint)
LANGUAGE plpgsql AS $$
DECLARE v_lim timestamptz := cloud_journal_conservation_limite(); o record; c record; g record; v_ids bigint[]; v_n bigint; v_old bigint;
        v_du timestamptz; v_au timestamptz;
BEGIN
    FOR o IN SELECT f.id FROM officine f ORDER BY f.id LOOP
        PERFORM set_config('app.officine_id', o.id::text, true);
        FOR c IN SELECT m.nom_table AS t FROM cloud_conservation_miroir m WHERE m.regle = 'mere' AND to_regclass('public.' || quote_ident(m.nom_table)) IS NOT NULL
                 ORDER BY m.ordre LOOP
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
$def073$;
    END IF;
END $rejeu073$;

-- Ouverture / fermeture du verrou (console, propriétaire de la base)
CREATE OR REPLACE FUNCTION cloud_regler_purge_miroir(p_active boolean) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    UPDATE cloud_parametre SET purge_miroir_active = coalesce(p_active, false) WHERE id = 1;
    INSERT INTO journal_securite (evenement, detail)
    VALUES ('reglage_purge_miroir', CASE WHEN p_active THEN 'purge de conservation des tables miroir (6 ans civils) OUVERTE'
                                         ELSE 'purge de conservation des tables miroir fermée' END);
END $$;

-- ---- 10. Renvoi d'une ligne déjà purgée : ignorée (jamais remise), comptée (cloud_journal_renvoi_compter du 070) ----
-- Ancre d'une table pour une officine, lue une fois par transaction (réglage cloud.miroir_ancre_<table>, vidé par la purge)
CREATE OR REPLACE FUNCTION cloud_miroir_ancre_lue(p_off uuid, p_table text, OUT id_max bigint, OUT purge_avant timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v text := current_setting('cloud.miroir_ancre_' || p_table, true); p text[];
BEGIN
    IF v IS NOT NULL AND v <> '' THEN
        p := string_to_array(v, '|');
        IF p[1] = p_off::text THEN
            id_max := nullif(p[2], '')::bigint; purge_avant := to_timestamp(nullif(p[3], '')::double precision);
            RETURN;
        END IF;
    END IF;
    SELECT a.id_max, a.purge_avant INTO id_max, purge_avant FROM cloud_miroir_ancre a
    WHERE a.officine_id = p_off AND a.nom_table = p_table AND a.lignes_purgees > 0;
    PERFORM set_config('cloud.miroir_ancre_' || p_table,
        format('%s|%s|%s', p_off, coalesce(id_max::text, ''), coalesce(extract(epoch FROM purge_avant)::text, '')), true);
END $$;

-- Arguments : table mère ('' pour une mère), colonne de lien, colonne date propre, type de cette date (d = date, t = horodatage)
-- Garde de rejeu (2026-11-30) : définition remplacée par le script 073 (marqueur : colonne cloud_conservation_miroir.ordre_sans_mere).
DO $rejeu073$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = to_regclass('public.cloud_conservation_miroir') AND attname = 'ordre_sans_mere' AND NOT attisdropped) THEN
        RAISE NOTICE 'cloud_miroir_renvoi_filtre : définition plus récente (script 073) gardée';
    ELSE
        EXECUTE $def073$
CREATE OR REPLACE FUNCTION cloud_miroir_renvoi_filtre() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := NEW.officine_id; an record; v jsonb; k bigint; d timestamptz; v_cle text[]; v_cond text; v_existe boolean; n bigint;
BEGIN
    IF v_off IS DISTINCT FROM cloud_officine_courante() THEN RETURN NEW; END IF;
    SELECT * INTO an FROM cloud_miroir_ancre_lue(v_off, CASE WHEN TG_ARGV[0] = '' THEN TG_TABLE_NAME ELSE TG_ARGV[0] END);
    IF an.purge_avant IS NULL THEN RETURN NEW; END IF;   -- chemin courant : rien de purgé pour cette officine
    v := to_jsonb(NEW);
    SELECT m.cle INTO v_cle FROM cloud_table_miroir m WHERE m.nom_table = TG_TABLE_NAME;
    IF TG_ARGV[0] = '' THEN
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
$def073$;
    END IF;
END $rejeu073$;

DO $declencheurs$
DECLARE c record; v_type text;
BEGIN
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
END $declencheurs$;

-- ---- 11. journal_audit du central : ajout seul (complément du 070) ----
-- Permis : purge de conservation (autorisation posée par cloud_journal_purger_audit, ligne datée avant la limite, verrou ouvert) et
-- effacement d'une officine partie (021) ; renvoi identique et marques du chargement (colonnes sync). Le reste est refusé sans erreur
-- (ligne d'origine gardée) et tracé au journal de sécurité (une fois par jour, officine et nature).
CREATE OR REPLACE FUNCTION cloud_journal_audit_ajout_seul() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_sync text[] := ARRAY['sync_epoque', 'sync_numero', 'sync_recu_le', 'sync_chargement', 'sync_absente_le']; v_evt text;
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF coalesce(current_setting('cloud.journal_purge', true), '') = format('%s|journal_audit||0', OLD.officine_id)
           AND OLD.cree_le < cloud_journal_conservation_limite()
           AND coalesce((SELECT p.purge_journaux_active FROM cloud_parametre p WHERE p.id = 1), false) THEN
            RETURN OLD;   -- purge de conservation (scripts 070 et 071)
        END IF;
        IF cloud_effacement_officine_en_cours(OLD.officine_id) THEN RETURN OLD; END IF;
        v_evt := 'journal_audit_suppression_refusee';
    ELSE
        IF to_jsonb(OLD) - v_sync = to_jsonb(NEW) - v_sync THEN RETURN NEW; END IF;
        v_evt := 'journal_audit_modification_refusee';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM journal_securite j WHERE j.officine_id = OLD.officine_id AND j.le > now() - interval '1 day' AND j.evenement = v_evt) THEN
        INSERT INTO journal_securite (officine_id, evenement, detail)
        VALUES (OLD.officine_id, v_evt, format('journal_audit : %s de la ligne %s reçue et refusée (ajout seul, script 071) ; ligne d''origine gardée',
                                                CASE TG_OP WHEN 'DELETE' THEN 'suppression' ELSE 'modification' END, OLD.id));
    END IF;
    RETURN NULL;
END $$;
DROP TRIGGER IF EXISTS trg_cloud_journal_audit_ajout_seul ON journal_audit;
CREATE TRIGGER trg_cloud_journal_audit_ajout_seul BEFORE UPDATE OR DELETE ON journal_audit FOR EACH ROW EXECUTE FUNCTION cloud_journal_audit_ajout_seul();
DROP TRIGGER IF EXISTS trg_cloud_journal_audit_non_vidable ON journal_audit;
CREATE TRIGGER trg_cloud_journal_audit_non_vidable BEFORE TRUNCATE ON journal_audit FOR EACH STATEMENT EXECUTE FUNCTION cloud_ajout_seul();

-- Un lot de journal_audit (remplace la version du 070 ; seul changement : autorisation posée AVANT la suppression, exigée par l'ajout seul)
CREATE OR REPLACE FUNCTION cloud_journal_purger_audit(p_off uuid, p_limite timestamptz, p_taille integer,
    OUT lignes bigint, OUT du timestamptz, OUT au timestamptz, OUT termine boolean)
LANGUAGE plpgsql AS $$
BEGIN
    PERFORM 1 FROM cloud_journal_ancre x WHERE x.officine_id = p_off AND x.journal = 'journal_audit' AND x.cle_chaine = '' FOR UPDATE;
    PERFORM set_config('cloud.journal_purge', format('%s|journal_audit||0', p_off), true);
    WITH d AS (DELETE FROM journal_audit r
               WHERE r.ctid = ANY (ARRAY(SELECT j.ctid FROM journal_audit j WHERE j.officine_id = p_off AND j.cree_le < p_limite LIMIT p_taille))
                 AND r.officine_id = p_off AND r.cree_le < p_limite
               RETURNING r.cree_le)
    SELECT count(*), min(d.cree_le), max(d.cree_le) INTO lignes, du, au FROM d;
    IF lignes > 0 THEN
        INSERT INTO cloud_journal_ancre AS x (officine_id, journal, cle_chaine, date_ligne, purge_avant, lignes_purgees, campagne_lignes, campagne_du, campagne_au, purge_le)
        VALUES (p_off, 'journal_audit', '', au, p_limite, lignes, lignes, du, au, now())
        ON CONFLICT (officine_id, journal, cle_chaine) DO UPDATE SET date_ligne = greatest(x.date_ligne, EXCLUDED.date_ligne),
            purge_avant = greatest(x.purge_avant, EXCLUDED.purge_avant), lignes_purgees = x.lignes_purgees + EXCLUDED.lignes_purgees,
            campagne_lignes = x.campagne_lignes + EXCLUDED.campagne_lignes, campagne_du = least(x.campagne_du, EXCLUDED.campagne_du),
            campagne_au = greatest(x.campagne_au, EXCLUDED.campagne_au), purge_le = now();
    END IF;
    PERFORM set_config('cloud.journal_purge', '', true);
    termine := lignes < p_taille;
    IF termine THEN
        PERFORM cloud_journal_purge_clore(p_off, 'journal_audit', '', p_limite);
    END IF;
END $$;

-- ---- 12. Redéfinitions : n° de tickets et identifiants purgés ----
-- Continuité des tickets (dernière définition : 070) : les n° au plus le plus grand ticket purgé ne sont plus contrôlés « manquants »
CREATE OR REPLACE FUNCTION cloud_integrite_verifier_tickets(p_complete boolean, p_delai interval) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    v_off    uuid := cloud_officine_courante();
    o        cloud_integrite_officine;
    c        record;
    v_debut  bigint;
    v_point  bigint;
    m        record;
    v_depuis timestamptz;
    v_limite timestamptz := now() - p_delai;
    v_purge  timestamptz;
    v_ticket bigint;
BEGIN
    IF to_regclass('public.compteur_ticket') IS NULL THEN RETURN; END IF;
    EXECUTE 'SELECT prefixe, dernier_numero, premier_numero_continu, mis_en_service_le FROM public.compteur_ticket WHERE officine_id = $1 AND id = 1'
        INTO c USING v_off;
    IF c IS NULL OR c.prefixe IS NULL THEN RETURN; END IF;   -- compteur pas encore reçu
    SELECT * INTO o FROM cloud_integrite_officine WHERE officine_id = v_off FOR UPDATE;
    -- Script 070 : date de la dernière ligne purgée du journal fiscal (toutes chaînes), conservation
    SELECT max(x.date_ligne) INTO v_purge FROM cloud_journal_ancre x WHERE x.officine_id = v_off AND x.journal = 'journal_vente';
    -- Script 071 : plus grand n° de ticket des ventes purgées (conservation des tables miroir)
    SELECT a.ticket_max INTO v_ticket FROM cloud_miroir_ancre a WHERE a.officine_id = v_off AND a.nom_table = 'vente';
    v_debut := CASE WHEN p_complete THEN c.premier_numero_continu ELSE greatest(c.premier_numero_continu, coalesce(o.tickets_jusqu_a, 0) + 1) END;
    v_debut := greatest(v_debut, coalesce(v_ticket, 0) + 1);
    v_point := c.dernier_numero;
    -- Numéros manquants : anomalie si un numéro plus grand est arrivé il y a plus que le délai ; sinon on attend (le point de reprise s'arrête là)
    FOR m IN
        WITH v AS (SELECT substring(x.numero FROM '^' || c.prefixe || '([0-9]+)$')::bigint AS n, x.sync_recu_le FROM vente x WHERE x.officine_id = v_off)
        SELECT s.n, (SELECT min(v.sync_recu_le) FROM v WHERE v.n > s.n) AS suivant_recu_le
        FROM generate_series(v_debut, c.dernier_numero) AS s(n)
        WHERE NOT EXISTS (SELECT 1 FROM v WHERE v.n = s.n) ORDER BY s.n
    LOOP
        IF m.suivant_recu_le IS NOT NULL AND m.suivant_recu_le < v_limite THEN
            PERFORM cloud_integrite_noter('journal_vente', 'numerotation', NULL, c.prefixe || lpad(m.n::text, greatest(6, char_length(m.n::text)), '0'),
                'ticket_manquant', format('ticket %s%s jamais reçu', c.prefixe, lpad(m.n::text, greatest(6, char_length(m.n::text)), '0')));
        ELSE
            v_point := m.n - 1;
            EXIT;
        END IF;
    END LOOP;
    -- Ventes reçues depuis le dernier contrôle (toutes si complet), plus anciennes que le délai
    v_depuis := CASE WHEN p_complete THEN '-infinity'::timestamptz ELSE coalesce(o.ventes_controlees_jusqu_au, '-infinity'::timestamptz) END;
    FOR m IN
        SELECT x.id, x.numero, x.statut, x.date_vente, substring(x.numero FROM '^' || c.prefixe || '([0-9]+)$')::bigint AS n FROM vente x
        WHERE x.officine_id = v_off AND x.sync_recu_le > v_depuis AND x.sync_recu_le <= v_limite
    LOOP
        IF m.n IS NULL THEN CONTINUE; END IF;
        IF m.n > c.dernier_numero THEN
            PERFORM cloud_integrite_noter('journal_vente', 'numerotation', NULL, m.numero, 'ticket_hors_compteur',
                format('ticket %s au-delà du compteur (%s)', m.numero, c.dernier_numero));
        END IF;
        IF m.n >= c.premier_numero_continu AND m.statut IN ('validee', 'annulee')
           AND (v_purge IS NULL OR m.date_vente IS NULL OR m.date_vente > v_purge)
           AND NOT EXISTS (SELECT 1 FROM journal_vente j WHERE j.officine_id = v_off AND j.vente_id = m.id AND j.evenement = 'vente') THEN
            PERFORM cloud_integrite_noter('journal_vente', 'numerotation', NULL, m.numero, 'vente_sans_ligne',
                format('vente %s sans ligne « vente » au journal fiscal', m.numero));
        END IF;
        IF m.statut = 'annulee'
           AND EXISTS (SELECT 1 FROM annulation_vente a WHERE a.officine_id = v_off AND a.vente_id = m.id AND a.cree_le >= c.mis_en_service_le
                       AND (v_purge IS NULL OR a.cree_le > v_purge))
           AND NOT EXISTS (SELECT 1 FROM journal_vente j WHERE j.officine_id = v_off AND j.vente_id = m.id AND j.evenement = 'annulation') THEN
            PERFORM cloud_integrite_noter('journal_vente', 'numerotation', NULL, m.numero, 'annulation_sans_ligne',
                format('vente %s annulée sans ligne « annulation » au journal fiscal', m.numero));
        END IF;
    END LOOP;
    INSERT INTO cloud_integrite_officine AS x (officine_id, tickets_jusqu_a, ventes_controlees_jusqu_au) VALUES (v_off, greatest(v_point, 0), v_limite)
    ON CONFLICT (officine_id) DO UPDATE SET tickets_jusqu_a = EXCLUDED.tickets_jusqu_a, ventes_controlees_jusqu_au = EXCLUDED.ventes_controlees_jusqu_au;
END $$;

-- Plus grand n° de ticket reçu (dernière définition : 024) : ventes présentes ou purgées (ancre de conservation)
-- Garde de rejeu (2026-12-01) : définition remplacée par le script 086 (table cloud_numero_emis) ; rejouer ce script après 086 ne la ramène
-- pas en arrière (marqueur : table cloud_numero_emis, posée par 086).
DO $rejeu086$ BEGIN
    IF to_regclass('public.cloud_numero_emis') IS NOT NULL THEN
        RAISE NOTICE 'cloud_dernier_ticket : définition plus récente (script 086) gardée';
    ELSE
        EXECUTE $def086$
CREATE OR REPLACE FUNCTION cloud_dernier_ticket() RETURNS bigint
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_officine_courante(); v_prefixe text; v bigint;
BEGIN
    IF v_off IS NULL THEN RAISE EXCEPTION 'Officine courante non posée (app.officine_id)'; END IF;
    IF to_regclass('public.vente') IS NULL THEN RETURN NULL; END IF;
    IF to_regclass('public.compteur_ticket') IS NOT NULL THEN
        EXECUTE 'SELECT prefixe FROM public.compteur_ticket WHERE officine_id = $1 AND id = 1' INTO v_prefixe USING v_off;
    END IF;
    v_prefixe := coalesce(nullif(v_prefixe, ''), 'T-');
    -- Préfixe comparé tel quel (aucune expression régulière construite avec lui), puis 1 à 18 chiffres seulement
    EXECUTE 'SELECT max(substr(numero, length($2) + 1)::bigint) FROM public.vente
             WHERE officine_id = $1 AND left(numero, length($2)) = $2 AND substr(numero, length($2) + 1) ~ ''^[0-9]{1,18}$'''
        INTO v USING v_off, v_prefixe;
    -- Script 071 : ventes purgées (conservation)
    RETURN greatest(v, (SELECT a.ticket_max FROM cloud_miroir_ancre a WHERE a.officine_id = v_off AND a.nom_table = 'vente'));
END $$;
$def086$;
    END IF;
END $rejeu086$;

-- Maximums des identifiants (dernière définition : 020) : lignes présentes, archivées ET purgées (ancres 070 et 071)
CREATE OR REPLACE FUNCTION cloud_maximums_officine()
RETURNS TABLE (nom_table text, maximum bigint)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_officine_courante(); t text; v_max bigint; v_arch bigint; v_purge bigint;
BEGIN
    IF v_off IS NULL THEN RAISE EXCEPTION 'Officine courante non posée (app.officine_id)'; END IF;
    FOR t IN SELECT m.nom_table FROM cloud_table_miroir m
             JOIN pg_attribute a ON a.attrelid = to_regclass('public.' || quote_ident(m.nom_table)) AND a.attname = 'id'
                                AND a.attnum > 0 AND NOT a.attisdropped
             WHERE m.cle = ARRAY['id'] AND a.atttypid IN ('int2'::regtype, 'int4'::regtype, 'int8'::regtype)
             ORDER BY m.nom_table LOOP
        EXECUTE format('SELECT max(id)::bigint FROM public.%I WHERE officine_id = $1', t) INTO v_max USING v_off;
        SELECT max((l.cle ->> 'id')::bigint) INTO v_arch FROM ligne_remplacee l
        WHERE l.officine_id = v_off AND l.nom_table = t AND (l.cle ->> 'id') ~ '^-?[0-9]{1,18}$';
        -- Scripts 070 et 071 : plus grand id purgé (conservation)
        v_purge := greatest((SELECT a.id_max FROM cloud_miroir_ancre a WHERE a.officine_id = v_off AND a.nom_table = t),
                            (SELECT max(j.ligne_id) FROM cloud_journal_ancre j WHERE j.officine_id = v_off AND j.journal = t));
        IF v_max IS NOT NULL OR v_arch IS NOT NULL OR v_purge IS NOT NULL THEN
            nom_table := t;
            maximum := greatest(v_max, v_arch, v_purge);
            RETURN NEXT;
        END IF;
    END LOOP;
END $$;

-- Effacement d'une officine partie (dernière liste : 070) : ancres des tables miroir comprises
-- Garde de rejeu (2026-12-01) : liste remplacée par le script 086 (table cloud_numero_emis) ; marqueur : table cloud_numero_emis.
DO $rejeu086$ BEGIN
    IF to_regclass('public.cloud_numero_emis') IS NOT NULL THEN
        RAISE NOTICE 'cloud_effacement_tables_techniques : liste plus récente (script 086) gardée';
    ELSE
        EXECUTE $def086$
CREATE OR REPLACE FUNCTION cloud_effacement_tables_techniques() RETURNS text[]
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT ARRAY['cloud_anomalie_integrite', 'cloud_integrite_sceau', 'cloud_integrite_etat', 'cloud_integrite_officine',
                 'ordre_central', 'descendant', 'officine_descendant', 'chargement', 'officine_volume_jour',
                 'cloud_journal_ancre', 'cloud_journal_renvoi_ignore', 'cloud_miroir_ancre', 'officine_epoque']
$$;
$def086$;
    END IF;
END $rejeu086$;

-- ---- 13. Droits ----
REVOKE ALL ON FUNCTION cloud_conservation_instant(date), cloud_conservation_instant(timestamptz), cloud_miroir_ancre_garde(),
    cloud_miroir_credit_accorde(uuid, bigint), cloud_miroir_facture_soldee_le(uuid, bigint), cloud_miroir_bordereau_solde_le(uuid, bigint),
    cloud_miroir_regle(text), cloud_miroir_supprimer(uuid, text, bigint[], timestamptz), cloud_miroir_compter(uuid, text, bigint[]),
    cloud_miroir_purger_table(uuid, text, timestamptz, integer), cloud_miroir_purge_clore(uuid, text, timestamptz),
    cloud_purger_miroir_lot(integer), cloud_purger_miroir_auto(integer), cloud_purger_miroir_simulation(), cloud_regler_purge_miroir(boolean),
    cloud_miroir_ancre_lue(uuid, text), cloud_miroir_renvoi_filtre(), cloud_journal_audit_ajout_seul(), cloud_journal_purger_audit(uuid, timestamptz, integer),
    cloud_integrite_verifier_tickets(boolean, interval), cloud_dernier_ticket(), cloud_maximums_officine(), cloud_effacement_tables_techniques() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_purger_miroir_auto(integer), cloud_dernier_ticket(), cloud_maximums_officine() TO pharma_cloud_api;
-- REINDEX CONCURRENTLY des index BRIN des journaux par le service après la purge de janvier (PostgreSQL 17 et plus : droit MAINTAIN)
GRANT MAINTAIN ON TABLE journal_vente, journal_registre_psychotrope, journal_audit TO pharma_cloud_api;

COMMENT ON FUNCTION cloud_purger_miroir_lot(integer) IS 'Conservation des tables miroir (script 071) : un lot de purge (6 ans civils), verrou purge_miroir_active ; rappeler tant que le statut est « lot ».';
COMMENT ON FUNCTION cloud_purger_miroir_auto(integer) IS 'Conservation des tables miroir (script 071) : purge automatique, janvier seulement, appelée par le service PurgeConservation de l''API centrale.';
COMMENT ON FUNCTION cloud_purger_miroir_simulation() IS 'Conservation des tables miroir (script 071) : simulation, par officine et table mère ; rien n''est écrit.';

-- Rejeu après le script 135 (conservation 10 ans) : les libellés « 6 ans civils » redéfinis ci-dessus redeviennent « 10 ans civils »,
-- comme le 135 les a écrits (même transformation : texte seul, logique inchangée). Marqueur : table cloud_reglage_editeur (135).
DO $rejeu135$
DECLARE f regprocedure; d text;
BEGIN
    IF to_regclass('public.cloud_reglage_editeur') IS NULL THEN RETURN; END IF;
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
             WHERE n.nspname = 'public' AND p.prokind = 'f' AND p.proname LIKE 'cloud\_%' AND p.prosrc LIKE '%6 ans civils%'
               AND p.prosrc NOT LIKE '%résumé gardé 6 ans civils%'
    LOOP
        d := pg_get_functiondef(f);
        IF d LIKE '%6 ans civils%' THEN EXECUTE replace(d, '6 ans civils', '10 ans civils'); END IF;
    END LOOP;
    RAISE NOTICE 'rejeu après le script 135 : libellés « 10 ans civils » gardés';
END $rejeu135$;

COMMIT;

-- ---- 14. Index (CONCURRENTLY, hors transaction : la synchro n'est pas bloquée pendant la construction) ----
-- Liens des filles volumineuses (suppression d'un lot de mères) et colonnes lues par les exceptions (une recherche par mère de la fenêtre).
-- Les petites tables (une ligne pour beaucoup de ventes) sont lues par la clé (officine_id, …) sans index propre : mesure du 2026-11-30,
-- docs/conception-synchronisation.md § 14.2 ter. Un index laissé invalide par un arrêt est supprimé puis reconstruit.
DO $invalides$
DECLARE i text;
BEGIN
    FOR i IN SELECT c.relname FROM pg_index x JOIN pg_class c ON c.oid = x.indexrelid
             WHERE c.relnamespace = 'public'::regnamespace AND c.relname LIKE 'ix_conservation_%' AND NOT x.indisvalid LOOP
        EXECUTE format('DROP INDEX public.%I', i);
    END LOOP;
END $invalides$;
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_ligne_vente_vente ON ligne_vente (officine_id, vente_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_paiement_vente ON paiement (officine_id, vente_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_annulation_vente_vente ON annulation_vente (officine_id, vente_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_retour_client_vente ON retour_client (officine_id, vente_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_regularisation_vente ON regularisation_part_organisme (officine_id, vente_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_credit_mouvement_vente ON credit_mouvement (officine_id, vente_id) WHERE vente_id IS NOT NULL;
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_credit_mouvement_solde ON credit_mouvement (officine_id, patient_id, id) WHERE solde_apres = 0;
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_credit_imputation_vente ON credit_imputation (officine_id, vente_id) WHERE vente_id IS NOT NULL;
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_avoir_mouvement_vente ON avoir_mouvement (officine_id, vente_id) WHERE vente_id IS NOT NULL;
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_remise_cheque_paiement ON remise_cheque_paiement (officine_id, paiement_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_bordereau_vente_bordereau ON bordereau_vente (officine_id, bordereau_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_bordereau_vente_vente ON bordereau_vente (officine_id, vente_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_facture_client_ligne_facture ON facture_client_ligne (officine_id, facture_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_facture_client_ligne_vente ON facture_client_ligne (officine_id, vente_id) WHERE vente_id IS NOT NULL;
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_mouvement_tiroir_session ON mouvement_tiroir (officine_id, session_caisse_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_evenement_caisse_session ON evenement_caisse (officine_id, session_caisse_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_mouvement_stock_lot ON mouvement_stock (officine_id, lot_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_boite_evenement_boite ON boite_evenement (officine_id, boite_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_verification_serialisation_boite ON verification_serialisation (officine_id, boite_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_ligne_commande_commande ON ligne_commande (officine_id, commande_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_reception_ligne_reception ON reception_ligne (officine_id, reception_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_reglement_facture_reception ON reglement_facture (officine_id, reception_id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_conservation_ligne_inventaire_inventaire ON ligne_inventaire (officine_id, inventaire_id);
