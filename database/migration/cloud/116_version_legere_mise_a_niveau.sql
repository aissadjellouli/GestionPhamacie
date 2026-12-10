-- =====================================================================
-- 116 — Version légère, lot MN1 : mise à niveau d'une officine légère vers la version équipée, SUR PLACE (même officine au central)
-- (« go MN1 » du titulaire, 2026-12-10 ; étude : docs/version-legere-etude.md § 9 bis)
--
-- Décisions du 2026-12-10 : l'officine GARDE réseaux et adhésions, échanges et soldes, fiche publique, avis (tout est rattaché à officine(id) :
-- rien n'est copié) ; M1 déclenchement par l'ÉDITEUR seul ; M2 services légers OUVERTS pendant la préparation ; M3 préparation valable
-- 30 jours (passé ce délai, l'officine reste simplement légère : aucun traitement différé).
--   * « Préparer » (éditeur, code « legere », motif) : officine légère ACTIVE seulement ; fenêtre de 30 jours ; un code d'activation de mise
--     à niveau (24 h, serveur principal, empreinte seule) est émis pour CETTE officine ; rejouer « Préparer » pendant la fenêtre émet un
--     nouveau code sans prolonger la fenêtre.
--   * « Annuler la préparation » (éditeur, code « legere », motif) : fenêtre close, codes non utilisés expirés.
--   * Le type ne change QUE dans cloud_activer (activation par le poste installé avec ce code) : même identifiant exigé (jamais de renommage
--     d'une officine légère), officine légère active, fenêtre ouverte ; dans la MÊME transaction : certificat, type « equipee »,
--     interrupteurs légers fermés, demande de démonstration ouverte close, journal de sécurité. Parade à la menace S13.
--   * Garde-fous : le verrou de type (110) n'admet que legere → equipee pendant cette activation ; un code d'activation pour une officine
--     légère n'est admis que posé par « Préparer » (serveur principal, fenêtre ouverte ; jamais par l'écran générique « nouveau code ») ; certificat et code de rattachement restent refusés tant que l'officine est légère.
-- Idempotent. Retour arrière : retour/116_version_legere_mise_a_niveau_retour.sql. Prérequis : 001 à 115.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.legere_passage_demande') IS NULL OR to_regprocedure('public.cloud_legere_garde_poste()') IS NULL THEN
        RAISE EXCEPTION 'Scripts 110 à 115 exigés avant 116. Rien n''a été modifié.';
    END IF;
END $prerequis$;

ALTER TABLE officine_legere ADD COLUMN IF NOT EXISTS mise_a_niveau_le timestamptz;
ALTER TABLE officine_legere ADD COLUMN IF NOT EXISTS mise_a_niveau_jusqu_au timestamptz;
ALTER TABLE officine_legere ADD COLUMN IF NOT EXISTS mise_a_niveau_par uuid REFERENCES compte_distant (id);
ALTER TABLE officine_legere ADD COLUMN IF NOT EXISTS passee_equipee_le timestamptz;
COMMENT ON COLUMN officine_legere.mise_a_niveau_jusqu_au IS 'Script 116 : fin de la préparation du passage à la version équipée (30 jours) ; null ou passée = aucune préparation en cours.';
COMMENT ON COLUMN officine_legere.passee_equipee_le IS 'Script 116 : date de l''activation qui a fait passer l''officine à la version équipée (la fiche légère reste pour l''historique).';

-- Préparation en cours (interne)
CREATE OR REPLACE FUNCTION cloud_legere_mise_a_niveau_ouverte(p_officine uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM officine o JOIN officine_legere l ON l.officine_id = o.id
                   WHERE o.id = p_officine AND o.type = 'legere' AND o.resiliee_le IS NULL AND l.etat = 'active'
                     AND l.mise_a_niveau_jusqu_au > now())
$$;

-- ---- Garde-fous redéfinis ----
-- Type : seul legere → equipee, pendant l'activation de mise à niveau (marque posée par cloud_activer dans la transaction) ET fenêtre ouverte
CREATE OR REPLACE FUNCTION cloud_legere_garde_type() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF NEW.type IS DISTINCT FROM OLD.type THEN
        IF OLD.type = 'legere' AND NEW.type = 'equipee' AND NEW.id = OLD.id
           AND coalesce(current_setting('tracodex.mise_a_niveau', true), '') = OLD.id::text
           AND cloud_legere_mise_a_niveau_ouverte(OLD.id) THEN
            RETURN NEW;
        END IF;
        RAISE EXCEPTION 'type d''officine figé (%) : seule l''activation d''une mise à niveau préparée par l''éditeur le change', OLD.type USING ERRCODE = '42501';
    END IF;
    RETURN NEW;
END $$;

-- Code d'activation pour une officine légère : seulement celui que pose la préparation de l'éditeur (marque de transaction, serveur principal,
-- fenêtre ouverte) ; jamais par l'écran générique « nouveau code » ; certificat et rattachement : jamais tant qu'elle est légère
CREATE OR REPLACE FUNCTION cloud_legere_garde_poste() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM officine o WHERE o.id = NEW.officine_id AND o.type = 'legere') THEN
        IF TG_TABLE_NAME = 'code_activation' THEN   -- conditions séparées : « serveur » n'existe que dans code_activation
            IF NEW.serveur = 'principal' AND coalesce(current_setting('tracodex.mise_a_niveau_code', true), '') = NEW.officine_id::text
               AND cloud_legere_mise_a_niveau_ouverte(NEW.officine_id) THEN
                RETURN NEW;
            END IF;
        END IF;
        RAISE EXCEPTION 'officine_legere : % refusé pour une officine de la version légère', TG_TABLE_NAME USING ERRCODE = '42501';
    END IF;
    RETURN NEW;
