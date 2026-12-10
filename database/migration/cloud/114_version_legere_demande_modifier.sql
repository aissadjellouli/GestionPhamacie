-- =====================================================================
-- 114 — Version légère, sous-lot 1f : l'éditeur corrige une première demande reçue avant de la traiter (décision du titulaire, 2026-12-10)
--
-- Décisions du 2026-12-10 :
--   * La fiche d'une demande « reçue » se corrige aux écrans de l'éditeur (code « demande », motif, journal) : formule, nom, adresse, wilaya et
--     commune, téléphone, titulaire et son téléphone, n° d'agrément. JAMAIS l'adresse e-mail : c'est celle que le lien a prouvée, les
--     identifiants du titulaire y partent.
--   * La saisie d'origine du pharmacien est GARDÉE (colonne « origine », remplie à la première correction, jamais réécrite ensuite) : preuve de
--     ce qu'il a déclaré ; la fiche montre « corrigé par l'éditeur » et la valeur envoyée.
--   * Journal : les NOMS des champs corrigés et le motif, jamais leurs valeurs (données personnelles).
--   * La création de l'officine légère depuis la demande (113) reprend les valeurs corrigées.
-- Colonnes : demande_premiere.origine, modifie_le, modifie_par. Fonctions : cloud_ecran_legere_demande_modifier, cloud_ecran_legere_demande_origine.
-- Idempotent. Retour arrière : retour/114_version_legere_demande_modifier_retour.sql. Prérequis : 001 à 113.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_ecran_legere_demande_fiche(text,uuid)') IS NULL THEN
        RAISE EXCEPTION 'Script 113 exigé avant 114. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE demande_premiere ADD COLUMN IF NOT EXISTS origine jsonb;
ALTER TABLE demande_premiere ADD COLUMN IF NOT EXISTS modifie_le timestamptz;
ALTER TABLE demande_premiere ADD COLUMN IF NOT EXISTS modifie_par uuid REFERENCES compte_distant (id);
COMMENT ON COLUMN demande_premiere.origine IS 'Script 114 : saisie d''origine du pharmacien (champs corrigeables), gardée à la première correction de l''éditeur ; null = jamais corrigée.';

-- Correction d'une demande reçue. Statuts : ok, inchange, inconnue, deja_traitee, motif, formule, nom, adresse, wilaya, commune, telephone,
-- titulaire, titulaire_telephone, agrement, statuts du code. Téléphones : espaces, points, tirets et parenthèses retirés.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_modifier(p_empreinte_jeton text, p_empreinte_code text, p_demande uuid, p_motif text,
    p_formule text, p_nom text, p_adresse text, p_wilaya text, p_commune integer, p_telephone text, p_titulaire_nom text, p_titulaire_telephone text,
    p_agrement text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; d demande_premiere%ROWTYPE; v_motif text := cloud_ecran_motif(p_motif);
        v_nom text := btrim(coalesce(p_nom, '')); v_adresse text := btrim(coalesce(p_adresse, '')); v_titulaire text := btrim(coalesce(p_titulaire_nom, ''));
        v_agrement text := btrim(coalesce(p_agrement, ''));
        v_tel text := regexp_replace(coalesce(p_telephone, ''), '[[:space:].()-]', '', 'g');
        v_tel_tit text := nullif(regexp_replace(coalesce(p_titulaire_telephone, ''), '[[:space:].()-]', '', 'g'), '');
        v_champs text[] := ARRAY[]::text[];
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO d FROM demande_premiere x WHERE x.id = p_demande FOR UPDATE;
    r := CASE WHEN d.id IS NULL THEN 'inconnue' WHEN d.etat <> 'recue' THEN 'deja_traitee' WHEN v_motif IS NULL THEN 'motif'
              WHEN p_formule IS NULL OR p_formule NOT IN ('legere', 'complete') THEN 'formule'
              WHEN length(v_nom) NOT BETWEEN 2 AND 120 OR v_nom ~ '[[:cntrl:]]' THEN 'nom'
              WHEN length(v_adresse) NOT BETWEEN 5 AND 300 OR v_adresse ~ '[[:cntrl:]]' THEN 'adresse'
              WHEN p_wilaya IS NULL OR NOT EXISTS (SELECT 1 FROM ref_wilaya w WHERE w.code = p_wilaya) THEN 'wilaya'
              WHEN p_commune IS NULL OR NOT EXISTS (SELECT 1 FROM ref_commune c WHERE c.id = p_commune AND c.wilaya_code = p_wilaya) THEN 'commune'
              WHEN v_tel !~ '^\+?[0-9]{8,15}$' THEN 'telephone'
              WHEN length(v_titulaire) NOT BETWEEN 2 AND 120 OR v_titulaire ~ '[[:cntrl:]]' THEN 'titulaire'
              WHEN v_tel_tit IS NOT NULL AND v_tel_tit !~ '^\+?[0-9]{8,15}$' THEN 'titulaire_telephone'
              WHEN length(v_agrement) NOT BETWEEN 3 AND 40 OR v_agrement ~ '[[:cntrl:]]' THEN 'agrement' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_demande_modifiee', 'refus', r);
        RETURN r;
    END IF;
    -- Champs réellement changés (noms seulement : le journal ne reçoit jamais les valeurs)
    IF p_formule IS DISTINCT FROM d.formule THEN v_champs := array_append(v_champs, 'formule'); END IF;
    IF v_nom IS DISTINCT FROM d.officine_nom THEN v_champs := array_append(v_champs, 'nom'); END IF;
    IF v_adresse IS DISTINCT FROM d.adresse THEN v_champs := array_append(v_champs, 'adresse'); END IF;
    IF p_wilaya IS DISTINCT FROM d.wilaya_code THEN v_champs := array_append(v_champs, 'wilaya'); END IF;
    IF p_commune IS DISTINCT FROM d.commune_id THEN v_champs := array_append(v_champs, 'commune'); END IF;
    IF v_tel IS DISTINCT FROM d.telephone THEN v_champs := array_append(v_champs, 'telephone'); END IF;
    IF v_titulaire IS DISTINCT FROM d.titulaire_nom THEN v_champs := array_append(v_champs, 'titulaire'); END IF;
    IF v_tel_tit IS DISTINCT FROM d.titulaire_telephone THEN v_champs := array_append(v_champs, 'titulaire_telephone'); END IF;
    IF v_agrement IS DISTINCT FROM d.agrement THEN v_champs := array_append(v_champs, 'agrement'); END IF;
    IF cardinality(v_champs) = 0 THEN RETURN 'inchange'; END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_modifiee', 'refus', r, NULL);
        RETURN r;
    END IF;
    UPDATE demande_premiere SET
        origine = coalesce(origine, jsonb_build_object('formule', d.formule, 'officine_nom', d.officine_nom, 'adresse', d.adresse, 'wilaya_code', d.wilaya_code,
                    'commune_id', d.commune_id, 'telephone', d.telephone, 'titulaire_nom', d.titulaire_nom, 'titulaire_telephone', d.titulaire_telephone,
                    'agrement', d.agrement)),
        formule = p_formule, officine_nom = v_nom, adresse = v_adresse, wilaya_code = p_wilaya, commune_id = p_commune, telephone = v_tel,
        titulaire_nom = v_titulaire, titulaire_telephone = v_tel_tit, agrement = v_agrement, modifie_le = now(), modifie_par = v.compte_id
    WHERE id = p_demande;
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_demande_modifiee', 'ok', 'demande:' || left(p_demande::text, 8),
        'première demande corrigée par l''éditeur (champs : ' || array_to_string(v_champs, ', ') || ') ; motif : ' || v_motif);
    RETURN 'ok';
