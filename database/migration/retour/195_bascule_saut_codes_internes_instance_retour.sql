-- =====================================================================
-- Retour arrière du script 195 (codes d'étiquettes internes sautés à la promotion, promotion reconnue par instance PostgreSQL)
--   Remet bascule_saut_promotion(p_timeline) du script 187 (sans les codes internes, timeline seule), le rapport de bascule du script
--   189, la contrainte de bascule_saut.compteur du script 187 et la clé unique (timeline) du script 164 ; retire bascule_promotion.systeme
--   et bascule_systeme_courant().
--   REFUSÉ après un saut des codes d'étiquettes internes (trace à conserver), ou si une même timeline est notée pour deux instances
--   (la clé unique sur la timeline seule ne peut plus être remise). Avant, le retour passe.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $refus$ BEGIN
    IF to_regclass('public.bascule_saut') IS NOT NULL AND EXISTS (SELECT 1 FROM bascule_saut WHERE compteur = 'code_interne') THEN
        RAISE EXCEPTION 'Retour du script 195 refusé : les codes d''étiquettes internes ont déjà sauté à une promotion (trace à conserver)';
    END IF;
    IF EXISTS (SELECT 1 FROM bascule_promotion GROUP BY timeline HAVING count(*) > 1) THEN
        RAISE EXCEPTION 'Retour du script 195 refusé : une même timeline est notée pour deux instances PostgreSQL (clé unique sur la timeline seule impossible)';
    END IF;
END $refus$;

DROP FUNCTION IF EXISTS bascule_saut_promotion(int, bigint);
DROP FUNCTION IF EXISTS bascule_systeme_courant();

DO $garde$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ux_bascule_promotion_timeline' AND conrelid = 'bascule_promotion'::regclass) THEN
        ALTER TABLE bascule_promotion DROP CONSTRAINT IF EXISTS ux_bascule_promotion_systeme_timeline;
        ALTER TABLE bascule_promotion ADD CONSTRAINT ux_bascule_promotion_timeline UNIQUE (timeline);
    END IF;
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_bascule_saut_compteur' AND conrelid = 'bascule_saut'::regclass
               AND pg_get_constraintdef(oid) LIKE '%code_interne%') THEN
        ALTER TABLE bascule_saut DROP CONSTRAINT ck_bascule_saut_compteur;
        ALTER TABLE bascule_saut ADD CONSTRAINT ck_bascule_saut_compteur
            CHECK (compteur IN ('ticket', 'facture', 'avoir', 'commande', 'retour', 'recu', 'reglement', 'bon_sortie'));
    END IF;
END $garde$;
ALTER TABLE bascule_promotion DROP COLUMN IF EXISTS systeme;
COMMENT ON TABLE bascule_promotion IS 'Une ligne par timeline de la base : saut des compteurs fait à cette promotion (saut) ou première note sans saut ; clé unique = un seul saut par promotion ; ajout seul (script 164).';

-- Version du script 187
CREATE OR REPLACE FUNCTION bascule_saut_promotion(p_timeline int DEFAULT NULL)
RETURNS TABLE (timeline_notee int, saut_fait boolean, compteurs_sautes int)
LANGUAGE plpgsql AS $$
#variable_conflict use_column
DECLARE
    c_reserve_tickets   constant bigint := 100000;
    c_reserve_factures  constant bigint := 1000;
    c_reserve_avoirs    constant bigint := 1000;
    c_reserve_commandes constant bigint := 1000;
    c_reserve_sequences constant bigint := 1000;
    v_tl        int;
    v_max       int;
    v_promotion bigint;
    v_n         int := 0;
    v_compteur  compteur_ticket;
    v_ancienne  bigint;
    v_nouvelle  bigint;
    v_annee     int := extract(year FROM (now() AT TIME ZONE 'Africa/Algiers'))::int;
    r           record;
    s           record;
