-- =====================================================================
-- Retour arrière du script central 079 (charte des réseaux, version 2 : articles 5 et 9 corrigés en place)
--   Rend à la version 2 le texte de la première écriture du 078 (article 5 citant « consultation sans réciprocité », article 9 exigeant
--   la signature de toute nouvelle version), recalculé depuis la version 1 en base. Vaut aussi pour une installation neuve (le 078 y
--   écrit directement le texte corrigé) : le texte d'avant le 079 est celui de la première écriture du 078.
--   REFUSÉ (rien n'est modifié) si la version 2 a déjà été signée, lue ou acceptée à une adhésion à un réseau par défaut (texte déjà
--   montré ou accepté ; décision à prendre par le titulaire), ou si une version 3 existe. Tables comptées verrouillées avant le comptage.
--   Version 2 absente ou déjà dans son texte d'avant : rien à faire. Texte de la version 2 inattendu : refusé.
--   A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE des scripts (avant le retour du 078) ; ce dossier n'est jamais
--   lu par les outils de mise à jour ni par 00_creer_base_centrale.ps1. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE v1 text; v2 text; v2_avant text; v2_corrige text; s bigint; l bigint; a bigint;
        v_engagement constant text := E'\\r?\\n7\\) Respecter la réciprocité : celui qui consulte accepte d''être consultable\\.';
        v_art5 constant text := 'dépannages ou offres non honorés, consultation sans réciprocité. Ces signalements';
        v_art5_v2 constant text := 'dépannages ou offres non honorés. Ces signalements';
        v_art9 constant text := 'Une nouvelle version est proposée à tous ; tant qu''elle n''est pas signée, aucune nouvelle recherche ni adhésion.';
        v_art9_v2 constant text := 'Une nouvelle version est proposée à tous ; si elle ajoute une obligation, aucune nouvelle recherche ni adhésion tant '
                                   'qu''elle n''est pas signée ; si elle ne fait qu''en retirer, aucune nouvelle signature n''est exigée.';
BEGIN
    IF to_regclass('public.reseau_charte') IS NULL THEN RETURN; END IF;
    -- Verrous avant tout comptage (voir le script 079)
    LOCK TABLE reseau_charte IN SHARE ROW EXCLUSIVE MODE;
    SELECT texte INTO v1 FROM reseau_charte WHERE version = 1;
    SELECT texte INTO v2 FROM reseau_charte WHERE version = 2 FOR UPDATE;
    IF v1 IS NULL OR v2 IS NULL THEN RETURN; END IF;
    v2_avant := replace(regexp_replace(v1, v_engagement, ''), 'officines — version 1', 'officines — version 2');
    v2_corrige := replace(replace(v2_avant, v_art5, v_art5_v2), v_art9, v_art9_v2);
    IF v2 = v2_avant THEN RETURN; END IF;
    IF v2 <> v2_corrige OR v2_corrige = v2_avant THEN
        RAISE EXCEPTION 'Retour du 079 refusé : texte de la version 2 inattendu. Rien n''a été modifié.';
    END IF;
    IF (SELECT max(version) FROM reseau_charte) <> 2 THEN
        RAISE EXCEPTION 'Retour du 079 refusé : la version 2 n''est plus la version courante. Rien n''a été modifié.';
    END IF;
    SELECT count(*) INTO s FROM reseau_signature WHERE version = 2;
    SELECT count(*) INTO l FROM reseau_charte_lecture WHERE version = 2;
    SELECT count(*) INTO a FROM reseau_defaut_adhesion WHERE charte_version = 2;
    IF s + l + a > 0 THEN
        RAISE EXCEPTION 'Retour du 079 refusé : la version 2 corrigée a déjà été signée, lue ou acceptée à une adhésion (% signature(s), % lecture(s), % adhésion(s)). Rien n''a été modifié.', s, l, a;
    END IF;
    UPDATE reseau_charte SET texte = v2_avant WHERE version = 2 AND texte = v2_corrige;
END $retour$;
