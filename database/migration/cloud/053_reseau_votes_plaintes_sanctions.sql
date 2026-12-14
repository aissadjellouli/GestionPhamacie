-- =====================================================================
-- 053 -- Réseau d'officines RS3c : signalements, paliers, votes, plaintes et sanctions (décisions du titulaire du 2026-11-29 :
--   E1 à E9 « E ok », V1 à V5 « V ok », sanction « a + c » dans les réseaux par défaut, rappel à l'ordre avant toute exclusion)
--   * reseau_consultation.reseau : réseau dans lequel la recherche a été faite (« entraide:<uuid> » ou « defaut:<niveau> » ; rempli par les
--     recherches du lot RS4 ; vide pour le groupe du titulaire, jamais sanctionné).
--   * Signalements automatiques (E1), à partir des seuls faits journalisés au central, calculés à chaque consultation enregistrée
--     (déclencheur par instruction sur reseau_consultation : aucune tâche planifiée au central, un fait est signalé dès qu'il existe) :
--     « limites » (limite de recherches atteinte 3 jours ou plus sur 30, un signalement par semaine au plus), « essais_quantites »
--     (4 quantités différentes ou plus d'un même produit chez une même officine le même jour), « sans_reciprocite » (recherche alors que
--     l'officine n'est pas elle-même consultable dans ce cercle). Dépannages et offres non honorés : lot RS6. Jamais de détail de stock.
--   * Paliers (E2) par officine et par réseau sur 30 jours : 1er signalement = rappel à l'ordre (règle, faits, date ; la récidive peut
--     mener à l'exclusion et au signalement aux membres) ; 2e = recherches suspendues 7 jours dans ce réseau ; ensuite : réseau
--     d'entraide → vote d'expulsion ouvert (à 3 membres ou plus ; sinon nouvelle suspension), réseau par défaut → dossier soumis à
--     l'éditeur (a + c). Jamais d'exclusion sans rappel préalable.
--   * Votes (E3 à E6, N3) : expulsion (motif choisi + texte, une demande par membre et par mois contre la même pharmacie), changement
--     d'intitulé (N1 revérifié) ou de visibilité ; droit de réponse du membre visé ; 72 heures ; vote secret (seuls pour, contre,
--     abstentions publiés) ; majorité des membres hors membre visé ; sans majorité à l'échéance : rejet ; pas de vote à deux membres ;
--     clôture des votes échus à chaque lecture ou décision.
--   * Effets (E7) : exclusion immédiate, nouvelle demande dans ce réseau impossible 6 mois, rien ne change ailleurs ; réseau resté à un
--     seul membre dissous (E6).
--   * Plaintes (V1 à V5), dans un réseau d'entraide commun : vérifiées dans les journaux du central avec les critères vérifiables
--     seulement (ceux de E1) → confirmée (= signalement, paliers E2), infirmée, non vérifiable (aucun fait cité) ; résultat notifié au
--     plaignant, au mis en cause seulement si elle est confirmée ; 3 plaintes infirmées en 90 jours → rappel au plaignant et plaintes
--     suspendues 30 jours ; tout journalisé.
--   * Réseaux par défaut : dossier de récidive décidé par l'éditeur (exclusion du réseau par défaut, 6 mois, ou classement), motif notifié.
--   * Notifications vers le poste : ordre « reseau_message » (reseau-message-v1 : sujet, texte simple), origine central, appliqué tout de
--     suite par l'officine (alerte au titulaire, texte dans « Ordres du central »).
--   Tables sans aucun droit direct ; écrans : fonctions cloud_ecran_titulaire_reseau_* (droit « ordres ») et cloud_ecran_editeur_reseau_*.
--   Prérequis : 049 et 051. Idempotent. À passer après 052 s'il est présent (sinon après 051).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_entraide') IS NULL OR to_regclass('public.referentiel_version') IS NULL THEN
        RAISE EXCEPTION 'Scripts 049 et 051 absents : les passer avant 053. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Tables ----
-- Garde de rejeu (script 069) : journal devenu reseau_consultation_detail (reseau_consultation : vue) ; rejouer ce script ensuite n'y touche plus.
DO $$ BEGIN
    IF to_regclass('public.reseau_consultation_detail') IS NOT NULL THEN
        RAISE NOTICE 'reseau_consultation : journal du script 069 gardé';
        RETURN;
    END IF;
    ALTER TABLE reseau_consultation ADD COLUMN IF NOT EXISTS reseau text;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reseau_consultation_reseau') THEN
        ALTER TABLE reseau_consultation ADD CONSTRAINT ck_reseau_consultation_reseau
            CHECK (reseau IS NULL OR reseau ~ '^(entraide:[0-9a-f-]{36}|defaut:(national|region|wilaya|daira|commune))$');
    END IF;
    CREATE INDEX IF NOT EXISTS ix_reseau_consultation_reseau ON reseau_consultation (officine_cherche, reseau, le) WHERE reseau IS NOT NULL;
END $$;

CREATE TABLE IF NOT EXISTS reseau_signalement (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reseau      text NOT NULL CHECK (reseau ~ '^(entraide:[0-9a-f-]{36}|defaut:(national|region|wilaya|daira|commune))$'),
    officine_id uuid NOT NULL REFERENCES officine (id),
    regle       text NOT NULL CHECK (regle IN ('limites', 'essais_quantites', 'sans_reciprocite', 'plainte')),
    faits       text NOT NULL CHECK (length(faits) BETWEEN 1 AND 300),
    nombre      integer NOT NULL CHECK (nombre >= 1),
    jour        date NOT NULL,
    plainte_id  bigint,
    palier      text CHECK (palier IN ('rappel', 'suspension', 'vote', 'dossier')),
    cree_le     timestamptz NOT NULL DEFAULT now(),
    UNIQUE (reseau, officine_id, regle, jour)
);
CREATE INDEX IF NOT EXISTS ix_reseau_signalement_officine ON reseau_signalement (officine_id, reseau, cree_le);
COMMENT ON TABLE reseau_signalement IS 'Réseau RS3c (script 053) : signalements (E1, plaintes confirmées), palier appliqué (E2) ; jamais de détail de stock.';

CREATE TABLE IF NOT EXISTS reseau_suspension (
    id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reseau         text NOT NULL,
    officine_id    uuid NOT NULL REFERENCES officine (id),
    debut          timestamptz NOT NULL DEFAULT now(),
    fin            timestamptz NOT NULL,
    signalement_id bigint REFERENCES reseau_signalement (id),
    CHECK (fin > debut)
);
CREATE INDEX IF NOT EXISTS ix_reseau_suspension_officine ON reseau_suspension (officine_id, reseau, fin);