BEGIN
    IF pg_is_in_recovery() THEN
        RAISE EXCEPTION 'Saut des compteurs refusé : la base est en lecture seule (2e serveur pas encore promu)' USING ERRCODE = 'read_only_sql_transaction';
    END IF;
    v_tl := COALESCE(p_timeline, bascule_timeline_courante());
    IF v_tl IS NULL OR v_tl < 1 THEN
        RAISE EXCEPTION 'Saut des compteurs refusé : timeline invalide (%)', v_tl USING ERRCODE = 'check_violation';
    END IF;
    -- Deux démarrages en même temps : le second attend la fin du premier, puis ne refait rien
    PERFORM pg_advisory_xact_lock(hashtextextended('bascule_saut_promotion', 0));
    SELECT max(b.timeline) INTO v_max FROM bascule_promotion b;

    IF v_max IS NULL THEN
        INSERT INTO bascule_promotion (timeline, saut, motif)
        VALUES (v_tl, false, 'Première note : timeline courante gardée sans saut (mise en service du suivi des promotions)');
        timeline_notee := v_tl; saut_fait := false; compteurs_sautes := 0;
        RETURN NEXT;
        RETURN;
    END IF;
    IF v_tl <= v_max THEN
        timeline_notee := v_tl; saut_fait := false; compteurs_sautes := 0;
        RETURN NEXT;
        RETURN;
    END IF;

    INSERT INTO bascule_promotion (timeline, saut, motif)
    VALUES (v_tl, true, format('Promotion : timeline %s après la timeline %s ; compteurs sautés (tickets +%s, factures +%s, avoirs +%s, commandes +%s, retours, reçus, règlements et bons de sortie +%s)',
                               v_tl, v_max, c_reserve_tickets, c_reserve_factures, c_reserve_avoirs, c_reserve_commandes, c_reserve_sequences))
    RETURNING id INTO v_promotion;

    -- Tickets « T- » : plage sautée notée (motif « bascule »), compteur avancé sous la garde du script 151, journal fiscal
    SELECT * INTO v_compteur FROM compteur_ticket WHERE id = 1 FOR UPDATE;
    IF FOUND THEN
        v_ancienne := v_compteur.dernier_numero;
        v_nouvelle := v_ancienne + c_reserve_tickets;
        INSERT INTO compteur_ticket_saut (du, au, motif) VALUES (v_ancienne + 1, v_nouvelle, 'bascule');
        PERFORM set_config('pharma.saut_ticket', v_nouvelle::text, true);
        UPDATE compteur_ticket SET dernier_numero = v_nouvelle WHERE id = 1;
        PERFORM set_config('pharma.saut_ticket', '', true);
        PERFORM bascule_noter_saut(v_promotion, 'ticket', v_compteur.prefixe, v_ancienne, v_nouvelle);
        INSERT INTO journal_vente (evenement, survenu_le, motif)
        VALUES ('saut_compteur', now(),
                format('Bascule du 2e serveur (timeline %s) : compteur des tickets sauté de %s%s à %s%s (réserve de %s n°)',
                       v_tl, v_compteur.prefixe, lpad(v_ancienne::text, GREATEST(6, char_length(v_ancienne::text)), '0'),
                       v_compteur.prefixe, lpad(v_nouvelle::text, GREATEST(6, char_length(v_nouvelle::text)), '0'), c_reserve_tickets));
        v_n := v_n + 1;
    END IF;

    -- Factures et avoirs : l'année en cours (créée si absente) et toute année déjà ouverte
    INSERT INTO facture_compteur (type, annee, dernier) VALUES ('facture', v_annee, 0), ('avoir', v_annee, 0) ON CONFLICT (type, annee) DO NOTHING;
    FOR r IN SELECT f.type, f.annee, f.dernier FROM facture_compteur f ORDER BY f.type, f.annee FOR UPDATE LOOP
        v_nouvelle := r.dernier + CASE WHEN r.type = 'avoir' THEN c_reserve_avoirs ELSE c_reserve_factures END;
        UPDATE facture_compteur SET dernier = v_nouvelle WHERE type = r.type AND annee = r.annee;
        PERFORM bascule_noter_saut(v_promotion, r.type, r.annee::text, r.dernier, v_nouvelle);
        v_n := v_n + 1;
    END LOOP;

    -- Bons de commande « C- » (séquence) : en dernier, un setval ne s'annule pas avec la transaction
    IF to_regclass('public.seq_numero_commande') IS NOT NULL THEN
        SELECT CASE WHEN s.is_called THEN s.last_value ELSE s.last_value - 1 END INTO v_ancienne FROM seq_numero_commande s;
        v_nouvelle := v_ancienne + c_reserve_commandes;
        PERFORM bascule_noter_saut(v_promotion, 'commande', 'C-', v_ancienne, v_nouvelle);
        PERFORM setval('seq_numero_commande', v_nouvelle, true);
        v_n := v_n + 1;
    END IF;

    -- Retours fournisseurs « R- », reçus d'encaissement « RC- », règlements fournisseurs « RG- », bons de sortie du tiroir « BS- » (séquences
    -- écrites par le serveur principal, décision du titulaire du 2026-11-29, script 187) ; en dernier : un setval ne s'annule pas avec la transaction
    FOR s IN SELECT * FROM (VALUES ('retour', 'R-', 'seq_numero_retour'), ('recu', 'RC-', 'seq_numero_recu'),
                                   ('reglement', 'RG-', 'seq_numero_reglement_fournisseur'), ('bon_sortie', 'BS-', 'seq_numero_bon_sortie')) AS t (compteur, prefixe, sequence)
    LOOP
        IF to_regclass('public.' || s.sequence) IS NOT NULL THEN
            EXECUTE format('SELECT CASE WHEN is_called THEN last_value ELSE last_value - 1 END FROM %I', s.sequence) INTO v_ancienne;
            v_nouvelle := v_ancienne + c_reserve_sequences;
            PERFORM bascule_noter_saut(v_promotion, s.compteur, s.prefixe, v_ancienne, v_nouvelle);
            PERFORM setval(('public.' || s.sequence)::regclass, v_nouvelle, true);
            v_n := v_n + 1;
        END IF;
    END LOOP;

    timeline_notee := v_tl; saut_fait := true; compteurs_sautes := v_n;
    RETURN NEXT;
