-- =====================================================================
-- 127 -- Lot 6 H2-6 : reprise des échanges d'une ancienne officine légère par son poste (MN3) (« go all H2 » du titulaire du
--        2026-12-11 ; plan docs/plan-confreres-hors-tracodex.md, section 2.9 ; Q12 validée : solde d'ouverture par confrère et historique
--        en lecture, AUCUN mouvement de stock).
-- Prérequis : 001 à 126 (116 : passage sur place ; 121 : relations ; 123 : registre ; 124 : règlements).
--   * Une officine légère passée à la version équipée (officine_legere.passee_equipee_le, script 116) garde au central son registre
--     d'échanges (echange_legere) et ses règlements (reglement_legere). Son poste les reprend UNE seule fois :
--       - cloud_poste_legere_reprise_etat (certificat) : « aucune » (officine jamais légère, ou pas encore passée), « faite » (déjà
--         reprise, date), « disponible » (avec le nombre de confrères et de lignes) ;
--       - cloud_poste_legere_reprise (certificat) : confrères (officines équipées dont la relation a été acceptée, ou avec qui un
--         mouvement existe) avec leur fiche (nom, téléphone, wilaya, commune) et le SOLDE D'OUVERTURE (mouvements confirmés seulement,
--         Q4 : échanges valides donnés moins reçus, argent versé moins reçu ; positif : le confrère doit à l'officine) ; historique en
--         lecture (échanges et règlements, tous états, sens vu de l'officine ; produits et quantités des échanges, jamais de patient ni
--         d'employé) ; statut « volume » au-delà de 5 000 lignes (reprise à faire avec l'éditeur, rien n'est rendu) ;
--       - cloud_poste_legere_reprise_noter (certificat, confrères, lignes) : reprise faite, notée une seule fois (date, nombres) ;
--         rejouée : « faite ».
--   * Rien n'est modifié dans le registre ni dans les règlements (gardés au central, Q13). Les mouvements encore « à confirmer » ou
--     « contestés » ne comptent pas dans le solde d'ouverture ; ils sont repris dans l'historique avec leur état.
--   * Journal : cloud_journaliser de l'officine (nombres seulement, ni montant ni confrère).
-- Aucune fonction existante n'est redéfinie. Idempotent. Retour : retour/127_reprise_officine_legere_retour.sql (fonctions et colonnes
-- de suivi ; le registre et les règlements restent).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reglement_legere') IS NULL OR to_regclass('public.echange_legere') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'officine_legere' AND column_name = 'passee_equipee_le')
       OR to_regprocedure('public.cloud_ecran_titulaire_legere_demande_envoyer(text,uuid,uuid,boolean,jsonb)') IS NULL THEN
        RAISE EXCEPTION 'Script central 127 : passer d''abord les scripts 001 à 126. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Suivi de la reprise ----
ALTER TABLE officine_legere ADD COLUMN IF NOT EXISTS reprise_le timestamptz;
ALTER TABLE officine_legere ADD COLUMN IF NOT EXISTS reprise_confreres integer;
ALTER TABLE officine_legere ADD COLUMN IF NOT EXISTS reprise_lignes integer;
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_officine_legere_reprise' AND conrelid = 'officine_legere'::regclass) THEN
        ALTER TABLE officine_legere ADD CONSTRAINT ck_officine_legere_reprise CHECK (
            (reprise_le IS NULL AND reprise_confreres IS NULL AND reprise_lignes IS NULL)
            OR (reprise_le IS NOT NULL AND passee_equipee_le IS NOT NULL AND reprise_confreres BETWEEN 0 AND 10000 AND reprise_lignes BETWEEN 0 AND 5000));
    END IF;
END $garde$;
COMMENT ON COLUMN officine_legere.reprise_le IS 'Script 127 (H2-6) : date de la reprise des échanges par le poste de l''officine passée à la version équipée (une seule fois).';
COMMENT ON COLUMN officine_legere.reprise_confreres IS 'Script 127 (H2-6) : nombre de confrères repris par le poste.';
COMMENT ON COLUMN officine_legere.reprise_lignes IS 'Script 127 (H2-6) : nombre de lignes d''historique reprises par le poste.';

-- ---- 2. Interne : confrères et lignes à reprendre ----
-- Confrères : relation acceptée (en cours, ou retirée après acceptation), ou mouvement au registre ou aux règlements.
CREATE OR REPLACE FUNCTION cloud_legere_reprise_confreres(p_officine uuid) RETURNS TABLE (confrere uuid)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT r.equipee FROM relation_legere r WHERE r.legere = p_officine AND (r.etat = 'acceptee' OR (r.etat = 'retiree' AND r.repondue_le IS NOT NULL))
    UNION
    SELECT e.confrere FROM echange_legere e WHERE e.legere = p_officine
    UNION
    SELECT g.confrere FROM reglement_legere g WHERE g.legere = p_officine
