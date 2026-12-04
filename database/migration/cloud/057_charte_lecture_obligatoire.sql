-- =====================================================================
-- 057 -- Lecture obligatoire de la charte des réseaux avant la signature (demande du titulaire du 2026-11-29 : « avant d'accepter
--   l'adhésion à un réseau, il faut s'assurer que le titulaire a ouvert la charte et l'a lue »)
--   * La charte s'affiche PAR PARTIES (cloud_charte_parties : une partie par article ; le préambule reçoit le titre et l'introduction).
--     Chaque partie affichée à un compte, pour une officine et une version, est enregistrée (reseau_charte_lecture : compte,
--     officine, version, partie, heure du premier affichage ; ajout seul) par cloud_ecran_titulaire_charte_lire(jeton, officine,
--     version, partie), qui note la lecture au journal des accès. Une charte déjà signée pour l'officine se relit sans nouvel
--     enregistrement.
--   * La signature (cloud_ecran_titulaire_signer_charte, redéfinie) est REFUSÉE si les parties de la version n'ont pas toutes été
--     affichées par CE compte pour CETTE officine (statut « charte_non_lue »), ou si le temps minimal de lecture n'est pas écoulé
--     depuis le premier affichage (statut « charte_lecture_trop_rapide »). Contrôles AVANT le code de confirmation.
--   * Temps minimal (décision du titulaire du 2026-11-29 : « les deux ») : 120 secondes AU TOTAL depuis le premier affichage
--     (reseau_charte_reglage.lecture_minimale_secondes) ET 15 secondes PAR PARTIE (lecture_partie_secondes) : la partie suivante n'est
--     enregistrée (et affichée) que 15 s après le premier affichage de la précédente, sinon la même partie est rendue de nouveau ; la
--     signature exige aussi 15 s sur la dernière partie. Réglables par UPDATE du propriétaire de la base, aucun écran.
--   * L'adhésion à un réseau par défaut (cloud_ecran_titulaire_adherer_reseau, redéfinie) et tous les contrôles de charte des réseaux
--     d'entraide (cloud_entraide_charte_signee : création, demande, invitation, votes, plaintes) exigent une signature CONFORME :
--     signée par la fonction ci-dessus (reseau_signature.lecture_verifiee), ou antérieure à ce script (« exige_depuis ») tant que
--     reseau_charte_reglage.relecture_anterieures reste faux. Les signatures déjà en base ne sont donc PAS invalidées d'office ;
--     pour exiger leur relecture : UPDATE reseau_charte_reglage SET relecture_anterieures = true.
--   * Une nouvelle version de la charte remet la lecture à zéro (les lectures et la conformité sont par version).
--   Tables sans aucun droit direct ; rôle pharma_cloud_ecrans : cloud_ecran_titulaire_charte_lire seulement (en plus des fonctions
--   déjà accordées). Droit « reseaux » (script 055). Prérequis : 047, 049, 053, 055. Idempotent. À passer après 056.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_ecran_titulaire_reseaux_resume(text)') IS NULL OR to_regprocedure('public.cloud_entraide_charte_signee(uuid)') IS NULL
       OR to_regclass('public.reseau_signature') IS NULL THEN
        RAISE EXCEPTION 'Script 056 absent : passer 001 à 056 avant 057. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Tables ----
ALTER TABLE reseau_signature ADD COLUMN IF NOT EXISTS lecture_verifiee boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN reseau_signature.lecture_verifiee IS 'Script 057 : vrai si la lecture complète de la charte et le temps minimal ont été contrôlés à la signature.';

CREATE TABLE IF NOT EXISTS reseau_charte_lecture (
    officine_id uuid NOT NULL REFERENCES officine (id),
    version     integer NOT NULL REFERENCES reseau_charte (version),
    compte_id   uuid NOT NULL REFERENCES compte_distant (id),
    partie      integer NOT NULL CHECK (partie >= 1),
    affichee_le timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (officine_id, version, compte_id, partie)
);
COMMENT ON TABLE reseau_charte_lecture IS 'Lecture de la charte (script 057) : partie affichée à un compte pour une officine et une version, première heure d''affichage ; ajout seul.';

CREATE OR REPLACE FUNCTION cloud_reseau_charte_lecture_ajout_seul() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'reseau_charte_lecture : lectures en ajout seul';
END $$;
DROP TRIGGER IF EXISTS trg_reseau_charte_lecture_ajout_seul ON reseau_charte_lecture;
CREATE TRIGGER trg_reseau_charte_lecture_ajout_seul BEFORE UPDATE OR DELETE ON reseau_charte_lecture
    FOR EACH ROW EXECUTE FUNCTION cloud_reseau_charte_lecture_ajout_seul();

