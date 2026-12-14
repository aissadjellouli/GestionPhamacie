-- =====================================================================
-- 124 -- Lot 6 H2-4 : règlements en argent et échanges hors demande entre une officine légère et ses confrères équipés reliés
--        (« go all H2 » du titulaire du 2026-12-11 ; plan docs/plan-confreres-hors-tracodex.md, section 2.6 ; Q2, Q3, Q4 validées).
-- Prérequis : 001 à 123 (121 : relations ; 123 : registre echange_legere).
--   * Q4 : un mouvement est déclaré par l'un et confirmé par l'autre ; SEULS les mouvements confirmés entrent dans le solde ; les autres
--     sont montrés à part (« à confirmer », « contesté », « annulé »).
--   * Règlements (table reglement_legere, aucun droit direct, RLS) : argent reçu ou versé par la légère (sens vu de la légère), mode,
--     montant, référence. Déclarés par la légère (portail, CODE « echange », Q2) ou annoncés par le poste de l'équipée (règlement local
--     d'une fiche reliée). L'autre côté confirme (portail : code « echange » ; poste : règlement local enregistré) ou conteste (raison).
--     Celui qui a déclaré peut annuler tant que l'autre n'a pas répondu. Double déclaration : un règlement annoncé par le poste qui
--     correspond à une déclaration de la légère encore « à confirmer » (même sens, même montant) la confirme au lieu d'en créer une autre ;
--     la légère qui déclare un règlement déjà annoncé par le poste est renvoyée à sa confirmation (statut « double »).
--   * Échanges hors demande (don spontané) : annoncés par le poste dans echange_legere (origine « poste », état « annonce ») ; la légère
--     confirme (code) ou conteste. Le poste peut aussi contester la valeur d'une remise de la légère (Q3) pendant 30 jours.
--   * Lectures : cloud_ecran_titulaire_legere_reglements (paginé, filtres), _confreres (confrères reliés acceptés, pour déclarer),
--     _a_confirmer (compteur) ; balance et historique REDÉFINIS (règlements confirmés dans le solde ; historique avec règlements).
--   * Poste (rôle de l'API du central, certificat) : cloud_poste_legere_reglement_annoncer, cloud_poste_legere_echange_annoncer,
--     cloud_poste_legere_traiter, cloud_poste_legere_mouvements (file depuis un curseur).
--   * Courriels au titulaire léger : mouvement annoncé par un confrère (à confirmer) et règlement déclaré depuis son compte (H-S2) ;
--     cloud_legere_mouvements_avis_a_envoyer et _noter ; montant et nom du confrère seulement ; aucun produit ni patient.
--   * Journal : cloud_journaliser des deux officines (montant, jamais de produit, de patient ni d'employé) ; journal de sécurité pour
--     chaque écriture du portail.
-- Redéfinit cloud_ecran_titulaire_legere_balance, cloud_ecran_titulaire_legere_echanges (type de retour changé : retirées puis recréées)
-- et cloud_legere_echanges_avis_a_envoyer (remises seulement). Idempotent. Retour : retour/124_reglements_officine_legere_retour.sql
-- (règlements et échanges hors demande PERDUS ; fonctions du 123 remises).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.echange_legere') IS NULL OR to_regprocedure('public.cloud_relation_legere_acceptee(uuid,uuid)') IS NULL
       OR to_regprocedure('public.cloud_reseau_exiger_certificat(text)') IS NULL THEN
        RAISE EXCEPTION 'Script central 124 : passer d''abord les scripts 001 à 123. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Registre des échanges : échanges hors demande annoncés par le poste ----
ALTER TABLE echange_legere ADD COLUMN IF NOT EXISTS origine text NOT NULL DEFAULT 'remise';
ALTER TABLE echange_legere ADD COLUMN IF NOT EXISTS poste_ref bigint;
ALTER TABLE echange_legere ADD COLUMN IF NOT EXISTS poste_numero text;
ALTER TABLE echange_legere ADD COLUMN IF NOT EXISTS traite_le timestamptz;
ALTER TABLE echange_legere ADD COLUMN IF NOT EXISTS modifie_le timestamptz NOT NULL DEFAULT now();
DO $garde$
BEGIN
    -- États du 123 (valide, contestee) élargis : annonce (à confirmer par la légère), annule (retiré par le poste avant réponse)
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_legere_etat' AND conrelid = 'echange_legere'::regclass
                   AND pg_get_constraintdef(oid) LIKE '%annonce%') THEN
        ALTER TABLE echange_legere DROP CONSTRAINT IF EXISTS ck_echange_legere_etat;
        ALTER TABLE echange_legere ADD CONSTRAINT ck_echange_legere_etat CHECK (etat IN ('annonce', 'valide', 'contestee', 'annule'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_legere_origine' AND conrelid = 'echange_legere'::regclass) THEN
        ALTER TABLE echange_legere ADD CONSTRAINT ck_echange_legere_origine CHECK (
            (origine = 'remise' AND poste_ref IS NULL AND poste_numero IS NULL AND etat IN ('valide', 'contestee'))
            OR (origine = 'poste' AND poste_ref IS NOT NULL AND demande_id IS NULL
                AND (poste_numero IS NULL OR poste_numero ~ '^ECH-[0-9]{4}-[0-9]{5,}$')));
    END IF;
END $garde$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_echange_legere_poste ON echange_legere (confrere, poste_ref) WHERE poste_ref IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_echange_legere_confrere_maj ON echange_legere (confrere, modifie_le);

-- ---- 2. Règlements en argent ----
CREATE TABLE IF NOT EXISTS reglement_legere (
    id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    legere          uuid        NOT NULL REFERENCES officine (id),
    confrere        uuid        NOT NULL REFERENCES officine (id),
    sens            text        NOT NULL,
    mode            text        NOT NULL,
    montant         numeric(12,2) NOT NULL,
    reference       text,
    declare_par     text        NOT NULL,
    poste_ref       bigint,
    etat            text        NOT NULL DEFAULT 'annonce',
    raison          text,
    declare_le      timestamptz NOT NULL DEFAULT now(),
    traite_le       timestamptz,
    modifie_le      timestamptz NOT NULL DEFAULT now(),
    avis_essais     integer     NOT NULL DEFAULT 0,
    avis_prochain   timestamptz NOT NULL DEFAULT now(),
    avis_envoye_le  timestamptz
);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reglement_legere_sens' AND conrelid = 'reglement_legere'::regclass) THEN
        ALTER TABLE reglement_legere ADD CONSTRAINT ck_reglement_legere_sens CHECK (sens IN ('recu', 'verse'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reglement_legere_mode' AND conrelid = 'reglement_legere'::regclass) THEN
        ALTER TABLE reglement_legere ADD CONSTRAINT ck_reglement_legere_mode CHECK (mode IN ('especes', 'cheque', 'virement', 'autre'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reglement_legere_montant' AND conrelid = 'reglement_legere'::regclass) THEN
        ALTER TABLE reglement_legere ADD CONSTRAINT ck_reglement_legere_montant CHECK (montant > 0 AND montant <= 100000000);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reglement_legere_reference' AND conrelid = 'reglement_legere'::regclass) THEN
        ALTER TABLE reglement_legere ADD CONSTRAINT ck_reglement_legere_reference
            CHECK (reference IS NULL OR (char_length(reference) BETWEEN 1 AND 100 AND reference !~ '[<>\r\n]'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reglement_legere_declare_par' AND conrelid = 'reglement_legere'::regclass) THEN
        ALTER TABLE reglement_legere ADD CONSTRAINT ck_reglement_legere_declare_par
            CHECK (declare_par IN ('legere', 'equipee') AND (declare_par = 'legere' OR poste_ref IS NOT NULL));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reglement_legere_etat' AND conrelid = 'reglement_legere'::regclass) THEN
        ALTER TABLE reglement_legere ADD CONSTRAINT ck_reglement_legere_etat CHECK (etat IN ('annonce', 'confirme', 'conteste', 'annule'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reglement_legere_raison' AND conrelid = 'reglement_legere'::regclass) THEN
        ALTER TABLE reglement_legere ADD CONSTRAINT ck_reglement_legere_raison
            CHECK ((etat = 'conteste') = (raison IS NOT NULL) AND (raison IS NULL OR char_length(raison) BETWEEN 3 AND 300)
                   AND (etat = 'annonce') = (traite_le IS NULL));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_reglement_legere_avis_essais' AND conrelid = 'reglement_legere'::regclass) THEN
        ALTER TABLE reglement_legere ADD CONSTRAINT ck_reglement_legere_avis_essais CHECK (avis_essais BETWEEN 0 AND 3);
    END IF;
END $garde$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_reglement_legere_poste ON reglement_legere (confrere, poste_ref) WHERE poste_ref IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_reglement_legere_legere ON reglement_legere (legere, declare_le DESC);
CREATE INDEX IF NOT EXISTS ix_reglement_legere_confrere_maj ON reglement_legere (confrere, modifie_le);
CREATE INDEX IF NOT EXISTS ix_reglement_legere_avis ON reglement_legere (avis_prochain) WHERE avis_envoye_le IS NULL;
COMMENT ON TABLE reglement_legere IS 'Lot 6 H2-4 (script 124) : règlements en argent entre une officine légère et un confrère équipé relié (sens vu de la légère), déclarés par l''un, confirmés ou contestés par l''autre ; aucun droit direct.';

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE reglement_legere ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON reglement_legere FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON reglement_legere FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- ---- 3. Interne : nom du confrère (journal, courriel) ----
CREATE OR REPLACE FUNCTION cloud_legere_nom_officine(p_officine uuid) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce(o.nom, ol.nom, f.libelle) FROM officine f
    LEFT JOIN reseau_officine o ON o.officine_id = f.id LEFT JOIN officine_legere ol ON ol.officine_id = f.id WHERE f.id = p_officine
$$;

-- ---- 4. Portail du titulaire léger ----
-- Confrères reliés (relation acceptée) à qui déclarer un règlement : au plus 200, par nom.
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_legere_confreres(text,uuid)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_titulaire_legere_confreres : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_confreres(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (confrere uuid, officine text, wilaya_code text, wilaya text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_confreres');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    SELECT r.equipee, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom
    FROM relation_legere r
    JOIN officine f ON f.id = r.equipee
    LEFT JOIN reseau_officine o ON o.officine_id = r.equipee
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE r.legere = p_officine AND r.etat = 'acceptee'
    ORDER BY coalesce(o.nom, f.libelle), r.equipee
    LIMIT 200;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Déclaration d'un règlement par le titulaire léger (code « echange »). Statuts : ok, refuse, service, relation, sens, mode, montant,
-- reference, double (le confrère a déjà annoncé ce règlement : le confirmer), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_reglement_declarer(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid,
    p_confrere uuid, p_sens text, p_mode text, p_montant numeric, p_reference text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE t record; r text; v_ref text := nullif(btrim(p_reference), ''); v_id uuid; v_nom text;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_reglement_declarer');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN 'refuse'; END IF;
    r := CASE WHEN NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN 'service'
              WHEN p_confrere IS NULL OR NOT cloud_relation_legere_acceptee(p_confrere, p_officine) THEN 'relation'
              WHEN p_sens IS NULL OR p_sens NOT IN ('recu', 'verse') THEN 'sens'
              WHEN p_mode IS NULL OR p_mode NOT IN ('especes', 'cheque', 'virement', 'autre') THEN 'mode'
              WHEN p_montant IS NULL OR p_montant <= 0 OR p_montant > 100000000 OR p_montant * 100 <> trunc(p_montant * 100) THEN 'montant'
              WHEN v_ref IS NOT NULL AND (char_length(v_ref) > 100 OR v_ref ~ '[<>\r\n]') THEN 'reference'
              WHEN EXISTS (SELECT 1 FROM reglement_legere x WHERE x.legere = p_officine AND x.confrere = p_confrere AND x.declare_par = 'equipee'
                           AND x.etat = 'annonce' AND x.sens = p_sens AND x.montant = p_montant) THEN 'double' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_reglement_declarer', 'refus', r);
        RETURN r;
    END IF;
    r := cloud_ecran_controler_code(t.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, 'legere_reglement_declarer', 'refus', r, NULL);
        RETURN r;
    END IF;
    INSERT INTO reglement_legere (legere, confrere, sens, mode, montant, reference, declare_par)
    VALUES (p_officine, p_confrere, p_sens, p_mode, p_montant, v_ref, 'legere') RETURNING id INTO v_id;
    v_nom := cloud_legere_nom_officine(p_confrere);
    PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, 'legere_reglement_declarer', 'ok', 'reglement:' || v_id::text,
        format('règlement de %s DA %s %s déclaré par le titulaire de l''officine légère (à confirmer par le confrère)',
               to_char(p_montant, 'FM999999990.00'), CASE p_sens WHEN 'recu' THEN 'reçu de' ELSE 'versé à' END, v_nom));
    PERFORM cloud_journaliser(p_officine, NULL, 'legere_reglement_declare', format('règlement de %s DA déclaré, à confirmer par le confrère', to_char(p_montant, 'FM999999990.00')));
    PERFORM cloud_journaliser(p_confrere, NULL, 'legere_reglement_declare', format('règlement de %s DA déclaré par une officine légère reliée, à confirmer', to_char(p_montant, 'FM999999990.00')));
    RETURN 'ok';
END $$;

-- Réponse du titulaire léger à un mouvement (p_nature : reglement ou echange). confirmer (code « echange ») ou contester (raison de 3 à
-- 300 caractères, sans code) un mouvement annoncé par le confrère ; annuler (sans code) un règlement qu'il a déclaré, tant que le confrère
-- n'a pas répondu. Statuts : ok, refuse, inconnu, fige (déjà traité), decision (pas permis de ce côté), raison, service, relation, puis
-- ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_mouvement_traiter(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid,
    p_nature text, p_id uuid, p_decision text, p_raison text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE t record; r text; g reglement_legere; e echange_legere; v_confrere uuid; v_etat text; v_par text; v_montant numeric;
        v_raison text := nullif(btrim(p_raison), ''); v_nouvel text;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_mouvement_traiter');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN 'refuse'; END IF;
    IF p_nature = 'reglement' THEN
        SELECT * INTO g FROM reglement_legere x WHERE x.id = p_id AND x.legere = p_officine FOR UPDATE;
        v_confrere := g.confrere; v_etat := g.etat; v_par := g.declare_par; v_montant := g.montant;
    ELSIF p_nature = 'echange' THEN
        SELECT * INTO e FROM echange_legere x WHERE x.id = p_id AND x.legere = p_officine AND x.origine = 'poste' FOR UPDATE;
        v_confrere := e.confrere; v_etat := e.etat; v_par := CASE WHEN e.id IS NOT NULL THEN 'equipee' END; v_montant := e.valeur;
    END IF;
    r := CASE WHEN v_confrere IS NULL THEN 'inconnu'
              WHEN v_etat <> 'annonce' THEN 'fige'
              WHEN p_decision IN ('confirmer', 'contester') AND v_par <> 'equipee' THEN 'decision'
              WHEN p_decision = 'annuler' AND (p_nature <> 'reglement' OR v_par <> 'legere') THEN 'decision'
              WHEN p_decision IS NULL OR p_decision NOT IN ('confirmer', 'contester', 'annuler') THEN 'decision'
              WHEN p_decision = 'contester' AND (v_raison IS NULL OR char_length(v_raison) NOT BETWEEN 3 AND 300 OR v_raison ~ '[<>\r\n]') THEN 'raison'
              WHEN p_decision = 'confirmer' AND NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN 'service'
              WHEN p_decision = 'confirmer' AND NOT cloud_relation_legere_acceptee(v_confrere, p_officine) THEN 'relation' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_mouvement_traiter', 'refus', r);
        RETURN r;
    END IF;
    IF p_decision = 'confirmer' THEN
        r := cloud_ecran_controler_code(t.session_id, 'action', p_empreinte_code);
        IF r <> 'ok' THEN
            PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, 'legere_mouvement_traiter', 'refus', r, NULL);
            RETURN r;
        END IF;
    END IF;
    IF p_nature = 'reglement' THEN
        v_nouvel := CASE p_decision WHEN 'confirmer' THEN 'confirme' WHEN 'contester' THEN 'conteste' ELSE 'annule' END;
        UPDATE reglement_legere x SET etat = v_nouvel, raison = CASE WHEN p_decision = 'contester' THEN v_raison END, traite_le = now(), modifie_le = now()
        WHERE x.id = p_id;
    ELSE
        v_nouvel := CASE p_decision WHEN 'confirmer' THEN 'valide' ELSE 'contestee' END;
        UPDATE echange_legere x SET etat = v_nouvel,
            conteste_raison = CASE WHEN p_decision = 'contester' THEN v_raison END, conteste_le = CASE WHEN p_decision = 'contester' THEN now() END,
            traite_le = now(), modifie_le = now()
        WHERE x.id = p_id;
    END IF;
    PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, 'legere_mouvement_traiter', 'ok', p_nature || ':' || p_id::text,
        format('%s de %s DA avec %s : %s par le titulaire de l''officine légère', CASE p_nature WHEN 'reglement' THEN 'règlement' ELSE 'échange' END,
               to_char(v_montant, 'FM999999990.00'), cloud_legere_nom_officine(v_confrere),
               CASE p_decision WHEN 'confirmer' THEN 'confirmé' WHEN 'contester' THEN 'contesté' ELSE 'annulé' END));
    PERFORM cloud_journaliser(v_confrere, NULL, 'legere_mouvement_' || v_nouvel,
        format('%s de %s DA %s par l''officine légère', CASE p_nature WHEN 'reglement' THEN 'règlement' ELSE 'échange' END,
               to_char(v_montant, 'FM999999990.00'), CASE p_decision WHEN 'confirmer' THEN 'confirmé' WHEN 'contester' THEN 'contesté' ELSE 'annulé' END));
    RETURN 'ok';
END $$;

-- Règlements de la légère (filtres : confrère, état, période du/au en jours d'Algérie ; page de 10 à 100), du plus récent au plus ancien.
-- a_traiter : à confirmer ou contester par la légère (annoncé par le confrère) ; annulable : déclaré par elle et encore sans réponse.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_reglements(p_empreinte_jeton text, p_officine uuid, p_confrere uuid, p_etat text,
    p_du date, p_au date, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, declare_le timestamptz, confrere uuid, officine text, wilaya_code text, wilaya text, sens text, mode text,
               montant numeric, reference text, declare_par text, etat text, raison text, traite_le timestamptz, a_traiter boolean, annulable boolean)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_reglements');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    SELECT count(*) OVER (), g.id, g.declare_le, g.confrere, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, g.sens, g.mode, g.montant, g.reference,
           g.declare_par, g.etat, g.raison, g.traite_le, g.etat = 'annonce' AND g.declare_par = 'equipee', g.etat = 'annonce' AND g.declare_par = 'legere'
    FROM reglement_legere g
    JOIN officine f ON f.id = g.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = g.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE g.legere = p_officine AND (p_confrere IS NULL OR g.confrere = p_confrere)
      AND (p_etat IS NULL OR g.etat = p_etat OR (p_etat = 'a_traiter' AND g.etat = 'annonce' AND g.declare_par = 'equipee'))
      AND (p_du IS NULL OR (g.declare_le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
      AND (p_au IS NULL OR (g.declare_le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
    ORDER BY g.declare_le DESC, g.id DESC
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Mouvements à confirmer par la légère (règlements et échanges annoncés par un confrère) : compteur de la fiche et des pages.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_a_confirmer(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (reglements bigint, echanges bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE t record;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_a_confirmer');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    SELECT (SELECT count(*) FROM reglement_legere g WHERE g.legere = p_officine AND g.etat = 'annonce' AND g.declare_par = 'equipee'),
           (SELECT count(*) FROM echange_legere e WHERE e.legere = p_officine AND e.etat = 'annonce');
END $$;

-- ---- 5. Balance et historique redéfinis (type de retour changé) ----
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_balance(text, uuid, date, date, integer, integer);
DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_echanges(text, uuid, uuid, text, date, date, integer, integer);

-- Balance par confrère : échanges donnés, reçus, contestés ; argent reçu, versé ; mouvements à confirmer (tous sens) ; solde à la fin de la
-- période (mouvements CONFIRMÉS depuis le début : échange donné +, reçu − ; argent versé +, reçu −). Positif : le confrère doit à la légère.
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_legere_balance(text,uuid,date,date,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_titulaire_legere_balance : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_balance(p_empreinte_jeton text, p_officine uuid, p_du date, p_au date, p_page int, p_taille int)
RETURNS TABLE (total bigint, confrere uuid, officine text, wilaya_code text, wilaya text, donne numeric, recu numeric, contestee numeric,
               echanges bigint, solde numeric, argent_recu numeric, argent_verse numeric, a_confirmer bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_balance');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    WITH m AS (
        SELECT x.confrere, 'echange'::text AS nature, x.sens, x.valeur AS montant,
               CASE x.etat WHEN 'valide' THEN 'confirme' WHEN 'contestee' THEN 'conteste' ELSE x.etat END AS etat,
               (x.echange_le AT TIME ZONE 'Africa/Algiers')::date AS jour
        FROM echange_legere x WHERE x.legere = p_officine
        UNION ALL
        SELECT g.confrere, 'reglement', g.sens, g.montant, g.etat, (g.declare_le AT TIME ZONE 'Africa/Algiers')::date
        FROM reglement_legere g WHERE g.legere = p_officine
    ), b AS (
        SELECT m.confrere,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'echange' AND m.etat = 'confirme' AND m.sens = 'donne' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS donne,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'echange' AND m.etat = 'confirme' AND m.sens = 'recu' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS recu,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'echange' AND m.etat = 'conteste' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS contestee,
               count(*) FILTER (WHERE m.nature = 'echange' AND m.etat <> 'annule' AND (p_du IS NULL OR m.jour >= p_du)) AS echanges,
               coalesce(sum(CASE WHEN m.etat <> 'confirme' THEN 0
                                 WHEN m.sens IN ('donne', 'verse') THEN m.montant ELSE -m.montant END), 0) AS solde,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'reglement' AND m.etat = 'confirme' AND m.sens = 'recu' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS argent_recu,
               coalesce(sum(m.montant) FILTER (WHERE m.nature = 'reglement' AND m.etat = 'confirme' AND m.sens = 'verse' AND (p_du IS NULL OR m.jour >= p_du)), 0) AS argent_verse,
               count(*) FILTER (WHERE m.etat = 'annonce') AS a_confirmer
        FROM m WHERE p_au IS NULL OR m.jour <= p_au GROUP BY m.confrere
    )
    SELECT count(*) OVER (), b.confrere, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, b.donne, b.recu, b.contestee, b.echanges, b.solde,
           b.argent_recu, b.argent_verse, b.a_confirmer
    FROM b
    JOIN officine f ON f.id = b.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = b.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    ORDER BY abs(b.solde) DESC, coalesce(o.nom, f.libelle), b.confrere
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Historique : échanges ET règlements (p_sens : donne, recu = échanges de ce sens ; reglement = règlements seulement), du plus récent au
-- plus ancien ; solde_apres : solde avec ce confrère après la ligne (mouvements confirmés). etat ramené à : annonce, valide, contestee, annule.
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_legere_echanges(text,uuid,uuid,text,date,date,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_titulaire_legere_echanges : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_echanges(p_empreinte_jeton text, p_officine uuid, p_confrere uuid, p_sens text,
    p_du date, p_au date, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, echange_le timestamptz, confrere uuid, officine text, wilaya_code text, wilaya text, sens text,
               demande_numero text, boites bigint, valeur numeric, etat text, conteste_raison text, solde_apres numeric, nature text, mode text,
               origine text, a_traiter boolean)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_echanges');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    WITH m AS (
        SELECT x.id, x.echange_le AS le, x.confrere, x.sens, x.demande_numero,
               (SELECT coalesce(sum((l ->> 'quantite')::int), 0) FROM jsonb_array_elements(x.lignes) l)::bigint AS boites,
               x.valeur AS montant, x.etat, x.conteste_raison AS raison, 'echange'::text AS nature, NULL::text AS mode, x.origine,
               x.etat = 'annonce' AS a_traiter
        FROM echange_legere x WHERE x.legere = p_officine
        UNION ALL
        SELECT g.id, g.declare_le, g.confrere, g.sens, NULL, NULL, g.montant,
               CASE g.etat WHEN 'confirme' THEN 'valide' WHEN 'conteste' THEN 'contestee' ELSE g.etat END, g.raison, 'reglement', g.mode, g.declare_par,
               g.etat = 'annonce' AND g.declare_par = 'equipee'
        FROM reglement_legere g WHERE g.legere = p_officine
    ), s AS (
        SELECT m.*, sum(CASE WHEN m.etat <> 'valide' THEN 0 WHEN m.sens IN ('donne', 'verse') THEN m.montant ELSE -m.montant END)
                        OVER (PARTITION BY m.confrere ORDER BY m.le, m.id) AS solde
        FROM m
    )
    SELECT count(*) OVER (), s.id, s.le, s.confrere, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, s.sens, s.demande_numero, s.boites,
           s.montant, s.etat, s.raison, s.solde, s.nature, s.mode, s.origine, s.a_traiter
    FROM s
    JOIN officine f ON f.id = s.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = s.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE (p_confrere IS NULL OR s.confrere = p_confrere)
      AND (p_sens IS NULL OR (p_sens = 'reglement' AND s.nature = 'reglement') OR (p_sens IN ('donne', 'recu') AND s.nature = 'echange' AND s.sens = p_sens))
      AND (p_du IS NULL OR (s.le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
      AND (p_au IS NULL OR (s.le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
    ORDER BY s.le DESC, s.id DESC
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- ---- 6. Poste de l'officine équipée (API du central, certificat) ----
-- Règlement local d'une fiche reliée (p_sens vu du POSTE : recu = reçu de la légère, verse = versé à la légère). Idempotent par
-- (officine, p_ref) : un renvoi rend le même id. p_annule_ref : règlement local annulé par celui-ci ; s'il est encore « annonce » au
-- central, il passe « annule » (statut annule) au lieu de créer un mouvement inverse. Règlement de la légère « à confirmer » de même sens
-- et même montant : confirmé et relié (statut confirme). Statuts : ok, confirme, annule, relation, service, sens, mode, montant, reference.
-- Garde de rejeu (revue du 2026-12-13) : définition remplacée par le script 136 ; rejouer ce script après 136 ne la ramène pas
-- en arrière (marqueur : « Script 136 » dans la définition).
DO $rejeu$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_poste_legere_reglement_annoncer(text,uuid,bigint,text,text,numeric,text,bigint)')) LIKE '%Script 136%' THEN
        RAISE NOTICE 'cloud_poste_legere_reglement_annoncer : définition plus récente (script 136) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_legere_reglement_annoncer(p_certificat text, p_legere uuid, p_ref bigint, p_sens text, p_mode text,
    p_montant numeric, p_reference text, p_annule_ref bigint)
RETURNS TABLE (statut text, id uuid)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g reglement_legere; v_sens text; v_ref text := nullif(btrim(p_reference), '');
BEGIN
    SELECT * INTO g FROM reglement_legere x WHERE x.confrere = v_off AND x.poste_ref = p_ref;
    IF g.id IS NOT NULL THEN
        RETURN QUERY SELECT CASE WHEN g.declare_par = 'legere' THEN 'confirme' ELSE 'ok' END, g.id; RETURN;
    END IF;
    v_sens := CASE p_sens WHEN 'recu' THEN 'verse' WHEN 'verse' THEN 'recu' END;
    IF p_ref IS NULL OR p_ref <= 0 THEN RETURN QUERY SELECT 'reference'::text, NULL::uuid; RETURN; END IF;
    IF p_legere IS NULL OR NOT cloud_relation_legere_acceptee(v_off, p_legere) THEN RETURN QUERY SELECT 'relation'::text, NULL::uuid; RETURN; END IF;
    IF v_sens IS NULL THEN RETURN QUERY SELECT 'sens'::text, NULL::uuid; RETURN; END IF;
    IF p_mode IS NULL OR p_mode NOT IN ('especes', 'cheque', 'virement', 'autre') THEN RETURN QUERY SELECT 'mode'::text, NULL::uuid; RETURN; END IF;
    IF p_montant IS NULL OR p_montant <= 0 OR p_montant > 100000000 OR p_montant * 100 <> trunc(p_montant * 100) THEN
        RETURN QUERY SELECT 'montant'::text, NULL::uuid; RETURN;
    END IF;
    IF v_ref IS NOT NULL AND (char_length(v_ref) > 100 OR v_ref ~ '[<>\r\n]') THEN v_ref := left(regexp_replace(v_ref, '[<>\r\n]', ' ', 'g'), 100); END IF;
    -- Annulation locale d'un règlement : encore sans réponse au central, il y est retiré ; contesté, annulé ou jamais annoncé, rien à
    -- défaire (statut annule, aucun mouvement) ; confirmé, l'annulation est annoncée comme un règlement inverse, à confirmer.
    IF p_annule_ref IS NOT NULL THEN
        SELECT * INTO g FROM reglement_legere x WHERE x.confrere = v_off AND x.poste_ref = p_annule_ref FOR UPDATE;
        IF g.id IS NULL OR g.etat IN ('conteste', 'annule') THEN RETURN QUERY SELECT 'annule'::text, g.id; RETURN; END IF;
        IF g.etat = 'annonce' AND g.declare_par = 'equipee' THEN
            UPDATE reglement_legere x SET etat = 'annule', traite_le = now(), modifie_le = now() WHERE x.id = g.id;
            PERFORM cloud_journaliser(p_legere, NULL, 'legere_mouvement_annule', format('règlement de %s DA annulé par le confrère avant confirmation', to_char(g.montant, 'FM999999990.00')));
            RETURN QUERY SELECT 'annule'::text, g.id; RETURN;
        END IF;
        g := NULL;
    END IF;
    IF NOT cloud_legere_service_ouvert(p_legere, 'echanges') THEN RETURN QUERY SELECT 'service'::text, NULL::uuid; RETURN; END IF;
    -- Double déclaration : la légère a déjà déclaré ce règlement (même sens, même montant, sans réponse) : le règlement local le confirme
    SELECT * INTO g FROM reglement_legere x
    WHERE x.legere = p_legere AND x.confrere = v_off AND x.declare_par = 'legere' AND x.etat = 'annonce' AND x.sens = v_sens AND x.montant = p_montant
    ORDER BY x.declare_le LIMIT 1 FOR UPDATE;
    IF g.id IS NOT NULL THEN
        UPDATE reglement_legere x SET etat = 'confirme', poste_ref = p_ref, traite_le = now(), modifie_le = now() WHERE x.id = g.id;
        PERFORM cloud_journaliser(p_legere, NULL, 'legere_mouvement_confirme', format('règlement de %s DA confirmé par le confrère', to_char(p_montant, 'FM999999990.00')));
        PERFORM cloud_journaliser(v_off, p_certificat, 'legere_mouvement_confirme', format('règlement de %s DA de l''officine légère confirmé', to_char(p_montant, 'FM999999990.00')));
        RETURN QUERY SELECT 'confirme'::text, g.id; RETURN;
    END IF;
    INSERT INTO reglement_legere (legere, confrere, sens, mode, montant, reference, declare_par, poste_ref)
    VALUES (p_legere, v_off, v_sens, p_mode, p_montant, v_ref, 'equipee', p_ref) RETURNING * INTO g;
    PERFORM cloud_journaliser(p_legere, NULL, 'legere_reglement_annonce', format('règlement de %s DA annoncé par un confrère, à confirmer', to_char(p_montant, 'FM999999990.00')));
    PERFORM cloud_journaliser(v_off, p_certificat, 'legere_reglement_annonce', format('règlement de %s DA annoncé à une officine légère', to_char(p_montant, 'FM999999990.00')));
    RETURN QUERY SELECT 'ok'::text, g.id;
END $$;
$def$;
    END IF;
END $rejeu$;

-- Échange hors demande enregistré au poste avec une fiche reliée (p_sens vu du POSTE : donne, recu). Lignes : [{produit, num_enregistrement,
-- lot, peremption, quantite, prix}] (1 à 60 ; produit 1 à 200 caractères ; boîtes 1 à 100 000 ; prix 0 à 10 000 000 DA) ; valeur calculée
-- ici. Idempotent par (officine, p_ref). Statuts : ok, relation, service, sens, lignes, reference.
CREATE OR REPLACE FUNCTION cloud_poste_legere_echange_annoncer(p_certificat text, p_legere uuid, p_ref bigint, p_numero text, p_sens text, p_lignes jsonb)
RETURNS TABLE (statut text, id uuid)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_id uuid; v_sens text; v_lignes jsonb; v_valeur numeric(12,2); v_ok boolean;
BEGIN
    SELECT x.id INTO v_id FROM echange_legere x WHERE x.confrere = v_off AND x.poste_ref = p_ref;
    IF v_id IS NOT NULL THEN RETURN QUERY SELECT 'ok'::text, v_id; RETURN; END IF;
    v_sens := CASE p_sens WHEN 'donne' THEN 'recu' WHEN 'recu' THEN 'donne' END;
    IF p_ref IS NULL OR p_ref <= 0 OR (p_numero IS NOT NULL AND p_numero !~ '^ECH-[0-9]{4}-[0-9]{5,}$') THEN RETURN QUERY SELECT 'reference'::text, NULL::uuid; RETURN; END IF;
    IF p_legere IS NULL OR NOT cloud_relation_legere_acceptee(v_off, p_legere) THEN RETURN QUERY SELECT 'relation'::text, NULL::uuid; RETURN; END IF;
    IF NOT cloud_legere_service_ouvert(p_legere, 'echanges') THEN RETURN QUERY SELECT 'service'::text, NULL::uuid; RETURN; END IF;
    IF v_sens IS NULL THEN RETURN QUERY SELECT 'sens'::text, NULL::uuid; RETURN; END IF;
    v_ok := p_lignes IS NOT NULL AND jsonb_typeof(p_lignes) = 'array' AND jsonb_array_length(p_lignes) BETWEEN 1 AND 60
        AND NOT EXISTS (
            SELECT 1 FROM jsonb_array_elements(p_lignes) l
            WHERE jsonb_typeof(l) <> 'object' OR jsonb_typeof(l -> 'produit') IS DISTINCT FROM 'string'
               OR char_length(btrim(l ->> 'produit')) NOT BETWEEN 1 AND 200 OR (l ->> 'produit') ~ '[<>\r\n]'
               OR jsonb_typeof(l -> 'quantite') IS DISTINCT FROM 'number' OR jsonb_typeof(l -> 'prix') IS DISTINCT FROM 'number'
               OR (l ->> 'quantite')::numeric NOT BETWEEN 1 AND 100000 OR (l ->> 'quantite')::numeric <> trunc((l ->> 'quantite')::numeric)
               OR (l ->> 'prix')::numeric NOT BETWEEN 0 AND 10000000
               OR (l ? 'lot' AND jsonb_typeof(l -> 'lot') NOT IN ('string', 'null'))
               OR char_length(coalesce(l ->> 'lot', '')) > 40 OR coalesce(l ->> 'lot', '') ~ '[<>\r\n]'
               OR char_length(coalesce(l ->> 'num_enregistrement', '')) > 60 OR coalesce(l ->> 'num_enregistrement', '') ~ '[<>\r\n]'
               OR (l ->> 'peremption' IS NOT NULL AND (l ->> 'peremption') !~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}$'));
    IF NOT v_ok THEN RETURN QUERY SELECT 'lignes'::text, NULL::uuid; RETURN; END IF;
    SELECT jsonb_agg(jsonb_build_object('rang', n, 'produit', btrim(l ->> 'produit'), 'num_enregistrement', nullif(l ->> 'num_enregistrement', ''),
                                        'lot', nullif(l ->> 'lot', ''), 'peremption', l ->> 'peremption', 'quantite', (l ->> 'quantite')::int,
                                        'prix', round((l ->> 'prix')::numeric, 2)) ORDER BY n),
           sum((l ->> 'quantite')::int * round((l ->> 'prix')::numeric, 2))
      INTO v_lignes, v_valeur
      FROM jsonb_array_elements(p_lignes) WITH ORDINALITY AS a(l, n);
    INSERT INTO echange_legere (legere, confrere, sens, lignes, valeur, etat, origine, poste_ref, poste_numero, avis_essais)
    VALUES (p_legere, v_off, v_sens, v_lignes, v_valeur, 'annonce', 'poste', p_ref, p_numero, 0) RETURNING echange_legere.id INTO v_id;
    PERFORM cloud_journaliser(p_legere, NULL, 'legere_echange_annonce', format('échange hors demande de %s DA annoncé par un confrère, à confirmer', to_char(v_valeur, 'FM999999990.00')));
    PERFORM cloud_journaliser(v_off, p_certificat, 'legere_echange_annonce', format('échange %s annoncé à une officine légère (%s DA)', coalesce(p_numero, '?'), to_char(v_valeur, 'FM999999990.00')));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- Réponse du poste : confirmer (p_ref : règlement local qui l'enregistre) ou contester (raison) un règlement déclaré par la légère ;
-- contester la valeur d'une remise de la légère (échange « remise » valide de moins de 30 jours). Statuts : ok, inconnu, fige, decision,
-- raison, reference.
-- Garde de rejeu (revue du 2026-12-14) : définition remplacée par le script 134 (mouvements gelés après le passage au logiciel
-- complet) ; rejouer ce script après 134 ne la ramène pas en arrière (marqueur : « Script 134 » dans la définition).
DO $rejeu$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_poste_legere_traiter(text,text,uuid,text,text,bigint)')) LIKE '%Script 134%' THEN
        RAISE NOTICE 'cloud_poste_legere_traiter : définition plus récente (script 134) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_legere_traiter(p_certificat text, p_nature text, p_id uuid, p_decision text, p_raison text, p_ref bigint)
RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); g reglement_legere; e echange_legere; v_raison text := nullif(btrim(p_raison), '');
BEGIN
    IF p_decision = 'contester' AND (v_raison IS NULL OR char_length(v_raison) NOT BETWEEN 3 AND 300 OR v_raison ~ '[<>\r\n]') THEN RETURN 'raison'; END IF;
    IF p_nature = 'reglement' THEN
        SELECT * INTO g FROM reglement_legere x WHERE x.id = p_id AND x.confrere = v_off FOR UPDATE;
        IF g.id IS NULL THEN RETURN 'inconnu'; END IF;
        IF g.declare_par <> 'legere' OR p_decision IS NULL OR p_decision NOT IN ('confirmer', 'contester') THEN RETURN 'decision'; END IF;
        -- Renvoi d'une confirmation déjà prise (même règlement local) : ok
        IF g.etat = 'confirme' AND p_decision = 'confirmer' AND g.poste_ref = p_ref THEN RETURN 'ok'; END IF;
        IF g.etat = 'conteste' AND p_decision = 'contester' THEN RETURN 'ok'; END IF;
        IF g.etat <> 'annonce' THEN RETURN 'fige'; END IF;
        IF p_decision = 'confirmer' THEN
            IF p_ref IS NULL OR p_ref <= 0 OR EXISTS (SELECT 1 FROM reglement_legere x WHERE x.confrere = v_off AND x.poste_ref = p_ref) THEN RETURN 'reference'; END IF;
            UPDATE reglement_legere x SET etat = 'confirme', poste_ref = p_ref, traite_le = now(), modifie_le = now() WHERE x.id = p_id;
        ELSE
            UPDATE reglement_legere x SET etat = 'conteste', raison = v_raison, traite_le = now(), modifie_le = now() WHERE x.id = p_id;
        END IF;
        PERFORM cloud_journaliser(g.legere, NULL, CASE WHEN p_decision = 'confirmer' THEN 'legere_mouvement_confirme' ELSE 'legere_mouvement_conteste' END,
            format('règlement de %s DA %s par le confrère', to_char(g.montant, 'FM999999990.00'), CASE WHEN p_decision = 'confirmer' THEN 'confirmé' ELSE 'contesté' END));
        PERFORM cloud_journaliser(v_off, p_certificat, CASE WHEN p_decision = 'confirmer' THEN 'legere_mouvement_confirme' ELSE 'legere_mouvement_conteste' END,
            format('règlement de %s DA de l''officine légère %s', to_char(g.montant, 'FM999999990.00'), CASE WHEN p_decision = 'confirmer' THEN 'confirmé' ELSE 'contesté' END));
        RETURN 'ok';
    ELSIF p_nature = 'echange' THEN
        SELECT * INTO e FROM echange_legere x WHERE x.id = p_id AND x.confrere = v_off FOR UPDATE;
        IF e.id IS NULL THEN RETURN 'inconnu'; END IF;
        IF e.origine <> 'remise' OR p_decision IS DISTINCT FROM 'contester' THEN RETURN 'decision'; END IF;
        IF e.etat = 'contestee' THEN RETURN 'ok'; END IF;
        IF e.etat <> 'valide' OR e.echange_le < now() - interval '30 days' THEN RETURN 'fige'; END IF;
        UPDATE echange_legere x SET etat = 'contestee', conteste_raison = v_raison, conteste_le = now(), modifie_le = now() WHERE x.id = p_id;
        PERFORM cloud_journaliser(e.legere, NULL, 'legere_mouvement_conteste', format('valeur de la remise %s (%s DA) contestée par le confrère', coalesce(e.demande_numero, '?'), to_char(e.valeur, 'FM999999990.00')));
        PERFORM cloud_journaliser(v_off, p_certificat, 'legere_mouvement_conteste', format('valeur de la remise %s de l''officine légère contestée', coalesce(e.demande_numero, '?')));
        RETURN 'ok';
    END IF;
    RETURN 'decision';
END $$;
$def$;
    END IF;
END $rejeu$;

-- File du poste : règlements et échanges avec ses légères reliées modifiés depuis p_depuis (500 au plus, du plus ancien au plus récent).
-- Sens vu du POSTE. Remises de la légère : seulement celles de moins de 30 jours (contestables) ou déjà contestées. Aucun produit ici :
-- montant, n° DEM, état et raison seulement.
CREATE OR REPLACE FUNCTION cloud_poste_legere_mouvements(p_certificat text, p_depuis timestamptz)
RETURNS TABLE (nature text, id uuid, legere uuid, legere_nom text, sens text, mode text, montant numeric, reference text, declare_par text,
               etat text, raison text, poste_ref bigint, demande_numero text, declare_le timestamptz, modifie_le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
    SELECT * FROM (
        SELECT 'reglement'::text, g.id, g.legere, ol.nom, CASE g.sens WHEN 'recu' THEN 'verse' ELSE 'recu' END, g.mode, g.montant, g.reference,
               CASE g.declare_par WHEN 'equipee' THEN 'poste' ELSE 'legere' END, g.etat, g.raison, g.poste_ref, NULL::text, g.declare_le, g.modifie_le
        FROM reglement_legere g JOIN officine_legere ol ON ol.officine_id = g.legere
        WHERE g.confrere = v_off AND (p_depuis IS NULL OR g.modifie_le > p_depuis)
        UNION ALL
        SELECT 'echange', e.id, e.legere, ol.nom, CASE e.sens WHEN 'donne' THEN 'recu' ELSE 'donne' END, NULL, e.valeur, e.poste_numero,
               CASE e.origine WHEN 'poste' THEN 'poste' ELSE 'legere' END,
               CASE e.etat WHEN 'valide' THEN 'confirme' WHEN 'contestee' THEN 'conteste' ELSE e.etat END, e.conteste_raison, e.poste_ref,
               e.demande_numero, e.echange_le, e.modifie_le
        FROM echange_legere e JOIN officine_legere ol ON ol.officine_id = e.legere
        WHERE e.confrere = v_off AND (p_depuis IS NULL OR e.modifie_le > p_depuis)
          AND (e.origine = 'poste' OR e.etat = 'contestee' OR e.echange_le >= now() - interval '30 days')
    ) x
    ORDER BY 15, 2
    LIMIT 500;
END $$;

-- ---- 7. Courriels au titulaire léger ----
-- Remises seulement (les échanges annoncés par le poste ont leur propre courriel ci-dessous)
CREATE OR REPLACE FUNCTION cloud_legere_echanges_avis_a_envoyer(p_limite int)
RETURNS TABLE (echange_id uuid, email text, officine text, demande_numero text, valeur numeric, echange_le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    RETURN QUERY
    SELECT e.id, cd.email, coalesce(o.nom, f.libelle), e.demande_numero, e.valeur, e.echange_le
    FROM echange_legere e
    JOIN officine f ON f.id = e.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = e.confrere
    JOIN compte_officine x ON x.officine_id = e.legere AND x.retire_le IS NULL
    JOIN compte_distant cd ON cd.id = x.compte_id AND cd.actif AND cd.role = 'titulaire' AND cd.email IS NOT NULL
    WHERE e.origine = 'remise' AND e.sens = 'donne' AND e.avis_envoye_le IS NULL AND e.avis_essais < 3 AND e.avis_prochain <= now()
    ORDER BY e.echange_le, e.id
    LIMIT least(greatest(coalesce(p_limite, 50), 1), 200);
END $$;

-- Mouvements à annoncer au titulaire léger (p_limite : 1 à 200) : annoncé par un confrère (nature reglement_annonce ou echange_annonce :
-- à confirmer) ou règlement déclaré depuis son compte (reglement_declare : alerte H-S2). Montant, nom du confrère, sens vu de la légère.
CREATE OR REPLACE FUNCTION cloud_legere_mouvements_avis_a_envoyer(p_limite int)
RETURNS TABLE (mouvement_id uuid, nature text, email text, officine text, sens text, montant numeric, le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    RETURN QUERY
    SELECT * FROM (
        SELECT g.id, CASE g.declare_par WHEN 'equipee' THEN 'reglement_annonce' ELSE 'reglement_declare' END, cd.email,
               coalesce(o.nom, f.libelle), g.sens, g.montant, g.declare_le
        FROM reglement_legere g
        JOIN officine f ON f.id = g.confrere
        LEFT JOIN reseau_officine o ON o.officine_id = g.confrere
        JOIN compte_officine x ON x.officine_id = g.legere AND x.retire_le IS NULL
        JOIN compte_distant cd ON cd.id = x.compte_id AND cd.actif AND cd.role = 'titulaire' AND cd.email IS NOT NULL
        WHERE g.avis_envoye_le IS NULL AND g.avis_essais < 3 AND g.avis_prochain <= now()
          AND (g.declare_par = 'legere' OR g.etat = 'annonce')
        UNION ALL
        SELECT e.id, 'echange_annonce', cd.email, coalesce(o.nom, f.libelle), e.sens, e.valeur, e.echange_le
        FROM echange_legere e
        JOIN officine f ON f.id = e.confrere
        LEFT JOIN reseau_officine o ON o.officine_id = e.confrere
        JOIN compte_officine x ON x.officine_id = e.legere AND x.retire_le IS NULL
        JOIN compte_distant cd ON cd.id = x.compte_id AND cd.actif AND cd.role = 'titulaire' AND cd.email IS NOT NULL
        WHERE e.origine = 'poste' AND e.etat = 'annonce' AND e.avis_envoye_le IS NULL AND e.avis_essais < 3 AND e.avis_prochain <= now()
    ) a
    ORDER BY 7, 1
    LIMIT least(greatest(coalesce(p_limite, 50), 1), 200);
END $$;

CREATE OR REPLACE FUNCTION cloud_legere_mouvements_avis_noter(p_mouvement uuid, p_ok boolean) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_legere uuid; v_quoi text;
BEGIN
    IF p_ok IS NULL THEN RETURN; END IF;
    UPDATE reglement_legere x SET avis_essais = least(x.avis_essais + 1, 3), avis_prochain = now() + interval '15 minutes',
        avis_envoye_le = coalesce(x.avis_envoye_le, CASE WHEN p_ok THEN now() END)
    WHERE x.id = p_mouvement AND x.avis_envoye_le IS NULL RETURNING x.legere, 'règlement' INTO v_legere, v_quoi;
    IF v_legere IS NULL THEN
        UPDATE echange_legere x SET avis_essais = least(x.avis_essais + 1, 3), avis_prochain = now() + interval '15 minutes',
            avis_envoye_le = coalesce(x.avis_envoye_le, CASE WHEN p_ok THEN now() END)
        WHERE x.id = p_mouvement AND x.origine = 'poste' AND x.avis_envoye_le IS NULL RETURNING x.legere, 'échange' INTO v_legere, v_quoi;
    END IF;
    IF v_legere IS NULL THEN RETURN; END IF;
    PERFORM cloud_journaliser(v_legere, NULL, CASE WHEN p_ok THEN 'confrere_avis_courriel' ELSE 'confrere_avis_courriel_echec' END,
        format('courriel de %s %s', v_quoi, CASE WHEN p_ok THEN 'envoyé au titulaire' ELSE 'non envoyé' END));
END $$;

-- ---- 8. Droits ----
DO $droits_fonctions$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_legere_nom_officine(uuid)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_ecran_titulaire_legere_confreres(text,uuid)',
                             'cloud_ecran_titulaire_legere_reglement_declarer(text,text,uuid,uuid,text,text,numeric,text)',
                             'cloud_ecran_titulaire_legere_mouvement_traiter(text,text,uuid,text,uuid,text,text)',
                             'cloud_ecran_titulaire_legere_reglements(text,uuid,uuid,text,date,date,integer,integer)',
                             'cloud_ecran_titulaire_legere_a_confirmer(text,uuid)',
                             'cloud_ecran_titulaire_legere_balance(text,uuid,date,date,integer,integer)',
                             'cloud_ecran_titulaire_legere_echanges(text,uuid,uuid,text,date,date,integer,integer)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_poste_legere_reglement_annoncer(text,uuid,bigint,text,text,numeric,text,bigint)',
                             'cloud_poste_legere_echange_annoncer(text,uuid,bigint,text,text,jsonb)',
                             'cloud_poste_legere_traiter(text,text,uuid,text,text,bigint)',
                             'cloud_poste_legere_mouvements(text,timestamptz)',
                             'cloud_legere_echanges_avis_a_envoyer(integer)',
                             'cloud_legere_mouvements_avis_a_envoyer(integer)', 'cloud_legere_mouvements_avis_noter(uuid,boolean)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f);
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_legere_nom_officine(uuid) IS 'Lot 6 H2-4 (script 124) : nom d''une officine (réseau, légère ou libellé) pour le journal et les courriels ; interne.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_confreres(text, uuid) IS 'Lot 6 H2-4 (script 124) : confrères équipés reliés (relation acceptée) de l''officine légère, pour déclarer un règlement.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_reglement_declarer(text, text, uuid, uuid, text, text, numeric, text) IS 'Lot 6 H2-4 (script 124) : règlement déclaré par le titulaire léger (code « echange ») ; à confirmer par le confrère.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_mouvement_traiter(text, text, uuid, text, uuid, text, text) IS 'Lot 6 H2-4 (script 124) : le titulaire léger confirme (code), conteste (raison) ou annule (le sien, sans réponse) un règlement ou un échange hors demande.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_reglements(text, uuid, uuid, text, date, date, integer, integer) IS 'Lot 6 H2-4 (script 124) : règlements de l''officine légère (paginés, filtres confrère, état, période).';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_a_confirmer(text, uuid) IS 'Lot 6 H2-4 (script 124) : nombre de règlements et d''échanges annoncés par un confrère, à confirmer par la légère.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_balance(text, uuid, date, date, integer, integer) IS 'Lot 6 H2-3 (123), H2-4 (124) : balance par confrère (échanges, argent, à confirmer ; solde des mouvements confirmés).';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_echanges(text, uuid, uuid, text, date, date, integer, integer) IS 'Lot 6 H2-3 (123), H2-4 (124) : historique des échanges et règlements de l''officine légère avec le solde après chaque ligne.';
COMMENT ON FUNCTION cloud_poste_legere_reglement_annoncer(text, uuid, bigint, text, text, numeric, text, bigint) IS 'Lot 6 H2-4 (script 124) : règlement du poste avec une officine légère reliée (idempotent) ; double déclaration confirmée ; annulation avant réponse.';
COMMENT ON FUNCTION cloud_poste_legere_echange_annoncer(text, uuid, bigint, text, text, jsonb) IS 'Lot 6 H2-4 (script 124) : échange hors demande du poste avec une officine légère reliée (idempotent), à confirmer par la légère.';
COMMENT ON FUNCTION cloud_poste_legere_traiter(text, text, uuid, text, text, bigint) IS 'Lot 6 H2-4 (script 124) : le poste confirme ou conteste un règlement de la légère, ou conteste la valeur d''une remise (30 jours).';
COMMENT ON FUNCTION cloud_poste_legere_mouvements(text, timestamptz) IS 'Lot 6 H2-4 (script 124) : règlements et échanges du poste avec ses légères reliées modifiés depuis un curseur (sens vu du poste) ; sans produit.';
COMMENT ON FUNCTION cloud_legere_echanges_avis_a_envoyer(integer) IS 'Lot 6 H2-3 (123), H2-4 (124) : courriels de remise à envoyer au titulaire léger (remises seulement) ; aucun produit ni patient.';
COMMENT ON FUNCTION cloud_legere_mouvements_avis_a_envoyer(integer) IS 'Lot 6 H2-4 (script 124) : courriels au titulaire léger (mouvement annoncé par un confrère, règlement déclaré depuis son compte) ; montant et confrère seulement.';
COMMENT ON FUNCTION cloud_legere_mouvements_avis_noter(uuid, boolean) IS 'Lot 6 H2-4 (script 124) : envoi ou échec d''un courriel de mouvement (3 essais au plus) ; journal sans adresse.';
