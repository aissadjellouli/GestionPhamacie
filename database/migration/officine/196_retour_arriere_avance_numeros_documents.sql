-- =====================================================================
-- 196 -- Base revenue en arrière (restauration d'une sauvegarde) : n° des documents avancés au-delà de ceux du serveur central
--   (revue de code du 2026-11-30, n° 38 ; décision du titulaire du 2026-11-30 : plus grand n° connu du central + 1, jamais de n° réémis)
--   Jusqu'ici, seules les séquences des identifiants (script 149) et le compteur des tickets (script 151) étaient avancés à la détection
--   d'un retour en arrière : les factures, avoirs, bons de commande C-, retours R-, reçus RC-, règlements RG- et bons de sortie BS- déjà
--   émis et envoyés au central pouvaient être redonnés à d'autres documents.
--   * sync_avancer_numeros(maximums) : maximums lus au central (script central 072, route /api/v1/maximums, entrées réservées) :
--       « #facture-AAAA », « #avoir-AAAA » : plus grand n° de facture (d'avoir) de l'année AAAA reçu par le central ;
--       « #commande », « #retour », « #recu », « #reglement », « #bon_sortie » : plus grand n° C-, R-, RC-, RG-, BS- reçu.
--     facture_compteur (par type et année, ligne créée si absente) et les séquences seq_numero_commande, seq_numero_retour,
--     seq_numero_recu, seq_numero_reglement_fournisseur, seq_numero_bon_sortie sont avancés AU MAXIMUM du central (le n° suivant est
--     maximum + 1) ; jamais en arrière ; entrée inconnue ou valeur invalide : ignorée. Chaque avance est inscrite au journal des actions
--     (« saut_compteur_restauration », ancienne et nouvelle valeur). Rend une ligne par compteur examiné.
--   Appelée par l'API avec l'avance des séquences et du compteur des tickets (EnvoiLots), à chaque passage tant que l'avance n'est pas faite.
--   Aucune donnée existante modifiée à l'exécution du script.
--   Retour arrière : database/migration/officine/retour/196_retour_arriere_avance_numeros_documents_retour.sql.
-- Idempotent et rejouable sur une base plus récente. A exécuter après 195_bascule_saut_codes_internes_instance.sql.
-- Ordre de mise en production : APRÈS le script central 072 (sans lui, les entrées sont absentes : rien n'est avancé).
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

CREATE OR REPLACE FUNCTION sync_avancer_numeros(p_maximums jsonb)
RETURNS TABLE (compteur text, detail text, avant bigint, apres bigint)
LANGUAGE plpgsql AS $$
#variable_conflict use_column
DECLARE
    r          record;
    m          text[];
    v_max      bigint;
    v_actuel   bigint;
    v_dernier  bigint;
    v_appele   boolean;
    v_seq      text;
    v_table    text;
BEGIN
    IF pg_is_in_recovery() THEN
        RAISE EXCEPTION 'Synchronisation : avance des n° impossible sur une base en lecture seule';
    END IF;
    IF p_maximums IS NULL OR jsonb_typeof(p_maximums) <> 'object' THEN
        RAISE EXCEPTION 'Synchronisation : maximums attendus sous la forme { entrée : n° }';
    END IF;
    PERFORM set_config('lock_timeout', '5s', true);
    FOR r IN SELECT e.key AS k, e.value AS v FROM jsonb_each(p_maximums) e ORDER BY e.key LOOP
        CONTINUE WHEN jsonb_typeof(r.v) <> 'number' OR (r.v #>> '{}') !~ '^[0-9]{1,18}$';
        v_max := (r.v #>> '{}')::bigint;
        CONTINUE WHEN v_max < 1;
        -- Factures et avoirs : compteur annuel (« #facture-2026 »)
        m := regexp_match(r.k, '^#(facture|avoir)-([0-9]{4})$');
        IF m IS NOT NULL THEN
            CONTINUE WHEN v_max > 2147483647;
            INSERT INTO facture_compteur (type, annee, dernier) VALUES (m[1], m[2]::int, 0) ON CONFLICT (type, annee) DO NOTHING;
            SELECT f.dernier INTO v_actuel FROM facture_compteur f WHERE f.type = m[1] AND f.annee = m[2]::int FOR UPDATE;
            compteur := m[1]; detail := m[2]; avant := v_actuel; apres := greatest(v_actuel, v_max);
            IF v_max > v_actuel THEN
                UPDATE facture_compteur f SET dernier = v_max WHERE f.type = m[1] AND f.annee = m[2]::int;
                INSERT INTO journal_audit (utilisateur_id, action, table_cible, details)
                VALUES (NULL, 'saut_compteur_restauration', 'facture_compteur',
                        jsonb_build_object('motif', 'restauration', 'compteur', m[1], 'detail', m[2], 'ancienne_valeur', v_actuel, 'nouvelle_valeur', v_max));
            END IF;
            RETURN NEXT;
            CONTINUE;
        END IF;
        -- Séquences des n° C-, R-, RC-, RG-, BS- (table porteuse verrouillée : aucune insertion ne s'intercale entre la lecture et setval)
        SELECT x.s, x.t INTO v_seq, v_table FROM (VALUES ('#commande', 'seq_numero_commande', 'commande_fournisseur'),
                                                         ('#retour', 'seq_numero_retour', 'retour_fournisseur'),
                                                         ('#recu', 'seq_numero_recu', 'paiement'),
                                                         ('#reglement', 'seq_numero_reglement_fournisseur', 'reglement_fournisseur'),
                                                         ('#bon_sortie', 'seq_numero_bon_sortie', 'mouvement_tiroir')) AS x (k, s, t)
        WHERE x.k = r.k;
        CONTINUE WHEN v_seq IS NULL OR to_regclass('public.' || v_seq) IS NULL;
        IF to_regclass('public.' || v_table) IS NOT NULL THEN
            EXECUTE format('LOCK TABLE public.%I IN SHARE ROW EXCLUSIVE MODE', v_table);
        END IF;
        EXECUTE format('SELECT last_value, is_called FROM public.%I', v_seq) INTO v_dernier, v_appele;
        v_actuel := CASE WHEN v_appele THEN v_dernier ELSE v_dernier - 1 END;
        compteur := substr(r.k, 2); detail := NULL; avant := v_actuel; apres := greatest(v_actuel, v_max);
        IF v_max > v_actuel THEN
            PERFORM setval(('public.' || v_seq)::regclass, v_max, true);
            INSERT INTO journal_audit (utilisateur_id, action, table_cible, details)
            VALUES (NULL, 'saut_compteur_restauration', v_seq,
                    jsonb_build_object('motif', 'restauration', 'compteur', substr(r.k, 2), 'ancienne_valeur', v_actuel, 'nouvelle_valeur', v_max));
        END IF;
        RETURN NEXT;
        v_seq := NULL; v_table := NULL;
    END LOOP;
END $$;
COMMENT ON FUNCTION sync_avancer_numeros(jsonb) IS 'Après un retour en arrière : facture_compteur et séquences des n° C-, R-, RC-, RG-, BS- avancés au plus grand n° reçu par le serveur central (n° suivant = maximum + 1), jamais en arrière, journalisés (script 196, revue n° 38).';
