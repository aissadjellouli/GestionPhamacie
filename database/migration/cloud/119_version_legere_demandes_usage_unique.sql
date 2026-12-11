-- =====================================================================
-- 119 — Version légère, premières demandes : corrections de la revue complète du 2026-12-11
--
--   * Usage unique du lien : la réception refusait un 2e envoi seulement tant que la demande existait encore (EXISTS sur demande_premiere).
--     Après l'effacement d'une demande par l'éditeur (cloud_ecran_legere_demande_effacer, script 113), le lien reste « utilise » mais la
--     ligne disparaît : un service patient compromis pouvait déposer une nouvelle demande sur le même lien, et un élément relivré (accusé
--     perdu au redémarrage de l'API centrale) faisait réapparaître la demande effacée. Désormais, un lien « utilise » est refusé
--     (« lien_utilise ») : le relais accuse l'élément, rien n'est réinséré.
--   * Caractères invisibles : le CHECK du script 117 utilisait la classe [[:cntrl:]], dont le contenu dépend de la locale (LC_CTYPE) de la
--     base (U+2028 et U+2029 compris avec une locale glibc, U+0080 à U+009F oubliés avec la locale C). Remplacée par les plages exactes de la
--     catégorie Unicode Cc (U+0001 à U+001F, U+007F à U+009F ; U+0000 n'existe pas dans un texte PostgreSQL) : même règle que .NET
--     (Rune.GetUnicodeCategory : Control ou Format), quelle que soit la locale.
-- Idempotent. Retour arrière : retour/119_version_legere_demandes_usage_unique_retour.sql. Prérequis : 001 à 118.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_texte_sans_invisibles(text)') IS NULL
       OR to_regprocedure('public.cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz)') IS NULL
       OR to_regprocedure('public.cloud_code_passage_legere(text)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 117 et 118 exigés avant 119. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- Les demandes déjà reçues doivent respecter la nouvelle règle avant de la poser (le CHECK ck_demande_sans_invisibles l'utilise)
DO $controles$
DECLARE n integer;
BEGIN
    SELECT count(*) INTO n FROM demande_premiere d
    WHERE EXISTS (SELECT 1 FROM unnest(ARRAY[d.officine_nom, d.adresse, d.titulaire_nom, d.agrement]) t(x) WHERE x ~ '[\u0001-\u001F\u007F-\u009F]');
    IF n > 0 THEN
        RAISE EXCEPTION '% demande(s) ont un caractère de contrôle U+0080 à U+009F : à corriger par l''éditeur avant 119. Rien n''a été modifié.', n;
    END IF;
END $controles$;

-- Vrai si le texte n'a aucun caractère Cc ni Cf (plages exactes, indépendantes de la locale ; liste Cf d'Unicode 15, plans astraux compris)
CREATE OR REPLACE FUNCTION cloud_texte_sans_invisibles(p text) RETURNS boolean
LANGUAGE sql IMMUTABLE PARALLEL SAFE SET search_path = public, pg_temp AS $$
    SELECT p IS NULL OR (p !~ '[\u0001-\u001F\u007F-\u009F]'
        AND p !~ '[­؀-؅؜۝܏࢐-࢑࣢᠎​-‏‪-‮⁠-⁤⁦-⁯﻿￹-￻\U000110BD\U000110CD\U00013430-\U0001343F\U0001BCA0-\U0001BCA3\U0001D173-\U0001D17A\U000E0001\U000E0020-\U000E007F]')
$$;
COMMENT ON FUNCTION cloud_texte_sans_invisibles(text) IS
    'Scripts 117 et 119 : texte sans caractère de contrôle (Cc, plages exactes) ni de mise en forme invisible (Cf) ; indépendant de la locale.';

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
    -- Usage unique (script 119) : l'état du lien fait foi, même si la demande a été effacée depuis par l'éditeur
    IF l.etat = 'utilise' OR EXISTS (SELECT 1 FROM demande_premiere WHERE lien_id = p_lien) THEN RETURN 'lien_utilise'; END IF;
    -- Échu (état « expire » ou échéance passée) : seulement une demande reçue avant l'échéance, et jamais une date dans le futur
    IF v_recue > now() + interval '5 minutes' OR v_recue >= l.expire_le THEN RETURN 'lien_expire'; END IF;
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

REVOKE ALL ON FUNCTION cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz) TO pharma_cloud_api;
COMMENT ON FUNCTION cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz) IS
    'Scripts 113, 117 et 119 : réception d''une première demande relevée (forme, usage unique tenu par l''état du lien, annulation qui l''emporte, lien bloqué ou échu refusé).';
