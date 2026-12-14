-- =====================================================================
-- 137 -- Base CENTRALE : Tracodex Qarib conforme (décisions du titulaire du 2026-12-13 ; docs/veille-reglementaire.md § 9)
--   1. Qarib ne donne JAMAIS de prix (loi 18-05 art. 3 et 6) : patient_reservation_ligne.prix_annonce devient facultatif (NOT NULL retiré) ;
--      un déclencheur le force à vide à chaque nouvelle ligne et interdit de le changer ensuite (trg_patient_reservation_ligne_sans_prix).
--      Les prix déjà enregistrés restent en base (aucune donnée effacée) mais ne sont plus jamais rendus : désignation des lignes (091),
--      réponse du complément (092), résumé du dossier (091), vue du relais (096), retrait par code (095) et réservations de l'officine (096)
--      redéfinis sans prix (même signature : la colonne « prix » des deux dernières reste, toujours vide). Un membre « prix » envoyé par
--      un poste est refusé (statut « format »).
--   2. Psychotropes EXCLUS : la garde du central reconnaît aussi un produit par sa classe (psychotrope ou stupéfiant), en plus de sa liste
--      de psychotropes et du repère « sensible » : l'ordonnance entière est refusée, aucune mise de côté.
--   Les statistiques gardent leurs compteurs ; les nouveaux montants annoncés sont nuls (le portail ne les affiche plus).
--   Rejeu d'un des scripts 091, 092, 093, 095 ou 096 après celui-ci : repasser le 137 ensuite (le déclencheur garde de toute façon les prix vides).
--   Prérequis : 001 à 136. Retour : retour/137_qarib_sans_prix_psychotropes_exclus_retour.sql. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.patient_reservation_ligne') IS NULL OR to_regprocedure('public.cloud_patient_relais_vue(uuid)') IS NULL
       OR to_regprocedure('public.cloud_poste_patient_reservations(text,uuid)') IS NULL OR to_regclass('public.cloud_reglage_editeur') IS NULL THEN
        RAISE EXCEPTION 'Passer les scripts centraux 001 à 136 avant 137. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Aucun prix enregistré ----
ALTER TABLE patient_reservation_ligne ALTER COLUMN prix_annonce DROP NOT NULL;
COMMENT ON COLUMN patient_reservation_ligne.prix_annonce IS 'Script 137 : TOUJOURS VIDE depuis le 2026-12-13 (Qarib ne donne jamais de prix) ; les valeurs antérieures restent, jamais rendues.';

CREATE OR REPLACE FUNCTION cloud_patient_reservation_ligne_sans_prix() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    -- Script 137 : une nouvelle ligne n'a jamais de prix ; une ligne existante ne change jamais de prix
    IF TG_OP = 'INSERT' THEN NEW.prix_annonce := NULL;
    ELSE NEW.prix_annonce := OLD.prix_annonce;
    END IF;
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION cloud_patient_reservation_ligne_sans_prix() FROM PUBLIC;
COMMENT ON FUNCTION cloud_patient_reservation_ligne_sans_prix() IS 'Tracodex Qarib (script 137) : aucun prix sur une ligne mise de côté (vide à l''insertion, jamais changé ensuite) ; interne.';
CREATE OR REPLACE TRIGGER trg_patient_reservation_ligne_sans_prix BEFORE INSERT OR UPDATE OF prix_annonce ON patient_reservation_ligne
    FOR EACH ROW EXECUTE FUNCTION cloud_patient_reservation_ligne_sans_prix();

-- ---- 2. Fonctions redéfinies sans prix (et garde psychotrope renforcée) ----
CREATE OR REPLACE FUNCTION cloud_poste_patient_designer_lignes(p_certificat text, p_dossier uuid, p_lignes jsonb, p_employe bigint)
RETURNS TABLE (statut text, etat_dossier text, nb_disponibles integer, nb_manquants integer, nb_a_voir_comptoir integer)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE
    v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g patient_reglage_editeur; d patient_dossier; j record; l jsonb; i int := 0;
    v_lib text; v_qte int; v_prod bigint; v_disp boolean; v_cle text; v_psy boolean; v_trouve boolean; v_etat text;
    v_nb_disp int := 0; v_nb_man int := 0; v_nb_vc int := 0; v_res uuid; v_code record; v_delai int; v_dossier_etat text; v_psychotrope boolean := false;
