-- =====================================================================
-- Retour arrière du script 219 (droit « patients.historique », historique des achats d'un patient)
--   Retire le droit à tous les rôles. Le droit lui-même est supprimé seulement si le journal des actions ne le cite pas (journal en ajout
--   seul : une consultation déjà journalisée garde sa référence) ; sinon il reste dans la liste, sans aucun rôle.
--   PERDU : les attributions du droit faites à la main (à refaire dans Administration › Utilisateurs et droits après un nouveau passage du 219,
--   qui rend le droit au titulaire seul, que le droit ait été supprimé ou gardé).
--   A faire avec une API qui ne propose plus l'historique, ou en acceptant que l'écran soit refusé à tous. Sans effet si le 219 n'est pas passé.
--   Un seul bloc DO, sans BEGIN ni COMMIT. Rejouable sans erreur. A lancer seul, hors de la suite numérotée.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF to_regclass('public.permission') IS NULL OR NOT EXISTS (SELECT 1 FROM permission WHERE code = 'patients.historique') THEN
        RETURN;
    END IF;
    ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
    DELETE FROM role_permission WHERE permission_code = 'patients.historique';
    ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    IF NOT EXISTS (SELECT 1 FROM journal_audit WHERE permission_code = 'patients.historique') THEN
        DELETE FROM permission WHERE code = 'patients.historique';
    END IF;
END $retour$;
