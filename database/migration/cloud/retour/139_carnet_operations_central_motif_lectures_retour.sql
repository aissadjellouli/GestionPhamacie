-- =====================================================================
-- Retour du script central 139 (carnet des opérations : motif des journaux, lectures tracées). REFUSÉ dès qu'une ligne de
-- journal_acces_distant ou de journal_securite porte un motif : ces lignes sont chaînées avec leur motif (acces-v2) ou en sont la
-- trace ; les effacer casserait la chaîne. Remet les fonctions telles que les scripts 001 à 138 les laissent. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $garde$
DECLARE v_lignes boolean := false;
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'journal_acces_distant' AND column_name = 'motif_code') THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM journal_acces_distant WHERE motif_code IS NOT NULL)' INTO v_lignes;
    END IF;
    IF NOT v_lignes AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'journal_securite' AND column_name = 'motif_code') THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM journal_securite WHERE motif_code IS NOT NULL)' INTO v_lignes;
    END IF;
    IF v_lignes THEN
        RAISE EXCEPTION 'Retour 139 refusé : des lignes des journaux du central portent un motif (chaînées avec lui). Rien n''a été modifié.';
    END IF;
END $garde$;

-- Fonctions remises dans leur état d'avant 139
CREATE OR REPLACE FUNCTION cloud_ecran_journaliser(p_compte uuid, p_session bigint, p_officine uuid, p_evenement text, p_resultat text, p_objet text) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE v_id bigint; v_le timestamptz := clock_timestamp(); v_prec text;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('journal_acces_distant', 0));
    SELECT j.empreinte INTO v_prec FROM journal_acces_distant j ORDER BY j.id DESC LIMIT 1;
    v_id := nextval(pg_get_serial_sequence('journal_acces_distant', 'id'));
    INSERT INTO journal_acces_distant (id, le, compte_id, session_id, officine_id, evenement, resultat, objet, empreinte_precedente, empreinte)
    OVERRIDING SYSTEM VALUE
    VALUES (v_id, v_le, p_compte, p_session, p_officine, p_evenement, p_resultat, p_objet, v_prec,
            cloud_ecran_journal_canonique(v_id, v_le, p_compte, p_session, p_officine, p_evenement, p_resultat, p_objet, v_prec));
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_verifier_journal_acces(OUT lignes bigint, OUT premiere_rupture bigint) RETURNS record
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE r journal_acces_distant; v_prec text := NULL;
BEGIN
    lignes := 0;
    FOR r IN SELECT * FROM journal_acces_distant ORDER BY id LOOP
        lignes := lignes + 1;
        IF premiere_rupture IS NULL AND (r.empreinte_precedente IS DISTINCT FROM v_prec OR r.empreinte <> cloud_ecran_journal_canonique(
                r.id, r.le, r.compte_id, r.session_id, r.officine_id, r.evenement, r.resultat, r.objet, r.empreinte_precedente)) THEN
            premiere_rupture := r.id;
        END IF;
        v_prec := r.empreinte;
    END LOOP;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_motif(p_motif text) RETURNS text
    LANGUAGE sql IMMUTABLE
    SET search_path TO 'public', 'pg_temp'
    AS $$
    SELECT CASE WHEN length(btrim(coalesce(p_motif, ''))) BETWEEN 5 AND 300 THEN btrim(regexp_replace(p_motif, '[[:cntrl:]]', ' ', 'g')) END
$$;

