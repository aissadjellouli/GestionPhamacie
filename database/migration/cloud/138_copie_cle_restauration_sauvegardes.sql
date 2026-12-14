-- =====================================================================
-- 138 -- Base CENTRALE : 3e copie de la clé de restauration des sauvegardes d'une officine (« go chiffrement sauvegardes » du titulaire,
--        2026-12-12 ; « ok 3e copie chiffrée au central »).
--   * cle_restauration_officine : copie du FICHIER DE CLÉ du titulaire tel que le poste l'a produit : la clé privée y est chiffrée par le
--     mot de passe ET, à part, par le code de secours du titulaire (PBKDF2-SHA256 + AES-256-GCM, côté officine). Le central et l'éditeur
--     n'ont ni l'un ni l'autre : la copie leur est ILLISIBLE. Jamais de clé en clair ici ni dans un journal (empreinte seulement).
--   * cloud_poste_cle_restauration_deposer(certificat, empreinte, fichier) : dépôt par le poste de l'officine du certificat (posée par
--     l'API puis revérifiée ici, comme le code de rattachement, script 033) ; même empreinte déjà déposée : rien n'est changé.
--   * cloud_poste_cle_restauration_lire(certificat) : copies de l'officine du certificat (10 au plus, la plus récente d'abord).
--   Ajout seul (ni modification ni suppression ni vidage) : une copie ancienne ouvre encore les sauvegardes de son époque. Dépôts et
--   lectures notés au journal de sécurité (empreinte, jamais le contenu). Aucun droit direct ; l'API centrale n'exécute que les deux fonctions.
--   Prérequis : 001 à 137 (033 : cloud_officine_courante, certificat). Retour : retour/138_copie_cle_restauration_sauvegardes_retour.sql
--   (refusé s'il reste une copie). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_poste_code_rattachement(text,text,text)') IS NULL OR to_regclass('public.journal_securite') IS NULL
       OR to_regclass('public.patient_reservation_ligne') IS NULL THEN
        RAISE EXCEPTION 'Passer les scripts centraux 001 à 137 avant 138. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS cle_restauration_officine (
    id                    bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    officine_id           uuid        NOT NULL REFERENCES officine (id),
    empreinte             text        NOT NULL CONSTRAINT ck_cle_restauration_empreinte CHECK (empreinte ~ '^[0-9a-f]{64}$'),
    fichier               bytea       NOT NULL CONSTRAINT ck_cle_restauration_fichier CHECK (octet_length(fichier) BETWEEN 200 AND 16384),
    certificat_empreinte  text        NOT NULL,
    deposee_le            timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_cle_restauration_officine UNIQUE (officine_id, empreinte)
);
COMMENT ON TABLE cle_restauration_officine IS 'Script 138 : copie du fichier de clé de restauration des sauvegardes d''une officine, chiffrée par le mot de passe et le code de secours du titulaire (illisible au central et à l''éditeur) ; ajout seul ; aucun droit direct';

CREATE OR REPLACE FUNCTION cloud_cle_restauration_ajout_seul() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    RAISE EXCEPTION 'cle_restauration_officine : ajout seul (script 138) ; une copie déposée ne change jamais';
END $$;

