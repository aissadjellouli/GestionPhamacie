-- =====================================================================
-- Retour arrière du script 186 (jetons révoqués à la déconnexion)
--   Supprime la table jeton_revoque. Données perdues : les révocations en cours (les jetons concernés, à durée limitée, redeviennent
--   valables jusqu'à leur expiration, comme avant le script) ; aucune autre donnée. Rejouable sans erreur. A lancer seul, hors de la
--   suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour. Attention : tant que le 186 reste dans la suite, un rejeu
--   de la suite recrée la table.
--   Version de l'API : la version qui lit cette table doit être remplacée AVANT par la précédente (sinon chaque appel authentifié
--   lirait une table absente ; l'API retombe alors sur sa mémoire et le note au journal).
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DROP TABLE IF EXISTS jeton_revoque;
DELETE FROM sync_table WHERE nom_table = 'jeton_revoque';