END $$;

-- ---- Activation (script 001, redéfinie) : comportement inchangé pour une officine équipée ; mise à niveau sur place pour une légère ----
CREATE OR REPLACE FUNCTION cloud_activer(p_empreinte_code text, p_officine uuid, p_certificat text, p_numero_serie text, p_echeance timestamptz)
RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE c code_activation; v_legere boolean;
BEGIN
    SELECT * INTO c FROM code_activation WHERE empreinte_code = p_empreinte_code FOR UPDATE;
    IF NOT FOUND OR c.utilise_le IS NOT NULL OR c.expire_le <= now()
       OR EXISTS (SELECT 1 FROM officine o WHERE o.id = c.officine_id AND o.resiliee_le IS NOT NULL) THEN
        RETURN false;
    END IF;
    SELECT o.type = 'legere' INTO v_legere FROM officine o WHERE o.id = c.officine_id FOR UPDATE;
    IF v_legere THEN
        -- Ordre des verrous commun avec « préparer » et « annuler » : codes, puis officine, puis fiche légère (lue verrouillée, donc à jour)
        PERFORM 1 FROM officine_legere x WHERE x.officine_id = c.officine_id FOR UPDATE;
        -- Mise à niveau : jamais de renommage (les données de l'officine y sont rattachées), préparation en cours exigée
        IF c.officine_id <> p_officine OR NOT cloud_legere_mise_a_niveau_ouverte(c.officine_id) THEN
            INSERT INTO journal_securite (officine_id, evenement, detail)
            VALUES (c.officine_id, 'legere_mise_a_niveau_refusee',
                    CASE WHEN c.officine_id <> p_officine THEN 'activation refusée : la base de l''officine n''a pas l''identifiant du central'
                         ELSE 'activation refusée : aucune préparation en cours (annulée, échue ou officine non active)' END);
            RETURN false;
        END IF;
        PERFORM set_config('tracodex.mise_a_niveau', c.officine_id::text, true);
        UPDATE officine SET type = 'equipee' WHERE id = c.officine_id;
        PERFORM set_config('tracodex.mise_a_niveau', '', true);
        UPDATE officine_legere SET passee_equipee_le = now(), mise_a_niveau_jusqu_au = NULL WHERE officine_id = c.officine_id;
        UPDATE legere_service_officine SET ouvert = false WHERE officine_id = c.officine_id AND ouvert;
        UPDATE legere_passage_demande SET etat = 'traitee', traitee_le = now(), motif = 'passage à la version équipée'
            WHERE officine_id = c.officine_id AND etat = 'ouverte';
        INSERT INTO journal_securite (officine_id, evenement, detail)
        VALUES (c.officine_id, 'legere_passee_equipee', 'officine de la version légère passée à la version équipée (même officine : réseaux, échanges, fiche et avis gardés)');
    ELSIF c.officine_id <> p_officine THEN
        IF EXISTS (SELECT 1 FROM certificat x WHERE x.officine_id = c.officine_id) OR EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine) THEN
            RETURN false;
        END IF;
        UPDATE officine SET id = p_officine WHERE id = c.officine_id;
    END IF;
    INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance)
    VALUES (p_certificat, p_officine, c.serveur, p_numero_serie, p_echeance);
    UPDATE code_activation SET utilise_le = now(), certificat_empreinte = p_certificat WHERE empreinte_code = p_empreinte_code;
    INSERT INTO journal_securite (officine_id, certificat_empreinte, evenement, detail)
    VALUES (p_officine, p_certificat, 'activation', 'serveur ' || c.serveur);
    RETURN true;
