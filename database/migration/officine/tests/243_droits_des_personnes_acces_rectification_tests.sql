-- =====================================================================
-- Tests du script 243 (droits des patients : accès et rectification) et de son retour arrière, en transaction ANNULÉE, depuis la racine du
-- dépôt, sur une base où les scripts 001 à 242 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/243_droits_des_personnes_acces_rectification_tests.sql
-- Aller, retour, retour, aller, aller ; contraintes ; déclencheurs (jamais effacée, départ figé, demande close figée) ; table locale ; droit
-- donné au titulaire seul.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../243_droits_des_personnes_acces_rectification.sql
\ir ../retour/243_droits_des_personnes_acces_rectification_retour.sql
\ir ../retour/243_droits_des_personnes_acces_rectification_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.demande_droit_personne') IS NULL, 'retour : table vide retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM permission WHERE code = 'patients.droits_personnes'), 'retour : droit retiré';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table = 'demande_droit_personne'), 'retour : classement retiré';
END $$;
\ir ../243_droits_des_personnes_acces_rectification.sql
\ir ../243_droits_des_personnes_acces_rectification.sql

DO $$
DECLARE v_pat bigint; v_user bigint; v_id bigint;
BEGIN
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'demande_droit_personne') = 'jamais', 'table locale';
    ASSERT (SELECT sensible FROM permission WHERE code = 'patients.droits_personnes'), 'droit sensible';
    ASSERT (SELECT array_agg(r.code ORDER BY r.code) FROM role_permission rp JOIN role r ON r.id = rp.role_id
            WHERE rp.permission_code = 'patients.droits_personnes') = ARRAY['titulaire'], 'droit : titulaire seul';

    INSERT INTO utilisateur (nom_complet, identifiant, mot_de_passe_hash, role_id)
    SELECT 'Essai 243', 'essai243', 'x', (SELECT id FROM role WHERE code = 'titulaire') RETURNING id INTO v_user;
    INSERT INTO patient (nom, prenom) VALUES ('ESSAI243', 'Patient') RETURNING id INTO v_pat;

    INSERT INTO demande_droit_personne (patient_id, nature, recue_le, echeance_le, identite_verifiee, cree_par)
    VALUES (v_pat, 'acces', DATE '2026-12-01', DATE '2026-12-11', 'Carte nationale d''identité présentée', v_user) RETURNING id INTO v_id;
    ASSERT (SELECT statut FROM demande_droit_personne WHERE id = v_id) = 'recue', 'statut de départ';

    BEGIN
        INSERT INTO demande_droit_personne (patient_id, nature, recue_le, echeance_le, identite_verifiee, cree_par)
        VALUES (v_pat, 'autre', DATE '2026-12-01', DATE '2026-12-11', 'x', v_user);
        ASSERT false, 'nature inconnue refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO demande_droit_personne (patient_id, nature, recue_le, echeance_le, identite_verifiee, cree_par)
        VALUES (v_pat, 'acces', DATE '2026-12-11', DATE '2026-12-01', 'x', v_user);
        ASSERT false, 'échéance avant réception refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    BEGIN
        INSERT INTO demande_droit_personne (patient_id, nature, recue_le, echeance_le, identite_verifiee, cree_par)
        VALUES (v_pat, 'acces', DATE '2026-12-01', DATE '2026-12-11', '  ', v_user);
        ASSERT false, 'identité vide refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    -- Départ figé
    BEGIN
        UPDATE demande_droit_personne SET recue_le = DATE '2026-12-02' WHERE id = v_id;
        ASSERT false, 'départ figé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    -- Traitée d'un accès sans édition : refusée
    BEGIN
        UPDATE demande_droit_personne SET statut = 'traitee', traitee_le = now(), traitee_par = v_user WHERE id = v_id;
        ASSERT false, 'accès traité sans édition refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    -- Refus sans motif : refusé
    BEGIN
        UPDATE demande_droit_personne SET statut = 'refusee', traitee_le = now(), traitee_par = v_user WHERE id = v_id;
        ASSERT false, 'refus sans motif refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    UPDATE demande_droit_personne SET acces_edite_le = now() WHERE id = v_id;
    UPDATE demande_droit_personne SET statut = 'traitee', traitee_le = now(), traitee_par = v_user WHERE id = v_id;
    -- Close : figée
    BEGIN
        UPDATE demande_droit_personne SET acces_edite_le = now() WHERE id = v_id;
        ASSERT false, 'demande close figée';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    -- Rectification traitée sans note : refusée
    INSERT INTO demande_droit_personne (patient_id, nature, recue_le, echeance_le, identite_verifiee, cree_par)
    VALUES (v_pat, 'rectification', DATE '2026-12-01', DATE '2026-12-11', 'Pièce présentée', v_user) RETURNING id INTO v_id;
    BEGIN
        UPDATE demande_droit_personne SET statut = 'traitee', traitee_le = now(), traitee_par = v_user WHERE id = v_id;
        ASSERT false, 'rectification traitée sans note refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    UPDATE demande_droit_personne SET statut = 'traitee', traitee_le = now(), traitee_par = v_user, rectification = 'Téléphone corrigé' WHERE id = v_id;
    -- Jamais effacée ni vidée
    BEGIN
        DELETE FROM demande_droit_personne WHERE id = v_id;
        ASSERT false, 'effacement refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        TRUNCATE demande_droit_personne;
        ASSERT false, 'vidage refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
END $$;

-- Retour avec des demandes : la table est gardée, le droit retiré
\ir ../retour/243_droits_des_personnes_acces_rectification_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.demande_droit_personne') IS NOT NULL, 'retour : table non vide gardée';
    ASSERT NOT EXISTS (SELECT 1 FROM role_permission WHERE permission_code = 'patients.droits_personnes'), 'retour : droit retiré des rôles';
END $$;

\echo 'Tests 243 : tous réussis (transaction annulée)'
ROLLBACK;
