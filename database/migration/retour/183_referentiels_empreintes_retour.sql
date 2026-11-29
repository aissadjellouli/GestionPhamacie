-- =====================================================================
-- Retour arrière du script 183 (référentiels proposés par le serveur central, lot RS3d)
--   Retire les fonctions d'empreinte et d'application ; aucune donnée n'est touchée. À lancer avec une version de l'API d'avant 183.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS referentiel_appliquer(jsonb, boolean);
DROP FUNCTION IF EXISTS referentiel_empreintes();
DROP FUNCTION IF EXISTS referentiel_utilisees(text);
DROP FUNCTION IF EXISTS referentiel_colonnes(text);
