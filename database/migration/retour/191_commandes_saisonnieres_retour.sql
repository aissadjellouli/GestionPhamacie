-- =====================================================================
-- Retour arrière du script 191 (commandes intelligentes selon les saisons)
--   Retire les quatre tables de réglage (saison_famille_coefficient, saison_correction, saison, parametre_saison) et leur classement
--   sync_table. Seuls des RÉGLAGES sont perdus (saisons activées, dates corrigées, coefficients par famille, bornes) : aucune vente,
--   aucun produit, aucune commande ni aucun stock ne change. La liste « À commander » redevient celle des seuls ruptures et stocks critiques.
--   Une version de l'API qui connaît la saison cesse de fonctionner sans ces tables : revenir aussi à la version d'avant 191.
--   Rejouable sans erreur ; le script 191, rejoué ensuite, recrée les tables avec les valeurs de départ. A lancer seul, hors de la suite
--   numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DROP TABLE IF EXISTS saison_famille_coefficient;
DROP TABLE IF EXISTS saison_correction;
DROP TABLE IF EXISTS saison;
DROP TABLE IF EXISTS parametre_saison;

DELETE FROM sync_table WHERE nom_table IN ('saison_famille_coefficient', 'saison_correction', 'saison', 'parametre_saison');
