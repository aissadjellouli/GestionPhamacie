-- =====================================================================
-- Retour arrière du script central 062 (RS4 : recherche dans les réseaux par défaut et d'entraide, interrupteur « RS4 activé »)
--   Ramène la base à l'état qu'elle avait AVANT le script 062. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 062, 061, 060 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues (annoncées) : le réglage « RS4 activé » et les limites par défaut (table reseau_rs4_reglage), les lignes du journal
--   des consultations propres à RS4 (lignes « recherche », refus « limite », « rafale », « essais »), les signalements et périodes
--   retenues du réseau « groupe », l'adresse copiée dans reseau_officine. Les autres lignes du journal restent, sans réseau « groupe ».
-- Les scripts anciens redéfinis par le 062 sont rejoués pour retrouver leurs définitions (commande psql « ir », chemins relatifs à ce dossier).
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_editeur_reseau_rs4_limites(text, integer, integer, integer, integer, integer, text);
DROP FUNCTION IF EXISTS cloud_ecran_editeur_reseau_rs4_regler(text, boolean, boolean, text);
DROP FUNCTION IF EXISTS cloud_reseau_limite_prevenir(uuid, uuid[], text);
DROP TABLE IF EXISTS reseau_limite_notifiee;
DROP FUNCTION IF EXISTS cloud_ecran_editeur_reseau_rs4_etat(text);
DROP FUNCTION IF EXISTS cloud_poste_reseau_rs4_etat(text);
DROP FUNCTION IF EXISTS cloud_poste_reseau_zone(text, text, text, text, int);
DROP TRIGGER IF EXISTS trg_reseau_pharmacie_adresse ON pharmacie;
DROP FUNCTION IF EXISTS cloud_reseau_pharmacie_adresse_change();
DROP FUNCTION IF EXISTS cloud_reseau_rs4_active();
ALTER TABLE reseau_officine DROP COLUMN IF EXISTS adresse;

-- Journal en ajout seul : déclencheur levé le temps du nettoyage, remis ensuite
ALTER TABLE reseau_consultation DISABLE TRIGGER trg_reseau_consultation_ajout_seul;
DELETE FROM reseau_consultation WHERE resultat IN ('recherche', 'rafale', 'essais') OR (resultat = 'limite' AND officine_cherche = officine_consultee);
UPDATE reseau_consultation SET reseau = NULL WHERE reseau = 'groupe';
ALTER TABLE reseau_consultation ENABLE TRIGGER trg_reseau_consultation_ajout_seul;
DELETE FROM reseau_signalement WHERE reseau = 'groupe';
DELETE FROM reseau_fait_retenu WHERE reseau = 'groupe';
DROP INDEX IF EXISTS ix_reseau_consultation_marqueur;
ALTER TABLE reseau_consultation DROP COLUMN IF EXISTS recherche_id;

DO $retour$
BEGIN
    ALTER TABLE reseau_consultation DROP CONSTRAINT IF EXISTS ck_reseau_consultation_resultat;
    ALTER TABLE reseau_consultation ADD CONSTRAINT reseau_consultation_resultat_check
        CHECK (resultat IN ('quantite', 'disponible', 'indisponible', 'limite', 'plafond', 'exclu'));
    ALTER TABLE reseau_consultation DROP CONSTRAINT IF EXISTS ck_reseau_consultation_reseau;
    ALTER TABLE reseau_consultation ADD CONSTRAINT ck_reseau_consultation_reseau
        CHECK (reseau IS NULL OR reseau ~ '^(entraide:[0-9a-f-]{36}|defaut:(national|region|wilaya|daira|commune))$');
    ALTER TABLE reseau_signalement DROP CONSTRAINT IF EXISTS ck_reseau_signalement_reseau;
    ALTER TABLE reseau_signalement ADD CONSTRAINT reseau_signalement_reseau_check
        CHECK (reseau ~ '^(entraide:[0-9a-f-]{36}|defaut:(national|region|wilaya|daira|commune))$');
    ALTER TABLE reseau_fait_retenu DROP CONSTRAINT IF EXISTS ck_reseau_fait_retenu_reseau;
    ALTER TABLE reseau_fait_retenu ADD CONSTRAINT reseau_fait_retenu_reseau_check
        CHECK (reseau ~ '^(entraide:[0-9a-f-]{36}|defaut:(national|region|wilaya|daira|commune))$');
EXCEPTION WHEN duplicate_object THEN
    RAISE NOTICE 'contraintes d''avant le 062 déjà en place';
END $retour$;

DROP TABLE IF EXISTS reseau_rs4_reglage;
-- Définitions d'avant le 062 : cloud_reseau_libelle (053), cloud_poste_reseau_groupe et cloud_poste_reseau_consultations (058),
-- cloud_reseau_faits et cloud_reseau_palier (059) ; les gardes de rejeu sont levées (table reseau_rs4_reglage supprimée)
\ir ../053_reseau_votes_plaintes_sanctions.sql
\ir ../055_droit_reseaux.sql
\ir ../057_charte_lecture_obligatoire.sql
\ir ../058_reseau_corrections_groupe_entraide.sql
\ir ../059_reseau_corrections_votes_plaintes.sql
\ir ../060_reseau_groupe_confirme_faute_grave.sql
