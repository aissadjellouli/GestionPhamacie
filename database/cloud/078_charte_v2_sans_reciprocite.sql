-- =====================================================================
-- 078 -- Charte des réseaux, version 2 : article 7 de l'article 2 retiré (« Respecter la réciprocité : celui qui consulte accepte d'être
--   consultable ») (décision du titulaire du 2026-11-30, « ok recommandations », suite des scripts 076 et 077 ; avis juridique à confirmer)
--   * Version 2 = texte de la version 1 sans cet engagement, articles 5 et 9 corrigés (voir plus bas), le reste inchangé (titre
--     « — version 2 »). Elle est tirée du texte de la version 1 en base (fins de ligne gardées) : si ce texte n'est pas celui attendu
--     (engagement 7, titre, phrase de l'article 5 ou de l'article 9 introuvable), le script s'arrête sans rien modifier.
--   * La version 2 RETIRE une obligation sans en ajouter : les signatures des versions antérieures RESTENT VALABLES, aucune nouvelle
--     signature n'est exigée (reseau_charte.signatures_anterieures_valables = vrai pour la version 2 ; faux pour la version 1 et, par
--     défaut, pour toute version future : une version qui ajoute une obligation exige une nouvelle signature). Les nouveaux signataires
--     signent la version courante (2).
--   * cloud_charte_version_exigee(version) (interne) : plus ancienne version dont la signature vaut pour cette version = la plus haute
--     version <= elle qui exige une nouvelle signature.
--   * cloud_charte_signature_conforme(officine, version) (057 redéfinie) : signature conforme (lecture vérifiée, ou antérieure au 057)
--     d'une version comprise entre la version exigée et cette version. cloud_entraide_charte_signee (inchangée) en dépend : création,
--     demande, invitation, votes, plaintes, adhésion aux réseaux par défaut, « prêt » des réseaux du poste, recherche (zone, cascade).
--   * cloud_charte_signature_affichee(officine) (interne) : signature montrée aux écrans (version courante, sinon version antérieure
--     encore valable et conforme) : cloud_ecran_titulaire_charte (colonne version_signee ajoutée), cloud_ecran_titulaire_reseaux,
--     cloud_ecran_titulaire_reseaux_resume (colonne charte_version_signee ajoutée) et cloud_ecran_titulaire_charte_lire (une charte déjà
--     signée valablement se relit sans enregistrement ni attente).
--   * cloud_poste_reseau_charte_valable(certificat) : la charte de l'officine du certificat est-elle valablement signée ? (« Mes réseaux »
--     du poste). Accordée à pharma_cloud_api seulement.
--   * Articles 5 et 9 (décision du titulaire du 2026-11-30, « ok recommandations charte » ; mis à jour avec le script 079) : l'article 5
--     ne cite plus « consultation sans réciprocité » parmi les contrôles automatiques (retirés par le 077) ; l'article 9 dit qu'une
--     nouvelle version qui ajoute une obligation doit être signée avant toute nouvelle recherche ou adhésion, et qu'une version qui ne
--     fait qu'en retirer n'exige aucune nouvelle signature. Une base passée par la première écriture du 078 (version 2 sans ces deux
--     corrections) est corrigée en place par le script 079.
--   Gardes de rejeu ajoutées aux scripts 056 et 057. Retour : retour/078_charte_v2_sans_reciprocite_retour.sql. Prérequis : 077.
--   Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_detecter' AND prosrc LIKE '%Script 077%') THEN
        RAISE EXCEPTION 'Script 077 absent : le passer avant 078. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Versions qui gardent les signatures antérieures ----
ALTER TABLE reseau_charte ADD COLUMN IF NOT EXISTS signatures_anterieures_valables boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN reseau_charte.signatures_anterieures_valables IS 'Script 078 : vrai si la version ne fait que retirer des obligations (les signatures des versions antérieures restent valables) ; faux : nouvelle signature exigée.';