BEGIN
    -- Script 137 (2026-12-13) : Qarib ne donne JAMAIS de prix ; un membre « prix » est refusé (format) ; psychotrope reconnu aussi par sa classe
    IF p_employe IS NULL OR p_lignes IS NULL OR jsonb_typeof(p_lignes) <> 'array' OR jsonb_array_length(p_lignes) NOT BETWEEN 1 AND 30 THEN
        RETURN QUERY SELECT 'format'::text, NULL::text, NULL::int, NULL::int, NULL::int; RETURN;
    END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = p_dossier FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text, NULL::text, NULL::int, NULL::int, NULL::int; RETURN; END IF;
    IF d.etat <> 'juge_conforme' OR NOT EXISTS (SELECT 1 FROM patient_jugement x WHERE x.dossier_id = p_dossier AND x.officine_id = v_off AND x.decision = 'conforme') THEN
        RETURN QUERY SELECT 'etat'::text, d.etat, NULL::int, NULL::int, NULL::int; RETURN;
    END IF;

    -- Contrôle de forme de TOUTES les lignes avant toute écriture
    FOR l IN SELECT * FROM jsonb_array_elements(p_lignes) LOOP
        IF jsonb_typeof(l) <> 'object' OR (l - ARRAY['libelle', 'quantite', 'produit_id', 'disponible']) <> '{}'::jsonb
           OR jsonb_typeof(l -> 'libelle') IS DISTINCT FROM 'string' OR char_length(l ->> 'libelle') NOT BETWEEN 1 AND 200 OR (l ->> 'libelle') ~ '[<>[:cntrl:]]'
           OR jsonb_typeof(l -> 'quantite') IS DISTINCT FROM 'number' OR (l ->> 'quantite') !~ '^[0-9]{1,3}$' OR (l ->> 'quantite')::int NOT BETWEEN 1 AND 999
           OR jsonb_typeof(l -> 'disponible') IS DISTINCT FROM 'boolean'
           OR (l ? 'produit_id' AND jsonb_typeof(l -> 'produit_id') NOT IN ('null', 'number'))
           OR (l ? 'produit_id' AND jsonb_typeof(l -> 'produit_id') = 'number' AND (l ->> 'produit_id') !~ '^[0-9]{1,18}$')
           OR ((l -> 'disponible')::text = 'true' AND coalesce(jsonb_typeof(l -> 'produit_id'), 'null') <> 'number') THEN
            RETURN QUERY SELECT 'format'::text, NULL::text, NULL::int, NULL::int, NULL::int; RETURN;
        END IF;
    END LOOP;

    -- Psychotrope ou produit sensible dans le catalogue de l'officine : l'ordonnance entière est refusée
    FOR l IN SELECT * FROM jsonb_array_elements(p_lignes) LOOP
        IF jsonb_typeof(l -> 'produit_id') = 'number' THEN
            SELECT coalesce(nullif(btrim(p.liste_psychotrope), '') IS NOT NULL OR coalesce(p.sensible, false) OR p.classe IN ('psychotrope', 'stupefiant'), false) INTO v_psy FROM produit p
            WHERE p.officine_id = v_off AND p.id = (l ->> 'produit_id')::bigint AND p.sync_absente_le IS NULL;
            IF coalesce(v_psy, false) THEN v_psychotrope := true; EXIT; END IF;
        END IF;
    END LOOP;
    IF v_psychotrope THEN
        INSERT INTO patient_jugement (dossier_id, officine_id, rang, employe_id, decision, motif, compte, bascule_auto)
        VALUES (p_dossier, v_off, d.choix_courant, p_employe, 'non_conforme', 'psychotrope_sensible', true, true);
        PERFORM cloud_patient_effacer_dossier(p_dossier, 'refus');
        UPDATE patient_dossier SET etat = 'refuse_psychotrope', echeance = NULL, clos_le = now(), motif_fin = 'psychotrope_sensible' WHERE id = p_dossier;
        PERFORM cloud_patient_refus_enregistrer(d.pseudonyme, 'psychotrope_sensible');
        PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'message', jsonb_build_object('code', 'refus_psychotrope_sensible', 'dossier', p_dossier, 'compte', true, 'renvoiPossible', false));
        PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
        PERFORM cloud_journaliser(v_off, NULL, 'patient_jugement', 'ordonnance refusée à la désignation des lignes (motif jamais journalisé)');
        RETURN QUERY SELECT 'psychotrope'::text, 'refuse_psychotrope'::text, 0, 0, 0; RETURN;
    END IF;

    -- Lignes de l'ordonnance
    DELETE FROM patient_dossier_ligne WHERE dossier_id = p_dossier;
    FOR l IN SELECT * FROM jsonb_array_elements(p_lignes) LOOP
        i := i + 1;
        v_lib := l ->> 'libelle'; v_qte := (l ->> 'quantite')::int; v_disp := (l -> 'disponible')::text = 'true';
        v_prod := CASE WHEN jsonb_typeof(l -> 'produit_id') = 'number' THEN (l ->> 'produit_id')::bigint END;
        v_cle := NULL; v_trouve := false;
        IF v_prod IS NOT NULL THEN
            SELECT true, cloud_reseau_cle(p.num_enregistrement, p.code_barre) INTO v_trouve, v_cle FROM produit p
            WHERE p.officine_id = v_off AND p.id = v_prod AND p.sync_absente_le IS NULL;
        END IF;
        v_etat := CASE WHEN v_prod IS NULL THEN 'a_voir_comptoir' WHEN v_disp THEN 'disponible' WHEN v_cle IS NULL THEN 'a_voir_comptoir' ELSE 'manquant' END;
        INSERT INTO patient_dossier_ligne (dossier_id, ligne, libelle, quantite, produit_id, cle, etat) VALUES (p_dossier, i, v_lib, v_qte, v_prod, v_cle, v_etat);
        IF v_etat = 'disponible' THEN v_nb_disp := v_nb_disp + 1; ELSIF v_etat = 'manquant' THEN v_nb_man := v_nb_man + 1; ELSE v_nb_vc := v_nb_vc + 1; END IF;
    END LOOP;

    -- Mise de côté virtuelle chez le pharmacien 1 : code 1, valable selon le réglage de l'officine (Q2 : 2 h à 48 h, 24 h par défaut)
    IF v_nb_disp > 0 THEN
        SELECT coalesce(max(r.delai_retrait_minutes), 1440) INTO v_delai FROM (SELECT 1) un
            LEFT JOIN LATERAL (SELECT x.delai_retrait_minutes FROM patient_reglage x WHERE x.officine_id = v_off AND x.id = 1 AND x.sync_absente_le IS NULL) r ON true;
        SELECT * INTO v_code FROM cloud_patient_code_tirer();
        INSERT INTO patient_reservation (dossier_id, officine_id, role, code_hmac, expire_le)
        VALUES (p_dossier, v_off, 'principale', v_code.empreinte, now() + make_interval(mins => v_delai)) RETURNING id INTO v_res;
        INSERT INTO patient_reservation_ligne (reservation_id, ligne, produit_id, cle, quantite, prix_annonce)
        SELECT v_res, i2.ligne, i2.produit_id, i2.cle, i2.quantite, NULL
        FROM patient_dossier_ligne i2
        WHERE i2.dossier_id = p_dossier AND i2.etat = 'disponible';
    END IF;

    v_dossier_etat := CASE WHEN v_nb_man > 0 THEN 'complement_en_proposition' WHEN v_nb_vc > 0 OR v_nb_disp = 0 THEN 'reserve_partiel' ELSE 'reserve' END;
    UPDATE patient_dossier SET etat = v_dossier_etat,
        echeance = CASE WHEN v_nb_man > 0 THEN now() + make_interval(mins => g.delai_proposition_minutes)
                        ELSE now() + make_interval(mins => coalesce(v_delai, 1440)) END
    WHERE id = p_dossier;
    IF v_res IS NOT NULL THEN
        PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'code', jsonb_build_object('dossier', p_dossier, 'reservation', v_res, 'officine', v_off, 'code', v_code.code));
    END IF;
    PERFORM cloud_patient_relais_noter(p_dossier, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(p_dossier));
    RETURN QUERY SELECT 'ok'::text, v_dossier_etat, v_nb_disp, v_nb_man, v_nb_vc;
