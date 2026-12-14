-- =====================================================================
-- 121 -- Lot 6 H2-1 : mise en relation d'une officine équipée avec une officine légère (« go all H2 » du titulaire du 2026-12-11 ;
--        plan docs/plan-confreres-hors-tracodex.md, Q1 (a) et Q2 validées, BH2 et BH3 acceptées avec leurs compensations).
-- Prérequis : 001 à 120 (109 : demandes entre officines ; 110 : version légère ; 032 et 065 : écrans du titulaire et codes).
--   * relation_legere : une relation entre UNE officine équipée et UNE officine légère ; états demandee → acceptee | refusee | retiree,
--     acceptee → retiree. Une seule relation ouverte (demandee ou acceptee) par paire. Aucun droit direct.
--   * Poste de l'équipée (certificat seulement) :
--       - cloud_poste_relation_demander : demande par le n° d'agrément EXACT (espaces et casse ignorés). Réponse « envoyee » ou
--         « non_trouvee », la même si l'officine n'existe pas, n'est pas légère, est suspendue ou n'a pas le service « echanges »
--         (aucune énumération, aucun annuaire) ; « deja_reliee » seulement si la relation est déjà acceptée ; 10 essais au plus par jour
--         (jour d'Algérie) et par officine équipée, comptés au journal de sécurité ;
--       - cloud_poste_relation_retirer : retrait par l'équipée (demande en attente ou relation acceptée) ;
--       - cloud_poste_relations : relations de l'équipée (l'identité de la légère n'est rendue qu'une fois la relation acceptée).
--   * Écrans du titulaire léger (pharma_cloud_ecrans, droit « consulter » sur SON officine légère) :
--       - cloud_ecran_titulaire_legere_relations : liste paginée et filtrée (état) ; nom, wilaya, commune et téléphone de l'équipée ;
--       - cloud_ecran_titulaire_legere_relation_repondre : accepter (CODE, Q2) ou refuser (sans code) une demande ;
--       - cloud_ecran_titulaire_legere_relation_retirer : retrait d'une relation acceptée (CODE, Q2).
--     Service « echanges » (cloud_legere_service_ouvert) exigé pour lire et répondre ; le retrait reste permis service fermé (il réduit
--     l'exposition).
--   * Retrait (des deux côtés) : demandes ouvertes (envoyées ou acceptées) entre les deux officines, dans les deux sens, annulées avec la
--     raison « Relation retirée ».
--   * Demandes (109 redéfinies) : cloud_poste_confrere_officines rend aussi les légères reliées (colonne « relation » : groupe ou legere) ;
--     cloud_poste_confrere_demander accepte une légère reliée (statuts « relation » : pas de relation acceptée, « service_ferme » :
--     service « echanges » de la légère fermé) ; cloud_poste_confrere_file lit le nom, le téléphone et la wilaya d'une légère dans
--     officine_legere. Psychotropes : refusés par le poste vers une légère (le central n'a pas encore de référentiel : sous-lot H2-0).
--   * Journal : cloud_journaliser des deux officines à chaque étape (sans nom d'officine ni d'employé) ; journal des accès pour chaque
--     lecture et écriture du titulaire léger ; journal de sécurité (cloud_ecran_noter_action) pour l'acceptation et le retrait.
-- Idempotent. Retour : retour/121_relations_officine_legere_retour.sql (refusé s'il existe une relation, sauf forçage).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.demande_officine') IS NULL OR to_regclass('public.officine_legere') IS NULL
       OR to_regprocedure('public.cloud_legere_service_ouvert(uuid,text)') IS NULL
       OR to_regprocedure('public.cloud_ecran_ouvrir_titulaire(text,uuid,text,text)') IS NULL
       OR to_regprocedure('public.cloud_noter_contact()') IS NULL THEN
        RAISE EXCEPTION 'Script central 121 : passer d''abord les scripts 001 à 120. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Table des relations ----
CREATE TABLE IF NOT EXISTS relation_legere (
    id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    equipee         uuid        NOT NULL REFERENCES officine (id),
    legere          uuid        NOT NULL REFERENCES officine (id),
    etat            text        NOT NULL DEFAULT 'demandee',
    demandee_le     timestamptz NOT NULL DEFAULT now(),
    repondue_le     timestamptz,
    repondue_par    uuid        REFERENCES compte_distant (id),
    retiree_le      timestamptz,
    retiree_par     text,
    retiree_compte  uuid        REFERENCES compte_distant (id),
    modifie_le      timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_relation_legere_deux_officines CHECK (equipee <> legere)
);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_relation_legere_etat' AND conrelid = 'relation_legere'::regclass) THEN
        ALTER TABLE relation_legere ADD CONSTRAINT ck_relation_legere_etat CHECK (etat IN ('demandee', 'acceptee', 'refusee', 'retiree'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_relation_legere_retrait' AND conrelid = 'relation_legere'::regclass) THEN
        ALTER TABLE relation_legere ADD CONSTRAINT ck_relation_legere_retrait
            CHECK ((etat = 'retiree') = (retiree_le IS NOT NULL) AND (retiree_par IS NULL OR retiree_par IN ('equipee', 'legere'))
                   AND (etat <> 'retiree' OR retiree_par IS NOT NULL));
    END IF;
END $garde$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_relation_legere_ouverte ON relation_legere (equipee, legere) WHERE etat IN ('demandee', 'acceptee');
CREATE INDEX IF NOT EXISTS ix_relation_legere_legere ON relation_legere (legere, etat, modifie_le);
CREATE INDEX IF NOT EXISTS ix_relation_legere_equipee ON relation_legere (equipee, modifie_le);
COMMENT ON TABLE relation_legere IS 'Lot 6 H2-1 (script 121) : mise en relation d''une officine équipée avec une officine légère (demandée par le poste, acceptée par le titulaire léger avec un code) ; aucun droit direct.';

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE relation_legere ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON relation_legere FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON relation_legere FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- ---- 2. Fonctions internes (jamais accordées) ----
-- Relation acceptée entre une équipée et une légère
CREATE OR REPLACE FUNCTION cloud_relation_legere_acceptee(p_equipee uuid, p_legere uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM relation_legere r WHERE r.equipee = p_equipee AND r.legere = p_legere AND r.etat = 'acceptee')
$$;

-- Retrait (relation acceptée ou demande en attente) : demandes ouvertes entre les deux officines annulées, journal des deux officines.
-- p_par : equipee ou legere ; p_compte : compte du titulaire léger (retrait par la légère) ; rend le nombre de demandes annulées.
CREATE OR REPLACE FUNCTION cloud_relation_legere_retirer(p_relation uuid, p_par text, p_compte uuid, p_certificat text) RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE r relation_legere; n integer := 0;
BEGIN
    SELECT * INTO r FROM relation_legere x WHERE x.id = p_relation AND x.etat IN ('demandee', 'acceptee') FOR UPDATE;
    IF NOT FOUND THEN RETURN 0; END IF;
    UPDATE relation_legere x SET etat = 'retiree', retiree_le = now(), retiree_par = p_par, retiree_compte = p_compte, modifie_le = now()
    WHERE x.id = p_relation;
    IF r.etat = 'acceptee' THEN
        UPDATE demande_officine d SET etat = 'annulee', raison = 'Relation retirée', modifie_le = now()
        WHERE ((d.emettrice = r.equipee AND d.destinataire = r.legere) OR (d.emettrice = r.legere AND d.destinataire = r.equipee))
          AND d.etat IN ('envoyee', 'acceptee');
        GET DIAGNOSTICS n = ROW_COUNT;
    END IF;
    PERFORM cloud_journaliser(r.equipee, CASE WHEN p_par = 'equipee' THEN p_certificat END, 'relation_legere_retiree',
        format('relation %s retirée par %s (%s demande(s) ouverte(s) annulée(s))', left(p_relation::text, 8),
               CASE WHEN p_par = 'equipee' THEN 'l''officine équipée' ELSE 'l''officine légère' END, n));
    PERFORM cloud_journaliser(r.legere, NULL, 'relation_legere_retiree',
        format('relation %s retirée par %s (%s demande(s) ouverte(s) annulée(s))', left(p_relation::text, 8),
               CASE WHEN p_par = 'equipee' THEN 'l''officine équipée' ELSE 'l''officine légère' END, n));
    RETURN n;
END $$;

-- ---- 3. Poste de l'équipée ----
-- Demande de mise en relation par n° d'agrément. Statuts : envoyee (relation demandée, ou déjà demandée : même relation rendue),
-- non_trouvee (même réponse pour tout échec de recherche), deja_reliee (relation déjà acceptée), limite (10 essais par jour).
CREATE OR REPLACE FUNCTION cloud_poste_relation_demander(p_certificat text, p_agrement text)
RETURNS TABLE (statut text, relation_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_leg uuid; v_id uuid; v_etat text;
        v_agr text := upper(regexp_replace(coalesce(p_agrement, ''), '\s', '', 'g'));
        v_jour timestamptz := date_trunc('day', now() AT TIME ZONE 'Africa/Algiers') AT TIME ZONE 'Africa/Algiers';
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('relation_legere:' || v_off::text, 0));
    IF (SELECT count(*) FROM journal_securite j WHERE j.officine_id = v_off AND j.le >= v_jour
        AND j.evenement IN ('relation_legere_demandee', 'relation_legere_non_trouvee', 'relation_legere_deja')) >= 10 THEN
        PERFORM cloud_journaliser(v_off, p_certificat, 'relation_legere_limite', 'mise en relation refusée : 10 essais par jour atteints');
        RETURN QUERY SELECT 'limite'::text, NULL::uuid; RETURN;
    END IF;
    IF length(v_agr) BETWEEN 3 AND 40 AND v_agr !~ '[[:cntrl:]]'
       AND EXISTS (SELECT 1 FROM officine e WHERE e.id = v_off AND e.type = 'equipee' AND e.resiliee_le IS NULL) THEN
        SELECT o.id INTO v_leg FROM officine o
        WHERE o.type = 'legere' AND o.agrement_numero IS NOT NULL AND upper(regexp_replace(o.agrement_numero, '\s', '', 'g')) = v_agr
          AND cloud_legere_service_ouvert(o.id, 'echanges');
    END IF;
    IF v_leg IS NULL THEN
        PERFORM cloud_journaliser(v_off, p_certificat, 'relation_legere_non_trouvee', 'mise en relation : aucune officine légère trouvée');
        RETURN QUERY SELECT 'non_trouvee'::text, NULL::uuid; RETURN;
    END IF;
    SELECT r.id, r.etat INTO v_id, v_etat FROM relation_legere r WHERE r.equipee = v_off AND r.legere = v_leg AND r.etat IN ('demandee', 'acceptee');
    IF v_etat = 'acceptee' THEN
        PERFORM cloud_journaliser(v_off, p_certificat, 'relation_legere_deja', format('relation %s déjà acceptée', left(v_id::text, 8)));
        RETURN QUERY SELECT 'deja_reliee'::text, v_id; RETURN;
    END IF;
    IF v_id IS NULL THEN
        INSERT INTO relation_legere (equipee, legere) VALUES (v_off, v_leg) RETURNING id INTO v_id;
        PERFORM cloud_journaliser(v_leg, NULL, 'relation_legere_recue', format('demande de mise en relation %s reçue d''une officine équipée', left(v_id::text, 8)));
    END IF;
    PERFORM cloud_journaliser(v_off, p_certificat, 'relation_legere_demandee', format('demande de mise en relation %s envoyée', left(v_id::text, 8)));
    RETURN QUERY SELECT 'envoyee'::text, v_id;
END $$;

-- Retrait par l'équipée. Statuts : ok (retirée, ou déjà close : même résultat), inconnu (pas une relation de cette officine).
CREATE OR REPLACE FUNCTION cloud_poste_relation_retirer(p_certificat text, p_relation uuid)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    IF NOT EXISTS (SELECT 1 FROM relation_legere r WHERE r.id = p_relation AND r.equipee = v_off) THEN
        RETURN QUERY SELECT 'inconnu'::text; RETURN;
    END IF;
    PERFORM cloud_relation_legere_retirer(p_relation, 'equipee', NULL, p_certificat);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Relations de l'équipée (200 au plus, les plus récentes d'abord) : identité de la légère seulement une fois la relation acceptée.
CREATE OR REPLACE FUNCTION cloud_poste_relations(p_certificat text)
RETURNS TABLE (relation_id uuid, etat text, legere uuid, nom text, telephone text, wilaya_code text, commune text, retiree_par text, modifie_le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
    SELECT r.id, r.etat,
           CASE WHEN r.etat = 'acceptee' THEN r.legere END,
           CASE WHEN r.etat = 'acceptee' THEN l.nom END,
           CASE WHEN r.etat = 'acceptee' THEN l.telephone END,
           CASE WHEN r.etat = 'acceptee' THEN l.wilaya_code END,
           CASE WHEN r.etat = 'acceptee' THEN c.nom END,
           r.retiree_par, r.modifie_le
    FROM relation_legere r
    JOIN officine_legere l ON l.officine_id = r.legere
    LEFT JOIN ref_commune c ON c.id = l.commune_id
    WHERE r.equipee = v_off
    ORDER BY r.modifie_le DESC, r.id
    LIMIT 200;
END $$;

-- ---- 4. Demandes entre officines (109 redéfinies) ----
-- Officines à qui demander : le groupe du titulaire (relation « groupe ») et les légères reliées (relation « legere »).
-- Le type de retour change (colonne « relation ») : l'ancienne fonction est retirée une seule fois.
DO $officines$
BEGIN
    IF to_regprocedure('public.cloud_poste_confrere_officines(text)') IS NOT NULL
       AND pg_get_function_result('public.cloud_poste_confrere_officines(text)'::regprocedure) NOT LIKE '%relation text%' THEN
        DROP FUNCTION public.cloud_poste_confrere_officines(text);
    END IF;
END $officines$;

CREATE OR REPLACE FUNCTION cloud_poste_confrere_officines(p_certificat text)
RETURNS TABLE (officine_id uuid, nom text, telephone text, wilaya_code text, commune text, relation text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
    SELECT x.officine_id, x.nom, x.telephone, x.wilaya_code, x.commune, x.relation FROM (
        SELECT g.g AS officine_id, coalesce(o.nom, f.libelle) AS nom, o.telephone, o.wilaya_code, o.commune, 'groupe'::text AS relation
        FROM cloud_reseau_groupe_officines(v_off) AS g(g)
        JOIN officine f ON f.id = g.g
        LEFT JOIN reseau_officine o ON o.officine_id = g.g
        UNION ALL
        SELECT r.legere, l.nom, l.telephone, l.wilaya_code, c.nom, 'legere'::text
        FROM relation_legere r
        JOIN officine_legere l ON l.officine_id = r.legere
        LEFT JOIN ref_commune c ON c.id = l.commune_id
        WHERE r.equipee = v_off AND r.etat = 'acceptee') x
    ORDER BY lower(x.nom), x.officine_id;
END $$;

-- Envoyer une demande. Statuts : ok (demande déposée, ou déjà déposée sous ce n° : même demande rendue), destinataire (officine inconnue
-- ou la sienne), indisponible_rs4, hors_groupe, relation (légère sans relation acceptée), service_ferme (service « echanges » de la légère
-- fermé), numero, employe, lignes, limite (30 par jour), ouvertes (20 ouvertes vers cette officine).
CREATE OR REPLACE FUNCTION cloud_poste_confrere_demander(p_certificat text, p_destinataire uuid, p_numero text, p_employe text,
                                                         p_patient_attend boolean, p_lignes jsonb)
RETURNS TABLE (statut text, demande_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_lignes jsonb; v_id uuid; v_employe text := cloud_confrere_texte(p_employe);
        r text; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date; v_type text;
BEGIN
    PERFORM cloud_confrere_expirer();
    SELECT d.id INTO v_id FROM demande_officine d WHERE d.emettrice = v_off AND d.numero = p_numero;
    IF v_id IS NOT NULL THEN RETURN QUERY SELECT 'ok'::text, v_id; RETURN; END IF;
    v_lignes := cloud_confrere_lignes(p_lignes);
    SELECT o.type INTO v_type FROM officine o WHERE o.id = p_destinataire AND o.resiliee_le IS NULL;
    IF p_destinataire IS NULL OR p_destinataire = v_off OR v_type IS NULL THEN
        r := 'destinataire';
    ELSIF v_type = 'legere' THEN
        r := CASE WHEN NOT cloud_relation_legere_acceptee(v_off, p_destinataire) THEN 'relation'
                  WHEN NOT cloud_legere_service_ouvert(p_destinataire, 'echanges') THEN 'service_ferme' END;
    ELSIF NOT EXISTS (SELECT 1 FROM cloud_reseau_groupe_officines(v_off) g WHERE g = p_destinataire) THEN
        r := CASE WHEN coalesce((SELECT s.active FROM reseau_rs4_reglage s WHERE s.id = 1), false) THEN 'hors_groupe' ELSE 'indisponible_rs4' END;
    END IF;
    r := coalesce(r, CASE
        WHEN p_numero IS NULL OR p_numero !~ '^DEM-[0-9]{4}-[0-9]{5,}$' THEN 'numero'
        WHEN v_employe IS NULL OR char_length(v_employe) NOT BETWEEN 2 AND 80 OR v_employe ~ '[[:cntrl:]<>]' THEN 'employe'
        WHEN p_patient_attend IS NULL OR v_lignes IS NULL THEN 'lignes'
        WHEN (SELECT count(*) FROM demande_officine d WHERE d.emettrice = v_off AND (d.cree_le AT TIME ZONE 'Africa/Algiers')::date = v_jour) >= 30 THEN 'limite'
        WHEN (SELECT count(*) FROM demande_officine d WHERE d.emettrice = v_off AND d.destinataire = p_destinataire AND d.etat IN ('envoyee', 'acceptee', 'remise')) >= 20 THEN 'ouvertes'
    END);
    IF r IS NOT NULL THEN
        PERFORM cloud_journaliser(v_off, p_certificat, 'confrere_demande_refusee', format('demande à un confrère refusée (%s)', r));
        RETURN QUERY SELECT r, NULL::uuid; RETURN;
    END IF;
    INSERT INTO demande_officine (emettrice, destinataire, numero, employe, patient_attend, lignes, echeance)
    VALUES (v_off, p_destinataire, p_numero, v_employe, p_patient_attend, v_lignes, now() + interval '24 hours')
    RETURNING id INTO v_id;
    PERFORM cloud_journaliser(v_off, p_certificat, 'confrere_demande_envoyee', format('demande %s envoyée à l''officine %s (%s ligne(s))', p_numero, p_destinataire, jsonb_array_length(v_lignes)));
    PERFORM cloud_journaliser(p_destinataire, NULL, 'confrere_demande_recue', format('demande %s reçue de l''officine %s', p_numero, v_off));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

-- File des demandes (reçues et envoyées) : nom, téléphone et wilaya d'une officine légère lus dans sa fiche (officine_legere).
CREATE OR REPLACE FUNCTION cloud_poste_confrere_file(p_certificat text, p_depuis timestamptz DEFAULT NULL)
RETURNS TABLE (sens text, demande_id uuid, numero text, officine_id uuid, officine_nom text, officine_telephone text, officine_wilaya text,
               employe text, patient_attend boolean, lignes jsonb, etat text, raison text, reponse jsonb, remise jsonb,
               echeance timestamptz, cree_le timestamptz, modifie_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    PERFORM cloud_confrere_expirer();
    -- Conservation : demandes closes depuis plus de 90 jours de cette officine effacées
    DELETE FROM demande_officine d WHERE (d.emettrice = v_off OR d.destinataire = v_off)
        AND d.etat IN ('refusee', 'annulee', 'expiree', 'recue') AND d.modifie_le < now() - interval '90 days';
    RETURN QUERY
    SELECT CASE WHEN d.destinataire = v_off THEN 'recue' ELSE 'envoyee' END, d.id, d.numero,
           a.id, coalesce(o.nom, l.nom, a.libelle), coalesce(o.telephone, l.telephone), coalesce(o.wilaya_code, l.wilaya_code),
           d.employe, d.patient_attend, d.lignes, d.etat, d.raison, d.reponse, d.remise, d.echeance, d.cree_le, d.modifie_le
    FROM demande_officine d
    JOIN officine a ON a.id = CASE WHEN d.destinataire = v_off THEN d.emettrice ELSE d.destinataire END
    LEFT JOIN reseau_officine o ON o.officine_id = a.id
    LEFT JOIN officine_legere l ON l.officine_id = a.id AND a.type = 'legere'
    WHERE (d.emettrice = v_off OR d.destinataire = v_off) AND (p_depuis IS NULL OR d.modifie_le > p_depuis)
    ORDER BY d.modifie_le, d.id
    LIMIT 500;
END $$;

-- ---- 5. Écrans du titulaire léger ----
-- Relations de SON officine légère (filtre : état ; page de 10 à 100), demandes à accepter d'abord. Rien si le service est fermé.
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_legere_relations(text,uuid,text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_titulaire_legere_relations : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_relations(p_empreinte_jeton text, p_officine uuid, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, etat text, officine text, wilaya_code text, wilaya text, commune text, telephone text,
               demandee_le timestamptz, repondue_le timestamptz, retiree_le timestamptz, retiree_par text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_relations');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) OR NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN RETURN; END IF;
    RETURN QUERY
    SELECT count(*) OVER (), r.id, r.etat, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, o.commune, o.telephone,
           r.demandee_le, r.repondue_le, r.retiree_le, r.retiree_par
    FROM relation_legere r
    JOIN officine f ON f.id = r.equipee
    LEFT JOIN reseau_officine o ON o.officine_id = r.equipee
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE r.legere = p_officine AND (p_etat IS NULL OR r.etat = p_etat)
    ORDER BY (r.etat = 'demandee') DESC, r.modifie_le DESC, r.id
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Accepter (code exigé) ou refuser (sans code) une demande de mise en relation. Statuts : ok, refuse (pas son officine ou pas légère),
-- service (service « echanges » fermé), inconnue, fige (déjà répondue ou retirée), choix (ni accepter ni refuser), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_relation_repondre(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid,
    p_relation uuid, p_accepte boolean) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE t record; r text; x relation_legere; v_evt text := CASE WHEN p_accepte THEN 'legere_relation_acceptee' ELSE 'legere_relation_refusee' END;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_relation_reponse');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN 'refuse'; END IF;
    SELECT * INTO x FROM relation_legere y WHERE y.id = p_relation AND y.legere = p_officine FOR UPDATE;
    r := CASE WHEN x.id IS NULL THEN 'inconnue'
              WHEN NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN 'service'
              WHEN x.etat <> 'demandee' THEN 'fige'
              WHEN p_accepte IS NULL THEN 'choix' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_relation_reponse', 'refus', r);
        RETURN r;
    END IF;
    IF p_accepte THEN
        r := cloud_ecran_controler_code(t.session_id, 'action', p_empreinte_code);
        IF r <> 'ok' THEN
            PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, v_evt, 'refus', r, NULL);
            RETURN r;
        END IF;
    END IF;
    UPDATE relation_legere y SET etat = CASE WHEN p_accepte THEN 'acceptee' ELSE 'refusee' END, repondue_le = now(), repondue_par = t.compte_id,
        modifie_le = now() WHERE y.id = p_relation;
    IF p_accepte THEN
        PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, v_evt, 'ok', 'relation:' || left(p_relation::text, 8),
            'mise en relation ' || left(p_relation::text, 8) || ' acceptée par le titulaire de l''officine légère');
    ELSE
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, v_evt, 'ok', 'relation:' || left(p_relation::text, 8));
    END IF;
    PERFORM cloud_journaliser(p_officine, NULL, 'relation_legere_' || CASE WHEN p_accepte THEN 'acceptee' ELSE 'refusee' END,
        format('mise en relation %s %s par le titulaire', left(p_relation::text, 8), CASE WHEN p_accepte THEN 'acceptée' ELSE 'refusée' END));
    PERFORM cloud_journaliser(x.equipee, NULL, 'relation_legere_' || CASE WHEN p_accepte THEN 'acceptee' ELSE 'refusee' END,
        format('mise en relation %s %s par l''officine légère', left(p_relation::text, 8), CASE WHEN p_accepte THEN 'acceptée' ELSE 'refusée' END));
    RETURN 'ok';
END $$;

-- Retrait d'une relation acceptée par le titulaire léger (code exigé ; permis même service fermé). Statuts : ok, refuse, inconnue, fige
-- (pas acceptée), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_relation_retirer(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid,
    p_relation uuid) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE t record; r text; x relation_legere; n integer;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_relation_retrait');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN 'refuse'; END IF;
    SELECT * INTO x FROM relation_legere y WHERE y.id = p_relation AND y.legere = p_officine FOR UPDATE;
    r := CASE WHEN x.id IS NULL THEN 'inconnue' WHEN x.etat <> 'acceptee' THEN 'fige' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_relation_retiree', 'refus', r);
        RETURN r;
    END IF;
    r := cloud_ecran_controler_code(t.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, 'legere_relation_retiree', 'refus', r, NULL);
        RETURN r;
    END IF;
    n := cloud_relation_legere_retirer(p_relation, 'legere', t.compte_id, NULL);
    PERFORM cloud_ecran_noter_action(t.compte_id, t.session_id, p_officine, 'legere_relation_retiree', 'ok', 'relation:' || left(p_relation::text, 8),
        'mise en relation ' || left(p_relation::text, 8) || ' retirée par le titulaire de l''officine légère (' || n || ' demande(s) ouverte(s) annulée(s))');
    RETURN 'ok';
END $$;

-- ---- 6. Droits : rien pour PUBLIC ; internes à personne ; poste à l'API des postes ; écrans au rôle des écrans ----
DO $droits_fonctions$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_relation_legere_acceptee(uuid,uuid)', 'cloud_relation_legere_retirer(uuid,text,uuid,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_poste_relation_demander(text,text)', 'cloud_poste_relation_retirer(text,uuid)', 'cloud_poste_relations(text)',
                             'cloud_poste_confrere_officines(text)', 'cloud_poste_confrere_demander(text,uuid,text,text,boolean,jsonb)',
                             'cloud_poste_confrere_file(text,timestamptz)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f);
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_ecran_titulaire_legere_relations(text,uuid,text,integer,integer)',
                             'cloud_ecran_titulaire_legere_relation_repondre(text,text,uuid,uuid,boolean)',
                             'cloud_ecran_titulaire_legere_relation_retirer(text,text,uuid,uuid)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_poste_relation_demander(text, text) IS 'Lot 6 H2-1 (script 121) : demande de mise en relation par n° d''agrément exact ; envoyee ou non_trouvee (aucune énumération), 10 essais par jour.';
COMMENT ON FUNCTION cloud_poste_relation_retirer(text, uuid) IS 'Lot 6 H2-1 (script 121) : retrait d''une relation par l''officine équipée ; demandes ouvertes entre les deux annulées.';
COMMENT ON FUNCTION cloud_poste_relations(text) IS 'Lot 6 H2-1 (script 121) : relations de l''officine équipée ; identité de la légère seulement une fois la relation acceptée.';
COMMENT ON FUNCTION cloud_poste_confrere_officines(text) IS 'Lot 2c (109), lot 6 H2-1 (121) : officines du groupe du titulaire et officines légères reliées à qui demander un produit (relation : groupe ou legere).';
COMMENT ON FUNCTION cloud_poste_confrere_demander(text, uuid, text, text, boolean, jsonb) IS 'Lot 2c (109), lot 6 H2-1 (121) : demande d''un produit à une officine du groupe ou à une officine légère reliée (24 heures), idempotente par n° DEM.';
COMMENT ON FUNCTION cloud_poste_confrere_file(text, timestamptz) IS 'Lot 2c (109), lot 6 H2-1 (121) : demandes reçues et envoyées de l''officine du certificat ; fiche d''une légère lue dans officine_legere.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_relation_repondre(text, text, uuid, uuid, boolean) IS 'Lot 6 H2-1 (script 121) : le titulaire léger accepte (code) ou refuse une demande de mise en relation.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_relation_retirer(text, text, uuid, uuid) IS 'Lot 6 H2-1 (script 121) : le titulaire léger retire une relation acceptée (code) ; demandes ouvertes annulées.';