$$;

-- Officine passée à la version équipée (certificat) : 'aucune' sinon
CREATE OR REPLACE FUNCTION cloud_legere_reprise_officine(p_officine uuid) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce((SELECT CASE WHEN l.reprise_le IS NOT NULL THEN 'faite' ELSE 'disponible' END
                     FROM officine o JOIN officine_legere l ON l.officine_id = o.id
                     WHERE o.id = p_officine AND o.type = 'equipee' AND o.resiliee_le IS NULL AND l.passee_equipee_le IS NOT NULL), 'aucune')
$$;

-- ---- 3. Poste de l'officine passée (certificat) ----
CREATE OR REPLACE FUNCTION cloud_poste_legere_reprise_etat(p_certificat text)
RETURNS TABLE (statut text, confreres integer, lignes integer, reprise_le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_statut text;
BEGIN
    v_statut := cloud_legere_reprise_officine(v_off);
    IF v_statut = 'aucune' THEN RETURN QUERY SELECT 'aucune'::text, NULL::integer, NULL::integer, NULL::timestamptz; RETURN; END IF;
    IF v_statut = 'faite' THEN
        RETURN QUERY SELECT 'faite'::text, l.reprise_confreres, l.reprise_lignes, l.reprise_le FROM officine_legere l WHERE l.officine_id = v_off;
        RETURN;
    END IF;
    RETURN QUERY SELECT 'disponible'::text, (SELECT count(*)::integer FROM cloud_legere_reprise_confreres(v_off)),
        ((SELECT count(*) FROM echange_legere e WHERE e.legere = v_off) + (SELECT count(*) FROM reglement_legere g WHERE g.legere = v_off))::integer,
        NULL::timestamptz;
END $$;

-- Reprise : statut (aucune, faite, volume, ok), confrères [{officine, nom, telephone, wilaya_code, commune, relation, solde}] et historique
-- [{id, confrere, nature, sens, le, numero, montant, etat, mode, reference, detail, raison}] (sens vu de l'officine qui reprend).
CREATE OR REPLACE FUNCTION cloud_poste_legere_reprise(p_certificat text)
RETURNS TABLE (statut text, confreres jsonb, historique jsonb)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_statut text; v_confreres jsonb; v_historique jsonb; v_lignes bigint;
BEGIN
    v_statut := cloud_legere_reprise_officine(v_off);
    IF v_statut <> 'disponible' THEN RETURN QUERY SELECT v_statut, NULL::jsonb, NULL::jsonb; RETURN; END IF;
    v_lignes := (SELECT count(*) FROM echange_legere e WHERE e.legere = v_off) + (SELECT count(*) FROM reglement_legere g WHERE g.legere = v_off);
    IF v_lignes > 5000 THEN
        PERFORM cloud_journaliser(v_off, p_certificat, 'legere_reprise_volume', format('reprise des échanges refusée : %s lignes (5 000 au plus)', v_lignes));
        RETURN QUERY SELECT 'volume'::text, NULL::jsonb, NULL::jsonb; RETURN;
    END IF;
    -- Mouvements : sens vu de la légère (donne, recu ; recu, verse), états ramenés à confirme, annonce, conteste, annule
    WITH m AS (
        SELECT e.id, e.confrere, 'echange'::text AS nature, e.sens, e.echange_le AS le, coalesce(e.demande_numero, e.poste_numero) AS numero,
               e.valeur AS montant, CASE e.etat WHEN 'valide' THEN 'confirme' WHEN 'contestee' THEN 'conteste' ELSE e.etat END AS etat,
               NULL::text AS mode, NULL::text AS reference,
               left((SELECT string_agg((l ->> 'produit') || ' (' || (l ->> 'quantite') || ')', ' · ' ORDER BY (l ->> 'rang')::int NULLS LAST)
                     FROM jsonb_array_elements(e.lignes) l), 1000) AS detail,
               e.conteste_raison AS raison
        FROM echange_legere e WHERE e.legere = v_off
        UNION ALL
        SELECT g.id, g.confrere, 'reglement', g.sens, g.declare_le, NULL, g.montant, g.etat, g.mode, g.reference, NULL, g.raison
        FROM reglement_legere g WHERE g.legere = v_off
    ), s AS (
        SELECT m.confrere, coalesce(sum(CASE WHEN m.etat <> 'confirme' THEN 0 WHEN m.sens IN ('donne', 'verse') THEN m.montant ELSE -m.montant END), 0) AS solde
        FROM m GROUP BY m.confrere
    )
    SELECT (SELECT coalesce(jsonb_agg(jsonb_build_object(
                'officine', c.confrere, 'nom', coalesce(o.nom, f.libelle), 'telephone', o.telephone, 'wilaya_code', o.wilaya_code,
                'commune', o.commune,
                'relation', CASE WHEN EXISTS (SELECT 1 FROM relation_legere r WHERE r.legere = v_off AND r.equipee = c.confrere AND r.etat = 'acceptee')
                                 THEN 'acceptee' ELSE 'retiree' END,
                'solde', coalesce(s.solde, 0)) ORDER BY lower(coalesce(o.nom, f.libelle)), c.confrere), '[]'::jsonb)
            FROM cloud_legere_reprise_confreres(v_off) c
            JOIN officine f ON f.id = c.confrere
            LEFT JOIN reseau_officine o ON o.officine_id = c.confrere
            LEFT JOIN s ON s.confrere = c.confrere),
           (SELECT coalesce(jsonb_agg(jsonb_build_object(
                'id', m.id, 'confrere', m.confrere, 'nature', m.nature, 'sens', m.sens, 'le', m.le, 'numero', m.numero, 'montant', m.montant,
                'etat', m.etat, 'mode', m.mode, 'reference', m.reference, 'detail', m.detail, 'raison', m.raison) ORDER BY m.le, m.id), '[]'::jsonb)
            FROM m)
      INTO v_confreres, v_historique;
    PERFORM cloud_journaliser(v_off, p_certificat, 'legere_reprise_lue',
        format('reprise des échanges lue : %s confrère(s), %s ligne(s)', jsonb_array_length(v_confreres), jsonb_array_length(v_historique)));
    RETURN QUERY SELECT 'ok'::text, v_confreres, v_historique;
END $$;

-- Reprise faite par le poste (une seule fois). Statuts : ok, faite (déjà notée), aucune, nombres (hors bornes).
CREATE OR REPLACE FUNCTION cloud_poste_legere_reprise_noter(p_certificat text, p_confreres integer, p_lignes integer) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_statut text;
BEGIN
    PERFORM 1 FROM officine_legere l WHERE l.officine_id = v_off FOR UPDATE;
    v_statut := cloud_legere_reprise_officine(v_off);
    IF v_statut <> 'disponible' THEN RETURN v_statut; END IF;
    IF p_confreres IS NULL OR p_lignes IS NULL OR p_confreres NOT BETWEEN 0 AND 10000 OR p_lignes NOT BETWEEN 0 AND 5000 THEN RETURN 'nombres'; END IF;
    UPDATE officine_legere l SET reprise_le = now(), reprise_confreres = p_confreres, reprise_lignes = p_lignes WHERE l.officine_id = v_off;
    PERFORM cloud_journaliser(v_off, p_certificat, 'legere_reprise_faite',
        format('échanges de la version légère repris par le poste : %s confrère(s), %s ligne(s)', p_confreres, p_lignes));
    RETURN 'ok';
END $$;

-- ---- 4. Droits ----
DO $droits_fonctions$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_legere_reprise_confreres(uuid)', 'cloud_legere_reprise_officine(uuid)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_poste_legere_reprise_etat(text)', 'cloud_poste_legere_reprise(text)',
                             'cloud_poste_legere_reprise_noter(text,integer,integer)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f); END IF;
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_legere_reprise_confreres(uuid) IS 'Lot 6 H2-6 (script 127) : confrères d''une officine légère à reprendre (relation acceptée ou mouvement) ; interne.';
COMMENT ON FUNCTION cloud_legere_reprise_officine(uuid) IS 'Lot 6 H2-6 (script 127) : reprise des échanges d''une officine passée à la version équipée : aucune, disponible ou faite ; interne.';
COMMENT ON FUNCTION cloud_poste_legere_reprise_etat(text) IS 'Lot 6 H2-6 (script 127) : état de la reprise des échanges de la version légère pour le poste (aucune, disponible, faite) avec les nombres.';
COMMENT ON FUNCTION cloud_poste_legere_reprise(text) IS 'Lot 6 H2-6 (script 127) : confrères (solde d''ouverture des mouvements confirmés) et historique en lecture de l''ancienne officine légère ; sans patient ni employé.';
COMMENT ON FUNCTION cloud_poste_legere_reprise_noter(text, integer, integer) IS 'Lot 6 H2-6 (script 127) : reprise des échanges faite par le poste, notée une seule fois.';