END $$;

CREATE OR REPLACE FUNCTION cloud_patient_dossier_resume(p_dossier uuid) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    -- Script 137 (2026-12-13) : aucun prix dans le résumé (Qarib ne donne jamais de prix)
    SELECT jsonb_build_object(
        'id', d.id, 'ref', d.ref_externe, 'etat', d.etat, 'choixCourant', d.choix_courant, 'echeance', d.echeance, 'horsWilayaAccord', d.wilaya_ok_hors,
        'renvois', d.renvois, 'motifFin', d.motif_fin, 'majLe', d.modifie_le,
        'renvoiPossible', d.etat = 'refuse_illisible' AND d.renvois < (SELECT g.renvois_max FROM patient_reglage_editeur g WHERE g.id = 1),
        'choix', coalesce((SELECT jsonb_agg(jsonb_build_object('rang', c.rang, 'officine', c.officine_id, 'etat', c.etat) ORDER BY c.rang)
                           FROM patient_dossier_choix c WHERE c.dossier_id = d.id), '[]'::jsonb),
        'lignes', coalesce((SELECT jsonb_agg(jsonb_build_object('ligne', l.ligne, 'libelle', l.libelle, 'quantite', l.quantite, 'etat', l.etat) ORDER BY l.ligne)
                            FROM patient_dossier_ligne l WHERE l.dossier_id = d.id), '[]'::jsonb),
        'reservations', coalesce((SELECT jsonb_agg(jsonb_build_object(
                'id', r.id, 'role', r.role, 'etat', r.etat, 'expireLe', r.expire_le,
                'officine', jsonb_build_object('id', r.officine_id, 'nom', o.nom, 'adresse', o.adresse, 'commune', o.commune, 'telephone', o.telephone,
                                               'wilayaCode', o.wilaya_code, 'wilayaNom', w.nom),
                'lignes', coalesce((SELECT jsonb_agg(jsonb_build_object('ligne', x.ligne, 'quantite', x.quantite) ORDER BY x.ligne)
                                    FROM patient_reservation_ligne x WHERE x.reservation_id = r.id), '[]'::jsonb)) ORDER BY r.cree_le)
            FROM patient_reservation r LEFT JOIN reseau_officine o ON o.officine_id = r.officine_id LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
            WHERE r.dossier_id = d.id), '[]'::jsonb),
        'complement', (SELECT jsonb_build_object('id', c.id, 'etat', c.etat, 'accordRequis', c.accord_requis, 'horsWilaya', c.hors_wilaya, 'echeance', c.echeance,
                'officine', jsonb_build_object('id', c.officine_id, 'nom', o.nom, 'adresse', o.adresse, 'commune', o.commune, 'wilayaCode', o.wilaya_code, 'wilayaNom', w.nom))
            FROM patient_complement c LEFT JOIN reseau_officine o ON o.officine_id = c.officine_id LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
            WHERE c.dossier_id = d.id AND c.etat IN ('attente_patient', 'en_confirmation') ORDER BY c.id DESC LIMIT 1))
    FROM patient_dossier d WHERE d.id = p_dossier