CREATE TABLE IF NOT EXISTS reseau_vote (
    id                 bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    entraide_id        uuid NOT NULL REFERENCES reseau_entraide (id),
    objet              text NOT NULL CHECK (objet IN ('expulsion', 'intitule', 'visibilite')),
    vise_officine      uuid REFERENCES officine (id),
    valeur             text CHECK (length(valeur) <= 60),
    raison_categorie   text CHECK (raison_categorie IN ('comportement_signale', 'accord_non_respecte', 'autre')),
    raison_texte       text CHECK (length(raison_texte) <= 300),
    origine            text NOT NULL CHECK (origine IN ('membre', 'paliers')),
    demande_officine   uuid REFERENCES officine (id),
    demande_compte     uuid REFERENCES compte_distant (id),
    ouvert_le          timestamptz NOT NULL DEFAULT now(),
    echeance           timestamptz NOT NULL,
    reponse            text CHECK (length(reponse) <= 1000),
    reponse_le         timestamptz,
    statut             text NOT NULL DEFAULT 'ouvert' CHECK (statut IN ('ouvert', 'adopte', 'rejete', 'annule')),
    pour               integer,
    contre             integer,
    abstentions        integer,
    votants_possibles  integer,
    clos_le            timestamptz,
    CHECK ((objet = 'expulsion') = (vise_officine IS NOT NULL)),
    CHECK (objet = 'expulsion' OR valeur IS NOT NULL)
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_reseau_vote_ouvert ON reseau_vote (entraide_id, objet, coalesce(vise_officine, '00000000-0000-0000-0000-000000000000'::uuid))
    WHERE statut = 'ouvert';
COMMENT ON TABLE reseau_vote IS 'Réseau RS3c (script 053) : votes des réseaux d''entraide (expulsion, intitulé, visibilité), 72 heures ; résultat seul publié.';

CREATE TABLE IF NOT EXISTS reseau_vote_bulletin (
    vote_id     bigint NOT NULL REFERENCES reseau_vote (id),
    officine_id uuid NOT NULL REFERENCES officine (id),
    choix       text NOT NULL CHECK (choix IN ('pour', 'contre', 'abstention')),
    le          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (vote_id, officine_id)
);
COMMENT ON TABLE reseau_vote_bulletin IS 'Réseau RS3c (script 053) : bulletins, secrets (jamais rendus un par un : seuls les totaux sont publiés à la clôture).';

CREATE TABLE IF NOT EXISTS reseau_dossier (
    id               bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    officine_id      uuid NOT NULL REFERENCES officine (id),
    niveau           text NOT NULL CHECK (niveau IN ('national', 'region', 'wilaya', 'daira', 'commune')),
    ouvert_le        timestamptz NOT NULL DEFAULT now(),
    signalements     integer NOT NULL,
    statut           text NOT NULL DEFAULT 'ouvert' CHECK (statut IN ('ouvert', 'exclusion', 'classe')),
    decision_texte   text CHECK (length(decision_texte) <= 300),
    decide_le        timestamptz,
    decide_compte    uuid REFERENCES compte_distant (id)
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_reseau_dossier_ouvert ON reseau_dossier (officine_id, niveau) WHERE statut = 'ouvert';
COMMENT ON TABLE reseau_dossier IS 'Réseau RS3c (script 053) : récidive dans un réseau par défaut, décidée par l''éditeur (a + c).';

CREATE TABLE IF NOT EXISTS reseau_exclusion (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reseau      text NOT NULL,
    officine_id uuid NOT NULL REFERENCES officine (id),
    le          timestamptz NOT NULL DEFAULT now(),
    jusqu_au    timestamptz NOT NULL,
    origine     text NOT NULL CHECK (origine IN ('vote', 'editeur')),
    raison      text NOT NULL CHECK (length(raison) BETWEEN 1 AND 300),
    vote_id     bigint REFERENCES reseau_vote (id),
    dossier_id  bigint REFERENCES reseau_dossier (id)
);
CREATE INDEX IF NOT EXISTS ix_reseau_exclusion_officine ON reseau_exclusion (officine_id, reseau, jusqu_au);

CREATE TABLE IF NOT EXISTS reseau_plainte (
    id                bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    entraide_id       uuid NOT NULL REFERENCES reseau_entraide (id),
    plaignant         uuid NOT NULL REFERENCES officine (id),
    plaignant_compte  uuid NOT NULL REFERENCES compte_distant (id),
    mis_en_cause      uuid NOT NULL REFERENCES officine (id),
    faits_cites       text[] NOT NULL,
    texte             text CHECK (length(texte) <= 500),
    deposee_le        timestamptz NOT NULL DEFAULT now(),
    resultat          text NOT NULL CHECK (resultat IN ('confirmee', 'infirmee', 'non_verifiable')),
    constats          text NOT NULL CHECK (length(constats) BETWEEN 1 AND 300),
    CHECK (plaignant <> mis_en_cause)
);
CREATE INDEX IF NOT EXISTS ix_reseau_plainte_plaignant ON reseau_plainte (plaignant, deposee_le);

CREATE TABLE IF NOT EXISTS reseau_plaignant_suspendu (
    officine_id uuid PRIMARY KEY REFERENCES officine (id),
    jusqu_au    timestamptz NOT NULL
);

-- Journaux en ajout seul : signalements, bulletins, plaintes, exclusions
CREATE OR REPLACE FUNCTION cloud_reseau_ajout_seul() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION '% : journal en ajout seul', TG_TABLE_NAME;
END $$;
DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['reseau_vote_bulletin', 'reseau_plainte', 'reseau_exclusion'] LOOP
        EXECUTE format('DROP TRIGGER IF EXISTS trg_%s_ajout_seul ON %I', t, t);
        EXECUTE format('CREATE TRIGGER trg_%s_ajout_seul BEFORE UPDATE OR DELETE ON %I FOR EACH ROW EXECUTE FUNCTION cloud_reseau_ajout_seul()', t, t);
    END LOOP;
END $$;

DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['reseau_signalement', 'reseau_suspension', 'reseau_vote', 'reseau_vote_bulletin', 'reseau_dossier', 'reseau_exclusion',
                             'reseau_plainte', 'reseau_plaignant_suspendu'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', r);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', r); END IF;
    END LOOP;
END $droits$;

-- ---- 2. Type d'ordre « reseau_message » (liste actuelle relue, garde de rejeu) et contrôle de ses données ----
DO $$
DECLARE v_def text; v_types text[];
BEGIN
    SELECT pg_get_constraintdef(oid) INTO v_def FROM pg_constraint WHERE conname = 'ck_ordre_central_type' AND conrelid = 'ordre_central'::regclass;
    IF v_def IS NOT NULL AND v_def NOT LIKE '%''reseau_message''%' THEN
        SELECT array_agg(m[1] ORDER BY n) INTO v_types FROM regexp_matches(v_def, '''([a-z_]+)''', 'g') WITH ORDINALITY x(m, n);
        ALTER TABLE ordre_central DROP CONSTRAINT ck_ordre_central_type;
        EXECUTE format('ALTER TABLE ordre_central ADD CONSTRAINT ck_ordre_central_type CHECK (type IN (%s))',
                       (SELECT string_agg(quote_literal(t), ', ') FROM unnest(v_types || ARRAY['reseau_message']) t));
    END IF;
END $$;

-- Données d'un ordre « reseau_message » (mêmes interdits que le message aux postes, 038) ; NULL si valables
CREATE OR REPLACE FUNCTION cloud_reseau_message_controle(p jsonb) RETURNS text
LANGUAGE plpgsql IMMUTABLE SET search_path = public, pg_temp AS $$
DECLARE t text;
BEGIN
    IF p IS NULL OR jsonb_typeof(p) <> 'object' OR p ->> 'format' IS DISTINCT FROM 'reseau-message-v1'
       OR jsonb_typeof(p -> 'texte') IS DISTINCT FROM 'string' OR jsonb_typeof(p -> 'sujet') IS DISTINCT FROM 'string'
       OR EXISTS (SELECT 1 FROM jsonb_object_keys(p) k WHERE k NOT IN ('format', 'sujet', 'texte')) THEN
        RETURN 'format';
    END IF;
    IF p ->> 'sujet' NOT IN ('rappel', 'suspension', 'vote', 'resultat_vote', 'exclusion', 'plainte', 'dossier') THEN RETURN 'format'; END IF;
    t := p ->> 'texte';
    IF btrim(t) = '' OR length(t) > 400 THEN RETURN 'texte'; END IF;
    IF t <> btrim(t) OR t ~ '[\u0001-\u001F\u007F-\u009F​-‏ -‮⁠-⁩﻿<>]' THEN RETURN 'texte'; END IF;
    IF t ~* '://|www\.|(https?|ftp|file|mailto|javascript|data|tel|sms|whatsapp):|[a-z0-9-]\.(com|net|org|fr|dz|info|io|app|biz|me|co|ly|gl|link|xyz)([^a-z0-9]|$)' THEN
        RETURN 'lien';
    END IF;
    RETURN NULL;
END $$;

-- ---- 3. Règles internes (jamais accordées) ----
-- Libellé d'un réseau pour les messages et les écrans
-- Garde de rejeu (script 062) : fonction redéfinie par le script 062 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regclass('public.reseau_rs4_reglage') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_libelle') THEN
        RAISE NOTICE 'cloud_reseau_libelle : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_libelle(p_reseau text) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT CASE WHEN p_reseau LIKE 'entraide:%' THEN
                    coalesce('réseau d''entraide « ' || (SELECT e.intitule FROM reseau_entraide e WHERE e.id::text = substr(p_reseau, 10)) || ' »', 'réseau d''entraide')
                ELSE 'réseau par défaut ' || CASE substr(p_reseau, 8) WHEN 'national' THEN 'national' WHEN 'region' THEN 'de la région'
                    WHEN 'wilaya' THEN 'de la wilaya' WHEN 'daira' THEN 'de la daïra' ELSE 'de la commune' END END
$$;
$def$;
    END IF;
END $rejeu$;

CREATE OR REPLACE FUNCTION cloud_reseau_regle_libelle(p_regle text) RETURNS text
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_regle WHEN 'limites' THEN 'limites de recherches dépassées plusieurs jours'
                        WHEN 'essais_quantites' THEN 'essais de quantités successifs sur un même produit'
                        WHEN 'sans_reciprocite' THEN 'recherches sans être soi-même consultable'
                        WHEN 'plainte' THEN 'plainte d''un membre confirmée par les journaux' ELSE p_regle END
$$;

-- Notification à l'officine : ordre « reseau_message » (origine central, 7 jours), journal de l'officine. Officine courante posée le
-- temps de l'écriture (RLS forcée sur les ordres), puis remise. Texte refusé par le contrôle : texte générique (jamais d'envoi raté).
CREATE OR REPLACE FUNCTION cloud_reseau_notifier(p_officine uuid, p_sujet text, p_texte text) RETURNS uuid
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_prec text := current_setting('app.officine_id', true); v_id uuid; v_donnees jsonb;
BEGIN
    IF EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NOT NULL) THEN RETURN NULL; END IF;
    v_donnees := jsonb_build_object('format', 'reseau-message-v1', 'sujet', p_sujet, 'texte', left(btrim(coalesce(p_texte, '')), 400));
    IF cloud_reseau_message_controle(v_donnees) IS NOT NULL THEN
        v_donnees := jsonb_build_object('format', 'reseau-message-v1', 'sujet', p_sujet,
            'texte', 'Réseau d''officines : une décision vous concerne. Détail dans les écrans du serveur central (Réseaux d''entraide).');
    END IF;
    PERFORM set_config('app.officine_id', p_officine::text, true);
    INSERT INTO ordre_central (officine_id, type, cible, attendu, donnees, auteur, expire_le, origine)
    VALUES (p_officine, 'reseau_message', NULL, '{}'::jsonb, v_donnees, 'serveur central (réseau d''officines)', now() + interval '7 days', 'console')
    RETURNING id INTO v_id;
    INSERT INTO ordre_central_journal (officine_id, ordre_id, statut, par) VALUES (p_officine, v_id, 'en_attente', 'serveur central (réseau d''officines)');
    PERFORM cloud_ordre_publier(v_id);
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_notification', format('notification du réseau (%s) envoyée aux postes, ordre %s', p_sujet, v_id));
    PERFORM set_config('app.officine_id', coalesce(v_prec, ''), true);
    RETURN v_id;
