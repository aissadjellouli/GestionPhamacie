-- =====================================================================
-- Retour du script central 128 : retire les invitations depuis le poste (fonctions et table invitation_legere). Refusé s'il existe une
-- invitation (la retirer ferait perdre une demande à traiter par l'éditeur) ; restaurer plutôt la sauvegarde prise avant le 128.
-- Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
DECLARE v_existe boolean := false;
BEGIN
    IF to_regclass('public.invitation_legere') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM invitation_legere)' INTO v_existe;
    END IF;
    IF v_existe THEN
        RAISE EXCEPTION 'Retour 128 refusé : des invitations existent. Rien n''a été modifié.';
    END IF;
END $verif$;

DROP FUNCTION IF EXISTS cloud_ecran_editeur_legere_invitation_traiter(text, uuid, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_editeur_legere_invitations(text, text, integer, integer);
DROP FUNCTION IF EXISTS cloud_poste_legere_inviter(text, bigint, text, text, text, text);
DROP TABLE IF EXISTS invitation_legere;
