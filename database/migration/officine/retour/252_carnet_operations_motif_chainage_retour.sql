-- =====================================================================
-- Retour du script 252 : retire le motif, le poste et le chaînage du journal des actions. REFUSÉ dès qu'une ligne du journal porte
-- un motif ou qu'une ligne est chaînée (ce sont des traces du carnet des opérations : jamais effacées). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $garde$
DECLARE v_lignes boolean := false;
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'journal_audit' AND column_name = 'motif_code') THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM journal_audit WHERE motif_code IS NOT NULL OR poste IS NOT NULL OR motif_texte IS NOT NULL)' INTO v_lignes;
    END IF;
    IF NOT v_lignes AND to_regclass('public.journal_audit_chaine') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM journal_audit_chaine)' INTO v_lignes;
    END IF;
    IF v_lignes THEN
        RAISE EXCEPTION 'Retour 252 refusé : le journal des actions porte déjà des motifs ou des lignes chaînées (gardés). Rien n''a été modifié.';
    END IF;
END $garde$;

DROP TRIGGER IF EXISTS zz_journal_audit_completer ON journal_audit;
DROP FUNCTION IF EXISTS journal_audit_completer();
DROP FUNCTION IF EXISTS journal_audit_verifier();
DROP FUNCTION IF EXISTS journal_audit_chainer(integer, boolean);
DROP TABLE IF EXISTS journal_audit_chaine;
DROP FUNCTION IF EXISTS journal_audit_canonique(journal_audit, bigint);
DROP FUNCTION IF EXISTS journal_audit_champ(text);
DROP TABLE IF EXISTS parametre_carnet;
DROP INDEX IF EXISTS ix_journal_audit_motif;
ALTER TABLE journal_audit DROP COLUMN IF EXISTS motif_code;
ALTER TABLE journal_audit DROP COLUMN IF EXISTS motif_texte;
ALTER TABLE journal_audit DROP COLUMN IF EXISTS poste;
DROP FUNCTION IF EXISTS journal_motif_deduit(text, jsonb);
DROP TABLE IF EXISTS journal_motif_regle;
DROP TABLE IF EXISTS journal_motif;
DELETE FROM sync_table WHERE nom_table IN ('journal_motif', 'journal_motif_regle', 'parametre_carnet', 'journal_audit_chaine');
UPDATE sync_table SET colonnes_exclues = '{details}', motif = 'Détails libres retirés (peuvent contenir des données personnelles)' WHERE nom_table = 'journal_audit';
