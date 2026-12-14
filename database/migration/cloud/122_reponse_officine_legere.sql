-- =====================================================================
-- 122 -- Lot 6 H2-2 : réception et réponse des demandes de produits par une officine légère sur le portail (« go all H2 » du titulaire du
--        2026-12-11 ; plan docs/plan-confreres-hors-tracodex.md, sections 2.3 et 2.4 ; Q2, Q5, Q6 et Q7 validées).
-- Prérequis : 001 à 121 (109 : demandes entre officines ; 121 : relations avec une officine légère).
--   * Écrans du titulaire léger (pharma_cloud_ecrans, droit « consulter » sur SON officine légère, service « echanges » ouvert) :
--       - cloud_ecran_titulaire_legere_demandes : demandes REÇUES, liste paginée et filtrée (état) ; officine qui demande (nom, wilaya,
--         commune, téléphone), n° DEM, nom de l'employé qui demande (Q5), patient qui attend ou revient, produits et quantités, échéance ;
--         jamais de donnée du patient, ni le stock, ni les prix de l'équipée ;
--       - cloud_ecran_titulaire_legere_demande_repondre : accepter tout ou partie (boîtes accordées par ligne, au moins une) ou refuser
--         avec une raison de la liste fixe (Q7 : produit indisponible, quantité insuffisante, péremption trop courte, hors horaires, autre
--         avec un texte de 3 à 200 caractères). SANS code (Q2 : la session a son code à la connexion ; la réponse doit être rapide).
--         Relation acceptée exigée ; la réponse revient au poste par la relève (cloud_poste_confrere_file, inchangée) ;
--       - cloud_ecran_titulaire_legere_demandes_compteur : nombre de demandes à traiter, pour le bandeau, le compteur de l'onglet et le
--         son du portail (lecture toutes les 30 secondes). Ne prolonge PAS la session (l'inactivité la ferme toujours) et n'écrit rien au
--         journal des accès (un nombre seulement : aucun nom, aucun produit) ; la liste, elle, est journalisée ;
--       - cloud_legere_raisons_refus : liste fixe des raisons (clés et libellés), interne ; l'écran en garde la même liste
--         (ActionsDemandesRecues.RaisonsRefus, comparée à ce script par un test : le serveur web ne lit que des fonctions cloud_ecran_*).
--   * Courriels (API du central, pharma_cloud_api) : cloud_legere_avis_a_envoyer rend les avis à envoyer (arrivée d'une demande ; rappel
--     2 heures avant l'échéance si elle est toujours sans réponse, Q6) avec l'adresse du titulaire léger et le nom de l'officine qui
--     demande ; cloud_legere_avis_noter note l'envoi ou l'échec (3 essais au plus, 15 minutes entre deux). AUCUN produit ni aucune
--     donnée du patient dans un courriel (S8, H-S10). Table demande_legere_avis (aucun droit direct).
--   * Journal : cloud_journaliser des deux officines à chaque réponse (n° DEM seulement, sans produit ni employé) ; journal des accès
--     pour chaque lecture et réponse du titulaire léger ; envoi et échec de chaque courriel au journal de la légère (sans adresse).
-- Aucune fonction existante n'est redéfinie. Idempotent. Retour : retour/122_reponse_officine_legere_retour.sql (suivi des courriels
-- perdu ; les réponses déjà données restent dans demande_officine).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.relation_legere') IS NULL OR to_regprocedure('public.cloud_relation_legere_acceptee(uuid,uuid)') IS NULL
       OR to_regprocedure('public.cloud_confrere_accordees(jsonb,jsonb)') IS NULL OR to_regprocedure('public.cloud_inactivite_session(text)') IS NULL THEN
        RAISE EXCEPTION 'Script central 122 : passer d''abord les scripts 001 à 121. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Suivi des courriels envoyés à la légère ----
CREATE TABLE IF NOT EXISTS demande_legere_avis (
    demande_id      uuid        NOT NULL REFERENCES demande_officine (id) ON DELETE CASCADE,
    nature          text        NOT NULL,
    essais          integer     NOT NULL DEFAULT 0,
    prochain_essai  timestamptz NOT NULL DEFAULT now(),
    envoye_le       timestamptz,
    PRIMARY KEY (demande_id, nature)
);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_demande_legere_avis_nature' AND conrelid = 'demande_legere_avis'::regclass) THEN
        ALTER TABLE demande_legere_avis ADD CONSTRAINT ck_demande_legere_avis_nature CHECK (nature IN ('arrivee', 'rappel'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_demande_legere_avis_essais' AND conrelid = 'demande_legere_avis'::regclass) THEN
        ALTER TABLE demande_legere_avis ADD CONSTRAINT ck_demande_legere_avis_essais CHECK (essais BETWEEN 0 AND 3);
    END IF;
END $garde$;
COMMENT ON TABLE demande_legere_avis IS 'Lot 6 H2-2 (script 122) : courriels d''arrivée et de rappel d''une demande reçue par une officine légère (envoi, essais) ; aucune adresse ; aucun droit direct.';

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE demande_legere_avis ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON demande_legere_avis FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON demande_legere_avis FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- ---- 2. Raisons de refus (liste fixe, Q7) ----
CREATE OR REPLACE FUNCTION cloud_legere_raisons_refus()
RETURNS TABLE (cle text, libelle text)
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT * FROM (VALUES ('indisponible', 'Produit indisponible'), ('quantite', 'Quantité insuffisante'),
                          ('peremption', 'Péremption trop courte'), ('horaires', 'Hors horaires'), ('autre', 'Autre')) AS r(cle, libelle)
$$;

-- Raison enregistrée : libellé de la liste, ou texte saisi pour « autre » (3 à 200 caractères, une ligne, sans balise) ; NULL si invalide
CREATE OR REPLACE FUNCTION cloud_legere_raison_refus(p_code text, p_autre text) RETURNS text
LANGUAGE plpgsql IMMUTABLE SET search_path = public, pg_temp AS $$
DECLARE v text := nullif(btrim(p_autre), '');
BEGIN
    IF p_code = 'autre' THEN
        RETURN CASE WHEN v IS NOT NULL AND char_length(v) BETWEEN 3 AND 200 AND v !~ '[[:cntrl:]<>]' THEN v END;
    END IF;
    RETURN (SELECT r.libelle FROM cloud_legere_raisons_refus() r WHERE r.cle = p_code AND r.cle <> 'autre');
END $$;

-- ---- 3. Écrans du titulaire léger ----
-- Demandes REÇUES par SON officine légère (filtre : état ; page de 10 à 100) : à traiter d'abord (échéance la plus proche), puis les
-- plus récentes. Rien si le service « echanges » est fermé.
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_titulaire_legere_demandes(text,uuid,text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_titulaire_legere_demandes : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demandes(p_empreinte_jeton text, p_officine uuid, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, numero text, officine text, wilaya_code text, wilaya text, commune text, telephone text, employe text,
               patient_attend boolean, lignes jsonb, etat text, raison text, reponse jsonb, echeance timestamptz, cree_le timestamptz,
               modifie_le timestamptz)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_demandes');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) OR NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN RETURN; END IF;
    PERFORM cloud_confrere_expirer();
    RETURN QUERY
    SELECT count(*) OVER (), d.id, d.numero, coalesce(o.nom, f.libelle), o.wilaya_code, w.nom, o.commune, o.telephone, d.employe,
           d.patient_attend, d.lignes, d.etat, d.raison, d.reponse, d.echeance, d.cree_le, d.modifie_le
    FROM demande_officine d
    JOIN officine f ON f.id = d.emettrice
    LEFT JOIN reseau_officine o ON o.officine_id = d.emettrice
    LEFT JOIN ref_wilaya w ON w.code = o.wilaya_code
    WHERE d.destinataire = p_officine AND (p_etat IS NULL OR d.etat = p_etat)
    ORDER BY (d.etat = 'envoyee') DESC, CASE WHEN d.etat = 'envoyee' THEN d.echeance END, d.modifie_le DESC, d.id
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Répondre à une demande reçue (sans code, Q2). p_accepte : true (p_quantites : [{rang, quantite}], 0 à la quantité demandée, au moins
-- une boîte) ou false (p_raison : clé de cloud_legere_raisons_refus ; p_autre : texte pour « autre »). Statuts : ok, refuse (pas son
-- officine ou pas légère), inconnue, service (service « echanges » fermé), expiree, fige (déjà répondue ou close), relation (relation avec
-- l'officine qui demande plus acceptée), choix (ni accepter ni refuser), raison, quantites.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demande_repondre(p_empreinte_jeton text, p_officine uuid, p_demande uuid, p_accepte boolean,
    p_raison text, p_autre text, p_quantites jsonb) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE t record; d demande_officine; r text; v_raison text; v_q jsonb;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_demande_reponse');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN 'refuse'; END IF;
    PERFORM cloud_confrere_expirer();
    SELECT * INTO d FROM demande_officine x WHERE x.id = p_demande AND x.destinataire = p_officine FOR UPDATE;
    r := CASE WHEN d.id IS NULL THEN 'inconnue'
              WHEN NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN 'service'
              WHEN d.etat = 'expiree' THEN 'expiree'
              WHEN d.etat <> 'envoyee' THEN 'fige'
              WHEN NOT cloud_relation_legere_acceptee(d.emettrice, p_officine) THEN 'relation'
              WHEN p_accepte IS NULL THEN 'choix' END;
    IF r IS NULL AND NOT p_accepte THEN
        v_raison := cloud_legere_raison_refus(p_raison, p_autre);
        IF v_raison IS NULL THEN r := 'raison'; END IF;
    ELSIF r IS NULL THEN
        v_q := cloud_confrere_accordees(d.lignes, p_quantites);
        IF v_q IS NULL THEN r := 'quantites'; END IF;
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_demande_reponse', 'refus', r);
        RETURN r;
    END IF;
    IF p_accepte THEN
        UPDATE demande_officine x SET etat = 'acceptee', reponse = v_q, modifie_le = now() WHERE x.id = p_demande;
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_demande_acceptee', 'ok', 'demande:' || lower(d.numero));
        PERFORM cloud_journaliser(p_officine, NULL, 'confrere_demande_acceptee', format('demande %s acceptée par le titulaire', d.numero));
        PERFORM cloud_journaliser(d.emettrice, NULL, 'confrere_demande_acceptee', format('demande %s acceptée par le confrère', d.numero));
    ELSE
        UPDATE demande_officine x SET etat = 'refusee', raison = v_raison, modifie_le = now() WHERE x.id = p_demande;
        PERFORM cloud_ecran_journaliser(t.compte_id, t.session_id, p_officine, 'legere_demande_refusee', 'ok', 'demande:' || lower(d.numero));
        PERFORM cloud_journaliser(p_officine, NULL, 'confrere_demande_refusee_destinataire', format('demande %s refusée par le titulaire', d.numero));
        PERFORM cloud_journaliser(d.emettrice, NULL, 'confrere_demande_refusee_destinataire', format('demande %s refusée par le confrère', d.numero));
    END IF;
    RETURN 'ok';
END $$;

-- Nombre de demandes à traiter (envoyées, pas échues) de SON officine légère ; NULL si la session n'est pas ouverte, est échue par
-- inactivité, n'est pas celle d'un titulaire de cette officine (droit « consulter ») ; 0 si le service « echanges » est fermé. Lecture
-- seule : la session n'est PAS prolongée (l'inactivité la ferme toujours) et rien n'est écrit (un nombre, aucune donnée nominative).
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_demandes_compteur(p_empreinte_jeton text, p_officine uuid) RETURNS integer
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    IF p_empreinte_jeton IS NULL OR p_empreinte_jeton !~ '^[0-9a-f]{64}$' OR p_officine IS NULL THEN RETURN NULL; END IF;
    IF NOT EXISTS (
        SELECT 1 FROM session_distante s
        JOIN compte_distant c ON c.id = s.compte_id AND c.actif AND c.role = 'titulaire'
        JOIN compte_officine x ON x.compte_id = c.id AND x.officine_id = p_officine AND x.retire_le IS NULL AND 'consulter' = ANY (x.droits)
        WHERE s.empreinte_jeton = p_empreinte_jeton AND s.fin_le IS NULL AND s.etape = 'ouverte'
          AND s.derniere_activite_le > now() - cloud_inactivite_session(c.role)) OR NOT cloud_legere_existe(p_officine) THEN
        RETURN NULL;
    END IF;
    IF NOT cloud_legere_service_ouvert(p_officine, 'echanges') THEN RETURN 0; END IF;
    RETURN (SELECT count(*) FROM demande_officine d WHERE d.destinataire = p_officine AND d.etat = 'envoyee' AND d.echeance > now());
END $$;

-- ---- 4. Courriels (API du central) ----
-- Avis à envoyer (p_limite : 1 à 200) : « arrivee » pour toute demande envoyée à une légère reliée (service ouvert), « rappel » 2 heures
-- avant l'échéance si elle est toujours sans réponse ; ni l'un ni l'autre déjà envoyé, ni 3 essais faits, ni un essai il y a moins de
-- 15 minutes. Adresse du titulaire de la légère (compte actif rattaché) ; nom de l'officine qui demande ; JAMAIS de produit ni de patient.
CREATE OR REPLACE FUNCTION cloud_legere_avis_a_envoyer(p_limite int)
RETURNS TABLE (demande_id uuid, nature text, email text, officine text, echeance timestamptz)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_confrere_expirer();
    RETURN QUERY
    SELECT a.id, a.nature, cd.email, coalesce(o.nom, f.libelle), a.echeance
    FROM (SELECT d.id, n.nature, d.emettrice, d.destinataire, d.echeance
          FROM demande_officine d
          CROSS JOIN (VALUES ('arrivee'), ('rappel')) AS n(nature)
          JOIN officine l ON l.id = d.destinataire AND l.type = 'legere'
          WHERE d.etat = 'envoyee' AND d.echeance > now()
            AND (n.nature = 'arrivee' OR d.echeance <= now() + interval '2 hours')
            AND NOT EXISTS (SELECT 1 FROM demande_legere_avis v WHERE v.demande_id = d.id AND v.nature = n.nature
                            AND (v.envoye_le IS NOT NULL OR v.essais >= 3 OR v.prochain_essai > now()))
            AND cloud_legere_service_ouvert(d.destinataire, 'echanges')
            AND cloud_relation_legere_acceptee(d.emettrice, d.destinataire)) a
    JOIN officine f ON f.id = a.emettrice
    LEFT JOIN reseau_officine o ON o.officine_id = a.emettrice
    JOIN compte_officine x ON x.officine_id = a.destinataire AND x.retire_le IS NULL
    JOIN compte_distant cd ON cd.id = x.compte_id AND cd.actif AND cd.role = 'titulaire' AND cd.email IS NOT NULL
    ORDER BY a.echeance, a.id, a.nature
    LIMIT least(greatest(coalesce(p_limite, 50), 1), 200);
END $$;

-- Envoi (p_ok) ou échec d'un avis : envoi noté une fois ; échec compté (3 essais au plus, prochain dans 15 minutes). Journal de la légère
-- (n° DEM et nature, jamais l'adresse). Rien pour une demande ou une nature inconnue.
CREATE OR REPLACE FUNCTION cloud_legere_avis_noter(p_demande uuid, p_nature text, p_ok boolean) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE d demande_officine;
BEGIN
    IF p_nature IS NULL OR p_nature NOT IN ('arrivee', 'rappel') OR p_ok IS NULL THEN RETURN; END IF;
    SELECT * INTO d FROM demande_officine x WHERE x.id = p_demande;
    IF d.id IS NULL THEN RETURN; END IF;
    INSERT INTO demande_legere_avis AS v (demande_id, nature, essais, prochain_essai, envoye_le)
    VALUES (p_demande, p_nature, 1, now() + interval '15 minutes', CASE WHEN p_ok THEN now() END)
    ON CONFLICT (demande_id, nature) DO UPDATE
        SET essais = least(v.essais + 1, 3), prochain_essai = now() + interval '15 minutes', envoye_le = coalesce(v.envoye_le, EXCLUDED.envoye_le);
    PERFORM cloud_journaliser(d.destinataire, NULL, CASE WHEN p_ok THEN 'confrere_avis_courriel' ELSE 'confrere_avis_courriel_echec' END,
        format('courriel %s de la demande %s %s', CASE WHEN p_nature = 'arrivee' THEN 'd''arrivée' ELSE 'de rappel' END, d.numero,
               CASE WHEN p_ok THEN 'envoyé au titulaire' ELSE 'non envoyé' END));
END $$;

-- ---- 5. Droits : rien pour PUBLIC ; internes à personne ; écrans au rôle des écrans ; courriels à l'API du central ----
DO $droits_fonctions$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_legere_raison_refus(text,text)', 'cloud_legere_raisons_refus()'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_ecran_titulaire_legere_demandes(text,uuid,text,integer,integer)',
                             'cloud_ecran_titulaire_legere_demande_repondre(text,uuid,uuid,boolean,text,text,jsonb)',
                             'cloud_ecran_titulaire_legere_demandes_compteur(text,uuid)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_legere_avis_a_envoyer(integer)', 'cloud_legere_avis_noter(uuid,text,boolean)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f);
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_legere_raisons_refus() IS 'Lot 6 H2-2 (script 122) : raisons de refus d''une demande par une officine légère (liste fixe, Q7).';
COMMENT ON FUNCTION cloud_legere_raison_refus(text, text) IS 'Lot 6 H2-2 (script 122) : raison enregistrée (libellé de la liste, ou texte de 3 à 200 caractères pour « autre ») ; interne.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_demandes(text, uuid, text, integer, integer) IS 'Lot 6 H2-2 (script 122) : demandes reçues par l''officine légère du titulaire (paginées, filtre d''état) ; aucune donnée du patient.';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_demande_repondre(text, uuid, uuid, boolean, text, text, jsonb) IS 'Lot 6 H2-2 (script 122) : le titulaire léger accepte (boîtes accordées) ou refuse (raison de la liste) une demande reçue, sans code (Q2).';
COMMENT ON FUNCTION cloud_ecran_titulaire_legere_demandes_compteur(text, uuid) IS 'Lot 6 H2-2 (script 122) : nombre de demandes à traiter pour le bandeau et le son du portail ; ne prolonge pas la session, n''écrit rien.';
COMMENT ON FUNCTION cloud_legere_avis_a_envoyer(integer) IS 'Lot 6 H2-2 (script 122) : courriels d''arrivée et de rappel (2 h avant l''échéance) à envoyer au titulaire léger ; aucun produit ni patient.';
COMMENT ON FUNCTION cloud_legere_avis_noter(uuid, text, boolean) IS 'Lot 6 H2-2 (script 122) : envoi ou échec d''un courriel à la légère (3 essais au plus) ; journal sans adresse.';
