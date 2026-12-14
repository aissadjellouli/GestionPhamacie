-- =====================================================================
-- Retour arrière du script 243 (droits des patients : accès et rectification)
--   La table des demandes est une trace légale : elle n'est retirée que si elle est VIDE ; sinon elle est gardée avec ses demandes (rien n'est
--   perdu) et seul le droit « patients.droits_personnes » est retiré. Le droit lui-même n'est supprimé que si le journal des actions ne le cite
--   pas (journal en ajout seul) ; sinon il reste dans la liste, sans aucun rôle.
--   PERDU : les attributions du droit faites à la main (à refaire après un nouveau passage du 243, qui rend le droit au titulaire seul).
--   Idempotent. A lancer seul, hors de la suite numérotée.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF to_regclass('public.permission') IS NOT NULL AND EXISTS (SELECT 1 FROM permission WHERE code = 'patients.droits_personnes') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM role_permission WHERE permission_code = 'patients.droits_personnes';
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
        IF NOT EXISTS (SELECT 1 FROM journal_audit WHERE permission_code = 'patients.droits_personnes') THEN
            DELETE FROM permission WHERE code = 'patients.droits_personnes';
        END IF;
    END IF;
    IF to_regclass('public.demande_droit_personne') IS NOT NULL THEN
        IF EXISTS (SELECT 1 FROM demande_droit_personne) THEN
            RAISE NOTICE 'demande_droit_personne contient des demandes : table gardée (trace légale), seul le droit est retiré.';
        ELSE
            DROP TABLE demande_droit_personne;
            DROP FUNCTION IF EXISTS demande_droit_personne_refuser_effacement();
            DROP FUNCTION IF EXISTS demande_droit_personne_controler_modification();
            DELETE FROM sync_table WHERE nom_table = 'demande_droit_personne';
        END IF;
    END IF;
END $retour$;
