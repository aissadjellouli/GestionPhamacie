-- =====================================================================
-- 009 — Carnet automatisé des opérations de la base Qarib (loi n° 25-11, art. 41 bis 3 ; écart E10 et décision T11 de
--       docs/etude-carnet-registre-loi-25-11.md, « go » du titulaire du 2026-12-14)
--
-- Base PROPRE au service patient (jamais passée sur une base d'officine ni sur la base centrale).
--   * journal_operation (AJOUT SEUL) : une ligne par opération sur des données personnelles : création, activation, suspension, clôture,
--     rétablissement et effacement de compte ; consentement donné ou retiré ; ordonnance déposée, transmise au central, photos effacées,
--     ordonnance effacée ; lien de première demande Tracodex reçu ou effacé, demande reçue, déposée, effacée ; réglage et purge du carnet. Qui (origine : patient, comptoir,
--     relais, demandeur, entretien, service, administration ; compte de la base), quand (horloge de la base), quoi (opération, objet),
--     pourquoi (motif court), vers qui (destinataire : officine, central, éditeur).
--   * JAMAIS de téléphone en clair, de prénom, de texte, de photo ni de contenu d'ordonnance : le patient n'y figure que par son pseudonyme
--     et l'empreinte HMAC-SHA-256 de son numéro déjà calculée par le service (clé hors base, colonne compte.telephone_hmac du 001).
--   * Les lignes sont écrites par des DÉCLENCHEURS de la base (aucune opération ne peut l'oublier) ; le service ne fait que préciser
--     l'origine et le motif de la transaction (set_config local : qarib.origine, qarib.motif, qarib.destinataire).
--   * Droits : le rôle applicatif qarib_patient_app peut seulement INSÉRER (ni lecture, ni mise à jour, ni suppression, ni TRUNCATE) ;
--     un déclencheur refuse en plus toute mise à jour, toute suppression hors purge réglée et tout TRUNCATE, quel que soit le compte.
--   * reglage_carnet (une ligne, modifiable par l'administrateur seulement) : purge DÉSACTIVÉE par défaut ; durée proposée : 6 ans
--     (6 à 30 ans). La purge (qarib_carnet_purger, appelée par l'entretien horaire) n'efface que les lignes plus anciennes que la durée,
--     et seulement si elle a été activée ; elle s'inscrit elle-même au carnet.
-- Idempotent (rejouable). Aucune donnée existante n'est modifiée ni supprimée. Retour arrière (DESTRUCTIF pour le carnet) :
-- database/migration/qarib/retour/009_carnet_operations_retour.sql. Prérequis : 001, 003, 007 et 008.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'qarib_patient_app') OR to_regclass('public.compte') IS NULL
       OR to_regclass('public.ordonnance') IS NULL OR to_regclass('public.demande_depot') IS NULL OR to_regclass('public.texte_consentement') IS NULL THEN
        RAISE EXCEPTION 'Scripts 001, 003, 007 et 008 exigés avant 009. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---------------------------------------------------------------------
-- journal_operation : le carnet (ajout seul)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS journal_operation (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    survenu_le        timestamptz NOT NULL DEFAULT clock_timestamp(),
    operation         text        NOT NULL,
    origine           text        NOT NULL,
    motif             text        CHECK (motif IS NULL OR motif ~ '^[a-z0-9_]{1,40}$'),
    compte_pseudonyme text        CHECK (compte_pseudonyme IS NULL OR compte_pseudonyme ~ '^[0-9a-f]{32}$'),
    telephone_hmac    bytea       CHECK (telephone_hmac IS NULL OR octet_length(telephone_hmac) = 32),
    objet_id          uuid,
    destinataire      text        CHECK (destinataire IS NULL OR char_length(destinataire) BETWEEN 1 AND 64),
    detail            jsonb       NOT NULL DEFAULT '{}'::jsonb CHECK (jsonb_typeof(detail) = 'object' AND octet_length(detail::text) <= 2000),
    role_base         text        NOT NULL DEFAULT current_user
);
COMMENT ON TABLE journal_operation IS 'Script 009 : carnet des opérations (loi 25-11, art. 41 bis 3) ; ajout seul ; patient par pseudonyme et empreinte HMAC du numéro, jamais de téléphone en clair';
COMMENT ON COLUMN journal_operation.telephone_hmac IS 'Script 009 : empreinte HMAC-SHA-256 du numéro (même clé que compte.telephone_hmac, hors base) ; jamais le numéro';
COMMENT ON COLUMN journal_operation.role_base IS 'Script 009 : compte PostgreSQL qui a fait l''opération (posé par la base)';
CREATE INDEX IF NOT EXISTS journal_operation_survenu_idx ON journal_operation (survenu_le);
CREATE INDEX IF NOT EXISTS journal_operation_pseudonyme_idx ON journal_operation (compte_pseudonyme) WHERE compte_pseudonyme IS NOT NULL;
CREATE INDEX IF NOT EXISTS journal_operation_hmac_idx ON journal_operation (telephone_hmac) WHERE telephone_hmac IS NOT NULL;

-- Listes de valeurs posées une seule fois (garde : jamais de contrainte en double au rejeu)
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'journal_operation_operation_ck') THEN
        ALTER TABLE journal_operation ADD CONSTRAINT journal_operation_operation_ck CHECK (operation IN ('compte_cree', 'compte_active', 'compte_suspendu', 'compte_clos', 'compte_retabli', 'compte_etat_change', 'compte_efface', 'consentement_donne', 'consentement_retire', 'ordonnance_deposee', 'ordonnance_transmise', 'ordonnance_photos_effacees', 'ordonnance_effacee', 'demande_lien_recu', 'demande_lien_efface', 'demande_recue', 'demande_deposee', 'demande_effacee', 'carnet_reglage', 'carnet_purge'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'journal_operation_origine_ck') THEN
        ALTER TABLE journal_operation ADD CONSTRAINT journal_operation_origine_ck CHECK (origine IN ('patient', 'comptoir', 'relais', 'demandeur', 'entretien', 'service', 'administration'));
    END IF;
END $garde$;

-- ---------------------------------------------------------------------
-- reglage_carnet : conservation du carnet (une ligne ; administrateur seulement ; purge désactivée par défaut)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS reglage_carnet (
    id                  smallint    PRIMARY KEY CHECK (id = 1),
    purge_active        boolean     NOT NULL DEFAULT false,
    conservation_annees smallint    NOT NULL DEFAULT 6 CHECK (conservation_annees BETWEEN 6 AND 30),
    modifie_le          timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE reglage_carnet IS 'Script 009 : conservation du carnet des opérations ; purge DÉSACTIVÉE par défaut, durée proposée 6 ans (6 à 30) ; modifiable par l''administrateur seulement';

-- ---------------------------------------------------------------------
-- Écriture d'une ligne (appelée par les déclencheurs) : origine, motif et destinataire précisés par le service pour sa transaction
-- (set_config local) ; à défaut : « service » pour le rôle applicatif, « administration » pour tout autre compte. Une précision mal formée
-- est ignorée (elle ne fait jamais échouer l'opération elle-même).
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION qarib_carnet_noter(p_operation text, p_motif text, p_pseudonyme text, p_hmac bytea, p_objet uuid, p_destinataire text,
                                              p_detail jsonb, p_origine text DEFAULT NULL) RETURNS void
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    v_origine      text := COALESCE(p_origine, nullif(current_setting('qarib.origine', true), ''));
    v_motif        text := nullif(current_setting('qarib.motif', true), '');
    v_destinataire text := nullif(current_setting('qarib.destinataire', true), '');
BEGIN
    IF v_origine IS NULL OR v_origine NOT IN ('patient', 'comptoir', 'relais', 'demandeur', 'entretien', 'service', 'administration') THEN
        v_origine := CASE WHEN current_user = 'qarib_patient_app' THEN 'service' ELSE 'administration' END;
    END IF;
    IF v_motif IS NULL OR v_motif !~ '^[a-z0-9_]{1,40}$' THEN v_motif := p_motif; END IF;
    IF v_destinataire IS NOT NULL AND char_length(v_destinataire) > 64 THEN v_destinataire := NULL; END IF;
    INSERT INTO journal_operation (operation, origine, motif, compte_pseudonyme, telephone_hmac, objet_id, destinataire, detail)
    VALUES (p_operation, v_origine, v_motif, p_pseudonyme, p_hmac, p_objet, COALESCE(p_destinataire, v_destinataire), COALESCE(p_detail, '{}'::jsonb));
END $$;
REVOKE ALL ON FUNCTION qarib_carnet_noter(text, text, text, bytea, uuid, text, jsonb, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION qarib_carnet_noter(text, text, text, bytea, uuid, text, jsonb, text) TO qarib_patient_app;

-- ---------------------------------------------------------------------
-- Ajout seul : date et compte posés par la base ; mise à jour et TRUNCATE refusés ; suppression refusée hors purge réglée
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION qarib_carnet_garde() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        NEW.survenu_le := clock_timestamp();
        NEW.role_base := current_user;
        RETURN NEW;
    ELSIF TG_OP = 'DELETE' THEN
        IF EXISTS (SELECT 1 FROM reglage_carnet r WHERE r.id = 1 AND r.purge_active
                   AND OLD.survenu_le < now() - make_interval(years => r.conservation_annees)) THEN
            RETURN OLD;
        END IF;
        RAISE EXCEPTION 'Script 009 : le carnet des opérations ne se supprime pas (purge désactivée ou ligne encore dans la durée de conservation).';
    END IF;
    RAISE EXCEPTION 'Script 009 : le carnet des opérations ne se modifie pas (ajout seul).';
END $$;
REVOKE ALL ON FUNCTION qarib_carnet_garde() FROM PUBLIC;
CREATE OR REPLACE TRIGGER journal_operation_garde_trg BEFORE INSERT OR UPDATE OR DELETE ON journal_operation
    FOR EACH ROW EXECUTE FUNCTION qarib_carnet_garde();
CREATE OR REPLACE TRIGGER journal_operation_vidage_trg BEFORE TRUNCATE ON journal_operation
    FOR EACH STATEMENT EXECUTE FUNCTION qarib_carnet_garde();

-- ---------------------------------------------------------------------
-- Comptes : création, changements d'état, effacement (avant la cascade : ordonnances comptées)
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION qarib_carnet_compte() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    v_deposees integer;
BEGIN
    IF TG_OP = 'INSERT' THEN
        PERFORM qarib_carnet_noter('compte_cree', NULL, NEW.pseudonyme, NEW.telephone_hmac, NEW.id, NULL,
                                   jsonb_build_object('etat', NEW.etat, 'langue', NEW.langue));
        RETURN NEW;
    ELSIF TG_OP = 'UPDATE' THEN
        PERFORM qarib_carnet_noter(CASE WHEN NEW.etat = 'actif' AND OLD.etat IN ('suspendu', 'clos') THEN 'compte_retabli'
                                        WHEN NEW.etat = 'actif' THEN 'compte_active'
                                        WHEN NEW.etat = 'suspendu' THEN 'compte_suspendu'
                                        WHEN NEW.etat = 'clos' THEN 'compte_clos'
                                        ELSE 'compte_etat_change' END,
                                   NULL, NEW.pseudonyme, NEW.telephone_hmac, NEW.id, NULL, jsonb_build_object('avant', OLD.etat, 'apres', NEW.etat));
        RETURN NEW;
    END IF;
    SELECT count(*) INTO v_deposees FROM ordonnance o WHERE o.compte_id = OLD.id AND o.statut <> 'en_envoi';
    PERFORM qarib_carnet_noter('compte_efface', CASE OLD.etat WHEN 'a_activer' THEN 'jamais_active' WHEN 'clos' THEN 'cloture_terminee' END,
                               OLD.pseudonyme, OLD.telephone_hmac, OLD.id, NULL, jsonb_build_object('etat', OLD.etat, 'ordonnances_deposees', v_deposees));
    RETURN OLD;
END $$;
REVOKE ALL ON FUNCTION qarib_carnet_compte() FROM PUBLIC;
CREATE OR REPLACE TRIGGER compte_carnet_ajout_trg AFTER INSERT ON compte
    FOR EACH ROW EXECUTE FUNCTION qarib_carnet_compte();
CREATE OR REPLACE TRIGGER compte_carnet_etat_trg AFTER UPDATE OF etat ON compte
    FOR EACH ROW WHEN (OLD.etat IS DISTINCT FROM NEW.etat) EXECUTE FUNCTION qarib_carnet_compte();
CREATE OR REPLACE TRIGGER compte_carnet_effacement_trg BEFORE DELETE ON compte
    FOR EACH ROW EXECUTE FUNCTION qarib_carnet_compte();

-- ---------------------------------------------------------------------
-- Consentements : acceptation (texte et empreinte du 008), retrait. L'effacement avec le compte est couvert par « compte_efface ».
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION qarib_carnet_consentement() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    v_pseudonyme text;
    v_hmac       bytea;
BEGIN
    SELECT c.pseudonyme, c.telephone_hmac INTO v_pseudonyme, v_hmac FROM compte c WHERE c.id = NEW.compte_id;
    IF TG_OP = 'INSERT' THEN
        PERFORM qarib_carnet_noter('consentement_donne', NULL, v_pseudonyme, v_hmac, NEW.id, NULL,
                                   jsonb_build_object('type', NEW.type, 'version', NEW.version, 'langue', NEW.langue, 'texte_empreinte', NEW.texte_empreinte));
    ELSE
        PERFORM qarib_carnet_noter('consentement_retire', NULL, v_pseudonyme, v_hmac, NEW.id, NULL,
                                   jsonb_build_object('type', NEW.type, 'version', NEW.version));
    END IF;
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION qarib_carnet_consentement() FROM PUBLIC;
CREATE OR REPLACE TRIGGER consentement_carnet_ajout_trg AFTER INSERT ON consentement
    FOR EACH ROW EXECUTE FUNCTION qarib_carnet_consentement();
CREATE OR REPLACE TRIGGER consentement_carnet_retrait_trg AFTER UPDATE OF retire_le ON consentement
    FOR EACH ROW WHEN (OLD.retire_le IS NULL AND NEW.retire_le IS NOT NULL) EXECUTE FUNCTION qarib_carnet_consentement();

-- ---------------------------------------------------------------------
-- Ordonnances : dépôt complet (officines destinataires), transmission au central, photos effacées, ordonnance effacée.
-- Une ordonnance effacée avec son compte (cascade) n'a pas de ligne propre : « compte_efface » la compte.
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION qarib_carnet_ordonnance() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
DECLARE
    v_pseudonyme text;
    v_hmac       bytea;
    v_officines  jsonb;
BEGIN
    IF TG_OP = 'DELETE' THEN
        SELECT c.pseudonyme, c.telephone_hmac INTO v_pseudonyme, v_hmac FROM compte c WHERE c.id = OLD.compte_id;
        IF v_pseudonyme IS NOT NULL THEN
            PERFORM qarib_carnet_noter('ordonnance_effacee', NULL, v_pseudonyme, v_hmac, OLD.id, NULL, jsonb_build_object('statut', OLD.statut));
        END IF;
        RETURN OLD;
    END IF;
    SELECT c.pseudonyme, c.telephone_hmac INTO v_pseudonyme, v_hmac FROM compte c WHERE c.id = NEW.compte_id;
    IF NEW.statut = 'complete' THEN
        SELECT COALESCE(jsonb_agg(ch.officine_id ORDER BY ch.ordre), '[]'::jsonb) INTO v_officines FROM ordonnance_choix ch WHERE ch.ordonnance_id = NEW.id;
        PERFORM qarib_carnet_noter('ordonnance_deposee', NULL, v_pseudonyme, v_hmac, NEW.id, v_officines ->> 0,
                                   jsonb_build_object('officines', v_officines, 'pages', NEW.nb_pages, 'renvoi_rang', NEW.renvoi_rang));
    ELSIF NEW.statut = 'relevee' THEN
        PERFORM qarib_carnet_noter('ordonnance_transmise', NULL, v_pseudonyme, v_hmac, NEW.id, 'central', jsonb_build_object('photos_effacees_ici', true));
    ELSIF NEW.statut = 'effacee' THEN
        PERFORM qarib_carnet_noter('ordonnance_photos_effacees', NULL, v_pseudonyme, v_hmac, NEW.id, NULL, jsonb_build_object('avant', OLD.statut));
    END IF;
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION qarib_carnet_ordonnance() FROM PUBLIC;
CREATE OR REPLACE TRIGGER ordonnance_carnet_statut_trg AFTER UPDATE OF statut ON ordonnance
    FOR EACH ROW WHEN (OLD.statut IS DISTINCT FROM NEW.statut) EXECUTE FUNCTION qarib_carnet_ordonnance();
CREATE OR REPLACE TRIGGER ordonnance_carnet_effacement_trg BEFORE DELETE ON ordonnance
    FOR EACH ROW EXECUTE FUNCTION qarib_carnet_ordonnance();

-- ---------------------------------------------------------------------
-- Premières demandes Tracodex (007) : champs reçus (données du demandeur), dépôt complet (pièce chiffrée), effacement
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION qarib_carnet_demande() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        PERFORM qarib_carnet_noter('demande_recue', NULL, NULL, NULL, NEW.id, NULL, jsonb_build_object('formule', NEW.formule, 'version_consentement', NEW.version_consentement));
        RETURN NEW;
    ELSIF TG_OP = 'UPDATE' THEN
        PERFORM qarib_carnet_noter('demande_deposee', NULL, NULL, NULL, NEW.id, 'editeur', jsonb_build_object('formule', NEW.formule, 'morceaux', NEW.morceaux));
        RETURN NEW;
    END IF;
    PERFORM qarib_carnet_noter('demande_effacee', NULL, NULL, NULL, OLD.id, NULL, jsonb_build_object('statut', OLD.statut));
    RETURN OLD;
END $$;
REVOKE ALL ON FUNCTION qarib_carnet_demande() FROM PUBLIC;

-- Lien de première demande (indice masqué du demandeur, reçu du central) : réception et effacement
CREATE OR REPLACE FUNCTION qarib_carnet_lien_demande() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        PERFORM qarib_carnet_noter('demande_lien_recu', NULL, NULL, NULL, NEW.id, NULL, jsonb_build_object('expire_le', NEW.expire_le));
        RETURN NEW;
    END IF;
    PERFORM qarib_carnet_noter('demande_lien_efface', NULL, NULL, NULL, OLD.id, NULL, jsonb_build_object('etat', OLD.etat));
    RETURN OLD;
END $$;
REVOKE ALL ON FUNCTION qarib_carnet_lien_demande() FROM PUBLIC;
CREATE OR REPLACE TRIGGER lien_demande_carnet_ajout_trg AFTER INSERT ON lien_demande
    FOR EACH ROW EXECUTE FUNCTION qarib_carnet_lien_demande();
CREATE OR REPLACE TRIGGER lien_demande_carnet_effacement_trg BEFORE DELETE ON lien_demande
    FOR EACH ROW EXECUTE FUNCTION qarib_carnet_lien_demande();
CREATE OR REPLACE TRIGGER demande_depot_carnet_ajout_trg AFTER INSERT ON demande_depot
    FOR EACH ROW EXECUTE FUNCTION qarib_carnet_demande();
CREATE OR REPLACE TRIGGER demande_depot_carnet_statut_trg AFTER UPDATE OF statut ON demande_depot
    FOR EACH ROW WHEN (OLD.statut IS DISTINCT FROM NEW.statut AND NEW.statut = 'complete') EXECUTE FUNCTION qarib_carnet_demande();
CREATE OR REPLACE TRIGGER demande_depot_carnet_effacement_trg BEFORE DELETE ON demande_depot
    FOR EACH ROW EXECUTE FUNCTION qarib_carnet_demande();

-- ---------------------------------------------------------------------
-- Réglage du carnet : chaque changement est inscrit au carnet
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION qarib_carnet_reglage() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'Script 009 : le réglage du carnet ne se supprime pas (désactiver la purge à la place).';
    END IF;
    NEW.modifie_le := now();
    PERFORM qarib_carnet_noter('carnet_reglage', NULL, NULL, NULL, NULL, NULL,
                               jsonb_build_object('purge_active', NEW.purge_active, 'conservation_annees', NEW.conservation_annees));
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION qarib_carnet_reglage() FROM PUBLIC;
CREATE OR REPLACE TRIGGER reglage_carnet_trg BEFORE INSERT OR UPDATE OR DELETE ON reglage_carnet
    FOR EACH ROW EXECUTE FUNCTION qarib_carnet_reglage();

-- Ligne posée une seule fois (pas d'ON CONFLICT : le déclencheur du réglage écrirait au carnet à chaque rejeu)
INSERT INTO reglage_carnet (id, purge_active, conservation_annees) SELECT 1, false, 6 WHERE NOT EXISTS (SELECT 1 FROM reglage_carnet WHERE id = 1);

-- ---------------------------------------------------------------------
-- Purge du carnet (appelée par l'entretien horaire du service) : sans effet tant qu'elle n'est pas activée ; inscrite au carnet
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION qarib_carnet_purger() RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE
    v_actif  boolean;
    v_annees smallint;
    v_lignes integer;
BEGIN
    SELECT r.purge_active, r.conservation_annees INTO v_actif, v_annees FROM reglage_carnet r WHERE r.id = 1;
    IF v_actif IS NOT TRUE THEN RETURN 0; END IF;
    DELETE FROM journal_operation WHERE survenu_le < now() - make_interval(years => v_annees);
    GET DIAGNOSTICS v_lignes = ROW_COUNT;
    IF v_lignes > 0 THEN
        PERFORM qarib_carnet_noter('carnet_purge', 'conservation_echue', NULL, NULL, NULL, NULL,
                                   jsonb_build_object('lignes', v_lignes, 'conservation_annees', v_annees), 'entretien');
    END IF;
    RETURN v_lignes;
END $$;
REVOKE ALL ON FUNCTION qarib_carnet_purger() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION qarib_carnet_purger() TO qarib_patient_app;

-- ---------------------------------------------------------------------
-- Droits : insertion seule pour le rôle applicatif ; réglage en lecture seule
-- ---------------------------------------------------------------------
REVOKE ALL ON journal_operation, reglage_carnet FROM PUBLIC;
REVOKE SELECT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER ON journal_operation FROM qarib_patient_app;
GRANT INSERT ON journal_operation TO qarib_patient_app;
REVOKE INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER ON reglage_carnet FROM qarib_patient_app;
GRANT SELECT ON reglage_carnet TO qarib_patient_app;