END $$;

-- Valeurs envoyées par le pharmacien pour les champs corrigés depuis (aucune ligne si la demande n'a jamais été corrigée) : champ, valeur
-- d'origine lisible (wilaya « code · nom », commune par son nom), date et identifiant de l'auteur de la dernière correction.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_origine(p_empreinte_jeton text, p_demande uuid)
RETURNS TABLE (champ text, envoye text, modifie_le timestamptz, modifie_par text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; d demande_premiere%ROWTYPE; o jsonb; v_par text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO d FROM demande_premiere x WHERE x.id = p_demande;
    IF d.id IS NULL OR d.origine IS NULL THEN RETURN; END IF;
    o := d.origine;
    SELECT c.identifiant INTO v_par FROM compte_distant c WHERE c.id = d.modifie_par;
    RETURN QUERY
    SELECT x.champ, x.envoye, d.modifie_le, v_par
    FROM (VALUES
        ('formule', o ->> 'formule', (o ->> 'formule') IS DISTINCT FROM d.formule, 1),
        ('officine', o ->> 'officine_nom', (o ->> 'officine_nom') IS DISTINCT FROM d.officine_nom, 2),
        ('adresse', o ->> 'adresse', (o ->> 'adresse') IS DISTINCT FROM d.adresse, 3),
        ('wilaya', (o ->> 'wilaya_code') || ' · ' || coalesce((SELECT w.nom FROM ref_wilaya w WHERE w.code = o ->> 'wilaya_code'), 'inconnue'),
            (o ->> 'wilaya_code') IS DISTINCT FROM d.wilaya_code, 4),
        ('commune', coalesce((SELECT c.nom FROM ref_commune c WHERE c.id = (o ->> 'commune_id')::integer), 'non reconnue'),
            (o ->> 'commune_id')::integer IS DISTINCT FROM d.commune_id, 5),
        ('telephone', o ->> 'telephone', (o ->> 'telephone') IS DISTINCT FROM d.telephone, 6),
        ('titulaire_nom', o ->> 'titulaire_nom', (o ->> 'titulaire_nom') IS DISTINCT FROM d.titulaire_nom, 7),
        ('titulaire_telephone', coalesce(o ->> 'titulaire_telephone', '—'), (o ->> 'titulaire_telephone') IS DISTINCT FROM d.titulaire_telephone, 8),
        ('agrement', o ->> 'agrement', (o ->> 'agrement') IS DISTINCT FROM d.agrement, 9)) AS x(champ, envoye, change, ordre)
    WHERE x.change
    ORDER BY x.ordre;
END $$;

-- ---- Droits ----
DO $fonctions$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_ecran_legere_demande_modifier(text,text,uuid,text,text,text,text,text,integer,text,text,text,text)',
                             'cloud_ecran_legere_demande_origine(text,uuid)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $fonctions$;

COMMENT ON FUNCTION cloud_ecran_legere_demande_modifier(text,text,uuid,text,text,text,text,text,integer,text,text,text,text) IS
    'Script 114 : correction d''une première demande reçue par l''éditeur (code, motif ; jamais l''e-mail) ; saisie d''origine gardée ; journal sans valeurs.';
COMMENT ON FUNCTION cloud_ecran_legere_demande_origine(text,uuid) IS 'Script 114 : valeurs envoyées par le pharmacien pour les champs corrigés depuis.';
