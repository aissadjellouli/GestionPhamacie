-- =====================================================================
-- 135 -- Base CENTRALE : petits correctifs de conformité (décisions du titulaire du 2026-12-13 ; docs/veille-reglementaire.md § 8)
--   1. Conservation 10 ans (CPF art. 64, rédaction de la LF 2025, loi 24-08 art. 99, JO n° 84 du 26/12/2024, lu) : aucune purge des
--      copies au central avant 10 années civiles. cloud_journal_conservation_limite : 1er janvier de (année courante - 10) au lieu de - 6
--      (journaux chaînés 070, tables miroir 071/073, compteurs statistiques 100 : même limite) ; lots bruts et données d'une officine
--      partie : réglages globaux remontés à 10 ans s'ils étaient plus bas (cloud_parametre, défauts 10). Les verrous de purge restent
--      fermés par défaut (070, 071). [À DÉCIDER] : le minimum accepté par la console pour ces deux réglages reste 6 ans.
--   2. Réglage de l'éditeur, descendant vers les officines (élément reglage_central / « reglage_editeur », format editeur-v1) :
--      * langue du ticket : « fr » par défaut, « ar » seulement par l'éditeur (le titulaire ne la change pas) ;
--      * droit de timbre (code du timbre art. 100 et 258 quinquies, LF 2025) : cases « factures payées en espèces » et « tickets payés
--        en espèces », DÉSACTIVÉES par défaut, barème réglable (départ : LF 2025) ; l'officine peut changer les deux cases (script 247).
--      Table cloud_reglage_editeur : une ligne globale (officine_id NULL) et, au besoin, une ligne par officine (valeurs NULL : celles de
--      la ligne globale). cloud_reglage_editeur_effectif(officine) ; cloud_reglage_editeur_regler(…) (console, journal de sécurité).
--      cloud_descendants redéfinie (même signature) : publie aussi « reglage_editeur » à chaque échange (nouvelle version seulement s'il
--      a changé). Garde de rejeu ajoutée au 011 (et au 070 pour la limite de conservation).
--   3. Chartes des réseaux (loi 26-02 : signature électronique simple) : chaque signature (reseau_signature) et chaque adhésion à un
--      réseau par défaut (reseau_defaut_adhesion) est liée à l'empreinte SHA-256 du TEXTE EXACT de la version signée
--      (charte_empreinte, calculée par la base à l'insertion sur le texte de la version, comme l'engagement de l'intervenant du 132).
--      Les signatures antérieures gardent une empreinte vide (lignes en ajout seul, jamais réécrites) : leur texte reste celui de leur
--      version (reseau_charte, jamais modifiée).
--   4. Wilaya 68 écrite « Bou Saâda » comme au décret présidentiel 26-206 (054 ne la change plus ; même correction que le script
--      officine 249).
--   Prérequis : 001 à 134. Retour : retour/135_…_retour.sql. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_legere_passee(uuid)') IS NULL OR to_regprocedure('public.cloud_journal_conservation_limite(timestamptz)') IS NULL
       OR to_regclass('public.reseau_signature') IS NULL OR to_regclass('public.engagement_intervenant_acceptation') IS NULL THEN
        RAISE EXCEPTION 'Passer les scripts centraux 001 à 134 avant 135. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 2 (d'abord : sa table sert de marqueur aux gardes de rejeu). Réglage de l'éditeur ----