$$;

CREATE OR REPLACE FUNCTION cloud_poste_patient_complement_repondre(p_certificat text, p_complement bigint, p_confirme boolean, p_motif text, p_lignes jsonb, p_employe bigint)
RETURNS TABLE (statut text, etat_dossier text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE
    v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g patient_reglage_editeur; k patient_complement; d patient_dossier; l jsonb; v_code record; v_res uuid; v_delai integer;
    v_ligne smallint; v_prod bigint; v_cle text; v_psy boolean; v_restant integer; v_etat text; v_arr smallint[] := ARRAY[]::smallint[];
BEGIN
    -- Script 137 (2026-12-13) : lignes [{ligne, produit_id}] sans prix (un membre « prix » est refusé : format) ; psychotrope reconnu aussi par sa classe
    IF p_employe IS NULL OR p_confirme IS NULL OR (NOT p_confirme AND (p_motif IS NULL OR p_motif NOT IN ('rupture', 'ferme', 'autre')))
       OR (p_confirme AND (p_motif IS NOT NULL OR p_lignes IS NULL OR jsonb_typeof(p_lignes) <> 'array' OR jsonb_array_length(p_lignes) NOT BETWEEN 1 AND 30)) THEN
        RETURN QUERY SELECT 'format'::text, NULL::text; RETURN;
    END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    SELECT * INTO k FROM patient_complement x WHERE x.id = p_complement AND x.officine_id = v_off FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text, NULL::text; RETURN; END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = k.dossier_id FOR UPDATE;
    IF k.etat <> 'en_confirmation' OR d.etat <> 'complement_en_confirmation' THEN RETURN QUERY SELECT 'etat'::text, d.etat; RETURN; END IF;

    IF NOT p_confirme THEN
        UPDATE patient_complement SET etat = 'refuse', motif_refus = p_motif, repondue_le = now(), employe_id = p_employe WHERE id = k.id;
        UPDATE patient_dossier SET nb_refus_confirmation = nb_refus_confirmation + 1 WHERE id = d.id;
        IF d.nb_refus_confirmation + 1 >= g.refus_confirmation_max THEN
            PERFORM cloud_patient_complement_finir(d.id, 'voir_comptoir');
        ELSE
            PERFORM cloud_patient_cascade_suivant(d.id);
        END IF;
        SELECT x.etat INTO v_etat FROM patient_dossier x WHERE x.id = d.id;
        RETURN QUERY SELECT 'ok'::text, v_etat; RETURN;
    END IF;

    -- Contrôle de TOUTES les lignes avant toute écriture
    FOR l IN SELECT * FROM jsonb_array_elements(p_lignes) LOOP
        IF jsonb_typeof(l) <> 'object' OR (l - ARRAY['ligne', 'produit_id']) <> '{}'::jsonb
           OR jsonb_typeof(l -> 'ligne') IS DISTINCT FROM 'number' OR (l ->> 'ligne') !~ '^[0-9]{1,2}$'
           OR jsonb_typeof(l -> 'produit_id') IS DISTINCT FROM 'number' OR (l ->> 'produit_id') !~ '^[0-9]{1,18}$' THEN
            RETURN QUERY SELECT 'format'::text, NULL::text; RETURN;
        END IF;
        v_ligne := (l ->> 'ligne')::smallint;
        IF NOT EXISTS (SELECT 1 FROM patient_complement_ligne cl WHERE cl.complement_id = k.id AND cl.ligne = v_ligne) OR v_ligne = ANY (v_arr) THEN
            RETURN QUERY SELECT 'ligne'::text, NULL::text; RETURN;
        END IF;
        v_arr := v_arr || v_ligne;
        SELECT coalesce(nullif(btrim(p.liste_psychotrope), '') IS NOT NULL OR coalesce(p.sensible, false) OR p.classe IN ('psychotrope', 'stupefiant'), false) INTO v_psy FROM produit p
        WHERE p.officine_id = v_off AND p.id = (l ->> 'produit_id')::bigint AND p.sync_absente_le IS NULL;
        IF coalesce(v_psy, false) THEN RETURN QUERY SELECT 'psychotrope'::text, NULL::text; RETURN; END IF;
    END LOOP;

    SELECT coalesce(max(r.delai_retrait_minutes), 1440) INTO v_delai FROM (SELECT 1) un
        LEFT JOIN LATERAL (SELECT x.delai_retrait_minutes FROM patient_reglage x WHERE x.officine_id = v_off AND x.id = 1 AND x.sync_absente_le IS NULL) r ON true;
    -- Code 2 : seulement maintenant, après confirmation (T8)
    SELECT * INTO v_code FROM cloud_patient_code_tirer();
    INSERT INTO patient_reservation (dossier_id, officine_id, role, complement_id, code_hmac, expire_le)
    VALUES (d.id, v_off, 'complement', k.id, v_code.empreinte, now() + make_interval(mins => v_delai)) RETURNING id INTO v_res;
    FOR l IN SELECT * FROM jsonb_array_elements(p_lignes) LOOP
        v_ligne := (l ->> 'ligne')::smallint; v_prod := (l ->> 'produit_id')::bigint;
        SELECT cloud_reseau_cle(p.num_enregistrement, p.code_barre) INTO v_cle FROM produit p WHERE p.officine_id = v_off AND p.id = v_prod AND p.sync_absente_le IS NULL;
        INSERT INTO patient_reservation_ligne (reservation_id, ligne, produit_id, cle, quantite, prix_annonce)
        SELECT v_res, dl.ligne, v_prod, coalesce(v_cle, dl.cle), dl.quantite, NULL FROM patient_dossier_ligne dl WHERE dl.dossier_id = d.id AND dl.ligne = v_ligne;
        UPDATE patient_dossier_ligne SET etat = 'complement_reserve' WHERE dossier_id = d.id AND ligne = v_ligne;
    END LOOP;
    UPDATE patient_complement SET etat = 'confirme', repondue_le = now(), employe_id = p_employe WHERE id = k.id;
    PERFORM cloud_patient_relais_noter(d.id, d.pseudonyme, 'code', jsonb_build_object('dossier', d.id, 'reservation', v_res, 'officine', v_off, 'code', v_code.code));

    SELECT count(*) INTO v_restant FROM patient_dossier_ligne dl WHERE dl.dossier_id = d.id AND dl.etat = 'manquant';
    IF v_restant > 0 AND d.tour_complement < 2 THEN
        -- Le reste suit la cascade UNE seule fois (Q9)
        UPDATE patient_dossier SET tour_complement = 2 WHERE id = d.id;
        PERFORM cloud_patient_cascade_suivant(d.id);
    ELSIF v_restant > 0 THEN
        PERFORM cloud_patient_complement_finir(d.id, 'aucun');
    ELSE
        UPDATE patient_dossier SET
            etat = CASE WHEN EXISTS (SELECT 1 FROM patient_dossier_ligne dl WHERE dl.dossier_id = d.id AND dl.etat IN ('a_voir_comptoir', 'manquant_partout')) THEN 'reserve_partiel' ELSE 'reserve' END,
            echeance = (SELECT max(r.expire_le) FROM patient_reservation r WHERE r.dossier_id = d.id AND r.etat = 'active')
        WHERE id = d.id;
        PERFORM cloud_patient_relais_noter(d.id, d.pseudonyme, 'dossier', cloud_patient_dossier_resume(d.id));
    END IF;
    SELECT x.etat INTO v_etat FROM patient_dossier x WHERE x.id = d.id;
    RETURN QUERY SELECT 'ok'::text, v_etat;
END $$;

CREATE OR REPLACE FUNCTION cloud_patient_relais_vue(p_dossier uuid) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    -- Script 137 (2026-12-13) : lignes sans prix (forme LigneVueV1 : nom, quantité)
    SELECT jsonb_build_object(
        'ref', d.ref_externe,
        'etat', CASE WHEN d.etat = 'chez_choix' THEN 'chez_choix_' || coalesce(d.choix_courant, 1) ELSE d.etat END,
        'choixCourant', d.choix_courant,
        'motif', CASE WHEN d.motif_fin IN ('illisible', 'expiree', 'incomplete', 'psychotrope_sensible', 'falsification', 'non_retiree') THEN d.motif_fin END,
        'reservations', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                'reservationId', r.id, 'officineId', r.officine_id, 'rang', CASE r.role WHEN 'principale' THEN 1 ELSE 2 END, 'limiteLe', r.expire_le,
                'lignes', coalesce((SELECT jsonb_agg(jsonb_build_object('nom', l.libelle, 'quantite', x.quantite) ORDER BY x.ligne)
                                    FROM patient_reservation_ligne x JOIN patient_dossier_ligne l ON l.dossier_id = r.dossier_id AND l.ligne = x.ligne
                                    WHERE x.reservation_id = r.id), '[]'::jsonb)) ORDER BY r.cree_le)
            FROM patient_reservation r WHERE r.dossier_id = d.id AND r.etat <> 'annulee'), '[]'::jsonb),
        'manquants', coalesce((
            SELECT jsonb_agg(jsonb_build_object('nom', l.libelle, 'quantite', l.quantite, 'statut', l.etat) ORDER BY l.ligne)
            FROM patient_dossier_ligne l WHERE l.dossier_id = d.id AND l.etat IN ('a_voir_comptoir', 'manquant_partout')), '[]'::jsonb),
        'proposition', (
            SELECT jsonb_build_object('officineId', k.officine_id, 'horsWilaya', k.hors_wilaya OR k.accord_requis = 'hors_wilaya',
                                      'expireLe', coalesce(k.echeance, d.echeance, now()), 'origine', CASE k.origine WHEN 'ajout_patient' THEN 'choix_patient' ELSE k.origine END)
            FROM patient_complement k WHERE k.dossier_id = d.id AND k.etat = 'attente_patient' ORDER BY k.id DESC LIMIT 1))
    FROM patient_dossier d WHERE d.id = p_dossier
