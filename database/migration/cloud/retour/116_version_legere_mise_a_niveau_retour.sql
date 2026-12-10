-- =====================================================================
-- Retour arrière du script 116 (mise à niveau d'une officine légère vers la version équipée).
-- Remet cloud_activer (script 001) et les garde-fous du script 110 tels qu'ils étaient. Refusé si une officine est déjà passée à la version
-- équipée par mise à niveau, ou si une préparation est en cours, sauf « SET tracodex.retour_116_force = 'oui' » (les colonnes de suivi sont
-- alors supprimées ; une officine déjà passée reste équipée).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE v_donnees boolean := false;
BEGIN
    IF coalesce(current_setting('tracodex.retour_116_force', true), '') = 'oui' THEN RETURN; END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'officine_legere' AND column_name = 'passee_equipee_le') THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM officine_legere WHERE passee_equipee_le IS NOT NULL OR mise_a_niveau_jusqu_au > now())' INTO v_donnees;
    END IF;
    IF v_donnees THEN
        RAISE EXCEPTION 'Une mise à niveau est faite ou en cours : son suivi serait perdu. Rien n''a été modifié (forcer : SET tracodex.retour_116_force = ''oui'').';
    END IF;
END $retour$;

CREATE OR REPLACE FUNCTION cloud_activer(p_empreinte_code text, p_officine uuid, p_certificat text, p_numero_serie text, p_echeance timestamptz)
RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE c code_activation;
BEGIN
    SELECT * INTO c FROM code_activation WHERE empreinte_code = p_empreinte_code FOR UPDATE;
    IF NOT FOUND OR c.utilise_le IS NOT NULL OR c.expire_le <= now()
       OR EXISTS (SELECT 1 FROM officine o WHERE o.id = c.officine_id AND o.resiliee_le IS NOT NULL) THEN
        RETURN false;
    END IF;
    IF c.officine_id <> p_officine THEN
        IF EXISTS (SELECT 1 FROM certificat x WHERE x.officine_id = c.officine_id) OR EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine) THEN
            RETURN false;
        END IF;
        UPDATE officine SET id = p_officine WHERE id = c.officine_id;
    END IF;
    INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
    VALUES (p_certificat, p_officine, c.serveur, p_numero_serie, p_echeance);
    UPDATE code_activation SET utilise_le = now(), certificat_empreinte = p_certificat WHERE empreinte_code = p_empreinte_code;
    INSERT INTO journal_securite (officine_id, certificat_empreinte, evenement, detail)
    VALUES (p_officine, p_certificat, 'activation', 'serveur ' || c.serveur);
    RETURN true;
END $$;
COMMENT ON FUNCTION cloud_activer(text,uuid,text,text,timestamptz) IS NULL;

CREATE OR REPLACE FUNCTION cloud_legere_garde_type() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF NEW.type IS DISTINCT FROM OLD.type THEN
        RAISE EXCEPTION 'type d''officine figé (%) : passage au logiciel complet non prévu', OLD.type USING ERRCODE = '42501';
    END IF;
    RETURN NEW;
END $$;

CREATE OR REPLACE FUNCTION cloud_legere_garde_poste() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM officine o WHERE o.id = NEW.officine_id AND o.type = 'legere') THEN
        RAISE EXCEPTION 'officine_legere : % refusé pour une officine de la version légère', TG_TABLE_NAME USING ERRCODE = '42501';
    END IF;
    RETURN NEW;
END $$;

DROP FUNCTION IF EXISTS cloud_ecran_legere_mise_a_niveau(text, uuid);
DROP FUNCTION IF EXISTS cloud_ecran_legere_mise_a_niveau_preparer(text, text, uuid, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_mise_a_niveau_annuler(text, text, uuid, text);
DROP FUNCTION IF EXISTS cloud_legere_mise_a_niveau_ouverte(uuid);
ALTER TABLE IF EXISTS officine_legere DROP COLUMN IF EXISTS mise_a_niveau_le;
ALTER TABLE IF EXISTS officine_legere DROP COLUMN IF EXISTS mise_a_niveau_jusqu_au;
ALTER TABLE IF EXISTS officine_legere DROP COLUMN IF EXISTS mise_a_niveau_par;
ALTER TABLE IF EXISTS officine_legere DROP COLUMN IF EXISTS passee_equipee_le;
