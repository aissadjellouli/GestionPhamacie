-- =====================================================================
-- Retour arrière du script central 073 (paiements sans vente, remises automatiques, ruptures ; registre des psychotropes gardé)
--   Ramène la base à l'état qu'elle avait AVANT le script 073 (règles du 071 : paiement sans vente, remises et ruptures gardés ;
--   registre des psychotropes et son journal de nouveau purgés à 6 ans). A lancer SEUL, par le propriétaire de la base (psql), dans
--   l'ordre INVERSE des scripts (le dernier d'abord : 073, 072, 071 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour
--   ni par 00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Les lignes déjà purgées par les règles du 073 NE REVIENNENT PAS (aucune copie gardée) : refus clair si un paiement sans vente, une
--   remise automatique ou une rupture a déjà été purgé ; pour retirer le 073 quand même, lancer avec  -v accord_perte=1.
--   Les anciennes définitions et règles sont retrouvées en rejouant les scripts 070 et 071 (commande psql « ir », chemins relatifs à ce
--   dossier), après suppression du marqueur (colonne cloud_conservation_miroir.ordre_sans_mere) : leurs gardes de rejeu ne s'appliquent
--   plus ; le 071 rejoué remet les règles de son catalogue et les filtres de renvoi des tables purgées (registre compris).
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
        EXECUTE $q$SELECT EXISTS (SELECT 1 FROM cloud_miroir_ancre a WHERE (a.nom_table IN ('remise_automatique', 'rupture_grossiste') AND a.lignes_purgees > 0)
                                                                    OR (a.nom_table = 'paiement' AND a.campagne_meres > 0))$q$ INTO v_purge;
        PERFORM set_config('cloud.miroir_purge_globale', '', true);
    END IF;
    IF NOT v_purge THEN
        -- Passe des paiements sans vente terminée : une ligne « miroir_purge » par table (la purge d'une vente n'en écrit pas pour ses paiements)
        SELECT EXISTS (SELECT 1 FROM journal_securite j WHERE j.evenement = 'miroir_purge'
                       AND (j.detail LIKE 'paiement : %' OR j.detail LIKE 'remise\_automatique : %' OR j.detail LIKE 'rupture\_grossiste : %')) INTO v_purge;
    END IF;
    IF v_purge THEN
        RAISE EXCEPTION 'Retour 073 refusé : des paiements sans vente, remises automatiques ou ruptures ont déjà été purgés (lignes perdues) ; pour retirer le 073 quand même : relancer avec -v accord_perte=1. Rien n''a été modifié.';
    END IF;
END $retour$;
\endif

BEGIN;

-- 1. Filtres de renvoi des tables que le 071 ne purge pas (le 071 rejoué ne les retire pas)
DO $retour$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['remise_automatique', 'rupture_grossiste'] LOOP
        IF to_regclass('public.' || t) IS NOT NULL THEN
            EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_miroir_renvoi_filtre ON public.%I', t);
            EXECUTE format('DROP TRIGGER IF EXISTS trg_cloud_miroir_renvoi_compter ON public.%I', t);
        END IF;
    END LOOP;
END $retour$;

-- 2. Fonction propre au 073, puis marqueur des gardes de rejeu
DROP FUNCTION IF EXISTS cloud_conservation_miroir_appliquer();
DO $retour$
BEGIN
    IF to_regclass('public.cloud_conservation_miroir') IS NOT NULL THEN
        ALTER TABLE cloud_conservation_miroir DROP CONSTRAINT IF EXISTS ck_cloud_conservation_miroir_sans_mere;
        ALTER TABLE cloud_conservation_miroir DROP COLUMN IF EXISTS ordre_sans_mere;
    END IF;
END $retour$;

COMMIT;

-- 3. Anciennes définitions et règles (marqueur supprimé : les gardes de rejeu laissent repasser celles du 070 et du 071)
\ir ../070_conservation_journaux_chaines.sql
\ir ../071_conservation_tables_miroir.sql

\echo 'Retour 073 : fait (base revenue à l''état d''avant le script 073)'
