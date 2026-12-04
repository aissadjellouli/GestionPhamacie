-- =====================================================================
-- 195 -- Bascule du 2e serveur : codes d'étiquettes internes sautés, et promotion reconnue par instance PostgreSQL
--   (revue de code du 2026-11-30, n° 36 et 37)
--   1. n° 36 : la séquence seq_code_interne (codes EAN-13 « 20… » des étiquettes des boîtes et des lots) SAUTE aussi à la promotion,
--      réserve de 10 000 : aucune étiquette ne peut désigner deux boîtes différentes sur l'ancien et le nouveau principal.
--      * bascule_saut.compteur admet 'code_interne' (contrainte gardée, rejouable).
--   2. n° 37 : une promotion est identifiée par (identifiant de l'instance PostgreSQL, timeline) et non plus par la timeline seule :
--      après une restauration sur une nouvelle instance (PC de secours, PC serveur remplacé, montée de version par sauvegarde), la
--      timeline repart à 1 alors que bascule_promotion suit la base ; la promotion suivante ne sautait plus aucun compteur.
--      * bascule_promotion.systeme : identifiant de l'instance (pg_control_system().system_identifier, droit du script 163b) ;
--        vide si l'identifiant est illisible (sans 163b) ou pour les lignes notées avant ce script (instance inconnue) ;
--      * clé unique (systeme, timeline), vides comparés entre eux, au lieu de (timeline) ;
--      * bascule_systeme_courant() : identifiant de l'instance, NULL s'il est illisible (jamais d'erreur) ;
--      * bascule_saut_promotion(p_timeline, p_systeme) remplace bascule_saut_promotion(p_timeline) : la dernière timeline notée est
--        cherchée pour la MÊME instance seulement ; première note d'une instance : sans saut (comme la mise en service du suivi).
--        Mêmes réserves qu'aux scripts 164 et 187, plus seq_code_interne (+10 000). Les deux paramètres servent aux tests ; l'API
--        n'en passe aucun (lus dans la base) ;
--      * bascule_rapport_creer : sauts de la dernière promotion notée avec saut (une même timeline peut exister sur deux instances).
--   Aucune donnée existante modifiée à l'exécution du script (lignes déjà notées gardées, instance vide).
--   Retour arrière : database/migration/officine/retour/195_bascule_saut_codes_internes_instance_retour.sql (refusé après un saut des codes
--   internes ou une note d'instance : trace à conserver).
-- Idempotent et rejouable sur une base plus récente. A exécuter après 194_reprise_droits_schema_import.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

-- ---- 1. Compteur « code_interne » admis (contrainte à liste de valeurs, gardée) ----
DO $garde$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_bascule_saut_compteur'
                   AND conrelid = 'bascule_saut'::regclass AND pg_get_constraintdef(oid) LIKE '%code_interne%') THEN
        ALTER TABLE bascule_saut DROP CONSTRAINT IF EXISTS ck_bascule_saut_compteur;
        ALTER TABLE bascule_saut ADD CONSTRAINT ck_bascule_saut_compteur
            CHECK (compteur IN ('ticket', 'facture', 'avoir', 'commande', 'retour', 'recu', 'reglement', 'bon_sortie', 'code_interne'));
    END IF;
END $garde$;

-- ---- 2. Instance PostgreSQL de chaque promotion notée ----
ALTER TABLE bascule_promotion ADD COLUMN IF NOT EXISTS systeme bigint;
COMMENT ON COLUMN bascule_promotion.systeme IS 'Identifiant de l''instance PostgreSQL (pg_control_system().system_identifier) de la timeline notée ; vide : illisible (sans le script 163b) ou noté avant le script 195 (revue n° 37).';
DO $garde$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ux_bascule_promotion_systeme_timeline' AND conrelid = 'bascule_promotion'::regclass) THEN
        ALTER TABLE bascule_promotion DROP CONSTRAINT IF EXISTS ux_bascule_promotion_timeline;
        ALTER TABLE bascule_promotion ADD CONSTRAINT ux_bascule_promotion_systeme_timeline UNIQUE NULLS NOT DISTINCT (systeme, timeline);
    END IF;
END $garde$;
COMMENT ON TABLE bascule_promotion IS 'Une ligne par timeline de chaque instance PostgreSQL de la base : saut des compteurs fait à cette promotion (saut) ou première note sans saut ; clé unique (instance, timeline) = un seul saut par promotion ; ajout seul (scripts 164 et 195).';

-- Identifiant de l'instance : réservé au superutilisateur sans le droit du script 163b ; illisible, NULL (jamais d'erreur)
CREATE OR REPLACE FUNCTION bascule_systeme_courant() RETURNS bigint
LANGUAGE plpgsql VOLATILE AS $$
BEGIN
    RETURN (SELECT system_identifier FROM pg_control_system());
EXCEPTION WHEN insufficient_privilege THEN
    RETURN NULL;
END $$;
COMMENT ON FUNCTION bascule_systeme_courant() IS 'Identifiant de l''instance PostgreSQL (pg_control_system, droit du script 163b) ; NULL s''il est illisible (script 195).';

-- ---- 3. Saut des compteurs à la promotion (remplace la version à un paramètre des scripts 164 et 187) ----
--   * base en lecture seule : refusée (le 2e serveur n'est pas promu) ;
--   * aucune ligne notée pour cette instance : première note SANS saut (mise en service du suivi, ou base restaurée sur une instance neuve) ;
--   * timeline plus haute que la dernière notée pour cette instance : saut (tickets +100 000 ; factures, avoirs, commandes, retours,
--     reçus, règlements, bons de sortie +1 000 ; codes d'étiquettes internes +10 000), une transaction ;
--   * sinon : rien.
DROP FUNCTION IF EXISTS bascule_saut_promotion(int);
CREATE OR REPLACE FUNCTION bascule_saut_promotion(p_timeline int DEFAULT NULL, p_systeme bigint DEFAULT NULL)
RETURNS TABLE (timeline_notee int, saut_fait boolean, compteurs_sautes int)
LANGUAGE plpgsql AS $$
#variable_conflict use_column
DECLARE
    c_reserve_tickets   constant bigint := 100000;
    c_reserve_factures  constant bigint := 1000;
    c_reserve_avoirs    constant bigint := 1000;
    c_reserve_commandes constant bigint := 1000;
    c_reserve_sequences constant bigint := 1000;
    c_reserve_codes     constant bigint := 10000;
    v_tl        int;
    v_sys       bigint;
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
    v_sys := COALESCE(p_systeme, bascule_systeme_courant());
    -- Deux démarrages en même temps : le second attend la fin du premier, puis ne refait rien
    PERFORM pg_advisory_xact_lock(hashtextextended('bascule_saut_promotion', 0));
    -- Dernière timeline notée pour CETTE instance (revue n° 37) : une timeline d'une autre instance (base restaurée) ne compte pas
    SELECT max(b.timeline) INTO v_max FROM bascule_promotion b WHERE b.systeme IS NOT DISTINCT FROM v_sys;

    IF v_max IS NULL THEN
        INSERT INTO bascule_promotion (timeline, saut, motif, systeme)
        VALUES (v_tl, false, CASE WHEN EXISTS (SELECT 1 FROM bascule_promotion)
                                  THEN 'Première note de cette instance PostgreSQL (base restaurée ou instance remplacée) : timeline courante gardée sans saut'
                                  ELSE 'Première note : timeline courante gardée sans saut (mise en service du suivi des promotions)' END, v_sys);
        timeline_notee := v_tl; saut_fait := false; compteurs_sautes := 0;
        RETURN NEXT;
        RETURN;
    END IF;
    IF v_tl <= v_max THEN
        timeline_notee := v_tl; saut_fait := false; compteurs_sautes := 0;
        RETURN NEXT;
        RETURN;
    END IF;

    INSERT INTO bascule_promotion (timeline, saut, motif, systeme)
    VALUES (v_tl, true, format('Promotion : timeline %s après la timeline %s ; compteurs sautés (tickets +%s, factures +%s, avoirs +%s, commandes +%s, retours, reçus, règlements et bons de sortie +%s, codes d''étiquettes internes +%s)',
                               v_tl, v_max, c_reserve_tickets, c_reserve_factures, c_reserve_avoirs, c_reserve_commandes, c_reserve_sequences, c_reserve_codes), v_sys)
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

    -- Séquences (en dernier : un setval ne s'annule pas avec la transaction) : bons de commande « C- » (script 164), retours « R- »,
    -- reçus « RC- », règlements « RG- », bons de sortie « BS- » (script 187), codes d'étiquettes internes « 20… » (script 195, +10 000)
    FOR s IN SELECT * FROM (VALUES ('commande', 'C-', 'seq_numero_commande', c_reserve_commandes),
                                   ('retour', 'R-', 'seq_numero_retour', c_reserve_sequences),
                                   ('recu', 'RC-', 'seq_numero_recu', c_reserve_sequences),
                                   ('reglement', 'RG-', 'seq_numero_reglement_fournisseur', c_reserve_sequences),
                                   ('bon_sortie', 'BS-', 'seq_numero_bon_sortie', c_reserve_sequences),
                                   ('code_interne', '20', 'seq_code_interne', c_reserve_codes)) AS t (compteur, prefixe, sequence, reserve)
    LOOP
        IF to_regclass('public.' || s.sequence) IS NOT NULL THEN
            EXECUTE format('SELECT CASE WHEN is_called THEN last_value ELSE last_value - 1 END FROM %I', s.sequence) INTO v_ancienne;
            v_nouvelle := v_ancienne + s.reserve;
            PERFORM bascule_noter_saut(v_promotion, s.compteur, s.prefixe, v_ancienne, v_nouvelle);
            PERFORM setval(('public.' || s.sequence)::regclass, v_nouvelle, true);
            v_n := v_n + 1;
        END IF;
    END LOOP;

    timeline_notee := v_tl; saut_fait := true; compteurs_sautes := v_n;
    RETURN NEXT;
END $$;
COMMENT ON FUNCTION bascule_saut_promotion(int, bigint) IS 'Saut des compteurs à la promotion du 2e serveur, une seule fois par timeline d''une même instance PostgreSQL, avant toute écriture (scripts 164, 187 et 195).';

-- ---- 4. Rapport de bascule : sauts de la dernière promotion notée avec saut (une même timeline peut exister sur deux instances) ----
CREATE OR REPLACE FUNCTION bascule_rapport_creer(p_decision bigint, p_connus integer, p_signalants integer, p_authentifies integer) RETURNS bigint
LANGUAGE plpgsql AS $$
DECLARE
    d            bascule_decision%ROWTYPE;
    v_panne      timestamptz;
    v_ecart      int;
    v_vente      record;
    v_timeline   int;
    v_promotion  bigint;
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

    -- Sauts de cette promotion (écrits au démarrage par bascule_saut_promotion) : du 1er au dernier n° sauté, par compteur ; la plus
    -- récente promotion notée avec saut pour cette timeline (script 195 : une même timeline peut exister sur deux instances)
    v_timeline := COALESCE(d.timeline_apres, (SELECT b.timeline FROM bascule_promotion b WHERE b.saut ORDER BY b.id DESC LIMIT 1));
    SELECT max(b.id) INTO v_promotion FROM bascule_promotion b WHERE b.saut AND b.timeline = v_timeline;
    SELECT COALESCE(jsonb_agg(jsonb_build_object('compteur', s.compteur, 'detail', s.detail, 'du', s.ancienne + 1, 'au', s.nouvelle) ORDER BY s.id), '[]'::jsonb)
      INTO v_sauts
      FROM bascule_saut s WHERE s.promotion_id = v_promotion;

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
COMMENT ON FUNCTION bascule_rapport_creer(bigint, integer, integer, integer) IS 'Construit et inscrit le rapport de bascule d''une décision (un seul par décision), après le saut des compteurs (scripts 189 et 195).';