END $$;

-- ---- Écrans de l'éditeur ----
-- État de la mise à niveau d'une officine légère (aucune ligne si ce n'est pas une officine légère ou équipée depuis une légère).
CREATE OR REPLACE FUNCTION cloud_ecran_legere_mise_a_niveau(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (etat text, prepare_le timestamptz, jusqu_au timestamptz, prepare_par text, codes_en_attente bigint, passee_equipee_le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT CASE WHEN l.passee_equipee_le IS NOT NULL THEN 'faite' WHEN l.mise_a_niveau_jusqu_au > now() THEN 'en_cours'
                WHEN l.mise_a_niveau_le IS NOT NULL THEN 'echue_ou_annulee' ELSE 'aucune' END,
           l.mise_a_niveau_le, l.mise_a_niveau_jusqu_au, c.identifiant,
           (SELECT count(*) FROM code_activation k WHERE k.officine_id = l.officine_id AND k.utilise_le IS NULL AND k.expire_le > now()),
           l.passee_equipee_le
    FROM officine_legere l LEFT JOIN compte_distant c ON c.id = l.mise_a_niveau_par
    WHERE l.officine_id = p_officine;
END $$;

-- Préparer (ou réémettre un code pendant la fenêtre). Statuts : ok, inconnue, pas_active (suspendue, résiliée, déjà équipée), motif,
-- puis ceux du code. Rend aussi la fin de la fenêtre et l'expiration du code d'activation.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_mise_a_niveau_preparer(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid, p_motif text,
    p_empreinte_activation text)
RETURNS TABLE (statut text, jusqu_au timestamptz, code_expire_le timestamptz)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; l officine_legere%ROWTYPE; v_motif text := cloud_ecran_motif(p_motif); v_type text; v_resiliee timestamptz;
        v_fin timestamptz; v_expire timestamptz := now() + interval '24 hours'; v_nouvelle boolean;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_empreinte_activation IS NULL OR p_empreinte_activation !~ '^[0-9a-f]{64}$' THEN
        RAISE EXCEPTION 'empreinte du code d''activation invalide' USING ERRCODE = '22023';
    END IF;
    PERFORM 1 FROM code_activation k WHERE k.officine_id = p_officine AND k.utilise_le IS NULL FOR UPDATE;
    SELECT * INTO l FROM officine_legere x WHERE x.officine_id = p_officine FOR UPDATE;
    SELECT o.type, o.resiliee_le INTO v_type, v_resiliee FROM officine o WHERE o.id = p_officine;
    r := CASE WHEN l.officine_id IS NULL THEN 'inconnue'
              WHEN v_type <> 'legere' OR v_resiliee IS NOT NULL OR l.etat <> 'active' THEN 'pas_active'
              WHEN v_motif IS NULL THEN 'motif' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, l.officine_id, 'legere_mise_a_niveau', 'refus', r);
        RETURN QUERY SELECT r, NULL::timestamptz, NULL::timestamptz; RETURN;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'legere_mise_a_niveau', 'refus', r, NULL);
        RETURN QUERY SELECT r, NULL::timestamptz, NULL::timestamptz; RETURN;
    END IF;
    v_nouvelle := l.mise_a_niveau_jusqu_au IS NULL OR l.mise_a_niveau_jusqu_au <= now();
    v_fin := CASE WHEN v_nouvelle THEN now() + interval '30 days' ELSE l.mise_a_niveau_jusqu_au END;
    UPDATE officine_legere SET mise_a_niveau_le = CASE WHEN v_nouvelle THEN now() ELSE mise_a_niveau_le END, mise_a_niveau_jusqu_au = v_fin,
                               mise_a_niveau_par = v.compte_id
        WHERE officine_id = p_officine;
    -- Un seul code valable à la fois : les codes précédents non utilisés expirent
    UPDATE code_activation SET expire_le = now() WHERE officine_id = p_officine AND utilise_le IS NULL AND expire_le > now();
    PERFORM set_config('tracodex.mise_a_niveau_code', p_officine::text, true);
    INSERT INTO code_activation (empreinte_code, officine_id, serveur, expire_le) VALUES (p_empreinte_activation, p_officine, 'principal', v_expire);
    PERFORM set_config('tracodex.mise_a_niveau_code', '', true);
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'legere_mise_a_niveau', 'ok', CASE WHEN v_nouvelle THEN 'preparee' ELSE 'code' END,
        CASE WHEN v_nouvelle THEN 'passage à la version équipée préparé (30 jours) ; code d''activation de mise à niveau (24 h)'
             ELSE 'nouveau code d''activation de mise à niveau (24 h)' END || ' ; motif : ' || v_motif);
    RETURN QUERY SELECT 'ok'::text, v_fin, v_expire;