DROP TRIGGER IF EXISTS trg_cle_restauration_ajout_seul ON cle_restauration_officine;
CREATE TRIGGER trg_cle_restauration_ajout_seul BEFORE UPDATE OR DELETE ON cle_restauration_officine FOR EACH ROW EXECUTE FUNCTION cloud_cle_restauration_ajout_seul();
DROP TRIGGER IF EXISTS trg_cle_restauration_non_vidable ON cle_restauration_officine;
CREATE TRIGGER trg_cle_restauration_non_vidable BEFORE TRUNCATE ON cle_restauration_officine FOR EACH STATEMENT EXECUTE FUNCTION cloud_cle_restauration_ajout_seul();

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE cle_restauration_officine ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON cle_restauration_officine FROM PUBLIC;
    REVOKE ALL ON SEQUENCE cle_restauration_officine_id_seq FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON cle_restauration_officine FROM %I', r);
            EXECUTE format('REVOKE ALL ON SEQUENCE cle_restauration_officine_id_seq FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- Certificat valable de l'officine posée par l'API (même contrôle que le script 033) ; renvoie l'officine
CREATE OR REPLACE FUNCTION cloud_cle_restauration_officine_appelante(p_certificat text) RETURNS uuid
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_officine_courante();
BEGIN
    IF v_off IS NULL OR p_certificat IS NULL OR NOT EXISTS (
        SELECT 1 FROM certificat k JOIN officine o ON o.id = k.officine_id
        WHERE k.empreinte = p_certificat AND k.officine_id = v_off AND k.revoque_le IS NULL AND k.echeance > now() AND o.resiliee_le IS NULL) THEN
        RAISE EXCEPTION 'certificat valable de l''officine exigé' USING ERRCODE = '42501';
    END IF;
    RETURN v_off;
END $$;

CREATE OR REPLACE FUNCTION cloud_poste_cle_restauration_deposer(p_certificat text, p_empreinte text, p_fichier bytea) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_cle_restauration_officine_appelante(p_certificat);
BEGIN
    IF p_empreinte IS NULL OR p_empreinte !~ '^[0-9a-f]{64}$' OR p_fichier IS NULL OR octet_length(p_fichier) NOT BETWEEN 200 AND 16384 THEN
        RAISE EXCEPTION 'copie de clé de restauration invalide' USING ERRCODE = '22023';
    END IF;
    -- Au plus 20 copies par officine (une par clé créée) : pas de remplissage de la base par un poste
    IF (SELECT count(*) FROM cle_restauration_officine WHERE officine_id = v_off) >= 20
       AND NOT EXISTS (SELECT 1 FROM cle_restauration_officine WHERE officine_id = v_off AND empreinte = p_empreinte) THEN
        RAISE EXCEPTION 'trop de copies de clé de restauration pour cette officine' USING ERRCODE = '22023';
    END IF;
    IF EXISTS (SELECT 1 FROM cle_restauration_officine WHERE officine_id = v_off AND empreinte = p_empreinte) THEN
        RETURN 'deja_deposee';
    END IF;
    INSERT INTO cle_restauration_officine (officine_id, empreinte, fichier, certificat_empreinte) VALUES (v_off, p_empreinte, p_fichier, p_certificat);
    INSERT INTO journal_securite (officine_id, certificat_empreinte, evenement, detail)
    VALUES (v_off, p_certificat, 'cle_restauration_deposee', 'copie chiffrée de la clé de restauration, empreinte ' || left(p_empreinte, 16));
    RETURN 'deposee';
END $$;

CREATE OR REPLACE FUNCTION cloud_poste_cle_restauration_lire(p_certificat text)
RETURNS TABLE (empreinte text, fichier bytea, deposee_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_cle_restauration_officine_appelante(p_certificat);
BEGIN
    INSERT INTO journal_securite (officine_id, certificat_empreinte, evenement, detail)
    VALUES (v_off, p_certificat, 'cle_restauration_lue', 'copies chiffrées de la clé de restauration lues par le poste');
    RETURN QUERY SELECT c.empreinte, c.fichier, c.deposee_le FROM cle_restauration_officine c
                 WHERE c.officine_id = v_off ORDER BY c.deposee_le DESC, c.id DESC LIMIT 10;
END $$;

REVOKE ALL ON FUNCTION cloud_cle_restauration_officine_appelante(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION cloud_poste_cle_restauration_deposer(text, text, bytea) FROM PUBLIC;
REVOKE ALL ON FUNCTION cloud_poste_cle_restauration_lire(text) FROM PUBLIC;
DO $api$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN
        GRANT EXECUTE ON FUNCTION cloud_poste_cle_restauration_deposer(text, text, bytea) TO pharma_cloud_api;
        GRANT EXECUTE ON FUNCTION cloud_poste_cle_restauration_lire(text) TO pharma_cloud_api;
    END IF;
END $api$;
