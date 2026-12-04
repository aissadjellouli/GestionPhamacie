-- =====================================================================
-- Retour arrière du script 196 (n° des documents avancés après un retour en arrière)
--   Retire sync_avancer_numeros(jsonb). Les avances déjà faites restent (un n° avancé ne se reprend jamais) et leurs lignes du journal
--   des actions sont gardées. L'API d'avant 196 ne l'appelle pas.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS sync_avancer_numeros(jsonb);
