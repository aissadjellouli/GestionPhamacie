-- =====================================================================
-- 113 — Version légère, étape 1, sous-lot 1f : lien sécurisé de première demande et pièce chiffrée (« go 1f » du titulaire, 2026-12-10)
--
-- Décisions B8 (b) et B9 (b), précisées le 2026-12-10 :
--   * L'éditeur crée un lien (jeton de 256 bits tiré par les écrans, seule son empreinte SHA-256 est gardée) lié à une adresse : 7 jours,
--     usage unique, annulable. Les écrans envoient deux courriels séparés (le lien, puis le code à 6 chiffres) ; ni le jeton ni le code ne sont
--     gardés en clair (le service patient reçoit leurs empreintes par la file du relais).
--   * La demande (version légère ou complète) arrive par la RELÈVE du central (le central tire, rien n'est poussé vers lui). La photo de
--     l'agrément arrive CHIFFRÉE pour la clé de l'éditeur (enveloppe ECIES P-256) ; elle reste chiffrée ici, n'est ouverte qu'aux écrans
--     de l'éditeur, avec un code de confirmation, et chaque lecture est notée.
--   * Annulation : l'annulation l'emporte ; une demande d'un lien annulé est refusée à la réception.
--   * Version complète : « suite commerciale » seulement ; version légère : création pré-remplie de l'officine (une seule transaction).
--   * Aucune purge automatique des demandes ni des pièces : effacement au choix de l'éditeur (B9), avec code, motif et journal.
-- Tables : demande_cle_editeur, demande_lien, demande_premiere, demande_piece (RLS, aucun droit direct). File du relais : types
-- « demande_lien » et « demande_lien_annule ». Idempotent. Retour arrière : retour/113_version_legere_demandes_retour.sql.
-- Prérequis : 001 à 112.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_ecran_legere_creer(text,text,text,text,boolean,text,text,text,text,integer,text,text,text,text,text)') IS NULL
       OR to_regclass('public.patient_relais_file') IS NULL OR to_regprocedure('public.cloud_ecran_titulaire_legere_etats(text)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 091, 110 et 112 exigés avant 113. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- Tables ----
CREATE TABLE IF NOT EXISTS demande_cle_editeur (
    cle_id      text        PRIMARY KEY CONSTRAINT ck_demande_cle_id CHECK (cle_id ~ '^[0-9a-f]{16}$'),
    publique    text        NOT NULL CONSTRAINT ck_demande_cle_publique CHECK (publique ~ '^[A-Za-z0-9_-]{87}$'),
    creee_le    timestamptz NOT NULL DEFAULT now(),
    active      boolean     NOT NULL DEFAULT true,
    retiree_le  timestamptz
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_demande_cle_active ON demande_cle_editeur ((true)) WHERE active;
COMMENT ON TABLE demande_cle_editeur IS 'Script 113 : clé PUBLIQUE de l''éditeur pour chiffrer la photo de la pièce dans le navigateur (une seule active) ; la clé privée n''est jamais en base.';

CREATE TABLE IF NOT EXISTS demande_lien (
    id            uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    jeton_sha256  bytea       NOT NULL UNIQUE CONSTRAINT ck_demande_lien_jeton CHECK (octet_length(jeton_sha256) = 32),
    email         text        NOT NULL CONSTRAINT ck_demande_lien_email CHECK (length(email) <= 254 AND email ~ '^[^@[:space:]]+@[^@[:space:]]+\.[^@[:space:]]+$'),
    indice        text        NOT NULL CONSTRAINT ck_demande_lien_indice CHECK (length(indice) BETWEEN 1 AND 80),
    cle_id        text        NOT NULL REFERENCES demande_cle_editeur (cle_id),
    cree_par      uuid        NOT NULL REFERENCES compte_distant (id),
    cree_le       timestamptz NOT NULL DEFAULT now(),
    expire_le     timestamptz NOT NULL,
    etat          text        NOT NULL DEFAULT 'actif' CONSTRAINT ck_demande_lien_etat CHECK (etat IN ('actif', 'utilise', 'annule', 'expire', 'bloque')),
    motif         text        NOT NULL,
    change_le     timestamptz NOT NULL DEFAULT now(),
    envoi_lien    text        CONSTRAINT ck_demande_lien_envoi_lien CHECK (envoi_lien IN ('ok', 'echec', 'sans_reglage')),
    envoi_code    text        CONSTRAINT ck_demande_lien_envoi_code CHECK (envoi_code IN ('ok', 'echec', 'sans_reglage'))
);
COMMENT ON TABLE demande_lien IS 'Script 113 : lien de première demande créé par l''éditeur (empreinte du jeton seulement, 7 jours, usage unique, annulable) ; adresse du destinataire pour les deux courriels.';

CREATE TABLE IF NOT EXISTS demande_premiere (
    id                    uuid        PRIMARY KEY,
    lien_id               uuid        NOT NULL UNIQUE REFERENCES demande_lien (id),
    formule               text        NOT NULL CONSTRAINT ck_demande_formule CHECK (formule IN ('legere', 'complete')),
    officine_nom          text        NOT NULL CONSTRAINT ck_demande_officine_nom CHECK (length(officine_nom) BETWEEN 2 AND 120),
    adresse               text        NOT NULL CONSTRAINT ck_demande_adresse CHECK (length(adresse) BETWEEN 5 AND 300),
    wilaya_code           text        NOT NULL CONSTRAINT ck_demande_wilaya CHECK (wilaya_code ~ '^[0-9]{2}$'),
    commune_id            integer,
    telephone             text        NOT NULL CONSTRAINT ck_demande_telephone CHECK (telephone ~ '^\+?[0-9]{8,15}$'),
    titulaire_nom         text        NOT NULL CONSTRAINT ck_demande_titulaire CHECK (length(titulaire_nom) BETWEEN 2 AND 120),
    titulaire_telephone   text        CONSTRAINT ck_demande_titulaire_tel CHECK (titulaire_telephone IS NULL OR titulaire_telephone ~ '^\+?[0-9]{8,15}$'),
    agrement              text        NOT NULL CONSTRAINT ck_demande_agrement CHECK (length(agrement) BETWEEN 3 AND 40 AND agrement !~ '[[:cntrl:]]'),
    email                 text        NOT NULL,
    version_consentement  text        NOT NULL CONSTRAINT ck_demande_version CHECK (version_consentement ~ '^[A-Za-z0-9._-]{1,20}$'),
    recue_le              timestamptz NOT NULL DEFAULT now(),
    etat                  text        NOT NULL DEFAULT 'recue' CONSTRAINT ck_demande_etat CHECK (etat IN ('recue', 'legere_creee', 'suite_commerciale', 'refusee')),
    decision_motif        text,
    decide_par            uuid        REFERENCES compte_distant (id),
    decide_le             timestamptz,
    officine_id           uuid        REFERENCES officine (id)
);
CREATE INDEX IF NOT EXISTS ix_demande_premiere_recue ON demande_premiere (recue_le DESC);
COMMENT ON TABLE demande_premiere IS 'Script 113 : première demande reçue par la relève (champs de l''officine et du titulaire, aucun texte libre) ; une par lien ; effacée au choix de l''éditeur.';

CREATE TABLE IF NOT EXISTS demande_piece (
    demande_id  uuid        PRIMARY KEY REFERENCES demande_premiere (id) ON DELETE CASCADE,
    cle_id      text        NOT NULL,
    enveloppe   bytea       NOT NULL CONSTRAINT ck_demande_piece_taille CHECK (octet_length(enveloppe) BETWEEN 119 AND 5243004),
    empreinte   text        NOT NULL CONSTRAINT ck_demande_piece_empreinte CHECK (empreinte ~ '^[0-9a-f]{64}$'),
    recue_le    timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE demande_piece IS 'Script 113 : photo de l''agrément, CHIFFRÉE pour la clé de l''éditeur (jamais en clair ici) ; à part pour que les listes ne lisent jamais d''octets.';

DO $droits$
DECLARE t text; r text;
BEGIN
    FOREACH t IN ARRAY ARRAY['demande_cle_editeur', 'demande_lien', 'demande_premiere', 'demande_piece'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', t);
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON %I FROM %I', t, r); END IF;
        END LOOP;
    END LOOP;
END $droits$;

-- File du relais : deux types de plus (le code n'y passe jamais en clair : son empreinte seulement)
ALTER TABLE patient_relais_file DROP CONSTRAINT IF EXISTS ck_patient_relais_type;
ALTER TABLE patient_relais_file ADD CONSTRAINT ck_patient_relais_type CHECK (type IN
    ('dossier', 'code', 'message', 'sanction', 'sanction_levee', 'effacement', 'activation', 'recours', 'demande_lien', 'demande_lien_annule'));

-- ---- Console (propriétaire seulement, aucun droit accordé) : clé publique de l'éditeur ----
CREATE OR REPLACE FUNCTION cloud_admin_demande_cle_enregistrer(p_cle_id text, p_publique text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF p_cle_id IS NULL OR p_cle_id !~ '^[0-9a-f]{16}$' OR p_publique IS NULL OR p_publique !~ '^[A-Za-z0-9_-]{87}$' THEN RETURN 'format'; END IF;
    IF EXISTS (SELECT 1 FROM demande_cle_editeur WHERE cle_id = p_cle_id AND active) THEN RETURN 'deja_active'; END IF;
    IF EXISTS (SELECT 1 FROM demande_cle_editeur WHERE cle_id = p_cle_id) THEN RETURN 'retiree'; END IF;   -- une clé retirée ne revient jamais
    UPDATE demande_cle_editeur SET active = false, retiree_le = now() WHERE active;
    INSERT INTO demande_cle_editeur (cle_id, publique) VALUES (p_cle_id, p_publique);
    RETURN 'ok';
END $$;

CREATE OR REPLACE FUNCTION cloud_admin_demande_cle_retirer(p_cle_id text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    UPDATE demande_cle_editeur SET active = false, retiree_le = now() WHERE cle_id = p_cle_id AND active;
    RETURN CASE WHEN FOUND THEN 'ok' ELSE 'inconnue' END;
END $$;

CREATE OR REPLACE FUNCTION cloud_admin_demande_cle_active(OUT cle_id text, OUT publique text, OUT creee_le timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT k.cle_id, k.publique, k.creee_le FROM demande_cle_editeur k WHERE k.active;
$$;

-- ---- Relais (pharma_cloud_api) ----

-- Réception d'une demande relevée. Statuts : ok, deja_recu, lien_inconnu, lien_annule, lien_utilise, cle_inconnue, format.
CREATE OR REPLACE FUNCTION cloud_patient_demande_recevoir(p_id uuid, p_lien uuid, p_formule text, p_champs jsonb, p_version text, p_cle_id text,
    p_enveloppe bytea, p_empreinte text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE l demande_lien%ROWTYPE; v_commune integer; v_wilaya text := p_champs ->> 'wilayaCode';
BEGIN
    IF EXISTS (SELECT 1 FROM demande_premiere WHERE id = p_id) THEN RETURN 'deja_recu'; END IF;
    SELECT * INTO l FROM demande_lien WHERE id = p_lien FOR UPDATE;
    IF NOT FOUND THEN RETURN 'lien_inconnu'; END IF;
    IF l.etat = 'annule' THEN RETURN 'lien_annule'; END IF;          -- l'annulation l'emporte (décision du 2026-12-10)
    IF EXISTS (SELECT 1 FROM demande_premiere WHERE lien_id = p_lien) THEN RETURN 'lien_utilise'; END IF;
    IF p_cle_id IS DISTINCT FROM l.cle_id THEN RETURN 'cle_inconnue'; END IF;
    IF p_enveloppe IS NULL OR octet_length(p_enveloppe) NOT BETWEEN 119 AND 5243004 OR get_byte(p_enveloppe, 0) <> 1
       OR encode(substring(p_enveloppe FROM 2 FOR 8), 'hex') <> l.cle_id OR p_empreinte IS DISTINCT FROM encode(sha256(p_enveloppe), 'hex') THEN
        RETURN 'format';
    END IF;
    -- Commune gardée seulement si elle existe dans cette wilaya (sinon l'éditeur la choisit à la création)
    IF coalesce(p_champs ->> 'communeId', '') ~ '^[0-9]{1,9}$' THEN
        SELECT c.id INTO v_commune FROM ref_commune c WHERE c.id = (p_champs ->> 'communeId')::integer AND c.wilaya_code = v_wilaya;
    END IF;
    BEGIN
        INSERT INTO demande_premiere (id, lien_id, formule, officine_nom, adresse, wilaya_code, commune_id, telephone, titulaire_nom, titulaire_telephone,
                                      agrement, email, version_consentement)
        VALUES (p_id, p_lien, p_formule, btrim(p_champs ->> 'officineNom'), btrim(p_champs ->> 'adresse'), v_wilaya, v_commune, p_champs ->> 'telephone',
                btrim(p_champs ->> 'titulaireNom'), nullif(p_champs ->> 'titulaireTelephone', ''), btrim(p_champs ->> 'pieceNumero'), l.email, p_version);
        IF p_champs ->> 'pieceNature' IS DISTINCT FROM 'agrement' THEN RAISE EXCEPTION 'nature' USING ERRCODE = '23514'; END IF;
    EXCEPTION WHEN check_violation OR not_null_violation OR invalid_text_representation THEN
        RETURN 'format';
    END;
    INSERT INTO demande_piece (demande_id, cle_id, enveloppe, empreinte) VALUES (p_id, p_cle_id, p_enveloppe, p_empreinte);
    UPDATE demande_lien SET etat = 'utilise', change_le = now() WHERE id = p_lien;
    RETURN 'ok';
END $$;

CREATE OR REPLACE FUNCTION cloud_patient_demande_lien_bloque(p_lien uuid) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    UPDATE demande_lien SET etat = 'bloque', change_le = now() WHERE id = p_lien AND etat = 'actif';
    RETURN CASE WHEN FOUND THEN 'ok' WHEN EXISTS (SELECT 1 FROM demande_lien WHERE id = p_lien) THEN 'deja' ELSE 'lien_inconnu' END;
END $$;

-- Liens échus : état « expire » (aucune demande ni pièce effacée : effacement au choix de l'éditeur)
CREATE OR REPLACE FUNCTION cloud_demande_purger() RETURNS integer
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE n integer;
BEGIN
    UPDATE demande_lien SET etat = 'expire', change_le = now() WHERE etat = 'actif' AND expire_le < now();
    GET DIAGNOSTICS n = ROW_COUNT;
    RETURN n;
END $$;

-- ---- Écrans de l'éditeur (pharma_cloud_ecrans) ----

-- Création d'un lien. Les écrans tirent le jeton et le code, et n'envoient ici que leurs empreintes. Refus : email, indice, format,
-- sans_cle (aucune clé de l'éditeur enregistrée), motif, statuts du code.
-- Le n° du lien est tiré par les écrans : l'empreinte du code (EmpreinteCodeDemandeV1) en dépend et se calcule avant l'appel. Rend aussi
-- l'identifiant de la clé active, dont le début part dans le courriel du code (empreinte vérifiée par la page publique).
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_lien_creer(text, text, text, text, text, text, text);
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_lien_creer(p_empreinte_jeton text, p_empreinte_code text, p_motif text, p_email text,
    p_lien uuid, p_jeton_sha256 text, p_code_empreinte text, p_indice text)
RETURNS TABLE (statut text, lien uuid, expire_le timestamptz, cle_id text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; k demande_cle_editeur%ROWTYPE; v_id uuid := p_lien; v_fin timestamptz := now() + interval '7 days';
        v_motif text := cloud_ecran_motif(p_motif); v_email text := lower(btrim(coalesce(p_email, ''))); v_indice text := btrim(coalesce(p_indice, ''));
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO k FROM demande_cle_editeur x WHERE x.active;
    r := CASE WHEN length(v_email) > 254 OR v_email !~ '^[^@[:space:]]+@[^@[:space:]]+\.[^@[:space:]]+$' THEN 'email'
              WHEN length(v_indice) NOT BETWEEN 1 AND 80 THEN 'indice'
              WHEN coalesce(p_jeton_sha256, '') !~ '^[0-9a-f]{64}$' OR coalesce(p_code_empreinte, '') !~ '^[0-9a-f]{64}$' OR v_id IS NULL
                   OR EXISTS (SELECT 1 FROM demande_lien x WHERE x.id = v_id) THEN 'format'
              WHEN k.cle_id IS NULL THEN 'sans_cle'
              WHEN v_motif IS NULL THEN 'motif' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_demande_lien', 'refus', r);
        RETURN QUERY SELECT r, NULL::uuid, NULL::timestamptz, NULL::text; RETURN;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_lien', 'refus', r, NULL);
        RETURN QUERY SELECT r, NULL::uuid, NULL::timestamptz, NULL::text; RETURN;
    END IF;
    INSERT INTO demande_lien (id, jeton_sha256, email, indice, cle_id, cree_par, expire_le, motif)
    VALUES (v_id, decode(p_jeton_sha256, 'hex'), v_email, v_indice, k.cle_id, v.compte_id, v_fin, v_motif);
    PERFORM cloud_patient_relais_noter(NULL, NULL, 'demande_lien', jsonb_build_object('lien', v_id, 'jetonEmpreinte', p_jeton_sha256,
        'codeEmpreinte', p_code_empreinte, 'expireLe', v_fin, 'indice', v_indice, 'cleId', k.cle_id, 'clePublique', k.publique));
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_lien', 'ok', 'lien:' || left(v_id::text, 8),
        'lien de première demande créé (7 jours, usage unique) ; motif : ' || v_motif);
    RETURN QUERY SELECT 'ok'::text, v_id, v_fin, k.cle_id;
END $$;

-- Annulation d'un lien actif ou bloqué. Refus : inconnu, deja_utilise, deja_annule, motif, statuts du code.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_lien_annuler(p_empreinte_jeton text, p_empreinte_code text, p_lien uuid, p_motif text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_etat text; v_motif text := cloud_ecran_motif(p_motif);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT l.etat INTO v_etat FROM demande_lien l WHERE l.id = p_lien FOR UPDATE;
    r := CASE WHEN v_etat IS NULL THEN 'inconnu' WHEN v_etat = 'utilise' THEN 'deja_utilise' WHEN v_etat = 'annule' THEN 'deja_annule'
              WHEN v_motif IS NULL THEN 'motif' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_demande_lien_annule', 'refus', r);
        RETURN r;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_lien_annule', 'refus', r, NULL);
        RETURN r;
    END IF;
    UPDATE demande_lien SET etat = 'annule', change_le = now(), motif = motif || ' ; annulé : ' || v_motif WHERE id = p_lien;
    PERFORM cloud_patient_relais_noter(NULL, NULL, 'demande_lien_annule', jsonb_build_object('lien', p_lien));
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_lien_annule', 'ok', 'lien:' || left(p_lien::text, 8),
        'lien de première demande annulé ; motif : ' || v_motif);
    RETURN 'ok';
END $$;

-- Sort des deux courriels du lien (« lien », « code ») : parti, échec, aucun réglage. Jamais l'adresse ni le texte.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_lien_noter_envoi(p_empreinte_jeton text, p_lien uuid, p_quoi text, p_resultat text) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_quoi NOT IN ('lien', 'code') OR p_resultat NOT IN ('ok', 'echec', 'sans_reglage') OR NOT EXISTS (SELECT 1 FROM demande_lien WHERE id = p_lien) THEN RETURN; END IF;
    UPDATE demande_lien SET envoi_lien = CASE WHEN p_quoi = 'lien' THEN p_resultat ELSE envoi_lien END,
                            envoi_code = CASE WHEN p_quoi = 'code' THEN p_resultat ELSE envoi_code END WHERE id = p_lien;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_demande_courriel', CASE WHEN p_resultat = 'ok' THEN 'ok' ELSE 'refus' END,
        p_quoi || ':' || p_resultat);
END $$;

-- Liste des liens (filtre : état ; page de 10 à 100). « transmis » : remis au service patient (accusé du relais).
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_liens(p_empreinte_jeton text, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, indice text, etat text, cree_le timestamptz, expire_le timestamptz, transmis boolean, envoi_lien text, envoi_code text,
               demande uuid)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    WITH f AS (
        SELECT l.id, l.indice, CASE WHEN l.etat = 'actif' AND l.expire_le < now() THEN 'expire' ELSE l.etat END AS etat, l.cree_le, l.expire_le,
               EXISTS (SELECT 1 FROM patient_relais_file q WHERE q.type = 'demande_lien' AND q.charge ->> 'lien' = l.id::text AND q.accuse_le IS NOT NULL) AS transmis,
               l.envoi_lien, l.envoi_code, (SELECT d.id FROM demande_premiere d WHERE d.lien_id = l.id) AS demande
        FROM demande_lien l)
    SELECT count(*) OVER (), f.id, f.indice, f.etat, f.cree_le, f.expire_le, f.transmis, f.envoi_lien, f.envoi_code, f.demande
    FROM f WHERE p_etat IS NULL OR f.etat = p_etat
    ORDER BY f.cree_le DESC, f.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Liste des demandes (filtres : texte sur le nom ou l'agrément, état, formule, wilaya ; page de 10 à 100)
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_legere_demande_liste(text,text,text,text,text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_legere_demande_liste : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_liste(p_empreinte_jeton text, p_texte text, p_etat text, p_formule text, p_wilaya text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, formule text, officine text, agrement text, wilaya_code text, wilaya text, commune text, etat text, recue_le timestamptz,
               piece boolean)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
        v_texte text := nullif(btrim(coalesce(p_texte, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT count(*) OVER (), d.id, d.formule, d.officine_nom, d.agrement, d.wilaya_code, w.nom, c.nom, d.etat, d.recue_le,
           EXISTS (SELECT 1 FROM demande_piece p WHERE p.demande_id = d.id)
    FROM demande_premiere d LEFT JOIN ref_wilaya w ON w.code = d.wilaya_code LEFT JOIN ref_commune c ON c.id = d.commune_id
    WHERE (v_texte IS NULL OR strpos(lower(d.officine_nom), lower(v_texte)) > 0 OR strpos(lower(d.agrement), lower(v_texte)) > 0)
      AND (p_etat IS NULL OR d.etat = p_etat) AND (p_formule IS NULL OR d.formule = p_formule) AND (p_wilaya IS NULL OR d.wilaya_code = p_wilaya)
    ORDER BY d.recue_le DESC, d.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Fiche d'une demande (sans la pièce) : champs saisis par le demandeur, pour la vérification et la création pré-remplie. Lecture notée.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_fiche(p_empreinte_jeton text, p_demande uuid)
RETURNS TABLE (id uuid, formule text, officine text, adresse text, telephone text, wilaya_code text, wilaya text, commune_id integer, commune text,
               agrement text, titulaire_nom text, titulaire_telephone text, email text, version_consentement text, recue_le timestamptz, etat text,
               decision_motif text, decide_le timestamptz, officine_id uuid, piece boolean, piece_octets integer, lien uuid)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF EXISTS (SELECT 1 FROM demande_premiere d WHERE d.id = p_demande) THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_demande_lue', 'ok', 'demande:' || left(p_demande::text, 8));
    END IF;
    RETURN QUERY
    SELECT d.id, d.formule, d.officine_nom, d.adresse, d.telephone, d.wilaya_code, w.nom, d.commune_id, c.nom, d.agrement, d.titulaire_nom,
           d.titulaire_telephone, d.email, d.version_consentement, d.recue_le, d.etat, d.decision_motif, d.decide_le, d.officine_id,
           p.demande_id IS NOT NULL, octet_length(p.enveloppe), d.lien_id
    FROM demande_premiere d LEFT JOIN ref_wilaya w ON w.code = d.wilaya_code LEFT JOIN ref_commune c ON c.id = d.commune_id
    LEFT JOIN demande_piece p ON p.demande_id = d.id
    WHERE d.id = p_demande;
END $$;

-- Lecture de la pièce CHIFFRÉE (code exigé) : déchiffrée par les écrans en mémoire seulement. Statuts : ok, inconnue, sans_piece, statuts du code.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_piece_lire(p_empreinte_jeton text, p_empreinte_code text, p_demande uuid)
RETURNS TABLE (statut text, cle_id text, enveloppe bytea)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; p demande_piece%ROWTYPE;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO p FROM demande_piece x WHERE x.demande_id = p_demande;
    r := CASE WHEN NOT EXISTS (SELECT 1 FROM demande_premiere d WHERE d.id = p_demande) THEN 'inconnue' WHEN p.demande_id IS NULL THEN 'sans_piece' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_demande_piece_lue', 'refus', r);
        RETURN QUERY SELECT r, NULL::text, NULL::bytea; RETURN;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_piece_lue', 'refus', r, NULL);
        RETURN QUERY SELECT r, NULL::text, NULL::bytea; RETURN;
    END IF;
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_piece_lue', 'ok', 'demande:' || left(p_demande::text, 8),
        'photo de l''agrément ouverte par l''éditeur (déchiffrée en mémoire seulement)');
    RETURN QUERY SELECT 'ok'::text, p.cle_id, p.enveloppe;
END $$;

-- Sort de l'ouverture de la pièce : affichee, illisible, type_refuse, cle_absente (jamais le contenu)
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_piece_noter(p_empreinte_jeton text, p_demande uuid, p_resultat text) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_resultat NOT IN ('affichee', 'illisible', 'type_refuse', 'cle_absente') OR NOT EXISTS (SELECT 1 FROM demande_premiere WHERE id = p_demande) THEN RETURN; END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_demande_piece', CASE WHEN p_resultat = 'affichee' THEN 'ok' ELSE 'refus' END,
        left(p_demande::text, 8) || ':' || p_resultat);
END $$;

-- Décision sur une demande reçue : suite_commerciale (version complète seulement) ou refusee. Refus : inconnue, deja_traitee, decision, motif, code.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_decider(p_empreinte_jeton text, p_empreinte_code text, p_demande uuid, p_decision text, p_motif text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; d demande_premiere%ROWTYPE; v_motif text := cloud_ecran_motif(p_motif);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO d FROM demande_premiere x WHERE x.id = p_demande FOR UPDATE;
    r := CASE WHEN d.id IS NULL THEN 'inconnue' WHEN d.etat <> 'recue' THEN 'deja_traitee'
              WHEN p_decision NOT IN ('suite_commerciale', 'refusee') OR (p_decision = 'suite_commerciale' AND d.formule <> 'complete') THEN 'decision'
              WHEN v_motif IS NULL THEN 'motif' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_demande_decision', 'refus', r);
        RETURN r;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_decision', 'refus', r, NULL);
        RETURN r;
    END IF;
    UPDATE demande_premiere SET etat = p_decision, decision_motif = v_motif, decide_par = v.compte_id, decide_le = now() WHERE id = p_demande;
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_decision', 'ok', 'demande:' || left(p_demande::text, 8) || ':' || p_decision,
        'première demande : ' || p_decision || ' ; motif : ' || v_motif);
    RETURN 'ok';
END $$;

-- Sort du courriel de refus au demandeur
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_noter_avis(p_empreinte_jeton text, p_demande uuid, p_resultat text) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_resultat NOT IN ('ok', 'echec', 'sans_reglage') OR NOT EXISTS (SELECT 1 FROM demande_premiere WHERE id = p_demande) THEN RETURN; END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_demande_avis', CASE WHEN p_resultat = 'ok' THEN 'ok' ELSE 'refus' END,
        left(p_demande::text, 8) || ':' || p_resultat);
END $$;

-- Effacement de la pièce seule (la demande reste) ou de la demande entière (pièce comprise ; le lien reste « utilise », preuve de l'usage unique).
-- Refus : inconnue, sans_piece, quoi, motif, code.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_effacer(p_empreinte_jeton text, p_empreinte_code text, p_demande uuid, p_quoi text, p_motif text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_motif text := cloud_ecran_motif(p_motif);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    r := CASE WHEN p_quoi NOT IN ('piece', 'demande') THEN 'quoi'
              WHEN NOT EXISTS (SELECT 1 FROM demande_premiere WHERE id = p_demande) THEN 'inconnue'
              WHEN p_quoi = 'piece' AND NOT EXISTS (SELECT 1 FROM demande_piece WHERE demande_id = p_demande) THEN 'sans_piece'
              WHEN v_motif IS NULL THEN 'motif' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_demande_effacee', 'refus', r);
        RETURN r;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_effacee', 'refus', r, NULL);
        RETURN r;
    END IF;
    IF p_quoi = 'piece' THEN DELETE FROM demande_piece WHERE demande_id = p_demande;
    ELSE DELETE FROM demande_premiere WHERE id = p_demande;
    END IF;
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_effacee', 'ok', 'demande:' || left(p_demande::text, 8) || ':' || p_quoi,
        CASE WHEN p_quoi = 'piece' THEN 'photo de l''agrément effacée' ELSE 'première demande effacée (photo comprise)' END || ' ; motif : ' || v_motif);
    RETURN 'ok';
END $$;

-- Création de l'officine légère depuis une demande « legere » reçue : mêmes contrôles et même code que cloud_ecran_legere_creer (110), puis la
-- demande passe « legere_creee » avec l'officine créée ; une seule transaction. Refus en plus : demande_inconnue, demande_traitee, demande_formule.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_creer(p_empreinte_jeton text, p_empreinte_code text, p_demande uuid, p_motif text, p_agrement text,
    p_rappel_fait boolean, p_nom text, p_adresse text, p_telephone text, p_wilaya text, p_commune integer,
    p_identifiant text, p_nom_titulaire text, p_telephone_titulaire text, p_email_titulaire text, p_empreinte_mdp text)
RETURNS TABLE (statut text, officine uuid, compte uuid)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; d demande_premiere%ROWTYPE; c record; r text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO d FROM demande_premiere x WHERE x.id = p_demande FOR UPDATE;
    r := CASE WHEN d.id IS NULL THEN 'demande_inconnue' WHEN d.etat <> 'recue' THEN 'demande_traitee' WHEN d.formule <> 'legere' THEN 'demande_formule' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_creee', 'refus', r);
        RETURN QUERY SELECT r, NULL::uuid, NULL::uuid; RETURN;
    END IF;
    SELECT * INTO c FROM cloud_ecran_legere_creer(p_empreinte_jeton, p_empreinte_code, p_motif, p_agrement, p_rappel_fait, p_nom, p_adresse, p_telephone,
        p_wilaya, p_commune, p_identifiant, p_nom_titulaire, p_telephone_titulaire, p_email_titulaire, p_empreinte_mdp);
    IF c.statut = 'ok' THEN
        UPDATE demande_premiere SET etat = 'legere_creee', officine_id = c.officine, decide_par = v.compte_id, decide_le = now(),
                                    decision_motif = 'officine légère créée' WHERE id = p_demande;
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, c.officine, 'legere_demande_decision', 'ok', 'demande:' || left(p_demande::text, 8) || ':legere_creee');
    END IF;
    RETURN QUERY SELECT c.statut, c.officine, c.compte;
END $$;

-- ---- Droits ----
DO $fonctions$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_admin_demande_cle_enregistrer(text,text)', 'cloud_admin_demande_cle_retirer(text)', 'cloud_admin_demande_cle_active()',
                             'cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text)', 'cloud_patient_demande_lien_bloque(uuid)', 'cloud_demande_purger()',
                             'cloud_ecran_legere_demande_lien_creer(text,text,text,text,uuid,text,text,text)', 'cloud_ecran_legere_demande_lien_annuler(text,text,uuid,text)',
                             'cloud_ecran_legere_demande_lien_noter_envoi(text,uuid,text,text)', 'cloud_ecran_legere_demande_liens(text,text,integer,integer)',
                             'cloud_ecran_legere_demande_liste(text,text,text,text,text,integer,integer)', 'cloud_ecran_legere_demande_fiche(text,uuid)',
                             'cloud_ecran_legere_demande_piece_lire(text,text,uuid)', 'cloud_ecran_legere_demande_piece_noter(text,uuid,text)',
                             'cloud_ecran_legere_demande_decider(text,text,uuid,text,text)', 'cloud_ecran_legere_demande_noter_avis(text,uuid,text)',
                             'cloud_ecran_legere_demande_effacer(text,text,uuid,text,text)',
                             'cloud_ecran_legere_demande_creer(text,text,uuid,text,text,boolean,text,text,text,text,integer,text,text,text,text,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF f LIKE 'cloud\_ecran\_%' THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
        ELSIF f LIKE 'cloud\_patient\_%' OR f LIKE 'cloud\_demande\_%' THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f);
        END IF;
    END LOOP;
END $fonctions$;

COMMENT ON FUNCTION cloud_ecran_legere_demande_lien_creer(text,text,text,text,uuid,text,text,text) IS 'Script 113 : lien de première demande (empreintes du jeton et du code seulement), éditeur, code exigé ; file du relais « demande_lien ».';
COMMENT ON FUNCTION cloud_ecran_legere_demande_piece_lire(text,text,uuid) IS 'Script 113 : pièce CHIFFRÉE rendue aux écrans de l''éditeur seulement, code exigé, lecture notée.';
COMMENT ON FUNCTION cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text) IS 'Script 113 : réception d''une première demande relevée (contrôles de forme, usage unique, annulation qui l''emporte).';