CREATE OR REPLACE FUNCTION cloud_ecran_mon_journal_filtre(p_empreinte_jeton text, p_du date, p_au date, p_resultat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id bigint, le timestamp with time zone, evenement text, resultat text, objet text, officine_id uuid, officine text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_resultat text := CASE WHEN p_resultat IN ('ok', 'refus') THEN p_resultat END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_session_ouverte(p_empreinte_jeton);
    RETURN QUERY SELECT count(*) OVER (), j.id, j.le, j.evenement, j.resultat, j.objet, j.officine_id, o.libelle
                 FROM journal_acces_distant j LEFT JOIN officine o ON o.id = j.officine_id
                 WHERE j.compte_id = v.compte_id
                   AND (p_du IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
                   AND (p_au IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
                   AND (v_resultat IS NULL OR j.resultat = v_resultat)
                 ORDER BY j.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_journal_filtre(p_empreinte_jeton text, p_officine uuid, p_du date, p_au date, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id bigint, le timestamp with time zone, acteur text, evenement text, resultat text, objet text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'journal_acces', 'journal_officine_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY SELECT count(*) OVER (), j.id, j.le,
                        CASE WHEN j.objet LIKE 'poste%' THEN 'poste'
                             WHEN j.objet = 'console' OR j.compte_id IS NULL THEN 'console' WHEN j.compte_id = v.compte_id THEN 'vous'
                             WHEN c.role = 'editeur' THEN 'editeur' WHEN c.role = 'titulaire' THEN 'titulaire' ELSE 'console' END,
                        j.evenement, j.resultat, j.objet
                 FROM journal_acces_distant j LEFT JOIN compte_distant c ON c.id = j.compte_id
                 WHERE j.officine_id = p_officine
                   AND (p_du IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
                   AND (p_au IS NULL OR (j.le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
                 ORDER BY j.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_journal_securite(p_empreinte_jeton text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id bigint, le timestamp with time zone, evenement text, certificat_courte text, detail text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_officine_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT count(*) OVER (), j.id, j.le, j.evenement, left(j.certificat_empreinte, 12), j.detail
                 FROM journal_securite j WHERE j.officine_id = v.officine_id ORDER BY j.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_legere_liste(p_empreinte_jeton text, p_texte text, p_etat text, p_wilaya text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, nom text, agrement text, wilaya_code text, wilaya text, commune text, etat text, titulaire text, services_ouverts bigint, cree_le timestamp with time zone)
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
        v_texte text := nullif(btrim(coalesce(p_texte, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    WITH f AS (
        SELECT o.id, l.nom, o.agrement_numero, l.wilaya_code, w.nom AS wilaya, c.nom AS commune, l.etat, o.cree_le
        FROM officine o JOIN officine_legere l ON l.officine_id = o.id
        JOIN ref_wilaya w ON w.code = l.wilaya_code JOIN ref_commune c ON c.id = l.commune_id
        WHERE o.type = 'legere'
          AND (v_texte IS NULL OR strpos(lower(l.nom), lower(v_texte)) > 0 OR strpos(lower(coalesce(o.agrement_numero, '')), lower(v_texte)) > 0)
          AND (p_etat IS NULL OR l.etat = p_etat)
          AND (p_wilaya IS NULL OR l.wilaya_code = p_wilaya))
    SELECT count(*) OVER (), f.id, f.nom, f.agrement_numero, f.wilaya_code, f.wilaya, f.commune, f.etat,
           (SELECT cd.identifiant FROM compte_officine x JOIN compte_distant cd ON cd.id = x.compte_id
            WHERE x.officine_id = f.id AND x.retire_le IS NULL LIMIT 1),
           (SELECT count(*) FROM legere_service_officine so JOIN legere_service s ON s.service = so.service
            WHERE so.officine_id = f.id AND so.ouvert AND s.ouvert),
           f.cree_le
    FROM f ORDER BY f.nom, f.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_legere_fiche(p_empreinte_jeton text, p_officine uuid) RETURNS TABLE(id uuid, nom text, adresse text, telephone text, wilaya_code text, wilaya text, commune_id integer, commune text, agrement text, etat text, etat_motif text, etat_le timestamp with time zone, verifie_le timestamp with time zone, verifie_par text, cree_le timestamp with time zone, modifie_le timestamp with time zone, titulaire_identifiant text, titulaire_nom text, titulaire_email text, titulaire_telephone text, titulaire_actif boolean)
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT o.id, l.nom, l.adresse, l.telephone, l.wilaya_code, w.nom, l.commune_id, c.nom, o.agrement_numero, l.etat, l.etat_motif, l.etat_le,
           l.verifie_le, (SELECT e.nom FROM compte_distant e WHERE e.id = l.verifie_par), o.cree_le, l.modifie_le,
           t.identifiant, t.nom,
           CASE WHEN t.email IS NOT NULL THEN left(t.email, 1) || '***' || substr(t.email, strpos(t.email, '@')) END,
           CASE WHEN t.telephone IS NOT NULL THEN '***' || right(t.telephone, 2) END,
           t.actif
    FROM officine o JOIN officine_legere l ON l.officine_id = o.id
    JOIN ref_wilaya w ON w.code = l.wilaya_code JOIN ref_commune c ON c.id = l.commune_id
    LEFT JOIN LATERAL (SELECT cd.* FROM compte_officine x JOIN compte_distant cd ON cd.id = x.compte_id
                       WHERE x.officine_id = o.id AND x.retire_le IS NULL LIMIT 1) t ON true
    WHERE o.id = p_officine AND o.type = 'legere';
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_legere_demande_liste(p_empreinte_jeton text, p_texte text, p_etat text, p_formule text, p_wilaya text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, formule text, officine text, agrement text, wilaya_code text, wilaya text, commune text, etat text, recue_le timestamp with time zone, piece boolean)
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
        v_texte text := nullif(btrim(coalesce(p_texte, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT count(*) OVER (), d.id, d.formule, d.officine_nom, d.agrement, d.wilaya_code, w.nom, c.nom, d.etat, d.recue_le,
           EXISTS (SELECT 1 FROM demande_piece p WHERE p.demande_id = d.id)
    FROM demande_premiere d LEFT JOIN ref_wilaya w ON w.code = d.wilaya_code LEFT JOIN ref_commune c ON c.id = d.commune_id
    WHERE (v_texte IS NULL OR strpos(lower(d.officine_nom), lower(v_texte)) > 0 OR strpos(lower(d.agrement), lower(v_texte)) > 0)
      AND (p_etat IS NULL OR d.etat = p_etat) AND (p_formule IS NULL OR d.formule = p_formule) AND (p_wilaya IS NULL OR d.wilaya_code = p_wilaya)
    ORDER BY d.recue_le DESC, d.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_legere_passage_liste(p_empreinte_jeton text, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, officine_id uuid, officine text, wilaya_code text, wilaya text, commune text, telephone text, creneau text, message text, demandee_le timestamp with time zone, etat text, traitee_le timestamp with time zone, traitee_par text, motif text)
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT count(*) OVER (), d.id, d.officine_id, l.nom, l.wilaya_code, w.nom, c.nom, l.telephone, d.creneau, d.message, d.demandee_le, d.etat, d.traitee_le,
           cp.identifiant, d.motif
    FROM legere_passage_demande d JOIN officine_legere l ON l.officine_id = d.officine_id
    LEFT JOIN ref_wilaya w ON w.code = l.wilaya_code LEFT JOIN ref_commune c ON c.id = l.commune_id
    LEFT JOIN compte_distant cp ON cp.id = d.traitee_par
    WHERE p_etat IS NULL OR d.etat = p_etat
    ORDER BY d.demandee_le DESC, d.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_confreres(p_empreinte_jeton text, p_officine uuid) RETURNS TABLE(confrere uuid, officine text, wilaya_code text, wilaya text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_confreres');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    SELECT r.equipee, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom
    FROM relation_legere r
    JOIN officine f ON f.id = r.equipee
    LEFT JOIN reseau_officine o ON o.officine_id = r.equipee
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE r.legere = p_officine AND r.etat = 'acceptee'
    ORDER BY coalesce(o.nom, f.libelle), r.equipee
    LIMIT 200;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_relations(p_empreinte_jeton text, p_officine uuid, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, etat text, officine text, wilaya_code text, wilaya text, commune text, telephone text, demandee_le timestamp with time zone, repondue_le timestamp with time zone, retiree_le timestamp with time zone, retiree_par text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_relations');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) OR NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN RETURN; END IF;
    RETURN QUERY
    SELECT count(*) OVER (), r.id, r.etat, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, o.commune, o.telephone,
           r.demandee_le, r.repondue_le, r.retiree_le, r.retiree_par
    FROM relation_legere r
    JOIN officine f ON f.id = r.equipee
    LEFT JOIN reseau_officine o ON o.officine_id = r.equipee
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE r.legere = p_officine AND (p_etat IS NULL OR r.etat = p_etat)
    ORDER BY (r.etat = 'demandee') DESC, r.modifie_le DESC, r.id
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_echanges(p_empreinte_jeton text, p_officine uuid, p_confrere uuid, p_sens text, p_du date, p_au date, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, echange_le timestamp with time zone, confrere uuid, officine text, wilaya_code text, wilaya text, sens text, demande_numero text, boites bigint, valeur numeric, etat text, conteste_raison text, solde_apres numeric, nature text, mode text, origine text, a_traiter boolean)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_echanges');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    WITH m AS (
        SELECT x.id, x.echange_le AS le, x.confrere, x.sens, x.demande_numero,
               (SELECT coalesce(sum((l ->> 'quantite')::int), 0) FROM jsonb_array_elements(x.lignes) l)::bigint AS boites,
               x.valeur AS montant, x.etat, x.conteste_raison AS raison, 'echange'::text AS nature, NULL::text AS mode, x.origine,
               x.etat = 'annonce' AS a_traiter
        FROM echange_legere x WHERE x.legere = p_officine
        UNION ALL
        SELECT g.id, g.declare_le, g.confrere, g.sens, NULL, NULL, g.montant,
               CASE g.etat WHEN 'confirme' THEN 'valide' WHEN 'conteste' THEN 'contestee' ELSE g.etat END, g.raison, 'reglement', g.mode, g.declare_par,
               g.etat = 'annonce' AND g.declare_par = 'equipee'
        FROM reglement_legere g WHERE g.legere = p_officine
    ), s AS (
        SELECT m.*, sum(CASE WHEN m.etat <> 'valide' THEN 0 WHEN m.sens IN ('donne', 'verse') THEN m.montant ELSE -m.montant END)
                        OVER (PARTITION BY m.confrere ORDER BY m.le, m.id) AS solde
        FROM m
    )
    SELECT count(*) OVER (), s.id, s.le, s.confrere, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, s.sens, s.demande_numero, s.boites,
           s.montant, s.etat, s.raison, s.solde, s.nature, s.mode, s.origine, s.a_traiter
    FROM s
    JOIN officine f ON f.id = s.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = s.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE (p_confrere IS NULL OR s.confrere = p_confrere)
      AND (p_sens IS NULL OR (p_sens = 'reglement' AND s.nature = 'reglement') OR (p_sens IN ('donne', 'recu') AND s.nature = 'echange' AND s.sens = p_sens))
      AND (p_du IS NULL OR (s.le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
      AND (p_au IS NULL OR (s.le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
    ORDER BY s.le DESC, s.id DESC
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_echange(p_empreinte_jeton text, p_officine uuid, p_echange uuid) RETURNS TABLE(id uuid, echange_le timestamp with time zone, sens text, demande_numero text, lignes jsonb, valeur numeric, etat text, conteste_raison text, legere_nom text, legere_adresse text, legere_commune text, legere_wilaya_code text, legere_wilaya text, legere_telephone text, legere_agrement text, officine text, commune text, wilaya_code text, wilaya text, confrere_telephone text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_echange');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    SELECT e.id, e.echange_le, e.sens, e.demande_numero, e.lignes, e.valeur, e.etat, e.conteste_raison,
           ol.nom, ol.adresse, rc.nom, ol.wilaya_code, wl.nom, ol.telephone, fl.agrement_numero,
           coalesce(o.nom, f.libelle), o.commune, o.wilaya_code, w.nom, o.telephone
    FROM echange_legere e
    JOIN officine fl ON fl.id = e.legere
    JOIN officine_legere ol ON ol.officine_id = e.legere
    LEFT JOIN ref_commune rc ON rc.id = ol.commune_id
    LEFT JOIN ref_wilaya wl ON wl.code = ol.wilaya_code
    JOIN officine f ON f.id = e.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = e.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE e.id = p_echange AND e.legere = p_officine;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_balance(p_empreinte_jeton text, p_officine uuid, p_du date, p_au date, p_page integer, p_taille integer) RETURNS TABLE(total bigint, confrere uuid, officine text, wilaya_code text, wilaya text, donne numeric, recu numeric, contestee numeric, echanges bigint, solde numeric, argent_recu numeric, argent_verse numeric, a_confirmer bigint)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_balance');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    WITH m AS (
        SELECT x.confrere, 'echange'::text AS nature, x.sens, x.valeur AS montant,
               CASE x.etat WHEN 'valide' THEN 'confirme' WHEN 'contestee' THEN 'conteste' ELSE x.etat END AS etat,
               (x.echange_le AT TIME ZONE 'Africa/Algiers')::date AS jour
        FROM echange_legere x WHERE x.legere = p_officine
        UNION ALL
        SELECT g.confrere, 'reglement', g.sens, g.montant, g.etat, (g.declare_le AT TIME ZONE 'Africa/Algiers')::date
        FROM reglement_legere g WHERE g.legere = p_officine
    ), b AS (
        SELECT m.confrere,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'echange' AND m.etat = 'confirme' AND m.sens = 'donne' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS donne,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'echange' AND m.etat = 'confirme' AND m.sens = 'recu' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS recu,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'echange' AND m.etat = 'conteste' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS contestee,
               count(*) FILTER (WHERE m.nature = 'echange' AND m.etat <> 'annule' AND (p_du IS NULL OR m.jour >= p_du)) AS echanges,
               coalesce(sum(CASE WHEN m.etat <> 'confirme' THEN 0
                                 WHEN m.sens IN ('donne', 'verse') THEN m.montant ELSE -m.montant END), 0) AS solde,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'reglement' AND m.etat = 'confirme' AND m.sens = 'recu' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS argent_recu,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'reglement' AND m.etat = 'confirme' AND m.sens = 'verse' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS argent_verse,
               count(*) FILTER (WHERE m.etat = 'annonce') AS a_confirmer
        FROM m WHERE p_au IS NULL OR m.jour <= p_au GROUP BY m.confrere
    )
    SELECT count(*) OVER (), b.confrere, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, b.donne, b.recu, b.contestee, b.echanges, b.solde,
           b.argent_recu, b.argent_verse, b.a_confirmer
    FROM b
    JOIN officine f ON f.id = b.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = b.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    ORDER BY abs(b.solde) DESC, coalesce(o.nom, f.libelle), b.confrere
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demandes(p_empreinte_jeton text, p_officine uuid, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, numero text, officine text, wilaya_code text, wilaya text, commune text, telephone text, employe text, patient_attend boolean, lignes jsonb, etat text, raison text, reponse jsonb, echeance timestamp with time zone, cree_le timestamp with time zone, modifie_le timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_demandes');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) OR NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN RETURN; END IF;
    PERFORM cloud_confrere_expirer();
    RETURN QUERY
    SELECT count(*) OVER (), d.id, d.numero, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, o.commune, o.telephone, d.employe,
           d.patient_attend, d.lignes, d.etat, d.raison, d.reponse, d.echeance, d.cree_le, d.modifie_le
    FROM demande_officine d
    JOIN officine f ON f.id = d.emettrice
    LEFT JOIN reseau_officine o ON o.officine_id = d.emettrice
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE d.destinataire = p_officine AND (p_etat IS NULL OR d.etat = p_etat)
    ORDER BY (d.etat = 'envoyee') DESC, CASE WHEN d.etat = 'envoyee' THEN d.echeance END, d.modifie_le DESC, d.id
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demandes_envoyees(p_empreinte_jeton text, p_officine uuid, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, id uuid, numero text, officine text, wilaya_code text, wilaya text, commune text, telephone text, patient_attend boolean, lignes jsonb, etat text, raison text, reponse jsonb, remise jsonb, echeance timestamp with time zone, cree_le timestamp with time zone, modifie_le timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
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
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_membres(p_empreinte_jeton text, p_officine uuid, p_entraide uuid) RETURNS TABLE(officine_id uuid, pharmacie text, wilaya text, entre_le timestamp with time zone, signalements_90j integer, moi boolean)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_titulaire');
    IF NOT v.ouverte OR NOT cloud_reseau_membre(p_officine, p_entraide) THEN RETURN; END IF;
    RETURN QUERY
        SELECT m.officine_id, cloud_entraide_libelle(m.officine_id), o.wilaya_code, m.entre_le,
               (SELECT count(*)::int FROM reseau_signalement s WHERE s.officine_id = m.officine_id AND s.reseau = 'entraide:' || p_entraide
                AND s.cree_le > now() - interval '90 days'),
               m.officine_id = p_officine
        FROM reseau_entraide_membre m LEFT JOIN reseau_officine o ON o.officine_id = m.officine_id
        WHERE m.reseau_id = p_entraide
        ORDER BY m.entre_le;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_plaintes(p_empreinte_jeton text, p_officine uuid) RETURNS TABLE(plainte_id bigint, intitule text, sens text, autre_pharmacie text, faits_cites text, texte text, deposee_le timestamp with time zone, resultat text, constats text, plaintes_suspendues_jusqu_au timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY
        SELECT p.id, e.intitule, CASE WHEN p.plaignant = p_officine THEN 'deposee' ELSE 'recue' END,
               CASE WHEN p.plaignant = p_officine THEN cloud_entraide_libelle(p.mis_en_cause) END,
               array_to_string(p.faits_cites, ', '), CASE WHEN p.plaignant = p_officine THEN p.texte END, p.deposee_le, p.resultat,
               CASE WHEN p.plaignant = p_officine THEN
                         CASE p.resultat WHEN 'confirmee' THEN 'faits cités constatés dans les journaux du central'
                                         WHEN 'infirmee' THEN 'faits cités non constatés dans les journaux du central'
                                         ELSE 'aucun fait vérifiable cité (limites, essais de quantités, réciprocité)' END
                    ELSE p.constats END,
               (SELECT s.jusqu_au FROM reseau_plaignant_suspendu s WHERE s.officine_id = p_officine AND s.jusqu_au > now())
        FROM reseau_plainte p JOIN reseau_entraide e ON e.id = p.entraide_id
        WHERE p.plaignant = p_officine OR (p.mis_en_cause = p_officine AND p.resultat = 'confirmee')
        ORDER BY p.deposee_le DESC
        LIMIT 50;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_signalements(p_empreinte_jeton text, p_officine uuid) RETURNS TABLE(signalement_id bigint, reseau_libelle text, pharmacie text, moi boolean, regle text, faits text, nombre integer, jour date, palier text, suspendu_jusqu_au timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY
        SELECT s.id, cloud_reseau_libelle(s.reseau), cloud_entraide_libelle(s.officine_id), s.officine_id = p_officine, s.regle, s.faits, s.nombre, s.jour,
               s.palier,
               (SELECT max(u.fin) FROM reseau_suspension u WHERE u.officine_id = s.officine_id AND u.reseau = s.reseau AND u.fin > now())
        FROM reseau_signalement s
        WHERE s.cree_le > now() - interval '90 days'
          AND (s.officine_id = p_officine
               OR (s.reseau LIKE 'entraide:%' AND cloud_reseau_membre(p_officine, substr(s.reseau, 10)::uuid)))
        ORDER BY s.cree_le DESC
        LIMIT 100;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_dossiers(p_empreinte_jeton text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, dossier_id bigint, pharmacie text, wilaya text, niveau text, ouvert_le timestamp with time zone, signalements integer, faits text, statut text, decide_le timestamp with time zone, decision_texte text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), d.id, cloud_entraide_libelle(d.officine_id), o.wilaya_code, d.niveau, d.ouvert_le, d.signalements,
               (SELECT string_agg(to_char(s.jour, 'DD/MM') || ' ' || s.regle, ' ; ' ORDER BY s.jour DESC) FROM reseau_signalement s
                WHERE s.officine_id = d.officine_id AND s.reseau = 'defaut:' || d.niveau AND s.cree_le > d.ouvert_le - interval '30 days'),
               d.statut, d.decide_le, d.decision_texte
        FROM reseau_dossier d LEFT JOIN reseau_officine o ON o.officine_id = d.officine_id
        ORDER BY (d.statut = 'ouvert') DESC, d.ouvert_le DESC
        OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_fautes(p_empreinte_jeton text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, faute_id bigint, intitule text, demandeur text, vise text, motif_faute text, faits text, deposee_le timestamp with time zone, statut text, decide_le timestamp with time zone, decision_texte text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), f.id, e.intitule, cloud_entraide_libelle(f.demande_officine), cloud_entraide_libelle(f.vise_officine),
               cloud_reseau_faute_motif_libelle(f.motif), f.faits, f.deposee_le, f.statut, f.decide_le, f.decision_texte
        FROM reseau_faute_grave f JOIN reseau_entraide e ON e.id = f.entraide_id
        ORDER BY (f.statut = 'ouverte') DESC, f.deposee_le DESC
        OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_patient_signalements(p_empreinte_jeton text, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, signalement_id bigint, signale_le timestamp with time zone, officine_nom text, wilaya_code text, wilaya_nom text, motif_signalement text, commentaire_pharmacien text, etat text, decision_le timestamp with time zone, decision_texte text, signalements_infirmes bigint)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000); g patient_reglage_editeur;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO g FROM patient_reglage_editeur x WHERE x.id = 1;
    RETURN QUERY
        SELECT count(*) OVER (), s.id, s.signale_le, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, s.motif, s.commentaire, s.etat, s.decision_le, s.decision_texte,
               (SELECT count(*) FROM patient_signalement i WHERE i.officine_id = s.officine_id AND i.etat = 'infirme' AND i.decision_le > now() - make_interval(days => g.infirmes_jours))
        FROM patient_signalement s JOIN officine f ON f.id = s.officine_id LEFT JOIN reseau_officine o ON o.officine_id = s.officine_id LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
        WHERE nullif(p_etat, '') IS NULL OR s.etat = p_etat
        ORDER BY (s.etat = 'ouvert') DESC, s.signale_le DESC, s.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_patient_recours(p_empreinte_jeton text, p_etat text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, recours_id bigint, depose_le timestamp with time zone, echeance timestamp with time zone, type_sanction text, texte_patient text, etat text, reponse text, decide_le timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), r.id, r.depose_le, r.echeance, s.type, r.texte, r.etat, r.reponse, r.decide_le
        FROM patient_recours r JOIN patient_sanction s ON s.id = r.sanction_id
        WHERE nullif(p_etat, '') IS NULL OR r.etat = p_etat
        ORDER BY (r.etat = 'ouvert') DESC, r.echeance, r.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_patient_sanctions(p_empreinte_jeton text, p_type text, p_page integer, p_taille integer) RETURNS TABLE(total bigint, sanction_id bigint, type_sanction text, debut timestamp with time zone, fin timestamp with time zone, levee_le timestamp with time zone, recours_etat text)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), s.id, s.type, s.debut, s.fin, s.levee_le, r.etat
        FROM patient_sanction s LEFT JOIN patient_recours r ON r.sanction_id = s.id
        WHERE (nullif(p_type, '') IS NULL AND s.type IN ('cloture', 'suspension_signalement', 'blocage_signalement', 'suspension_reservations')) OR s.type = p_type
        ORDER BY (s.levee_le IS NULL AND (s.fin IS NULL OR s.fin > now())) DESC, s.debut DESC, s.id DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

DROP FUNCTION IF EXISTS cloud_ecran_mon_journal_motif(text, date, date, text, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_journal_motif(text, uuid, date, date, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_journal_securite_motif(text, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_journaliser_lecture(uuid, bigint, uuid, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_journal_canonique_v2(bigint, timestamp with time zone, uuid, bigint, uuid, text, text, text, text, text, text);
DROP TRIGGER IF EXISTS trg_journal_securite_motif ON journal_securite;
DROP FUNCTION IF EXISTS cloud_journal_securite_motif();
DROP INDEX IF EXISTS ix_journal_acces_distant_lecture;
DROP INDEX IF EXISTS ix_journal_acces_distant_motif;
DROP INDEX IF EXISTS ix_journal_securite_motif;
ALTER TABLE journal_acces_distant DROP COLUMN IF EXISTS motif_texte;
ALTER TABLE journal_acces_distant DROP COLUMN IF EXISTS motif_code;
ALTER TABLE journal_securite DROP COLUMN IF EXISTS motif_code;
DROP FUNCTION IF EXISTS cloud_journal_motif_deduit(text);
DROP TABLE IF EXISTS journal_central_motif_regle;
DROP TABLE IF EXISTS journal_central_motif;