END $$;
COMMENT ON FUNCTION bascule_saut_promotion(int) IS 'Saut des compteurs à la promotion du 2e serveur, une seule fois par timeline, avant toute écriture (scripts 164 et 187, décisions Q13 et du 2026-11-29).';

COMMENT ON FUNCTION bascule_saut_promotion(int) IS 'Saut des compteurs à la promotion du 2e serveur, une seule fois par timeline, avant toute écriture (scripts 164 et 187, décisions Q13 et du 2026-11-29).';

-- Version du script 189
CREATE OR REPLACE FUNCTION bascule_rapport_creer(p_decision bigint, p_connus integer, p_signalants integer, p_authentifies integer) RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE
    d            bascule_decision%ROWTYPE;
    v_panne      timestamptz;
    v_ecart      int;
    v_vente      record;
    v_timeline   int;
    v_sauts      jsonb;
    v_a_faire    jsonb;
    v_id         bigint;
BEGIN
    IF pg_is_in_recovery() THEN
        RAISE EXCEPTION 'Rapport de bascule refusé : la base est en lecture seule' USING ERRCODE = 'read_only_sql_transaction';
    END IF;
    SELECT * INTO d FROM bascule_decision WHERE id = p_decision;
    IF NOT FOUND OR EXISTS (SELECT 1 FROM bascule_rapport WHERE decision_id = p_decision) THEN
        RETURN NULL;
    END IF;

    -- Heure de la panne : le plus ancien constat parmi les postes (début de la perte du serveur 1) et les sondes (base ou API muette)
    SELECT min(x.t) INTO v_panne FROM (
        SELECT NULLIF(r ->> 'perteDepuisUtc', '')::timestamptz AS t FROM jsonb_array_elements(d.rapports) r
        UNION ALL SELECT NULLIF(d.sondes ->> 'baseMuetteDepuisUtc', '')::timestamptz
        UNION ALL SELECT NULLIF(d.sondes ->> 'apiMuetteDepuisUtc', '')::timestamptz
    ) x WHERE x.t IS NOT NULL;
    IF v_panne IS NOT NULL AND d.derniere_donnee_recue IS NOT NULL THEN
        v_ecart := GREATEST(0, floor(extract(epoch FROM (v_panne - d.derniere_donnee_recue)))::int);
    END IF;

    SELECT v.numero, v.date_vente INTO v_vente FROM vente v ORDER BY v.id DESC LIMIT 1;

    -- Sauts de cette promotion (écrits au démarrage par bascule_saut_promotion) : du 1er au dernier n° sauté, par compteur
    v_timeline := COALESCE(d.timeline_apres, (SELECT max(b.timeline) FROM bascule_promotion b WHERE b.saut));
    SELECT COALESCE(jsonb_agg(jsonb_build_object('compteur', s.compteur, 'detail', s.detail, 'du', s.ancienne + 1, 'au', s.nouvelle) ORDER BY s.id), '[]'::jsonb)
      INTO v_sauts
      FROM bascule_saut s JOIN bascule_promotion p ON p.id = s.promotion_id WHERE p.saut AND p.timeline = v_timeline;

    v_a_faire := jsonb_build_array(
        'Ne pas redémarrer l''ancien serveur 1 tant que la procédure de retour (F4) n''est pas faite : l''isoler (arrêter ses services ou débrancher son câble).',
        'Remettre en état l''ancien serveur 1, puis le remettre en 2e serveur (copie) par la procédure de retour F4.',
        'Vérifier la caisse du jour : ventes enregistrées depuis la promotion, ventes interrompues par la panne et renvoyées par les postes (une seule fois chacune), écart à la clôture.')
        || CASE WHEN d.cas = 'promotion'
                THEN jsonb_build_array('Le serveur 1 ne répondait plus : ce qu''il a pu écrire après la dernière donnée reçue n''est pas dans ce serveur, à reprendre (ventes, réceptions, saisies de la période de la panne).')
                ELSE jsonb_build_array('Le serveur 1 a été mis hors jeu à la demande du 2e serveur : l''écart « retrait » reste gardé ; ne le lever qu''après la procédure F4.') END
        || jsonb_build_array(
            'Faire les étapes restantes de la bascule manuelle F3 : dernière copie de la GED si l''ancien serveur est joignable, arrêt de la copie de la GED sur ce serveur, contrôle de l''écran « 2e serveur ».',
            'Reposer les réglages de réplication synchrone sur ce nouveau principal (ils ne suivent pas la réplication).',
            'Synchronisation avec le serveur central : vérifier l''état, nouvelle époque si demandée.',
            'Mon offre : vérifier que ce serveur est déclaré dans le code de l''offre (sinon délai de grâce de 15 jours).');

    INSERT INTO bascule_rapport (decision_id, cas, panne_le, promu_le, timeline_avant, timeline_apres, postes_connus, postes_signalants, signalements_authentifies,
                                 derniere_donnee_recue, ecart_secondes, derniere_vente_numero, derniere_vente_le, sauts, a_faire)
    VALUES (d.id, d.cas, v_panne, d.decidee_le, d.timeline_avant, d.timeline_apres, GREATEST(p_connus, 0), GREATEST(p_signalants, 0), GREATEST(p_authentifies, 0),
            d.derniere_donnee_recue, v_ecart, v_vente.numero, v_vente.date_vente, v_sauts, v_a_faire)
    RETURNING id INTO v_id;
    RETURN v_id;
END $$;

COMMENT ON FUNCTION bascule_rapport_creer(bigint, integer, integer, integer) IS 'Construit et inscrit le rapport de bascule d''une décision (un seul par décision), après le saut des compteurs (script 189).';
