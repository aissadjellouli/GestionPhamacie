-- =====================================================================
-- 248 -- Patients inactifs : ANONYMISATION (jamais de suppression) après N ans sans passage (lot « petits correctifs », décision du
--        titulaire du 2026-12-13, C4 ; loi 18-07 art. 9 : données gardées pas plus longtemps que nécessaire ; docs/veille-reglementaire.md
--        § 8, point I5). [À VALIDER PAR LE JURISTE] : DÉSACTIVÉE PAR DÉFAUT.
--   * parametre_anonymisation (une ligne) : active (faux par défaut), annees (6 par défaut, 6 à 30), dernière exécution et son nombre ;
--     réglé par le titulaire seul (application, journal des actions).
--   * Dernier passage d'un patient : le plus récent de sa création, ses ventes (patient, « pour », « remis à »), ordonnances, paiements,
--     crédits, avoirs, factures, demandes, instances, restes d'ordonnance, événements de boîte et mouvements de tiroir.
--   * Jamais anonymisé (exclusions) : patient inscrit au registre des psychotropes ou à un forçage d'alerte (registre et ordonnancier,
--     gardés sans limite) ; patient d'une ordonnance (ordonnancier : prudence, [À VÉRIFIER juriste]) ; pièce fiscale (vente, paiement,
--     avoir, facture) encore sous conservation (parametre_fiscal.conservation_annees, 10 ans) ; crédit en cours (solde non nul) ;
--     dossier Chifa non soldé (vente avec part organisme hors d'un bordereau « soldé ») ; demande d'accès ou de rectification ouverte ;
--     achat d'un lot bloqué (rappel de lot) ; déjà anonymisé.
--   * Anonymisation : nom « Patient anonymisé », prénom, date de naissance, téléphone, n° d'assuré, e-mail, lien, assuré principal, fin
--     de droits et centre payeur vidés, accords SMS retirés ; la fiche (son identifiant) reste, pour que ventes, factures et journaux
--     gardent leur lien. Les journaux chaînés (journal des ventes, registre, journal des actions…) ne sont JAMAIS touchés ; les textes
--     figés des pièces (destinataire d'une facture) non plus. Chaque fiche anonymisée est notée dans patient_anonymisation (date, auteur
--     ou tâche de nuit) ; l'application inscrit le nombre au journal des actions (jamais de nom).
--   * Fonctions : patients_inactifs_candidats(annees) et patients_inactifs_anonymiser(simulation, utilisateur, maximum) : refusée si le
--     réglage est désactivé (sauf simulation) ; 1 000 fiches au plus par passage.
--   Tables locales, jamais envoyées au central. Aucune donnée existante modifiée par le script. Retour : retour/248_…_retour.sql
--   (refusé dès qu'une fiche a été anonymisée). Idempotent. A exécuter après 247.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.journal_droit_timbre') IS NULL OR to_regclass('public.demande_droit_personne') IS NULL THEN
        RAISE EXCEPTION 'Passer 247_droit_de_timbre.sql (et 243) avant 248. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS parametre_anonymisation (
    id                 smallint    NOT NULL DEFAULT 1 PRIMARY KEY CONSTRAINT ck_parametre_anonymisation_id CHECK (id = 1),
    active             boolean     NOT NULL DEFAULT false,
    annees             smallint    NOT NULL DEFAULT 6 CONSTRAINT ck_parametre_anonymisation_annees CHECK (annees BETWEEN 6 AND 30),
    derniere_execution timestamptz NULL,
    dernier_nombre     integer     NULL,
    modifie_le         timestamptz NULL,
    modifie_par        bigint      NULL REFERENCES utilisateur (id)
);
COMMENT ON TABLE parametre_anonymisation IS 'Script 248 : anonymisation des patients inactifs (désactivée par défaut, à valider par le juriste), N ans après le dernier passage ; titulaire seul';
INSERT INTO parametre_anonymisation (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

CREATE TABLE IF NOT EXISTS patient_anonymisation (
    patient_id     bigint      NOT NULL PRIMARY KEY REFERENCES patient (id),
    dernier_passage timestamptz NOT NULL,
    anonymise_le   timestamptz NOT NULL DEFAULT now(),
    anonymise_par  bigint      NULL REFERENCES utilisateur (id)
);
COMMENT ON TABLE patient_anonymisation IS 'Script 248 : fiche de patient anonymisée (date du dernier passage, date, employé ou NULL = tâche de nuit) ; ajout seul';
CREATE OR REPLACE FUNCTION patient_anonymisation_ajout_seul() RETURNS trigger
LANGUAGE plpgsql SET search_path = 'public', 'pg_temp' AS $$
BEGIN
    RAISE EXCEPTION 'patient_anonymisation : trace d''anonymisation, ni modifiée ni effacée (script 248)';
END $$;
CREATE OR REPLACE TRIGGER trg_patient_anonymisation_ajout_seul BEFORE UPDATE OR DELETE ON patient_anonymisation
    FOR EACH ROW EXECUTE FUNCTION patient_anonymisation_ajout_seul();
CREATE OR REPLACE TRIGGER trg_patient_anonymisation_non_vidable BEFORE TRUNCATE ON patient_anonymisation
    FOR EACH STATEMENT EXECUTE FUNCTION patient_anonymisation_ajout_seul();

-- Patients à anonymiser : dernier passage plus vieux que p_annees, aucune exclusion
CREATE OR REPLACE FUNCTION patients_inactifs_candidats(p_annees integer, p_maximum integer DEFAULT 1000)
RETURNS TABLE (patient_id bigint, dernier_passage timestamptz)
LANGUAGE sql STABLE SET search_path = 'public', 'pg_temp' AS $$
    WITH conservation AS (
        SELECT now() - make_interval(years => greatest(coalesce((SELECT conservation_annees FROM parametre_fiscal WHERE id = 1), 10), 10)) AS limite
    ), passages AS (
        SELECT p.id, greatest(p.cree_le,
            (SELECT max(v.date_vente) FROM vente v WHERE v.patient_id = p.id OR v.pour_patient_id = p.id OR v.remis_a_patient_id = p.id),
            (SELECT max(o.cree_le) FROM ordonnance o WHERE o.patient_id = p.id),
            (SELECT max(x.cree_le) FROM paiement x WHERE x.patient_id = p.id),
            (SELECT max(x.cree_le) FROM credit_mouvement x WHERE x.patient_id = p.id),
            (SELECT max(x.cree_le) FROM avoir_mouvement x WHERE x.patient_id = p.id),
            (SELECT max(x.cree_le) FROM facture_client x WHERE x.patient_id = p.id),
            (SELECT max(x.cree_le) FROM demande_patient x WHERE x.patient_id = p.id),
            (SELECT max(x.cree_le) FROM demande_droit_personne x WHERE x.patient_id = p.id),
            (SELECT max(x.cree_le) FROM vente_instance x WHERE x.patient_id = p.id),
            (SELECT max(x.cree_le) FROM reste_ordonnance x WHERE x.patient_id = p.id),
            (SELECT max(x.cree_le) FROM boite_evenement x WHERE x.patient_id = p.id),
            (SELECT max(x.cree_le) FROM mouvement_tiroir x WHERE x.patient_id = p.id)) AS dernier
        FROM patient p
        WHERE NOT EXISTS (SELECT 1 FROM patient_anonymisation a WHERE a.patient_id = p.id)
          AND p.solde_credit = 0
    )
    SELECT x.id, x.dernier
    FROM passages x, conservation c
    WHERE x.dernier < now() - make_interval(years => greatest(p_annees, 6))
      -- Registre des psychotropes, forçages d'alerte, ordonnances : jamais
      AND NOT EXISTS (SELECT 1 FROM registre_psychotrope r WHERE r.patient_id = x.id)
      AND NOT EXISTS (SELECT 1 FROM forcage_alerte_psychotrope r WHERE r.patient_id = x.id)
      AND NOT EXISTS (SELECT 1 FROM ordonnance o WHERE o.patient_id = x.id)
      -- Pièces fiscales encore sous conservation
      AND NOT EXISTS (SELECT 1 FROM vente v WHERE (v.patient_id = x.id OR v.pour_patient_id = x.id OR v.remis_a_patient_id = x.id) AND v.date_vente >= c.limite)
      AND NOT EXISTS (SELECT 1 FROM paiement v WHERE v.patient_id = x.id AND v.cree_le >= c.limite)
      AND NOT EXISTS (SELECT 1 FROM avoir_mouvement v WHERE v.patient_id = x.id AND v.cree_le >= c.limite)
      AND NOT EXISTS (SELECT 1 FROM facture_client v WHERE v.patient_id = x.id AND v.cree_le >= c.limite)
      -- Crédit ouvert sans mouvement soldé, dossier Chifa non soldé, demande de droit ouverte, rappel de lot (lot bloqué)
      AND NOT EXISTS (SELECT 1 FROM vente v WHERE v.patient_id = x.id AND v.statut = 'validee' AND v.part_organisme > 0
                      AND NOT EXISTS (SELECT 1 FROM bordereau_vente bv JOIN bordereau b ON b.id = bv.bordereau_id
                                      WHERE bv.vente_id = v.id AND b.statut = 'solde'))
      AND NOT EXISTS (SELECT 1 FROM demande_droit_personne d WHERE d.patient_id = x.id AND d.statut = 'recue')
      AND NOT EXISTS (SELECT 1 FROM vente v JOIN ligne_vente l ON l.vente_id = v.id JOIN lot t ON t.id = l.lot_id
                      WHERE (v.patient_id = x.id OR v.pour_patient_id = x.id OR v.remis_a_patient_id = x.id) AND t.bloque)
    ORDER BY x.dernier, x.id
    LIMIT greatest(coalesce(p_maximum, 1000), 0)
$$;

-- Anonymise (ou compte, en simulation) les patients candidats ; refusée si le réglage est désactivé (simulation permise)
CREATE OR REPLACE FUNCTION patients_inactifs_anonymiser(p_simulation boolean, p_utilisateur bigint, p_maximum integer DEFAULT 1000)
RETURNS integer
LANGUAGE plpgsql SET search_path = 'public', 'pg_temp' AS $$
DECLARE r parametre_anonymisation; c record; n integer := 0;
BEGIN
    SELECT * INTO r FROM parametre_anonymisation WHERE id = 1 FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'parametre_anonymisation absent (script 248)'; END IF;
    IF NOT p_simulation AND NOT r.active THEN
        RAISE EXCEPTION 'Anonymisation des patients inactifs désactivée : rien n''est fait (script 248).' USING ERRCODE = 'P0001';
    END IF;
    FOR c IN SELECT * FROM patients_inactifs_candidats(r.annees, least(greatest(coalesce(p_maximum, 1000), 0), 1000)) LOOP
        n := n + 1;
        IF NOT p_simulation THEN
            UPDATE patient SET nom = 'Patient anonymisé', prenom = NULL, date_naissance = NULL, telephone = NULL, num_assure = NULL,
                               email = NULL, lien = NULL, assure_principal_id = NULL, date_fin_droit = NULL, centre_payeur_id = NULL,
                               consentement_sms = false, consentement_sms_le = NULL, formulaire_sms_recu = false, formulaire_sms_recu_le = NULL
            WHERE id = c.patient_id;
            INSERT INTO patient_anonymisation (patient_id, dernier_passage, anonymise_par) VALUES (c.patient_id, c.dernier_passage, p_utilisateur);
        END IF;
    END LOOP;
    IF NOT p_simulation THEN
        UPDATE parametre_anonymisation SET derniere_execution = now(), dernier_nombre = n WHERE id = 1;
    END IF;
    RETURN n;
END $$;

INSERT INTO sync_table (nom_table, sens, cle_colonnes, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('parametre_anonymisation', 'jamais', '{id}', '{}', '{}', false, 'Réglage local de l''anonymisation des patients inactifs, script 248'),
    ('patient_anonymisation', 'jamais', '{patient_id}', '{}', '{}', false, 'Trace locale des fiches de patients anonymisées, script 248')
ON CONFLICT (nom_table) DO UPDATE SET cle_colonnes = EXCLUDED.cle_colonnes WHERE sync_table.nom_table = 'patient_anonymisation' AND sync_table.cle_colonnes = '{id}';
