-- =====================================================================
-- 252 -- Carnet automatisé des opérations (loi 18-07 art. 41 bis 3, rédaction de la loi 25-11) : motif, poste et chaînage du
-- journal des actions (journal_audit). Sous-lot 1 du lot « loi 25-11 » (décisions C1, C2, C3 du titulaire, 2026-12-13).
--   * journal_motif : référentiel des motifs (finalités du registre des traitements : délivrance, tiers payant, registre des
--     psychotropes…). Le motif n'est JAMAIS saisi à chaque opération : il est DÉDUIT de l'action (journal_motif_regle : action
--     exacte, « action:objet » pour les exports, ou préfixe « xxx% » ; la règle la plus longue l'emporte ; à défaut « non_classe »),
--     ou donné par l'écran (consultations : comptoir, fichier, factures…).
--   * journal_audit : colonnes motif_code (toujours rempli), motif_texte (motif saisi quand la loi ou le logiciel l'exige déjà :
--     copié de details.motif), poste (nom du poste de l'employé, quand l'API le connaît). Déclencheur léger, sans verrou.
--   * journal_audit_chaine : chaînage SHA-256 DIFFÉRÉ des nouvelles lignes (empreinte = sha256(représentation v1 || précédente)),
--     en ajout seul, fait par l'API chaque minute et chaque nuit (journal_audit_chainer) : aucune écriture du journal n'attend un
--     verrou (pas de ralentissement des écrans, pas d'interblocage). Les lignes écrites avant ce script restent hors chaîne
--     (parametre_carnet.chainage_depuis_id) : elles ne sont ni modifiées ni recalculées.
--   * journal_audit_verifier() : recalcule la chaîne, renvoie la première rupture et le nombre de lignes de plus d'un jour non chaînées.
--   Les nouvelles colonnes ne partent PAS au central (sync_table.colonnes_exclues : comme details) : la table miroir du central
--   ne change pas. Aucune donnée existante modifiée. Retour : retour/252_carnet_operations_motif_chainage_retour.sql (refusé dès
--   qu'une ligne du journal porte un motif). Idempotent. A exécuter après 251.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.cle_sauvegarde') IS NULL OR to_regclass('public.journal_audit') IS NULL THEN
        RAISE EXCEPTION 'Passer 251_chiffrement_sauvegardes.sql avant 252. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Référentiel des motifs ------------------------------------------------
CREATE TABLE IF NOT EXISTS journal_motif (
    code     text     PRIMARY KEY CONSTRAINT ck_journal_motif_code CHECK (code ~ '^[a-z_]{3,40}$'),
    libelle  text     NOT NULL CONSTRAINT ck_journal_motif_libelle CHECK (char_length(libelle) BETWEEN 3 AND 120),
    ordre    smallint NOT NULL DEFAULT 100
);
COMMENT ON TABLE journal_motif IS 'Script 252 : motifs du carnet des opérations (loi 18-07 art. 41 bis 3), alignés sur les finalités du registre des traitements';

INSERT INTO journal_motif (code, libelle, ordre) VALUES
    ('delivrance', 'Délivrance et suivi des patients', 10),
    ('tiers_payant', 'Tiers payant (Chifa, conventions)', 20),
    ('registre_psychotropes', 'Registre des psychotropes', 30),
    ('facturation_fiscal', 'Caisse, facturation et obligations fiscales', 40),
    ('credits', 'Crédits et avoirs des patients', 50),
    ('communication_patient', 'Avis aux patients (SMS, formulaires, rappels)', 60),
    ('gestion_patients', 'Tenue du fichier des patients et des médecins', 70),
    ('qarib', 'Application patient Qarib et vitrine', 80),
    ('stock_achats', 'Stock, achats et fournisseurs', 90),
    ('echanges_officines', 'Échanges et réseau entre officines', 100),
    ('pilotage', 'Pilotage et rapports de l''officine', 110),
    ('personnel_controle', 'Gestion du personnel et contrôle interne', 120),
    ('securite', 'Sécurité, sauvegardes et intégrité', 130),
    ('reglages', 'Réglages de l''officine', 140),
    ('transmission_central', 'Transmission au serveur central (sous-traitant)', 150),
    ('conservation', 'Conservation, anonymisation et effacement', 160),
    ('protection_donnees', 'Protection des données (carnet, droits des personnes, violations)', 170),
    ('non_classe', 'Non classé (motif à préciser)', 999)
ON CONFLICT (code) DO NOTHING;

-- ---- 2. Règles de déduction du motif ---------------------------------------------
-- cle : action exacte (« patient_cree »), action et objet d'un export (« export_donnees:registre »), ou préfixe (« vente% »)
CREATE TABLE IF NOT EXISTS journal_motif_regle (
    cle          text PRIMARY KEY CONSTRAINT ck_journal_motif_regle_cle CHECK (cle ~ '^[a-z_0-9]+(:[a-z_0-9]+)?%?$'),
    motif_code   text NOT NULL REFERENCES journal_motif (code)
);
COMMENT ON TABLE journal_motif_regle IS 'Script 252 : déduction du motif d''une action du journal (exacte, action:objet ou préfixe xxx%) ; la règle la plus longue l''emporte';
CREATE INDEX IF NOT EXISTS ix_journal_motif_regle_motif ON journal_motif_regle (motif_code);

INSERT INTO journal_motif_regle (cle, motif_code) VALUES
    -- Délivrance
    ('vente%', 'delivrance'), ('ligne_vente%', 'delivrance'), ('reste_ordonnance%', 'delivrance'), ('instance%', 'delivrance'),
    ('delivrance%', 'delivrance'), ('retour_client%', 'delivrance'), ('retour_essai', 'delivrance'), ('avoir%', 'delivrance'),
    ('don_%', 'delivrance'), ('remise_automatique%', 'delivrance'), ('remises_dons_patients_consultes', 'delivrance'),
    ('patient_historique_consulte', 'delivrance'), ('patient_ordonnance_ouverte', 'delivrance'), ('ordonnance%', 'delivrance'),
    ('demande_patient%', 'delivrance'), ('demande_malgre_stock', 'delivrance'), ('substitution%', 'delivrance'),
    -- Tiers payant
    ('chifa%', 'tiers_payant'), ('vente_chifa%', 'tiers_payant'), ('vente_droits_chifa%', 'tiers_payant'), ('bordereau%', 'tiers_payant'),
    ('facture_chifa%', 'tiers_payant'), ('droits_chifa%', 'tiers_payant'), ('volet%', 'tiers_payant'), ('majoration_chifa%', 'tiers_payant'),
    ('indicateurs_majoration%', 'tiers_payant'), ('regularisation_part_organisme', 'tiers_payant'), ('organisme%', 'tiers_payant'),
    ('centre_payeur%', 'tiers_payant'), ('rejet_chifa', 'tiers_payant'), ('ecart_prix_chifa', 'tiers_payant'), ('code_chifa%', 'tiers_payant'),
    ('catalogue_maj_volet_chifa', 'tiers_payant'), ('reste_charge%', 'tiers_payant'),
    -- Registre des psychotropes
    ('registre%', 'registre_psychotropes'), ('psychotrope%', 'registre_psychotropes'), ('forcages_psychotropes%', 'registre_psychotropes'),
    ('delivrance_psychotrope', 'registre_psychotropes'), ('export_donnees:registre', 'registre_psychotropes'),
    ('export_donnees:suivi_classe', 'registre_psychotropes'), ('produit_risque_avere_marque', 'registre_psychotropes'),
    -- Caisse, facturation, fiscal
    ('facture%', 'facturation_fiscal'), ('export_journal_fiscal', 'facturation_fiscal'), ('export_donnees:journal_fiscal', 'facturation_fiscal'),
    ('cloture%', 'facturation_fiscal'), ('session_caisse%', 'facturation_fiscal'), ('releve_caisse', 'facturation_fiscal'),
    ('ecart_caisse', 'facturation_fiscal'), ('tiroir%', 'facturation_fiscal'), ('correction_tiroir', 'facturation_fiscal'),
    ('versement_caisse%', 'facturation_fiscal'), ('remise_cheques', 'facturation_fiscal'), ('parametres_caisse', 'facturation_fiscal'),
    ('parametre_fiscal', 'facturation_fiscal'), ('droit_timbre%', 'facturation_fiscal'), ('taux_tva%', 'facturation_fiscal'),
    ('tva_sorties', 'facturation_fiscal'), ('annulations_excessives', 'facturation_fiscal'), ('mouvement_tresorerie', 'facturation_fiscal'),
    ('compte_tresorerie%', 'facturation_fiscal'), ('transfert_tresorerie', 'facturation_fiscal'), ('dette_soldee_par_facture', 'facturation_fiscal'),
    ('pret%', 'facturation_fiscal'), ('echeance%', 'facturation_fiscal'), ('traite_payee', 'facturation_fiscal'),
    ('financement%', 'facturation_fiscal'), ('titulaire_rembourse', 'facturation_fiscal'),
    -- Crédits
    ('credit%', 'credits'), ('credits%', 'credits'), ('correction_credit', 'credits'), ('reglement_credit', 'credits'), ('avoir_rembourse', 'credits'),
    ('suivi_dettes%', 'credits'), ('delai_alerte_dettes', 'credits'),
    -- Avis aux patients
    ('consentement%', 'communication_patient'), ('formulaire_sms%', 'communication_patient'), ('sms%', 'communication_patient'),
    ('demande_patient_prevenue', 'communication_patient'), ('export_donnees:rappel_lot', 'communication_patient'),
    ('export_donnees:bordereau', 'tiers_payant'), ('export_donnees:cloture_caisse', 'facturation_fiscal'),
    -- Fichier des patients et des médecins
    ('patient_%', 'gestion_patients'), ('patients_%', 'gestion_patients'), ('coordonnees_modifiees', 'gestion_patients'),
    ('medecin%', 'gestion_patients'), ('reprise_doublon_patient', 'gestion_patients'),
    -- Qarib et vitrine
    ('qarib%', 'qarib'), ('vitrine%', 'qarib'), ('patient_reservation%', 'qarib'), ('patient_retrait%', 'qarib'), ('patient_refus%', 'qarib'),
    ('patient_effacement%', 'qarib'), ('patient_ordonnance_locale%', 'qarib'), ('patient_signalement%', 'qarib'), ('patient_recours%', 'qarib'),
    ('patient_activation%', 'qarib'), ('patient_complement%', 'qarib'), ('patient_accord%', 'qarib'), ('retrait_qarib%', 'qarib'),
    -- Stock et achats
    ('produit%', 'stock_achats'), ('prix%', 'stock_achats'), ('stock%', 'stock_achats'), ('lot_%', 'stock_achats'), ('reception%', 'stock_achats'),
    ('commande%', 'stock_achats'), ('inventaire%', 'stock_achats'), ('retour_fournisseur%', 'stock_achats'), ('retour_envoye', 'stock_achats'),
    ('retour_prepare', 'stock_achats'), ('retour_refuse', 'stock_achats'), ('fournisseur%', 'stock_achats'), ('grossiste%', 'stock_achats'),
    ('reglement_grossiste%', 'stock_achats'), ('reglement_fournisseur%', 'stock_achats'), ('emplacement%', 'stock_achats'),
    ('seuil_stock', 'stock_achats'), ('catalogue%', 'stock_achats'), ('nomenclature%', 'stock_achats'), ('peremption%', 'stock_achats'),
    ('correction_entree_stock', 'stock_achats'), ('ecart_reception%', 'stock_achats'), ('ecart_inventaire%', 'stock_achats'),
    ('manquant_reception', 'stock_achats'), ('sortie_stock', 'stock_achats'), ('rappel_lot%', 'stock_achats'), ('classe%', 'stock_achats'),
    ('dci%', 'stock_achats'), ('indication%', 'stock_achats'), ('saison%', 'stock_achats'), ('comptage%', 'stock_achats'),
    ('export_donnees:inventaire_etat', 'stock_achats'), ('export_donnees:contenances', 'stock_achats'),
    -- Échanges et réseau entre officines
    ('echange%', 'echanges_officines'), ('confrere%', 'echanges_officines'), ('demande_confrere%', 'echanges_officines'),
    ('demande_recue%', 'echanges_officines'), ('refus_demande_confrere', 'echanges_officines'), ('reseau%', 'echanges_officines'),
    ('reglement_confrere', 'echanges_officines'), ('reglement_legere%', 'echanges_officines'),
    -- Pilotage
    ('export_donnees:pilotage_financier', 'pilotage'), ('export_donnees:rapport', 'pilotage'),
    -- Personnel et contrôle interne
    ('utilisateur%', 'personnel_controle'), ('employe%', 'personnel_controle'), ('droits_modifies', 'personnel_controle'),
    ('droits_role', 'personnel_controle'), ('mot_de_passe%', 'personnel_controle'), ('code_comptoir%', 'personnel_controle'),
    ('connexion%', 'personnel_controle'), ('autorisation_code', 'personnel_controle'), ('taches_laissees_poste', 'personnel_controle'),
    ('poste_%', 'securite'), ('offre%', 'reglages'), ('colonne_supprimee', 'securite'), ('remise', 'delivrance'),
    -- Sécurité
    ('sauvegarde%', 'securite'), ('reglages_sauvegarde', 'securite'), ('dossier_sauvegarde_change', 'securite'), ('restauration%', 'securite'),
    ('integrite%', 'securite'), ('sceau%', 'securite'), ('cle_sauvegarde%', 'securite'), ('copies_cle_sauvegarde%', 'securite'), ('essai_restauration%', 'securite'), ('connexion_base_externe%', 'securite'),
    ('export_jeton_delivre', 'securite'), ('export_refuse', 'securite'), ('second_serveur%', 'securite'), ('bascule%', 'securite'),
    ('super_admin%', 'securite'), ('reglages_surveillance', 'securite'), ('export_cle_scellement', 'securite'),
    -- Réglages
    ('pharmacie_modifiee', 'reglages'), ('parametre%', 'reglages'), ('reglages%', 'reglages'), ('seuils%', 'reglages'),
    ('destinataire%', 'reglages'), ('motif_reglable', 'reglages'), ('registre_legal_reglages', 'registre_psychotropes'),
    -- Serveur central
    ('ordre_central%', 'transmission_central'), ('sync%', 'transmission_central'), ('transmission_central%', 'transmission_central'),
    -- Conservation
    ('anonymisation%', 'conservation'), ('patients_anonymises', 'conservation'), ('purge%', 'conservation'),
    -- Protection des données
    ('droit_personne%', 'protection_donnees'), ('carnet%', 'protection_donnees'), ('violation%', 'protection_donnees'),
    ('registre_traitements%', 'protection_donnees'), ('journal_actions_consulte', 'protection_donnees'),
    ('export_nominatif:reprise_rapport', 'gestion_patients'), ('export_nominatif:bordereau_chifa', 'tiers_payant'),
    ('export_nominatif:releve_credit', 'credits'), ('export_nominatif:recu_credit', 'credits')
ON CONFLICT (cle) DO NOTHING;

-- Motif d'une action (règle la plus longue : exacte, puis action:objet, puis préfixe) ; « non_classe » à défaut
CREATE OR REPLACE FUNCTION journal_motif_deduit(p_action text, p_details jsonb) RETURNS text
LANGUAGE sql STABLE SET search_path = public, pg_temp AS $$
    SELECT coalesce(
        (SELECT r.motif_code FROM journal_motif_regle r
         WHERE r.cle = p_action || ':' || coalesce(p_details ->> 'objet', p_details ->> 'type', '')),
        (SELECT r.motif_code FROM journal_motif_regle r WHERE r.cle = p_action),
        (SELECT r.motif_code FROM journal_motif_regle r
         WHERE right(r.cle, 1) = '%' AND p_action LIKE replace(r.cle, '_', '\_')
         ORDER BY char_length(r.cle) DESC, r.cle LIMIT 1),
        'non_classe');
$$;

-- ---- 3. Colonnes du journal des actions ------------------------------------------------
ALTER TABLE journal_audit ADD COLUMN IF NOT EXISTS motif_code text REFERENCES journal_motif (code);
ALTER TABLE journal_audit ADD COLUMN IF NOT EXISTS motif_texte text CONSTRAINT ck_journal_audit_motif_texte CHECK (motif_texte IS NULL OR char_length(motif_texte) BETWEEN 1 AND 500);
ALTER TABLE journal_audit ADD COLUMN IF NOT EXISTS poste text CONSTRAINT ck_journal_audit_poste CHECK (poste IS NULL OR char_length(poste) BETWEEN 1 AND 100);
COMMENT ON COLUMN journal_audit.motif_code IS 'Script 252 : motif de l''opération (journal_motif), déduit de l''action ou donné par l''écran ; jamais saisi à chaque opération';
COMMENT ON COLUMN journal_audit.motif_texte IS 'Script 252 : motif saisi quand le logiciel l''exige déjà (copié de details.motif), sinon vide';
COMMENT ON COLUMN journal_audit.poste IS 'Script 252 : nom du poste de l''employé (jeton de connexion), quand l''API le connaît';
CREATE INDEX IF NOT EXISTS ix_journal_audit_motif ON journal_audit (motif_code);

-- Avant chaque ajout : motif déduit (si l'écran ne l'a pas donné) et motif saisi copié. Aucun verrou : l'écriture reste légère.
CREATE OR REPLACE FUNCTION journal_audit_completer() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF NEW.motif_code IS NULL THEN
        NEW.motif_code := journal_motif_deduit(NEW.action, NEW.details);
    END IF;
    IF NEW.motif_texte IS NULL AND jsonb_typeof(NEW.details -> 'motif') = 'string' AND btrim(NEW.details ->> 'motif') <> '' THEN
        NEW.motif_texte := left(btrim(NEW.details ->> 'motif'), 500);
    END IF;
    IF NEW.poste IS NOT NULL THEN
        NEW.poste := nullif(left(btrim(NEW.poste), 100), '');
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS zz_journal_audit_completer ON journal_audit;
CREATE TRIGGER zz_journal_audit_completer BEFORE INSERT ON journal_audit FOR EACH ROW EXECUTE FUNCTION journal_audit_completer();

-- ---- 4. Chaînage (différé, hors du chemin des écrans) --------------------------------------
-- journal_audit_chaine : une ligne par ligne du journal chaînée, en ajout seul ; empreinte = sha256(représentation v1 || précédente).
-- Le chaînage est fait par l'API chaque minute (journal_audit_chainer) et chaque nuit en entier : aucune écriture du journal
-- n'attend un verrou. Les lignes antérieures au script (id <= chainage_depuis_id) restent hors chaîne.
CREATE TABLE IF NOT EXISTS parametre_carnet (
    id                  smallint    PRIMARY KEY DEFAULT 1 CONSTRAINT ck_parametre_carnet_id CHECK (id = 1),
    chainage_depuis_id  bigint      NOT NULL DEFAULT 0,
    chainage_depuis_le  timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE parametre_carnet IS 'Script 252 : carnet des opérations ; chaînage du journal des actions à partir de la ligne suivant chainage_depuis_id';
INSERT INTO parametre_carnet (id, chainage_depuis_id) SELECT 1, coalesce(max(id), 0) FROM journal_audit ON CONFLICT (id) DO NOTHING;
-- Point de départ du chaînage figé (revue du 2026-12-14) : le compte de l'API ne peut ni le déplacer ni effacer la ligne (sinon la
-- chaîne s'arrêtait sans alerte : plus rien à chaîner, aucune ligne « non chaînée » comptée)
DROP TRIGGER IF EXISTS trg_parametre_carnet_fige ON parametre_carnet;
CREATE TRIGGER trg_parametre_carnet_fige BEFORE UPDATE OR DELETE ON parametre_carnet FOR EACH ROW EXECUTE FUNCTION ajout_seul_refuser();
DROP TRIGGER IF EXISTS trg_parametre_carnet_non_vidable ON parametre_carnet;
CREATE TRIGGER trg_parametre_carnet_non_vidable BEFORE TRUNCATE ON parametre_carnet FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();

CREATE TABLE IF NOT EXISTS journal_audit_chaine (
    rang                  bigint      PRIMARY KEY CONSTRAINT ck_journal_audit_chaine_rang CHECK (rang >= 1),
    journal_id            bigint      NOT NULL CONSTRAINT uq_journal_audit_chaine_journal UNIQUE REFERENCES journal_audit (id),
    empreinte_precedente  bytea       NOT NULL CONSTRAINT ck_journal_audit_chaine_precedente CHECK (octet_length(empreinte_precedente) = 32),
    empreinte             bytea       NOT NULL CONSTRAINT ck_journal_audit_chaine_empreinte CHECK (octet_length(empreinte) = 32),
    chaine_le             timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE journal_audit_chaine IS 'Script 252 : chaînage SHA-256 du journal des actions (carnet des opérations), ajout seul';
DROP TRIGGER IF EXISTS trg_journal_audit_chaine_ajout_seul ON journal_audit_chaine;
CREATE TRIGGER trg_journal_audit_chaine_ajout_seul BEFORE UPDATE OR DELETE ON journal_audit_chaine FOR EACH ROW EXECUTE FUNCTION ajout_seul_refuser();
DROP TRIGGER IF EXISTS trg_journal_audit_chaine_non_vidable ON journal_audit_chaine;
CREATE TRIGGER trg_journal_audit_chaine_non_vidable BEFORE TRUNCATE ON journal_audit_chaine FOR EACH STATEMENT EXECUTE FUNCTION ajout_seul_refuser();

-- Champ de la représentation canonique : longueur:valeur, ou ~ si vide
CREATE OR REPLACE FUNCTION journal_audit_champ(p text) RETURNS text
LANGUAGE sql IMMUTABLE AS $$ SELECT CASE WHEN p IS NULL THEN '~' ELSE char_length(p) || ':' || p END $$;

-- Représentation canonique v1 d'une ligne et de son rang (ordre fixe des champs, horodatage en UTC)
CREATE OR REPLACE FUNCTION journal_audit_canonique(j journal_audit, p_rang bigint) RETURNS text
LANGUAGE sql STABLE SET search_path = public, pg_temp AS $$
    SELECT concat_ws('|', 'v1', p_rang::text, j.id::text, journal_audit_champ(j.utilisateur_id::text), journal_audit_champ(j.action),
        journal_audit_champ(j.table_cible), journal_audit_champ(j.enregistrement_id::text), journal_audit_champ(j.details::text),
        to_char(j.cree_le AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"'), journal_audit_champ(j.permission_code),
        journal_audit_champ(j.autorise_par::text), journal_audit_champ(j.motif_code), journal_audit_champ(j.motif_texte),
        journal_audit_champ(j.poste));
$$;

-- Chaîne les lignes validées pas encore chaînées, dans l'ordre des id (au plus p_max) ; p_complet : toutes les lignes depuis le
-- départ (passage de nuit), sinon seulement les 10 000 id qui suivent la dernière ligne chaînée. Renvoie le nombre chaîné.
CREATE OR REPLACE FUNCTION journal_audit_chainer(p_max integer DEFAULT 5000, p_complet boolean DEFAULT false) RETURNS integer
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    v_depuis bigint;
    v_bas    bigint;
    v_rang   bigint;
    v_prec   bytea;
    v_ligne  journal_audit;
    v_hash   bytea;
    n        integer := 0;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('journal_audit_chainer', 0));
    SELECT chainage_depuis_id INTO v_depuis FROM parametre_carnet WHERE id = 1;
    v_depuis := coalesce(v_depuis, 0);
    SELECT c.rang, c.empreinte INTO v_rang, v_prec FROM journal_audit_chaine c ORDER BY c.rang DESC LIMIT 1;
    v_rang := coalesce(v_rang, 0);
    v_prec := coalesce(v_prec, decode(repeat('00', 32), 'hex'));
    v_bas := CASE WHEN p_complet THEN v_depuis
                  ELSE greatest(v_depuis, coalesce((SELECT max(c.journal_id) FROM journal_audit_chaine c), v_depuis) - 10000) END;
    FOR v_ligne IN SELECT a.* FROM journal_audit a
                   WHERE a.id > v_bas AND NOT EXISTS (SELECT 1 FROM journal_audit_chaine c WHERE c.journal_id = a.id)
                   ORDER BY a.id LIMIT greatest(p_max, 1) LOOP
        v_rang := v_rang + 1;
        v_hash := sha256(convert_to(journal_audit_canonique(v_ligne, v_rang), 'UTF8') || v_prec);
        INSERT INTO journal_audit_chaine (rang, journal_id, empreinte_precedente, empreinte) VALUES (v_rang, v_ligne.id, v_prec, v_hash);
        v_prec := v_hash;
        n := n + 1;
    END LOOP;
    RETURN n;
END $$;

-- Recalcule la chaîne : lignes chaînées, dernier rang, première rupture (rang, id du journal, motif), lignes de plus d'un jour
-- toujours hors chaîne (normalement 0 : le passage de nuit les chaîne avant la vérification)
CREATE OR REPLACE FUNCTION journal_audit_verifier()
RETURNS TABLE (lignes bigint, dernier_rang bigint, rang_rupture bigint, id_rupture bigint, motif text, non_chainees bigint)
LANGUAGE plpgsql STABLE SET search_path = public, pg_temp AS $$
DECLARE
    v_c     record;
    v_prec  bytea := decode(repeat('00', 32), 'hex');
    v_rang  bigint := 0;
    v_depuis bigint;
BEGIN
    lignes := 0; dernier_rang := 0; rang_rupture := NULL; id_rupture := NULL; motif := NULL;
    SELECT chainage_depuis_id INTO v_depuis FROM parametre_carnet WHERE id = 1;
    SELECT count(*) INTO non_chainees FROM journal_audit a
    WHERE a.id > coalesce(v_depuis, 0) AND a.cree_le < now() - interval '1 day'
      AND NOT EXISTS (SELECT 1 FROM journal_audit_chaine c WHERE c.journal_id = a.id);
    FOR v_c IN SELECT c.rang, c.journal_id, c.empreinte, c.empreinte_precedente, a AS ligne
               FROM journal_audit_chaine c LEFT JOIN journal_audit a ON a.id = c.journal_id ORDER BY c.rang LOOP
        lignes := lignes + 1;
        IF v_c.rang <> v_rang + 1 THEN
            rang_rupture := v_rang + 1; id_rupture := v_c.journal_id; motif := 'ligne de chaîne manquante'; RETURN NEXT; RETURN;
        END IF;
        IF (v_c.ligne).id IS NULL THEN
            rang_rupture := v_c.rang; id_rupture := v_c.journal_id; motif := 'ligne du journal supprimée'; RETURN NEXT; RETURN;
        END IF;
        IF v_c.empreinte_precedente IS DISTINCT FROM v_prec THEN
            rang_rupture := v_c.rang; id_rupture := v_c.journal_id; motif := 'chaînage rompu (empreinte précédente)'; RETURN NEXT; RETURN;
        END IF;
        IF v_c.empreinte IS DISTINCT FROM sha256(convert_to(journal_audit_canonique(v_c.ligne, v_c.rang), 'UTF8') || v_prec) THEN
            rang_rupture := v_c.rang; id_rupture := v_c.journal_id; motif := 'ligne modifiée (empreinte recalculée différente)'; RETURN NEXT; RETURN;
        END IF;
        v_prec := v_c.empreinte;
        v_rang := v_c.rang;
        dernier_rang := v_rang;
    END LOOP;
    RETURN NEXT;
END $$;

-- ---- 5. Synchronisation : rien de nouveau ne part au central ------------------------------
INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('journal_motif', 'jamais', '{code}', '{}', '{}', false, 'Référentiel des motifs du carnet des opérations, script 252'),
    ('journal_motif_regle', 'jamais', '{cle}', '{}', '{}', false, 'Règles de déduction du motif du carnet, script 252'),
    ('parametre_carnet', 'jamais', '{id}', '{}', '{}', false, 'Réglage local du carnet des opérations, script 252'),
    ('journal_audit_chaine', 'jamais', '{rang}', '{}', '{}', false, 'Chaînage local du journal des actions, script 252')
ON CONFLICT (nom_table) DO NOTHING;
-- Motif sans point-virgule : le générateur du miroir central (GenerateurMiroir) lit cette instruction jusqu'au premier « ; » (revue du 2026-12-14)
UPDATE sync_table SET colonnes_exclues = '{details,motif_code,motif_texte,poste}',
       motif = 'Détails libres retirés (peuvent contenir des données personnelles), motif, motif saisi et poste locaux (script 252)'
 WHERE nom_table = 'journal_audit';
