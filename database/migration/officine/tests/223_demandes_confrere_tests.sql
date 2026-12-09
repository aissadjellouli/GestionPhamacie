-- =====================================================================
-- Tests du script 223 (honorer l'ordonnance avec un confrère) et de son retour arrière, en transaction ANNULÉE, depuis la racine du
-- dépôt, sur une base où les scripts 001 à 222 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/223_demandes_confrere_tests.sql
-- Retour puis aller (deux fois) ; tables, réglage, motif, classement « jamais » ; numéros DEM-AAAA-NNNNN ; une seule demande ouverte
-- par vente en attente ; ajout seul (suppression refusée, demande close figée, lignes figées) ; vente en attente supprimée : demande
-- annulée et lien vidé ; arrivée par échange exigée pour « reçue ».
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../retour/223_demandes_confrere_retour.sql
\ir ../retour/223_demandes_confrere_retour.sql
\ir ../223_demandes_confrere.sql
\ir ../223_demandes_confrere.sql

DO $$
BEGIN
    ASSERT (SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tablename IN ('demande_confrere', 'demande_confrere_ligne')) = 2, 'deux tables';
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table IN ('demande_confrere', 'demande_confrere_ligne') AND sens = 'jamais') = 2, 'jamais envoyées';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_tables_non_classees()), 'aucune table oubliée';
    ASSERT (SELECT entree_demande = 'choix' FROM parametre_echange WHERE id = 1), 'arrivée au choix du vendeur par défaut';
    -- Actif, sauf si le retour l'a seulement désactivé parce qu'une vente en attente l'utilisait (le choix du titulaire n'est pas écrasé)
    ASSERT (SELECT actif FROM motif_reglable WHERE liste = 'attente' AND code = 'demande_confrere')
           OR EXISTS (SELECT 1 FROM panier_attente WHERE motif_code = 'demande_confrere'), 'motif actif';
    ASSERT (SELECT count(*) FROM motif_reglable WHERE liste = 'attente' AND code = 'demande_confrere') = 1, 'un seul motif après rejeu';
END $$;

CREATE TEMP TABLE _t AS
SELECT (SELECT u.id FROM utilisateur u JOIN role r ON r.id = u.role_id WHERE r.code = 'titulaire' ORDER BY u.id LIMIT 1) AS u,
       (SELECT id FROM produit ORDER BY id LIMIT 1) AS produit;
INSERT INTO confrere (nom, cree_par) SELECT 'Pharmacie Essai 223', u FROM _t;
INSERT INTO panier_attente (poste, utilisateur_id, libelle, lignes, total, contenu, motif_code)
SELECT 'POSTE-ESSAI-223', u, 'Patient essai 223', 1, 100, '{}'::jsonb, 'demande_confrere' FROM _t;
INSERT INTO demande_confrere (panier_attente_id, vente_libelle, confrere_id, patient_attend, expire_le, utilisateur_id)
SELECT (SELECT id FROM panier_attente WHERE poste = 'POSTE-ESSAI-223'), 'Patient essai 223',
       (SELECT id FROM confrere WHERE nom = 'Pharmacie Essai 223'), true, now() + interval '24 hours', u FROM _t;
INSERT INTO demande_confrere_ligne (demande_id, produit_id, quantite)
SELECT (SELECT max(id) FROM demande_confrere), produit, 2 FROM _t;

DO $$
DECLARE v_numero text := (SELECT numero FROM demande_confrere ORDER BY id DESC LIMIT 1);
BEGIN
    ASSERT v_numero ~ ('^DEM-' || to_char(now(), 'YYYY') || '-[0-9]{5}$'), 'numéro DEM-AAAA-NNNNN : ' || v_numero;
    -- Deuxième demande ouverte pour la même vente : refusée
    BEGIN
        INSERT INTO demande_confrere (panier_attente_id, vente_libelle, confrere_id, patient_attend, expire_le, utilisateur_id)
        SELECT panier_attente_id, vente_libelle, confrere_id, false, expire_le, utilisateur_id FROM demande_confrere WHERE numero = v_numero;
        ASSERT false, 'deux demandes ouvertes acceptées';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    BEGIN
        DELETE FROM demande_confrere WHERE numero = v_numero;
        ASSERT false, 'suppression acceptée';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        UPDATE demande_confrere_ligne SET quantite = 3;
        ASSERT false, 'ligne modifiée';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        UPDATE demande_confrere SET confrere_id = confrere_id, patient_attend = NOT patient_attend WHERE numero = v_numero;
        ASSERT false, 'patient_attend modifié';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    -- Reçue sans échange : refusée par la contrainte
    BEGIN
        UPDATE demande_confrere SET statut = 'recue', arrivee = 'echange', cloturee_le = now() WHERE numero = v_numero;
        ASSERT false, 'reçue sans échange acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

