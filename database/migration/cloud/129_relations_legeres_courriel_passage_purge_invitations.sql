-- =====================================================================
-- 129 -- Petit lot du 2026-12-12 (recommandations H2-1 à H2-7 validées par le titulaire) : officines légères.
-- Prérequis : 001 à 128.
--   * Courriel au titulaire léger pour une nouvelle demande de mise en relation (H2-1, recommandation 2) : relation_legere_avis (envoi,
--     essais ; aucune adresse), cloud_legere_relations_avis_a_envoyer (relations « demandee », service « echanges » ouvert, pas encore
--     envoyé, 3 essais au plus, un essai toutes les 15 minutes ; adresse du titulaire léger, nom et wilaya de l'officine qui demande) et
--     cloud_legere_relations_avis_noter (journal de la légère sans adresse). Sans compte SMTP du central, l'API n'envoie rien (inchangé).
--   * Continuité des relations après le passage au logiciel complet (H2-6, recommandation 1, décision du titulaire du 2026-12-12) :
--     cloud_poste_confrere_demander (121 redéfinie, même signature) accepte une demande entre une ancienne officine légère passée au
--     logiciel complet et une officine équipée seulement si leur mise en relation était ACCEPTÉE des deux côtés avant le passage ; aucune
--     nouvelle officine par ce chemin. cloud_poste_relations_passees (nouvelle) : relations acceptées de l'officine équipée dont la légère
--     est passée au logiciel complet (le poste remet alors officine_legere à faux sur la fiche).
--   * Mouvements gelés avant la reprise (H2-6, recommandation 5) : cloud_poste_legere_reprise_geles (nouvelle) : nombre d'échanges et
--     de règlements « à confirmer » ou « contestés » de l'ancienne légère, hors du solde d'ouverture.
--   * Purge des invitations (H2-7, recommandation 12) : cloud_legere_invitations_purger efface une invitation traitée ou écartée depuis
--     plus d'un an ; appelée par l'API du central à chaque passage du service des courriels et par cloud_poste_legere_inviter et
--     cloud_ecran_editeur_legere_invitation_traiter (128 redéfinies, mêmes signatures).
-- Aucun type de retour existant n'est changé (rejeu de 121, 127 et 128 possible). Idempotent.
-- Retour : retour/129_relations_legeres_courriel_passage_purge_invitations_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.invitation_legere') IS NULL OR to_regclass('public.relation_legere') IS NULL
       OR to_regprocedure('public.cloud_poste_legere_reprise_etat(text)') IS NULL THEN
        RAISE EXCEPTION 'Script central 129 : passer d''abord les scripts 001 à 128. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Courriel d'une demande de mise en relation ----
CREATE TABLE IF NOT EXISTS relation_legere_avis (
    relation_id     uuid        PRIMARY KEY REFERENCES relation_legere (id) ON DELETE CASCADE,
    essais          integer     NOT NULL DEFAULT 0,
    prochain_essai  timestamptz NOT NULL DEFAULT now(),
    envoye_le       timestamptz
);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_relation_legere_avis_essais' AND conrelid = 'relation_legere_avis'::regclass) THEN
        ALTER TABLE relation_legere_avis ADD CONSTRAINT ck_relation_legere_avis_essais CHECK (essais BETWEEN 0 AND 3);
    END IF;
END $garde$;
COMMENT ON TABLE relation_legere_avis IS 'Script 129 : courriel au titulaire léger pour une demande de mise en relation (envoi, essais) ; aucune adresse ; aucun droit direct.';

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE relation_legere_avis ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON relation_legere_avis FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON relation_legere_avis FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- Avis à envoyer (p_limite : 1 à 200) : relation demandée, service « echanges » de la légère ouvert, ni envoyé, ni 3 essais, ni un essai il
-- y a moins de 15 minutes. Adresse du titulaire léger (compte actif rattaché) ; nom et wilaya (code et nom) de l'officine qui demande.
CREATE OR REPLACE FUNCTION cloud_legere_relations_avis_a_envoyer(p_limite int)
RETURNS TABLE (relation_id uuid, email text, officine text, wilaya_code text, wilaya text, demandee_le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    RETURN QUERY
    SELECT r.id, cd.email, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, r.demandee_le
    FROM relation_legere r
    JOIN officine l ON l.id = r.legere AND l.type = 'legere' AND l.resiliee_le IS NULL
    JOIN officine f ON f.id = r.equipee
    LEFT JOIN reseau_officine o ON o.officine_id = r.equipee
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    JOIN compte_officine x ON x.officine_id = r.legere AND x.retire_le IS NULL
    JOIN compte_distant cd ON cd.id = x.compte_id AND cd.actif AND cd.role = 'titulaire' AND cd.email IS NOT NULL
    WHERE r.etat = 'demandee'
      AND cloud_legere_service_ouvert(r.legere, 'echanges')
      AND NOT EXISTS (SELECT 1 FROM relation_legere_avis v WHERE v.relation_id = r.id
                      AND (v.envoye_le IS NOT NULL OR v.essais >= 3 OR v.prochain_essai > now()))
    ORDER BY r.demandee_le, r.id
    LIMIT least(greatest(coalesce(p_limite, 50), 1), 200);
END $$;

-- Envoi (p_ok) ou échec : envoi noté une fois ; échec compté (3 essais au plus, prochain dans 15 minutes). Journal de la légère, sans adresse.
CREATE OR REPLACE FUNCTION cloud_legere_relations_avis_noter(p_relation uuid, p_ok boolean) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE r relation_legere;
BEGIN
    IF p_ok IS NULL THEN RETURN; END IF;
    SELECT * INTO r FROM relation_legere x WHERE x.id = p_relation;
    IF r.id IS NULL THEN RETURN; END IF;
    INSERT INTO relation_legere_avis AS v (relation_id, essais, prochain_essai, envoye_le)
    VALUES (p_relation, 1, now() + interval '15 minutes', CASE WHEN p_ok THEN now() END)
    ON CONFLICT (relation_id) DO UPDATE
        SET essais = least(v.essais + 1, 3), prochain_essai = now() + interval '15 minutes', envoye_le = coalesce(v.envoye_le, EXCLUDED.envoye_le);
    PERFORM cloud_journaliser(r.legere, NULL, CASE WHEN p_ok THEN 'relation_legere_courriel' ELSE 'relation_legere_courriel_echec' END,
        format('courriel de la demande de mise en relation %s %s', left(p_relation::text, 8), CASE WHEN p_ok THEN 'envoyé au titulaire' ELSE 'non envoyé' END));
END $$;

-- ---- 2. Continuité des relations après le passage au logiciel complet ----
-- Relation acceptée entre deux officines dont l'ancienne légère est passée au logiciel complet (dans un sens ou dans l'autre).
CREATE OR REPLACE FUNCTION cloud_relation_legere_passee(p_a uuid, p_b uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (
        SELECT 1 FROM relation_legere r
        JOIN officine o ON o.id = r.legere AND o.type = 'equipee' AND o.resiliee_le IS NULL
        JOIN officine_legere l ON l.officine_id = r.legere AND l.passee_equipee_le IS NOT NULL
        WHERE r.etat = 'acceptee' AND r.repondue_le IS NOT NULL AND r.repondue_le <= l.passee_equipee_le
          AND ((r.equipee = p_a AND r.legere = p_b) OR (r.equipee = p_b AND r.legere = p_a)))
$$;

-- Envoyer une demande (121 redéfinie, même signature et mêmes statuts) : groupe, légère reliée, ou relation acceptée avec une ancienne légère
-- passée au logiciel complet (script 129). Le contrôle cloud_relation_legere_acceptee reste pour une légère.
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
    ELSIF cloud_relation_legere_passee(v_off, p_destinataire) THEN
        r := NULL;   -- continuité des relations après le passage au logiciel complet (décision du titulaire du 2026-12-12)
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

-- Relations acceptées de l'officine équipée dont la légère est passée au logiciel complet (le poste remet officine_legere à faux).
CREATE OR REPLACE FUNCTION cloud_poste_relations_passees(p_certificat text) RETURNS TABLE (relation_id uuid)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
    SELECT r.id FROM relation_legere r
    WHERE r.equipee = v_off AND r.etat = 'acceptee' AND cloud_relation_legere_passee(r.equipee, r.legere)
    ORDER BY r.id
    LIMIT 200;
END $$;

-- ---- 3. Mouvements gelés avant la reprise ----
-- Échanges et règlements « à confirmer » ou « contestés » de l'ancienne légère (hors du solde d'ouverture) ; NULL si pas de reprise disponible.
CREATE OR REPLACE FUNCTION cloud_poste_legere_reprise_geles(p_certificat text) RETURNS integer
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    IF cloud_legere_reprise_officine(v_off) = 'aucune' THEN RETURN NULL; END IF;
    RETURN ((SELECT count(*) FROM echange_legere e WHERE e.legere = v_off AND e.etat IN ('annonce', 'contestee'))
          + (SELECT count(*) FROM reglement_legere g WHERE g.legere = v_off AND g.etat IN ('annonce', 'conteste')))::integer;
END $$;

-- ---- 4. Purge des invitations un an après leur traitement ----
CREATE OR REPLACE FUNCTION cloud_legere_invitations_purger() RETURNS integer
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE n integer;
BEGIN
    DELETE FROM invitation_legere i WHERE i.etat IN ('traitee', 'ecartee') AND i.traitee_le < now() - interval '1 year';
    GET DIAGNOSTICS n = ROW_COUNT;
    RETURN n;
END $$;

-- 128 redéfinie (même signature) : purge avant l'invitation
CREATE OR REPLACE FUNCTION cloud_poste_legere_inviter(p_certificat text, p_ref bigint, p_nom text, p_wilaya text, p_commune text, p_telephone text)
RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_tel text := btrim(p_telephone); v_commune text := nullif(btrim(p_commune), '');
BEGIN
    IF NOT EXISTS (SELECT 1 FROM officine o WHERE o.id = v_off AND o.type = 'equipee' AND o.resiliee_le IS NULL) THEN RETURN 'officine'; END IF;
    IF p_ref IS NULL OR p_ref <= 0 OR p_nom IS NULL OR char_length(btrim(p_nom)) NOT BETWEEN 2 AND 120 THEN RETURN 'nom'; END IF;
    IF p_wilaya IS NULL OR NOT EXISTS (SELECT 1 FROM ref_wilaya w WHERE w.code = btrim(p_wilaya)) THEN RETURN 'wilaya'; END IF;
    IF v_commune IS NOT NULL AND char_length(v_commune) > 80 THEN RETURN 'commune'; END IF;
    IF v_tel IS NULL OR v_tel !~ '^[0-9+][0-9 .]{5,19}$' THEN RETURN 'telephone'; END IF;
    PERFORM cloud_legere_invitations_purger();
    -- Une fiche n'est invitée qu'une fois ; verrou sur l'officine pour la limite du jour
    PERFORM 1 FROM officine o WHERE o.id = v_off FOR UPDATE;
    IF EXISTS (SELECT 1 FROM invitation_legere i WHERE i.officine = v_off AND i.poste_ref = p_ref) THEN RETURN 'deja'; END IF;
    IF (SELECT count(*) FROM invitation_legere i WHERE i.officine = v_off AND i.cree_le > now() - interval '1 day') >= 10 THEN
        PERFORM cloud_journaliser(v_off, p_certificat, 'legere_invitation_refusee', 'limite de 10 invitations par jour atteinte');
        RETURN 'limite';
    END IF;
    INSERT INTO invitation_legere (officine, poste_ref, nom, wilaya_code, commune, telephone)
    VALUES (v_off, p_ref, btrim(p_nom), btrim(p_wilaya), v_commune, v_tel);
    PERFORM cloud_journaliser(v_off, p_certificat, 'legere_invitation', format('pharmacie invitée sur Tracodex (wilaya %s)', btrim(p_wilaya)));
    RETURN 'ok';
END $$;

-- 128 redéfinie (même signature) : purge avant le traitement
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_legere_invitation_traiter(p_empreinte_jeton text, p_id uuid, p_etat text, p_raison text)
RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; i invitation_legere%ROWTYPE; v_raison text := nullif(btrim(p_raison), ''); r text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_legere_invitations_purger();
    SELECT * INTO i FROM invitation_legere x WHERE x.id = p_id FOR UPDATE;
    r := CASE WHEN i.id IS NULL THEN 'inconnu'
              WHEN p_etat IS NULL OR p_etat NOT IN ('traitee', 'ecartee') THEN 'etat'
              WHEN p_etat = 'ecartee' AND (v_raison IS NULL OR char_length(v_raison) NOT BETWEEN 3 AND 200) THEN 'raison'
              WHEN i.etat <> 'nouvelle' THEN 'deja' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, i.officine, 'legere_invitation_traitee', 'refus', r);
        RETURN r;
    END IF;
    UPDATE invitation_legere x SET etat = p_etat, raison = CASE WHEN p_etat = 'ecartee' THEN v_raison END, traitee_le = now(), traitee_par = v.compte_id
    WHERE x.id = p_id;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, i.officine, 'legere_invitation_traitee', 'ok', p_etat);
    RETURN 'ok';