$$;

CREATE OR REPLACE FUNCTION cloud_poste_patient_retrait_ouvrir(p_certificat text, p_code text)
RETURNS TABLE (statut text, reservation_id uuid, role text, prenom text, expire_le timestamptz, ligne smallint, produit_id bigint, quantite integer, prix numeric)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g patient_reglage_editeur; v_code text := cloud_patient_code_normaliser(p_code); v_h bytea; r patient_reservation; d patient_dossier; n integer; v_trouve boolean;
BEGIN
    -- Script 137 (2026-12-13) : colonne « prix » gardée pour la signature, toujours vide (aucun prix rendu)
    IF v_code !~ '^[0-9A-HJKMNP-TV-Z]{8}$' THEN RETURN QUERY SELECT 'format'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    -- Une saisie à la fois par officine : le comptage, la décision et la note de l'essai faux forment un tout
    PERFORM pg_advisory_xact_lock(hashtextextended('patient_code_faux:' || v_off::text, 0));
    SELECT count(*) INTO n FROM patient_code_essai e WHERE e.officine_id = v_off AND e.resultat = 'faux' AND e.le > now() - make_interval(mins => g.code_faux_minutes);
    IF n >= g.code_faux_max THEN RETURN QUERY SELECT 'limite'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    v_h := cloud_patient_code_hmac(v_code);
    SELECT * INTO r FROM patient_reservation x WHERE x.code_hmac = v_h;
    v_trouve := FOUND;
    IF NOT v_trouve OR r.officine_id <> v_off THEN
        INSERT INTO patient_code_essai (officine_id, resultat) VALUES (v_off, 'faux');
        -- Distinction gardée au journal seulement : ni le code, ni l'autre officine, ni le patient
        IF v_trouve THEN PERFORM cloud_journaliser(v_off, NULL, 'patient_code_autre_officine', 'code de retrait valide dans une autre officine : réponse « inconnu » donnée'); END IF;
        IF n + 1 >= g.code_faux_max THEN PERFORM cloud_journaliser(v_off, NULL, 'patient_codes_faux', 'trop de codes de retrait faux en peu de temps : saisie bloquée quelques minutes'); END IF;
        RETURN QUERY SELECT 'inconnu'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric;
        RETURN;
    END IF;
    IF r.etat = 'retiree' THEN RETURN QUERY SELECT 'deja_retiree'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    IF r.etat = 'annulee' THEN RETURN QUERY SELECT 'annulee'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    IF r.etat = 'expiree' OR r.expire_le <= now() THEN RETURN QUERY SELECT 'expiree'::text, NULL::uuid, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric; RETURN; END IF;
    SELECT * INTO d FROM patient_dossier x WHERE x.id = r.dossier_id;
    RETURN QUERY SELECT 'ok'::text, r.id, r.role, d.prenom, r.expire_le, l.ligne, l.produit_id, l.quantite, NULL::numeric
        FROM patient_reservation_ligne l WHERE l.reservation_id = r.id ORDER BY l.ligne;
