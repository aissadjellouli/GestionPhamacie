-- =====================================================================
-- Retour arrière du script central 077 (détection « sans réciprocité » retirée)
--   Rend les définitions du 069 (cloud_reseau_detecter, cloud_reseau_faits, cloud_reseau_faits_plainte) et du 062 (cloud_reseau_palier) :
--   la détection « sans réciprocité » reprend et les anciens signalements comptent de nouveau dans les paliers. Aucune donnée touchée.
--   A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE des scripts (avant le retour du 076) ; ce dossier n'est jamais
--   lu par les outils de mise à jour ni par 00_creer_base_centrale.ps1. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

-- Définitions du 069 et du 062 (copies exactes)
CREATE OR REPLACE FUNCTION cloud_reseau_detecter() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE c record; f record; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    -- Script 069 : lignes du détail (niveau et réseau d'entraide) ; la ligne « recherche » de la cascade (niveau 8, sans réseau) est ignorée
    FOR c IN SELECT DISTINCT n.officine_cherche AS officine, cloud_reseau_journal_reseau(n.niveau, n.entraide) AS reseau FROM nouvelles n WHERE n.niveau <> 8 LOOP
        BEGIN
            SELECT * INTO f FROM cloud_reseau_faits(c.officine, c.reseau);
            IF f.jours_limite >= 3 AND NOT EXISTS (SELECT 1 FROM reseau_signalement s WHERE s.officine_id = c.officine AND s.reseau = c.reseau
                                                     AND s.regle = 'limites' AND s.jour > v_jour - 7) THEN
                PERFORM cloud_reseau_signaler(c.reseau, c.officine, 'limites', format('limite de recherches atteinte %s jours depuis le dernier signalement', f.jours_limite),
                                              f.jours_limite, v_jour, NULL);
            END IF;
            IF f.essais_max >= 4 THEN
                PERFORM cloud_reseau_signaler(c.reseau, c.officine, 'essais_quantites',
                    format('%s quantités différentes demandées le même jour pour un même produit chez une même officine', f.essais_max), f.essais_max, v_jour, NULL);
            END IF;
            IF f.sans_reciprocite >= 1 THEN
                PERFORM cloud_reseau_signaler(c.reseau, c.officine, 'sans_reciprocite',
                    format('%s recherche(s) du jour faite(s) sans être soi-même consultable dans ce cercle', f.sans_reciprocite), f.sans_reciprocite, v_jour, NULL);
            END IF;
        EXCEPTION WHEN others THEN
            -- Aucun message d'erreur SQL au journal du titulaire : code seul (F8)
            PERFORM cloud_journaliser(c.officine, NULL, 'reseau_detection_erreur', 'signalements non calculés (erreur interne, code ' || SQLSTATE || ')');
        END;
    END LOOP;
    RETURN NULL;
END $$;

CREATE OR REPLACE FUNCTION cloud_reseau_faits(p_officine uuid, p_reseau text, OUT jours_limite integer, OUT essais_max integer, OUT sans_reciprocite integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
        v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
        v_l date; v_e date; v_s date; v_niv smallint; v_ent uuid;
BEGIN
    -- Script 069 : journal reseau_consultation_detail
    jours_limite := 0; essais_max := 0; sans_reciprocite := 0;
    IF p_reseau IS NULL OR p_reseau !~ '^(groupe|entraide:[0-9a-f-]{36}|defaut:(commune|daira|wilaya|region|national))$' THEN
        RETURN;
    END IF;
    SELECT x.niveau, x.entraide INTO v_niv, v_ent FROM cloud_reseau_journal_niveau(p_reseau) x;
    SELECT max(r.jusqu_au) FILTER (WHERE r.regle = 'limites'), max(r.jusqu_au) FILTER (WHERE r.regle = 'essais_quantites'),
           max(r.jusqu_au) FILTER (WHERE r.regle = 'sans_reciprocite')
    INTO v_l, v_e, v_s FROM reseau_fait_retenu r WHERE r.reseau = p_reseau AND r.officine_id = p_officine;
    SELECT count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date) INTO jours_limite FROM reseau_consultation_detail c
    WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.resultat = 4
      AND c.le > now() - interval '30 days' AND (c.le AT TIME ZONE 'Africa/Algiers')::date > coalesce(v_l, date '0001-01-01');
    IF v_e IS NULL OR v_e < v_jour THEN
        SELECT coalesce(max(q), 0) INTO essais_max FROM (
            SELECT count(DISTINCT c.quantite) q FROM reseau_consultation_detail c
            WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.le >= v_debut
            GROUP BY c.officine_consultee, c.produit) x;
    END IF;
    IF (v_s IS NULL OR v_s < v_jour) AND NOT cloud_reseau_actif(p_officine, p_reseau) THEN
        SELECT count(*) INTO sans_reciprocite FROM reseau_consultation_detail c
        WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.le >= v_debut;
    END IF;
END $$;

CREATE OR REPLACE FUNCTION cloud_reseau_faits_plainte(p_officine uuid, p_reseau text, OUT reel_limites integer, OUT neuf_limites integer,
    OUT reel_essais integer, OUT neuf_essais integer, OUT reel_sans integer, OUT neuf_sans integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_l date; v_e date; v_s date; v_ouvert boolean; v_niv smallint; v_ent uuid;
BEGIN
    -- Script 069 : journal reseau_consultation_detail
    reel_limites := 0; neuf_limites := 0; reel_essais := 0; neuf_essais := 0; reel_sans := 0; neuf_sans := 0;
    IF p_reseau IS NULL OR p_reseau !~ '^(groupe|entraide:[0-9a-f-]{36}|defaut:(commune|daira|wilaya|region|national))$' THEN
        RETURN;
    END IF;
    SELECT x.niveau, x.entraide INTO v_niv, v_ent FROM cloud_reseau_journal_niveau(p_reseau) x;
    SELECT max(r.jusqu_au) FILTER (WHERE r.regle = 'limites'), max(r.jusqu_au) FILTER (WHERE r.regle = 'essais_quantites'),
           max(r.jusqu_au) FILTER (WHERE r.regle = 'sans_reciprocite')
    INTO v_l, v_e, v_s FROM reseau_fait_retenu r WHERE r.reseau = p_reseau AND r.officine_id = p_officine;
    v_l := coalesce(v_l, date '0001-01-01'); v_e := coalesce(v_e, date '0001-01-01'); v_s := coalesce(v_s, date '0001-01-01');
    SELECT count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date),
           count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date) FILTER (WHERE (c.le AT TIME ZONE 'Africa/Algiers')::date > v_l)
    INTO reel_limites, neuf_limites FROM reseau_consultation_detail c
    WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.resultat = 4 AND c.le > now() - interval '30 days';
    SELECT coalesce(max(q), 0), coalesce(max(qn), 0) INTO reel_essais, neuf_essais FROM (
        SELECT count(DISTINCT c.quantite) q,
               CASE WHEN (c.le AT TIME ZONE 'Africa/Algiers')::date > v_e THEN count(DISTINCT c.quantite) ELSE 0 END qn
        FROM reseau_consultation_detail c
        WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.le > now() - interval '30 days'
        GROUP BY c.officine_consultee, c.produit, (c.le AT TIME ZONE 'Africa/Algiers')::date) x;
    v_ouvert := cloud_reseau_actif(p_officine, p_reseau);
    IF NOT v_ouvert THEN
        SELECT count(*), count(*) FILTER (WHERE (c.le AT TIME ZONE 'Africa/Algiers')::date > v_s) INTO reel_sans, neuf_sans FROM reseau_consultation_detail c
        WHERE c.officine_cherche = p_officine AND c.niveau = v_niv AND c.entraide IS NOT DISTINCT FROM v_ent AND c.le > now() - interval '30 days';
    END IF;
