-- =====================================================================
-- 219 -- Historique des achats d'un patient à l'officine (2026-12-06) : droit « patients.historique »
--   * Droit de consulter, depuis la fiche d'un patient, ses ventes validées dans l'officine (et celles de ses proches de la même carte) et de
--     rouvrir l'ordonnance scannée d'une vente. Donnée de santé : droit marqué « sensible », chaque consultation est inscrite au journal.
--   * Réservé au titulaire et aux ayants droit (décision du titulaire, 2026-12-06) : créé avec le TITULAIRE seul ; les autres rôles le
--     reçoivent dans Administration › Utilisateurs et droits. Les produits sous registre restent soumis au droit « psychotropes.registre ».
--   * Créé UNE SEULE FOIS : une réexécution ne le rend jamais à un rôle auquel il a été retiré et ne le retire à aucun rôle.
--   * Le TITULAIRE l'a toujours (ses droits ne se retirent pas : trg_proteger_role_systeme) : s'il ne l'a pas, il lui est donné, que le
--     droit vienne d'être créé ou qu'il existe déjà (cas d'un retour arrière qui a gardé le droit parce que le journal le cite).
--   Aucune table créée, aucune donnée supprimée, aucun autre droit modifié : l'historique lit les tables existantes (vente, ligne_vente,
--   ordonnance, retour_client_ligne) par leurs index existants.
--   Retour : retour/219_droit_historique_patient_retour.sql. Idempotent et rejouable sur une base plus récente. A exécuter après 218.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.permission') IS NULL OR to_regclass('public.role_permission') IS NULL
       OR NOT EXISTS (SELECT 1 FROM role WHERE code = 'titulaire') THEN
        RAISE EXCEPTION 'Tables des droits ou rôle titulaire absents : passer la suite des scripts avant 219. Rien n''a été modifié.';
    END IF;
END $prerequis$;

DO $droit$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM permission WHERE code = 'patients.historique') THEN
        INSERT INTO permission (code, module, libelle, sensible)
        VALUES ('patients.historique', 'Patients', 'Consulter l''historique des achats d''un patient et rouvrir ses ordonnances scannées', true)
        ON CONFLICT DO NOTHING;
    END IF;
    -- Garde à part, hors de la création du droit : après un retour arrière qui a gardé le droit (cité au journal), il n'a plus aucun rôle
    IF NOT EXISTS (SELECT 1 FROM role_permission rp JOIN role r ON r.id = rp.role_id
                   WHERE r.code = 'titulaire' AND rp.permission_code = 'patients.historique') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'patients.historique' FROM role r WHERE r.code = 'titulaire'
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
END $droit$;
