-- =====================================================================
-- Retour arrière du script central 071 (conservation des tables miroir, ajout seul de journal_audit au central)
--   Ramène la base à l'état qu'elle avait AVANT le script 071. A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE
--   des scripts (le dernier d'abord : 071, 070 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Les lignes déjà purgées NE REVIENNENT PAS (aucune copie gardée) : sans les ancres, une ligne purgée renvoyée par l'officine serait
--   de nouveau acceptée, et la vérification des tickets signalerait les n° purgés comme manquants. Refus clair si une purge a déjà eu
--   lieu ; pour retirer le 071 quand même (anomalies « ticket_manquant » attendues), lancer avec  -v accord_perte=1.
--   Les anciennes définitions sont retrouvées en rejouant les scripts concernés (commande psql « ir », chemins relatifs à ce dossier),
--   après suppression de la table marqueur cloud_miroir_ancre (leurs gardes de rejeu ne s'appliquent plus) : 020 (maximums), 024
--   (dernier ticket), 070 (tickets, lot de journal_audit, tables techniques de l'effacement d'une officine).
--   Les index ix_conservation_* sont supprimés CONCURRENTLY (hors transaction, la synchro n'est pas bloquée).
-- =====================================================================
SET client_encoding = 'UTF8';

\if :{?accord_perte}
\else
DO $retour$
DECLARE v_purge boolean := false;
BEGIN
    IF to_regclass('public.cloud_miroir_ancre') IS NOT NULL THEN
        -- Table cloisonnée (FORCE ROW LEVEL SECURITY) : lecture de toutes les officines par le réglage réservé à la purge
        PERFORM set_config('cloud.miroir_purge_globale', 'oui', true);
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM cloud_miroir_ancre a WHERE a.lignes_purgees > 0)' INTO v_purge;
        PERFORM set_config('cloud.miroir_purge_globale', '', true);
    END IF;
    IF v_purge THEN
        RAISE EXCEPTION 'Retour 071 refusé : des tables miroir ont déjà été purgées (lignes perdues, ancres du filtre de renvoi et des tickets) ; pour retirer le 071 quand même (anomalies « ticket_manquant » attendues) : relancer avec -v accord_perte=1. Rien n''a été modifié.';
    END IF;
END $retour$;
\endif

BEGIN;

-- 1. Déclencheurs de renvoi des tables miroir, ajout seul de journal_audit
DO $retour$
DECLARE t text;
BEGIN
    FOR t IN SELECT c.relname FROM pg_trigger g JOIN pg_class c ON c.oid = g.tgrelid
             WHERE c.relnamespace = 'public'::regnamespace AND g.tgname IN ('trg_cloud_miroir_renvoi_filtre', 'trg_cloud_miroir_renvoi_compter') LOOP
        EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_miroir_renvoi_filtre ON public.%I', t);
        EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_miroir_renvoi_compter ON public.%I', t);
    END LOOP;
    IF to_regclass('public.journal_audit') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS trg_cloud_journal_audit_ajout_seul ON journal_audit;
        DROP TRIGGER IF EXISTS trg_cloud_journal_audit_non_vidable ON journal_audit;
        EXECUTE 'REVOKE MAINTAIN ON TABLE journal_vente, journal_registre_psychotrope, journal_audit FROM pharma_cloud_api';
    END IF;
END $retour$;

-- 2. Fonctions propres au 071
DROP FUNCTION IF EXISTS cloud_purger_miroir_auto(integer);
DROP FUNCTION IF EXISTS cloud_purger_miroir_lot(integer);
DROP FUNCTION IF EXISTS cloud_purger_miroir_simulation();
DROP FUNCTION IF EXISTS cloud_regler_purge_miroir(boolean);
DROP FUNCTION IF EXISTS cloud_miroir_purger_table(uuid, text, timestamptz, integer);
DROP FUNCTION IF EXISTS cloud_miroir_purge_clore(uuid, text, timestamptz);
DROP FUNCTION IF EXISTS cloud_miroir_supprimer(uuid, text, bigint[], timestamptz);
DROP FUNCTION IF EXISTS cloud_miroir_compter(uuid, text, bigint[]);
DROP FUNCTION IF EXISTS cloud_miroir_regle(text);
DROP FUNCTION IF EXISTS cloud_miroir_renvoi_filtre();
DROP FUNCTION IF EXISTS cloud_miroir_ancre_lue(uuid, text);
DROP FUNCTION IF EXISTS cloud_miroir_facture_soldee_le(uuid, bigint);
DROP FUNCTION IF EXISTS cloud_miroir_bordereau_solde_le(uuid, bigint);
DROP FUNCTION IF EXISTS cloud_miroir_credit_accorde(uuid, bigint);
DROP FUNCTION IF EXISTS cloud_journal_audit_ajout_seul();

-- 3. Tables (ancres = marqueur des gardes de rejeu, catalogue) puis fonctions de leurs gardes, verrou
DROP TABLE IF EXISTS cloud_miroir_ancre;
DROP TABLE IF EXISTS cloud_conservation_miroir;
DROP FUNCTION IF EXISTS cloud_miroir_ancre_garde();
DROP FUNCTION IF EXISTS cloud_conservation_instant(date);
DROP FUNCTION IF EXISTS cloud_conservation_instant(timestamptz);
ALTER TABLE cloud_parametre DROP COLUMN IF EXISTS purge_miroir_active;

COMMIT;

-- 4. Index (hors transaction)
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_ligne_vente_vente;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_paiement_vente;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_annulation_vente_vente;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_retour_client_vente;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_regularisation_vente;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_credit_mouvement_vente;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_credit_mouvement_solde;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_credit_imputation_vente;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_avoir_mouvement_vente;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_remise_cheque_paiement;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_bordereau_vente_bordereau;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_bordereau_vente_vente;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_facture_client_ligne_facture;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_facture_client_ligne_vente;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_mouvement_tiroir_session;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_evenement_caisse_session;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_mouvement_stock_lot;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_boite_evenement_boite;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_verification_serialisation_boite;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_ligne_commande_commande;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_reception_ligne_reception;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_reglement_facture_reception;
DROP INDEX CONCURRENTLY IF EXISTS ix_conservation_ligne_inventaire_inventaire;

-- 5. Anciennes définitions (marqueur cloud_miroir_ancre supprimé : les gardes de rejeu laissent repasser les définitions d'avant le 071)
\ir ../020_restauration_officine_archive.sql
\ir ../024_dernier_ticket_officine.sql
\ir ../070_conservation_journaux_chaines.sql

\echo 'Retour 071 : fait (base revenue à l''état d''avant le script 071)'