END $$;

-- ---- 5. Droits : rien pour PUBLIC ; internes à personne ; poste et service des courriels à l'API du central ----
DO $droits_fonctions$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_relation_legere_passee(uuid,uuid)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_legere_relations_avis_a_envoyer(integer)', 'cloud_legere_relations_avis_noter(uuid,boolean)',
                             'cloud_poste_confrere_demander(text,uuid,text,text,boolean,jsonb)', 'cloud_poste_relations_passees(text)',
                             'cloud_poste_legere_reprise_geles(text)', 'cloud_legere_invitations_purger()',
                             'cloud_poste_legere_inviter(text,bigint,text,text,text,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f); END IF;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_ecran_editeur_legere_invitation_traiter(text,uuid,text,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f); END IF;
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_legere_relations_avis_a_envoyer(integer) IS 'Script 129 : courriels au titulaire léger pour une demande de mise en relation (nom et wilaya de l''officine qui demande) ; aucun produit ni patient.';
COMMENT ON FUNCTION cloud_legere_relations_avis_noter(uuid, boolean) IS 'Script 129 : envoi ou échec du courriel d''une demande de mise en relation (3 essais au plus) ; journal sans adresse.';
COMMENT ON FUNCTION cloud_relation_legere_passee(uuid, uuid) IS 'Script 129 : relation acceptée avant le passage d''une ancienne officine légère au logiciel complet ; interne.';
COMMENT ON FUNCTION cloud_poste_confrere_demander(text, uuid, text, text, boolean, jsonb) IS 'Lot 2c (109), H2-1 (121), script 129 : demande d''un produit à une officine du groupe, à une officine légère reliée, ou à une ancienne légère passée au logiciel complet dont la relation était acceptée (24 heures), idempotente par n° DEM.';
COMMENT ON FUNCTION cloud_poste_relations_passees(text) IS 'Script 129 : relations acceptées de l''officine équipée dont la légère est passée au logiciel complet.';
COMMENT ON FUNCTION cloud_poste_legere_reprise_geles(text) IS 'Script 129 : mouvements « à confirmer » ou « contestés » de l''ancienne officine légère, hors du solde d''ouverture.';
COMMENT ON FUNCTION cloud_legere_invitations_purger() IS 'Script 129 : efface les invitations traitées ou écartées depuis plus d''un an.';
COMMENT ON FUNCTION cloud_poste_legere_inviter(text, bigint, text, text, text, text) IS 'Lot 6 H2-7 (script 128), purge 129 : invitation d''une pharmacie hors Tracodex par le poste d''une officine équipée (nom, wilaya, commune, téléphone de l''officine ; une fois par fiche ; 10 par jour).';
COMMENT ON FUNCTION cloud_ecran_editeur_legere_invitation_traiter(text, uuid, text, text) IS 'Lot 6 H2-7 (script 128), purge 129 : invitation prise en charge ou écartée par l''éditeur (une fois, journal des accès).';
