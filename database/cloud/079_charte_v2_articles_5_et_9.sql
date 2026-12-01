-- =====================================================================
-- 079 -- Charte des réseaux, version 2 corrigée EN PLACE : articles 5 et 9 (décision du titulaire du 2026-11-30, « ok recommandations
--   charte », suite du script 078)
--   * Article 5 : « consultation sans réciprocité » retirée de la liste des contrôles automatiques (contrôle supprimé par le 077) ; le
--     reste de l'article inchangé.
--   * Article 9 : « Une nouvelle version est proposée à tous ; tant qu'elle n'est pas signée, aucune nouvelle recherche ni adhésion. »
--     devient « Une nouvelle version est proposée à tous ; si elle ajoute une obligation, aucune nouvelle recherche ni adhésion tant
--     qu'elle n'est pas signée ; si elle ne fait qu'en retirer, aucune nouvelle signature n'est exigée. » (règle déjà appliquée par le
--     078 : reseau_charte.signatures_anterieures_valables).
--   * Pas de version 3 : la version 2 n'a encore été ni signée ni lue (vérifié sur la base de dev le 2026-11-30). Le texte de la version 2
--     n'est corrigé que s'il est EXACTEMENT celui de la première écriture du 078, recalculé depuis la version 1 en base (fins de ligne
--     gardées : base sans retours chariot ou installation en CRLF). Version 2 déjà signée, lue ou choisie à une adhésion à un réseau
--     par défaut, ou version 3 publiée : AVERTISSEMENT (WARNING) et rien n'est modifié, sans arrêter le rejeu des scripts (étape 10.2
--     de la mise en production) ; la version 2 garde alors le texte de la première écriture du 078 (décision du titulaire). Seul un
--     texte vraiment inattendu (version 1 ou 2) arrête le script, sans rien modifier. Les tables comptées sont verrouillées avant le
--     comptage (aucune signature, lecture, adhésion ni nouvelle version entre le comptage et la correction). Version 2 déjà corrigée
--     (installation neuve : le 078 écrit directement le texte corrigé, ou rejeu) : rien à faire. Date de publication inchangée.
--   Aucune fonction ni droit modifié. Retour : retour/079_charte_v2_articles_5_et_9_retour.sql. Prérequis : 078. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_charte_version_exigee(integer)') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'reseau_charte'
                      AND column_name = 'signatures_anterieures_valables') THEN
        RAISE EXCEPTION 'Script 078 absent : le passer avant 079. Rien n''a été modifié.';
    END IF;
END $prerequis$;

DO $charte$
DECLARE v1 text; v2 text; v2_avant text; v2_corrige text; s bigint; l bigint; a bigint;
        v_engagement constant text := E'\\r?\\n7\\) Respecter la réciprocité : celui qui consulte accepte d''être consultable\\.';
        v_art5 constant text := 'dépannages ou offres non honorés, consultation sans réciprocité. Ces signalements';
        v_art5_v2 constant text := 'dépannages ou offres non honorés. Ces signalements';
        v_art9 constant text := 'Une nouvelle version est proposée à tous ; tant qu''elle n''est pas signée, aucune nouvelle recherche ni adhésion.';
        v_art9_v2 constant text := 'Une nouvelle version est proposée à tous ; si elle ajoute une obligation, aucune nouvelle recherche ni adhésion tant '
                                   'qu''elle n''est pas signée ; si elle ne fait qu''en retirer, aucune nouvelle signature n''est exigée.';
BEGIN
    -- Verrous avant tout comptage, gardés jusqu'à la fin : la table des versions (aucune version 3 publiée entre-temps) et la ligne de
    -- la version 2, référencée par les signatures, lectures et adhésions (leur clé étrangère attend la fin de la correction).
    LOCK TABLE reseau_charte IN SHARE ROW EXCLUSIVE MODE;
    SELECT texte INTO v1 FROM reseau_charte WHERE version = 1;
    SELECT texte INTO v2 FROM reseau_charte WHERE version = 2 FOR UPDATE;
    IF v1 IS NULL OR v2 IS NULL THEN
        RAISE EXCEPTION 'Charte : versions 1 et 2 attendues (script 078). Rien n''a été modifié.';
    END IF;
    IF v1 !~ v_engagement OR strpos(v1, 'officines — version 1') = 0 OR strpos(v1, v_art5) = 0 OR strpos(v1, v_art9) = 0 THEN
        RAISE EXCEPTION 'Charte version 1 : texte inattendu (engagement 7, titre, article 5 ou article 9 introuvable). Rien n''a été modifié.';
    END IF;
    -- Version 2 de la première écriture du 078, puis version 2 corrigée (même calcul que le 078 actuel)
    v2_avant := replace(regexp_replace(v1, v_engagement, ''), 'officines — version 1', 'officines — version 2');
    v2_corrige := replace(replace(v2_avant, v_art5, v_art5_v2), v_art9, v_art9_v2);
    IF v2 = v2_corrige THEN
        RAISE NOTICE 'Charte version 2 : articles 5 et 9 déjà corrigés, rien à faire.';
        RETURN;
    END IF;
    IF v2 <> v2_avant THEN
        RAISE EXCEPTION 'Charte version 2 : texte inattendu (ni celui du script 078 avant correction, ni le texte corrigé). Rien n''a été modifié.';
    END IF;
    IF (SELECT max(version) FROM reseau_charte) <> 2 THEN
        RAISE WARNING 'Charte : la version 2 n''est plus la version courante, correction en place non faite (version 2 gardée dans le texte du script 078). Rien n''a été modifié.';
        RETURN;
    END IF;
    SELECT count(*) INTO s FROM reseau_signature WHERE version = 2;
    SELECT count(*) INTO l FROM reseau_charte_lecture WHERE version = 2;
    SELECT count(*) INTO a FROM reseau_defaut_adhesion WHERE charte_version = 2;
    IF s + l + a > 0 THEN
        RAISE WARNING 'Charte version 2 déjà signée, lue ou acceptée à une adhésion (% signature(s), % lecture(s), % adhésion(s)) : correction en place non faite (version 2 gardée dans le texte du script 078). Rien n''a été modifié.', s, l, a;
        RETURN;
    END IF;
    UPDATE reseau_charte SET texte = v2_corrige WHERE version = 2 AND texte = v2_avant;
    RAISE NOTICE 'Charte version 2 corrigée en place (article 5 : « consultation sans réciprocité » retirée ; article 9 : nouvelle signature seulement pour une version qui ajoute une obligation).';
END $charte$;