CREATE TABLE IF NOT EXISTS cloud_reglage_editeur (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    officine_id      uuid        NULL,
    langue_ticket    text        NULL,
    timbre_factures  boolean     NULL,
    timbre_tickets   boolean     NULL,
    timbre_bareme    jsonb       NULL,
    modifie_le       timestamptz NOT NULL DEFAULT now(),
    modifie_par      text        NULL,
    CONSTRAINT ck_cloud_reglage_editeur_langue CHECK (langue_ticket IS NULL OR langue_ticket IN ('fr', 'ar')),
    CONSTRAINT ck_cloud_reglage_editeur_bareme CHECK (timbre_bareme IS NULL OR jsonb_typeof(timbre_bareme) = 'object'),
    CONSTRAINT ck_cloud_reglage_editeur_global CHECK (officine_id IS NOT NULL OR (langue_ticket IS NOT NULL AND timbre_factures IS NOT NULL AND timbre_tickets IS NOT NULL AND timbre_bareme IS NOT NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_cloud_reglage_editeur_officine ON cloud_reglage_editeur (officine_id) NULLS NOT DISTINCT;
COMMENT ON TABLE cloud_reglage_editeur IS 'Script 135 : réglages de l''éditeur descendus aux officines (langue du ticket, droit de timbre) ; ligne globale (officine_id NULL) et surcharges par officine (NULL = valeur globale)';
INSERT INTO cloud_reglage_editeur (officine_id, langue_ticket, timbre_factures, timbre_tickets, timbre_bareme, modifie_par)
SELECT NULL, 'fr', false, false,
       '{"seuil": 300, "tranche": 100, "minimum": 5, "paliers": [{"jusqua": 30000, "taux": 1}, {"jusqua": 100000, "taux": 1.5}, {"jusqua": null, "taux": 2}]}'::jsonb,
       'script 135'
WHERE NOT EXISTS (SELECT 1 FROM cloud_reglage_editeur WHERE officine_id IS NULL);

-- Valeur en vigueur pour une officine (élément descendant editeur-v1)
CREATE OR REPLACE FUNCTION cloud_reglage_editeur_effectif(p_officine uuid) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT jsonb_build_object('format', 'editeur-v1',
               'langue_ticket', coalesce(o.langue_ticket, g.langue_ticket, 'fr'),
               'droit_timbre', jsonb_build_object(
                   'factures', coalesce(o.timbre_factures, g.timbre_factures, false),
                   'tickets', coalesce(o.timbre_tickets, g.timbre_tickets, false),
                   'bareme', coalesce(o.timbre_bareme, g.timbre_bareme)))
    FROM (SELECT 1) x
    LEFT JOIN cloud_reglage_editeur g ON g.officine_id IS NULL
    LEFT JOIN cloud_reglage_editeur o ON o.officine_id = p_officine
$$;

-- Réglage par l'éditeur (console) : p_officine NULL = toutes les officines ; pour une officine, NULL = valeur globale
CREATE OR REPLACE FUNCTION cloud_reglage_editeur_regler(p_officine uuid, p_langue text, p_factures boolean, p_tickets boolean, p_bareme jsonb,
                                                        p_auteur text) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_avant jsonb; v_apres jsonb; b jsonb := p_bareme; p jsonb;
BEGIN
    IF p_auteur IS NULL OR char_length(btrim(p_auteur)) NOT BETWEEN 1 AND 100 THEN
        RAISE EXCEPTION 'Auteur obligatoire (1 à 100 caractères)' USING ERRCODE = 'P0001';
    END IF;
    IF p_langue IS NOT NULL AND p_langue NOT IN ('fr', 'ar') THEN RAISE EXCEPTION 'Langue du ticket : fr ou ar' USING ERRCODE = 'P0001'; END IF;
    IF b IS NOT NULL THEN
        IF jsonb_typeof(b) <> 'object' OR jsonb_typeof(b -> 'seuil') <> 'number' OR jsonb_typeof(b -> 'tranche') <> 'number'
           OR jsonb_typeof(b -> 'minimum') <> 'number' OR jsonb_typeof(b -> 'paliers') <> 'array' OR jsonb_array_length(b -> 'paliers') = 0
           OR (b ->> 'seuil')::numeric < 0 OR (b ->> 'tranche')::numeric <= 0 OR (b ->> 'minimum')::numeric < 0 THEN
            RAISE EXCEPTION 'Barème illisible : seuil, tranche, minimum (nombres) et paliers (liste de {jusqua, taux})' USING ERRCODE = 'P0001';
        END IF;
        FOR p IN SELECT x FROM jsonb_array_elements(b -> 'paliers') x LOOP
            IF jsonb_typeof(p -> 'taux') <> 'number' OR (p ->> 'taux')::numeric < 0
               OR NOT (jsonb_typeof(p -> 'jusqua') = 'number' OR jsonb_typeof(p -> 'jusqua') = 'null') THEN
                RAISE EXCEPTION 'Palier du barème illisible : {"jusqua": nombre ou null, "taux": nombre}' USING ERRCODE = 'P0001';
            END IF;
        END LOOP;
    END IF;
    IF p_officine IS NULL THEN
        v_avant := cloud_reglage_editeur_effectif(NULL);
        UPDATE cloud_reglage_editeur SET langue_ticket = coalesce(p_langue, langue_ticket), timbre_factures = coalesce(p_factures, timbre_factures),
               timbre_tickets = coalesce(p_tickets, timbre_tickets), timbre_bareme = coalesce(b, timbre_bareme), modifie_le = now(), modifie_par = btrim(p_auteur)
        WHERE officine_id IS NULL;
    ELSE
        IF NOT EXISTS (SELECT 1 FROM officine WHERE id = p_officine) THEN RAISE EXCEPTION 'Officine inconnue : %', p_officine USING ERRCODE = 'P0001'; END IF;
        v_avant := cloud_reglage_editeur_effectif(p_officine);
        INSERT INTO cloud_reglage_editeur (officine_id, langue_ticket, timbre_factures, timbre_tickets, timbre_bareme, modifie_par)
        VALUES (p_officine, p_langue, p_factures, p_tickets, b, btrim(p_auteur))
        ON CONFLICT (officine_id) DO UPDATE SET langue_ticket = EXCLUDED.langue_ticket, timbre_factures = EXCLUDED.timbre_factures,
               timbre_tickets = EXCLUDED.timbre_tickets, timbre_bareme = EXCLUDED.timbre_bareme, modifie_le = now(), modifie_par = EXCLUDED.modifie_par;
    END IF;
    v_apres := cloud_reglage_editeur_effectif(p_officine);
    INSERT INTO journal_securite (officine_id, evenement, detail)
    VALUES (p_officine, 'reglage_editeur', left(format('%s : langue %s → %s ; timbre factures %s → %s, tickets %s → %s ; par %s',
            CASE WHEN p_officine IS NULL THEN 'toutes les officines' ELSE 'officine' END,
            v_avant ->> 'langue_ticket', v_apres ->> 'langue_ticket', v_avant -> 'droit_timbre' ->> 'factures', v_apres -> 'droit_timbre' ->> 'factures',
            v_avant -> 'droit_timbre' ->> 'tickets', v_apres -> 'droit_timbre' ->> 'tickets', btrim(p_auteur)), 500));
END $$;
REVOKE ALL ON FUNCTION cloud_reglage_editeur_effectif(uuid), cloud_reglage_editeur_regler(uuid, text, boolean, boolean, jsonb, text) FROM PUBLIC;

-- Voie descendante : 011 + élément « reglage_editeur »
CREATE OR REPLACE FUNCTION cloud_descendants(p_apres bigint)
RETURNS TABLE (nom_table text, cle text, version bigint, donnees jsonb, version_max bigint)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_officine_courante(); v_max bigint; v_n bigint; v_liberee boolean; m record;
BEGIN
    IF v_off IS NULL THEN RAISE EXCEPTION 'Officine courante non posée (app.officine_id)'; END IF;
    PERFORM cloud_publier_descendant('reglage_central', 'familles_envoyees',
        jsonb_build_object('familles', to_jsonb(cloud_familles_envoyees(v_off))));
    -- Réglage de l'éditeur (script 135) : langue du ticket, droit de timbre
    PERFORM cloud_publier_descendant('reglage_central', 'reglage_editeur', cloud_reglage_editeur_effectif(v_off));
    -- Modèles de réglages publiés (D12 : rien tant que l'administrateur n'a pas publié) ; officine libérée : mode « local »
    SELECT x.mutualisation_liberee_le IS NOT NULL INTO v_liberee FROM officine x WHERE x.id = v_off;
    FOR m IN SELECT r.* FROM cloud_reglage_modele r WHERE r.perimetre = 'tous' AND r.valeur IS NOT NULL ORDER BY r.nom_table LOOP
        PERFORM cloud_publier_descendant('reglage_central', 'mutu_' || m.nom_table,
            CASE WHEN coalesce(v_liberee, false)
                 THEN jsonb_build_object('format', 'mutu-v1', 'mode', 'local', 'version_modele', m.version_modele)
                 ELSE jsonb_build_object('format', 'mutu-v1', 'mode', m.mode, 'version_modele', m.version_modele,
                                         'publie_le', to_char(m.modifie_le AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'),
                                         'auteur', m.modifie_par, 'valeur', m.valeur)
                      -- « ajouts_locaux » seulement pour les motifs et les remises : le format mutu-v1 l'interdit ailleurs
                      || CASE WHEN m.nom_table IN ('motif_reglable', 'remise_automatique')
                              THEN jsonb_build_object('ajouts_locaux', m.ajouts_locaux) ELSE '{}'::jsonb END END);
    END LOOP;
    SELECT o.version_max INTO v_max FROM officine_descendant o WHERE o.officine_id = v_off;
    IF p_apres IS NOT NULL AND p_apres > v_max AND p_apres <= 1000000000000 THEN
        -- Serveur central restauré : l'officine a vu des versions que ce serveur ne connaît plus. Tout est republié au-dessus.
        WITH o AS (SELECT x.nom_table AS t, x.cle AS c, row_number() OVER (ORDER BY x.version, x.nom_table, x.cle) AS rn
                   FROM descendant x WHERE x.officine_id = v_off)
        UPDATE descendant d SET version = p_apres + o.rn, modifie_le = now() FROM o
        WHERE d.officine_id = v_off AND d.nom_table = o.t AND d.cle = o.c;
        GET DIAGNOSTICS v_n = ROW_COUNT;
        UPDATE officine_descendant o SET version_max = p_apres + v_n WHERE o.officine_id = v_off;
        PERFORM cloud_journaliser(v_off, NULL, 'descendant_remonte', 'version descendante de l''officine supérieure à celle du serveur central : versions remontées');
        v_max := p_apres + v_n;
    END IF;
    IF p_apres IS NOT NULL AND p_apres BETWEEN 0 AND v_max THEN
        UPDATE officine_descendant o SET version_acquittee = greatest(o.version_acquittee, p_apres), acquittee_le = now()
        WHERE o.officine_id = v_off AND o.version_acquittee < p_apres;
    END IF;
    RETURN QUERY SELECT d.nom_table, d.cle, d.version, d.donnees, v_max FROM descendant d
                 WHERE d.officine_id = v_off AND d.version > coalesce(p_apres, 0) ORDER BY d.version;
END $$;
REVOKE EXECUTE ON FUNCTION cloud_descendants(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_descendants(bigint) TO pharma_cloud_api;

-- ---- 1. Conservation 10 ans ----
CREATE OR REPLACE FUNCTION cloud_journal_conservation_limite(p_maintenant timestamptz DEFAULT now()) RETURNS timestamptz
LANGUAGE sql STABLE AS $$
    SELECT make_date(extract(year FROM (p_maintenant AT TIME ZONE 'Africa/Algiers'))::int - 10, 1, 1)::timestamp AT TIME ZONE 'Africa/Algiers'
$$;
COMMENT ON FUNCTION cloud_journal_conservation_limite(timestamptz) IS 'Script 135 : premier instant encore gardé au central = 1er janvier de (année courante - 10), heure d''Algérie (CPF art. 64, LF 2025 : 10 ans)';
ALTER TABLE cloud_parametre ALTER COLUMN conservation_lots_ans SET DEFAULT 10;
ALTER TABLE cloud_parametre ALTER COLUMN conservation_depart_ans SET DEFAULT 10;
UPDATE cloud_parametre SET conservation_lots_ans = 10 WHERE conservation_lots_ans < 10;
UPDATE cloud_parametre SET conservation_depart_ans = 10 WHERE conservation_depart_ans < 10;
UPDATE officine SET conservation_lots_ans = 10 WHERE conservation_lots_ans < 10;
UPDATE officine SET conservation_depart_ans = 10 WHERE conservation_depart_ans < 10;
-- Libellés des fonctions de purge et de réglage des verrous (070, 071) : « 6 ans civils » devient « 10 ans civils » (texte seul ; logique
-- inchangée, elle lit cloud_journal_conservation_limite). Un rejeu du 070 ou du 071 les garde (bloc $rejeu135$ de ces scripts).
DO $libelles$
DECLARE f regprocedure; d text;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
             WHERE n.nspname = 'public' AND p.proname IN ('cloud_purger_journaux_lot', 'cloud_purger_miroir_lot', 'cloud_regler_purge_journaux',
                   'cloud_regler_purge_miroir', 'cloud_journal_purger_officine', 'cloud_miroir_purger_officine')
                OR (n.nspname = 'public' AND p.prokind = 'f' AND p.proname LIKE 'cloud\_%' AND p.prosrc LIKE '%6 ans civils%' AND p.prosrc NOT LIKE '%résumé gardé 6 ans civils%')
    LOOP
        d := pg_get_functiondef(f);
        IF d LIKE '%6 ans civils%' THEN
            EXECUTE replace(d, '6 ans civils', '10 ans civils');
        END IF;
    END LOOP;
END $libelles$;
COMMENT ON FUNCTION cloud_purger_journaux_lot(integer) IS 'Conservation des journaux (scripts 070 et 135) : un lot de purge (10 ans civils), verrou purge_journaux_active ; rappeler tant que le statut est « lot ».';
COMMENT ON FUNCTION cloud_purger_miroir_lot(integer) IS 'Conservation des tables miroir (scripts 071 et 135) : un lot de purge (10 ans civils), verrou purge_miroir_active ; rappeler tant que le statut est « lot ».';
COMMENT ON TABLE patient_stat_jour IS 'Tracodex Qarib (script 100) : compteurs par officine et par jour (entonnoir, annulations par auteur, montant annoncé non vendu) ; AUCUN pseudonyme, dossier, réservation ni employé ; gardée 10 ans civils depuis le script 135 (cloud_patient_purger) ; aucun droit direct.';
COMMENT ON COLUMN cloud_parametre.purge_journaux_active IS 'Purge de conservation des journaux (10 ans civils depuis le script 135) ouverte ; fermée par défaut, ouverte par --purge-journaux activer (script 070).';
COMMENT ON COLUMN cloud_parametre.purge_miroir_active IS 'Purge de conservation des tables miroir (10 ans civils depuis le script 135) ouverte ; fermée par défaut, ouverte par --purge-miroir activer (script 071).';

-- ---- 3. Chartes des réseaux liées à l'empreinte du texte exact ----
ALTER TABLE reseau_signature ADD COLUMN IF NOT EXISTS charte_empreinte text NULL;
ALTER TABLE reseau_defaut_adhesion ADD COLUMN IF NOT EXISTS charte_empreinte text NULL;
COMMENT ON COLUMN reseau_signature.charte_empreinte IS 'Script 135 : SHA-256 du texte exact de la version signée (loi 26-02, signature électronique simple) ; vide pour les signatures antérieures au script';
COMMENT ON COLUMN reseau_defaut_adhesion.charte_empreinte IS 'Script 135 : SHA-256 du texte exact de la version de la charte acceptée à l''adhésion ; vide avant le script';
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reseau_signature_charte_empreinte') THEN
        ALTER TABLE reseau_signature ADD CONSTRAINT ck_reseau_signature_charte_empreinte CHECK (charte_empreinte IS NULL OR charte_empreinte ~ '^[0-9a-f]{64}$');
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reseau_defaut_adhesion_charte_empreinte') THEN
        ALTER TABLE reseau_defaut_adhesion ADD CONSTRAINT ck_reseau_defaut_adhesion_charte_empreinte CHECK (charte_empreinte IS NULL OR charte_empreinte ~ '^[0-9a-f]{64}$');
    END IF;
END $garde$;
-- Empreinte posée par la base à l'insertion, d'après la version signée (jamais fournie par l'appelant) ; version inconnue : refus
CREATE OR REPLACE FUNCTION cloud_charte_empreinte_signature() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_version integer;
BEGIN
    IF TG_TABLE_NAME = 'reseau_signature' THEN
        v_version := to_jsonb(NEW) ->> 'version';
    ELSE
        v_version := to_jsonb(NEW) ->> 'charte_version';
    END IF;
    SELECT encode(sha256(convert_to(c.texte, 'UTF8')), 'hex') INTO NEW.charte_empreinte FROM reseau_charte c WHERE c.version = v_version;
    IF NEW.charte_empreinte IS NULL THEN
        RAISE EXCEPTION 'Charte des réseaux : version % inconnue, signature refusée (script 135)', v_version USING ERRCODE = 'P0001';
    END IF;
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION cloud_charte_empreinte_signature() FROM PUBLIC;
CREATE OR REPLACE TRIGGER trg_reseau_signature_empreinte BEFORE INSERT ON reseau_signature
    FOR EACH ROW EXECUTE FUNCTION cloud_charte_empreinte_signature();
CREATE OR REPLACE TRIGGER trg_reseau_defaut_adhesion_empreinte BEFORE INSERT ON reseau_defaut_adhesion
    FOR EACH ROW EXECUTE FUNCTION cloud_charte_empreinte_signature();

-- ---- 4. Wilaya 68 Bou Saâda ----
UPDATE ref_wilaya SET nom = 'Bou Saâda' WHERE code = '68' AND nom = 'Bou Saada';
