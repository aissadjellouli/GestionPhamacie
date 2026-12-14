-- =====================================================================
-- 059 -- Réseaux d'officines : corrections des revues (2/2 : signalements, votes secrets, plaintes) — décisions du titulaire du 2026-11-29
--   * B1 : un même fait n'est plus signalé chaque jour. Période déjà retenue mémorisée par réseau, officine et règle
--     (reseau_fait_retenu) : « limites » ne compte que les jours postérieurs au dernier signalement ; « essais_quantites » et
--     « sans_reciprocite » ne comptent que les recherches du jour courant (heure d'Africa/Algiers), une fois par jour.
--   * M1 : plainte confirmée à partir de 3 jours à la limite (seuil de E1) ; un fait déjà signalé ou déjà retenu dans une plainte ne
--     compte qu'une fois ; au plus UNE plainte confirmée comptée par cible et par réseau tous les 7 jours, tous plaignants confondus ;
--     au plaignant : « confirmée » ou « infirmée » sans aucun chiffre ; une plainte sur des faits déjà signalés n'est jamais comptée
--     deux fois (reseau_plainte.comptee).
--   * M2 : vote secret renforcé. reseau_vote_votant (qui a voté : vote_id, officine_id) est séparée de reseau_vote_decompte (compteurs
--     pour, contre, abstentions) : plus aucun bulletin individuel ni horodatage. Les bulletins existants sont migrés sans perte
--     (votants gardés, voix comptées avec la règle de clôture d'avant : membres actuels hors membre visé), puis la table
--     reseau_vote_bulletin est vidée (gardée vide : le script 053 la crée encore s'il est rejoué).
--     Changement : une voix déposée compte même si le membre quitte ensuite le réseau (le lien voix-membre n'existe plus).
--   * I4 : clôture des votes sous le verrou « reseau_entraide » (aucune clôture en parallèle d'une autre décision).
--   * I5 : l'exclusion relance la conclusion des demandes d'entrée ouvertes (sans le membre exclu).
--   * F8 : plus de message d'erreur SQL au journal du titulaire (code d'erreur seul).
--   * F4 : un vote à moins de 4 votants possibles ne publie que « adopté » ou « rejeté », sans le décompte des voix.
--   * F5 : le plaignant n'est jamais révélé au mis en cause.
--   * F7 : l'alerte envoyée au poste ne relaie plus que la catégorie du motif d'exclusion (le texte libre reste dans les écrans du central).
--   * Mineurs : CHECK sur le format de reseau_suspension.reseau et reseau_exclusion.reseau ; porter_plainte retire les éléments NULL
--     de la liste des faits ; membres dont l'officine est résiliée exclus des comptes (cloud_entraide_membres_actifs, 058) ; page bornée.
--   Droit d'ouverture des écrans : « reseaux » (055). Prérequis : 058. Idempotent. À passer après 058.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_entraide_membres_actifs(uuid)') IS NULL THEN
        RAISE EXCEPTION 'Script 058 absent : le passer avant 059. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Tables ----
CREATE TABLE IF NOT EXISTS reseau_vote_votant (
    vote_id     bigint NOT NULL REFERENCES reseau_vote (id),
    officine_id uuid NOT NULL REFERENCES officine (id),
    PRIMARY KEY (vote_id, officine_id)
);
COMMENT ON TABLE reseau_vote_votant IS 'Réseau (script 059) : officines qui ont voté (une seule fois), sans horodatage ni choix ; séparée des compteurs : le choix d''un membre n''est écrit nulle part.';

CREATE TABLE IF NOT EXISTS reseau_vote_decompte (
    vote_id     bigint PRIMARY KEY REFERENCES reseau_vote (id),
    pour        integer NOT NULL DEFAULT 0 CHECK (pour >= 0),
    contre      integer NOT NULL DEFAULT 0 CHECK (contre >= 0),
    abstentions integer NOT NULL DEFAULT 0 CHECK (abstentions >= 0)
);
COMMENT ON TABLE reseau_vote_decompte IS 'Réseau (script 059) : voix reçues par vote (compteurs seuls, aucun lien avec les votants).';

CREATE TABLE IF NOT EXISTS reseau_fait_retenu (
    reseau      text NOT NULL CHECK (reseau ~ '^(entraide:[0-9a-f-]{36}|defaut:(national|region|wilaya|daira|commune))$'),
    officine_id uuid NOT NULL REFERENCES officine (id),
    regle       text NOT NULL CHECK (regle IN ('limites', 'essais_quantites', 'sans_reciprocite')),
    jusqu_au    date NOT NULL,
    PRIMARY KEY (reseau, officine_id, regle)
);
COMMENT ON TABLE reseau_fait_retenu IS 'Réseau (script 059) : dernier jour (heure d''Algérie) dont les faits ont déjà été retenus par un signalement ou une plainte, par réseau, officine et règle ; seuls les faits postérieurs comptent.';

ALTER TABLE reseau_plainte ADD COLUMN IF NOT EXISTS comptee boolean NOT NULL DEFAULT true;
COMMENT ON COLUMN reseau_plainte.comptee IS 'Script 059 : la plainte confirmée a donné lieu à un signalement (faux : faits déjà retenus ou plafond de 1 plainte par cible, réseau et 7 jours).';

DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reseau_suspension_reseau') THEN
        ALTER TABLE reseau_suspension ADD CONSTRAINT ck_reseau_suspension_reseau
            CHECK (reseau ~ '^(entraide:[0-9a-f-]{36}|defaut:(national|region|wilaya|daira|commune))$');
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reseau_exclusion_reseau') THEN
        ALTER TABLE reseau_exclusion ADD CONSTRAINT ck_reseau_exclusion_reseau
            CHECK (reseau ~ '^(entraide:[0-9a-f-]{36}|defaut:(national|region|wilaya|daira|commune))$');
    END IF;
END $$;

-- Votants : ajout seul (comme l'ancienne table des bulletins)
DROP TRIGGER IF EXISTS trg_reseau_vote_votant_ajout_seul ON reseau_vote_votant;
CREATE TRIGGER trg_reseau_vote_votant_ajout_seul BEFORE UPDATE OR DELETE ON reseau_vote_votant
    FOR EACH ROW EXECUTE FUNCTION cloud_reseau_ajout_seul();

DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['reseau_vote_votant', 'reseau_vote_decompte', 'reseau_fait_retenu'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', r);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', r); END IF;
    END LOOP;
END $droits$;
COMMENT ON TABLE reseau_vote_bulletin IS 'Réseau (script 053) : OBSOLÈTE depuis le 059, gardée vide (le 053 la recrée s''il est rejoué) ; les votes sont dans reseau_vote_votant et reseau_vote_decompte.';

-- ---- 2. Migration des bulletins existants (interne, jamais accordée) ----
-- Votants gardés tous ; voix comptées avec la règle de clôture d'avant (membres actuels du réseau, hors membre visé) ; table vidée ensuite.
-- Rien n'est supprimé avant que la copie soit faite (une seule transaction). Rendu : nombre de bulletins migrés.
CREATE OR REPLACE FUNCTION cloud_reseau_votes_migrer_bulletins() RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE n integer;
BEGIN
    SELECT count(*) INTO n FROM reseau_vote_bulletin;
    IF n = 0 THEN RETURN 0; END IF;
    INSERT INTO reseau_vote_votant (vote_id, officine_id) SELECT b.vote_id, b.officine_id FROM reseau_vote_bulletin b ON CONFLICT DO NOTHING;
    INSERT INTO reseau_vote_decompte (vote_id, pour, contre, abstentions)
    SELECT v.id, count(*) FILTER (WHERE b.choix = 'pour'), count(*) FILTER (WHERE b.choix = 'contre'), count(*) FILTER (WHERE b.choix = 'abstention')
    FROM reseau_vote_bulletin b JOIN reseau_vote v ON v.id = b.vote_id
    WHERE EXISTS (SELECT 1 FROM reseau_entraide_membre m WHERE m.reseau_id = v.entraide_id AND m.officine_id = b.officine_id)
      AND b.officine_id IS DISTINCT FROM v.vise_officine
    GROUP BY v.id
    ON CONFLICT (vote_id) DO UPDATE SET pour = reseau_vote_decompte.pour + EXCLUDED.pour, contre = reseau_vote_decompte.contre + EXCLUDED.contre,
        abstentions = reseau_vote_decompte.abstentions + EXCLUDED.abstentions;
    -- Votes sans voix retenue : compteurs à zéro (l'absence de ligne est aussi lue comme zéro)
    IF (SELECT count(*) FROM reseau_vote_votant WHERE vote_id IN (SELECT DISTINCT vote_id FROM reseau_vote_bulletin)) < (SELECT count(*) FROM reseau_vote_bulletin) THEN
        RAISE EXCEPTION 'Migration des bulletins : votants manquants, rien n''est vidé';
    END IF;
    TRUNCATE reseau_vote_bulletin;
    RETURN n;
END $$;
DO $$ BEGIN PERFORM cloud_reseau_votes_migrer_bulletins(); END $$;

-- ---- 3. Faits vérifiables (B1, M1) ----
-- E1 (signalements automatiques) : « limites » = jours à la limite POSTÉRIEURS au dernier signalement (30 derniers jours) ; « essais_quantites »
-- et « sans_reciprocite » = recherches du jour courant seulement, une fois par jour. Jours à l'heure d'Africa/Algiers.
-- Garde de rejeu (script 062) : fonction redéfinie par le script 062 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regclass('public.reseau_rs4_reglage') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_faits') THEN
        RAISE NOTICE 'cloud_reseau_faits : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_faits(p_officine uuid, p_reseau text, OUT jours_limite integer, OUT essais_max integer, OUT sans_reciprocite integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_cercle text := CASE WHEN p_reseau LIKE 'entraide:%' THEN 'sous_reseaux' ELSE 'zone' END;
        v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
        v_debut timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
        v_l date; v_e date; v_s date;
BEGIN
    SELECT max(r.jusqu_au) FILTER (WHERE r.regle = 'limites'), max(r.jusqu_au) FILTER (WHERE r.regle = 'essais_quantites'),
           max(r.jusqu_au) FILTER (WHERE r.regle = 'sans_reciprocite')
    INTO v_l, v_e, v_s FROM reseau_fait_retenu r WHERE r.reseau = p_reseau AND r.officine_id = p_officine;
    SELECT count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date) INTO jours_limite FROM reseau_consultation c
    WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.resultat = 'limite' AND c.le > now() - interval '30 days'
      AND (c.le AT TIME ZONE 'Africa/Algiers')::date > coalesce(v_l, date '0001-01-01');
    essais_max := 0;
    IF v_e IS NULL OR v_e < v_jour THEN
        SELECT coalesce(max(q), 0) INTO essais_max FROM (
            SELECT count(DISTINCT c.quantite_demandee) q FROM reseau_consultation c
            WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.le >= v_debut
            GROUP BY c.officine_consultee, c.cle) x;
    END IF;
    sans_reciprocite := 0;
    IF (v_s IS NULL OR v_s < v_jour) AND NOT EXISTS (SELECT 1 FROM reseau_cercle r WHERE r.officine_id = p_officine AND r.cercle = v_cercle AND r.actif) THEN
        SELECT count(*) INTO sans_reciprocite FROM reseau_consultation c
        WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.le >= v_debut;
    END IF;
END $$;
$def$;
    END IF;
END $rejeu$;

-- V1 (plaintes) : faits RÉELS (30 derniers jours, seuils de E1 : 3 jours à la limite, 4 quantités, 1 recherche sans réciprocité) et faits
-- NEUFS (parmi eux, ceux que ni un signalement ni une plainte n'a déjà retenus : jours postérieurs à la période retenue)
-- Garde de rejeu (script 066) : fonction redéfinie par le script 066 (exceptions de réglage par réseau) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regprocedure('public.cloud_reseau_actif(uuid,text)') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_faits_plainte') THEN
        RAISE NOTICE 'cloud_reseau_faits_plainte : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_faits_plainte(p_officine uuid, p_reseau text, OUT reel_limites integer, OUT neuf_limites integer,
    OUT reel_essais integer, OUT neuf_essais integer, OUT reel_sans integer, OUT neuf_sans integer)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_cercle text := CASE WHEN p_reseau LIKE 'entraide:%' THEN 'sous_reseaux' ELSE 'zone' END;
        v_l date; v_e date; v_s date; v_ouvert boolean;
BEGIN
    SELECT max(r.jusqu_au) FILTER (WHERE r.regle = 'limites'), max(r.jusqu_au) FILTER (WHERE r.regle = 'essais_quantites'),
           max(r.jusqu_au) FILTER (WHERE r.regle = 'sans_reciprocite')
    INTO v_l, v_e, v_s FROM reseau_fait_retenu r WHERE r.reseau = p_reseau AND r.officine_id = p_officine;
    v_l := coalesce(v_l, date '0001-01-01'); v_e := coalesce(v_e, date '0001-01-01'); v_s := coalesce(v_s, date '0001-01-01');
    SELECT count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date),
           count(DISTINCT (c.le AT TIME ZONE 'Africa/Algiers')::date) FILTER (WHERE (c.le AT TIME ZONE 'Africa/Algiers')::date > v_l)
    INTO reel_limites, neuf_limites FROM reseau_consultation c
    WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.resultat = 'limite' AND c.le > now() - interval '30 days';
    SELECT coalesce(max(q), 0), coalesce(max(qn), 0) INTO reel_essais, neuf_essais FROM (
        SELECT count(DISTINCT c.quantite_demandee) q,
               CASE WHEN (c.le AT TIME ZONE 'Africa/Algiers')::date > v_e THEN count(DISTINCT c.quantite_demandee) ELSE 0 END qn
        FROM reseau_consultation c
        WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.le > now() - interval '30 days'
        GROUP BY c.officine_consultee, c.cle, (c.le AT TIME ZONE 'Africa/Algiers')::date) x;
    v_ouvert := EXISTS (SELECT 1 FROM reseau_cercle r WHERE r.officine_id = p_officine AND r.cercle = v_cercle AND r.actif);
    reel_sans := 0; neuf_sans := 0;
    IF NOT v_ouvert THEN
        SELECT count(*), count(*) FILTER (WHERE (c.le AT TIME ZONE 'Africa/Algiers')::date > v_s) INTO reel_sans, neuf_sans FROM reseau_consultation c
        WHERE c.officine_cherche = p_officine AND c.reseau = p_reseau AND c.le > now() - interval '30 days';
    END IF;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 4. Signalements automatiques (B1, F8) ----
-- Nouveau signalement (une fois par réseau, officine, règle et jour) suivi de son palier ; retient la période pour les trois règles vérifiables
CREATE OR REPLACE FUNCTION cloud_reseau_signaler(p_reseau text, p_officine uuid, p_regle text, p_faits text, p_nombre integer, p_jour date, p_plainte bigint)
RETURNS bigint
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_id bigint;
BEGIN
    INSERT INTO reseau_signalement (reseau, officine_id, regle, faits, nombre, jour, plainte_id)
    VALUES (p_reseau, p_officine, p_regle, left(p_faits, 300), greatest(p_nombre, 1), p_jour, p_plainte)
    ON CONFLICT (reseau, officine_id, regle, jour) DO NOTHING RETURNING id INTO v_id;
    IF v_id IS NOT NULL THEN
        IF p_regle IN ('limites', 'essais_quantites', 'sans_reciprocite') THEN
            INSERT INTO reseau_fait_retenu (reseau, officine_id, regle, jusqu_au) VALUES (p_reseau, p_officine, p_regle, p_jour)
            ON CONFLICT (reseau, officine_id, regle) DO UPDATE SET jusqu_au = greatest(reseau_fait_retenu.jusqu_au, EXCLUDED.jusqu_au);
        END IF;
        PERFORM cloud_reseau_palier(v_id);
    END IF;
    RETURN v_id;
END $$;

-- Garde de rejeu (script 069) : fonction redéfinie par le script 069 (journal reseau_consultation_detail) ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_detecter' AND prosrc LIKE '%Script 069%') THEN
        RAISE NOTICE 'cloud_reseau_detecter : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_detecter() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE c record; f record; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    FOR c IN SELECT DISTINCT n.officine_cherche AS officine, n.reseau FROM nouvelles n WHERE n.reseau IS NOT NULL LOOP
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
$def$;
    END IF;
END $rejeu$;

-- Paliers (E2) : un réseau de moins de 3 membres actifs ne vote pas (nouvelle suspension)
-- Garde de rejeu (script 062) : fonction redéfinie par le script 062 ; rejouer ce script ensuite n'en ramène pas l'ancienne définition.
DO $rejeu$ BEGIN
    IF (to_regclass('public.reseau_rs4_reglage') IS NOT NULL) AND EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_reseau_palier') THEN
        RAISE NOTICE 'cloud_reseau_palier : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_reseau_palier(p_signalement bigint) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE s reseau_signalement; n integer; v_palier text; v_libelle text; v_entraide uuid;
BEGIN
    SELECT * INTO s FROM reseau_signalement x WHERE x.id = p_signalement;
    v_libelle := cloud_reseau_libelle(s.reseau);
    SELECT count(*) INTO n FROM reseau_signalement x WHERE x.officine_id = s.officine_id AND x.reseau = s.reseau AND x.cree_le > now() - interval '30 days';
    IF n <= 1 THEN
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
$def$;
    END IF;
END $rejeu$;

-- Rappel de reprise des signalements déjà faits : leur période est retenue (aucun nouveau signalement pour des faits déjà sanctionnés)
INSERT INTO reseau_fait_retenu (reseau, officine_id, regle, jusqu_au)
SELECT s.reseau, s.officine_id, s.regle, max(s.jour) FROM reseau_signalement s
WHERE s.regle IN ('limites', 'essais_quantites', 'sans_reciprocite')
GROUP BY s.reseau, s.officine_id, s.regle
ON CONFLICT (reseau, officine_id, regle) DO UPDATE SET jusqu_au = greatest(reseau_fait_retenu.jusqu_au, EXCLUDED.jusqu_au);

-- ---- 5. Dissolution et exclusion (I5, membres actifs) ----
CREATE OR REPLACE FUNCTION cloud_entraide_dissoudre_si_seul(p_reseau uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE o uuid;
BEGIN
    IF cloud_entraide_membres_actifs(p_reseau) > 1 THEN RETURN false; END IF;
    FOR o IN SELECT m.officine_id FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau LOOP
        PERFORM cloud_journaliser(o, NULL, 'entraide_dissolution', format('réseau d''entraide %s dissous : il ne restait qu''un membre', left(p_reseau::text, 8)));
    END LOOP;
    DELETE FROM reseau_entraide_membre m WHERE m.reseau_id = p_reseau;
    UPDATE reseau_entraide SET dissous_le = now() WHERE id = p_reseau AND dissous_le IS NULL;
    UPDATE reseau_entraide_demande x SET statut = 'annulee', close_le = now() WHERE x.reseau_id = p_reseau AND x.statut = 'ouverte';
    UPDATE reseau_entraide_invitation SET expire_le = now() WHERE reseau_id = p_reseau AND utilise_le IS NULL AND expire_le > now();
    UPDATE reseau_vote SET statut = 'annule', clos_le = now() WHERE entraide_id = p_reseau AND statut = 'ouvert';
    RETURN true;
END $$;

-- Exclusion (E7) : 6 mois ; la raison d'un vote ne publie le décompte que s'il y avait au moins 4 votants possibles (F4)
CREATE OR REPLACE FUNCTION cloud_reseau_exclure(p_reseau text, p_officine uuid, p_origine text, p_raison text, p_vote bigint, p_dossier bigint) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_entraide uuid; v_libelle text := cloud_reseau_libelle(p_reseau); d bigint; v_cat text;
BEGIN
    INSERT INTO reseau_exclusion (reseau, officine_id, jusqu_au, origine, raison, vote_id, dossier_id)
    VALUES (p_reseau, p_officine, now() + interval '6 months', p_origine, left(p_raison, 300), p_vote, p_dossier);
    IF p_reseau LIKE 'entraide:%' THEN
        v_entraide := substr(p_reseau, 10)::uuid;
        DELETE FROM reseau_entraide_membre m WHERE m.reseau_id = v_entraide AND m.officine_id = p_officine;
        UPDATE reseau_entraide_demande x SET statut = 'annulee', close_le = now() WHERE x.reseau_id = v_entraide AND x.officine_id = p_officine AND x.statut = 'ouverte';
        UPDATE reseau_vote SET statut = 'annule', clos_le = now() WHERE entraide_id = v_entraide AND vise_officine = p_officine AND statut = 'ouvert';
        IF NOT cloud_entraide_dissoudre_si_seul(v_entraide) THEN
            -- Le membre exclu ne compte plus : une demande peut alors être acceptée par tous les membres restants (I5)
            FOR d IN SELECT x.id FROM reseau_entraide_demande x WHERE x.reseau_id = v_entraide AND x.statut = 'ouverte' ORDER BY x.id LOOP
                PERFORM cloud_entraide_conclure(d);
            END LOOP;
        END IF;
    ELSE
        DELETE FROM reseau_defaut_adhesion a WHERE a.officine_id = p_officine AND a.niveau = substr(p_reseau, 8);
    END IF;
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_exclusion', left(format('exclusion du %s pour 6 mois (%s) : %s', v_libelle, p_origine, p_raison), 500));
    -- F7 : l'alerte ne relaie que la catégorie du motif ; le texte libre reste lisible dans les écrans du serveur central
    v_cat := CASE WHEN p_origine = 'vote' THEN
                      (SELECT CASE v.raison_categorie WHEN 'comportement_signale' THEN 'comportement signalé' WHEN 'accord_non_respecte' THEN 'accord non respecté'
                                                      WHEN 'faute_grave' THEN 'faute grave' ELSE 'autre motif' END FROM reseau_vote v WHERE v.id = p_vote)
                  ELSE 'récidive dans un réseau par défaut' END;
    PERFORM cloud_reseau_notifier(p_officine, 'exclusion', left(format('Exclusion du %s pour 6 mois, décidée le %s (%s). Catégorie du motif : %s. Détail dans les écrans du serveur central.', v_libelle,
        to_char(now() AT TIME ZONE 'Africa/Algiers', 'DD/MM/YYYY'), CASE p_origine WHEN 'vote' THEN 'vote des membres' ELSE 'décision de l''éditeur' END,
        coalesce(v_cat, 'autre motif')), 400));
END $$;

-- ---- 6. Clôture des votes (I4, M2, F4) ----
-- Sous le verrou « reseau_entraide » (le même que toutes les décisions) ; voix lues dans les compteurs ; membres actifs hors membre visé
CREATE OR REPLACE FUNCTION cloud_reseau_clore_votes() RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v reseau_vote; p int; c int; a int; possibles int; adopte boolean; n int := 0; v_cle text; v_detail text;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM reseau_vote x WHERE x.statut = 'ouvert' AND x.echeance <= now()) THEN RETURN 0; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    FOR v IN SELECT * FROM reseau_vote x WHERE x.statut = 'ouvert' AND x.echeance <= now() ORDER BY x.id FOR UPDATE LOOP
        SELECT coalesce(d.pour, 0), coalesce(d.contre, 0), coalesce(d.abstentions, 0) INTO p, c, a
        FROM (SELECT 1) s LEFT JOIN reseau_vote_decompte d ON d.vote_id = v.id;
        SELECT count(*) INTO possibles FROM reseau_entraide_membre m JOIN officine o ON o.id = m.officine_id AND o.resiliee_le IS NULL
        WHERE m.reseau_id = v.entraide_id AND m.officine_id IS DISTINCT FROM v.vise_officine;
        adopte := possibles > 0 AND p * 2 > possibles;
        -- Intitulé adopté mais pris entre-temps ou devenu refusé : rejeté
        IF adopte AND v.objet = 'intitule' THEN
            v_cle := cloud_entraide_cle(v.valeur);
            IF EXISTS (SELECT 1 FROM reseau_entraide e WHERE e.intitule_cle = v_cle AND e.dissous_le IS NULL AND e.id <> v.entraide_id)
               OR EXISTS (SELECT 1 FROM reseau_nom_refuse r WHERE position(r.nom_cle IN v_cle) > 0) THEN
                adopte := false;
            END IF;
        END IF;
        UPDATE reseau_vote SET statut = CASE WHEN adopte THEN 'adopte' ELSE 'rejete' END, pour = p, contre = c, abstentions = a,
                               votants_possibles = possibles, clos_le = now() WHERE id = v.id;
        -- F4 : moins de 4 votants possibles, le décompte n'est jamais publié
        v_detail := CASE WHEN possibles >= 4 THEN format('%s pour, %s contre, %s abstention(s) sur %s votants possibles', p, c, a, possibles) END;
        IF adopte THEN
            IF v.objet = 'expulsion' THEN
                PERFORM cloud_reseau_exclure('entraide:' || v.entraide_id, v.vise_officine, 'vote',
                    left('vote des membres : expulsion adoptée' || coalesce(' (' || v_detail || ')', '') || coalesce(' ; motif : ' || v.raison_texte, ''), 300), v.id, NULL);
            ELSIF v.objet = 'intitule' THEN
                UPDATE reseau_entraide SET intitule = v.valeur, intitule_cle = cloud_entraide_cle(v.valeur) WHERE id = v.entraide_id;
            ELSE
                UPDATE reseau_entraide SET visibilite = v.valeur WHERE id = v.entraide_id;
            END IF;
        ELSIF v.objet = 'expulsion' THEN
            PERFORM cloud_reseau_notifier(v.vise_officine, 'resultat_vote', left(format('Vote d''expulsion rejeté dans le %s%s. Vous restez membre.',
                cloud_reseau_libelle('entraide:' || v.entraide_id), coalesce(' : ' || v_detail, '')), 400));
        END IF;
        n := n + 1;
    END LOOP;
    RETURN n;
END $$;

-- ---- 7. Écrans du titulaire (droit « reseaux ») ----
-- Votes : voix publiées seulement à la clôture et s'il y avait au moins 4 votants possibles (F4) ; « a voté » lu dans les votants
-- Garde de rejeu (script 074) : fonction remplacée par le script 074 (objet en une phrase, demandeur masqué pour une expulsion, faits) ;
-- rejouer ce script ensuite n'en ramène pas l'ancienne définition (type de retour différent).
DO $rejeu$ BEGIN
    IF to_regprocedure('public.cloud_reseau_vote_faits(bigint)') IS NOT NULL THEN
        RAISE NOTICE 'cloud_ecran_titulaire_reseau_votes : définition plus récente gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_votes(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (vote_id bigint, entraide_id uuid, intitule text, objet text, valeur text, vise text, vise_moi boolean, raison_categorie text,
               raison_texte text, reponse text, ouvert_le timestamptz, echeance timestamptz, statut text, pour integer, contre integer,
               abstentions integer, votants_possibles integer, a_vote boolean, peut_voter boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    PERFORM cloud_reseau_clore_votes();
    RETURN QUERY
        SELECT x.id, x.entraide_id, e.intitule, x.objet, x.valeur, CASE WHEN x.vise_officine IS NOT NULL THEN cloud_entraide_libelle(x.vise_officine) END,
               x.vise_officine IS NOT DISTINCT FROM p_officine, x.raison_categorie, x.raison_texte, x.reponse, x.ouvert_le, x.echeance, x.statut,
               CASE WHEN x.votants_possibles >= 4 THEN x.pour END, CASE WHEN x.votants_possibles >= 4 THEN x.contre END,
               CASE WHEN x.votants_possibles >= 4 THEN x.abstentions END, x.votants_possibles,
               EXISTS (SELECT 1 FROM reseau_vote_votant b WHERE b.vote_id = x.id AND b.officine_id = p_officine),
               x.statut = 'ouvert' AND x.vise_officine IS DISTINCT FROM p_officine AND cloud_reseau_membre(p_officine, x.entraide_id)
                   AND NOT EXISTS (SELECT 1 FROM reseau_vote_votant b WHERE b.vote_id = x.id AND b.officine_id = p_officine)
        FROM reseau_vote x JOIN reseau_entraide e ON e.id = x.entraide_id
        WHERE (cloud_reseau_membre(p_officine, x.entraide_id) OR x.vise_officine = p_officine)
          AND (x.statut = 'ouvert' OR x.clos_le > now() - interval '30 days')
        ORDER BY (x.statut = 'ouvert') DESC, x.ouvert_le DESC
        LIMIT 50;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Bulletin (secret) : le votant est noté sans son choix, la voix est ajoutée au compteur sans le votant. Statuts : ok, refuse, vote, vise,
-- choix, deja_vote, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_voter(p_empreinte_jeton text, p_officine uuid, p_vote bigint, p_choix text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; x reseau_vote;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_vote');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    PERFORM cloud_reseau_clore_votes();
    SELECT * INTO x FROM reseau_vote y WHERE y.id = p_vote;
    r := CASE WHEN x.id IS NULL OR x.statut <> 'ouvert' OR NOT cloud_reseau_membre(p_officine, x.entraide_id) THEN 'vote'
              WHEN x.vise_officine = p_officine THEN 'vise'
              WHEN p_choix IS NULL OR p_choix NOT IN ('pour', 'contre', 'abstention') THEN 'choix'
              WHEN EXISTS (SELECT 1 FROM reseau_vote_votant b WHERE b.vote_id = x.id AND b.officine_id = p_officine) THEN 'deja_vote' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_vote', 'refus', 'bulletin:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO reseau_vote_votant (vote_id, officine_id) VALUES (x.id, p_officine);
    INSERT INTO reseau_vote_decompte (vote_id, pour, contre, abstentions)
    VALUES (x.id, (p_choix = 'pour')::int, (p_choix = 'contre')::int, (p_choix = 'abstention')::int)
    ON CONFLICT (vote_id) DO UPDATE SET pour = reseau_vote_decompte.pour + EXCLUDED.pour, contre = reseau_vote_decompte.contre + EXCLUDED.contre,
        abstentions = reseau_vote_decompte.abstentions + EXCLUDED.abstentions;
    -- Vote secret : le choix n'est noté dans aucun journal
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_vote', 'ok', 'bulletin:' || x.id);
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_vote_bulletin', format('bulletin déposé au vote n° %s, compte n° %s', x.id, left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Plaintes déposées par l'officine (résultat sans chiffre) et plaintes confirmées qui la visent (le plaignant n'est jamais nommé : F5)
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_reseau_plaintes(text,uuid)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_titulaire_reseau_plaintes : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_plaintes(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (plainte_id bigint, intitule text, sens text, autre_pharmacie text, faits_cites text, texte text, deposee_le timestamptz, resultat text, constats text,
               plaintes_suspendues_jusqu_au timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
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
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Plainte (V1 à V5, M1). Statuts : ok (rend « confirmee », « infirmee » ou « non_verifiable »), refuse, reseau, vise, suspendu, faits, texte, deja,
-- puis ceux du code. « confirmee » : un fait cité est réel dans les journaux (seuils de E1) ; elle ne donne un signalement que si ces faits
-- n'ont pas déjà été retenus et si aucune autre plainte n'a été comptée contre la même cible dans ce réseau depuis 7 jours.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_porter_plainte(p_empreinte_jeton text, p_officine uuid, p_entraide uuid, p_vise uuid,
    p_faits text[], p_texte text, p_empreinte_code text)
RETURNS TABLE (statut text, resultat text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; f record;
        v_faits text[] := ARRAY(SELECT DISTINCT x FROM unnest(array_remove(coalesce(p_faits, '{}'::text[]), NULL)) x ORDER BY 1);
        v_txt text := nullif(btrim(regexp_replace(coalesce(p_texte, ''), '\s+', ' ', 'g')), ''); v_res text; v_constats text[] := '{}';
        v_reels text[] := '{}'; v_neufs text[] := '{}'; v_comptee boolean := false; v_regle text;
        v_id bigint; v_reseau text := 'entraide:' || p_entraide; v_libelle text; v_infirmees int; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_plainte');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text, NULL::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    r := CASE WHEN NOT cloud_reseau_membre(p_officine, p_entraide) THEN 'reseau'
              WHEN p_vise IS NULL OR p_vise = p_officine OR NOT cloud_reseau_membre(p_vise, p_entraide) THEN 'vise'
              WHEN EXISTS (SELECT 1 FROM reseau_plaignant_suspendu s WHERE s.officine_id = p_officine AND s.jusqu_au > now()) THEN 'suspendu'
              WHEN EXISTS (SELECT 1 FROM unnest(v_faits) x WHERE x NOT IN ('limites', 'essais_quantites', 'sans_reciprocite')) THEN 'faits'
              WHEN length(v_txt) > 500 OR v_txt ~ '[<>[:cntrl:]]' THEN 'texte'
              WHEN EXISTS (SELECT 1 FROM reseau_plainte p WHERE p.entraide_id = p_entraide AND p.plaignant = p_officine AND p.mis_en_cause = p_vise
                           AND p.deposee_le > now() - interval '1 day') THEN 'deja' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_plainte', 'refus', 'plainte:' || r);
        RETURN QUERY SELECT r, NULL::text; RETURN;
    END IF;
    -- Vérification dans les journaux du central (30 derniers jours, ce réseau) : seuls les faits cités et vérifiables comptent
    SELECT * INTO f FROM cloud_reseau_faits_plainte(p_vise, v_reseau);
    IF 'limites' = ANY (v_faits) AND f.reel_limites >= 3 THEN
        v_reels := v_reels || 'limites'::text; v_constats := v_constats || format('limite atteinte %s jour(s)', f.reel_limites);
        IF f.neuf_limites >= 3 THEN v_neufs := v_neufs || 'limites'::text; END IF;
    END IF;
    IF 'essais_quantites' = ANY (v_faits) AND f.reel_essais >= 4 THEN
        v_reels := v_reels || 'essais_quantites'::text; v_constats := v_constats || format('%s quantités essayées le même jour', f.reel_essais);
        IF f.neuf_essais >= 4 THEN v_neufs := v_neufs || 'essais_quantites'::text; END IF;
    END IF;
    IF 'sans_reciprocite' = ANY (v_faits) AND f.reel_sans >= 1 THEN
        v_reels := v_reels || 'sans_reciprocite'::text; v_constats := v_constats || format('%s recherche(s) sans être consultable', f.reel_sans);
        IF f.neuf_sans >= 1 THEN v_neufs := v_neufs || 'sans_reciprocite'::text; END IF;
    END IF;
    v_res := CASE WHEN cardinality(v_faits) = 0 THEN 'non_verifiable' WHEN cardinality(v_reels) > 0 THEN 'confirmee' ELSE 'infirmee' END;
    -- Comptée (signalement) : faits neufs, et aucune plainte déjà comptée contre cette cible dans ce réseau depuis 7 jours (tous plaignants)
    v_comptee := v_res = 'confirmee' AND cardinality(v_neufs) > 0
                 AND NOT EXISTS (SELECT 1 FROM reseau_plainte p WHERE p.entraide_id = p_entraide AND p.mis_en_cause = p_vise
                                 AND p.resultat = 'confirmee' AND p.comptee AND p.deposee_le > now() - interval '7 days');
    INSERT INTO reseau_plainte (entraide_id, plaignant, plaignant_compte, mis_en_cause, faits_cites, texte, resultat, constats, comptee)
    VALUES (p_entraide, p_officine, v.compte_id, p_vise, v_faits, v_txt, v_res,
            CASE v_res WHEN 'confirmee' THEN left(array_to_string(v_constats, ' ; ') || CASE WHEN v_comptee THEN '' ELSE ' (déjà signalé ou plafond atteint : sans nouveau signalement)' END, 300)
                       WHEN 'infirmee' THEN 'aucun des faits cités n''apparaît dans les journaux du central (30 derniers jours)'
                       ELSE 'aucun fait vérifiable cité (limites, essais de quantités, réciprocité)' END,
            v_comptee)
    RETURNING id INTO v_id;
    v_libelle := cloud_reseau_libelle(v_reseau);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_plainte', 'ok', 'plainte:' || v_id || ':' || v_res);
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_plainte', format('plainte n° %s déposée dans le %s : %s', v_id, v_libelle, v_res));
    -- Au plaignant : « confirmée » ou « infirmée », jamais de chiffre
    PERFORM cloud_reseau_notifier(p_officine, 'plainte', left(format('Plainte n° %s (%s) : %s.', v_id, v_libelle,
        CASE v_res WHEN 'confirmee' THEN 'confirmée' WHEN 'infirmee' THEN 'infirmée' ELSE 'non vérifiable, aucun fait vérifiable cité' END), 400));
    IF v_comptee THEN
        -- V4 : une plainte confirmée et comptée est un signalement (paliers E2) ; la période des faits est retenue
        FOREACH v_regle IN ARRAY v_neufs LOOP
            INSERT INTO reseau_fait_retenu (reseau, officine_id, regle, jusqu_au) VALUES (v_reseau, p_vise, v_regle, v_jour)
            ON CONFLICT (reseau, officine_id, regle) DO UPDATE SET jusqu_au = greatest(reseau_fait_retenu.jusqu_au, EXCLUDED.jusqu_au);
        END LOOP;
        PERFORM cloud_journaliser(p_vise, NULL, 'reseau_plainte', format('plainte n° %s confirmée par les journaux du central (%s)', v_id, v_libelle));
        PERFORM cloud_reseau_signaler(v_reseau, p_vise, 'plainte', left('plainte d''un membre confirmée : ' || array_to_string(v_constats, ' ; '), 300),
                                      cardinality(v_neufs), v_jour, v_id);
    ELSIF v_res = 'infirmee' THEN
        -- V3 : 3 plaintes infirmées en 90 jours → rappel au plaignant et plaintes suspendues 30 jours
        SELECT count(*) INTO v_infirmees FROM reseau_plainte p WHERE p.plaignant = p_officine AND p.resultat = 'infirmee' AND p.deposee_le > now() - interval '90 days';
        IF v_infirmees >= 3 THEN
            INSERT INTO reseau_plaignant_suspendu (officine_id, jusqu_au) VALUES (p_officine, now() + interval '30 days')
            ON CONFLICT (officine_id) DO UPDATE SET jusqu_au = EXCLUDED.jusqu_au;
            PERFORM cloud_journaliser(p_officine, NULL, 'reseau_plaintes_suspendues', format('%s plaintes infirmées en 90 jours : plaintes suspendues 30 jours', v_infirmees));
            PERFORM cloud_reseau_notifier(p_officine, 'rappel', left(format('Rappel à l''ordre : %s plaintes infirmées en 90 jours. Vos plaintes sont suspendues 30 jours ; les plaintes répétées et infirmées nuisent au bon déroulement du réseau.',
                v_infirmees), 400));
        END IF;
    END IF;
    RETURN QUERY SELECT 'ok'::text, v_res;
END $$;

-- ---- 8. Écran de l'éditeur : page bornée (I4 sécurité) ----
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_editeur_reseau_dossiers(text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_editeur_reseau_dossiers : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_dossiers(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, dossier_id bigint, pharmacie text, wilaya text, niveau text, ouvert_le timestamptz, signalements integer, faits text,
               statut text, decide_le timestamptz, decision_texte text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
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
END $$
$def139$;
    END IF;
END $rejeu139$;

-- F7 : décision de l'éditeur sur un dossier de réseau par défaut ; la notification d'un classement ne relaie plus le texte libre
-- (statuts : ok, dossier, decision, texte, puis ceux du code)
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_decider(p_empreinte_jeton text, p_dossier bigint, p_decision text, p_texte text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; d reseau_dossier; v_txt text := btrim(regexp_replace(coalesce(p_texte, ''), '\s+', ' ', 'g'));
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO d FROM reseau_dossier x WHERE x.id = p_dossier FOR UPDATE;
    r := CASE WHEN d.id IS NULL OR d.statut <> 'ouvert' THEN 'dossier'
              WHEN p_decision IS NULL OR p_decision NOT IN ('exclusion', 'classe') THEN 'decision'
              WHEN length(v_txt) NOT BETWEEN 5 AND 300 OR v_txt ~ '[<>[:cntrl:]]' THEN 'texte' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, d.officine_id, 'reseau_dossier', 'refus', 'decision:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE reseau_dossier SET statut = p_decision, decision_texte = v_txt, decide_le = now(), decide_compte = v.compte_id WHERE id = d.id;
    IF p_decision = 'exclusion' THEN
        PERFORM cloud_reseau_exclure('defaut:' || d.niveau, d.officine_id, 'editeur', v_txt, NULL, d.id);
    ELSE
        PERFORM cloud_reseau_notifier(d.officine_id, 'dossier', left(format('Dossier de récidive dans le %s classé par l''éditeur. Détail dans les écrans du serveur central.', cloud_reseau_libelle('defaut:' || d.niveau)), 400));
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, d.officine_id, 'reseau_dossier', 'ok', 'decision:' || d.id || ':' || p_decision);
    PERFORM cloud_journaliser(d.officine_id, NULL, 'reseau_dossier', left(format('dossier n° %s (%s) décidé par l''éditeur : %s ; %s', d.id, d.niveau, p_decision, v_txt), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 9. Droits : rien pour PUBLIC ; mêmes accès qu'avant pour les écrans (CREATE OR REPLACE garde les droits accordés) ----
REVOKE ALL ON FUNCTION cloud_reseau_votes_migrer_bulletins(), cloud_reseau_faits(uuid, text), cloud_reseau_faits_plainte(uuid, text),
    cloud_reseau_signaler(text, uuid, text, text, integer, date, bigint), cloud_reseau_detecter(), cloud_reseau_palier(bigint),
    cloud_entraide_dissoudre_si_seul(uuid), cloud_reseau_exclure(text, uuid, text, text, bigint, bigint), cloud_reseau_clore_votes(),
    cloud_ecran_titulaire_reseau_votes(text, uuid), cloud_ecran_titulaire_reseau_voter(text, uuid, bigint, text, text),
    cloud_ecran_titulaire_reseau_plaintes(text, uuid), cloud_ecran_titulaire_reseau_porter_plainte(text, uuid, uuid, uuid, text[], text, text),
    cloud_ecran_editeur_reseau_dossiers(text, int, int), cloud_ecran_editeur_reseau_decider(text, bigint, text, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_reseau_votes(text, uuid), cloud_ecran_titulaire_reseau_voter(text, uuid, bigint, text, text),
    cloud_ecran_titulaire_reseau_plaintes(text, uuid), cloud_ecran_titulaire_reseau_porter_plainte(text, uuid, uuid, uuid, text[], text, text),
    cloud_ecran_editeur_reseau_dossiers(text, int, int), cloud_ecran_editeur_reseau_decider(text, bigint, text, text, text) TO pharma_cloud_ecrans;
