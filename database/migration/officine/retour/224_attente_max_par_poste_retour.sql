-- =====================================================================
-- Retour du script 224 : retire le réglage du nombre de ventes en attente par poste (le code d'avant le 224 garde sa borne figée).
-- Perte : la valeur réglée par le titulaire. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
ALTER TABLE parametre_caisse DROP CONSTRAINT IF EXISTS ck_parametre_caisse_attente_max;
ALTER TABLE parametre_caisse DROP COLUMN IF EXISTS attente_max_par_poste;