-- ---- 2. Version 2 : engagement 7 de l'article 2 retiré, articles 5 et 9 corrigés (texte identique à celui du script 079), le reste inchangé ----
DO $charte$
DECLARE v1 text; v2 text;
        v_engagement constant text := E'\\r?\\n7\\) Respecter la réciprocité : celui qui consulte accepte d''être consultable\\.';
        v_art5 constant text := 'dépannages ou offres non honorés, consultation sans réciprocité. Ces signalements';
        v_art5_v2 constant text := 'dépannages ou offres non honorés. Ces signalements';
        v_art9 constant text := 'Une nouvelle version est proposée à tous ; tant qu''elle n''est pas signée, aucune nouvelle recherche ni adhésion.';
        v_art9_v2 constant text := 'Une nouvelle version est proposée à tous ; si elle ajoute une obligation, aucune nouvelle recherche ni adhésion tant '
                                   'qu''elle n''est pas signée ; si elle ne fait qu''en retirer, aucune nouvelle signature n''est exigée.';
BEGIN
    IF EXISTS (SELECT 1 FROM reseau_charte WHERE version = 2) THEN
        IF NOT (SELECT signatures_anterieures_valables FROM reseau_charte WHERE version = 2)
           OR (SELECT texte FROM reseau_charte WHERE version = 2) ~ v_engagement THEN
            RAISE EXCEPTION 'Une version 2 de la charte existe déjà et n''est pas celle du script 078. Rien n''a été modifié.';
        END IF;
        RETURN;
    END IF;
    IF (SELECT max(version) FROM reseau_charte) IS DISTINCT FROM 1 THEN
        RAISE EXCEPTION 'Charte : version courante attendue 1 avant le script 078. Rien n''a été modifié.';
    END IF;
    SELECT texte INTO v1 FROM reseau_charte WHERE version = 1;
    IF v1 IS NULL OR v1 !~ v_engagement OR strpos(v1, 'officines — version 1') = 0 OR strpos(v1, v_art5) = 0 OR strpos(v1, v_art9) = 0 THEN
        RAISE EXCEPTION 'Charte version 1 : texte inattendu (engagement 7, titre, article 5 ou article 9 introuvable). Rien n''a été modifié.';
    END IF;
    v2 := replace(replace(replace(regexp_replace(v1, v_engagement, ''), 'officines — version 1', 'officines — version 2'),
                          v_art5, v_art5_v2), v_art9, v_art9_v2);
    INSERT INTO reseau_charte (version, texte, signatures_anterieures_valables) VALUES (2, v2, true);
    RAISE NOTICE 'Charte version 2 publiée (engagement de réciprocité retiré) ; signatures de la version 1 gardées : %',
        (SELECT count(*) FROM reseau_signature WHERE version = 1);
END $charte$;

-- ---- 3. Version exigée, conformité, signature montrée ----
CREATE OR REPLACE FUNCTION cloud_charte_version_exigee(p_version integer) RETURNS integer
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    -- Script 078 : plus haute version <= p_version qui exige une nouvelle signature (les suivantes ne font que retirer des obligations)
    SELECT coalesce(max(c.version), p_version) FROM reseau_charte c WHERE c.version <= p_version AND NOT c.signatures_anterieures_valables
$$;

CREATE OR REPLACE FUNCTION cloud_charte_signature_conforme(p_officine uuid, p_version integer) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    -- Script 078 : une signature conforme d'une version antérieure encore valable vaut pour cette version
    SELECT EXISTS (SELECT 1 FROM reseau_charte c WHERE c.version = p_version)
       AND EXISTS (SELECT 1 FROM reseau_signature s CROSS JOIN reseau_charte_reglage g
                   WHERE s.officine_id = p_officine AND s.version <= p_version AND s.version >= cloud_charte_version_exigee(p_version)
                     AND (s.lecture_verifiee OR (s.signe_le < g.exige_depuis AND NOT g.relecture_anterieures)))
