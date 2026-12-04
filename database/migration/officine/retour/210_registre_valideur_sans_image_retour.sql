-- =====================================================================
-- Retour arrière du script 210 (registre des psychotropes : valideur d'une délivrance sans image d'ordonnance)
--   Retire la colonne registre_psychotrope.valideur_id et son contrôle, et la remet hors de colonnes_exclues de sync_table.
--   PERDUS : les valideurs déjà inscrits au registre (ils restent dans le journal : action vente_ordonnance_sans_image, « autorisé par »).
--   A lancer avec une version de l'API d'avant 210 (sinon l'encaissement d'un psychotrope sans image ne trouve plus la colonne).
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================
SET client_encoding = 'UTF8';

UPDATE sync_table SET colonnes_exclues = array_remove(colonnes_exclues, 'valideur_id') WHERE nom_table = 'registre_psychotrope';
ALTER TABLE registre_psychotrope DROP CONSTRAINT IF EXISTS ck_registre_psy_valideur_autre;
ALTER TABLE registre_psychotrope DROP COLUMN IF EXISTS valideur_id;
