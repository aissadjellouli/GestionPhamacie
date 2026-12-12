-- =====================================================================
-- Retour du script central 124 (lot 6 H2-4 : règlements et échanges hors demande des officines légères).
-- PERTE DE DONNÉES : les règlements (reglement_legere) et les échanges annoncés par les postes (echange_legere, origine « poste ») sont
-- effacés ; les remises du 123 restent. Les fonctions du 123 (balance, historique, courriels de remise) sont remises telles quelles.
-- Rejouable.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_confreres(text, uuid);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_reglement_declarer(text, text, uuid, uuid, text, text, numeric, text);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_mouvement_traiter(text, text, uuid, text, uuid, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_reglements(text, uuid, uuid, text, date, date, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_a_confirmer(text, uuid);
DROP FUNCTION IF EXISTS cloud_poste_legere_reglement_annoncer(text, uuid, bigint, text, text, numeric, text, bigint);
DROP FUNCTION IF EXISTS cloud_poste_legere_echange_annoncer(text, uuid, bigint, text, text, jsonb);
DROP FUNCTION IF EXISTS cloud_poste_legere_traiter(text, text, uuid, text, text, bigint);
DROP FUNCTION IF EXISTS cloud_poste_legere_mouvements(text, timestamptz);
DROP FUNCTION IF EXISTS cloud_legere_mouvements_avis_a_envoyer(integer);
DROP FUNCTION IF EXISTS cloud_legere_mouvements_avis_noter(uuid, boolean);
DROP FUNCTION IF EXISTS cloud_legere_nom_officine(uuid);
DROP TABLE IF EXISTS reglement_legere;

-- Registre : échanges annoncés par les postes effacés, colonnes et contraintes du 124 retirées, états du 123 remis
DO $registre$
BEGIN
    IF to_regclass('public.echange_legere') IS NOT NULL THEN
        IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'echange_legere' AND column_name = 'origine') THEN
            EXECUTE 'DELETE FROM echange_legere WHERE origine = ''poste''';
        END IF;
        ALTER TABLE echange_legere DROP CONSTRAINT IF EXISTS ck_echange_legere_origine;
        IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_legere_etat' AND conrelid = 'echange_legere'::regclass
                   AND pg_get_constraintdef(oid) LIKE '%annonce%') THEN
            ALTER TABLE echange_legere DROP CONSTRAINT ck_echange_legere_etat;
            ALTER TABLE echange_legere ADD CONSTRAINT ck_echange_legere_etat CHECK (etat IN ('valide', 'contestee'));
        END IF;
        DROP INDEX IF EXISTS ux_echange_legere_poste;
        DROP INDEX IF EXISTS ix_echange_legere_confrere_maj;
        ALTER TABLE echange_legere DROP COLUMN IF EXISTS origine, DROP COLUMN IF EXISTS poste_ref, DROP COLUMN IF EXISTS poste_numero,
            DROP COLUMN IF EXISTS traite_le, DROP COLUMN IF EXISTS modifie_le;
    END IF;
END $registre$;

