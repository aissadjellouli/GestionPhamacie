-- =====================================================================
-- Retour arrière du script 190 (rapport de reprise des données)
--   Retire le relevé de lecture des reprises (import.session_fichier, import.session_lecture, import.ligne_rejetee) : brouillon de
--   l'extraction, sans valeur une fois le rapport inscrit. Aucune reprise (import.session, lots, patients...) ne change.
--   NE RETIRE PAS le journal rapport_reprise ni son inscription dans chaine_integrite : c'est un journal chaîné en ajout seul (script 111) ;
--   son registre ne se supprime pas (les sceaux et vérifications y renvoient) et ses rapports sont une trace à garder. Une version de l'API
--   d'avant 190 ignore simplement cette table. Aucune perte de données.
--   Rejouable sans erreur ; le script 190, rejoué ensuite, recrée le relevé. A lancer seul, hors de la suite numérotée : ce dossier n'est
--   jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DROP TABLE IF EXISTS import.ligne_rejetee;
DROP TABLE IF EXISTS import.session_lecture;
DROP TABLE IF EXISTS import.session_fichier;
