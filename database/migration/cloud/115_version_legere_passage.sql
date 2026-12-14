-- =====================================================================
-- 115 — Version légère : passage en douceur vers le logiciel complet (décisions du titulaire, 2026-12-10)
--
-- Décisions du 2026-12-10 (points 1, 2, 4 et 5 de la proposition « passage doux ») :
--   * Le titulaire d'une officine légère peut DEMANDER UNE DÉMONSTRATION du logiciel complet depuis sa page : créneau souhaité (liste fermée),
--     message facultatif. La demande arrive à l'éditeur, qui la marque « traitée » (motif, code « legere »).
--   * BAISSE DE SÉCURITÉ SIGNALÉE ET ACCEPTÉE : c'est la PREMIÈRE écriture du compte du titulaire léger, qui n'a que le droit « consulter ».
--     Compensations : code de confirmation (action « passage »), une seule demande ouverte par officine, 3 demandes au plus sur 30 jours,
--     officine résiliée refusée, aucun autre effet (aucun droit, aucun service, aucune donnée de l'officine modifiés), journal de sécurité.
--     Le message n'est jamais écrit au journal (texte libre).
--   * Texte d'offre de passage RÉGLABLE PAR L'ÉDITEUR (vide = rien d'affiché) : motif, code « legere », journal (longueur seulement).
-- Tables : legere_passage_demande, legere_passage_reglage. Fonctions : cloud_ecran_titulaire_legere_passage,
-- cloud_ecran_titulaire_legere_passage_demander, cloud_ecran_legere_passage_liste, cloud_ecran_legere_passage_traiter,
-- cloud_ecran_legere_passage_reglage, cloud_ecran_legere_passage_offre.
-- Idempotent. Retour arrière : retour/115_version_legere_passage_retour.sql. Prérequis : 001 à 114.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_ecran_titulaire_legere(text,uuid)') IS NULL OR to_regprocedure('public.cloud_ecran_legere_demande_origine(text,uuid)') IS NULL THEN
        RAISE EXCEPTION 'Scripts 110 à 114 exigés avant 115. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE TABLE IF NOT EXISTS legere_passage_demande (
    id            uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    officine_id   uuid        NOT NULL REFERENCES officine (id),
    compte_id     uuid        NOT NULL REFERENCES compte_distant (id),
    creneau       text        NOT NULL CONSTRAINT ck_passage_creneau CHECK (creneau IN ('matin', 'apres_midi', 'indifferent')),
    message       text        CONSTRAINT ck_passage_message CHECK (message IS NULL OR (length(message) BETWEEN 1 AND 300 AND message !~ '[[:cntrl:]]')),
    demandee_le   timestamptz NOT NULL DEFAULT now(),
    etat          text        NOT NULL DEFAULT 'ouverte' CONSTRAINT ck_passage_etat CHECK (etat IN ('ouverte', 'traitee')),
    traitee_le    timestamptz,
    traitee_par   uuid        REFERENCES compte_distant (id),
    motif         text
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_passage_ouverte ON legere_passage_demande (officine_id) WHERE etat = 'ouverte';
CREATE INDEX IF NOT EXISTS ix_passage_demandee ON legere_passage_demande (demandee_le DESC);
COMMENT ON TABLE legere_passage_demande IS 'Script 115 : demande de démonstration du logiciel complet par le titulaire d''une officine légère ; une seule ouverte par officine.';

CREATE TABLE IF NOT EXISTS legere_passage_reglage (
    id            boolean     PRIMARY KEY DEFAULT true CONSTRAINT ck_passage_reglage_unique CHECK (id),
    texte_offre   text        CONSTRAINT ck_passage_offre CHECK (texte_offre IS NULL OR (length(texte_offre) BETWEEN 1 AND 300 AND texte_offre !~ '[[:cntrl:]]')),
    modifie_le    timestamptz,
    modifie_par   uuid        REFERENCES compte_distant (id)
);
INSERT INTO legere_passage_reglage (id) VALUES (true) ON CONFLICT (id) DO NOTHING;
COMMENT ON TABLE legere_passage_reglage IS 'Script 115 : texte d''offre de passage au logiciel complet, saisi par l''éditeur (null = rien d''affiché au titulaire).';

DO $droits$
DECLARE t text; r text;
BEGIN
    FOREACH t IN ARRAY ARRAY['legere_passage_demande', 'legere_passage_reglage'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', t);
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON %I FROM %I', t, r); END IF;
        END LOOP;
    END LOOP;
END $droits$;

-- Page du titulaire : texte d'offre de l'éditeur et demande ouverte de son officine (aucune ligne si l'officine n'est pas à lui ou pas légère).
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_passage(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (texte_offre text, demandee_le timestamptz, creneau text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_passage_titulaire');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY SELECT (SELECT r.texte_offre FROM legere_passage_reglage r WHERE r.id), d.demandee_le, d.creneau
        FROM (SELECT 1) x LEFT JOIN legere_passage_demande d ON d.officine_id = p_officine AND d.etat = 'ouverte';
END $$;

-- Demande de démonstration par le titulaire. Statuts : ok, refuse (pas son officine ou pas légère), resiliee, creneau, message, deja (une
-- demande ouverte), trop (3 sur 30 jours), puis ceux du code. Le message n'est jamais journalisé.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_passage_demander(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid, p_creneau text,
    p_message text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE t record; r text; v_message text := nullif(btrim(coalesce(p_message, '')), ''); v_id uuid;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_passage_demande');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN 'refuse'; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('legere_passage:' || p_officine::text, 0));
    r := CASE WHEN EXISTS (SELECT 1 FROM officine_legere l WHERE l.officine_id = p_officine AND l.etat = 'resiliee') THEN 'resiliee'
              WHEN p_creneau IS NULL OR p_creneau NOT IN ('matin', 'apres_midi', 'indifferent') THEN 'creneau'
              WHEN v_message IS NOT NULL AND (length(v_message) > 300 OR v_message ~ '[[:cntrl:]]') THEN 'message'
              WHEN EXISTS (SELECT 1 FROM legere_passage_demande d WHERE d.officine_id = p_officine AND d.etat = 'ouverte') THEN 'deja'
              WHEN (SELECT count(*) FROM legere_passage_demande d WHERE d.officine_id = p_officine AND d.demandee_le > now() - interval '30 days') >= 3 THEN 'trop' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_passage_demande', 'refus', r);
        RETURN r;
    END IF;
    r := cloud_ecran_controler_code(t.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, 'legere_passage_demande', 'refus', r, NULL);
        RETURN r;
    END IF;
    INSERT INTO legere_passage_demande (officine_id, compte_id, creneau, message) VALUES (p_officine, t.compte_id, p_creneau, v_message) RETURNING id INTO v_id;
    PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, 'legere_passage_demande', 'ok', 'passage:' || left(v_id::text, 8),
        'demande de démonstration du logiciel complet par le titulaire (créneau : ' || p_creneau || CASE WHEN v_message IS NULL THEN '' ELSE ' ; avec message' END || ')');
    RETURN 'ok';
END $$;

-- Liste de l'éditeur (filtrée par état, paginée), la plus récente d'abord.
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_legere_passage_liste(text,text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_legere_passage_liste : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_legere_passage_liste(p_empreinte_jeton text, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, officine_id uuid, officine text, wilaya_code text, wilaya text, commune text, telephone text, creneau text, message text,
               demandee_le timestamptz, etat text, traitee_le timestamptz, traitee_par text, motif text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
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
END $$
$def139$;
    END IF;
END $rejeu139$;

-- L'éditeur marque une demande traitée. Statuts : ok, inconnue, deja_traitee, motif, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_passage_traiter(p_empreinte_jeton text, p_empreinte_code text, p_demande uuid, p_motif text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; d legere_passage_demande%ROWTYPE; v_motif text := cloud_ecran_motif(p_motif);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO d FROM legere_passage_demande x WHERE x.id = p_demande FOR UPDATE;
    r := CASE WHEN d.id IS NULL THEN 'inconnue' WHEN d.etat <> 'ouverte' THEN 'deja_traitee' WHEN v_motif IS NULL THEN 'motif' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, d.officine_id, 'legere_passage_traitee', 'refus', r);
        RETURN r;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, d.officine_id, 'legere_passage_traitee', 'refus', r, NULL);
        RETURN r;
    END IF;
    UPDATE legere_passage_demande SET etat = 'traitee', traitee_le = now(), traitee_par = v.compte_id, motif = v_motif WHERE id = p_demande;
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, d.officine_id, 'legere_passage_traitee', 'ok', 'passage:' || left(p_demande::text, 8),
        'demande de démonstration traitée ; motif : ' || v_motif);
    RETURN 'ok';
END $$;

-- Texte d'offre actuel (éditeur) et nombre de demandes ouvertes.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_passage_reglage(p_empreinte_jeton text)
RETURNS TABLE (texte_offre text, modifie_le timestamptz, modifie_par text, ouvertes bigint)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT r.texte_offre, r.modifie_le, c.identifiant, (SELECT count(*) FROM legere_passage_demande d WHERE d.etat = 'ouverte')
        FROM legere_passage_reglage r LEFT JOIN compte_distant c ON c.id = r.modifie_par WHERE r.id;
END $$;

-- L'éditeur règle le texte d'offre (vide : retiré). Statuts : ok, inchange, texte, motif, puis ceux du code. Journal : longueur seulement.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_passage_offre(p_empreinte_jeton text, p_empreinte_code text, p_texte text, p_motif text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_motif text := cloud_ecran_motif(p_motif); v_texte text := nullif(btrim(coalesce(p_texte, '')), ''); v_avant text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT x.texte_offre INTO v_avant FROM legere_passage_reglage x WHERE x.id FOR UPDATE;
    r := CASE WHEN v_texte IS NOT NULL AND (length(v_texte) > 300 OR v_texte ~ '[[:cntrl:]]') THEN 'texte'
              WHEN v_texte IS NOT DISTINCT FROM v_avant THEN 'inchange' WHEN v_motif IS NULL THEN 'motif' END;
    IF r IS NOT NULL THEN
        IF r <> 'inchange' THEN PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_passage_offre', 'refus', r); END IF;
        RETURN r;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_passage_offre', 'refus', r, NULL);
        RETURN r;
    END IF;
    UPDATE legere_passage_reglage SET texte_offre = v_texte, modifie_le = now(), modifie_par = v.compte_id WHERE id;
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_passage_offre', 'ok', 'offre',
        CASE WHEN v_texte IS NULL THEN 'texte d''offre de passage retiré' ELSE 'texte d''offre de passage réglé (' || length(v_texte) || ' caractères)' END
        || ' ; motif : ' || v_motif);
    RETURN 'ok';
END $$;

-- ---- Droits ----
DO $fonctions$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_ecran_titulaire_legere_passage(text,uuid)', 'cloud_ecran_titulaire_legere_passage_demander(text,text,uuid,text,text)',
                             'cloud_ecran_legere_passage_liste(text,text,integer,integer)', 'cloud_ecran_legere_passage_traiter(text,text,uuid,text)',
                             'cloud_ecran_legere_passage_reglage(text)', 'cloud_ecran_legere_passage_offre(text,text,text,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $fonctions$;

COMMENT ON FUNCTION cloud_ecran_titulaire_legere_passage_demander(text,text,uuid,text,text) IS
    'Script 115 : demande de démonstration du logiciel complet par le titulaire léger (code « passage », une ouverte, 3 sur 30 jours ; message jamais journalisé).';
COMMENT ON FUNCTION cloud_ecran_legere_passage_offre(text,text,text,text) IS 'Script 115 : texte d''offre de passage réglé par l''éditeur (vide = retiré ; journal : longueur seulement).';
