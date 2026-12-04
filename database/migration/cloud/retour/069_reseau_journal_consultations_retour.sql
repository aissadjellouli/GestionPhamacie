-- =====================================================================
-- Retour arrière du script central 069 (journal des consultations allégé, découpé par jour et purgé)
--   Ramène la base à l'état qu'elle avait AVANT le script 069. A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE
--   des scripts (le dernier d'abord : 069, 068 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Le détail est reconverti en table reseau_consultation classique (textes reconstitués, ordre d'écriture gardé, détection des abus non
--   relancée) : aucune ligne du détail n'est perdue. Les lignes du groupe écrites avant le script 062 (réseau vide) reviennent avec le
--   réseau « groupe ».
--   Données perdues (annoncées) : les résumés quotidiens (reseau_consultation_jour, reseau_recherche_jour), recalculables depuis le détail
--   tant que ses jours existent encore. Refus clair s'il existe des résumés de jours dont le détail a déjà été purgé (plus de 92 jours) :
--   pour les perdre exprès, lancer avec  -v accord_perte=1.
--   Les anciennes définitions sont retrouvées en rejouant les scripts concernés (commande psql « ir », chemins relatifs à ce dossier),
--   après suppression des fonctions redéfinies par le 069 (leurs gardes de rejeu ne s'appliquent plus) : 046 (table), 053 (colonne
--   reseau, déclencheur de détection), 059 (cloud_reseau_detecter), 062 (recherche_id, groupe, consultations), 066 (faits), 067 et 068
--   (recherche réseau par réseau, cascade).
-- =====================================================================
SET client_encoding = 'UTF8';

\if :{?accord_perte}
\else
DO $retour$
DECLARE v_seul boolean := false;
BEGIN
    IF to_regclass('public.reseau_journal_jour_resume') IS NOT NULL AND to_regclass('public.reseau_consultation_detail') IS NOT NULL THEN
        EXECUTE $q$SELECT EXISTS (SELECT 1 FROM reseau_journal_jour_resume s
                     WHERE to_regclass('public.reseau_consultation_detail_j' || to_char(s.jour, 'YYYYMMDD')) IS NULL)$q$ INTO v_seul;
    END IF;
    IF v_seul THEN
        RAISE EXCEPTION 'Retour 069 refusé : des résumés quotidiens existent pour des jours dont le détail est déjà purgé (les perdre exprès : relancer avec -v accord_perte=1). Rien n''a été modifié.';
    END IF;
END $retour$;
\endif

-- 1. Détail recopié dans une table d'attente (forme d'avant le 069), puis vue, détail, références, résumés et fonctions du 069 supprimés
DO $retour$
DECLARE n bigint; f text;
BEGIN
    IF to_regclass('public.reseau_consultation_detail') IS NULL THEN
        RAISE NOTICE 'Retour 069 : journal déjà classique, rien à reconvertir';
        RETURN;
    END IF;
    IF to_regclass('public.reseau_consultation_retour_069') IS NULL THEN
        CREATE TABLE reseau_consultation_retour_069 AS
        SELECT v.id, v.officine_cherche, v.officine_consultee, v.cercle, v.cle, v.quantite_demandee, v.resultat, v.le, v.reseau, v.recherche_id
        FROM reseau_consultation v;
    END IF;
    SELECT count(*) INTO n FROM reseau_consultation_detail;
    IF (SELECT count(*) FROM reseau_consultation_retour_069) <> n THEN
        RAISE EXCEPTION 'Retour 069 : copie incomplète du journal. Rien n''a été modifié.';
    END IF;
    DROP VIEW IF EXISTS reseau_consultation;
    DROP TABLE reseau_consultation_detail;
    DROP TABLE IF EXISTS reseau_consultation_jour, reseau_recherche_jour, reseau_journal_jour_resume, reseau_journal_produit,
        reseau_journal_niveau, reseau_journal_resultat;
    -- Fonctions redéfinies par le 069 : supprimées (gardes de rejeu levées), recréées par les anciens scripts ci-dessous
    FOREACH f IN ARRAY ARRAY['cloud_poste_reseau_groupe(text, text, text, integer)', 'cloud_poste_reseau_consultations(text, integer, integer)',
                             'cloud_poste_reseau_zone(text, text, text, text, integer)', 'cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid)',
                             'cloud_reseau_faits(uuid, text)', 'cloud_reseau_faits_plainte(uuid, text)', 'cloud_reseau_detecter()'] LOOP
        IF EXISTS (SELECT 1 FROM pg_proc p WHERE p.oid = to_regprocedure('public.' || f) AND p.prosrc LIKE '%Script 069%') THEN
            EXECUTE 'DROP FUNCTION public.' || f;
        END IF;
    END LOOP;
    PERFORM cloud_journaliser(NULL, NULL, 'reseau_journal_retour', format('retour arrière du script 069 : %s ligne(s) du journal reconverties', n));