END $$;

CREATE OR REPLACE FUNCTION cloud_reseau_palier(p_signalement bigint) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE s reseau_signalement; n integer; v_palier text; v_libelle text; v_entraide uuid;
BEGIN
    SELECT * INTO s FROM reseau_signalement x WHERE x.id = p_signalement;
    v_libelle := cloud_reseau_libelle(s.reseau);
    SELECT count(*) INTO n FROM reseau_signalement x WHERE x.officine_id = s.officine_id AND x.reseau = s.reseau AND x.cree_le > now() - interval '30 days';
    IF s.reseau = 'groupe' THEN
        v_palier := 'rappel';
        PERFORM cloud_reseau_notifier(s.officine_id, 'rappel', left(format('Information (%s, %s) : %s. Faits : %s. Aucune sanction n''est prévue dans votre groupe ; ce message vous prévient seulement.',
            v_libelle, to_char(s.jour, 'DD/MM/YYYY'), cloud_reseau_regle_libelle(s.regle), s.faits), 400));
    ELSIF n <= 1 THEN
        v_palier := 'rappel';
        PERFORM cloud_reseau_notifier(s.officine_id, 'rappel', left(format('Rappel à l''ordre (%s, %s) : %s. Faits : %s. Une récidive peut mener à l''exclusion du réseau et au signalement aux membres.',
            v_libelle, to_char(s.jour, 'DD/MM/YYYY'), cloud_reseau_regle_libelle(s.regle), s.faits), 400));
    ELSIF n = 2 OR (s.reseau LIKE 'entraide:%' AND cloud_entraide_membres_actifs(substr(s.reseau, 10)::uuid) < 3) THEN
        v_palier := 'suspension';
        INSERT INTO reseau_suspension (reseau, officine_id, fin, signalement_id) VALUES (s.reseau, s.officine_id, now() + interval '7 days', s.id);
        PERFORM cloud_reseau_notifier(s.officine_id, 'suspension', left(format('Recherches suspendues 7 jours dans le %s : second signalement en 30 jours (%s). Une nouvelle récidive mène au vote d''expulsion ou à la décision de l''éditeur.',
            v_libelle, cloud_reseau_regle_libelle(s.regle)), 400));
    ELSIF s.reseau LIKE 'entraide:%' THEN
        v_palier := 'vote';
        v_entraide := substr(s.reseau, 10)::uuid;
        PERFORM cloud_reseau_ouvrir_vote(v_entraide, 'expulsion', s.officine_id, NULL, 'comportement_signale',
            left(format('%s signalements en 30 jours, dernier : %s', n, cloud_reseau_regle_libelle(s.regle)), 300), 'paliers', NULL, NULL);
    ELSE
        v_palier := 'dossier';
        INSERT INTO reseau_dossier (officine_id, niveau, signalements) VALUES (s.officine_id, substr(s.reseau, 8), n) ON CONFLICT DO NOTHING;
        UPDATE reseau_dossier d SET signalements = n WHERE d.officine_id = s.officine_id AND d.niveau = substr(s.reseau, 8) AND d.statut = 'ouvert';
        PERFORM cloud_reseau_notifier(s.officine_id, 'dossier', left(format('Récidive dans le %s (%s signalements en 30 jours) : le dossier est soumis à la décision de l''éditeur, qui peut vous exclure de ce réseau.',
            v_libelle, n), 400));
    END IF;
    UPDATE reseau_signalement SET palier = v_palier WHERE id = s.id;
    PERFORM cloud_journaliser(s.officine_id, NULL, 'reseau_signalement', left(format('signalement (%s, %s) : %s ; palier : %s', v_libelle, s.regle, s.faits, v_palier), 500));
    RETURN v_palier;
END $$;
