-- =====================================================================
-- Retour arrière du script 121 (lot 6 H2-1 : mise en relation d'une officine équipée avec une officine légère).
-- PERTE DE DONNÉES : les relations sont supprimées (le journal de sécurité garde chaque étape). Les demandes déjà déposées vers une
-- officine légère restent dans demande_officine (elles expirent à 24 heures). Les fonctions cloud_poste_confrere_officines, _demander et
-- _file reprennent leur définition du script 109.
-- Refusé s'il existe une relation, sauf « SET tracodex.retour_121_force = 'oui' ». Rejouable.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $retour$
DECLARE v_donnees boolean := false;
BEGIN
    IF coalesce(current_setting('tracodex.retour_121_force', true), '') = 'oui' THEN RETURN; END IF;
    IF to_regclass('public.relation_legere') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM relation_legere)' INTO v_donnees;
    END IF;
    IF v_donnees THEN
        RAISE EXCEPTION 'Des mises en relation existent : elles seraient perdues. Rien n''a été modifié (forcer : SET tracodex.retour_121_force = ''oui'').';
    END IF;
END $retour$;

DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_relations(text, uuid, text, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_relation_repondre(text, text, uuid, uuid, boolean);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_relation_retirer(text, text, uuid, uuid);
DROP FUNCTION IF EXISTS cloud_poste_relation_demander(text, text);
DROP FUNCTION IF EXISTS cloud_poste_relation_retirer(text, uuid);
DROP FUNCTION IF EXISTS cloud_poste_relations(text);
DROP FUNCTION IF EXISTS cloud_relation_legere_retirer(uuid, text, uuid, text);

-- ---- Fonctions du script 109 remises ----
DO $officines$
BEGIN
    IF to_regprocedure('public.cloud_poste_confrere_officines(text)') IS NOT NULL
       AND pg_get_function_result('public.cloud_poste_confrere_officines(text)'::regprocedure) LIKE '%relation text%' THEN
        DROP FUNCTION public.cloud_poste_confrere_officines(text);
    END IF;
END $officines$;

CREATE OR REPLACE FUNCTION cloud_poste_confrere_officines(p_certificat text)
RETURNS TABLE (officine_id uuid, nom text, telephone text, wilaya_code text, commune text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
    SELECT g.g, coalesce(o.nom, f.libelle), o.telephone, o.wilaya_code, o.commune
    FROM cloud_reseau_groupe_officines(v_off) AS g(g)
    JOIN officine f ON f.id = g.g
    LEFT JOIN reseau_officine o ON o.officine_id = g.g
    ORDER BY lower(coalesce(o.nom, f.libelle)), g.g;
END $$;

CREATE OR REPLACE FUNCTION cloud_poste_confrere_demander(p_certificat text, p_destinataire uuid, p_numero text, p_employe text,
                                                         p_patient_attend boolean, p_lignes jsonb)
RETURNS TABLE (statut text, demande_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_lignes jsonb; v_id uuid; v_employe text := cloud_confrere_texte(p_employe);
        r text; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    PERFORM cloud_confrere_expirer();
    SELECT d.id INTO v_id FROM demande_officine d WHERE d.emettrice = v_off AND d.numero = p_numero;
    IF v_id IS NOT NULL THEN RETURN QUERY SELECT 'ok'::text, v_id; RETURN; END IF;
    v_lignes := cloud_confrere_lignes(p_lignes);
    r := CASE
        WHEN p_destinataire IS NULL OR p_destinataire = v_off OR NOT EXISTS (SELECT 1 FROM officine o WHERE o.id = p_destinataire AND o.resiliee_le IS NULL) THEN 'destinataire'
        WHEN NOT EXISTS (SELECT 1 FROM cloud_reseau_groupe_officines(v_off) g WHERE g = p_destinataire)
            THEN CASE WHEN coalesce((SELECT s.active FROM reseau_rs4_reglage s WHERE s.id = 1), false) THEN 'hors_groupe' ELSE 'indisponible_rs4' END
        WHEN p_numero IS NULL OR p_numero !~ '^DEM-[0-9]{4}-[0-9]{5,}$' THEN 'numero'
        WHEN v_employe IS NULL OR char_length(v_employe) NOT BETWEEN 2 AND 80 OR v_employe ~ '[[:cntrl:]<>]' THEN 'employe'
        WHEN p_patient_attend IS NULL OR v_lignes IS NULL THEN 'lignes'
        WHEN (SELECT count(*) FROM demande_officine d WHERE d.emettrice = v_off AND (d.cree_le AT TIME ZONE 'Africa/Algiers')::date = v_jour) >= 30 THEN 'limite'
        WHEN (SELECT count(*) FROM demande_officine d WHERE d.emettrice = v_off AND d.destinataire = p_destinataire AND d.etat IN ('envoyee', 'acceptee', 'remise')) >= 20 THEN 'ouvertes'
    END;
    IF r IS NOT NULL THEN
        PERFORM cloud_journaliser(v_off, p_certificat, 'confrere_demande_refusee', format('demande à un confrère refusée (%s)', r));
        RETURN QUERY SELECT r, NULL::uuid; RETURN;
    END IF;
    INSERT INTO demande_officine (emettrice, destinataire, numero, employe, patient_attend, lignes, echeance)
    VALUES (v_off, p_destinataire, p_numero, v_employe, p_patient_attend, v_lignes, now() + interval '24 hours')
    RETURNING id INTO v_id;
    PERFORM cloud_journaliser(v_off, p_certificat, 'confrere_demande_envoyee', format('demande %s envoyée à l''officine %s (%s ligne(s))', p_numero, p_destinataire, jsonb_array_length(v_lignes)));
    PERFORM cloud_journaliser(p_destinataire, NULL, 'confrere_demande_recue', format('demande %s reçue de l''officine %s', p_numero, v_off));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

CREATE OR REPLACE FUNCTION cloud_poste_confrere_file(p_certificat text, p_depuis timestamptz DEFAULT NULL)
RETURNS TABLE (sens text, demande_id uuid, numero text, officine_id uuid, officine_nom text, officine_telephone text, officine_wilaya text,
               employe text, patient_attend boolean, lignes jsonb, etat text, raison text, reponse jsonb, remise jsonb,
               echeance timestamptz, cree_le timestamptz, modifie_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    PERFORM cloud_confrere_expirer();
    -- Conservation : demandes closes depuis plus de 90 jours de cette officine effacées
    DELETE FROM demande_officine d WHERE (d.emettrice = v_off OR d.destinataire = v_off)
        AND d.etat IN ('refusee', 'annulee', 'expiree', 'recue') AND d.modifie_le < now() - interval '90 days';
    RETURN QUERY
    SELECT CASE WHEN d.destinataire = v_off THEN 'recue' ELSE 'envoyee' END, d.id, d.numero,
           a.id, coalesce(o.nom, a.libelle), o.telephone, o.wilaya_code,
           d.employe, d.patient_attend, d.lignes, d.etat, d.raison, d.reponse, d.remise, d.echeance, d.cree_le, d.modifie_le
    FROM demande_officine d
    JOIN officine a ON a.id = CASE WHEN d.destinataire = v_off THEN d.emettrice ELSE d.destinataire END
    LEFT JOIN reseau_officine o ON o.officine_id = a.id
    WHERE (d.emettrice = v_off OR d.destinataire = v_off) AND (p_depuis IS NULL OR d.modifie_le > p_depuis)
    ORDER BY d.modifie_le, d.id
    LIMIT 500;
END $$;

DO $droits$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_poste_confrere_officines(text)', 'cloud_poste_confrere_demander(text,uuid,text,text,boolean,jsonb)',
                             'cloud_poste_confrere_file(text,timestamptz)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f);
    END LOOP;
END $droits$;
COMMENT ON FUNCTION cloud_poste_confrere_officines(text) IS 'Lot 2c (script 109) : officines du groupe du titulaire à qui demander un produit (nom, téléphone, wilaya, commune).';
COMMENT ON FUNCTION cloud_poste_confrere_demander(text, uuid, text, text, boolean, jsonb) IS 'Lot 2c (script 109) : demande d''un produit à une officine du groupe (24 heures), idempotente par n° DEM.';
COMMENT ON FUNCTION cloud_poste_confrere_file(text, timestamptz) IS 'Lot 2c (script 109) : demandes reçues et envoyées de l''officine du certificat, modifiées depuis une date ; demandes échues expirées, closes depuis 90 jours effacées.';

DROP FUNCTION IF EXISTS cloud_relation_legere_acceptee(uuid, uuid);
DROP TABLE IF EXISTS relation_legere;
