-- =====================================================================
-- 126 -- Lot 6 H2-5 : envoi de demandes de produits par une officine légère à ses confrères équipés reliés (« go all H2 » du titulaire
--        du 2026-12-11 ; plan docs/plan-confreres-hors-tracodex.md, section 2.7 ; Q2, Q5, Q10, Q16 validées ; H-S3).
-- Prérequis : 001 à 125 (109 : demandes entre officines ; 121 : relations ; 122 : réponse de la légère ; 125 : référentiel des produits).
--   * Écrans du titulaire léger (pharma_cloud_ecrans, droit « consulter » sur SON officine légère, service « echanges » ouvert) :
--       - cloud_ecran_titulaire_legere_produits : recherche dans le référentiel des produits du central (H2-0), SANS les psychotropes ni
--         les stupéfiants ni les produits retirés (jamais proposés), 3 caractères au moins, paginée ;
--       - cloud_ecran_titulaire_legere_demande_envoyer : demande à un confrère équipé RELIÉ (relation acceptée ; jamais à une autre
--         officine légère, Q16), produits du référentiel seulement (n° du référentiel, JAMAIS de texte libre, S3), 1 à 20 produits
--         différents, 1 à 999 boîtes, patient qui attend ou revient. REFUS « psychotrope » si un produit est classé psychotrope ou
--         stupéfiant au référentiel (contrôle du central ; le poste refuse aussi à la réception), « retire » si un produit est retiré.
--         Limites du script 109 sans plafond mensuel (Q10) : 30 demandes par jour, 20 ouvertes vers une même officine. N° DEM donné par
--         le central (suite de l'officine légère par année). Nom de l'employé qui demande : nom du compte du titulaire (Q5). SANS code
--         (Q2 : la session a son code à la connexion ; une demande n'engage pas le solde). Échéance 24 heures. L'officine équipée la reçoit
--         par la relève (cloud_poste_confrere_file, inchangée), y répond et remet depuis son poste (fonctions du script 109) ;
--       - cloud_ecran_titulaire_legere_demandes_envoyees : demandes ENVOYÉES, liste paginée et filtrée (état) ;
--       - cloud_ecran_titulaire_legere_demande_annuler : annulation d'une demande envoyée ou acceptée (raison de 3 à 200 caractères) ;
--       - cloud_ecran_titulaire_legere_demande_recue : « reçu » d'une demande remise par le confrère (état « recue », comme la clôture du
--         poste). La valeur de ce qui a été remis entre au registre de la légère par l'annonce du poste (script 124, échange à confirmer).
--   * Journal : cloud_journaliser des deux officines (n° DEM, nombre de lignes ; sans produit ni employé) ; journal des accès pour chaque
--     lecture et chaque écriture du titulaire léger, refus compris.
-- Aucune fonction existante n'est redéfinie. Idempotent. Retour : retour/126_demandes_envoyees_officine_legere_retour.sql (les fonctions
-- seulement ; les demandes déjà envoyées restent dans demande_officine et suivent le circuit du script 109).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.referentiel_produit') IS NULL OR to_regprocedure('public.cloud_relation_legere_acceptee(uuid,uuid)') IS NULL
       OR to_regprocedure('public.cloud_confrere_lignes(jsonb)') IS NULL OR to_regprocedure('public.cloud_legere_raison_refus(text,text)') IS NULL THEN
        RAISE EXCEPTION 'Script central 126 : passer d''abord les scripts 001 à 125. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Recherche dans le référentiel (titulaire léger) ----