-- Réglage unique : temps minimal de lecture, date d'entrée en vigueur (les signatures plus anciennes restent valables), relecture
CREATE TABLE IF NOT EXISTS reseau_charte_reglage (
    id                       boolean PRIMARY KEY DEFAULT true CHECK (id),
    lecture_minimale_secondes integer NOT NULL DEFAULT 120 CHECK (lecture_minimale_secondes BETWEEN 0 AND 3600),
    exige_depuis             timestamptz NOT NULL DEFAULT now(),
    relecture_anterieures    boolean NOT NULL DEFAULT false
);
ALTER TABLE reseau_charte_reglage ADD COLUMN IF NOT EXISTS lecture_partie_secondes integer NOT NULL DEFAULT 15
    CHECK (lecture_partie_secondes BETWEEN 0 AND 600);
COMMENT ON TABLE reseau_charte_reglage IS 'Script 057 : temps minimal de lecture de la charte (120 s au total et 15 s par partie, validés le 2026-11-29), date d''entrée en vigueur, relecture exigée des signatures antérieures.';
INSERT INTO reseau_charte_reglage (id) VALUES (true) ON CONFLICT (id) DO NOTHING;

DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['reseau_charte_lecture', 'reseau_charte_reglage'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', r);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', r); END IF;
    END LOOP;
END $droits$;

-- ---- 2. Parties de la charte ----
-- Une partie par article (« Préambule », « 1. … », « 2. … »), blocs séparés par une ligne vide ; les blocs avant le premier article
-- (titre, introduction) rejoignent la première partie. Une version sans article tient en une seule partie.
CREATE OR REPLACE FUNCTION cloud_charte_parties(p_texte text) RETURNS TABLE (partie integer, texte text)
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    WITH blocs AS (
        SELECT s.n, btrim(s.x) AS t
        FROM regexp_split_to_table(replace(p_texte, E'\r', ''), E'\n[ \t]*\n') WITH ORDINALITY AS s(x, n)
        WHERE btrim(s.x) <> ''
    ), groupes AS (
        SELECT b.n, b.t, greatest(1, sum(CASE WHEN b.t ~ '^(Préambule|[0-9]+\. )' THEN 1 ELSE 0 END) OVER (ORDER BY b.n))::integer AS p
        FROM blocs b
    )
    SELECT g.p, string_agg(g.t, E'\n\n' ORDER BY g.n) FROM groupes g GROUP BY g.p ORDER BY g.p
$$;

-- ---- 3. Conformité d'une signature ----
-- Garde de rejeu (script 078) : fonction redéfinie par le 078 (signatures antérieures encore valables) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_charte_signature_conforme' AND prosrc LIKE '%Script 078%') THEN
        RAISE NOTICE 'cloud_charte_signature_conforme : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_charte_signature_conforme(p_officine uuid, p_version integer) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM reseau_signature s CROSS JOIN reseau_charte_reglage g
                   WHERE s.officine_id = p_officine AND s.version = p_version
                     AND (s.lecture_verifiee OR (s.signe_le < g.exige_depuis AND NOT g.relecture_anterieures)))
$$;
$def$;
    END IF;
END $rejeu$;

