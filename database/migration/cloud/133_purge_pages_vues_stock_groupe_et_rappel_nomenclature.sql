-- =====================================================================
-- 133 -- Lot « export » : purge des pages vues du stock du groupe, et rappel mensuel de la nomenclature nationale à l'éditeur.
--   1. Purge (décision du titulaire du 2026-12-13) : reseau_groupe_stock_vue (script 130, ajout seul) garde 92 jours, comme le détail du
--      journal des consultations du réseau (script 069). cloud_reseau_groupe_stock_vue_purger() efface les pages vues il y a plus de 92 jours ;
--      le déclencheur d'ajout seul de 130 est remplacé par une garde qui n'accepte QUE cette purge (variable de transaction
--      pharma.stock_vue_purge, ligne de plus de 92 jours) ; toute autre modification ou suppression reste refusée. Appelée une fois par jour par
--      l'entretien quotidien de l'API du central (EntretienJournalReseau, au démarrage puis toutes les 24 heures) ; chaque purge est notée au
--      journal de sécurité (nombre de lignes, jamais de contenu). Rejeu : 130 rejoué APRÈS 133 garde la
--      définition du 133 (garde de rejeu du 130).
--   2. Rappel de la nomenclature (décision du titulaire du 2026-12-13) : « nomenclature du mois » = un fichier de nomenclature DÉPOSÉ au central
--      (referentiel_fichier, nature « nomenclature », script 015 ; console --importer-nomenclature) dont la date de dépôt (importe_le) tombe dans
--      le mois civil courant, jour d'Africa/Algiers. Tant qu'il n'y en a pas, depuis le 1er du mois : bandeau sur l'accueil de l'éditeur
--      (cloud_ecran_nomenclature_rappel) et UN courriel par mois aux comptes éditeur actifs qui ont une adresse (cloud_nomenclature_rappel_a_envoyer,
--      envoyé par l'API du central avec le compte SMTP du central, comme l'alerte de publication du script 088) : à partir de 8 h (heure d'Alger),
--      un nouvel essai au plus toutes les heures après un échec, aucun envoi si le dépôt a eu lieu. nomenclature_rappel : UNE ligne (id = 1),
--      mois du dernier courriel parti, dernier courriel, dernier essai ; aucun droit direct.
--   Retour : retour/133_purge_pages_vues_stock_groupe_et_rappel_nomenclature_retour.sql. Prérequis : 130 (et 015, 088). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_groupe_stock_vue') IS NULL OR to_regclass('public.referentiel_fichier') IS NULL
       OR to_regprocedure('public.cloud_journaliser(uuid,text,text,text)') IS NULL OR to_regprocedure('public.cloud_ecran_editeur(text)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 130 (et 015, 088) exigés avant 133. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Purge des pages vues du stock du groupe (92 jours) ----
CREATE OR REPLACE FUNCTION cloud_reseau_groupe_stock_vue_garde() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    IF TG_OP = 'DELETE' AND current_setting('pharma.stock_vue_purge', true) = 'oui' AND OLD.le < now() - interval '92 days' THEN
        RETURN OLD;
    END IF;
    RAISE EXCEPTION '% : pages vues en ajout seul (seule la purge des lignes de plus de 92 jours, script 133, supprime)', TG_TABLE_NAME;
END $$;

DROP TRIGGER IF EXISTS trg_reseau_groupe_stock_vue_ajout_seul ON reseau_groupe_stock_vue;
CREATE TRIGGER trg_reseau_groupe_stock_vue_ajout_seul BEFORE UPDATE OR DELETE ON reseau_groupe_stock_vue
    FOR EACH ROW EXECUTE FUNCTION cloud_reseau_groupe_stock_vue_garde();

-- Purge : nombre de lignes supprimées. Une seule purge à la fois (sinon 0).
CREATE OR REPLACE FUNCTION cloud_reseau_groupe_stock_vue_purger() RETURNS bigint
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE n bigint;
BEGIN
    IF NOT pg_try_advisory_xact_lock(hashtextextended('reseau_groupe_stock_vue_purge', 0)) THEN
        RETURN 0;
    END IF;
    PERFORM set_config('pharma.stock_vue_purge', 'oui', true);
    DELETE FROM reseau_groupe_stock_vue v WHERE v.le < now() - interval '92 days';
    GET DIAGNOSTICS n = ROW_COUNT;
    PERFORM set_config('pharma.stock_vue_purge', '', true);
    IF n > 0 THEN
        PERFORM cloud_journaliser(NULL, NULL, 'reseau_groupe_stock_vue_purge',
            format('pages vues du stock du groupe : %s ligne(s) de plus de 92 jours supprimée(s)', n));
    END IF;
    RETURN n;
END $$;

-- ---- 2. Rappel de la nomenclature nationale ----
CREATE TABLE IF NOT EXISTS nomenclature_rappel (
    id                smallint    PRIMARY KEY CONSTRAINT ck_nomenclature_rappel_id CHECK (id = 1),
    mois              date        CONSTRAINT ck_nomenclature_rappel_mois CHECK (mois = date_trunc('month', mois)::date),
    courriel_le       timestamptz,
    courriel_essai_le timestamptz
);
COMMENT ON TABLE nomenclature_rappel IS 'Script 133 : une ligne (id = 1) : mois du dernier courriel de rappel de la nomenclature parti vers l''éditeur, date de ce courriel, dernier essai ; aucun droit direct.';
INSERT INTO nomenclature_rappel (id) VALUES (1) ON CONFLICT (id) DO NOTHING;
ALTER TABLE nomenclature_rappel ENABLE ROW LEVEL SECURITY;
DO $droits$
DECLARE r text;
BEGIN
    REVOKE ALL ON nomenclature_rappel FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON nomenclature_rappel FROM %I', r); END IF;
    END LOOP;
END $droits$;

-- Mois civil courant (Africa/Algiers) : 1er du mois, nomenclature déposée dans ce mois ou non, dernier dépôt (toutes dates)
CREATE OR REPLACE FUNCTION cloud_nomenclature_mois(p_maintenant timestamptz)
RETURNS TABLE (mois date, deposee boolean, derniere_le timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT m.mois,
           EXISTS (SELECT 1 FROM referentiel_fichier f WHERE f.nature = 'nomenclature' AND f.importe_le >= m.mois::timestamp AT TIME ZONE 'Africa/Algiers'),
           (SELECT max(f.importe_le) FROM referentiel_fichier f WHERE f.nature = 'nomenclature')
    FROM (SELECT date_trunc('month', p_maintenant AT TIME ZONE 'Africa/Algiers')::date AS mois) m
$$;

-- Écran de l'éditeur (bandeau de l'accueil) : une ligne ; courriel_le = courriel du mois courant, s'il est parti. Non journalisé (lu à chaque accueil).
CREATE OR REPLACE FUNCTION cloud_ecran_nomenclature_rappel(p_empreinte_jeton text)
RETURNS TABLE (mois date, deposee boolean, derniere_le timestamptz, courriel_le timestamptz)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT m.mois, m.deposee, m.derniere_le, CASE WHEN r.mois = m.mois THEN r.courriel_le END
        FROM cloud_nomenclature_mois(now()) m JOIN nomenclature_rappel r ON r.id = 1;
END $$;

-- API du central : faut-il envoyer le courriel de rappel (une fois par mois, à partir de 8 h heure d'Alger, un essai par heure au plus) et à qui.
-- Variante _a : date donnée (tests).
CREATE OR REPLACE FUNCTION cloud_nomenclature_rappel_a_envoyer_a(p_maintenant timestamptz)
RETURNS TABLE (a_envoyer boolean, mois date, destinataires text[])
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE m record; r nomenclature_rappel; v_dest text[]; v_ok boolean;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('nomenclature_rappel', 0));
    SELECT * INTO m FROM cloud_nomenclature_mois(p_maintenant);
    SELECT * INTO r FROM nomenclature_rappel x WHERE x.id = 1;
    v_ok := NOT m.deposee
        AND NOT (r.mois IS NOT DISTINCT FROM m.mois AND r.courriel_le IS NOT NULL)
        AND extract(hour FROM p_maintenant AT TIME ZONE 'Africa/Algiers') >= 8
        AND (r.courriel_essai_le IS NULL OR r.courriel_essai_le < p_maintenant - interval '1 hour');
    IF v_ok THEN
        SELECT array_agg(x.email ORDER BY x.email) INTO v_dest FROM compte_distant x WHERE x.role = 'editeur' AND x.actif AND x.email IS NOT NULL;
    END IF;
    RETURN QUERY SELECT coalesce(v_ok AND v_dest IS NOT NULL, false), m.mois, coalesce(v_dest, ARRAY[]::text[]);
END $$;

CREATE OR REPLACE FUNCTION cloud_nomenclature_rappel_a_envoyer()
RETURNS TABLE (a_envoyer boolean, mois date, destinataires text[])
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT * FROM cloud_nomenclature_rappel_a_envoyer_a(now());
$$;

-- Note l'essai (réussi ou non) ; un envoi réussi fixe le mois et ferme le rappel jusqu'au mois suivant. Journal de sécurité, sans adresse.
CREATE OR REPLACE FUNCTION cloud_nomenclature_rappel_noter_a(p_envoye boolean, p_maintenant timestamptz) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('nomenclature_rappel', 0));
    UPDATE nomenclature_rappel SET courriel_essai_le = p_maintenant,
           courriel_le = CASE WHEN p_envoye THEN p_maintenant ELSE courriel_le END,
           mois = CASE WHEN p_envoye THEN (SELECT m.mois FROM cloud_nomenclature_mois(p_maintenant) m) ELSE mois END
    WHERE id = 1;
    PERFORM cloud_journaliser(NULL, NULL, 'nomenclature_rappel_courriel',
        CASE WHEN p_envoye THEN 'courriel de rappel de la nomenclature du mois envoyé à l''éditeur'
             ELSE 'courriel de rappel de la nomenclature du mois NON envoyé (nouvel essai dans 1 heure)' END);
END $$;

CREATE OR REPLACE FUNCTION cloud_nomenclature_rappel_noter(p_envoye boolean) RETURNS void
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT cloud_nomenclature_rappel_noter_a(p_envoye, now());
$$;

-- ---- 3. Droits ----
DO $droits_fonctions$
DECLARE f text; r text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_reseau_groupe_stock_vue_garde()', 'cloud_nomenclature_mois(timestamptz)', 'cloud_nomenclature_rappel_a_envoyer_a(timestamptz)',
                             'cloud_nomenclature_rappel_noter_a(boolean,timestamptz)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM %I', f, r); END IF;
        END LOOP;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_reseau_groupe_stock_vue_purger()', 'cloud_nomenclature_rappel_a_envoyer()', 'cloud_nomenclature_rappel_noter(boolean)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f); END IF;
    END LOOP;
    EXECUTE 'REVOKE ALL ON FUNCTION cloud_ecran_nomenclature_rappel(text) FROM PUBLIC';
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE 'REVOKE ALL ON FUNCTION cloud_ecran_nomenclature_rappel(text) FROM pharma_cloud_api'; END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE 'GRANT EXECUTE ON FUNCTION cloud_ecran_nomenclature_rappel(text) TO pharma_cloud_ecrans'; END IF;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_reseau_groupe_stock_vue_purger() IS 'Script 133 : efface les pages vues du stock du groupe de plus de 92 jours ; appelée chaque jour par l''entretien de l''API du central.';
COMMENT ON FUNCTION cloud_nomenclature_rappel_a_envoyer() IS 'Script 133 : faut-il envoyer le courriel mensuel de rappel de la nomenclature à l''éditeur (adresses des comptes éditeur actifs) ; API du central.';