-- Texte de 3 à 60 caractères (marque, DCI, n° d'enregistrement, dosage, forme ; sans majuscules ni accents) ; jamais de psychotrope, de
-- stupéfiant ni de produit retiré ; page de 10 à 50. Rien si la session n'est pas ouverte, si l'officine n'est pas légère ou si le
-- service est fermé.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_produits(p_empreinte_jeton text, p_officine uuid, p_texte text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, marque text, dci text, dosage text, forme text, conditionnement text, num_enregistrement text, situation text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 10), 10), 50); v_page int := greatest(coalesce(p_page, 1), 1);
        v_texte text := cloud_majuscule_sans_accent(btrim(left(coalesce(p_texte, ''), 60)));
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_produits');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) OR NOT cloud_legere_service_ouvert(p_officine, 'echanges') OR char_length(v_texte) < 3 THEN
        RETURN;
    END IF;
    RETURN QUERY
    SELECT count(*) OVER (), p.id, p.marque, p.dci, p.dosage, p.forme, p.conditionnement, p.num_enregistrement, p.situation
    FROM referentiel_produit p
    WHERE p.classe NOT IN ('psychotrope', 'stupefiant') AND p.situation <> 'retire'
      AND p.recherche LIKE '%' || replace(replace(replace(v_texte, '\', '\\'), '%', '\%'), '_', '\_') || '%'
    ORDER BY p.marque NULLS LAST, p.dosage NULLS LAST, p.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Produits choisis (n° du référentiel), pour réafficher la demande en cours de saisie : jamais de psychotrope, de stupéfiant ni de retiré.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_produits_choisis(p_empreinte_jeton text, p_officine uuid, p_ids bigint[])
RETURNS TABLE (id bigint, marque text, dci text, dosage text, forme text, conditionnement text, num_enregistrement text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_produits');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) OR NOT cloud_legere_service_ouvert(p_officine, 'echanges')
       OR p_ids IS NULL OR cardinality(p_ids) > 20 THEN
        RETURN;
    END IF;
    RETURN QUERY
    SELECT p.id, p.marque, p.dci, p.dosage, p.forme, p.conditionnement, p.num_enregistrement
    FROM referentiel_produit p
    WHERE p.id = ANY (p_ids) AND p.classe NOT IN ('psychotrope', 'stupefiant') AND p.situation <> 'retire'
    ORDER BY array_position(p_ids, p.id);
END $$;

-- ---- 2. Envoi d'une demande (titulaire léger, sans code) ----
-- p_lignes : [{produit: n° du référentiel, quantite: 1 à 999}] ; aucune autre clé (pas de texte libre). Statuts : ok, refuse (pas son
-- officine ou pas légère), service, destinataire (inconnu, résilié, ou officine légère), relation (relation non acceptée), lignes
-- (forme, doublon, produit inconnu, autre clé), psychotrope, retire, patient (ni « attend » ni « revient »), limite (30 par jour),
-- ouvertes (20 ouvertes vers ce confrère).
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demande_envoyer(p_empreinte_jeton text, p_officine uuid, p_destinataire uuid,
    p_patient_attend boolean, p_lignes jsonb)
RETURNS TABLE (statut text, demande_id uuid, numero text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; r text; v_type text; v_lignes jsonb; v_id uuid; v_numero text; v_employe text; v_annee text := to_char(now() AT TIME ZONE 'Africa/Algiers', 'YYYY');
        v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date; v_suite bigint; e jsonb; v_ids bigint[] := '{}'; v_qtes int[] := '{}';
        v_forme boolean := true;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_demande_envoi');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN QUERY SELECT 'refuse'::text, NULL::uuid, NULL::text; RETURN; END IF;
    PERFORM cloud_confrere_expirer();
    SELECT o.type INTO v_type FROM officine o WHERE o.id = p_destinataire AND o.resiliee_le IS NULL;
    -- Forme des lignes, une à une (aucune conversion avant le contrôle de forme) : objet {produit, quantite} sans autre clé
    IF p_lignes IS NULL OR jsonb_typeof(p_lignes) <> 'array' OR jsonb_array_length(p_lignes) NOT BETWEEN 1 AND 20 THEN
        v_forme := false;
    ELSE
        FOR e IN SELECT x FROM jsonb_array_elements(p_lignes) x LOOP
            IF jsonb_typeof(e) <> 'object' OR EXISTS (SELECT 1 FROM jsonb_object_keys(e) k WHERE k NOT IN ('produit', 'quantite'))
               OR jsonb_typeof(e -> 'produit') IS DISTINCT FROM 'number' OR (e ->> 'produit') !~ '^[0-9]{1,18}$'
               OR jsonb_typeof(e -> 'quantite') IS DISTINCT FROM 'number' OR (e ->> 'quantite') !~ '^[0-9]{1,3}$' THEN
                v_forme := false; EXIT;
            END IF;
            IF (e ->> 'quantite')::int NOT BETWEEN 1 AND 999 OR (e ->> 'produit')::bigint = ANY (v_ids)
               OR NOT EXISTS (SELECT 1 FROM referentiel_produit p WHERE p.id = (e ->> 'produit')::bigint) THEN
                v_forme := false; EXIT;
            END IF;
            v_ids := v_ids || (e ->> 'produit')::bigint;
            v_qtes := v_qtes || (e ->> 'quantite')::int;
        END LOOP;
    END IF;
    r := CASE WHEN NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN 'service'
              WHEN p_destinataire IS NULL OR p_destinataire = p_officine OR v_type IS DISTINCT FROM 'equipee' THEN 'destinataire'
              WHEN NOT cloud_relation_legere_acceptee(p_destinataire, p_officine) THEN 'relation'
              WHEN NOT v_forme THEN 'lignes'
              WHEN EXISTS (SELECT 1 FROM referentiel_produit p WHERE p.id = ANY (v_ids) AND p.classe IN ('psychotrope', 'stupefiant')) THEN 'psychotrope'
              WHEN EXISTS (SELECT 1 FROM referentiel_produit p WHERE p.id = ANY (v_ids) AND p.situation = 'retire') THEN 'retire'
              WHEN p_patient_attend IS NULL THEN 'patient'
              WHEN (SELECT count(*) FROM demande_officine d WHERE d.emettrice = p_officine AND (d.cree_le AT TIME ZONE 'Africa/Algiers')::date = v_jour) >= 30 THEN 'limite'
              WHEN (SELECT count(*) FROM demande_officine d WHERE d.emettrice = p_officine AND d.destinataire = p_destinataire
                                                              AND d.etat IN ('envoyee', 'acceptee', 'remise')) >= 20 THEN 'ouvertes' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_demande_envoi', 'refus', r);
        IF r = 'psychotrope' THEN
            PERFORM cloud_journaliser(p_officine, NULL, 'confrere_demande_refusee', 'demande à un confrère refusée (psychotrope ou stupéfiant)');
        END IF;
        RETURN QUERY SELECT r, NULL::uuid, NULL::text; RETURN;
    END IF;
    -- Lignes au format du script 109 : nom du produit (marque, dosage, forme), n° d'enregistrement, quantité ; contrôle cloud_confrere_lignes
    SELECT jsonb_agg(jsonb_build_object(
               'produit', left(btrim(regexp_replace(concat_ws(' ', p.marque, p.dosage, p.forme), '[[:cntrl:]<>]', ' ', 'g')), 120),
               'num_enregistrement', CASE WHEN char_length(p.num_enregistrement) <= 40 AND p.num_enregistrement !~ '[[:cntrl:]<>]' THEN p.num_enregistrement END,
               'quantite', v_qtes[a.n]) ORDER BY a.n)
      INTO v_lignes
      FROM unnest(v_ids) WITH ORDINALITY AS a(pid, n) JOIN referentiel_produit p ON p.id = a.pid;
    v_lignes := cloud_confrere_lignes(v_lignes);
    IF v_lignes IS NULL THEN
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_demande_envoi', 'refus', 'lignes');
        RETURN QUERY SELECT 'lignes'::text, NULL::uuid, NULL::text; RETURN;
    END IF;
    SELECT coalesce(nullif(regexp_replace(left(btrim(c.nom), 80), '[[:cntrl:]<>]', ' ', 'g'), ''), 'Titulaire') INTO v_employe
      FROM compte_distant c WHERE c.id = t.compte_id;
    IF char_length(btrim(coalesce(v_employe, ''))) < 2 THEN v_employe := 'Titulaire'; END IF;
    v_employe := btrim(v_employe);
    -- N° DEM : suite de l'officine légère dans l'année (verrou sur l'officine : deux envois simultanés ne prennent pas le même n°)
    PERFORM 1 FROM officine o WHERE o.id = p_officine FOR UPDATE;
    SELECT coalesce(max(substring(d.numero FROM '^DEM-[0-9]{4}-([0-9]+)$')::bigint), 0) + 1 INTO v_suite
      FROM demande_officine d WHERE d.emettrice = p_officine AND d.numero LIKE 'DEM-' || v_annee || '-%';
    v_numero := 'DEM-' || v_annee || '-' || lpad(v_suite::text, 5, '0');
    INSERT INTO demande_officine (emettrice, destinataire, numero, employe, patient_attend, lignes, echeance)
    VALUES (p_officine, p_destinataire, v_numero, v_employe, p_patient_attend, v_lignes, now() + interval '24 hours')
    RETURNING demande_officine.id INTO v_id;
    PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_demande_envoyee', 'ok', 'demande:' || lower(v_numero));
    PERFORM cloud_journaliser(p_officine, NULL, 'confrere_demande_envoyee', format('demande %s envoyée à l''officine %s (%s ligne(s))', v_numero, p_destinataire, jsonb_array_length(v_lignes)));
    PERFORM cloud_journaliser(p_destinataire, NULL, 'confrere_demande_recue', format('demande %s reçue de l''officine légère %s', v_numero, p_officine));
    RETURN QUERY SELECT 'ok'::text, v_id, v_numero;
END $$;

-- ---- 3. Demandes envoyées (titulaire léger) ----
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_legere_demandes_envoyees(text,uuid,text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_titulaire_legere_demandes_envoyees : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demandes_envoyees(p_empreinte_jeton text, p_officine uuid, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, numero text, officine text, wilaya_code text, wilaya text, commune text, telephone text,
               patient_attend boolean, lignes jsonb, etat text, raison text, reponse jsonb, remise jsonb, echeance timestamptz,
               cree_le timestamptz, modifie_le timestamptz)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_demandes_envoyees');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) OR NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN RETURN; END IF;
    PERFORM cloud_confrere_expirer();
    RETURN QUERY
    SELECT count(*) OVER (), d.id, d.numero, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, o.commune, o.telephone,
           d.patient_attend, d.lignes, d.etat, d.raison, d.reponse, d.remise, d.echeance, d.cree_le, d.modifie_le
    FROM demande_officine d
    JOIN officine f ON f.id = d.destinataire
    LEFT JOIN reseau_officine o ON o.officine_id = d.destinataire
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE d.emettrice = p_officine AND (p_etat IS NULL OR d.etat = p_etat)
    ORDER BY (d.etat = 'remise') DESC, d.modifie_le DESC, d.id
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- ---- 4. Annuler ou marquer « reçu » (titulaire léger, sans code) ----
-- Annuler : demande envoyée ou acceptée, raison de 3 à 200 caractères sans balise. Statuts : ok, refuse, inconnue, service, fige, raison.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demande_annuler(p_empreinte_jeton text, p_officine uuid, p_demande uuid, p_raison text)
RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE t record; d demande_officine; r text; v_raison text := cloud_confrere_texte(p_raison);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_demande_annulation');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN 'refuse'; END IF;
    PERFORM cloud_confrere_expirer();
    SELECT * INTO d FROM demande_officine x WHERE x.id = p_demande AND x.emettrice = p_officine FOR UPDATE;
    r := CASE WHEN d.id IS NULL THEN 'inconnue'
              WHEN NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN 'service'
              WHEN d.etat NOT IN ('envoyee', 'acceptee') THEN 'fige'
              WHEN v_raison IS NULL OR char_length(v_raison) NOT BETWEEN 3 AND 200 OR v_raison ~ '[[:cntrl:]<>]' THEN 'raison' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_demande_annulation', 'refus', r);
        RETURN r;
    END IF;
    UPDATE demande_officine x SET etat = 'annulee', raison = v_raison, modifie_le = now() WHERE x.id = p_demande;
    PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_demande_annulee', 'ok', 'demande:' || lower(d.numero));
    PERFORM cloud_journaliser(p_officine, NULL, 'confrere_demande_annulee', format('demande %s annulée par le titulaire', d.numero));
    PERFORM cloud_journaliser(d.destinataire, NULL, 'confrere_demande_annulee', format('demande %s annulée par l''officine qui demande', d.numero));
    RETURN 'ok';
END $$;

-- « Reçu » : demande remise par le confrère -> reçue. Statuts : ok, refuse, inconnue, service, fige.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demande_recue(p_empreinte_jeton text, p_officine uuid, p_demande uuid) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE t record; d demande_officine; r text;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_demande_recue');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN 'refuse'; END IF;
    SELECT * INTO d FROM demande_officine x WHERE x.id = p_demande AND x.emettrice = p_officine FOR UPDATE;
    r := CASE WHEN d.id IS NULL THEN 'inconnue'
              WHEN NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN 'service'
              WHEN d.etat <> 'remise' THEN 'fige' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_demande_recue', 'refus', r);
        RETURN r;
    END IF;
    UPDATE demande_officine x SET etat = 'recue', modifie_le = now() WHERE x.id = p_demande;
    PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_demande_recue', 'ok', 'demande:' || lower(d.numero));
    PERFORM cloud_journaliser(p_officine, NULL, 'confrere_demande_recue_cloturee', format('demande %s : produits reçus', d.numero));
    PERFORM cloud_journaliser(d.destinataire, NULL, 'confrere_demande_recue_cloturee', format('demande %s : produits reçus par l''officine qui demande', d.numero));
    RETURN 'ok';
END $$;

-- ---- 5. Droits : écrans du titulaire seulement ----
DO $droits$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_ecran_titulaire_legere_produits(text,uuid,text,integer,integer)',
                             'cloud_ecran_titulaire_legere_produits_choisis(text,uuid,bigint[])',
                             'cloud_ecran_titulaire_legere_demande_envoyer(text,uuid,uuid,boolean,jsonb)',
                             'cloud_ecran_titulaire_legere_demandes_envoyees(text,uuid,text,integer,integer)',
                             'cloud_ecran_titulaire_legere_demande_annuler(text,uuid,uuid,text)',
                             'cloud_ecran_titulaire_legere_demande_recue(text,uuid,uuid)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f); END IF;
    END LOOP;
END $droits$;
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_produits(text, uuid, text, integer, integer) IS 'Lot 6 H2-5 (script 126) : recherche du titulaire léger dans le référentiel des produits, sans psychotrope, stupéfiant ni produit retiré';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_produits_choisis(text, uuid, bigint[]) IS 'Lot 6 H2-5 (script 126) : produits choisis pour une demande en cours de saisie (mêmes exclusions)';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_demande_envoyer(text, uuid, uuid, boolean, jsonb) IS 'Lot 6 H2-5 (script 126) : demande d''une officine légère à un confrère équipé relié (produits du référentiel, psychotropes refusés, sans code)';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_demandes_envoyees(text, uuid, text, integer, integer) IS 'Lot 6 H2-5 (script 126) : demandes envoyées par l''officine légère (paginées, filtre d''état)';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_demande_annuler(text, uuid, uuid, text) IS 'Lot 6 H2-5 (script 126) : annulation d''une demande envoyée ou acceptée par l''officine légère (raison)';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_demande_recue(text, uuid, uuid) IS 'Lot 6 H2-5 (script 126) : « reçu » d''une demande remise par le confrère';
