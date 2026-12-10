-- =====================================================================
-- 117 — Version légère, premières demandes : points mineurs de l'audit 1e (« go mineurs 1e » du titulaire, 2026-12-10)
--
--   * Point 5 : caractères invisibles refusés au central dans les champs saisis par le pharmacien (nom de l'officine, adresse, nom du titulaire,
--     n° d'agrément) : catégories Unicode Cc (contrôle) et Cf (mise en forme : U+202E qui inverse le sens du texte, espaces de largeur nulle…),
--     qui pourraient tromper l'éditeur à l'écran. Le service patient les refuse déjà ; ici, défense en profondeur par des CHECK.
--   * Point 7 : la réception d'une demande relevée refuse un lien BLOQUÉ (5 codes faux) et un lien ÉCHU, sauf si la demande a été reçue par
--     le service patient AVANT l'échéance (relève en retard). Date de réception fournie par le service patient (inconnue : la date du central).
--     Défense en profondeur face à un service patient compromis.
-- La signature à 8 arguments (script 113) reste, pour une API centrale pas encore mise à jour : elle prend la date du central.
-- Idempotent. Retour arrière : retour/117_version_legere_demandes_durcies_retour.sql. Prérequis : 001 à 116.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.demande_premiere') IS NULL OR to_regprocedure('public.cloud_legere_mise_a_niveau_ouverte(uuid)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 113 à 116 exigés avant 117. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- Vrai si le texte n'a aucun caractère Cc ni Cf (liste Cf d'Unicode 15, plans astraux compris)
CREATE OR REPLACE FUNCTION cloud_texte_sans_invisibles(p text) RETURNS boolean
LANGUAGE sql IMMUTABLE PARALLEL SAFE SET search_path = public, pg_temp AS $$
    SELECT p IS NULL OR (p !~ '[[:cntrl:]]'
        AND p !~ '[­؀-؅؜۝܏࢐-࢑࣢᠎​-‏‪-‮⁠-⁤⁦-⁯﻿￹-￻\U000110BD\U000110CD\U00013430-\U0001343F\U0001BCA0-\U0001BCA3\U0001D173-\U0001D17A\U000E0001\U000E0020-\U000E007F]')
$$;
COMMENT ON FUNCTION cloud_texte_sans_invisibles(text) IS 'Script 117 : texte sans caractère de contrôle (Cc) ni de mise en forme invisible (Cf).';

DO $controles$
DECLARE n integer;
BEGIN
    SELECT count(*) INTO n FROM demande_premiere
    WHERE NOT (cloud_texte_sans_invisibles(officine_nom) AND cloud_texte_sans_invisibles(adresse) AND cloud_texte_sans_invisibles(titulaire_nom)
               AND cloud_texte_sans_invisibles(agrement));
    IF n > 0 THEN
        RAISE EXCEPTION '% demande(s) ont déjà un caractère invisible : à corriger par l''éditeur avant 117. Rien n''a été modifié.', n;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_demande_sans_invisibles') THEN
        ALTER TABLE demande_premiere ADD CONSTRAINT ck_demande_sans_invisibles
            CHECK (cloud_texte_sans_invisibles(officine_nom) AND cloud_texte_sans_invisibles(adresse) AND cloud_texte_sans_invisibles(titulaire_nom)
                   AND cloud_texte_sans_invisibles(agrement));
    END IF;
END $controles$;

-- Réception d'une demande relevée. Statuts : ok, deja_recu, lien_inconnu, lien_annule, lien_bloque, lien_expire, lien_utilise, cle_inconnue, format.
CREATE OR REPLACE FUNCTION cloud_patient_demande_recevoir(p_id uuid, p_lien uuid, p_formule text, p_champs jsonb, p_version text, p_cle_id text,
    p_enveloppe bytea, p_empreinte text, p_recue_le timestamptz) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE l demande_lien%ROWTYPE; v_commune integer; v_wilaya text := p_champs ->> 'wilayaCode';
        v_recue timestamptz := coalesce(p_recue_le, now());
BEGIN
    IF EXISTS (SELECT 1 FROM demande_premiere WHERE id = p_id) THEN RETURN 'deja_recu'; END IF;
    SELECT * INTO l FROM demande_lien WHERE id = p_lien FOR UPDATE;
    IF NOT FOUND THEN RETURN 'lien_inconnu'; END IF;
    IF l.etat = 'annule' THEN RETURN 'lien_annule'; END IF;          -- l'annulation l'emporte (décision du 2026-12-10)
    IF l.etat = 'bloque' THEN RETURN 'lien_bloque'; END IF;          -- audit 1e, point 7
    -- Échu (état « expire » ou échéance passée) : seulement une demande reçue avant l'échéance, et jamais une date dans le futur
    IF v_recue > now() + interval '5 minutes' OR v_recue >= l.expire_le THEN RETURN 'lien_expire'; END IF;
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

-- Signature du script 113 (8 arguments) : même contrôle, avec la date de réception du central
CREATE OR REPLACE FUNCTION cloud_patient_demande_recevoir(p_id uuid, p_lien uuid, p_formule text, p_champs jsonb, p_version text, p_cle_id text,
    p_enveloppe bytea, p_empreinte text) RETURNS text
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT cloud_patient_demande_recevoir(p_id, p_lien, p_formule, p_champs, p_version, p_cle_id, p_enveloppe, p_empreinte, NULL::timestamptz)
$$;

DO $droits$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz)',
                             'cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f);
    END LOOP;
END $droits$;

COMMENT ON FUNCTION cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz) IS
    'Scripts 113 et 117 : réception d''une première demande relevée (forme, usage unique, annulation qui l''emporte, lien bloqué ou échu refusé).';
COMMENT ON FUNCTION cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text) IS
    'Scripts 113 et 117 : signature d''origine, date de réception = date du central.';