$$;

-- Signature montrée aux écrans : celle de la version courante (comme avant), sinon la plus récente d'une version antérieure encore
-- valable et conforme. Aucune ligne : charte à signer.
CREATE OR REPLACE FUNCTION cloud_charte_signature_affichee(p_officine uuid) RETURNS TABLE (version integer, signe_le timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    -- Script 078
    WITH courante AS (SELECT max(c.version) AS v FROM reseau_charte c)
    SELECT s.version, s.signe_le
    FROM reseau_signature s CROSS JOIN courante k CROSS JOIN reseau_charte_reglage g
    WHERE s.officine_id = p_officine AND s.version <= k.v AND s.version >= cloud_charte_version_exigee(k.v)
      AND (s.version = k.v OR s.lecture_verifiee OR (s.signe_le < g.exige_depuis AND NOT g.relecture_anterieures))
    ORDER BY s.version DESC LIMIT 1
$$;

-- ---- 4. Écrans du titulaire ----
-- Charte courante, signature montrée et version signée (colonne ajoutée : la fonction est recréée une fois, droits rendus en 6)
DO $recreer$ BEGIN
    IF to_regprocedure('public.cloud_ecran_titulaire_charte(text,uuid)') IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM pg_proc WHERE oid = 'public.cloud_ecran_titulaire_charte(text,uuid)'::regprocedure AND 'version_signee' = ANY (proargnames)) THEN
        DROP FUNCTION cloud_ecran_titulaire_charte(text, uuid);
    END IF;
    IF to_regprocedure('public.cloud_ecran_titulaire_reseaux_resume(text)') IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM pg_proc WHERE oid = 'public.cloud_ecran_titulaire_reseaux_resume(text)'::regprocedure AND 'charte_version_signee' = ANY (proargnames)) THEN
        DROP FUNCTION cloud_ecran_titulaire_reseaux_resume(text);
    END IF;
