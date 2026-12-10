-- =====================================================================
-- Retour arrière du script 118 (version légère, lot MN2 : passage au logiciel complet côté poste).
-- Retire les deux fonctions. Aucune donnée n'est modifiée. Une API centrale déjà mise à jour ne trouve plus ces fonctions : la remettre
-- à la version précédente avant ce retour.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_passage_legere_fiche(uuid);
DROP FUNCTION IF EXISTS cloud_code_passage_legere(text);
