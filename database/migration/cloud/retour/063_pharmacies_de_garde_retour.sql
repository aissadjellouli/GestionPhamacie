-- =====================================================================
-- Retour arrière du script central 063 (pharmacies de garde : responsables de zone, tableau, confirmation, lecture par le poste)
--   Ramène la base à l'état qu'elle avait AVANT le script 063. A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE
--   des scripts (le dernier d'abord : 064, 063, 061 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Refus clair tant que le retour 064 n'est pas passé, et tant qu'il existe des gardes ou des responsables : pour les perdre exprès,
--   lancer avec  -v accord_perte=1.
--   Données perdues (avec accord) : le tableau de garde, les confirmations des officines, les responsables de zone, les adresses de
--   reseau_officine (retrouvées en rejouant le script 063).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
BEGIN
    IF to_regclass('public.garde_import_lot') IS NOT NULL THEN
        RAISE EXCEPTION 'Retour 063 refusé : passer d''abord le retour 064 (listes importées). Rien n''a été modifié.';
    END IF;
END $retour$;
\if :{?accord_perte}
\else
DO $retour$
DECLARE v_existe boolean := false;
BEGIN
    IF to_regclass('public.garde') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM garde) OR EXISTS (SELECT 1 FROM garde_responsable)' INTO v_existe;
    END IF;
    IF v_existe THEN
        RAISE EXCEPTION 'Retour 063 refusé : des gardes ou des responsables de zone existent (les perdre exprès : relancer avec -v accord_perte=1). Rien n''a été modifié.';
    END IF;
END $retour$;
\endif
DROP TRIGGER IF EXISTS trg_reseau_pharmacie_garde ON pharmacie;
DROP FUNCTION IF EXISTS cloud_garde_pharmacie_change();
DROP FUNCTION IF EXISTS cloud_poste_garde_etat(text);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_garde_confirmer(text, uuid, bigint, text);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_garde_tableau(text, uuid, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_gardes(text, uuid, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_garde_retirer(text, bigint, text);
DROP FUNCTION IF EXISTS cloud_ecran_garde_ajouter(text, text, text, text, timestamp, timestamp, text);
DROP FUNCTION IF EXISTS cloud_ecran_garde_zone_liste(text, date, date, text, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_garde_pharmacies(text);
DROP FUNCTION IF EXISTS cloud_ecran_garde_mes_zones(text);
DROP FUNCTION IF EXISTS cloud_ecran_garde_responsable_retirer(text, bigint, text);
DROP FUNCTION IF EXISTS cloud_ecran_garde_responsable_designer(text, text, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_garde_responsables(text, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_garde_zones(text);
DROP FUNCTION IF EXISTS cloud_ecran_garde_acteur(text);
DROP FUNCTION IF EXISTS cloud_garde_verifier(uuid, text, text, timestamptz, timestamptz, uuid, boolean);
DROP FUNCTION IF EXISTS cloud_garde_compte_couvre(uuid, text, text);
DROP FUNCTION IF EXISTS cloud_garde_zone_depuis_libelle(text);
DROP FUNCTION IF EXISTS cloud_garde_libelle_zone(text, text);
DROP FUNCTION IF EXISTS cloud_garde_libelle(uuid);
DROP FUNCTION IF EXISTS cloud_garde_zone_officine(uuid, text);
DROP TABLE IF EXISTS garde;
DROP TABLE IF EXISTS garde_responsable;
ALTER TABLE reseau_officine DROP COLUMN IF EXISTS adresse;