-- Règlement d'échange en espèces : tiroir ou coffre, contre-règlement unique
DO $$
DECLARE
    v_u bigint := (SELECT u FROM _t);
    v_c bigint := (SELECT id FROM confrere WHERE nom = 'Pharmacie Essai 223');
    v_coffre bigint := (SELECT id FROM compte_tresorerie WHERE type = 'coffre' ORDER BY id LIMIT 1);
    v_m bigint;
    v_r bigint;
BEGIN
    ASSERT pg_get_constraintdef((SELECT oid FROM pg_constraint WHERE conname = 'mouvement_tiroir_detail_check')) LIKE '%confrere%', 'détail confrère admis';
    ASSERT pg_get_constraintdef((SELECT oid FROM pg_constraint WHERE conname = 'mouvement_tresorerie_nature_check')) LIKE '%reglement_confrere%', 'nature admise';
    ASSERT pg_get_constraintdef((SELECT oid FROM pg_constraint WHERE conname = 'mouvement_tresorerie_nature_check')) LIKE '%remboursement_financement%',
        'valeurs du 078 gardées';
    -- Source seulement pour les espèces
    BEGIN
        INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id, source) VALUES (v_c, 'verse', 'cheque', 10, v_u, 'coffre');
        ASSERT false, 'source sur un chèque acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    -- Tiroir sans caisse ni bon : refusé
    BEGIN
        INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id, source) VALUES (v_c, 'verse', 'especes', 10, v_u, 'tiroir');
        ASSERT false, 'tiroir sans caisse accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    -- Coffre : mouvement du coffre obligatoire ; complément du tiroir seulement pour un versement, avec la caisse
    INSERT INTO mouvement_tresorerie (compte_id, date_mouvement, sens, montant, nature, libelle, utilisateur_id)
    VALUES (v_coffre, current_date, 'entree', 50, 'reglement_confrere', 'Essai 223', v_u) RETURNING id INTO v_m;
    BEGIN
        INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id, source, mouvement_tresorerie_id, part_tiroir)
        VALUES (v_c, 'recu', 'especes', 50, v_u, 'coffre', v_m, 10);
        ASSERT false, 'complément du tiroir sur un argent reçu accepté';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id, source, mouvement_tresorerie_id)
    VALUES (v_c, 'recu', 'especes', 50, v_u, 'coffre', v_m) RETURNING id INTO v_r;
    -- Annulation : motif obligatoire, une seule fois
    BEGIN
        INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id, annule_id) VALUES (v_c, 'verse', 'autre', 50, v_u, v_r);
        ASSERT false, 'annulation sans motif acceptée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id, annule_id, motif_annulation)
    VALUES (v_c, 'verse', 'autre', 50, v_u, v_r, 'Erreur de saisie');
    BEGIN
        INSERT INTO echange_reglement (confrere_id, sens, mode, montant, utilisateur_id, annule_id, motif_annulation)
        VALUES (v_c, 'verse', 'autre', 50, v_u, v_r, 'Encore');
        ASSERT false, 'deuxième annulation acceptée';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    ASSERT echange_solde(v_c, now() + interval '1 day') = 0, 'règlement et contre-règlement s''annulent dans le solde';
END $$;

-- Vente en attente supprimée : la demande ouverte est annulée et son lien vidé, puis elle ne change plus
DELETE FROM panier_attente WHERE poste = 'POSTE-ESSAI-223';
DO $$
BEGIN
    ASSERT (SELECT statut = 'annulee' AND panier_attente_id IS NULL AND cloturee_le IS NOT NULL
            FROM demande_confrere ORDER BY id DESC LIMIT 1), 'demande annulée avec la vente en attente';
    BEGIN
        UPDATE demande_confrere SET raison_annulation = 'autre' WHERE id = (SELECT max(id) FROM demande_confrere);
        ASSERT false, 'demande close modifiée';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
END $$;