-- Fonctions du 123 remises (type de retour du 123)
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_balance(text, uuid, date, date, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_echanges(text, uuid, uuid, text, date, date, integer, integer);
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_echanges(p_empreinte_jeton text, p_officine uuid, p_confrere uuid, p_sens text,
    p_du date, p_au date, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, echange_le timestamptz, confrere uuid, officine text, wilaya_code text, wilaya text, sens text,
               demande_numero text, boites bigint, valeur numeric, etat text, conteste_raison text, solde_apres numeric)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_echanges');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    WITH s AS (
        SELECT e.*, sum(CASE WHEN e.etat <> 'valide' THEN 0 WHEN e.sens = 'donne' THEN e.valeur ELSE -e.valeur END)
                        OVER (PARTITION BY e.confrere ORDER BY e.echange_le, e.id) AS solde
        FROM echange_legere e WHERE e.legere = p_officine
    )
    SELECT count(*) OVER (), s.id, s.echange_le, s.confrere, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, s.sens, s.demande_numero,
           (SELECT coalesce(sum((x ->> 'quantite')::int), 0) FROM jsonb_array_elements(s.lignes) x), s.valeur, s.etat, s.conteste_raison, s.solde
    FROM s
    JOIN officine f ON f.id = s.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = s.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE (p_confrere IS NULL OR s.confrere = p_confrere) AND (p_sens IS NULL OR s.sens = p_sens)
      AND (p_du IS NULL OR (s.echange_le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
      AND (p_au IS NULL OR (s.echange_le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
    ORDER BY s.echange_le DESC, s.id DESC
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_balance(p_empreinte_jeton text, p_officine uuid, p_du date, p_au date, p_page int, p_taille int)
RETURNS TABLE (total bigint, confrere uuid, officine text, wilaya_code text, wilaya text, donne numeric, recu numeric, contestee numeric,
               echanges bigint, solde numeric)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_balance');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    WITH e AS (
        SELECT x.*, (x.echange_le AT TIME ZONE 'Africa/Algiers')::date AS jour FROM echange_legere x
        WHERE x.legere = p_officine AND (p_au IS NULL OR (x.echange_le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
    ), b AS (
        SELECT e.confrere,
               coalesce(sum(e.valeur) FILTER (WHERE e.etat = 'valide' AND e.sens = 'donne' AND (p_du IS NULL OR e.jour >= p_du)), 0) AS donne,
               coalesce(sum(e.valeur) FILTER (WHERE e.etat = 'valide' AND e.sens = 'recu' AND (p_du IS NULL OR e.jour >= p_du)), 0) AS recu,
               coalesce(sum(e.valeur) FILTER (WHERE e.etat = 'contestee' AND (p_du IS NULL OR e.jour >= p_du)), 0) AS contestee,
               count(*) FILTER (WHERE p_du IS NULL OR e.jour >= p_du) AS echanges,
               coalesce(sum(CASE WHEN e.etat <> 'valide' THEN 0 WHEN e.sens = 'donne' THEN e.valeur ELSE -e.valeur END), 0) AS solde
        FROM e GROUP BY e.confrere
    )
    SELECT count(*) OVER (), b.confrere, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, b.donne, b.recu, b.contestee, b.echanges, b.solde
    FROM b
    JOIN officine f ON f.id = b.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = b.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    ORDER BY abs(b.solde) DESC, coalesce(o.nom, f.libelle), b.confrere
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_legere_echanges_avis_a_envoyer(p_limite int)
RETURNS TABLE (echange_id uuid, email text, officine text, demande_numero text, valeur numeric, echange_le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    RETURN QUERY
    SELECT e.id, cd.email, coalesce(o.nom, f.libelle), e.demande_numero, e.valeur, e.echange_le
    FROM echange_legere e
    JOIN officine f ON f.id = e.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = e.confrere
    JOIN compte_officine x ON x.officine_id = e.legere AND x.retire_le IS NULL
    JOIN compte_distant cd ON cd.id = x.compte_id AND cd.actif AND cd.role = 'titulaire' AND cd.email IS NOT NULL
    WHERE e.sens = 'donne' AND e.avis_envoye_le IS NULL AND e.avis_essais < 3 AND e.avis_prochain <= now()
    ORDER BY e.echange_le, e.id
    LIMIT least(greatest(coalesce(p_limite, 50), 1), 200);
END $$;

DO $droits$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_ecran_titulaire_legere_echanges(text,uuid,uuid,text,date,date,integer,integer)',
                             'cloud_ecran_titulaire_legere_balance(text,uuid,date,date,integer,integer)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
    REVOKE ALL ON FUNCTION cloud_legere_echanges_avis_a_envoyer(integer) FROM PUBLIC;
    GRANT EXECUTE ON FUNCTION cloud_legere_echanges_avis_a_envoyer(integer) TO pharma_cloud_api;
END $droits$;

COMMENT ON FUNCTION cloud_ecran_titulaire_legere_echanges(text, uuid, uuid, text, date, date, integer, integer) IS 'Lot 6 H2-3 (script 123) : historique des échanges de l''officine légère (paginé, filtres) avec le solde par confrère après chaque ligne.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_balance(text, uuid, date, date, integer, integer) IS 'Lot 6 H2-3 (script 123) : balance par confrère (donné, reçu, contesté sur la période ; solde à la fin de la période).';
COMMENT ON FUNCTION cloud_legere_echanges_avis_a_envoyer(integer) IS 'Lot 6 H2-3 (script 123) : courriels de remise à envoyer au titulaire léger (n° DEM, confrère, valeur) ; aucun produit ni patient.';
