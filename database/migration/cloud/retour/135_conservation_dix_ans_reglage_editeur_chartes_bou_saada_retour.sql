-- =====================================================================
-- Retour du script central 135 : limite de conservation ramenée à 6 ans civils (défauts 6 ; les valeurs réglées restent, toujours
-- permises) ; réglage de l'éditeur retiré (cloud_descendants du 011 remise ; l'élément « reglage_editeur » déjà descendu reste dans les
-- officines tel quel) ; empreintes des chartes retirées (les empreintes posées depuis le 135 sont perdues : restaurer la sauvegarde
-- pour les garder) ; wilaya 68 de nouveau « Bou Saada ». Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

CREATE OR REPLACE FUNCTION cloud_descendants(p_apres bigint)
RETURNS TABLE (nom_table text, cle text, version bigint, donnees jsonb, version_max bigint)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_officine_courante(); v_max bigint; v_n bigint; v_liberee boolean; m record;
BEGIN
    IF v_off IS NULL THEN RAISE EXCEPTION 'Officine courante non posée (app.officine_id)'; END IF;
    PERFORM cloud_publier_descendant('reglage_central', 'familles_envoyees',
        jsonb_build_object('familles', to_jsonb(cloud_familles_envoyees(v_off))));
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

DROP FUNCTION IF EXISTS cloud_reglage_editeur_regler(uuid, text, boolean, boolean, jsonb, text);
DROP FUNCTION IF EXISTS cloud_reglage_editeur_effectif(uuid);
DROP TABLE IF EXISTS cloud_reglage_editeur;

CREATE OR REPLACE FUNCTION cloud_journal_conservation_limite(p_maintenant timestamptz DEFAULT now()) RETURNS timestamptz
LANGUAGE sql STABLE AS $$
    SELECT make_date(extract(year FROM (p_maintenant AT TIME ZONE 'Africa/Algiers'))::int - 6, 1, 1)::timestamp AT TIME ZONE 'Africa/Algiers'
$$;
COMMENT ON FUNCTION cloud_journal_conservation_limite(timestamptz) IS NULL;
ALTER TABLE cloud_parametre ALTER COLUMN conservation_lots_ans SET DEFAULT 6;
ALTER TABLE cloud_parametre ALTER COLUMN conservation_depart_ans SET DEFAULT 6;
COMMENT ON COLUMN cloud_parametre.purge_journaux_active IS 'Purge de conservation des journaux (6 ans civils) ouverte ; fermée par défaut, ouverte par --purge-journaux activer (script 070).';
COMMENT ON COLUMN cloud_parametre.purge_miroir_active IS 'Purge de conservation des tables miroir (6 ans civils) ouverte ; fermée par défaut, ouverte par --purge-miroir activer (script 071).';

DO $libelles$
DECLARE f regprocedure; d text;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
             WHERE n.nspname = 'public' AND p.prokind = 'f' AND p.proname LIKE 'cloud\_%' AND p.prosrc LIKE '%10 ans civils%' LOOP
        d := pg_get_functiondef(f);
        EXECUTE replace(d, '10 ans civils', '6 ans civils');
    END LOOP;
END $libelles$;
COMMENT ON FUNCTION cloud_purger_journaux_lot(integer) IS 'Conservation des journaux (script 070) : un lot de purge (6 ans civils), verrou purge_journaux_active ; rappeler tant que le statut est « lot ».';
COMMENT ON FUNCTION cloud_purger_miroir_lot(integer) IS 'Conservation des tables miroir (script 071) : un lot de purge (6 ans civils), verrou purge_miroir_active ; rappeler tant que le statut est « lot ».';
COMMENT ON TABLE patient_stat_jour IS 'Tracodex Qarib (script 100) : compteurs par officine et par jour (entonnoir, annulations par auteur, montant annoncé non vendu) ; AUCUN pseudonyme, dossier, réservation ni employé ; gardée 6 ans civils (cloud_patient_purger) ; aucun droit direct.';

DROP TRIGGER IF EXISTS trg_reseau_signature_empreinte ON reseau_signature;
DROP TRIGGER IF EXISTS trg_reseau_defaut_adhesion_empreinte ON reseau_defaut_adhesion;
DROP FUNCTION IF EXISTS cloud_charte_empreinte_signature();
ALTER TABLE reseau_signature DROP CONSTRAINT IF EXISTS ck_reseau_signature_charte_empreinte;
ALTER TABLE reseau_defaut_adhesion DROP CONSTRAINT IF EXISTS ck_reseau_defaut_adhesion_charte_empreinte;
ALTER TABLE reseau_signature DROP COLUMN IF EXISTS charte_empreinte;
ALTER TABLE reseau_defaut_adhesion DROP COLUMN IF EXISTS charte_empreinte;

UPDATE ref_wilaya SET nom = 'Bou Saada' WHERE code = '68' AND nom = 'Bou Saâda';