END $$;

-- Annuler la préparation. Statuts : ok, inconnue, aucune (rien en cours), motif, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_mise_a_niveau_annuler(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid, p_motif text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; l officine_legere%ROWTYPE; v_motif text := cloud_ecran_motif(p_motif);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM 1 FROM code_activation k WHERE k.officine_id = p_officine AND k.utilise_le IS NULL FOR UPDATE;
    SELECT * INTO l FROM officine_legere x WHERE x.officine_id = p_officine FOR UPDATE;
    r := CASE WHEN l.officine_id IS NULL THEN 'inconnue' WHEN l.passee_equipee_le IS NOT NULL OR NOT (l.mise_a_niveau_jusqu_au > now()) OR l.mise_a_niveau_jusqu_au IS NULL THEN 'aucune'
              WHEN v_motif IS NULL THEN 'motif' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, l.officine_id, 'legere_mise_a_niveau_annulee', 'refus', r);
        RETURN r;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'legere_mise_a_niveau_annulee', 'refus', r, NULL);
        RETURN r;
    END IF;
    UPDATE officine_legere SET mise_a_niveau_jusqu_au = NULL WHERE officine_id = p_officine;
    UPDATE code_activation SET expire_le = now() WHERE officine_id = p_officine AND utilise_le IS NULL AND expire_le > now();
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'legere_mise_a_niveau_annulee', 'ok', 'annulee',
        'préparation du passage à la version équipée annulée ; codes d''activation non utilisés expirés ; motif : ' || v_motif);
    RETURN 'ok';
END $$;

-- ---- Droits ----
DO $fonctions$
DECLARE f text;
BEGIN
    EXECUTE 'REVOKE ALL ON FUNCTION cloud_legere_mise_a_niveau_ouverte(uuid) FROM PUBLIC';
    FOREACH f IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = f) THEN EXECUTE format('REVOKE ALL ON FUNCTION cloud_legere_mise_a_niveau_ouverte(uuid) FROM %I', f); END IF;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_ecran_legere_mise_a_niveau(text,uuid)', 'cloud_ecran_legere_mise_a_niveau_preparer(text,text,uuid,text,text)',
                             'cloud_ecran_legere_mise_a_niveau_annuler(text,text,uuid,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $fonctions$;

COMMENT ON FUNCTION cloud_ecran_legere_mise_a_niveau_preparer(text,text,uuid,text,text) IS
    'Script 116 : préparation (30 jours) du passage d''une officine légère active à la version équipée et code d''activation de mise à niveau (24 h).';
COMMENT ON FUNCTION cloud_activer(text,uuid,text,text,timestamptz) IS
    'Scripts 001 et 116 : activation par le poste ; pour une officine légère préparée, passage sur place à la version équipée (même identifiant exigé).';