END $recreer$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_charte(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (version integer, texte text, publiee_le timestamptz, signee_le timestamptz, version_signee integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; s record;
BEGIN
    -- Script 078 : une signature d'une version antérieure encore valable est montrée (avec sa version)
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseaux_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    SELECT * INTO s FROM cloud_charte_signature_affichee(p_officine);
    RETURN QUERY
        SELECT c.version, c.texte, c.publiee_le, s.signe_le, s.version
        FROM reseau_charte c ORDER BY c.version DESC LIMIT 1;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseaux(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (rang integer, niveau text, code_reseau text, libelle text, indisponible text, adherent boolean, adhere_le timestamptz,
               charte_version integer, charte_signee_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_version integer;
BEGIN
    -- Script 078 : charte_signee_le = signature montrée (version courante, ou antérieure encore valable)
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseaux_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    SELECT max(c.version) INTO v_version FROM reseau_charte c;
    RETURN QUERY
        SELECT p.rang, p.niveau, p.code, p.libelle, p.motif, a.officine_id IS NOT NULL, a.adhere_le, v_version,
               (SELECT s.signe_le FROM cloud_charte_signature_affichee(p_officine) s)
        FROM cloud_reseau_defaut_proposes(p_officine) p
        LEFT JOIN reseau_defaut_adhesion a ON a.officine_id = p_officine AND a.niveau = p.niveau
        ORDER BY p.rang;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseaux_resume(p_empreinte_jeton text)
RETURNS TABLE (id uuid, libelle text, acces boolean, charte_version integer, charte_signee_le timestamptz, defaut_rejoints integer,
               entraide integer, demandes_a_traiter integer, votes_ouverts integer, signalements_30j integer, charte_version_signee integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_version integer; n integer := 0; o record;
BEGIN
    -- Script 078 : signature montrée (version courante, ou antérieure encore valable) et sa version
    SELECT * INTO v FROM cloud_ecran_titulaire(p_empreinte_jeton);
    SELECT max(c.version) INTO v_version FROM reseau_charte c;
    FOR o IN SELECT x.officine_id AS o_id, coalesce(r.nom, f.libelle) AS o_nom,
                    ('reseaux' = ANY (x.droits)) AS o_acces
             FROM compte_officine x
             JOIN officine f ON f.id = x.officine_id
             LEFT JOIN reseau_officine r ON r.officine_id = x.officine_id
             WHERE x.compte_id = v.compte_id AND x.retire_le IS NULL
             ORDER BY lower(coalesce(r.nom, f.libelle)), x.officine_id LIMIT 50 LOOP
        n := n + 1;
        IF NOT o.o_acces THEN
            RETURN QUERY SELECT o.o_id, o.o_nom, false, v_version, NULL::timestamptz, NULL::int, NULL::int, NULL::int, NULL::int, NULL::int, NULL::int;
            CONTINUE;
        END IF;
        RETURN QUERY SELECT o.o_id, o.o_nom, true, v_version,
            (SELECT s.signe_le FROM cloud_charte_signature_affichee(o.o_id) s),
            (SELECT count(*)::int FROM reseau_defaut_adhesion a WHERE a.officine_id = o.o_id),
            (SELECT count(*)::int FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
              WHERE m.officine_id = o.o_id),
            -- Demandes d'entrée ouvertes dans les réseaux dont l'officine est membre, auxquelles elle n'a pas encore répondu
            (SELECT count(*)::int FROM reseau_entraide_demande d
              JOIN reseau_entraide_membre m ON m.reseau_id = d.reseau_id AND m.officine_id = o.o_id
              WHERE d.statut = 'ouverte' AND d.expire_le > now() AND d.officine_id <> o.o_id
                AND NOT EXISTS (SELECT 1 FROM reseau_entraide_reponse p WHERE p.demande_id = d.id AND p.officine_id = o.o_id)),
            (SELECT count(*)::int FROM reseau_vote t
              JOIN reseau_entraide_membre m ON m.reseau_id = t.entraide_id AND m.officine_id = o.o_id
              WHERE t.statut = 'ouvert' AND t.echeance > now()),
            (SELECT count(*)::int FROM reseau_signalement g WHERE g.officine_id = o.o_id AND g.cree_le > now() - interval '30 days'),
            (SELECT s.version FROM cloud_charte_signature_affichee(o.o_id) s);
    END LOOP;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'reseaux_resume', 'ok', 'officines:' || n);
END $$;

-- Lecture d'une partie (057 redéfinie) : une charte déjà signée valablement (version courante ou antérieure encore valable) se relit
-- sans enregistrement ni attente
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_charte_lire(p_empreinte_jeton text, p_officine uuid, p_version integer, p_partie integer)
RETURNS TABLE (version integer, partie integer, parties integer, texte text, signee_le timestamptz, lecture_complete boolean,
               premiere_lecture_le timestamptz, signature_possible_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; c reseau_charte; n integer; p integer; v_sig timestamptz; v_prem timestamptz; v_nb integer; v_delai integer;
        v_part integer; v_max integer; v_max_le timestamptz; v_der_le timestamptz;
BEGIN
    -- Script 078 : signature montrée (cloud_charte_signature_affichee) au lieu de la seule signature de la version courante
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_charte_lecture');
    IF NOT v.ouverte THEN RETURN; END IF;
    SELECT * INTO c FROM reseau_charte x ORDER BY x.version DESC LIMIT 1;
    IF c.version IS NULL OR p_version IS DISTINCT FROM c.version THEN RETURN; END IF;
    SELECT count(*)::integer INTO n FROM cloud_charte_parties(c.texte);
    p := least(greatest(coalesce(p_partie, 1), 1), n);
    SELECT s.signe_le INTO v_sig FROM cloud_charte_signature_affichee(p_officine) s;
    SELECT g.lecture_partie_secondes INTO v_part FROM reseau_charte_reglage g;
    IF v_sig IS NULL THEN
        -- 15 s par partie : une partie pas encore lue n'est rendue que si c'est la suivante de la dernière lue et que celle-ci est
        -- affichée depuis assez longtemps ; sinon la dernière partie permise est rendue de nouveau (l'écran l'explique)
        SELECT l.partie, l.affichee_le INTO v_max, v_max_le FROM reseau_charte_lecture l
        WHERE l.officine_id = p_officine AND l.version = c.version AND l.compte_id = v.compte_id AND l.partie <= n
        ORDER BY l.partie DESC LIMIT 1;
        IF v_part > 0 AND NOT EXISTS (SELECT 1 FROM reseau_charte_lecture l WHERE l.officine_id = p_officine AND l.version = c.version
                       AND l.compte_id = v.compte_id AND l.partie = p) THEN
            IF p > coalesce(v_max, 0) + 1 THEN p := least(coalesce(v_max, 0) + 1, n); END IF;
            IF p > 1 AND p = coalesce(v_max, 0) + 1 AND clock_timestamp() < v_max_le + make_interval(secs => v_part) THEN p := v_max; END IF;
        END IF;
        INSERT INTO reseau_charte_lecture (officine_id, version, compte_id, partie, affichee_le)
        VALUES (p_officine, c.version, v.compte_id, p, clock_timestamp()) ON CONFLICT DO NOTHING;
    END IF;
    SELECT count(*)::integer, min(l.affichee_le) INTO v_nb, v_prem FROM reseau_charte_lecture l
    WHERE l.officine_id = p_officine AND l.version = c.version AND l.compte_id = v.compte_id AND l.partie <= n;
    SELECT g.lecture_minimale_secondes INTO v_delai FROM reseau_charte_reglage g;
    SELECT l.affichee_le INTO v_der_le FROM reseau_charte_lecture l
    WHERE l.officine_id = p_officine AND l.version = c.version AND l.compte_id = v.compte_id AND l.partie = n;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_charte_lecture', 'ok', 'charte:v' || c.version || ':p' || p || ':' || n);
    RETURN QUERY SELECT c.version, p, n, (SELECT q.texte FROM cloud_charte_parties(c.texte) q WHERE q.partie = p), v_sig, v_nb = n, v_prem,
                        greatest(v_prem + make_interval(secs => v_delai), v_der_le + make_interval(secs => v_part));
END $$;

-- ---- 5. Poste : charte valablement signée (« Mes réseaux ») ----
CREATE OR REPLACE FUNCTION cloud_poste_reseau_charte_valable(p_certificat text) RETURNS boolean
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    -- Script 078 : signature conforme de la version courante, ou d'une version antérieure encore valable
    RETURN cloud_entraide_charte_signee(v_off);
END $$;

-- ---- 6. Droits ----
REVOKE ALL ON FUNCTION cloud_charte_version_exigee(integer), cloud_charte_signature_affichee(uuid), cloud_poste_reseau_charte_valable(text),
    cloud_ecran_titulaire_charte(text, uuid), cloud_ecran_titulaire_reseaux_resume(text) FROM PUBLIC;
DO $droits$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN
        GRANT EXECUTE ON FUNCTION cloud_poste_reseau_charte_valable(text) TO pharma_cloud_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN
        GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_charte(text, uuid), cloud_ecran_titulaire_reseaux_resume(text) TO pharma_cloud_ecrans;
    END IF;
END $droits$;
COMMENT ON FUNCTION cloud_poste_reseau_charte_valable(text) IS 'Réseaux d''officines (script 078) : la charte de l''officine du certificat est-elle valablement signée (version courante, ou antérieure encore valable) ?';
COMMENT ON FUNCTION cloud_ecran_titulaire_reseaux_resume(text) IS 'Résumé des réseaux de chaque officine du titulaire (scripts 056 et 078) ; accès = droit reseaux (script 055) ; signature de la charte montrée avec sa version ; aucune donnée de stock.';
