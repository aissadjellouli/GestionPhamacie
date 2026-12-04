-- =====================================================================
-- Retour arrière du script 189 (rapport de bascule)
--   Supprime la fonction bascule_rapport_creer, la table bascule_rapport et son classement sync_table.
--   REFUSÉ s'il existe un rapport (trace d'une promotion réelle, en ajout seul : à conserver). Avant tout rapport, le retour passe.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $refus$ BEGIN
    IF to_regclass('public.bascule_rapport') IS NOT NULL THEN
        IF EXISTS (SELECT 1 FROM bascule_rapport) THEN
            RAISE EXCEPTION 'Retour du script 189 refusé : au moins un rapport de bascule existe (trace à conserver)';
        END IF;
    END IF;
END $refus$;

DELETE FROM sync_table WHERE nom_table = 'bascule_rapport';
DROP FUNCTION IF EXISTS bascule_rapport_creer(bigint, int, int, int);
DROP TABLE IF EXISTS bascule_rapport;
