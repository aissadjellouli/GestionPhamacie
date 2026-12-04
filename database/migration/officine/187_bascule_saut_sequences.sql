-- =====================================================================
-- 187 -- Bascule du 2e serveur : saut des numéros R-, RC-, RG-, BS- à la promotion (décision du titulaire, 2026-11-29)
--   Les préfixes R- (retours fournisseurs), RC- (reçus d'encaissement de dette), RG- (règlements fournisseurs) et BS- (bons de sortie du tiroir)
--   viennent de séquences de la base (seq_numero_retour, seq_numero_recu, seq_numero_reglement_fournisseur, seq_numero_bon_sortie) écrites par
--   le serveur principal : comme les tickets, les factures, les avoirs et les bons de commande (script 164), ils SAUTENT de 1 000 à la promotion,
--   pour qu'aucun n° n'existe sur l'ancien et le nouveau principal.
--   * bascule_saut.compteur admet 'retour', 'recu', 'reglement', 'bon_sortie' (contrainte gardée, rejouable) ;
--   * bascule_saut_promotion() est remplacée : mêmes règles qu'au script 164, plus les quatre séquences (réserve de 1 000), sans effet sur une
--     séquence absente. Une seule fois par timeline, comme avant. Aucune donnée existante modifiée à l'exécution du script.
--   Retour arrière : database/migration/officine/retour/187_bascule_saut_sequences_retour.sql (refusé après un saut de ces séquences).
-- Idempotent et rejouable sur une base plus récente. A exécuter après 164_bascule_saut_compteurs_promotion.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $garde$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_bascule_saut_compteur'
                   AND conrelid = 'bascule_saut'::regclass AND pg_get_constraintdef(oid) LIKE '%bon_sortie%') THEN
        ALTER TABLE bascule_saut DROP CONSTRAINT IF EXISTS ck_bascule_saut_compteur;
        ALTER TABLE bascule_saut ADD CONSTRAINT ck_bascule_saut_compteur
            CHECK (compteur IN ('ticket', 'facture', 'avoir', 'commande', 'retour', 'recu', 'reglement', 'bon_sortie'));
    END IF;
END $garde$;

-- Saut des compteurs à la promotion : une seule fois par timeline (ligne unique dans bascule_promotion), avant toute écriture.
--   * base en lecture seule : refusée (le 2e serveur n'est pas promu) ;
--   * aucune ligne notée : première mise en service du suivi, la timeline est notée SANS saut ;
--   * timeline plus haute que la dernière notée : saut (tickets +100 000 ; factures, avoirs, commandes +1 000), une transaction ;
--   * sinon : rien. p_timeline sert aux tests ; l'API ne le passe pas (timeline lue dans la base).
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