END $$;

CREATE OR REPLACE FUNCTION cloud_poste_patient_reservations(p_certificat text, p_dossier uuid DEFAULT NULL)
RETURNS TABLE (statut text, reservation_id uuid, dossier_id uuid, role text, prenom text, code_fin text, expire_le timestamptz, ligne smallint, produit_id bigint, quantite integer, prix numeric)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    -- Script 137 (2026-12-13) : colonne « prix » gardée pour la signature, toujours vide (aucun prix rendu)
    IF NOT EXISTS (SELECT 1 FROM patient_reservation x WHERE (p_dossier IS NULL OR x.dossier_id = p_dossier) AND x.officine_id = v_off AND x.etat = 'active' AND x.expire_le > now()) THEN
        RETURN QUERY SELECT 'aucune'::text, NULL::uuid, NULL::uuid, NULL::text, NULL::text, NULL::text, NULL::timestamptz, NULL::smallint, NULL::bigint, NULL::integer, NULL::numeric;
        RETURN;
    END IF;
    RETURN QUERY SELECT 'ok'::text, r.id, r.dossier_id, r.role, d.prenom, r.code_fin, r.expire_le, l.ligne, l.produit_id, l.quantite, NULL::numeric
        FROM (SELECT x.* FROM patient_reservation x WHERE (p_dossier IS NULL OR x.dossier_id = p_dossier) AND x.officine_id = v_off AND x.etat = 'active' AND x.expire_le > now()
              ORDER BY x.cree_le, x.id LIMIT 200) r
        JOIN patient_dossier d ON d.id = r.dossier_id LEFT JOIN patient_reservation_ligne l ON l.reservation_id = r.id
        ORDER BY r.cree_le, r.id, l.ligne;