END $retour$;
DROP FUNCTION IF EXISTS cloud_reseau_journal_entretenir();
DROP FUNCTION IF EXISTS cloud_reseau_journal_resumer(date);
DROP FUNCTION IF EXISTS cloud_reseau_journal_reclasser();
DROP FUNCTION IF EXISTS cloud_reseau_journal_partition(date);
DROP FUNCTION IF EXISTS cloud_reseau_journal_produit(text);
DROP FUNCTION IF EXISTS cloud_reseau_journal_lus_du_jour(uuid, timestamptz);
DROP FUNCTION IF EXISTS cloud_reseau_journal_resultat(text);
DROP FUNCTION IF EXISTS cloud_reseau_journal_refus(text);
DROP FUNCTION IF EXISTS cloud_reseau_journal_reseau(smallint, uuid);
DROP FUNCTION IF EXISTS cloud_reseau_journal_niveau(text, text);
DROP FUNCTION IF EXISTS cloud_reseau_consultation_vue_ajout();
DROP FUNCTION IF EXISTS cloud_reseau_journal_resume_garde();
DROP FUNCTION IF EXISTS cloud_reseau_journal_resume_limite();
DROP FUNCTION IF EXISTS cloud_reseau_journal_ajout_seul();

-- 2. Table et définitions d'avant le 069
\ir ../046_reseau_groupe.sql
\ir ../053_reseau_votes_plaintes_sanctions.sql
\ir ../059_reseau_corrections_votes_plaintes.sql
\ir ../062_reseau_rs4_zone_entraide.sql
\ir ../066_reseau_exceptions_poste.sql
\ir ../067_reseau_recherche_cascade.sql
\ir ../068_reseau_recherche_detenteurs.sql

-- 3. Lignes reconverties dans la table classique (ordre d'écriture gardé ; détection des abus non relancée), table d'attente supprimée
DO $retour$
DECLARE n bigint; m bigint;
BEGIN
    IF to_regclass('public.reseau_consultation_retour_069') IS NULL THEN
        RETURN;
    END IF;
    SELECT count(*) INTO n FROM reseau_consultation_retour_069;
    ALTER TABLE reseau_consultation DISABLE TRIGGER trg_reseau_consultation_detecter;
    INSERT INTO reseau_consultation (officine_cherche, officine_consultee, cercle, cle, quantite_demandee, resultat, le, reseau, recherche_id)
    SELECT r.officine_cherche, r.officine_consultee, r.cercle, r.cle, r.quantite_demandee, r.resultat, r.le, r.reseau, r.recherche_id
    FROM reseau_consultation_retour_069 r ORDER BY r.id;
    GET DIAGNOSTICS m = ROW_COUNT;
    ALTER TABLE reseau_consultation ENABLE TRIGGER trg_reseau_consultation_detecter;
    IF m <> n THEN
        RAISE EXCEPTION 'Retour 069 : % ligne(s) reconverties sur %', m, n;
    END IF;
    DROP TABLE reseau_consultation_retour_069;
END $retour$;