END $$;

-- Recherches suspendues dans ce réseau (à utiliser par les recherches du lot RS4)
CREATE OR REPLACE FUNCTION cloud_reseau_suspendu(p_officine uuid, p_reseau text) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM reseau_suspension s WHERE s.officine_id = p_officine AND s.reseau = p_reseau AND s.debut <= now() AND s.fin > now())
$$;

-- Exclusion en cours (6 mois) d'un réseau
CREATE OR REPLACE FUNCTION cloud_reseau_exclu(p_officine uuid, p_reseau text) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM reseau_exclusion x WHERE x.officine_id = p_officine AND x.reseau = p_reseau AND x.jusqu_au > now())
$$;

-- Dissolution d'un réseau resté à un seul membre ou sans membre (E6) ; vrai si dissous
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_entraide_dissoudre_si_seul') THEN
        RAISE NOTICE 'cloud_entraide_dissoudre_si_seul : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_entraide_dissoudre_si_seul(p_reseau uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE o uuid;
BEGIN
    IF (SELECT count(*) FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau) > 1 THEN RETURN false; END IF;
    FOR o IN SELECT m.officine_id FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau LOOP
        PERFORM cloud_journaliser(o, NULL, 'entraide_dissolution', format('réseau d''entraide %s dissous : il ne restait qu''un membre', left(p_reseau::text, 8)));
    END LOOP;
    DELETE FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau;
    UPDATE reseau_entraide SET dissous_le = now() WHERE id = p_reseau AND dissous_le IS NULL;
    UPDATE reseau_entraide_demande x SET statut = 'annulee', close_le = now() WHERE x.reseau_id = p_reseau AND x.statut = 'ouverte';
    UPDATE reseau_entraide_invitation SET expire_le = now() WHERE reseau_id = p_reseau AND utilise_le IS NULL AND expire_le > now();
    UPDATE reseau_vote SET statut = 'annule', clos_le = now() WHERE entraide_id = p_reseau AND statut = 'ouvert';
    RETURN true;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Exclusion (E7) : vote adopté (réseau d'entraide) ou décision de l'éditeur (réseau par défaut) ; 6 mois ; notification
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_exclure') THEN
        RAISE NOTICE 'cloud_reseau_exclure : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_exclure(p_reseau text, p_officine uuid, p_origine text, p_raison text, p_vote bigint, p_dossier bigint) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_entraide uuid; v_libelle text := cloud_reseau_libelle(p_reseau);
BEGIN
    INSERT INTO reseau_exclusion (reseau, officine_id, jusqu_au, origine, raison, vote_id, dossier_id)
    VALUES (p_reseau, p_officine, now() + interval '6 months', p_origine, left(p_raison, 300), p_vote, p_dossier);
    IF p_reseau LIKE 'entraide:%' THEN
        v_entraide := substr(p_reseau, 10)::uuid;
        DELETE FROM reseau_entraide_membre m WHERE m.reseau_id = v_entraide AND m.officine_id = p_officine;
        UPDATE reseau_entraide_demande x SET statut = 'annulee', close_le = now() WHERE x.reseau_id = v_entraide AND x.officine_id = p_officine AND x.statut = 'ouverte';
        UPDATE reseau_vote SET statut = 'annule', clos_le = now() WHERE entraide_id = v_entraide AND vise_officine = p_officine AND statut = 'ouvert';
        PERFORM cloud_entraide_dissoudre_si_seul(v_entraide);
    ELSE
        DELETE FROM reseau_defaut_adhesion a WHERE a.officine_id = p_officine AND a.niveau = substr(p_reseau, 8);
    END IF;
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_exclusion', left(format('exclusion du %s pour 6 mois (%s) : %s', v_libelle, p_origine, p_raison), 500));
    PERFORM cloud_reseau_notifier(p_officine, 'exclusion', left(format('Exclusion du %s pour 6 mois, décidée le %s (%s). Motif : %s', v_libelle,
        to_char(now() AT TIME ZONE 'Africa/Algiers', 'DD/MM/YYYY'), CASE p_origine WHEN 'vote' THEN 'vote des membres' ELSE 'décision de l''éditeur' END, p_raison), 400));
END $$;
$def$;
    END IF;
END $rejeu$;

-- Ouverture d'un vote (contrôles faits par l'appelant) ; notification au membre visé par une expulsion
CREATE OR REPLACE FUNCTION cloud_reseau_ouvrir_vote(p_entraide uuid, p_objet text, p_vise uuid, p_valeur text, p_categorie text, p_texte text,
                                                    p_origine text, p_officine uuid, p_compte uuid) RETURNS bigint
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_id bigint;
BEGIN
    INSERT INTO reseau_vote (entraide_id, objet, vise_officine, valeur, raison_categorie, raison_texte, origine, demande_officine, demande_compte, echeance)
    VALUES (p_entraide, p_objet, p_vise, p_valeur, p_categorie, p_texte, p_origine, p_officine, p_compte, now() + interval '72 hours')
    ON CONFLICT DO NOTHING RETURNING id INTO v_id;
    IF v_id IS NOT NULL AND p_objet = 'expulsion' THEN
        PERFORM cloud_journaliser(p_vise, NULL, 'reseau_vote', format('vote d''expulsion ouvert contre l''officine (%s), 72 heures', cloud_reseau_libelle('entraide:' || p_entraide)));
        PERFORM cloud_reseau_notifier(p_vise, 'vote', left(format('Un vote d''expulsion vous concernant est ouvert pour 72 heures dans le %s. Vous pouvez y répondre avant le vote, dans les écrans du serveur central.',
            cloud_reseau_libelle('entraide:' || p_entraide)), 400));
    END IF;
    RETURN v_id;
END $$;

