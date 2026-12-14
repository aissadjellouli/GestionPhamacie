-- =====================================================================
-- Retour arrière du script 253 (carnet : destinataires, extrait, inventaire des violations de données, purge Qarib détaillée)
--   REFUSÉ dès qu'une violation de données est inscrite (trace légale en ajout seul : jamais effacée). Le droit « protection.donnees »
--   n'est supprimé que si le journal des actions ne le cite pas ; sinon il reste dans la liste, sans aucun rôle.
--   PERDU : les attributions du droit faites à la main (un nouveau passage du 253 le rend au titulaire seul). Les lignes du journal des
--   actions écrites par le lot (carnet_extrait, violation_*, medecin_cree…) restent : le journal est en ajout seul.
--   Idempotent. A lancer seul, hors de la suite numérotée.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $garde$
DECLARE v_lignes boolean := false;
BEGIN
    IF to_regclass('public.violation_donnees') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM violation_donnees)' INTO v_lignes;
    END IF;
    IF v_lignes THEN
        RAISE EXCEPTION 'Retour 253 refusé : l''inventaire des violations de données contient des inscriptions (trace légale, gardées). Rien n''a été modifié.';
    END IF;
END $garde$;

DO $retour$
BEGIN
    IF to_regclass('public.permission') IS NOT NULL AND EXISTS (SELECT 1 FROM permission WHERE code = 'protection.donnees') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM role_permission WHERE permission_code = 'protection.donnees';
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
        IF NOT EXISTS (SELECT 1 FROM journal_audit WHERE permission_code = 'protection.donnees') THEN
            DELETE FROM permission WHERE code = 'protection.donnees';
        END IF;
    END IF;
END $retour$;

DROP TABLE IF EXISTS violation_donnees_suivi;
DROP TABLE IF EXISTS violation_donnees;
DROP FUNCTION IF EXISTS patient_ordonnance_purger_detail(timestamptz);
DROP INDEX IF EXISTS ix_sync_lot_constitue;
DROP FUNCTION IF EXISTS journal_destinataire_deduit(text, jsonb);
DROP TABLE IF EXISTS journal_destinataire_regle;
DROP TABLE IF EXISTS journal_destinataire;
DELETE FROM journal_motif_regle WHERE cle IN ('patients_credit%', 'export_nominatif:ticket', 'export_nominatif:facture_client', 'medecins_consultes', 'ordonnance_scannee', 'medecin_cree', 'suivi_dettes%', 'export_donnees:carnet');
DELETE FROM sync_table WHERE nom_table IN ('journal_destinataire', 'journal_destinataire_regle', 'violation_donnees', 'violation_donnees_suivi');
