-- =====================================================================
-- Retour arrière du script central 078 (charte des réseaux, version 2 sans l'engagement de réciprocité)
--   Rend les définitions du 057 (cloud_charte_signature_conforme, cloud_ecran_titulaire_charte_lire), du 047/055
--   (cloud_ecran_titulaire_charte, cloud_ecran_titulaire_reseaux) et du 056 (cloud_ecran_titulaire_reseaux_resume) ; retire les fonctions
--   du 078, la version 2 de la charte et la colonne reseau_charte.signatures_anterieures_valables.
--   REFUSÉ (rien n'est modifié) si la version 2 a déjà servi : signature, lecture enregistrée ou adhésion à un réseau par défaut sous la
--   version 2 (ces données ne sont jamais effacées par un retour ; décision à prendre par le titulaire).
--   A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE des scripts (avant le retour du 077) ; ce dossier n'est jamais
--   lu par les outils de mise à jour ni par 00_creer_base_centrale.ps1. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $controle$
DECLARE s bigint; l bigint; a bigint;
BEGIN
    IF to_regclass('public.reseau_charte') IS NULL OR NOT EXISTS (SELECT 1 FROM reseau_charte WHERE version = 2) THEN RETURN; END IF;
    SELECT count(*) INTO s FROM reseau_signature WHERE version = 2;
    SELECT count(*) INTO l FROM reseau_charte_lecture WHERE version = 2;
    SELECT count(*) INTO a FROM reseau_defaut_adhesion WHERE charte_version = 2;
    IF s + l + a > 0 THEN
        RAISE EXCEPTION 'Retour du 078 refusé : la version 2 de la charte a déjà servi (% signature(s), % lecture(s), % adhésion(s)). Rien n''a été modifié.', s, l, a;
    END IF;
END $controle$;

-- ---- Définitions d'avant le 078 (copies exactes) ----
CREATE OR REPLACE FUNCTION cloud_charte_signature_conforme(p_officine uuid, p_version integer) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM reseau_signature s CROSS JOIN reseau_charte_reglage g
                   WHERE s.officine_id = p_officine AND s.version = p_version
                     AND (s.lecture_verifiee OR (s.signe_le < g.exige_depuis AND NOT g.relecture_anterieures)))
$$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_charte_lire(p_empreinte_jeton text, p_officine uuid, p_version integer, p_partie integer)
RETURNS TABLE (version integer, partie integer, parties integer, texte text, signee_le timestamptz, lecture_complete boolean,
               premiere_lecture_le timestamptz, signature_possible_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; c reseau_charte; n integer; p integer; v_sig timestamptz; v_prem timestamptz; v_nb integer; v_delai integer;
        v_part integer; v_max integer; v_max_le timestamptz; v_der_le timestamptz;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_charte_lecture');
    IF NOT v.ouverte THEN RETURN; END IF;
    SELECT * INTO c FROM reseau_charte x ORDER BY x.version DESC LIMIT 1;
    IF c.version IS NULL OR p_version IS DISTINCT FROM c.version THEN RETURN; END IF;
    SELECT count(*)::integer INTO n FROM cloud_charte_parties(c.texte);
    p := least(greatest(coalesce(p_partie, 1), 1), n);
    SELECT s.signe_le INTO v_sig FROM reseau_signature s WHERE s.officine_id = p_officine AND s.version = c.version;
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

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseaux(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (rang integer, niveau text, code_reseau text, libelle text, indisponible text, adherent boolean, adhere_le timestamptz,
               charte_version integer, charte_signee_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_version integer;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseaux_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    SELECT max(c.version) INTO v_version FROM reseau_charte c;
    RETURN QUERY
        SELECT p.rang, p.niveau, p.code, p.libelle, p.motif, a.officine_id IS NOT NULL, a.adhere_le, v_version,
               (SELECT s.signe_le FROM reseau_signature s WHERE s.officine_id = p_officine AND s.version = v_version)
        FROM cloud_reseau_defaut_proposes(p_officine) p
        LEFT JOIN reseau_defaut_adhesion a ON a.officine_id = p_officine AND a.niveau = p.niveau
        ORDER BY p.rang;
END $$;

-- Colonne ajoutée par le 078 : fonctions recréées avec leur ancienne forme, droits rendus
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_charte(text, uuid);
CREATE FUNCTION cloud_ecran_titulaire_charte(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (version integer, texte text, publiee_le timestamptz, signee_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseaux_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY
        SELECT c.version, c.texte, c.publiee_le,
               (SELECT s.signe_le FROM reseau_signature s WHERE s.officine_id = p_officine AND s.version = c.version)
        FROM reseau_charte c ORDER BY c.version DESC LIMIT 1;
END $$;

DROP FUNCTION IF EXISTS cloud_ecran_titulaire_reseaux_resume(text);
CREATE FUNCTION cloud_ecran_titulaire_reseaux_resume(p_empreinte_jeton text)
RETURNS TABLE (id uuid, libelle text, acces boolean, charte_version integer, charte_signee_le timestamptz, defaut_rejoints integer,
               entraide integer, demandes_a_traiter integer, votes_ouverts integer, signalements_30j integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_version integer; n integer := 0; o record;
BEGIN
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
            RETURN QUERY SELECT o.o_id, o.o_nom, false, v_version, NULL::timestamptz, NULL::int, NULL::int, NULL::int, NULL::int, NULL::int;
            CONTINUE;
        END IF;
        RETURN QUERY SELECT o.o_id, o.o_nom, true, v_version,
            (SELECT s.signe_le FROM reseau_signature s WHERE s.officine_id = o.o_id AND s.version = v_version),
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
            (SELECT count(*)::int FROM reseau_signalement g WHERE g.officine_id = o.o_id AND g.cree_le > now() - interval '30 days');
    END LOOP;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'reseaux_resume', 'ok', 'officines:' || n);
END $$;

REVOKE ALL ON FUNCTION cloud_ecran_titulaire_charte(text, uuid), cloud_ecran_titulaire_reseaux_resume(text) FROM PUBLIC;
DO $droits$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN
        GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_charte(text, uuid), cloud_ecran_titulaire_reseaux_resume(text) TO pharma_cloud_ecrans;
    END IF;
END $droits$;
COMMENT ON FUNCTION cloud_ecran_titulaire_reseaux_resume(text) IS 'Résumé des réseaux de chaque officine du titulaire (script 056) ; accès = droit reseaux (script 055) ; aucune donnée de stock.';

-- ---- Fonctions, version 2 et colonne du 078 ----
DROP FUNCTION IF EXISTS cloud_poste_reseau_charte_valable(text);
DROP FUNCTION IF EXISTS cloud_charte_signature_affichee(uuid);
DROP FUNCTION IF EXISTS cloud_charte_version_exigee(integer);
DO $version2$ BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'reseau_charte'
               AND column_name = 'signatures_anterieures_valables') THEN
        DELETE FROM reseau_charte WHERE version = 2 AND signatures_anterieures_valables;
    END IF;
END $version2$;
ALTER TABLE reseau_charte DROP COLUMN IF EXISTS signatures_anterieures_valables;
