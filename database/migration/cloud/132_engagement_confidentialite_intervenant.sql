-- =====================================================================
-- 132 -- Engagement de confidentialité de l'intervenant technique, version 1 (lot « export », décision du titulaire du 2026-12-13).
--   Le technicien (compte « technicien » du script 106) accepte l'engagement dans « Mes interventions » :
--     * engagement_intervenant_version : texte GABARIT de chaque version (version, texte, empreinte SHA-256 du gabarit, date de publication) ;
--       ajout seul ; la version 1 est insérée par ce script (texte de docs/engagement-confidentialite-intervenant.md, sans les points juriste
--       ni la case à cocher, paragraphes dépliés) ; rejouable ; une version déjà publiée ne change jamais (autre texte : nouvelle version) ;
--     * engagement_intervenant_acceptation : une acceptation par compte et par version, en ajout seul (jamais modifiée ni effacée) : compte,
--       version, société déclarée, TEXTE EXACT accepté (gabarit rempli), empreinte SHA-256 de ce texte, date, adresse si le portail la donne.
--   Signature électronique simple (loi 26-02) : l'acceptation est LIÉE À L'EMPREINTE du texte exact accepté. Le serveur remplit lui-même le
--   gabarit ([nom et prénom] = nom du compte ; [société] = société saisie par le technicien, le compte n'en a pas ; [n°] = version ;
--   « le [date et heure] » = « à la date et à l'heure enregistrées par le serveur central lors de l'acceptation », la date exacte étant celle
--   de l'acceptation), le normalise (fins de ligne LF, espaces de fin de ligne retirés, plus d'une ligne vide de suite ramenée à une, espaces
--   et lignes vides de début et de fin retirés ; rien d'autre : ni casse, ni accents) puis calcule le SHA-256 de son UTF-8. Le formulaire renvoie
--   l'empreinte du texte affiché : une différence est refusée (« texte_change »).
--   Tant que la version en vigueur (la plus haute) n'est pas acceptée : le technicien n'ouvre AUCUNE fonction cloud_ecran_techinter_* (la
--   fonction de session cloud_ecran_technicien refuse, 42501 ; l'ancienne devient cloud_ecran_technicien_session, utilisée par les seules
--   fonctions de l'engagement) ET l'éditeur ne peut pas lui affecter d'intervention (cloud_ecran_matinter_affecter : statut « engagement »,
--   contrôle avant le code). L'éditeur voit pour chaque technicien actif la version acceptée et la date (cloud_ecran_engagement_techniciens).
--   Journal des accès : lecture du texte, acceptation, refus (sans texte saisi : version et début de l'empreinte seulement).
--   Rejeu : dans l'ordre 106 puis 132 (106 rejoué APRÈS 132 garde les définitions du 132 : garde de rejeu du 106).
--   Retour : retour/132_engagement_confidentialite_intervenant_retour.sql (refusé s'il reste une acceptation : ce sont des preuves).
--   Prérequis : 106. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_ecran_technicien(text)') IS NULL OR to_regprocedure('public.cloud_ecran_matinter_affecter(text,bigint,uuid,text)') IS NULL THEN
        RAISE EXCEPTION 'Script 106 exigé avant 132. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Normalisation, empreinte, remplissage du gabarit ----
CREATE OR REPLACE FUNCTION cloud_engagement_normaliser(p_texte text) RETURNS text
LANGUAGE sql IMMUTABLE SET search_path = pg_catalog, pg_temp AS $$
    SELECT btrim(regexp_replace(regexp_replace(replace(replace(p_texte, E'\r\n', E'\n'), E'\r', E'\n'), '[ \t]+(?=\n|$)', '', 'g'), E'\n{3,}', E'\n\n', 'g'), E' \n\t')
$$;

CREATE OR REPLACE FUNCTION cloud_engagement_empreinte(p_texte text) RETURNS text
LANGUAGE sql IMMUTABLE SET search_path = pg_catalog, public, pg_temp AS $$
    SELECT encode(sha256(convert_to(public.cloud_engagement_normaliser(p_texte), 'UTF8')), 'hex')
$$;

-- Gabarit rempli (normalisé) : nom du compte, société, version ; la date est celle de l'enregistrement de l'acceptation
CREATE OR REPLACE FUNCTION cloud_engagement_remplir(p_gabarit text, p_nom text, p_societe text, p_version integer) RETURNS text
LANGUAGE sql IMMUTABLE SET search_path = pg_catalog, public, pg_temp AS $$
    SELECT public.cloud_engagement_normaliser(
        replace(replace(replace(replace(p_gabarit, '[nom et prénom]', btrim(p_nom)), '[société]', btrim(p_societe)),
                        'le [date et heure]', 'à la date et à l''heure enregistrées par le serveur central lors de l''acceptation'),
                '[n°]', p_version::text))
$$;

-- Société déclarée : 2 à 120 caractères, ni caractère de contrôle, ni < > [ ]
CREATE OR REPLACE FUNCTION cloud_engagement_societe_valide(p_societe text) RETURNS boolean
LANGUAGE sql IMMUTABLE SET search_path = pg_catalog, pg_temp AS $$
    SELECT p_societe IS NOT NULL AND char_length(btrim(p_societe)) BETWEEN 2 AND 120 AND p_societe !~ '[[:cntrl:]<>]'
           AND position('[' IN p_societe) = 0 AND position(']' IN p_societe) = 0
$$;

-- ---- 2. Tables (ajout seul, aucun droit direct) ----
CREATE OR REPLACE FUNCTION cloud_engagement_ajout_seul() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    RAISE EXCEPTION '% : ajout seul (script 132) ; une version publiée et une acceptation ne changent jamais', TG_TABLE_NAME;
END $$;

CREATE TABLE IF NOT EXISTS engagement_intervenant_version (
    version     integer     PRIMARY KEY CONSTRAINT ck_engagement_version_numero CHECK (version >= 1),
    texte       text        NOT NULL CONSTRAINT ck_engagement_version_texte CHECK (char_length(texte) BETWEEN 500 AND 20000 AND texte = cloud_engagement_normaliser(texte)),
    empreinte   text        NOT NULL CONSTRAINT ck_engagement_version_empreinte CHECK (empreinte ~ '^[0-9a-f]{64}$' AND empreinte = cloud_engagement_empreinte(texte)),
    publiee_le  timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE engagement_intervenant_version IS 'Script 132 : versions de l''engagement de confidentialité de l''intervenant (texte gabarit, empreinte SHA-256 du gabarit, date de publication) ; ajout seul ; aucun droit direct.';

CREATE TABLE IF NOT EXISTS engagement_intervenant_acceptation (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    compte_id   uuid        NOT NULL REFERENCES compte_distant (id),
    version     integer     NOT NULL REFERENCES engagement_intervenant_version (version),
    societe     text        NOT NULL CONSTRAINT ck_engagement_acceptation_societe CHECK (cloud_engagement_societe_valide(societe) AND societe = btrim(societe)),
    texte       text        NOT NULL CONSTRAINT ck_engagement_acceptation_texte CHECK (char_length(texte) BETWEEN 500 AND 20000 AND texte = cloud_engagement_normaliser(texte)),
    empreinte   text        NOT NULL CONSTRAINT ck_engagement_acceptation_empreinte CHECK (empreinte ~ '^[0-9a-f]{64}$' AND empreinte = cloud_engagement_empreinte(texte)),
    accepte_le  timestamptz NOT NULL DEFAULT now(),
    adresse     text        CONSTRAINT ck_engagement_acceptation_adresse CHECK (adresse ~ '^[0-9A-Fa-f:.%]{2,45}$'),
    CONSTRAINT uq_engagement_acceptation UNIQUE (compte_id, version)
);
COMMENT ON TABLE engagement_intervenant_acceptation IS 'Script 132 : acceptation de l''engagement par un technicien (texte exact accepté et son empreinte SHA-256, date, société déclarée, adresse si connue) ; ajout seul ; aucun droit direct.';

DO $gardes$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['engagement_intervenant_version', 'engagement_intervenant_acceptation'] LOOP
        EXECUTE format('DROP TRIGGER IF EXISTS trg_%s_ajout_seul ON %I', t, t);
        EXECUTE format('CREATE TRIGGER trg_%s_ajout_seul BEFORE UPDATE OR DELETE ON %I FOR EACH ROW EXECUTE FUNCTION cloud_engagement_ajout_seul()', t, t);
        EXECUTE format('DROP TRIGGER IF EXISTS trg_%s_non_vidable ON %I', t, t);
        EXECUTE format('CREATE TRIGGER trg_%s_non_vidable BEFORE TRUNCATE ON %I FOR EACH STATEMENT EXECUTE FUNCTION cloud_engagement_ajout_seul()', t, t);
    END LOOP;
END $gardes$;

DO $droits$
DECLARE r text; t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['engagement_intervenant_version', 'engagement_intervenant_acceptation'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', t);
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
                EXECUTE format('REVOKE ALL ON %I FROM %I', t, r);
            END IF;
        END LOOP;
    END LOOP;
    EXECUTE 'REVOKE ALL ON SEQUENCE engagement_intervenant_acceptation_id_seq FROM PUBLIC';
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON SEQUENCE engagement_intervenant_acceptation_id_seq FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- ---- 3. Version 1 (rejouable ; jamais modifiée une fois publiée) ----
DO $v1$
DECLARE
    v_texte text := cloud_engagement_normaliser($texte$Engagement de confidentialité de l'intervenant technique — version 1

Je soussigné(e), [nom et prénom], intervenant pour le compte de [société], agréé(e) par l'éditeur de Tracodex, m'engage ainsi pour toute intervention sur le matériel ou les logiciels d'une officine équipée de Tracodex.

1. Objet. Je n'interviens que pour la mission décrite dans l'intervention qui m'est affectée : réparation, remplacement, installation ou mise à jour. Je ne fais rien d'autre sur le poste ou le serveur de l'officine.

2. Données de l'officine. Les données présentes sur le matériel appartiennent à l'officine, responsable de leur traitement au sens de la loi n° 18-07 du 10 juin 2018. Elles comprennent des données de santé, que cette loi classe parmi les données sensibles (article 3). Je m'interdis :
- de consulter ces données au-delà de ce qu'exige strictement la mission ;
- de les copier, exporter, photographier, transmettre ou emporter, sur quelque support que ce soit ;
- de me connecter à la base de données, ou d'utiliser un compte autre que le compte d'intervention fourni pour cette mission.

Conformément à l'article 41 de la loi n° 18-07, je ne traite ces données que sur instruction du responsable du traitement, sauf obligation légale.

3. Comptes et mots de passe. Je n'utilise que le compte d'intervention temporaire ouvert par le titulaire. Je ne demande jamais le mot de passe personnel du titulaire ou d'un employé, ni celui de la base de données. Si l'on me le donne, je ne l'utilise pas et je le signale.

4. Supports de données. Je ne retire et je n'emporte aucun disque, aucune clé ni aucun matériel contenant des données sans l'accord écrit du titulaire. Si un disque est remplacé, l'ancien reste à l'officine, ou il est détruit selon la procédure de l'éditeur, en présence du titulaire.

5. Traces. Je suis informé(e) que mon intervention est journalisée, notamment au carnet des opérations prévu par l'article 41 bis 3 de la loi n° 18-07 : ouverture et fermeture du compte d'intervention, connexions à la base de données, arrêt des services, copies du dossier des données. Le titulaire, et l'éditeur s'il m'a affecté l'intervention, reçoivent un rapport.

6. Incident. Si je constate ou provoque un accès anormal aux données (copie, perte, vol, intrusion), je préviens immédiatement le titulaire et l'éditeur.

7. Secret professionnel et durée. Je suis tenu(e) au secret professionnel sur tout ce dont j'ai eu connaissance, pendant mes interventions et après celles-ci, sans limite de durée (article 40 de la loi n° 18-07).

8. Sanctions. Je suis informé(e) que tout manquement peut entraîner le retrait de mon agrément et une action en responsabilité. Il peut aussi m'exposer aux sanctions pénales de la loi n° 18-07, notamment :
- l'article 60, pour qui laisse des personnes non habilitées accéder aux données ;
- l'article 69, pour qui, même par négligence, cause ou facilite l'usage abusif ou frauduleux des données, ou les communique à des tiers non habilités.

La tentative est punie comme l'infraction elle-même (article 73), et les peines sont doublées en cas de récidive (article 74). La révélation d'un secret confié dans le cadre de la santé relève en outre de l'article 301 du code pénal.

Accepté le [date et heure], pour la version [n°] du présent engagement.$texte$);
    v_existante text;
BEGIN
    SELECT e.texte INTO v_existante FROM engagement_intervenant_version e WHERE e.version = 1;
    IF NOT FOUND THEN
        INSERT INTO engagement_intervenant_version (version, texte, empreinte) VALUES (1, v_texte, cloud_engagement_empreinte(v_texte));
    ELSIF v_existante <> v_texte THEN
        RAISE EXCEPTION 'La version 1 de l''engagement est déjà publiée avec un autre texte : elle ne change jamais, publiez une nouvelle version. Rien n''a été modifié.';
    END IF;
END $v1$;

-- ---- 4. Fonctions internes ----
-- Version en vigueur : la plus haute
CREATE OR REPLACE FUNCTION cloud_engagement_version_en_vigueur() RETURNS integer
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT max(e.version) FROM engagement_intervenant_version e
$$;

-- Vrai si ce compte a accepté la version en vigueur
CREATE OR REPLACE FUNCTION cloud_engagement_a_jour(p_compte uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM engagement_intervenant_acceptation a WHERE a.compte_id = p_compte AND a.version = cloud_engagement_version_en_vigueur())
$$;

-- Session ouverte d'un technicien, SANS le contrôle de l'engagement (fonctions de l'engagement seulement) ; corps du 106
CREATE OR REPLACE FUNCTION cloud_ecran_technicien_session(p_empreinte_jeton text, OUT session_id bigint, OUT compte_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_session_ouverte(p_empreinte_jeton);
    IF v.role <> 'technicien' THEN
        RAISE EXCEPTION 'écran réservé au technicien' USING ERRCODE = '42501';
    END IF;
    session_id := v.session_id; compte_id := v.compte_id;
END $$;

-- Session d'un technicien (106) : désormais seulement s'il a accepté la version en vigueur de l'engagement ; sinon erreur 42501
CREATE OR REPLACE FUNCTION cloud_ecran_technicien(p_empreinte_jeton text, OUT session_id bigint, OUT compte_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_technicien_session(p_empreinte_jeton);
    IF NOT cloud_engagement_a_jour(v.compte_id) THEN
        RAISE EXCEPTION 'engagement de confidentialité de l''intervenant non accepté' USING ERRCODE = '42501';
    END IF;
    session_id := v.session_id; compte_id := v.compte_id;
END $$;

-- ---- 5. Écrans du technicien : l'engagement ----
-- État : version en vigueur (n°, publication, empreinte du gabarit), nom du compte, à jour ou non, dernière acceptation (version, date, empreinte,
-- société, texte exact). Une ligne ; non journalisé (appelé à chaque page « Mes interventions »).
CREATE OR REPLACE FUNCTION cloud_ecran_techengagement_etat(p_empreinte_jeton text)
RETURNS TABLE (version integer, publiee_le timestamptz, empreinte_gabarit text, nom text, a_jour boolean, acceptee_version integer,
               acceptee_le timestamptz, acceptee_empreinte text, acceptee_societe text, acceptee_texte text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_technicien_session(p_empreinte_jeton);
    RETURN QUERY
        SELECT e.version, e.publiee_le, e.empreinte, c.nom, cloud_engagement_a_jour(c.id), a.version, a.accepte_le, a.empreinte, a.societe, a.texte
        FROM engagement_intervenant_version e
             JOIN compte_distant c ON c.id = v.compte_id
             LEFT JOIN LATERAL (SELECT x.version, x.accepte_le, x.empreinte, x.societe, x.texte FROM engagement_intervenant_acceptation x
                                WHERE x.compte_id = c.id ORDER BY x.version DESC LIMIT 1) a ON true
        WHERE e.version = cloud_engagement_version_en_vigueur();
END $$;

-- Texte à afficher : gabarit de la version en vigueur rempli (nom du compte, société saisie, version) et son empreinte.
-- Statuts : ok, aucune (aucune version publiée), deja (version en vigueur déjà acceptée), societe.
CREATE OR REPLACE FUNCTION cloud_ecran_techengagement_texte(p_empreinte_jeton text, p_societe text)
RETURNS TABLE (statut text, version integer, texte text, empreinte text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; e record; v_nom text; v_texte text; v_societe text := btrim(coalesce(p_societe, ''));
BEGIN
    SELECT * INTO v FROM cloud_ecran_technicien_session(p_empreinte_jeton);
    SELECT x.version, x.texte INTO e FROM engagement_intervenant_version x WHERE x.version = cloud_engagement_version_en_vigueur();
    SELECT c.nom INTO v_nom FROM compte_distant c WHERE c.id = v.compte_id;
    r := CASE WHEN e.version IS NULL THEN 'aucune'
              WHEN cloud_engagement_a_jour(v.compte_id) THEN 'deja'
              WHEN NOT cloud_engagement_societe_valide(v_societe) THEN 'societe' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'technicien_engagement_texte', 'refus', r);
        RETURN QUERY SELECT r, NULL::integer, NULL::text, NULL::text; RETURN;
    END IF;
    v_texte := cloud_engagement_remplir(e.texte, v_nom, v_societe, e.version);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'technicien_engagement_texte', 'ok', 'v' || e.version);
    RETURN QUERY SELECT 'ok'::text, e.version, v_texte, cloud_engagement_empreinte(v_texte);
END $$;

-- Acceptation. Le serveur recalcule le texte exact (gabarit de la version en vigueur + nom du compte + société + version) et son SHA-256 ;
-- l'empreinte renvoyée par le formulaire doit être la même. Statuts : ok, version (pas la version en vigueur), deja, societe, texte_change.
CREATE OR REPLACE FUNCTION cloud_ecran_techengagement_accepter(p_empreinte_jeton text, p_version integer, p_societe text, p_empreinte text, p_adresse text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; e record; v_nom text; v_texte text; v_empreinte text; v_societe text := btrim(coalesce(p_societe, ''));
        v_adresse text := CASE WHEN p_adresse ~ '^[0-9A-Fa-f:.%]{2,45}$' THEN p_adresse END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_technicien_session(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('engagement_acceptation:' || v.compte_id::text, 0));
    SELECT x.version, x.texte INTO e FROM engagement_intervenant_version x WHERE x.version = cloud_engagement_version_en_vigueur();
    SELECT c.nom INTO v_nom FROM compte_distant c WHERE c.id = v.compte_id;
    IF e.version IS NOT NULL THEN
        v_texte := cloud_engagement_remplir(e.texte, v_nom, v_societe, e.version);
        v_empreinte := cloud_engagement_empreinte(v_texte);
    END IF;
    r := CASE WHEN e.version IS NULL OR p_version IS DISTINCT FROM e.version THEN 'version'
              WHEN cloud_engagement_a_jour(v.compte_id) THEN 'deja'
              WHEN NOT cloud_engagement_societe_valide(v_societe) THEN 'societe'
              WHEN p_empreinte IS NULL OR p_empreinte !~ '^[0-9a-f]{64}$' OR p_empreinte <> v_empreinte THEN 'texte_change' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'technicien_engagement', 'refus', r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO engagement_intervenant_acceptation (compte_id, version, societe, texte, empreinte, adresse)
    VALUES (v.compte_id, e.version, v_societe, v_texte, v_empreinte, v_adresse);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'technicien_engagement', 'ok', 'v' || e.version || ':' || left(v_empreinte, 12));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 6. Écrans de l'éditeur ----
-- Techniciens actifs avec leur engagement : version en vigueur, version acceptée (la plus haute), date, à jour ou non
CREATE OR REPLACE FUNCTION cloud_ecran_engagement_techniciens(p_empreinte_jeton text)
RETURNS TABLE (id uuid, nom text, version_en_vigueur integer, acceptee_version integer, acceptee_le timestamptz, a_jour boolean)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT c.id, c.nom, cloud_engagement_version_en_vigueur(), a.version, a.accepte_le, cloud_engagement_a_jour(c.id)
        FROM compte_distant c
             LEFT JOIN LATERAL (SELECT x.version, x.accepte_le FROM engagement_intervenant_acceptation x WHERE x.compte_id = c.id ORDER BY x.version DESC LIMIT 1) a ON true
        WHERE c.role = 'technicien' AND c.actif ORDER BY lower(c.nom), c.id;
END $$;

-- Affectation (106) : un technicien qui n'a pas accepté la version en vigueur de l'engagement ne reçoit rien (statut « engagement », avant le code)
CREATE OR REPLACE FUNCTION cloud_ecran_matinter_affecter(p_empreinte_jeton text, p_intervention bigint, p_technicien uuid, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; x record; v_nom text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT i.id, i.statut, i.officine_id INTO x FROM materiel_intervention i WHERE i.id = p_intervention FOR UPDATE;
    IF p_technicien IS NOT NULL THEN SELECT c.nom INTO v_nom FROM compte_distant c WHERE c.id = p_technicien AND c.role = 'technicien' AND c.actif; END IF;
    r := CASE WHEN x.id IS NULL THEN 'inconnu'
              WHEN x.statut IN ('terminee', 'annulee') THEN 'fige'
              WHEN p_technicien IS NOT NULL AND v_nom IS NULL THEN 'technicien'
              WHEN p_technicien IS NOT NULL AND NOT cloud_engagement_a_jour(p_technicien) THEN 'engagement' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_intervention', 'refus', 'affecter:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE materiel_intervention i SET technicien_id = p_technicien, statut = CASE WHEN i.statut = 'ouverte' THEN 'prise_en_charge' ELSE i.statut END,
           pris_le = coalesce(i.pris_le, now()), modifie_le = now()
    WHERE i.id = p_intervention;
    PERFORM cloud_materiel_intervention_suivre(p_intervention, v.compte_id, 'affectee',
        CASE WHEN v_nom IS NULL THEN 'prise en charge par l''éditeur' ELSE 'affectée à ' || v_nom END);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, x.officine_id, 'materiel_intervention', 'ok', 'affectee:' || p_intervention);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 7. Droits : internes à personne ; écrans pour les fonctions des écrans seulement ----
DO $droits_fonctions$
DECLARE f text; r text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_engagement_normaliser(text)', 'cloud_engagement_empreinte(text)', 'cloud_engagement_remplir(text,text,text,integer)',
                             'cloud_engagement_societe_valide(text)', 'cloud_engagement_ajout_seul()', 'cloud_engagement_version_en_vigueur()',
                             'cloud_engagement_a_jour(uuid)', 'cloud_ecran_technicien_session(text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM %I', f, r); END IF;
        END LOOP;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_ecran_techengagement_etat(text)', 'cloud_ecran_techengagement_texte(text,text)',
                             'cloud_ecran_techengagement_accepter(text,integer,text,text,text)', 'cloud_ecran_engagement_techniciens(text)',
                             'cloud_ecran_matinter_affecter(text,bigint,uuid,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f); END IF;
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_ecran_technicien(text) IS 'Session ouverte d''un compte technicien (script 106) qui a accepté la version en vigueur de l''engagement de confidentialité (script 132), sinon erreur 42501.';
COMMENT ON FUNCTION cloud_ecran_technicien_session(text) IS 'Script 132 : session ouverte d''un technicien sans le contrôle de l''engagement (fonctions de l''engagement seulement) ; interne.';
COMMENT ON FUNCTION cloud_ecran_matinter_affecter(text, bigint, uuid, text) IS 'Affectation d''une intervention (106) ; refusée (« engagement ») pour un technicien qui n''a pas accepté la version en vigueur de l''engagement (132).';