-- Paliers (E2) après un nouveau signalement : rappel, suspension 7 jours, puis vote (entraide) ou dossier de l'éditeur (défaut)
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_palier') THEN
        RAISE NOTICE 'cloud_reseau_palier : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_palier(p_signalement bigint) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE s reseau_signalement; n integer; v_palier text; v_libelle text; v_entraide uuid;
BEGIN
    SELECT * INTO s FROM reseau_signalement x WHERE x.id = p_signalement;
    v_libelle := cloud_reseau_libelle(s.reseau);
    SELECT count(*) INTO n FROM reseau_signalement x WHERE x.officine_id = s.officine_id AND x.reseau = s.reseau AND x.cree_le > now() - interval '30 days';
    IF n <= 1 THEN
        v_palier := 'rappel';
        PERFORM cloud_reseau_notifier(s.officine_id, 'rappel', left(format('Rappel à l''ordre (%s, %s) : %s. Faits : %s. Une récidive peut mener à l''exclusion du réseau et au signalement aux membres.',
            v_libelle, to_char(s.jour, 'DD/MM/YYYY'), cloud_reseau_regle_libelle(s.regle), s.faits), 400));
    ELSIF n = 2 OR (s.reseau LIKE 'entraide:%' AND (SELECT count(*) FROM reseau_entraide_membre m WHERE m.reseau_id = substr(s.reseau, 10)::uuid) < 3) THEN
        v_palier := 'suspension';
        INSERT INTO reseau_suspension (reseau, officine_id, fin, signalement_id) VALUES (s.reseau, s.officine_id, now() + interval '7 days', s.id);
        PERFORM cloud_reseau_notifier(s.officine_id, 'suspension', left(format('Recherches suspendues 7 jours dans le %s : second signalement en 30 jours (%s). Une nouvelle récidive mène au vote d''expulsion ou à la décision de l''éditeur.',
            v_libelle, cloud_reseau_regle_libelle(s.regle)), 400));
    ELSIF s.reseau LIKE 'entraide:%' THEN
        v_palier := 'vote';
        v_entraide := substr(s.reseau, 10)::uuid;
        PERFORM cloud_reseau_ouvrir_vote(v_entraide, 'expulsion', s.officine_id, NULL, 'comportement_signale',
            left(format('%s signalements en 30 jours, dernier : %s', n, cloud_reseau_regle_libelle(s.regle)), 300), 'paliers', NULL, NULL);
    ELSE
        v_palier := 'dossier';
        INSERT INTO reseau_dossier (officine_id, niveau, signalements) VALUES (s.officine_id, substr(s.reseau, 8), n) ON CONFLICT DO NOTHING;
        UPDATE reseau_dossier d SET signalements = n WHERE d.officine_id = s.officine_id AND d.niveau = substr(s.reseau, 8) AND d.statut = 'ouvert';
        PERFORM cloud_reseau_notifier(s.officine_id, 'dossier', left(format('Récidive dans le %s (%s signalements en 30 jours) : le dossier est soumis à la décision de l''éditeur, qui peut vous exclure de ce réseau.',
            v_libelle, n), 400));
    END IF;
    UPDATE reseau_signalement SET palier = v_palier WHERE id = s.id;
    PERFORM cloud_journaliser(s.officine_id, NULL, 'reseau_signalement', left(format('signalement (%s, %s) : %s ; palier : %s', v_libelle, s.regle, s.faits, v_palier), 500));
    RETURN v_palier;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Nouveau signalement (une fois par réseau, officine, règle et jour) suivi de son palier ; NULL s'il existait déjà
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_signaler') THEN
        RAISE NOTICE 'cloud_reseau_signaler : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_signaler(p_reseau text, p_officine uuid, p_regle text, p_faits text, p_nombre integer, p_jour date, p_plainte bigint)
RETURNS bigint
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_id bigint;
BEGIN
    INSERT INTO reseau_signalement (reseau, officine_id, regle, faits, nombre, jour, plainte_id)
    VALUES (p_reseau, p_officine, p_regle, left(p_faits, 300), greatest(p_nombre, 1), p_jour, p_plainte)
    ON CONFLICT (reseau, officine_id, regle, jour) DO NOTHING RETURNING id INTO v_id;
    IF v_id IS NOT NULL THEN PERFORM cloud_reseau_palier(v_id); END IF;
    RETURN v_id;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Faits vérifiables (E1, V1) d'une officine dans un réseau sur 30 jours : nombre de jours à limite, pire nombre de quantités essayées le
-- même jour sur un même produit chez une même officine, recherches faites sans être consultable dans ce cercle
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_faits') THEN
        RAISE NOTICE 'cloud_reseau_faits : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_faits(p_officine uuid, p_reseau text, OUT jours_limite integer, OUT essais_max integer, OUT sans_reciprocite integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_cercle text := CASE WHEN p_reseau LIKE 'entraide:%' THEN 'sous_reseaux' ELSE 'zone' END;
BEGIN
    SELECT count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date) INTO jours_limite FROM reseau_consultation c
    WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.resultat = 'limite' AND c.le > now() - interval '30 days';
    SELECT coalesce(max(q), 0) INTO essais_max FROM (
        SELECT count(DISTINCT c.quantite_demandee) q FROM reseau_consultation c
        WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.le > now() - interval '30 days'
        GROUP BY c.officine_consultee, c.cle, (c.le AT TIME ZONE 'Africa/Algiers')::date) x;
    SELECT count(*) INTO sans_reciprocite FROM reseau_consultation c
    WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.le > now() - interval '30 days'
      AND NOT EXISTS (SELECT 1 FROM reseau_cercle r WHERE r.officine_id = p_officine AND r.cercle = v_cercle AND r.actif);
END $$;
$def$;
    END IF;
END $rejeu$;

-- Signalements automatiques (E1) des officines qui viennent de chercher (déclencheur par instruction ; une erreur n'empêche jamais
-- la recherche : elle est notée au journal de sécurité)
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_detecter') THEN
        RAISE NOTICE 'cloud_reseau_detecter : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_detecter() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE c record; f record; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    FOR c IN SELECT DISTINCT n.officine_cherche AS officine, n.reseau FROM nouvelles n WHERE n.reseau IS NOT NULL LOOP
        BEGIN
            SELECT * INTO f FROM cloud_reseau_faits(c.officine, c.reseau);
            IF f.jours_limite >= 3 AND NOT EXISTS (SELECT 1 FROM reseau_signalement s WHERE s.officine_id = c.officine AND s.reseau = c.reseau
                                                     AND s.regle = 'limites' AND s.jour > v_jour - 7) THEN
                PERFORM cloud_reseau_signaler(c.reseau, c.officine, 'limites', format('limite de recherches atteinte %s jours sur les 30 derniers', f.jours_limite),
                                              f.jours_limite, v_jour, NULL);
            END IF;
            IF f.essais_max >= 4 THEN
                PERFORM cloud_reseau_signaler(c.reseau, c.officine, 'essais_quantites',
                    format('%s quantités différentes demandées le même jour pour un même produit chez une même officine', f.essais_max), f.essais_max, v_jour, NULL);
            END IF;
            IF f.sans_reciprocite >= 1 THEN
                PERFORM cloud_reseau_signaler(c.reseau, c.officine, 'sans_reciprocite',
                    format('%s recherche(s) faite(s) sans être soi-même consultable dans ce cercle', f.sans_reciprocite), f.sans_reciprocite, v_jour, NULL);
            END IF;
        EXCEPTION WHEN others THEN
            PERFORM cloud_journaliser(c.officine, NULL, 'reseau_detection_erreur', left('signalements non calculés : ' || SQLERRM, 500));
        END;
    END LOOP;
    RETURN NULL;
END $$;
$def$;
    END IF;
END $rejeu$;
-- Garde de rejeu (script 069) : le déclencheur est sur reseau_consultation_detail depuis le 069
DO $$ BEGIN
    IF to_regclass('public.reseau_consultation_detail') IS NOT NULL THEN
        RAISE NOTICE 'trg_reseau_consultation_detecter : déclencheur du script 069 gardé';
    ELSE
        DROP TRIGGER IF EXISTS trg_reseau_consultation_detecter ON reseau_consultation;
        CREATE TRIGGER trg_reseau_consultation_detecter AFTER INSERT ON reseau_consultation REFERENCING NEW TABLE AS nouvelles
            FOR EACH STATEMENT EXECUTE FUNCTION cloud_reseau_detecter();
    END IF;
