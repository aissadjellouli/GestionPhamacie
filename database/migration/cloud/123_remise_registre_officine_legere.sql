-- =====================================================================
-- 123 -- Lot 6 H2-3 : remise par une officine légère et registre de ses échanges au central (« go all H2 » du titulaire du 2026-12-11 ;
--        plan docs/plan-confreres-hors-tracodex.md, sections 2.5 et 2.6 ; Q2, Q3, Q8 et Q13 validées).
-- Prérequis : 001 à 122 (109 : demandes entre officines ; 121 : relations ; 122 : réponse de la légère).
--   * Remise (cloud_ecran_titulaire_legere_demande_remettre, écrans du titulaire léger) : pour une demande ACCEPTÉE par la légère, chaque
--     ligne accordée est remise en entier avec son n° de lot, sa péremption (future) et le prix par boîte fixé par la légère (Q3 : valeur
--     fixée par l'officine qui donne, montrée à l'autre, contestable). CODE de l'action « echange » exigé (Q2 : ce qui engage le solde
--     demande un code). Contrôles du 109 (cloud_confrere_remise) ; relation acceptée et service « echanges » ouvert exigés. La demande
--     passe « remise » : l'officine équipée la reçoit par la relève comme celle d'un confrère du groupe (réception pré-remplie, la boîte
--     fait foi). Une ligne « donné » entre au registre de la légère.
--   * Registre (table echange_legere, aucun droit direct, RLS) : une ligne par échange de la légère avec une officine équipée reliée : date,
--     confrère, sens (donné ou reçu, vu de la légère), n° DEM, lignes (produit, n° d'enregistrement, lot, péremption, boîtes, prix par
--     boîte), valeur, état (valide ou contestée, avec la raison). Gardé tant que l'officine est inscrite (Q13 ; purge après résiliation à
--     écrire avec l'avis du juriste). Aucun stock ne bouge chez la légère.
--   * Lectures du titulaire léger : cloud_ecran_titulaire_legere_echanges (historique paginé, filtres confrère, sens et période ; solde
--     après chaque ligne, par confrère), cloud_ecran_titulaire_legere_echange (un échange, pour la page imprimable, Q8),
--     cloud_ecran_titulaire_legere_balance (par confrère : donné, reçu et contesté sur la période, solde à la fin de la période).
--     Solde = valeur des échanges VALIDES donnés moins reçus : positif, le confrère doit à la légère ; une ligne contestée est montrée à part.
--   * Courriel au titulaire léger après chaque remise (H-S2 : alerte si ce n'est pas lui) : cloud_legere_echanges_avis_a_envoyer et
--     cloud_legere_echanges_avis_noter (API du central) ; n° DEM, nom du confrère et valeur ; AUCUN produit ni patient ; 3 essais au plus.
--   * Journal : cloud_journaliser des deux officines (n° DEM, nombre de lots ; sans produit) ; journal de sécurité pour la remise
--     (cloud_ecran_noter_action) ; journal des accès pour chaque lecture.
-- Aucune fonction existante n'est redéfinie. Gardes de rejeu (2026-12-11) : _echanges, _balance et l'avis de remise, redéfinis par le
-- script 124, ne sont pas ramenés en arrière quand ce script est rejoué après 124. Idempotent. Retour : retour/123_remise_registre_officine_legere_retour.sql (le registre est
-- PERDU ; les remises déjà faites restent dans demande_officine).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.demande_legere_avis') IS NULL OR to_regprocedure('public.cloud_confrere_remise(jsonb,jsonb)') IS NULL
       OR to_regprocedure('public.cloud_relation_legere_acceptee(uuid,uuid)') IS NULL OR to_regprocedure('public.cloud_ecran_controler_code(bigint,text,text)') IS NULL THEN
        RAISE EXCEPTION 'Script central 123 : passer d''abord les scripts 001 à 122. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Registre des échanges de la légère ----
CREATE TABLE IF NOT EXISTS echange_legere (
    id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    legere          uuid        NOT NULL REFERENCES officine (id),
    confrere        uuid        NOT NULL REFERENCES officine (id),
    sens            text        NOT NULL,
    demande_id      uuid,
    demande_numero  text,
    lignes          jsonb       NOT NULL,
    valeur          numeric(12,2) NOT NULL,
    etat            text        NOT NULL DEFAULT 'valide',
    conteste_raison text,
    conteste_le     timestamptz,
    echange_le      timestamptz NOT NULL DEFAULT now(),
    avis_essais     integer     NOT NULL DEFAULT 0,
    avis_prochain   timestamptz NOT NULL DEFAULT now(),
    avis_envoye_le  timestamptz
);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_legere_sens' AND conrelid = 'echange_legere'::regclass) THEN
        ALTER TABLE echange_legere ADD CONSTRAINT ck_echange_legere_sens CHECK (sens IN ('donne', 'recu'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_legere_etat' AND conrelid = 'echange_legere'::regclass) THEN
        ALTER TABLE echange_legere ADD CONSTRAINT ck_echange_legere_etat CHECK (etat IN ('valide', 'contestee'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_legere_contestation' AND conrelid = 'echange_legere'::regclass) THEN
        ALTER TABLE echange_legere ADD CONSTRAINT ck_echange_legere_contestation
            CHECK ((etat = 'contestee') = (conteste_raison IS NOT NULL AND conteste_le IS NOT NULL));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_legere_valeur' AND conrelid = 'echange_legere'::regclass) THEN
        ALTER TABLE echange_legere ADD CONSTRAINT ck_echange_legere_valeur CHECK (valeur >= 0);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_legere_lignes' AND conrelid = 'echange_legere'::regclass) THEN
        ALTER TABLE echange_legere ADD CONSTRAINT ck_echange_legere_lignes CHECK (jsonb_typeof(lignes) = 'array' AND jsonb_array_length(lignes) BETWEEN 1 AND 60);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_echange_legere_avis_essais' AND conrelid = 'echange_legere'::regclass) THEN
        ALTER TABLE echange_legere ADD CONSTRAINT ck_echange_legere_avis_essais CHECK (avis_essais BETWEEN 0 AND 3);
    END IF;
END $garde$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_echange_legere_demande ON echange_legere (demande_id) WHERE demande_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_echange_legere_legere ON echange_legere (legere, echange_le DESC);
CREATE INDEX IF NOT EXISTS ix_echange_legere_avis ON echange_legere (avis_prochain) WHERE avis_envoye_le IS NULL;
COMMENT ON TABLE echange_legere IS 'Lot 6 H2-3 (script 123) : registre des échanges d''une officine légère avec ses confrères équipés reliés (sens vu de la légère, lignes, valeur, contestation) ; aucun droit direct.';

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE echange_legere ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON echange_legere FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON echange_legere FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- ---- 2. Interne : prix par boîte de chaque ligne accordée ----
-- Entrée : [{rang, prix}] ; chaque rang accordé (quantité > 0) une fois et lui seul ; prix nombre de 0,01 à 999 999,99 DA, 2 décimales
-- au plus. Sortie : [{rang, prix}] ; NULL si invalide.
CREATE OR REPLACE FUNCTION cloud_legere_prix_remise(p_accordees jsonb, p jsonb) RETURNS jsonb
LANGUAGE plpgsql IMMUTABLE SET search_path = public, pg_temp AS $$
DECLARE a jsonb; e jsonb; v numeric; r jsonb := '[]'::jsonb;
BEGIN
    IF p IS NULL OR jsonb_typeof(p) <> 'array' OR p_accordees IS NULL THEN RETURN NULL; END IF;
    IF (SELECT count(*) FROM jsonb_array_elements(p)) <> (SELECT count(*) FROM jsonb_array_elements(p_accordees) x WHERE (x ->> 'quantite')::int > 0) THEN
        RETURN NULL;
    END IF;
    FOR a IN SELECT x FROM jsonb_array_elements(p_accordees) x WHERE (x ->> 'quantite')::int > 0 LOOP
        SELECT x INTO e FROM jsonb_array_elements(p) x WHERE x ->> 'rang' = a ->> 'rang';
        IF e IS NULL OR jsonb_typeof(e -> 'prix') IS DISTINCT FROM 'number' THEN RETURN NULL; END IF;
        v := (e ->> 'prix')::numeric;
        IF v < 0.01 OR v > 999999.99 OR v * 100 <> trunc(v * 100) THEN RETURN NULL; END IF;
        r := r || jsonb_build_array(jsonb_build_object('rang', (a ->> 'rang')::int, 'prix', v));
    END LOOP;
    RETURN r;
END $$;

-- ---- 3. Remise par le titulaire léger (code « echange ») ----
-- Statuts : ok, refuse (pas son officine ou pas légère), inconnue, service, expiree, fige (pas acceptée : déjà remise, refusée, close),
-- relation (relation plus acceptée), lots (lots, péremption à venir, boîtes accordées en entier), prix, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demande_remettre(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid,
    p_demande uuid, p_lots jsonb, p_prix jsonb) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE t record; d demande_officine; r text; v_r jsonb; v_p jsonb; v_lignes jsonb; v_valeur numeric(12,2); v_confrere text;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_demande_remise');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN 'refuse'; END IF;
    PERFORM cloud_confrere_expirer();
    SELECT * INTO d FROM demande_officine x WHERE x.id = p_demande AND x.destinataire = p_officine FOR UPDATE;
    r := CASE WHEN d.id IS NULL THEN 'inconnue'
              WHEN NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN 'service'
              WHEN d.etat = 'expiree' THEN 'expiree'
              WHEN d.etat <> 'acceptee' THEN 'fige'
              WHEN NOT cloud_relation_legere_acceptee(d.emettrice, p_officine) THEN 'relation' END;
    IF r IS NULL THEN
        v_r := cloud_confrere_remise(d.reponse, p_lots);
        IF v_r IS NULL THEN r := 'lots'; END IF;
    END IF;
    IF r IS NULL THEN
        v_p := cloud_legere_prix_remise(d.reponse, p_prix);
        IF v_p IS NULL THEN r := 'prix'; END IF;
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_demande_remise', 'refus', r);
        RETURN r;
    END IF;
    r := cloud_ecran_controler_code(t.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, 'legere_demande_remise', 'refus', r, NULL);
        RETURN r;
    END IF;
    -- Lignes du registre : un élément par lot remis, avec le produit de la demande et le prix par boîte de sa ligne
    SELECT jsonb_agg(jsonb_build_object('rang', (x ->> 'rang')::int, 'produit', l ->> 'produit', 'num_enregistrement', l ->> 'num_enregistrement',
                                        'lot', x ->> 'lot', 'peremption', x ->> 'peremption', 'quantite', (x ->> 'quantite')::int,
                                        'prix', (p ->> 'prix')::numeric) ORDER BY (x ->> 'rang')::int, x ->> 'lot'),
           sum((x ->> 'quantite')::int * (p ->> 'prix')::numeric)
      INTO v_lignes, v_valeur
      FROM jsonb_array_elements(v_r) x
      JOIN jsonb_array_elements(d.lignes) l ON l ->> 'rang' = x ->> 'rang'
      JOIN jsonb_array_elements(v_p) p ON p ->> 'rang' = x ->> 'rang';
    UPDATE demande_officine x SET etat = 'remise', remise = v_r, modifie_le = now() WHERE x.id = p_demande;
    INSERT INTO echange_legere (legere, confrere, sens, demande_id, demande_numero, lignes, valeur)
    VALUES (p_officine, d.emettrice, 'donne', d.id, d.numero, v_lignes, v_valeur);
    SELECT coalesce(o.nom, f.libelle) INTO v_confrere FROM officine f LEFT JOIN reseau_officine o ON o.officine_id = f.id WHERE f.id = d.emettrice;
    PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, 'legere_demande_remise', 'ok', 'demande:' || lower(d.numero),
        format('demande %s remise à %s par le titulaire de l''officine légère (%s lot(s), valeur %s DA)', d.numero, v_confrere,
               jsonb_array_length(v_r), to_char(v_valeur, 'FM999999990.00')));
    PERFORM cloud_journaliser(p_officine, NULL, 'confrere_demande_remise', format('demande %s remise (%s lot(s))', d.numero, jsonb_array_length(v_r)));
    PERFORM cloud_journaliser(d.emettrice, NULL, 'confrere_demande_remise', format('demande %s remise par le confrère', d.numero));
    RETURN 'ok';
END $$;

-- ---- 4. Lectures du titulaire léger ----
-- Historique (filtres : confrère, sens « donne » ou « recu », période du/au en jours d'Algérie ; page de 10 à 100), du plus récent au
-- plus ancien. solde_apres : solde avec ce confrère après la ligne (échanges valides seulement ; donné +, reçu −). Le registre reste
-- lisible service fermé (historique de l'officine) ; seules les écritures exigent le service ouvert.
-- Garde de rejeu (2026-12-11) : définition remplacée par le script 124 (règlements et échanges hors demande) ; rejouer ce script
-- après 124 ne la ramène pas en arrière.
DO $rejeu$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_legere_echanges(text,uuid,uuid,text,date,date,integer,integer)')) LIKE '%Script 139%' OR (SELECT p.prosrc FROM pg_proc p WHERE p.oid = to_regprocedure('public.cloud_ecran_titulaire_legere_echanges(text,uuid,uuid,text,date,date,integer,integer)')) LIKE '%reglement_legere%' THEN
        RAISE NOTICE 'cloud_ecran_titulaire_legere_echanges : définition plus récente (script 124) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_echanges(p_empreinte_jeton text, p_officine uuid, p_confrere uuid, p_sens text,
    p_du date, p_au date, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, echange_le timestamptz, confrere uuid, officine text, wilaya_code text, wilaya text, sens text,
               demande_numero text, boites bigint, valeur numeric, etat text, conteste_raison text, solde_apres numeric)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_echanges');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    WITH s AS (
        SELECT e.*, sum(CASE WHEN e.etat <> 'valide' THEN 0 WHEN e.sens = 'donne' THEN e.valeur ELSE -e.valeur END)
                        OVER (PARTITION BY e.confrere ORDER BY e.echange_le, e.id) AS solde
        FROM echange_legere e WHERE e.legere = p_officine
    )
    SELECT count(*) OVER (), s.id, s.echange_le, s.confrere, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, s.sens, s.demande_numero,
           (SELECT coalesce(sum((x ->> 'quantite')::int), 0) FROM jsonb_array_elements(s.lignes) x), s.valeur, s.etat, s.conteste_raison, s.solde
    FROM s
    JOIN officine f ON f.id = s.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = s.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE (p_confrere IS NULL OR s.confrere = p_confrere) AND (p_sens IS NULL OR s.sens = p_sens)
      AND (p_du IS NULL OR (s.echange_le AT TIME ZONE 'Africa/Algiers')::date >= p_du)
      AND (p_au IS NULL OR (s.echange_le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
    ORDER BY s.echange_le DESC, s.id DESC
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def$;
    END IF;
END $rejeu$;

-- Un échange (page imprimable, Q8) : les deux officines (la légère : nom, adresse, commune, wilaya, téléphone, n° d'agrément ; le confrère :
-- nom, commune, wilaya, téléphone), lignes, valeur, état. Rien si l'échange n'est pas de SON officine.
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_legere_echange(text,uuid,uuid)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_titulaire_legere_echange : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_echange(p_empreinte_jeton text, p_officine uuid, p_echange uuid)
RETURNS TABLE (id uuid, echange_le timestamptz, sens text, demande_numero text, lignes jsonb, valeur numeric, etat text, conteste_raison text,
               legere_nom text, legere_adresse text, legere_commune text, legere_wilaya_code text, legere_wilaya text, legere_telephone text,
               legere_agrement text, officine text, commune text, wilaya_code text, wilaya text, confrere_telephone text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_echange');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    SELECT e.id, e.echange_le, e.sens, e.demande_numero, e.lignes, e.valeur, e.etat, e.conteste_raison,
           ol.nom, ol.adresse, rc.nom, ol.wilaya_code, wl.nom, ol.telephone, fl.agrement_numero,
           coalesce(o.nom, f.libelle), o.commune, o.wilaya_code, w.nom, o.telephone
    FROM echange_legere e
    JOIN officine fl ON fl.id = e.legere
    JOIN officine_legere ol ON ol.officine_id = e.legere
    LEFT JOIN ref_commune rc ON rc.id = ol.commune_id
    LEFT JOIN ref_wilaya wl ON wl.code = ol.wilaya_code
    JOIN officine f ON f.id = e.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = e.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE e.id = p_echange AND e.legere = p_officine;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Balance par confrère (période du/au en jours d'Algérie ; page de 10 à 100) : donné, reçu et contesté sur la période ; solde à la fin
-- de la période (échanges valides depuis le début). Confrères avec au moins un échange, solde le plus grand (en valeur absolue) d'abord.
-- Garde de rejeu (2026-12-11) : définition remplacée par le script 124 (règlements et échanges hors demande) ; rejouer ce script
-- après 124 ne la ramène pas en arrière.
DO $rejeu$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_legere_balance(text,uuid,date,date,integer,integer)')) LIKE '%Script 139%' OR (SELECT p.prosrc FROM pg_proc p WHERE p.oid = to_regprocedure('public.cloud_ecran_titulaire_legere_balance(text,uuid,date,date,integer,integer)')) LIKE '%reglement_legere%' THEN
        RAISE NOTICE 'cloud_ecran_titulaire_legere_balance : définition plus récente (script 124) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_balance(p_empreinte_jeton text, p_officine uuid, p_du date, p_au date, p_page int, p_taille int)
RETURNS TABLE (total bigint, confrere uuid, officine text, wilaya_code text, wilaya text, donne numeric, recu numeric, contestee numeric,
               echanges bigint, solde numeric)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_balance');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY
    WITH e AS (
        SELECT x.*, (x.echange_le AT TIME ZONE 'Africa/Algiers')::date AS jour FROM echange_legere x
        WHERE x.legere = p_officine AND (p_au IS NULL OR (x.echange_le AT TIME ZONE 'Africa/Algiers')::date <= p_au)
    ), b AS (
        SELECT e.confrere,
               coalesce(sum(e.valeur) FILTER (WHERE e.etat = 'valide' AND e.sens = 'donne' AND (p_du IS NULL OR e.jour >= p_du)), 0) AS donne,
               coalesce(sum(e.valeur) FILTER (WHERE e.etat = 'valide' AND e.sens = 'recu' AND (p_du IS NULL OR e.jour >= p_du)), 0) AS recu,
               coalesce(sum(e.valeur) FILTER (WHERE e.etat = 'contestee' AND (p_du IS NULL OR e.jour >= p_du)), 0) AS contestee,
               count(*) FILTER (WHERE p_du IS NULL OR e.jour >= p_du) AS echanges,
               coalesce(sum(CASE WHEN e.etat <> 'valide' THEN 0 WHEN e.sens = 'donne' THEN e.valeur ELSE -e.valeur END), 0) AS solde
        FROM e GROUP BY e.confrere
    )
    SELECT count(*) OVER (), b.confrere, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, b.donne, b.recu, b.contestee, b.echanges, b.solde
    FROM b
    JOIN officine f ON f.id = b.confrere
    LEFT JOIN reseau_officine o ON o.officine_id = b.confrere
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    ORDER BY abs(b.solde) DESC, coalesce(o.nom, f.libelle), b.confrere
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def$;
    END IF;
END $rejeu$;

-- ---- 5. Courriel au titulaire léger après une remise (API du central) ----
-- Avis à envoyer (p_limite : 1 à 200) : remises de la légère pas encore annoncées (ni envoyé, ni 3 essais, ni essai il y a moins de
-- 15 minutes). Adresse du titulaire (compte actif rattaché) ; n° DEM, nom du confrère, valeur ; JAMAIS de produit ni de patient.
-- Garde de rejeu (2026-12-11) : définition remplacée par le script 124 (règlements et échanges hors demande) ; rejouer ce script
-- après 124 ne la ramène pas en arrière.
DO $rejeu$ BEGIN
    IF (SELECT p.prosrc FROM pg_proc p WHERE p.oid = to_regprocedure('public.cloud_legere_echanges_avis_a_envoyer(integer)')) LIKE '%origine%' THEN
        RAISE NOTICE 'cloud_legere_echanges_avis_a_envoyer : définition plus récente (script 124) gardée';
    ELSE
        EXECUTE $def$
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
    WHERE e.sens = 'donne' AND e.avis_envoye_le IS NULL AND e.avis_essais < 3 AND e.avis_prochain <= now()
    ORDER BY e.echange_le, e.id
    LIMIT least(greatest(coalesce(p_limite, 50), 1), 200);
END $$
$def$;
    END IF;
END $rejeu$;

-- Envoi (p_ok) ou échec : envoi noté une fois ; échec compté (3 essais au plus, prochain dans 15 minutes). Journal de la légère (n° DEM,
-- jamais l'adresse). Rien pour un échange inconnu.
CREATE OR REPLACE FUNCTION cloud_legere_echanges_avis_noter(p_echange uuid, p_ok boolean) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE e echange_legere;
BEGIN
    IF p_ok IS NULL THEN RETURN; END IF;
    UPDATE echange_legere x SET avis_essais = least(x.avis_essais + 1, 3), avis_prochain = now() + interval '15 minutes',
        avis_envoye_le = coalesce(x.avis_envoye_le, CASE WHEN p_ok THEN now() END)
    WHERE x.id = p_echange AND x.avis_envoye_le IS NULL RETURNING * INTO e;
    IF e.id IS NULL THEN RETURN; END IF;
    PERFORM cloud_journaliser(e.legere, NULL, CASE WHEN p_ok THEN 'confrere_avis_courriel' ELSE 'confrere_avis_courriel_echec' END,
        format('courriel de remise de la demande %s %s', coalesce(e.demande_numero, '?'), CASE WHEN p_ok THEN 'envoyé au titulaire' ELSE 'non envoyé' END));
END $$;

-- ---- 6. Droits : rien pour PUBLIC ; internes à personne ; écrans au rôle des écrans ; courriels à l'API du central ----
DO $droits_fonctions$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_legere_prix_remise(jsonb,jsonb)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_ecran_titulaire_legere_demande_remettre(text,text,uuid,uuid,jsonb,jsonb)',
                             'cloud_ecran_titulaire_legere_echanges(text,uuid,uuid,text,date,date,integer,integer)',
                             'cloud_ecran_titulaire_legere_echange(text,uuid,uuid)',
                             'cloud_ecran_titulaire_legere_balance(text,uuid,date,date,integer,integer)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_legere_echanges_avis_a_envoyer(integer)', 'cloud_legere_echanges_avis_noter(uuid,boolean)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f);
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_legere_prix_remise(jsonb, jsonb) IS 'Lot 6 H2-3 (script 123) : prix par boîte de chaque ligne accordée (0,01 à 999 999,99 DA) ; interne.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_demande_remettre(text, text, uuid, uuid, jsonb, jsonb) IS 'Lot 6 H2-3 (script 123) : remise d''une demande acceptée par le titulaire léger (lots, péremptions, prix par boîte), code « echange » ; ligne « donné » au registre.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_echanges(text, uuid, uuid, text, date, date, integer, integer) IS 'Lot 6 H2-3 (script 123) : historique des échanges de l''officine légère (paginé, filtres) avec le solde par confrère après chaque ligne.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_echange(text, uuid, uuid) IS 'Lot 6 H2-3 (script 123) : un échange de l''officine légère avec les deux officines, pour la page imprimable (Q8).';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_balance(text, uuid, date, date, integer, integer) IS 'Lot 6 H2-3 (script 123) : balance par confrère (donné, reçu, contesté sur la période ; solde à la fin de la période).';
COMMENT ON FUNCTION cloud_legere_echanges_avis_a_envoyer(integer) IS 'Lot 6 H2-3 (script 123) : courriels de remise à envoyer au titulaire léger (n° DEM, confrère, valeur) ; aucun produit ni patient.';
COMMENT ON FUNCTION cloud_legere_echanges_avis_noter(uuid, boolean) IS 'Lot 6 H2-3 (script 123) : envoi ou échec du courriel de remise (3 essais au plus) ; journal sans adresse.';