END $$;

REVOKE ALL ON FUNCTION cloud_poste_patient_designer_lignes(text, uuid, jsonb, bigint), cloud_patient_dossier_resume(uuid),
    cloud_poste_patient_complement_repondre(text, bigint, boolean, text, jsonb, bigint), cloud_patient_relais_vue(uuid),
    cloud_poste_patient_retrait_ouvrir(text, text), cloud_poste_patient_reservations(text, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_patient_designer_lignes(text, uuid, jsonb, bigint), cloud_poste_patient_complement_repondre(text, bigint, boolean, text, jsonb, bigint),
    cloud_poste_patient_retrait_ouvrir(text, text), cloud_poste_patient_reservations(text, uuid) TO pharma_cloud_api;
COMMENT ON FUNCTION cloud_poste_patient_designer_lignes(text, uuid, jsonb, bigint) IS 'Tracodex Qarib (script 137) : désignation des lignes (D6), mise de côté virtuelle SANS prix (code 1), manquants vers le complément, garde du central contre un produit psychotrope (liste, classe) ou sensible.';
COMMENT ON FUNCTION cloud_patient_dossier_resume(uuid) IS 'Tracodex Qarib (script 137) : résumé d''un dossier remis au service patient (états, lignes, réservations SANS prix, complément en cours) ; jamais le code, jamais la photo ; wilaya avec code et nom.';
COMMENT ON FUNCTION cloud_poste_patient_complement_repondre(text, bigint, boolean, text, jsonb, bigint) IS 'Tracodex Qarib (script 137) : réponse de l''officine du complément ; lignes mises de côté SANS prix ; psychotrope (liste, classe) ou sensible refusé.';
COMMENT ON FUNCTION cloud_patient_relais_vue(uuid) IS 'Tracodex Qarib (script 137) : vue d''un dossier à la forme DossierVueV1 du relais, lignes sans prix (jamais le code, jamais la photo) ; interne au relais.';
COMMENT ON FUNCTION cloud_poste_patient_retrait_ouvrir(text, text) IS 'Tracodex Qarib (script 137) : ouvre une réservation par son code (HMAC, lié à l''officine) ; codes faux comptés par officine sous verrou ; colonne prix toujours vide ; aucune donnée du patient dans les refus.';
COMMENT ON FUNCTION cloud_poste_patient_reservations(text, uuid) IS 'Tracodex Qarib (script 137) : réservations actives de l''officine (200 au plus) : prénom, fin du code, limite, lignes SANS prix (colonne prix toujours vide) ; jamais la photo, jamais le nom ni le téléphone.';