END $$;

-- Clôture des votes échus (à chaque lecture ou décision) : majorité des membres hors membre visé ; effets ; notifications
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_clore_votes') THEN
        RAISE NOTICE 'cloud_reseau_clore_votes : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_clore_votes() RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v reseau_vote; p int; c int; a int; possibles int; adopte boolean; n int := 0; v_cle text;
BEGIN
    FOR v IN SELECT * FROM reseau_vote x WHERE x.statut = 'ouvert' AND x.echeance <= now() ORDER BY x.id FOR UPDATE LOOP
        SELECT count(*) FILTER (WHERE b.choix = 'pour'), count(*) FILTER (WHERE b.choix = 'contre'), count(*) FILTER (WHERE b.choix = 'abstention')
        INTO p, c, a FROM reseau_vote_bulletin b
        JOIN reseau_entraide_membre m ON m.reseau_id = v.entraide_id AND m.officine_id = b.officine_id
        WHERE b.vote_id = v.id AND b.officine_id IS DISTINCT FROM v.vise_officine;
        SELECT count(*) INTO possibles FROM reseau_entraide_membre m WHERE m.reseau_id = v.entraide_id AND m.officine_id IS DISTINCT FROM v.vise_officine;
        adopte := possibles > 0 AND p * 2 > possibles;
        -- Intitulé adopté mais pris entre-temps ou devenu refusé : rejeté
        IF adopte AND v.objet = 'intitule' THEN
            v_cle := cloud_entraide_cle(v.valeur);
            IF EXISTS (SELECT 1 FROM reseau_entraide e WHERE e.intitule_cle = v_cle AND e.dissous_le IS NULL AND e.id <> v.entraide_id)
               OR EXISTS (SELECT 1 FROM reseau_nom_refuse r WHERE position(r.nom_cle IN v_cle) > 0) THEN
                adopte := false;
            END IF;
        END IF;
        UPDATE reseau_vote SET statut = CASE WHEN adopte THEN 'adopte' ELSE 'rejete' END, pour = p, contre = c, abstentions = a,
                               votants_possibles = possibles, clos_le = now() WHERE id = v.id;
        IF adopte THEN
            IF v.objet = 'expulsion' THEN
                PERFORM cloud_reseau_exclure('entraide:' || v.entraide_id, v.vise_officine, 'vote',
                    left(format('vote des membres : %s pour, %s contre, %s abstention(s) sur %s votants possibles%s', p, c, a, possibles,
                                coalesce(' ; motif : ' || v.raison_texte, '')), 300), v.id, NULL);
            ELSIF v.objet = 'intitule' THEN
                UPDATE reseau_entraide SET intitule = v.valeur, intitule_cle = cloud_entraide_cle(v.valeur) WHERE id = v.entraide_id;
            ELSE
                UPDATE reseau_entraide SET visibilite = v.valeur WHERE id = v.entraide_id;
            END IF;
        ELSIF v.objet = 'expulsion' THEN
            PERFORM cloud_reseau_notifier(v.vise_officine, 'resultat_vote', left(format('Vote d''expulsion rejeté dans le %s : %s pour, %s contre, %s abstention(s) sur %s votants possibles. Vous restez membre.',
                cloud_reseau_libelle('entraide:' || v.entraide_id), p, c, a, possibles), 400));
        END IF;
        n := n + 1;
    END LOOP;
    RETURN n;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Membre actif d'un réseau d'entraide non dissous
CREATE OR REPLACE FUNCTION cloud_reseau_membre(p_officine uuid, p_entraide uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM reseau_entraide_membre m JOIN reseau_entraide e ON e.id = m.reseau_id AND e.dissous_le IS NULL
                   WHERE m.reseau_id = p_entraide AND m.officine_id = p_officine)
$$;

-- ---- 4. Redéfinitions : exclusion de 6 mois (E7) dans les entrées ----
-- 049 : demande d'entrée refusée pendant une exclusion de ce réseau (statut « exclu »)
CREATE OR REPLACE FUNCTION cloud_entraide_peut_demander(p_officine uuid, p_reseau uuid) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT CASE WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NOT NULL) THEN 'partie'
                WHEN NOT cloud_entraide_charte_signee(p_officine) THEN 'charte'
                WHEN NOT EXISTS (SELECT 1 FROM reseau_entraide e WHERE e.id = p_reseau AND e.dissous_le IS NULL) THEN 'reseau'
                WHEN EXISTS (SELECT 1 FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau AND m.officine_id = p_officine) THEN 'deja_membre'
                WHEN cloud_reseau_exclu(p_officine, 'entraide:' || p_reseau) THEN 'exclu'
                WHEN EXISTS (SELECT 1 FROM reseau_entraide_demande d WHERE d.reseau_id = p_reseau AND d.officine_id = p_officine AND d.statut = 'ouverte') THEN 'deja_demande'
           END
$$;

-- 047 : adhésion à un réseau par défaut refusée pendant une exclusion (statut « exclu ») ; reste identique au 047
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 057 (lecture de la charte) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_charte_signature_conforme(uuid,integer)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_adherer_reseau') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_adherer_reseau : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_adherer_reseau(p_empreinte_jeton text, p_officine uuid, p_niveau text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; p record; v_version integer;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'reseau_adhesion');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_officine:' || p_officine::text, 0));
    SELECT max(c.version) INTO v_version FROM reseau_charte c;
    SELECT * INTO p FROM cloud_reseau_defaut_proposes(p_officine) x WHERE x.niveau = p_niveau;
    r := CASE WHEN EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NOT NULL) THEN 'partie'
              WHEN p.niveau IS NULL THEN 'niveau'
              WHEN cloud_reseau_exclu(p_officine, 'defaut:' || p_niveau) THEN 'exclu'
              WHEN NOT EXISTS (SELECT 1 FROM reseau_signature s WHERE s.officine_id = p_officine AND s.version = v_version) THEN 'charte'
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
$def$;
    END IF;
END $rejeu$;

-- ---- 5. Écrans du titulaire (droit « ordres ») ----
-- Membres d'un réseau d'entraide dont l'officine est membre, avec les indicateurs de confiance (E9 : ancienneté, signalements des
-- 90 derniers jours ; dépannages et offres : lot RS6)
-- Garde de rejeu (scripts 058/059) : fonction réécrite par le script 055 (droit « reseaux ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_reseau_membres(text,uuid,uuid)')) LIKE '%Script 139%' OR (EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_reseau_membres') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_reseau_membres : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_membres(p_empreinte_jeton text, p_officine uuid, p_entraide uuid)
RETURNS TABLE (officine_id uuid, pharmacie text, wilaya text, entre_le timestamptz, signalements_90j integer, moi boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'reseau_titulaire');
    IF NOT v.ouverte OR NOT cloud_reseau_membre(p_officine, p_entraide) THEN RETURN; END IF;
    RETURN QUERY
        SELECT m.officine_id, cloud_entraide_libelle(m.officine_id), o.wilaya_code, m.entre_le,
               (SELECT count(*)::int FROM reseau_signalement s WHERE s.officine_id = m.officine_id AND s.reseau = 'entraide:' || p_entraide
                AND s.cree_le > now() - interval '90 days'),
               m.officine_id = p_officine
        FROM reseau_entraide_membre m LEFT JOIN reseau_officine o ON o.officine_id = m.officine_id
        WHERE m.reseau_id = p_entraide
        ORDER BY m.entre_le;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Votes des réseaux dont l'officine est membre (ouverts, ou clos depuis 30 jours) et votes qui l'ont visée ; bulletins jamais rendus
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_reseau_votes') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_reseau_votes : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_votes(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (vote_id bigint, entraide_id uuid, intitule text, objet text, valeur text, vise text, vise_moi boolean, raison_categorie text,
               raison_texte text, reponse text, ouvert_le timestamptz, echeance timestamptz, statut text, pour integer, contre integer,
               abstentions integer, votants_possibles integer, a_vote boolean, peut_voter boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'reseau_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    PERFORM cloud_reseau_clore_votes();
    RETURN QUERY
        SELECT x.id, x.entraide_id, e.intitule, x.objet, x.valeur, CASE WHEN x.vise_officine IS NOT NULL THEN cloud_entraide_libelle(x.vise_officine) END,
               x.vise_officine IS NOT DISTINCT FROM p_officine, x.raison_categorie, x.raison_texte, x.reponse, x.ouvert_le, x.echeance, x.statut,
               x.pour, x.contre, x.abstentions, x.votants_possibles,
               EXISTS (SELECT 1 FROM reseau_vote_bulletin b WHERE b.vote_id = x.id AND b.officine_id = p_officine),
               x.statut = 'ouvert' AND x.vise_officine IS DISTINCT FROM p_officine AND cloud_reseau_membre(p_officine, x.entraide_id)
                   AND NOT EXISTS (SELECT 1 FROM reseau_vote_bulletin b WHERE b.vote_id = x.id AND b.officine_id = p_officine)
        FROM reseau_vote x JOIN reseau_entraide e ON e.id = x.entraide_id
        WHERE (cloud_reseau_membre(p_officine, x.entraide_id) OR x.vise_officine = p_officine)
          AND (x.statut = 'ouvert' OR x.clos_le > now() - interval '30 days')
        ORDER BY (x.statut = 'ouvert') DESC, x.ouvert_le DESC
        LIMIT 50;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Proposition d'un vote par un membre. Statuts : ok, refuse, reseau (non membre ou dissous), petit (deux membres : pas de vote, E6),
