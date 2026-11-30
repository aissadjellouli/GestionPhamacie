-- =====================================================================
-- 077 -- Réseaux d'officines : détection « sans réciprocité » retirée (décision du titulaire du 2026-11-30, « go sans réciprocité supprimée »)
--   Suite du 076 (seule l'appartenance au réseau donne le droit d'y chercher) : chercher sans partager son stock est permis ; plus aucun
--   signalement ni sanction automatique pour ce motif. Script séparé du 076 (déjà passé sur la base de dev) : autre sujet (détection des
--   abus, scripts 053, 059, 066, 069), son propre retour arrière et ses propres tests.
--   * cloud_reseau_detecter (069) : n'écrit plus de signalement « sans_reciprocite » (limites et essais de quantités inchangés).
--   * cloud_reseau_faits et cloud_reseau_faits_plainte (069) : le fait « sans réciprocité » vaut toujours 0 (une plainte qui le cite n'a
--     aucun fait vérifiable pour lui).
--   * cloud_reseau_palier (062) : les signalements « sans_reciprocite » déjà enregistrés ne comptent plus dans les paliers (rappel,
--     suspension, vote, dossier) ; ils restent en base (données, jamais effacées) et restent lisibles.
--   * Inchangés : la règle « sans_reciprocite » reste admise par les tables (anciennes lignes), son libellé reste affiché ; les suspensions
--     déjà prononcées suivent leur cours.
--   Gardes de rejeu ajoutées aux scripts 062 et 069. Retour : retour/077_reseau_sans_reciprocite_retiree_retour.sql. Prérequis : 076.
--   Idempotent. Nombre de signalements « sans_reciprocite » déjà enregistrés : affiché (NOTICE).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_reseau_membre_d_un_reseau(uuid)') IS NULL THEN
        RAISE EXCEPTION 'Script 076 absent : le passer avant 077. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Détection des abus (069) : plus de « sans réciprocité » ----
CREATE OR REPLACE FUNCTION cloud_reseau_detecter() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE c record; f record; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    -- Script 077 : plus de signalement « sans réciprocité » (chercher sans partager son stock est permis)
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
        EXCEPTION WHEN others THEN
            -- Aucun message d'erreur SQL au journal du titulaire : code seul (F8)
            PERFORM cloud_journaliser(c.officine, NULL, 'reseau_detection_erreur', 'signalements non calculés (erreur interne, code ' || SQLSTATE || ')');
        END;
    END LOOP;
    RETURN NULL;
END $$;

-- ---- 2. Faits vérifiables (069) : « sans réciprocité » toujours 0 ----
CREATE OR REPLACE FUNCTION cloud_reseau_faits(p_officine uuid, p_reseau text, OUT jours_limite integer, OUT essais_max integer, OUT sans_reciprocite integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
        v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
        v_l date; v_e date; v_s date; v_niv smallint; v_ent uuid;
BEGIN
    -- Script 069 : journal reseau_consultation_detail
    -- Script 077 : sans_reciprocite toujours 0 (fait retiré : chercher sans partager son stock est permis)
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
END $$;

-- ---- 3. Faits d'une plainte (069) : « sans réciprocité » toujours 0 ----
CREATE OR REPLACE FUNCTION cloud_reseau_faits_plainte(p_officine uuid, p_reseau text, OUT reel_limites integer, OUT neuf_limites integer,
    OUT reel_essais integer, OUT neuf_essais integer, OUT reel_sans integer, OUT neuf_sans integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_l date; v_e date; v_s date; v_ouvert boolean; v_niv smallint; v_ent uuid;
BEGIN
    -- Script 069 : journal reseau_consultation_detail
    -- Script 077 : reel_sans et neuf_sans toujours 0 (fait « sans réciprocité » retiré)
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
END $$;

-- ---- 4. Paliers (062) : anciens signalements « sans réciprocité » hors du compte ----
CREATE OR REPLACE FUNCTION cloud_reseau_palier(p_signalement bigint) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE s reseau_signalement; n integer; v_palier text; v_libelle text; v_entraide uuid;
BEGIN
    SELECT * INTO s FROM reseau_signalement x WHERE x.id = p_signalement;
    v_libelle := cloud_reseau_libelle(s.reseau);
    -- Script 077 : les signalements « sans réciprocité » déjà enregistrés (règle retirée) ne comptent plus dans les paliers
    SELECT count(*) INTO n FROM reseau_signalement x WHERE x.officine_id = s.officine_id AND x.reseau = s.reseau AND x.cree_le > now() - interval '30 days'
      AND x.regle <> 'sans_reciprocite';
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

-- ---- 5. Signalements « sans réciprocité » déjà enregistrés : gardés, comptés (table cloisonnée : lue officine par officine) ----
DO $compte$
DECLARE o uuid; n integer := 0; k integer;
BEGIN
    FOR o IN SELECT id FROM officine LOOP
        PERFORM set_config('app.officine_id', o::text, true);
        SELECT count(*) INTO k FROM reseau_signalement s WHERE s.officine_id = o AND s.regle = 'sans_reciprocite';
        n := n + k;
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
    RAISE NOTICE '077 : % signalement(s) « sans_reciprocite » déjà enregistré(s), gardé(s), ne comptent plus dans les paliers', n;
END $compte$;