-- Charte de la version courante signée de façon conforme (049 redéfinie : création, demande, invitation, votes, plaintes)
CREATE OR REPLACE FUNCTION cloud_entraide_charte_signee(p_officine uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT cloud_charte_signature_conforme(p_officine, (SELECT max(c.version) FROM reseau_charte c))
$$;

-- ---- 4. Lecture d'une partie (enregistrée) ----
-- Une ligne : version, partie rendue (bornée à 1..parties), nombre de parties, texte de la partie, date de signature, lecture complète
-- par CE compte pour CETTE officine, premier affichage, heure à partir de laquelle la signature est possible. Aucune ligne si
-- l'ouverture est refusée (rattachement retiré, droit « reseaux » absent : refus noté) ou si la version demandée n'est plus la courante.
-- Garde de rejeu (script 078) : fonction redéfinie par le 078 (signatures antérieures encore valables) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_charte_lire' AND prosrc LIKE '%Script 078%') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_charte_lire : définition plus récente gardée';
    ELSE
        EXECUTE $def$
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
$def$;
    END IF;
END $rejeu$;

-- ---- 5. Signature de la charte (047 redéfinie) ----
-- Statuts : ok, refuse, partie, version, non_cochee, deja_signee, charte_non_lue, charte_lecture_trop_rapide, puis ceux du code
-- (faux, expire, epuise, aucun). Les contrôles de lecture passent AVANT le code : un refus ne consomme pas le code.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_signer_charte(p_empreinte_jeton text, p_officine uuid, p_version integer, p_coche boolean,
                                                               p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_version integer; v_texte text; n integer; v_nb integer; v_prem timestamptz; v_delai integer;
        v_part integer; v_der_le timestamptz;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_charte');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_officine:' || p_officine::text, 0));
    SELECT c.version, c.texte INTO v_version, v_texte FROM reseau_charte c ORDER BY c.version DESC LIMIT 1;
    SELECT count(*)::integer INTO n FROM cloud_charte_parties(v_texte);
    SELECT count(*)::integer, min(l.affichee_le) INTO v_nb, v_prem FROM reseau_charte_lecture l
    WHERE l.officine_id = p_officine AND l.version = v_version AND l.compte_id = v.compte_id AND l.partie <= n;
    SELECT g.lecture_minimale_secondes, g.lecture_partie_secondes INTO v_delai, v_part FROM reseau_charte_reglage g;
    SELECT l.affichee_le INTO v_der_le FROM reseau_charte_lecture l
    WHERE l.officine_id = p_officine AND l.version = v_version AND l.compte_id = v.compte_id AND l.partie = n;
    r := CASE WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NOT NULL) THEN 'partie'
              WHEN p_version IS DISTINCT FROM v_version THEN 'version'
              WHEN p_coche IS NOT TRUE THEN 'non_cochee'
              WHEN EXISTS (SELECT 1 FROM reseau_signature s WHERE s.officine_id = p_officine AND s.version = v_version) THEN 'deja_signee'
              WHEN v_nb < n THEN 'charte_non_lue'
              WHEN clock_timestamp() < greatest(v_prem + make_interval(secs => v_delai), v_der_le + make_interval(secs => v_part))
                   THEN 'charte_lecture_trop_rapide' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_charte', 'refus', 'charte:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO reseau_signature (officine_id, version, compte_id, lecture_verifiee) VALUES (p_officine, v_version, v.compte_id, true);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_charte', 'ok', 'charte:v' || v_version);
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_charte_signee',
        format('charte des réseaux, version %s, signée par l''écran du titulaire après lecture des %s parties, compte n° %s', v_version, n, left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 6. Adhésion à un réseau par défaut (053 redéfinie) : signature conforme exigée (statut « charte ») ----
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_adherer_reseau(p_empreinte_jeton text, p_officine uuid, p_niveau text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; p record; v_version integer;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_adhesion');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_officine:' || p_officine::text, 0));
    SELECT max(c.version) INTO v_version FROM reseau_charte c;
    SELECT * INTO p FROM cloud_reseau_defaut_proposes(p_officine) x WHERE x.niveau = p_niveau;
    r := CASE WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NOT NULL) THEN 'partie'
              WHEN p.niveau IS NULL THEN 'niveau'
              WHEN cloud_reseau_exclu(p_officine, 'defaut:' || p_niveau) THEN 'exclu'
              WHEN NOT cloud_charte_signature_conforme(p_officine, v_version) THEN 'charte'
              WHEN p.motif IS NOT NULL OR p.code IS NULL THEN 'localisation'
              WHEN EXISTS (SELECT 1 FROM reseau_defaut_adhesion a WHERE a.officine_id = p_officine AND a.niveau = p_niveau) THEN 'deja' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_adhesion', 'refus',
            'adhesion:' || coalesce(CASE WHEN p.niveau IS NOT NULL THEN p_niveau END, 'inconnu') || ':' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO reseau_defaut_adhesion (officine_id, niveau, code, charte_version, compte_id) VALUES (p_officine, p_niveau, p.code, v_version, v.compte_id);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_adhesion', 'ok', 'adhesion:' || p_niveau || ':' || p.code);
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_defaut_adhesion',
        format('adhésion au réseau par défaut %s (%s) par l''écran du titulaire, compte n° %s', p.libelle, p.code, left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 7. Droits ----
REVOKE ALL ON FUNCTION cloud_reseau_charte_lecture_ajout_seul(), cloud_charte_parties(text), cloud_charte_signature_conforme(uuid, integer),
    cloud_ecran_titulaire_charte_lire(text, uuid, integer, integer) FROM PUBLIC;
DO $droits$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN
        REVOKE ALL ON FUNCTION cloud_charte_parties(text), cloud_charte_signature_conforme(uuid, integer),
            cloud_ecran_titulaire_charte_lire(text, uuid, integer, integer) FROM pharma_cloud_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN
        GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_charte_lire(text, uuid, integer, integer) TO pharma_cloud_ecrans;
    END IF;
END $droits$;
COMMENT ON FUNCTION cloud_ecran_titulaire_charte_lire(text, uuid, integer, integer) IS 'Partie de la charte affichée au titulaire, enregistrée comme lue (script 057) ; droit reseaux ; lecture notée au journal des accès.';
