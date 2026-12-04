-- =====================================================================
-- 049 -- Réseau d'officines RS3b : réseaux d'entraide gérés au serveur central (décisions du titulaire du 2026-11-29 : « ok central »,
--   N1 à N4, entrée à l'unanimité, charte signée, E6 ; votes, plaintes et sanctions : lot RS3c)
--   * reseau_entraide : intitulé choisi par les membres (N1 : 3 à 60 caractères, unique sans tenir compte de la casse, des accents ni
--     de la ponctuation ; refusé s'il contient un nom de la liste tenue par l'éditeur, reseau_nom_refuse, créée vide ici, remplie en
--     RS3c, ou s'il reprend le libellé d'une officine qui n'est pas membre) ; visibilité publique ou privée choisie à la création (N3).
--   * reseau_entraide_membre : officines membres ; une officine peut être dans plusieurs réseaux (N4) ; départ à tout moment ; un réseau
--     de deux membres disparaît au départ de l'un (E6), comme un réseau resté sans membre.
--   * reseau_entraide_demande, reseau_entraide_reponse : demande d'entrée (depuis la liste publique, ou par code d'invitation) ; entrée
--     seulement si TOUS les membres acceptent (chacun répond pour son officine) ; un seul refus clôt la demande ; 7 jours au plus ;
--     une seule demande ouverte par officine et par réseau.
--   * reseau_entraide_invitation : code d'invitation créé par un membre, empreinte seule (SHA-256 du code normalisé), usage unique,
--     7 jours ; 10 codes valables au plus par réseau.
--   * Liste publique (N2) : intitulé, nombre de membres, wilayas des membres, date de création ; jamais la liste des officines ; les
--     réseaux privés n'y figurent jamais.
--   * Créer un réseau, demander ou rejoindre : charte de la version courante signée pour l'officine (047). Toute décision : droit
--     « ordres » du compte sur l'officine et code de confirmation ; contrôles AVANT le code ; chaque refus noté au journal des accès,
--     chaque décision au journal des accès et au journal de l'officine. Aucune donnée de stock.
--   Tables sans aucun droit direct ; rôle pharma_cloud_ecrans : les neuf fonctions cloud_ecran_titulaire_entraide_* seulement.
--   Prérequis : 047. Idempotent. À passer après 048.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_signature') IS NULL THEN
        RAISE EXCEPTION 'Script 047 absent : passer 047 avant 049. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Tables ----
CREATE TABLE IF NOT EXISTS reseau_nom_refuse (
    nom_cle    text PRIMARY KEY CHECK (nom_cle <> ''),
    ajoute_le  timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE reseau_nom_refuse IS 'Noms refusés pour un réseau d''entraide (script 049, N1) : marques, laboratoires, grossistes, mots injurieux ; tenue par l''éditeur (RS3c), forme normalisée.';

CREATE TABLE IF NOT EXISTS reseau_entraide (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    intitule          text NOT NULL CHECK (length(intitule) BETWEEN 3 AND 60),
    intitule_cle      text NOT NULL CHECK (intitule_cle <> ''),
    visibilite        text NOT NULL CHECK (visibilite IN ('public', 'prive')),
    cree_par_officine uuid NOT NULL REFERENCES officine (id),
    cree_par_compte   uuid NOT NULL REFERENCES compte_distant (id),
    cree_le           timestamptz NOT NULL DEFAULT now(),
    dissous_le        timestamptz
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_reseau_entraide_intitule ON reseau_entraide (intitule_cle) WHERE dissous_le IS NULL;
COMMENT ON TABLE reseau_entraide IS 'Réseaux d''entraide (script 049) : intitulé unique (forme normalisée), public ou privé ; dissous au départ de l''avant-dernier membre.';

CREATE TABLE IF NOT EXISTS reseau_entraide_membre (
    reseau_id   uuid NOT NULL REFERENCES reseau_entraide (id),
    officine_id uuid NOT NULL REFERENCES officine (id),
    compte_id   uuid NOT NULL REFERENCES compte_distant (id),
    entre_le    timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (reseau_id, officine_id)
);
CREATE INDEX IF NOT EXISTS ix_reseau_entraide_membre_officine ON reseau_entraide_membre (officine_id);

CREATE TABLE IF NOT EXISTS reseau_entraide_demande (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reseau_id   uuid NOT NULL REFERENCES reseau_entraide (id),
    officine_id uuid NOT NULL REFERENCES officine (id),
    compte_id   uuid NOT NULL REFERENCES compte_distant (id),
    origine     text NOT NULL CHECK (origine IN ('liste', 'invitation')),
    creee_le    timestamptz NOT NULL DEFAULT now(),
    expire_le   timestamptz NOT NULL,
    statut      text NOT NULL DEFAULT 'ouverte' CHECK (statut IN ('ouverte', 'acceptee', 'refusee', 'expiree', 'annulee')),
    close_le    timestamptz
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_reseau_entraide_demande_ouverte ON reseau_entraide_demande (reseau_id, officine_id) WHERE statut = 'ouverte';
CREATE INDEX IF NOT EXISTS ix_reseau_entraide_demande_reseau ON reseau_entraide_demande (reseau_id, statut);

CREATE TABLE IF NOT EXISTS reseau_entraide_reponse (
    demande_id  bigint NOT NULL REFERENCES reseau_entraide_demande (id),
    officine_id uuid NOT NULL REFERENCES officine (id),
    compte_id   uuid NOT NULL REFERENCES compte_distant (id),
    accepte     boolean NOT NULL,
    le          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (demande_id, officine_id)
);

CREATE TABLE IF NOT EXISTS reseau_entraide_invitation (
    id               bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reseau_id        uuid NOT NULL REFERENCES reseau_entraide (id),
    empreinte_code   text NOT NULL UNIQUE CHECK (empreinte_code ~ '^[0-9a-f]{64}$'),
    cree_par_officine uuid NOT NULL REFERENCES officine (id),
    compte_id        uuid NOT NULL REFERENCES compte_distant (id),
    cree_le          timestamptz NOT NULL DEFAULT now(),
    expire_le        timestamptz NOT NULL,
    utilise_le       timestamptz,
    utilise_par      uuid REFERENCES officine (id)
);
CREATE INDEX IF NOT EXISTS ix_reseau_entraide_invitation_reseau ON reseau_entraide_invitation (reseau_id);

DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['reseau_nom_refuse', 'reseau_entraide', 'reseau_entraide_membre', 'reseau_entraide_demande', 'reseau_entraide_reponse',
                             'reseau_entraide_invitation'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', r);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', r); END IF;
    END LOOP;
END $droits$;

-- ---- 2. Règles internes (jamais accordées) ----
-- Forme normalisée d'un intitulé : minuscules, accents latins retirés, lettres et chiffres seulement (« Entr'aide  Est » = « entraideest »)
CREATE OR REPLACE FUNCTION cloud_entraide_cle(p_texte text) RETURNS text
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT regexp_replace(lower(translate(coalesce(p_texte, ''),
        'àâäáãåçéèêëíìîïñóòôöõúùûüýÿÀÂÄÁÃÅÇÉÈÊËÍÌÎÏÑÓÒÔÖÕÚÙÛÜÝŸ',
        'aaaaaaceeeeiiiinooooouuuuyyAAAAAACEEEEIIIINOOOOOUUUUYY')), '[^[:alnum:]]', '', 'g')
$$;

-- Libellé d'une officine (nom saisi sur le poste, sinon libellé du central)
CREATE OR REPLACE FUNCTION cloud_entraide_libelle(p_officine uuid) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce(nullif(btrim(r.nom), ''), o.libelle) FROM officine o LEFT JOIN reseau_officine r ON r.officine_id = o.id WHERE o.id = p_officine
$$;

-- Demandes ouvertes arrivées à échéance : expirées
CREATE OR REPLACE FUNCTION cloud_entraide_expirer() RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
    UPDATE reseau_entraide_demande SET statut = 'expiree', close_le = now() WHERE statut = 'ouverte' AND expire_le <= now();
$$;

-- Conclusion d'une demande ouverte : un refus d'un membre actuel → refusée ; tous les membres actuels ont accepté → entrée
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 058 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_entraide_conclure') THEN
        RAISE NOTICE 'cloud_entraide_conclure : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_entraide_conclure(p_demande bigint) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d reseau_entraide_demande;
BEGIN
    SELECT * INTO d FROM reseau_entraide_demande x WHERE x.id = p_demande FOR UPDATE;
    IF d.statut IS DISTINCT FROM 'ouverte' THEN RETURN d.statut; END IF;
    IF EXISTS (SELECT 1 FROM reseau_entraide_reponse p JOIN reseau_entraide_membre m ON m.reseau_id = d.reseau_id AND m.officine_id = p.officine_id
               WHERE p.demande_id = d.id AND NOT p.accepte) THEN
        UPDATE reseau_entraide_demande SET statut = 'refusee', close_le = now() WHERE id = d.id;
        PERFORM cloud_journaliser(d.officine_id, NULL, 'entraide_refus', format('demande d''entrée n° %s refusée par un membre du réseau d''entraide', d.id));
        RETURN 'refusee';
    END IF;
    IF EXISTS (SELECT 1 FROM reseau_entraide_membre m WHERE m.reseau_id = d.reseau_id)
       AND NOT EXISTS (SELECT 1 FROM reseau_entraide_membre m WHERE m.reseau_id = d.reseau_id
                       AND NOT EXISTS (SELECT 1 FROM reseau_entraide_reponse p WHERE p.demande_id = d.id AND p.officine_id = m.officine_id AND p.accepte)) THEN
        INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id) VALUES (d.reseau_id, d.officine_id, d.compte_id) ON CONFLICT DO NOTHING;
        UPDATE reseau_entraide_demande SET statut = 'acceptee', close_le = now() WHERE id = d.id;
        PERFORM cloud_journaliser(d.officine_id, NULL, 'entraide_entree', format('entrée dans un réseau d''entraide acceptée par tous les membres (demande n° %s)', d.id));
        RETURN 'acceptee';
    END IF;
    RETURN 'ouverte';
END $$;
$def$;
    END IF;
END $rejeu$;

-- Charte de la version courante signée pour l'officine (047)
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 057 (signature conforme) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_charte_signature_conforme(uuid,integer)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_entraide_charte_signee') THEN
        RAISE NOTICE 'cloud_entraide_charte_signee : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_entraide_charte_signee(p_officine uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM reseau_signature s WHERE s.officine_id = p_officine AND s.version = (SELECT max(c.version) FROM reseau_charte c))
$$;
$def$;
    END IF;
END $rejeu$;

-- ---- 3. Lectures des écrans du titulaire ----
-- Réseaux d'entraide de l'officine
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 058 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NOT NULL OR EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_entraide_reseaux') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_entraide_reseaux : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_reseaux(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (reseau_id uuid, intitule text, visibilite text, membres integer, wilayas text, cree_le timestamptz, entre_le timestamptz,
               demandes_ouvertes integer, charte_signee boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'entraide_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    PERFORM cloud_entraide_expirer();
    RETURN QUERY
        SELECT e.id, e.intitule, e.visibilite,
               (SELECT count(*)::int FROM reseau_entraide_membre x WHERE x.reseau_id = e.id),
               (SELECT string_agg(DISTINCT o.wilaya_code, ', ' ORDER BY o.wilaya_code) FROM reseau_entraide_membre x
                JOIN reseau_officine o ON o.officine_id = x.officine_id WHERE x.reseau_id = e.id),
               e.cree_le, m.entre_le,
               (SELECT count(*)::int FROM reseau_entraide_demande d WHERE d.reseau_id = e.id AND d.statut = 'ouverte'),
               cloud_entraide_charte_signee(p_officine)
        FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
        WHERE m.officine_id = p_officine
        ORDER BY e.intitule;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Demandes reçues (réseaux dont l'officine est membre) et envoyées (par l'officine), ouvertes ou closes depuis 30 jours
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 058 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NOT NULL OR EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_entraide_demandes') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_entraide_demandes : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_demandes(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (sens text, demande_id bigint, reseau_id uuid, intitule text, demandeur text, demandeur_wilaya text, creee_le timestamptz,
               expire_le timestamptz, statut text, ma_reponse text, acceptations integer, membres_requis integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'entraide_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    PERFORM cloud_entraide_expirer();
    RETURN QUERY
        SELECT CASE WHEN d.officine_id = p_officine THEN 'envoyee' ELSE 'recue' END, d.id, e.id, e.intitule,
               cloud_entraide_libelle(d.officine_id), o.wilaya_code, d.creee_le, d.expire_le, d.statut,
               (SELECT CASE WHEN p.accepte THEN 'acceptee' ELSE 'refusee' END FROM reseau_entraide_reponse p
                WHERE p.demande_id = d.id AND p.officine_id = p_officine),
               (SELECT count(*)::int FROM reseau_entraide_reponse p JOIN reseau_entraide_membre m ON m.reseau_id = d.reseau_id AND m.officine_id = p.officine_id
                WHERE p.demande_id = d.id AND p.accepte),
               (SELECT count(*)::int FROM reseau_entraide_membre m WHERE m.reseau_id = d.reseau_id)
        FROM reseau_entraide_demande d
        JOIN reseau_entraide e ON e.id = d.reseau_id
        LEFT JOIN reseau_officine o ON o.officine_id = d.officine_id
        WHERE (d.officine_id = p_officine
               OR (d.officine_id <> p_officine AND EXISTS (SELECT 1 FROM reseau_entraide_membre m WHERE m.reseau_id = d.reseau_id AND m.officine_id = p_officine)))
          AND (d.statut = 'ouverte' OR d.close_le > now() - interval '30 days')
        ORDER BY (d.statut = 'ouverte') DESC, d.creee_le DESC
        LIMIT 100;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Liste publique (N2) : réseaux publics non dissous, recherche sur l'intitulé ; jamais la liste des officines
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 058 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NOT NULL OR EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_entraide_liste') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_entraide_liste : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_liste(p_empreinte_jeton text, p_officine uuid, p_recherche text, p_page int, p_taille int)
RETURNS TABLE (total bigint, reseau_id uuid, intitule text, membres integer, wilayas text, cree_le timestamptz, est_membre boolean, demande_ouverte boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
        v_cle text := cloud_entraide_cle(left(p_recherche, 60));
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'entraide_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    PERFORM cloud_entraide_expirer();
    RETURN QUERY
        SELECT count(*) OVER (), e.id, e.intitule,
               (SELECT count(*)::int FROM reseau_entraide_membre x WHERE x.reseau_id = e.id),
               (SELECT string_agg(DISTINCT o.wilaya_code, ', ' ORDER BY o.wilaya_code) FROM reseau_entraide_membre x
                JOIN reseau_officine o ON o.officine_id = x.officine_id WHERE x.reseau_id = e.id),
               e.cree_le,
               EXISTS (SELECT 1 FROM reseau_entraide_membre x WHERE x.reseau_id = e.id AND x.officine_id = p_officine),
               EXISTS (SELECT 1 FROM reseau_entraide_demande d WHERE d.reseau_id = e.id AND d.officine_id = p_officine AND d.statut = 'ouverte')
        FROM reseau_entraide e
        WHERE e.visibilite = 'public' AND e.dissous_le IS NULL AND (v_cle = '' OR position(v_cle IN e.intitule_cle) > 0)
        ORDER BY e.intitule OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 4. Décisions du titulaire ----
-- Création. Statuts : ok, refuse, partie, charte, intitule (longueur ou caractères), visibilite, nom_refuse, nom_officine, nom_pris, trop
-- (20 réseaux d'entraide au plus par officine), puis ceux du code.
-- Garde de rejeu (scripts 058/059) : fonction réécrite par le script 055 (droit « reseaux ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%') OR to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_entraide_creer') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_entraide_creer : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_creer(p_empreinte_jeton text, p_officine uuid, p_intitule text, p_visibilite text,
                                                                p_empreinte_code text)
RETURNS TABLE (statut text, reseau_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_intitule text := btrim(regexp_replace(coalesce(p_intitule, ''), '\s+', ' ', 'g')); v_cle text; v_id uuid;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'entraide_creation');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text, NULL::uuid; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    v_cle := cloud_entraide_cle(v_intitule);
    r := CASE WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NOT NULL) THEN 'partie'
              WHEN NOT cloud_entraide_charte_signee(p_officine) THEN 'charte'
              WHEN length(v_intitule) NOT BETWEEN 3 AND 60 OR v_intitule ~ '[<>[:cntrl:]]' OR length(v_cle) < 3 THEN 'intitule'
              WHEN p_visibilite IS NULL OR p_visibilite NOT IN ('public', 'prive') THEN 'visibilite'
              WHEN EXISTS (SELECT 1 FROM reseau_nom_refuse n WHERE position(n.nom_cle IN v_cle) > 0) THEN 'nom_refuse'
              WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id <> p_officine AND cloud_entraide_cle(cloud_entraide_libelle(o.id)) = v_cle) THEN 'nom_officine'
              WHEN EXISTS (SELECT 1 FROM reseau_entraide e WHERE e.intitule_cle = v_cle AND e.dissous_le IS NULL) THEN 'nom_pris'
              WHEN (SELECT count(*) FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
                    WHERE m.officine_id = p_officine) >= 20 THEN 'trop' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_creation', 'refus', 'creation:' || r);
        RETURN QUERY SELECT r, NULL::uuid; RETURN;
    END IF;
    INSERT INTO reseau_entraide (intitule, intitule_cle, visibilite, cree_par_officine, cree_par_compte)
    VALUES (v_intitule, v_cle, p_visibilite, p_officine, v.compte_id) RETURNING id INTO v_id;
    INSERT INTO reseau_entraide_membre (reseau_id, officine_id, compte_id) VALUES (v_id, p_officine, v.compte_id);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_creation', 'ok', 'creation:' || left(v_id::text, 8) || ':' || p_visibilite);
    PERFORM cloud_journaliser(p_officine, NULL, 'entraide_reseau_cree',
        format('réseau d''entraide « %s » (%s) créé par l''écran du titulaire, compte n° %s', v_intitule, p_visibilite, left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Contrôles communs d'une demande d'entrée (liste publique ou invitation) ; NULL si elle peut être faite
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 053 (statut exclu) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_exclu(uuid,text)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_entraide_peut_demander') THEN
        RAISE NOTICE 'cloud_entraide_peut_demander : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_entraide_peut_demander(p_officine uuid, p_reseau uuid) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT CASE WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NOT NULL) THEN 'partie'
                WHEN NOT cloud_entraide_charte_signee(p_officine) THEN 'charte'
                WHEN NOT EXISTS (SELECT 1 FROM reseau_entraide e WHERE e.id = p_reseau AND e.dissous_le IS NULL) THEN 'reseau'
                WHEN EXISTS (SELECT 1 FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau AND m.officine_id = p_officine) THEN 'deja_membre'
                WHEN EXISTS (SELECT 1 FROM reseau_entraide_demande d WHERE d.reseau_id = p_reseau AND d.officine_id = p_officine AND d.statut = 'ouverte') THEN 'deja_demande'
           END
$$;
$def$;
    END IF;
END $rejeu$;

-- Demande d'entrée depuis la liste publique. Statuts : ok, refuse, partie, charte, reseau (inconnu, dissous ou privé), deja_membre,
-- deja_demande, puis ceux du code.
-- Garde de rejeu (scripts 058/059) : fonction réécrite par le script 055 (droit « reseaux ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_entraide_demander') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_entraide_demander : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_demander(p_empreinte_jeton text, p_officine uuid, p_reseau uuid, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'entraide_demande');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    PERFORM cloud_entraide_expirer();
    r := CASE WHEN NOT EXISTS (SELECT 1 FROM reseau_entraide e WHERE e.id = p_reseau AND e.visibilite = 'public') THEN 'reseau'
              ELSE cloud_entraide_peut_demander(p_officine, p_reseau) END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_demande', 'refus', 'demande:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO reseau_entraide_demande (reseau_id, officine_id, compte_id, origine, expire_le)
    VALUES (p_reseau, p_officine, v.compte_id, 'liste', now() + interval '7 days');
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_demande', 'ok', 'demande:liste:' || left(p_reseau::text, 8));
    PERFORM cloud_journaliser(p_officine, NULL, 'entraide_demande',
        format('demande d''entrée dans un réseau d''entraide public (%s) par l''écran du titulaire, compte n° %s', left(p_reseau::text, 8), left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Demande d'entrée par code d'invitation (empreinte seule). Statuts : ok, refuse, invitation (inconnue, utilisée ou expirée), partie,
-- charte, reseau, deja_membre, deja_demande, puis ceux du code de confirmation. Le code d'invitation n'est consommé qu'à la réussite.
-- Garde de rejeu (scripts 058/059) : fonction réécrite par le script 055 (droit « reseaux ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_entraide_rejoindre') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_entraide_rejoindre : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_rejoindre(p_empreinte_jeton text, p_officine uuid, p_empreinte_invitation text,
                                                                    p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; i reseau_entraide_invitation;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'entraide_demande');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    PERFORM cloud_entraide_expirer();
    SELECT * INTO i FROM reseau_entraide_invitation x
    WHERE x.empreinte_code = p_empreinte_invitation AND x.utilise_le IS NULL AND x.expire_le > now() FOR UPDATE;
    r := CASE WHEN i.id IS NULL THEN 'invitation' ELSE cloud_entraide_peut_demander(p_officine, i.reseau_id) END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_demande', 'refus', 'invitation:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE reseau_entraide_invitation SET utilise_le = now(), utilise_par = p_officine WHERE id = i.id;
    INSERT INTO reseau_entraide_demande (reseau_id, officine_id, compte_id, origine, expire_le)
    VALUES (i.reseau_id, p_officine, v.compte_id, 'invitation', now() + interval '7 days');
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_demande', 'ok', 'demande:invitation:' || left(i.reseau_id::text, 8));
    PERFORM cloud_journaliser(p_officine, NULL, 'entraide_demande',
        format('demande d''entrée dans un réseau d''entraide (%s) par code d''invitation, compte n° %s', left(i.reseau_id::text, 8), left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Réponse d'un membre (pour son officine) à une demande ouverte. Statuts : ok (rend aussi l'état de la demande), refuse, demande
-- (inconnue, close ou d'un réseau dont l'officine n'est pas membre), deja_repondu, puis ceux du code.
-- Garde de rejeu (scripts 058/059) : fonction réécrite par le script 055 (droit « reseaux ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_entraide_repondre') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_entraide_repondre : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_repondre(p_empreinte_jeton text, p_officine uuid, p_demande bigint, p_accepte boolean,
                                                                   p_empreinte_code text)
RETURNS TABLE (statut text, etat text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; d reseau_entraide_demande; v_etat text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'entraide_reponse');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text, NULL::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    PERFORM cloud_entraide_expirer();
    SELECT * INTO d FROM reseau_entraide_demande x WHERE x.id = p_demande;
    r := CASE WHEN d.id IS NULL OR d.statut <> 'ouverte' OR p_accepte IS NULL
                   OR NOT EXISTS (SELECT 1 FROM reseau_entraide_membre m WHERE m.reseau_id = d.reseau_id AND m.officine_id = p_officine) THEN 'demande'
              WHEN EXISTS (SELECT 1 FROM reseau_entraide_reponse p WHERE p.demande_id = d.id AND p.officine_id = p_officine) THEN 'deja_repondu' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_reponse', 'refus', 'reponse:' || r);
        RETURN QUERY SELECT r, NULL::text; RETURN;
    END IF;
    INSERT INTO reseau_entraide_reponse (demande_id, officine_id, compte_id, accepte) VALUES (d.id, p_officine, v.compte_id, p_accepte);
    v_etat := cloud_entraide_conclure(d.id);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_reponse', 'ok',
        'reponse:' || d.id || ':' || CASE WHEN p_accepte THEN 'accepte' ELSE 'refuse' END || ':' || v_etat);
    PERFORM cloud_journaliser(p_officine, NULL, 'entraide_reponse',
        format('réponse « %s » à la demande d''entrée n° %s (réseau %s), compte n° %s', CASE WHEN p_accepte THEN 'accepte' ELSE 'refuse' END, d.id,
               left(d.reseau_id::text, 8), left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text, v_etat;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Code d'invitation créé par un membre (empreinte calculée par l'écran ; le code n'est jamais gardé). Statuts : ok, refuse, partie,
-- reseau (inconnu, dissous, ou officine non membre), trop (10 codes valables au plus par réseau), invitation (empreinte illisible ou
-- déjà prise), puis ceux du code de confirmation.
-- Garde de rejeu (scripts 058/059) : fonction réécrite par le script 055 (droit « reseaux ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_entraide_inviter') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_entraide_inviter : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_inviter(p_empreinte_jeton text, p_officine uuid, p_reseau uuid, p_empreinte_invitation text,
                                                                  p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'entraide_invitation');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    r := CASE WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NOT NULL) THEN 'partie'
              WHEN NOT EXISTS (SELECT 1 FROM reseau_entraide e JOIN reseau_entraide_membre m ON m.reseau_id = e.id AND m.officine_id = p_officine
                               WHERE e.id = p_reseau AND e.dissous_le IS NULL) THEN 'reseau'
              WHEN (SELECT count(*) FROM reseau_entraide_invitation x WHERE x.reseau_id = p_reseau AND x.utilise_le IS NULL AND x.expire_le > now()) >= 10 THEN 'trop'
              WHEN p_empreinte_invitation IS NULL OR p_empreinte_invitation !~ '^[0-9a-f]{64}$'
                   OR EXISTS (SELECT 1 FROM reseau_entraide_invitation x WHERE x.empreinte_code = p_empreinte_invitation) THEN 'invitation' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_invitation', 'refus', 'invitation:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO reseau_entraide_invitation (reseau_id, empreinte_code, cree_par_officine, compte_id, expire_le)
    VALUES (p_reseau, p_empreinte_invitation, p_officine, v.compte_id, now() + interval '7 days');
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_invitation', 'ok', 'invitation:' || left(p_reseau::text, 8));
    PERFORM cloud_journaliser(p_officine, NULL, 'entraide_invitation',
        format('code d''invitation créé pour le réseau d''entraide %s (7 jours, usage unique), compte n° %s', left(p_reseau::text, 8), left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Départ (à tout moment). Statuts : ok (rend aussi « dissous » si le réseau disparaît : E6), refuse, reseau (non membre), puis ceux du code.
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 058 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NOT NULL OR EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_entraide_quitter') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_entraide_quitter : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_entraide_quitter(p_empreinte_jeton text, p_officine uuid, p_reseau uuid, p_empreinte_code text)
RETURNS TABLE (statut text, dissous boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_reste integer; d bigint; o uuid;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'entraide_depart');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text, false; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    r := CASE WHEN NOT EXISTS (SELECT 1 FROM reseau_entraide e JOIN reseau_entraide_membre m ON m.reseau_id = e.id AND m.officine_id = p_officine
                               WHERE e.id = p_reseau AND e.dissous_le IS NULL) THEN 'reseau' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_depart', 'refus', 'depart:' || r);
        RETURN QUERY SELECT r, false; RETURN;
    END IF;
    DELETE FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau AND m.officine_id = p_officine;
    PERFORM cloud_journaliser(p_officine, NULL, 'entraide_depart',
        format('départ du réseau d''entraide %s par l''écran du titulaire, compte n° %s', left(p_reseau::text, 8), left(v.compte_id::text, 8)));
    SELECT count(*) INTO v_reste FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau;
    IF v_reste <= 1 THEN
        -- E6 : un réseau de deux membres disparaît au départ de l'un ; demandes ouvertes annulées, codes d'invitation sans effet
        FOR o IN SELECT m.officine_id FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau LOOP
            PERFORM cloud_journaliser(o, NULL, 'entraide_dissolution',
                format('réseau d''entraide %s dissous : départ de l''autre membre', left(p_reseau::text, 8)));
        END LOOP;
        DELETE FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau;
        UPDATE reseau_entraide SET dissous_le = now() WHERE id = p_reseau;
        UPDATE reseau_entraide_demande x SET statut = 'annulee', close_le = now() WHERE x.reseau_id = p_reseau AND x.statut = 'ouverte';
        UPDATE reseau_entraide_invitation SET expire_le = now() WHERE reseau_id = p_reseau AND utilise_le IS NULL AND expire_le > now();
    ELSE
        -- Le membre parti ne compte plus : une demande peut alors être acceptée par tous les membres restants
        FOR d IN SELECT x.id FROM reseau_entraide_demande x WHERE x.reseau_id = p_reseau AND x.statut = 'ouverte' LOOP
            PERFORM cloud_entraide_conclure(d);
        END LOOP;
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'entraide_depart', 'ok',
        'depart:' || left(p_reseau::text, 8) || CASE WHEN v_reste <= 1 THEN ':dissous' ELSE '' END);
    RETURN QUERY SELECT 'ok'::text, v_reste <= 1;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 5. Droits : rien pour PUBLIC ; les écrans n'exécutent que les neuf fonctions du titulaire ----
REVOKE ALL ON FUNCTION cloud_entraide_cle(text), cloud_entraide_libelle(uuid), cloud_entraide_expirer(), cloud_entraide_conclure(bigint),
    cloud_entraide_charte_signee(uuid), cloud_entraide_peut_demander(uuid, uuid),
    cloud_ecran_titulaire_entraide_reseaux(text, uuid), cloud_ecran_titulaire_entraide_demandes(text, uuid),
    cloud_ecran_titulaire_entraide_liste(text, uuid, text, int, int), cloud_ecran_titulaire_entraide_creer(text, uuid, text, text, text),
    cloud_ecran_titulaire_entraide_demander(text, uuid, uuid, text), cloud_ecran_titulaire_entraide_rejoindre(text, uuid, text, text),
    cloud_ecran_titulaire_entraide_repondre(text, uuid, bigint, boolean, text), cloud_ecran_titulaire_entraide_inviter(text, uuid, uuid, text, text),
    cloud_ecran_titulaire_entraide_quitter(text, uuid, uuid, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_entraide_reseaux(text, uuid), cloud_ecran_titulaire_entraide_demandes(text, uuid),
    cloud_ecran_titulaire_entraide_liste(text, uuid, text, int, int), cloud_ecran_titulaire_entraide_creer(text, uuid, text, text, text),
    cloud_ecran_titulaire_entraide_demander(text, uuid, uuid, text), cloud_ecran_titulaire_entraide_rejoindre(text, uuid, text, text),
    cloud_ecran_titulaire_entraide_repondre(text, uuid, bigint, boolean, text), cloud_ecran_titulaire_entraide_inviter(text, uuid, uuid, text, text),
    cloud_ecran_titulaire_entraide_quitter(text, uuid, uuid, text) TO pharma_cloud_ecrans;
