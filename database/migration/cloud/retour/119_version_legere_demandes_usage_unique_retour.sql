-- =====================================================================
-- Retour arrière du script 119 (premières demandes : usage unique tenu par l'état du lien, caractères de contrôle indépendants de la locale).
-- Remet les définitions du script 117 (classe [[:cntrl:]], usage unique contrôlé par la seule présence de la demande). Aucune donnée n'est
-- modifiée. Le CHECK ck_demande_sans_invisibles n'est pas revérifié sur les demandes déjà reçues : avec une locale glibc, une demande reçue
-- sous 119 avec U+2028 ou U+2029 resterait en place, mais toute modification ultérieure de ses champs serait refusée.
-- =====================================================================
SET client_encoding = 'UTF8';

CREATE OR REPLACE FUNCTION cloud_texte_sans_invisibles(p text) RETURNS boolean
LANGUAGE sql IMMUTABLE PARALLEL SAFE SET search_path = public, pg_temp AS $$
    SELECT p IS NULL OR (p !~ '[[:cntrl:]]'
        AND p !~ '[­؀-؅؜۝܏࢐-࢑࣢᠎​-‏‪-‮⁠-⁤⁦-⁯﻿￹-￻\U000110BD\U000110CD\U00013430-\U0001343F\U0001BCA0-\U0001BCA3\U0001D173-\U0001D17A\U000E0001\U000E0020-\U000E007F]')
$$;
COMMENT ON FUNCTION cloud_texte_sans_invisibles(text) IS 'Script 117 : texte sans caractère de contrôle (Cc) ni de mise en forme invisible (Cf).';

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

REVOKE ALL ON FUNCTION cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz) TO pharma_cloud_api;
COMMENT ON FUNCTION cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text,timestamptz) IS
    'Scripts 113 et 117 : réception d''une première demande relevée (forme, usage unique, annulation qui l''emporte, lien bloqué ou échu refusé).';
