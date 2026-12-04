-- =====================================================================
-- Retour arrière du script central 080 (Tracodex Qarib : vitrine publique, base centrale)
--   Ramène la base à l'état qu'elle avait AVANT le script 080 : fonctions vitrine (poste, API, écrans de l'éditeur), tables propres au
--   central (réglage et interrupteur, charte, jours fériés, exclusions, journal des envois et leurs essais, clés publiques, clé des
--   identifiants publics) et séquence des envois. A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE des scripts
--   (le dernier d'abord : 080, 079, 078 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par 00_creer_base_centrale.ps1.
--   Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   NE RETIRE PAS : les trois tables miroir vitrine_publication, vitrine_horaire et vitrine_exception (script 002 régénéré, elles
--   reçoivent les envois des officines) ni leur classement « garde » au catalogue de conservation du 071 ni leurs index ix_abs_ (elles
--   continuent d'exister ; sans classement, le test « toutes les tables miroir classées » échouerait).
--   Données perdues (annoncées) : la charte (version 1 provisoire et toute version publiée ensuite), l'interrupteur et les seuils, les
--   jours fériés, les exclusions, le journal des envois, les clés publiques de signature, la clé des identifiants publics (repasser le 080
--   en tire une autre : les identifiants publics changent, donc les liens partagés). Refus clair si l'un d'eux existe (autre chose que
--   les valeurs d'origine) ; pour retirer le 080 quand même : relancer avec  -v accord_perte=1.
-- =====================================================================
SET client_encoding = 'UTF8';

\if :{?accord_perte}
\else
DO $retour$
DECLARE v_perte text := '';
BEGIN
    IF to_regclass('public.vitrine_reglage') IS NOT NULL THEN
        IF EXISTS (SELECT 1 FROM vitrine_reglage g WHERE g.active OR g.conditions_levees OR g.charte_version_exigee <> 1 OR g.gardes_validite_heures <> 6
                   OR g.officine_silence_jours <> 15 OR g.active_le IS NOT NULL) THEN v_perte := v_perte || ' interrupteur ou seuils changés ;'; END IF;
        IF EXISTS (SELECT 1 FROM vitrine_charte c WHERE c.version > 1) THEN v_perte := v_perte || ' versions de la charte publiées ;'; END IF;
        IF EXISTS (SELECT 1 FROM vitrine_jour_ferie) THEN v_perte := v_perte || ' jours fériés ;'; END IF;
        IF EXISTS (SELECT 1 FROM vitrine_exclusion) THEN v_perte := v_perte || ' exclusions ;'; END IF;
        IF EXISTS (SELECT 1 FROM vitrine_envoi) THEN v_perte := v_perte || ' journal des envois ;'; END IF;
        IF EXISTS (SELECT 1 FROM vitrine_cle_publique) THEN v_perte := v_perte || ' clés publiques de signature ;'; END IF;
    END IF;
    IF v_perte <> '' THEN
        RAISE EXCEPTION 'Retour 080 refusé : des données seraient perdues (%) ; pour retirer le 080 quand même : relancer avec -v accord_perte=1. Rien n''a été modifié.', v_perte;
    END IF;
END $retour$;
\endif

BEGIN;

-- 1. Fonctions (écrans de l'éditeur, poste, API, console, internes)
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_envois(text, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_charte_publier(text, text, text, text, boolean, text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_chartes(text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_ferie_retirer(text, date, text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_ferie_ajouter(text, date, text, text, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_feries(text, integer, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_lever(text, uuid, text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_exclure(text, uuid, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_officines(text, text, integer, text, text, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_seuils(text, integer, integer, text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_regler(text, boolean, boolean, text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_motifs(text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_etat(text);
DROP FUNCTION IF EXISTS cloud_poste_vitrine_charte(text, text);
DROP FUNCTION IF EXISTS cloud_poste_vitrine_etat(text);
DROP FUNCTION IF EXISTS cloud_vitrine_cle_retirer(text);
DROP FUNCTION IF EXISTS cloud_vitrine_cle_enregistrer(text, text);
DROP FUNCTION IF EXISTS cloud_vitrine_envoi_purger(integer);
DROP FUNCTION IF EXISTS cloud_vitrine_dernier_applique();
DROP FUNCTION IF EXISTS cloud_vitrine_envoi_noter(bigint, timestamptz, text, text, integer, integer, bigint, text, integer, integer);
DROP FUNCTION IF EXISTS cloud_vitrine_numero_suivant();
DROP FUNCTION IF EXISTS cloud_vitrine_instantane();
DROP FUNCTION IF EXISTS cloud_vitrine_evaluer_toutes();
DROP FUNCTION IF EXISTS cloud_vitrine_publiable(uuid);
DROP FUNCTION IF EXISTS cloud_vitrine_evaluer(uuid);
DROP FUNCTION IF EXISTS cloud_vitrine_id_public(uuid);
DROP FUNCTION IF EXISTS cloud_vitrine_plages_valides(smallint[]);
DROP FUNCTION IF EXISTS cloud_vitrine_telephone(text);
DROP FUNCTION IF EXISTS cloud_vitrine_texte_propre(text, integer, integer);
DROP FUNCTION IF EXISTS cloud_vitrine_texte_valide(text, integer, integer);

-- 2. Tables propres au central (les déclencheurs partent avec elles), puis leurs fonctions de garde et la séquence
DROP TABLE IF EXISTS vitrine_reglage;
DROP TABLE IF EXISTS vitrine_envoi_essai;
DROP TABLE IF EXISTS vitrine_envoi;
DROP TABLE IF EXISTS vitrine_exclusion;
DROP TABLE IF EXISTS vitrine_jour_ferie;
DROP TABLE IF EXISTS vitrine_cle_publique;
DROP TABLE IF EXISTS vitrine_cle_id_public;
DROP TABLE IF EXISTS vitrine_charte;
DROP FUNCTION IF EXISTS cloud_vitrine_envoi_garde();
DROP FUNCTION IF EXISTS cloud_vitrine_exclusion_garde();
DROP FUNCTION IF EXISTS cloud_vitrine_ferie_garde();
DROP FUNCTION IF EXISTS cloud_vitrine_charte_ajout_seul();
DROP SEQUENCE IF EXISTS vitrine_envoi_numero_seq;

COMMIT;
