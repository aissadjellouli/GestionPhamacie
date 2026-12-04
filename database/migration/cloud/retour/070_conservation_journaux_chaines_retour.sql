-- =====================================================================
-- Retour arrière du script central 070 (conservation des journaux chaînés, purge automatique des lots bruts)
--   Ramène la base à l'état qu'elle avait AVANT le script 070. A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE
--   des scripts (le dernier d'abord : 070, 069 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Les lignes déjà purgées NE REVIENNENT PAS (aucune copie gardée) : sans les ancres, la vérification d'intégrité repartirait du rang 1
--   et noterait des lignes manquantes. Refus clair si une purge a déjà eu lieu ; pour retirer le 070 quand même (anomalies
--   « ligne_manquante » attendues sur les chaînes purgées), lancer avec  -v accord_perte=1.
--   Les anciennes définitions sont retrouvées en rejouant les scripts concernés (commande psql « ir », chemins relatifs à ce dossier),
--   après suppression de la table marqueur cloud_journal_ancre (leurs gardes de rejeu ne s'appliquent plus) : 012 (tickets), 022 (ajout
--   seul), 023 (vérification par rang, par branches, sceaux, croisée), 027 (tables techniques de l'effacement d'une officine).
-- =====================================================================
SET client_encoding = 'UTF8';

\if :{?accord_perte}
\else
DO $retour$
DECLARE v_purge boolean := false; o record;
BEGIN
    IF to_regclass('public.cloud_journal_ancre') IS NOT NULL THEN
        -- Table cloisonnée (FORCE ROW LEVEL SECURITY) : lue officine par officine
        FOR o IN SELECT f.id FROM officine f LOOP
            PERFORM set_config('app.officine_id', o.id::text, true);
            EXECUTE 'SELECT EXISTS (SELECT 1 FROM cloud_journal_ancre a WHERE a.officine_id = $1 AND a.lignes_purgees > 0)' INTO v_purge USING o.id;
            EXIT WHEN v_purge;
        END LOOP;
        PERFORM set_config('app.officine_id', '', true);
    END IF;
    IF v_purge THEN
        RAISE EXCEPTION 'Retour 070 refusé : des journaux ont déjà été purgés (lignes perdues, ancres de vérification) ; pour retirer le 070 quand même (anomalies « ligne_manquante » attendues) : relancer avec -v accord_perte=1. Rien n''a été modifié.';
    END IF;
END $retour$;
\endif

BEGIN;

-- 1. Déclencheurs de renvoi et index BRIN des journaux
DO $retour$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['journal_vente', 'journal_registre_psychotrope', 'journal_audit'] LOOP
        IF to_regclass('public.' || t) IS NOT NULL THEN
            EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_journal_renvoi_filtre ON public.%I', t);
            EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_journal_renvoi_compter ON public.%I', t);
        END IF;
    END LOOP;
END $retour$;
DROP INDEX IF EXISTS ix_journal_vente_conservation;
DROP INDEX IF EXISTS ix_journal_registre_psychotrope_conservation;
DROP INDEX IF EXISTS ix_journal_audit_conservation;

-- 2. Fonctions propres au 070
DROP FUNCTION IF EXISTS cloud_purger_journaux_auto(integer);
DROP FUNCTION IF EXISTS cloud_purger_journaux_lot(integer);
DROP FUNCTION IF EXISTS cloud_purger_journaux_simulation();
DROP FUNCTION IF EXISTS cloud_regler_purge_journaux(boolean);
DROP FUNCTION IF EXISTS cloud_purger_lots_auto();
DROP FUNCTION IF EXISTS cloud_journal_purger_chaine(uuid, text, text, bigint, timestamptz, integer);
DROP FUNCTION IF EXISTS cloud_journal_purger_audit(uuid, timestamptz, integer);
DROP FUNCTION IF EXISTS cloud_journal_purge_clore(uuid, text, text, timestamptz);
DROP FUNCTION IF EXISTS cloud_journal_purge_borne(uuid, text, text, bigint);
DROP FUNCTION IF EXISTS cloud_journal_renvoi_filtre();
DROP FUNCTION IF EXISTS cloud_journal_renvoi_compter();
DROP FUNCTION IF EXISTS cloud_journal_purge_permise(text, jsonb);
DROP FUNCTION IF EXISTS cloud_journal_ancre_de(text, text);

-- 3. Tables (ancres, renvois ignorés) puis fonctions de leurs gardes, verrou
DROP TABLE IF EXISTS cloud_journal_ancre;
DROP TABLE IF EXISTS cloud_journal_renvoi_ignore;
DROP FUNCTION IF EXISTS cloud_journal_ancre_garde();
DROP FUNCTION IF EXISTS cloud_journal_conservation_limite(timestamptz);
DROP FUNCTION IF EXISTS cloud_journal_purge_periode(timestamptz);
DROP FUNCTION IF EXISTS cloud_journal_colonne_date(text);
ALTER TABLE cloud_parametre DROP COLUMN IF EXISTS purge_journaux_active;

COMMIT;

-- 4. Anciennes définitions (marqueur cloud_journal_ancre supprimé : les gardes de rejeu laissent repasser les définitions d'avant le 070)
\ir ../012_verification_integrite_central.sql
\ir ../022_integrite_restauration_tables.sql
\ir ../023_integrite_verification_branches.sql
\ir ../027_depart_effacement_elements_techniques.sql

\echo 'Retour 070 : fait (base revenue à l''état d''avant le script 070)'
