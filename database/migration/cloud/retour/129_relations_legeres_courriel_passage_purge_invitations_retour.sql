-- =====================================================================
-- Retour du script central 129 : retire le courriel des demandes de mise en relation (table de suivi et fonctions), la continuité des
-- relations après le passage au logiciel complet (cloud_poste_confrere_demander reprend sa forme du 121), le nombre de mouvements gelés
-- et la purge des invitations (cloud_poste_legere_inviter et cloud_ecran_editeur_legere_invitation_traiter reprennent leur forme du 128).
-- Aucune relation, demande ni invitation n'est touchée. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_legere_relations_avis_a_envoyer(integer);
DROP FUNCTION IF EXISTS cloud_legere_relations_avis_noter(uuid, boolean);
DROP TABLE IF EXISTS relation_legere_avis;
DROP FUNCTION IF EXISTS cloud_poste_relations_passees(text);
DROP FUNCTION IF EXISTS cloud_poste_legere_reprise_geles(text);

-- Forme du 121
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

DROP FUNCTION IF EXISTS cloud_relation_legere_passee(uuid, uuid);

-- Forme du 128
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

CREATE OR REPLACE FUNCTION cloud_ecran_editeur_legere_invitation_traiter(p_empreinte_jeton text, p_id uuid, p_etat text, p_raison text)
RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; i invitation_legere%ROWTYPE; v_raison text := nullif(btrim(p_raison), ''); r text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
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

DROP FUNCTION IF EXISTS cloud_legere_invitations_purger();