-- Demande malgré le stock (décision du 2026-12-09) : liste réglable, raison et stock vu liés
DO $$
BEGIN
    ASSERT (SELECT count(*) FROM motif_reglable WHERE liste = 'demande_malgre_stock') = 10, 'dix raisons proposées';
    ASSERT EXISTS (SELECT 1 FROM motif_reglable WHERE liste = 'demande_malgre_stock' AND code IN ('produit_introuvable')), 'produit introuvable';
    ASSERT EXISTS (SELECT 1 FROM motif_reglable WHERE liste = 'demande_malgre_stock' AND code = 'produit_reserve'), 'produit réservé';
    BEGIN
        UPDATE demande_confrere SET raison_malgre_stock = 'Produit réservé à un autre patient' WHERE id = (SELECT max(id) FROM demande_confrere);
        ASSERT false, 'raison sans stock vu acceptée';
    EXCEPTION WHEN check_violation OR raise_exception THEN NULL;
    END;
END $$;

-- Retour avec des règlements en espèces : colonnes et valeurs gardées
\ir ../retour/223_demandes_confrere_retour.sql
DO $$
BEGIN
    ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'echange_reglement' AND column_name = 'source'), 'colonnes gardées';
    ASSERT pg_get_constraintdef((SELECT oid FROM pg_constraint WHERE conname = 'mouvement_tresorerie_nature_check')) LIKE '%reglement_confrere%', 'nature gardée';
END $$;
\ir ../223_demandes_confrere.sql

-- Retour sans règlement en espèces : tout est retiré, la vente en attente n'existe plus donc le motif est supprimé
ALTER TABLE echange_reglement DISABLE TRIGGER trg_echange_reglement_protege;
DELETE FROM echange_reglement WHERE confrere_id = (SELECT id FROM confrere WHERE nom = 'Pharmacie Essai 223') AND annule_id IS NOT NULL;
DELETE FROM echange_reglement WHERE confrere_id = (SELECT id FROM confrere WHERE nom = 'Pharmacie Essai 223');
ALTER TABLE echange_reglement ENABLE TRIGGER trg_echange_reglement_protege;
DELETE FROM mouvement_tresorerie WHERE libelle = 'Essai 223';
\ir ../retour/223_demandes_confrere_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.demande_confrere') IS NULL, 'table retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'parametre_echange' AND column_name = 'entree_demande'), 'colonne retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM motif_reglable WHERE liste = 'attente' AND code = 'demande_confrere' AND actif)
           AND (NOT EXISTS (SELECT 1 FROM motif_reglable WHERE liste = 'attente' AND code = 'demande_confrere')
                OR EXISTS (SELECT 1 FROM panier_attente WHERE motif_code = 'demande_confrere')), 'motif retiré (ou désactivé s''il sert encore)';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'trg_panier_attente_demande_confrere'), 'déclencheur retiré';
    ASSERT pg_get_constraintdef((SELECT oid FROM pg_constraint WHERE conname = 'mouvement_tresorerie_nature_check')) LIKE '%remboursement_financement%', 'nature du 078 gardée';
    -- Base qui a déjà de vrais règlements en espèces (hors essai) : tout est gardé ; sinon tout est retiré
    IF EXISTS (SELECT 1 FROM mouvement_tiroir WHERE detail = 'confrere') OR EXISTS (SELECT 1 FROM mouvement_tresorerie WHERE nature = 'reglement_confrere') THEN
        ASSERT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'echange_reglement' AND column_name = 'source'), 'colonnes gardées';
    ELSE
        ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'echange_reglement' AND column_name = 'source'), 'colonnes retirées';
        ASSERT pg_get_constraintdef((SELECT oid FROM pg_constraint WHERE conname = 'mouvement_tresorerie_nature_check')) NOT LIKE '%reglement_confrere%', 'nature retirée';
        ASSERT pg_get_constraintdef((SELECT oid FROM pg_constraint WHERE conname = 'mouvement_tiroir_detail_check')) NOT LIKE '%confrere%', 'détail retiré';
    END IF;
    ASSERT NOT EXISTS (SELECT 1 FROM motif_reglable WHERE liste = 'demande_malgre_stock'), 'raisons retirées';
    ASSERT pg_get_constraintdef((SELECT oid FROM pg_constraint WHERE conname = 'ck_motif_reglable_liste')) NOT LIKE '%demande_malgre_stock%', 'liste retirée';
    ASSERT pg_get_constraintdef((SELECT oid FROM pg_constraint WHERE conname = 'ck_motif_reglable_liste')) LIKE '%reseau_malgre_equivalent%', 'liste du 202 gardée';
END $$;
\ir ../223_demandes_confrere.sql

\echo 'Tests 223 : OK'
ROLLBACK;