-- objet, vise (pas membre, ou soi-même), raison (catégorie ou texte), deja_ce_mois (une demande d'expulsion par membre et par mois
-- contre la même pharmacie), deja_ouvert, intitule, nom_refuse, nom_officine, nom_pris, visibilite, meme (valeur inchangée), puis ceux du code.
-- Garde de rejeu (scripts 058/059) : fonction réécrite par le script 055 (droit « reseaux ») et redéfinie par le script 060 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_reseau_proposer_vote') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_reseau_proposer_vote : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_proposer_vote(p_empreinte_jeton text, p_officine uuid, p_entraide uuid, p_objet text,
    p_vise uuid, p_valeur text, p_categorie text, p_texte text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; e reseau_entraide; v_val text := btrim(regexp_replace(coalesce(p_valeur, ''), '\s+', ' ', 'g'));
        v_txt text := nullif(btrim(regexp_replace(coalesce(p_texte, ''), '\s+', ' ', 'g')), ''); v_cle text; v_id bigint;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'reseau_vote');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    PERFORM cloud_reseau_clore_votes();
    SELECT * INTO e FROM reseau_entraide x WHERE x.id = p_entraide AND x.dissous_le IS NULL;
    v_cle := cloud_entraide_cle(v_val);
    r := CASE WHEN e.id IS NULL OR NOT cloud_reseau_membre(p_officine, p_entraide) THEN 'reseau'
              WHEN (SELECT count(*) FROM reseau_entraide_membre m WHERE m.reseau_id = p_entraide) < 3 THEN 'petit'
              WHEN p_objet IS NULL OR p_objet NOT IN ('expulsion', 'intitule', 'visibilite') THEN 'objet'
              WHEN p_objet = 'expulsion' AND (p_vise IS NULL OR p_vise = p_officine OR NOT cloud_reseau_membre(p_vise, p_entraide)) THEN 'vise'
              WHEN p_objet = 'expulsion' AND (p_categorie IS NULL OR p_categorie NOT IN ('comportement_signale', 'accord_non_respecte', 'autre')
                   OR (p_categorie = 'autre' AND v_txt IS NULL) OR length(v_txt) > 300 OR v_txt ~ '[<>[:cntrl:]]') THEN 'raison'
              WHEN p_objet = 'expulsion' AND EXISTS (SELECT 1 FROM reseau_vote x WHERE x.entraide_id = p_entraide AND x.objet = 'expulsion'
                   AND x.vise_officine = p_vise AND x.demande_officine = p_officine AND x.ouvert_le > now() - interval '1 month') THEN 'deja_ce_mois'
              WHEN EXISTS (SELECT 1 FROM reseau_vote x WHERE x.entraide_id = p_entraide AND x.objet = p_objet AND x.statut = 'ouvert'
                   AND x.vise_officine IS NOT DISTINCT FROM CASE WHEN p_objet = 'expulsion' THEN p_vise END) THEN 'deja_ouvert'
              WHEN p_objet = 'intitule' AND (length(v_val) NOT BETWEEN 3 AND 60 OR v_val ~ '[<>[:cntrl:]]' OR length(v_cle) < 3) THEN 'intitule'
              WHEN p_objet = 'intitule' AND v_cle = e.intitule_cle THEN 'meme'
              WHEN p_objet = 'intitule' AND EXISTS (SELECT 1 FROM reseau_nom_refuse n WHERE position(n.nom_cle IN v_cle) > 0) THEN 'nom_refuse'
              WHEN p_objet = 'intitule' AND EXISTS (SELECT 1 FROM officine o WHERE NOT cloud_reseau_membre(o.id, p_entraide)
                   AND cloud_entraide_cle(cloud_entraide_libelle(o.id)) = v_cle) THEN 'nom_officine'
              WHEN p_objet = 'intitule' AND EXISTS (SELECT 1 FROM reseau_entraide x WHERE x.intitule_cle = v_cle AND x.dissous_le IS NULL AND x.id <> p_entraide) THEN 'nom_pris'
              WHEN p_objet = 'visibilite' AND v_val NOT IN ('public', 'prive') THEN 'visibilite'
              WHEN p_objet = 'visibilite' AND v_val = e.visibilite THEN 'meme' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_vote', 'refus', 'proposition:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    v_id := cloud_reseau_ouvrir_vote(p_entraide, p_objet, CASE WHEN p_objet = 'expulsion' THEN p_vise END,
        CASE WHEN p_objet <> 'expulsion' THEN v_val END, CASE WHEN p_objet = 'expulsion' THEN p_categorie END,
        CASE WHEN p_objet = 'expulsion' THEN v_txt END, 'membre', p_officine, v.compte_id);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_vote', 'ok', 'proposition:' || p_objet || ':' || v_id);
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_vote_propose',
        format('vote « %s » proposé dans le réseau d''entraide %s, 72 heures, compte n° %s', p_objet, left(p_entraide::text, 8), left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Bulletin (secret). Statuts : ok, refuse, vote (inconnu, clos, ou officine non membre), vise (on ne vote pas sur sa propre
-- expulsion), choix, deja_vote, puis ceux du code.
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_reseau_voter') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_reseau_voter : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_voter(p_empreinte_jeton text, p_officine uuid, p_vote bigint, p_choix text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; x reseau_vote;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'reseau_vote');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    PERFORM cloud_reseau_clore_votes();
    SELECT * INTO x FROM reseau_vote y WHERE y.id = p_vote;
    r := CASE WHEN x.id IS NULL OR x.statut <> 'ouvert' OR NOT cloud_reseau_membre(p_officine, x.entraide_id) THEN 'vote'
              WHEN x.vise_officine = p_officine THEN 'vise'
              WHEN p_choix IS NULL OR p_choix NOT IN ('pour', 'contre', 'abstention') THEN 'choix'
              WHEN EXISTS (SELECT 1 FROM reseau_vote_bulletin b WHERE b.vote_id = x.id AND b.officine_id = p_officine) THEN 'deja_vote' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_vote', 'refus', 'bulletin:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO reseau_vote_bulletin (vote_id, officine_id, choix) VALUES (x.id, p_officine, p_choix);
    -- Vote secret : le choix n'est noté dans aucun journal
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_vote', 'ok', 'bulletin:' || x.id);
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_vote_bulletin', format('bulletin déposé au vote n° %s, compte n° %s', x.id, left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Droit de réponse du membre visé (E4), lu par tous avant de voter. Statuts : ok, refuse, vote (inconnu ou clos), pas_vise,
-- deja_repondu, texte (1 à 1 000 caractères, texte simple), puis ceux du code.
-- Garde de rejeu (scripts 058/059) : fonction réécrite par le script 055 (droit « reseaux ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_reseau_repondre_vote') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_reseau_repondre_vote : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_repondre_vote(p_empreinte_jeton text, p_officine uuid, p_vote bigint, p_texte text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; x reseau_vote; v_txt text := btrim(regexp_replace(coalesce(p_texte, ''), '[ \t]+', ' ', 'g'));
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'reseau_vote');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM cloud_reseau_clore_votes();
    SELECT * INTO x FROM reseau_vote y WHERE y.id = p_vote FOR UPDATE;
    r := CASE WHEN x.id IS NULL OR x.statut <> 'ouvert' THEN 'vote'
              WHEN x.vise_officine IS DISTINCT FROM p_officine THEN 'pas_vise'
              WHEN x.reponse IS NOT NULL THEN 'deja_repondu'
              WHEN length(v_txt) NOT BETWEEN 1 AND 1000 OR v_txt ~ '[<>\u0001-\u0009\u000B-\u001F]' THEN 'texte' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_vote', 'refus', 'reponse:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE reseau_vote SET reponse = v_txt, reponse_le = now() WHERE id = x.id;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_vote', 'ok', 'reponse:' || x.id);
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_vote_reponse', format('réponse au vote d''expulsion n° %s, compte n° %s', x.id, left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Signalements de l'officine (tous réseaux) et des membres de ses réseaux d'entraide (E1 : visibles des membres, sans détail de stock)
-- Garde de rejeu (scripts 058/059) : fonction réécrite par le script 055 (droit « reseaux ») ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_reseau_signalements(text,uuid)')) LIKE '%Script 139%' OR (EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%')) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_reseau_signalements') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_reseau_signalements : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_signalements(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (signalement_id bigint, reseau_libelle text, pharmacie text, moi boolean, regle text, faits text, nombre integer, jour date, palier text,
               suspendu_jusqu_au timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'reseau_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY
        SELECT s.id, cloud_reseau_libelle(s.reseau), cloud_entraide_libelle(s.officine_id), s.officine_id = p_officine, s.regle, s.faits, s.nombre, s.jour,
               s.palier,
               (SELECT max(u.fin) FROM reseau_suspension u WHERE u.officine_id = s.officine_id AND u.reseau = s.reseau AND u.fin > now())
        FROM reseau_signalement s
        WHERE s.cree_le > now() - interval '90 days'
          AND (s.officine_id = p_officine
               OR (s.reseau LIKE 'entraide:%' AND cloud_reseau_membre(p_officine, substr(s.reseau, 10)::uuid)))
        ORDER BY s.cree_le DESC
        LIMIT 100;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Plaintes déposées par l'officine, et plaintes confirmées qui la visent (V2, V5)
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_reseau_plaintes(text,uuid)')) LIKE '%Script 139%' OR (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_reseau_plaintes') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_reseau_plaintes : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_plaintes(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (plainte_id bigint, intitule text, sens text, autre_pharmacie text, faits_cites text, texte text, deposee_le timestamptz, resultat text, constats text,
               plaintes_suspendues_jusqu_au timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'reseau_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY
        SELECT p.id, e.intitule, CASE WHEN p.plaignant = p_officine THEN 'deposee' ELSE 'recue' END,
               cloud_entraide_libelle(CASE WHEN p.plaignant = p_officine THEN p.mis_en_cause ELSE p.plaignant END),
               array_to_string(p.faits_cites, ', '), CASE WHEN p.plaignant = p_officine THEN p.texte END, p.deposee_le, p.resultat, p.constats,
               (SELECT s.jusqu_au FROM reseau_plaignant_suspendu s WHERE s.officine_id = p_officine AND s.jusqu_au > now())
        FROM reseau_plainte p JOIN reseau_entraide e ON e.id = p.entraide_id
        WHERE p.plaignant = p_officine OR (p.mis_en_cause = p_officine AND p.resultat = 'confirmee')
        ORDER BY p.deposee_le DESC
        LIMIT 50;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Plainte d'un membre contre un autre membre d'un réseau d'entraide commun, vérifiée tout de suite dans les journaux (V1) avec les
-- critères vérifiables seulement. Statuts : ok (rend aussi le résultat), refuse, reseau, vise, suspendu (V3), faits (fait inconnu),
-- texte, deja (une plainte par jour contre la même pharmacie dans ce réseau), puis ceux du code.
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_reseau_porter_plainte') THEN
        RAISE NOTICE 'cloud_ecran_titulaire_reseau_porter_plainte : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_porter_plainte(p_empreinte_jeton text, p_officine uuid, p_entraide uuid, p_vise uuid,
    p_faits text[], p_texte text, p_empreinte_code text)
RETURNS TABLE (statut text, resultat text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; f record; v_faits text[] := ARRAY(SELECT DISTINCT x FROM unnest(coalesce(p_faits, '{}'::text[])) x ORDER BY 1);
        v_txt text := nullif(btrim(regexp_replace(coalesce(p_texte, ''), '\s+', ' ', 'g')), ''); v_res text; v_constats text[] := '{}';
        v_id bigint; v_reseau text := 'entraide:' || p_entraide; v_libelle text; v_infirmees int;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'ordres', 'reseau_plainte');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text, NULL::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    r := CASE WHEN NOT cloud_reseau_membre(p_officine, p_entraide) THEN 'reseau'
              WHEN p_vise IS NULL OR p_vise = p_officine OR NOT cloud_reseau_membre(p_vise, p_entraide) THEN 'vise'
              WHEN EXISTS (SELECT 1 FROM reseau_plaignant_suspendu s WHERE s.officine_id = p_officine AND s.jusqu_au > now()) THEN 'suspendu'
              WHEN EXISTS (SELECT 1 FROM unnest(v_faits) x WHERE x NOT IN ('limites', 'essais_quantites', 'sans_reciprocite')) THEN 'faits'
              WHEN length(v_txt) > 500 OR v_txt ~ '[<>[:cntrl:]]' THEN 'texte'
              WHEN EXISTS (SELECT 1 FROM reseau_plainte p WHERE p.entraide_id = p_entraide AND p.plaignant = p_officine AND p.mis_en_cause = p_vise
                           AND p.deposee_le > now() - interval '1 day') THEN 'deja' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_plainte', 'refus', 'plainte:' || r);
        RETURN QUERY SELECT r, NULL::text; RETURN;
    END IF;
    -- Vérification dans les journaux du central (30 derniers jours, ce réseau) : seuls les faits cités et vérifiables comptent
    SELECT * INTO f FROM cloud_reseau_faits(p_vise, v_reseau);
    IF 'limites' = ANY (v_faits) AND f.jours_limite >= 1 THEN v_constats := v_constats || format('limite atteinte %s jour(s)', f.jours_limite); END IF;
    IF 'essais_quantites' = ANY (v_faits) AND f.essais_max >= 4 THEN v_constats := v_constats || format('%s quantités essayées le même jour', f.essais_max); END IF;
    IF 'sans_reciprocite' = ANY (v_faits) AND f.sans_reciprocite >= 1 THEN v_constats := v_constats || format('%s recherche(s) sans être consultable', f.sans_reciprocite); END IF;
    v_res := CASE WHEN cardinality(v_faits) = 0 THEN 'non_verifiable' WHEN cardinality(v_constats) > 0 THEN 'confirmee' ELSE 'infirmee' END;
    INSERT INTO reseau_plainte (entraide_id, plaignant, plaignant_compte, mis_en_cause, faits_cites, texte, resultat, constats)
    VALUES (p_entraide, p_officine, v.compte_id, p_vise, v_faits, v_txt, v_res,
            CASE v_res WHEN 'confirmee' THEN left(array_to_string(v_constats, ' ; '), 300)
                       WHEN 'infirmee' THEN 'aucun des faits cités n''apparaît dans les journaux du central (30 derniers jours)'
                       ELSE 'aucun fait vérifiable cité (limites, essais de quantités, réciprocité)' END)
    RETURNING id INTO v_id;
    v_libelle := cloud_reseau_libelle(v_reseau);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_plainte', 'ok', 'plainte:' || v_id || ':' || v_res);
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_plainte', format('plainte n° %s déposée dans le %s : %s', v_id, v_libelle, v_res));
    PERFORM cloud_reseau_notifier(p_officine, 'plainte', left(format('Plainte n° %s (%s) : %s. %s', v_id, v_libelle,
        CASE v_res WHEN 'confirmee' THEN 'confirmée' WHEN 'infirmee' THEN 'infirmée' ELSE 'non vérifiable' END,
        (SELECT p.constats FROM reseau_plainte p WHERE p.id = v_id)), 400));
    IF v_res = 'confirmee' THEN
        -- V4 : une plainte confirmée compte comme un signalement (paliers E2 ; le rappel est la notification du mis en cause)
        PERFORM cloud_journaliser(p_vise, NULL, 'reseau_plainte', format('plainte n° %s confirmée par les journaux du central (%s)', v_id, v_libelle));
        PERFORM cloud_reseau_signaler(v_reseau, p_vise, 'plainte', left('plainte d''un membre confirmée : ' || array_to_string(v_constats, ' ; '), 300),
                                      cardinality(v_constats), (now() AT TIME ZONE 'Africa/Algiers')::date, v_id);
    ELSIF v_res = 'infirmee' THEN
        -- V3 : 3 plaintes infirmées en 90 jours → rappel au plaignant et plaintes suspendues 30 jours
        SELECT count(*) INTO v_infirmees FROM reseau_plainte p WHERE p.plaignant = p_officine AND p.resultat = 'infirmee' AND p.deposee_le > now() - interval '90 days';
        IF v_infirmees >= 3 THEN
            INSERT INTO reseau_plaignant_suspendu (officine_id, jusqu_au) VALUES (p_officine, now() + interval '30 days')
            ON CONFLICT (officine_id) DO UPDATE SET jusqu_au = EXCLUDED.jusqu_au;
            PERFORM cloud_journaliser(p_officine, NULL, 'reseau_plaintes_suspendues', format('%s plaintes infirmées en 90 jours : plaintes suspendues 30 jours', v_infirmees));
            PERFORM cloud_reseau_notifier(p_officine, 'rappel', left(format('Rappel à l''ordre : %s plaintes infirmées en 90 jours. Vos plaintes sont suspendues 30 jours ; les plaintes répétées et infirmées nuisent au bon déroulement du réseau.',
                v_infirmees), 400));
        END IF;
    END IF;
    RETURN QUERY SELECT 'ok'::text, v_res;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 6. Écrans de l'éditeur : dossiers des réseaux par défaut (a + c) ----
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_editeur_reseau_dossiers(text,integer,integer)')) LIKE '%Script 139%' OR (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_editeur_reseau_dossiers') THEN
        RAISE NOTICE 'cloud_ecran_editeur_reseau_dossiers : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_dossiers(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, dossier_id bigint, pharmacie text, wilaya text, niveau text, ouvert_le timestamptz, signalements integer, faits text,
               statut text, decide_le timestamptz, decision_texte text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), d.id, cloud_entraide_libelle(d.officine_id), o.wilaya_code, d.niveau, d.ouvert_le, d.signalements,
               (SELECT string_agg(to_char(s.jour, 'DD/MM') || ' ' || s.regle, ' ; ' ORDER BY s.jour DESC) FROM reseau_signalement s
                WHERE s.officine_id = d.officine_id AND s.reseau = 'defaut:' || d.niveau AND s.cree_le > d.ouvert_le - interval '30 days'),
               d.statut, d.decide_le, d.decision_texte
        FROM reseau_dossier d LEFT JOIN reseau_officine o ON o.officine_id = d.officine_id
        ORDER BY (d.statut = 'ouvert') DESC, d.ouvert_le DESC
        OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Décision de l'éditeur. Statuts : ok, dossier (inconnu ou déjà décidé), decision, texte (5 à 300 caractères), puis ceux du code.
