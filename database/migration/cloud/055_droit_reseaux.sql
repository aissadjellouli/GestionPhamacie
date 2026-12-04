-- =====================================================================
-- 055 -- Droit « reseaux » (Réseaux d'officines) d'un compte distant sur une officine (décision du titulaire du 2026-11-29,
--   « droit réseau ») : les écrans des réseaux (RS3a 047 : réseaux par défaut et charte ; RS3b 049 : entraide ; RS3c 053 : votes,
--   signalements, plaintes) exigeaient le droit « ordres » (« Ordres à distance » sur le poste), incompréhensible pour le titulaire.
--   * Contrainte ck_compte_officine_droits élargie à 'reseaux' (garde de rejeu : marqueur 'reseaux' dans la définition).
--   * Transition, UNE SEULE FOIS (au premier passage, quand la contrainte est élargie) : chaque compte qui a « ordres » sur une
--     officine reçoit aussi « reseaux » (rien n'est retiré à personne) ; chaque ajout est noté au journal de sécurité de l'officine.
--   * cloud_poste_compte_droits (034) redéfinie : accepte 'reseaux' (accordé, comme les autres droits, SEULEMENT depuis le poste).
--   * Les fonctions des écrans du titulaire des réseaux (liste fermée ci-dessous, 22 fonctions) ouvrent l'officine avec 'reseaux' au
--     lieu de 'ordres'. Méthode : réécriture contrôlée de leur définition COURANTE (pg_get_functiondef), seul l'argument du droit de
--     cloud_ecran_ouvrir_titulaire changé, puis contrôle (aucune ne doit plus ouvrir avec 'ordres', chacune doit ouvrir avec 'reseaux').
--     Pourquoi : recopier 22 fonctions (plus de 1 000 lignes) dédoublerait leur code et le figerait ici ; la réécriture s'applique
--     toujours à la dernière définition (047, 049 puis 053), même si un script ultérieur les redéfinit, et elle est vérifiée.
--     Rejeu de la suite complète : 047/049/053 remettent 'ordres', 055 repasse et remet 'reseaux' : état final identique.
--   * Les référentiels (051 : écarts, proposition de mise à jour) gardent « ordres » : ils créent des ordres vers l'officine.
--   Prérequis : 053 et 054. Idempotent. À passer après 054.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_ecran_titulaire_reseau_votes(text,uuid)') IS NULL OR to_regclass('public.ref_wilaya') IS NULL
       OR to_regprocedure('public.cloud_poste_compte_droits(text,text,text[])') IS NULL THEN
        RAISE EXCEPTION 'Script central 055 : passer d''abord les scripts 001 à 054. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Droit « reseaux » permis ; transition une seule fois ----
DO $droit$
DECLARE r record;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND conrelid = 'compte_officine'::regclass
                   AND pg_get_constraintdef(oid) LIKE '%''reseaux''%') THEN
        ALTER TABLE compte_officine DROP CONSTRAINT IF EXISTS ck_compte_officine_droits;
        ALTER TABLE compte_officine ADD CONSTRAINT ck_compte_officine_droits
            CHECK (cardinality(droits) >= 1 AND droits <@ ARRAY['consulter', 'journal_acces', 'ordres', 'reseaux']::text[]);
        -- Transition : « ordres » donnait accès aux réseaux ; le compte garde cet accès
        FOR r IN UPDATE compte_officine x SET droits = array_append(x.droits, 'reseaux')
                 WHERE 'ordres' = ANY (x.droits) AND NOT 'reseaux' = ANY (x.droits)
                 RETURNING x.compte_id, x.officine_id LOOP
            INSERT INTO journal_securite (officine_id, certificat_empreinte, evenement, detail)
            VALUES (r.officine_id, NULL, 'droits_compte_distant',
                    'script central 055 : droit « reseaux » ajouté au compte n° ' || left(r.compte_id::text, 8) || ' (il avait « ordres »)');
        END LOOP;
    END IF;
END $droit$;

-- ---- 2. Droits décidés au poste : 'reseaux' accepté (034 redéfinie) ----
CREATE OR REPLACE FUNCTION cloud_poste_compte_droits(p_certificat text, p_identifiant text, p_droits text[])
RETURNS TABLE (statut text, ordres_annules int)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_poste_officine(p_certificat); v_ident text := lower(btrim(coalesce(p_identifiant, ''))); c compte_distant;
        v_droits text[]; v_avant text[]; n int := 0;
BEGIN
    SELECT coalesce(array_agg(DISTINCT d ORDER BY d), '{}') INTO v_droits FROM unnest(coalesce(p_droits, '{}')) d;
    IF cardinality(v_droits) = 0 OR NOT v_droits <@ ARRAY['consulter', 'journal_acces', 'ordres', 'reseaux']::text[] THEN
        PERFORM cloud_ecran_journaliser(NULL, NULL, v_off, 'droits_compte_poste', 'refus', 'poste:droits');
        RETURN QUERY SELECT 'droits_invalides'::text, 0; RETURN;
    END IF;
    IF v_ident ~ '^[a-z0-9][a-z0-9._-]{2,59}$' THEN
        SELECT * INTO c FROM compte_distant x WHERE x.identifiant = v_ident;
    END IF;
    SELECT x.droits INTO v_avant FROM compte_officine x WHERE x.compte_id = c.id AND x.officine_id = v_off AND x.retire_le IS NULL FOR UPDATE;
    IF c.id IS NULL OR v_avant IS NULL THEN
        PERFORM cloud_ecran_journaliser(NULL, NULL, v_off, 'droits_compte_poste', 'refus', 'poste');
        RETURN QUERY SELECT 'inconnu'::text, 0; RETURN;
    END IF;
    UPDATE compte_officine x SET droits = v_droits WHERE x.compte_id = c.id AND x.officine_id = v_off;
    IF 'ordres' = ANY (v_avant) AND NOT 'ordres' = ANY (v_droits) THEN n := cloud_ordres_compte_annuler(v_off, c.id); END IF;
    PERFORM cloud_ecran_journaliser(c.id, NULL, v_off, 'droits_compte_poste', 'ok', 'poste:' || array_to_string(v_droits, '.'));
    INSERT INTO journal_securite (officine_id, certificat_empreinte, evenement, detail)
    VALUES (v_off, p_certificat, 'droits_compte_distant',
            left('poste de l''officine : droits du compte n° ' || left(c.id::text, 8) || ' : ' || array_to_string(v_avant, ', ') || ' → '
                 || array_to_string(v_droits, ', ') || CASE WHEN n > 0 THEN ' ; ' || n || ' ordre(s) ouvert(s) annulé(s)' ELSE '' END, 500));
    RETURN QUERY SELECT 'ok'::text, n;
END $$;
REVOKE ALL ON FUNCTION cloud_poste_compte_droits(text, text, text[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_compte_droits(text, text, text[]) TO pharma_cloud_api;

-- ---- 3. Écrans des réseaux : ouverture avec 'reseaux' (réécriture contrôlée de la définition courante) ----
DO $reseaux$
DECLARE
    v_noms text[] := ARRAY[
        -- 047 (RS3a) : réseaux par défaut et charte
        'cloud_ecran_titulaire_reseaux', 'cloud_ecran_titulaire_charte', 'cloud_ecran_titulaire_signer_charte',
        'cloud_ecran_titulaire_adherer_reseau', 'cloud_ecran_titulaire_quitter_reseau',
        -- 049 (RS3b) : réseaux d'entraide
        'cloud_ecran_titulaire_entraide_reseaux',
        'cloud_ecran_titulaire_entraide_demandes', 'cloud_ecran_titulaire_entraide_liste', 'cloud_ecran_titulaire_entraide_creer',
        'cloud_ecran_titulaire_entraide_demander', 'cloud_ecran_titulaire_entraide_rejoindre', 'cloud_ecran_titulaire_entraide_repondre',
        'cloud_ecran_titulaire_entraide_inviter', 'cloud_ecran_titulaire_entraide_quitter',
        -- 053 (RS3c) : votes, signalements, plaintes
        'cloud_ecran_titulaire_reseau_membres', 'cloud_ecran_titulaire_reseau_votes',
        'cloud_ecran_titulaire_reseau_proposer_vote', 'cloud_ecran_titulaire_reseau_voter', 'cloud_ecran_titulaire_reseau_repondre_vote',
        'cloud_ecran_titulaire_reseau_signalements', 'cloud_ecran_titulaire_reseau_plaintes', 'cloud_ecran_titulaire_reseau_porter_plainte'];
    f record; v_def text; v_nouvelle text; n_vus int := 0; v_ko text;
BEGIN
    FOR f IN SELECT p.oid, p.proname FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (v_noms) LOOP
        n_vus := n_vus + 1;
        v_def := pg_get_functiondef(f.oid);
        v_nouvelle := regexp_replace(v_def, '(cloud_ecran_ouvrir_titulaire\([^;]*?)''ordres''', '\1''reseaux''', 'g');
        IF v_nouvelle <> v_def THEN
            EXECUTE v_nouvelle;   -- CREATE OR REPLACE : droits d'exécution et propriétaire gardés
        END IF;
    END LOOP;
    IF n_vus <> cardinality(v_noms) THEN
        RAISE EXCEPTION 'Script central 055 : % fonction(s) des réseaux trouvée(s) au lieu de %.', n_vus, cardinality(v_noms);
    END IF;
    -- Contrôle : aucune n'ouvre plus avec 'ordres', toutes ouvrent avec 'reseaux'
    SELECT string_agg(p.proname, ', ') INTO v_ko FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname = ANY (v_noms)
        AND (p.prosrc ~ 'cloud_ecran_ouvrir_titulaire\([^;]*?''ordres''' OR p.prosrc !~ 'cloud_ecran_ouvrir_titulaire\([^;]*?''reseaux''');
    IF v_ko IS NOT NULL THEN
        RAISE EXCEPTION 'Script central 055 : fonction(s) des réseaux qui n''ouvrent pas l''officine avec le droit « reseaux » : %', v_ko;
    END IF;
END $reseaux$;
