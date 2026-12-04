-- =====================================================================
-- Retour arrière du script 192 (réseau d'officines : exceptions de réglage par réseau)
--   Retire la table reseau_exception (et son classement de synchronisation). Les réseaux reviennent tous au réglage de leur catégorie
--   (table reseau_adhesion, script 178). Données perdues (annoncées) : les exceptions réglées par le titulaire. A lancer avec une version
--   de l'API d'avant 192. Les lignes déjà copiées au serveur central y restent (miroir) : le retour du script central 066 les ignore ;
--   les retirer par un script central si besoin.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DROP TABLE IF EXISTS reseau_exception;
DELETE FROM sync_table WHERE nom_table = 'reseau_exception';