-- Garde de rejeu (scripts 058/059) : fonction redéfinie par le script 059 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_votes_migrer_bulletins()') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_editeur_reseau_decider') THEN
        RAISE NOTICE 'cloud_ecran_editeur_reseau_decider : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_decider(p_empreinte_jeton text, p_dossier bigint, p_decision text, p_texte text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; d reseau_dossier; v_txt text := btrim(regexp_replace(coalesce(p_texte, ''), '\s+', ' ', 'g'));
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO d FROM reseau_dossier x WHERE x.id = p_dossier FOR UPDATE;
    r := CASE WHEN d.id IS NULL OR d.statut <> 'ouvert' THEN 'dossier'
              WHEN p_decision IS NULL OR p_decision NOT IN ('exclusion', 'classe') THEN 'decision'
              WHEN length(v_txt) NOT BETWEEN 5 AND 300 OR v_txt ~ '[<>[:cntrl:]]' THEN 'texte' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, d.officine_id, 'reseau_dossier', 'refus', 'decision:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE reseau_dossier SET statut = p_decision, decision_texte = v_txt, decide_le = now(), decide_compte = v.compte_id WHERE id = d.id;
    IF p_decision = 'exclusion' THEN
        PERFORM cloud_reseau_exclure('defaut:' || d.niveau, d.officine_id, 'editeur', v_txt, NULL, d.id);
    ELSE
        PERFORM cloud_reseau_notifier(d.officine_id, 'dossier', left(format('Dossier de récidive dans le %s classé par l''éditeur : %s', cloud_reseau_libelle('defaut:' || d.niveau), v_txt), 400));
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, d.officine_id, 'reseau_dossier', 'ok', 'decision:' || d.id || ':' || p_decision);
    PERFORM cloud_journaliser(d.officine_id, NULL, 'reseau_dossier', left(format('dossier n° %s (%s) décidé par l''éditeur : %s ; %s', d.id, d.niveau, p_decision, v_txt), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 7. Droits : rien pour PUBLIC ; écrans : fonctions cloud_ecran_* seulement ----
REVOKE ALL ON FUNCTION cloud_reseau_ajout_seul(), cloud_reseau_message_controle(jsonb), cloud_reseau_libelle(text), cloud_reseau_regle_libelle(text),
    cloud_reseau_notifier(uuid, text, text), cloud_reseau_suspendu(uuid, text), cloud_reseau_exclu(uuid, text), cloud_entraide_dissoudre_si_seul(uuid),
    cloud_reseau_exclure(text, uuid, text, text, bigint, bigint), cloud_reseau_ouvrir_vote(uuid, text, uuid, text, text, text, text, uuid, uuid),
    cloud_reseau_palier(bigint), cloud_reseau_signaler(text, uuid, text, text, integer, date, bigint), cloud_reseau_faits(uuid, text),
    cloud_reseau_detecter(), cloud_reseau_clore_votes(), cloud_reseau_membre(uuid, uuid), cloud_entraide_peut_demander(uuid, uuid),
    cloud_ecran_titulaire_adherer_reseau(text, uuid, text, text),
    cloud_ecran_titulaire_reseau_membres(text, uuid, uuid), cloud_ecran_titulaire_reseau_votes(text, uuid),
    cloud_ecran_titulaire_reseau_proposer_vote(text, uuid, uuid, text, uuid, text, text, text, text), cloud_ecran_titulaire_reseau_voter(text, uuid, bigint, text, text),
    cloud_ecran_titulaire_reseau_repondre_vote(text, uuid, bigint, text, text), cloud_ecran_titulaire_reseau_signalements(text, uuid),
    cloud_ecran_titulaire_reseau_plaintes(text, uuid), cloud_ecran_titulaire_reseau_porter_plainte(text, uuid, uuid, uuid, text[], text, text),
    cloud_ecran_editeur_reseau_dossiers(text, int, int), cloud_ecran_editeur_reseau_decider(text, bigint, text, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_adherer_reseau(text, uuid, text, text),
    cloud_ecran_titulaire_reseau_membres(text, uuid, uuid), cloud_ecran_titulaire_reseau_votes(text, uuid),
    cloud_ecran_titulaire_reseau_proposer_vote(text, uuid, uuid, text, uuid, text, text, text, text), cloud_ecran_titulaire_reseau_voter(text, uuid, bigint, text, text),
    cloud_ecran_titulaire_reseau_repondre_vote(text, uuid, bigint, text, text), cloud_ecran_titulaire_reseau_signalements(text, uuid),
    cloud_ecran_titulaire_reseau_plaintes(text, uuid), cloud_ecran_titulaire_reseau_porter_plainte(text, uuid, uuid, uuid, text[], text, text),
    cloud_ecran_editeur_reseau_dossiers(text, int, int), cloud_ecran_editeur_reseau_decider(text, bigint, text, text, text) TO pharma_cloud_ecrans;
