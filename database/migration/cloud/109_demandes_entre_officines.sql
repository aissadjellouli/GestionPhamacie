-- =====================================================================
-- 109 -- Demande d'un produit à un confrère par le central (lot 2c, « go lot 2c » du titulaire du 2026-12-09)
--   Boîte aux lettres entre officines, sur le modèle de la file des ordonnances Tracodex Qarib (091) : l'officine qui demande dépose
--   la demande ; l'officine destinataire la relève (cloud_poste_confrere_file, relève régulière par l'API de l'officine, connexions
--   toujours initiées par l'officine), y répond (accepte, avec les quantités accordées, ou refuse avec une raison), puis annonce la
--   remise (lots et péremptions) ; l'officine qui demande la clôt à l'arrivée du produit (« reçue ») ou l'annule.
--   * demande_officine : une ligne par demande. Officine du CERTIFICAT seulement (jamais un champ de la requête). Contenu : n° DEM de
--     l'officine qui demande, nom de l'employé qui demande (décision du titulaire), patient qui attend ou revient, produits (nom,
--     n° d'enregistrement, code-barres, quantité ; 20 lignes au plus) ; AUCUNE donnée du patient, ni la raison « malgré le stock ».
--   * Périmètre (décision du titulaire) : officines du GROUPE du titulaire (cloud_reseau_groupe_officines : groupe confirmé par les
--     deux officines) ; toute autre officine est refusée : « indisponible_rs4 » tant que l'interrupteur de l'éditeur (reseau_rs4_reglage)
--     est coupé, « hors_groupe » sinon (les autres réseaux s'ouvriront après la levée des conditions R1 à R6, dans un lot à part).
--     Une pharmacie hors Tracodex n'a pas de demande par le central : son circuit reste local à l'officine (appel, registre).
--   * États : envoyee → acceptee | refusee | annulee | expiree ; acceptee → remise | annulee | expiree ; remise → recue.
--     Échéance : 24 heures après l'envoi (décision O2) ; une demande envoyée ou acceptée échue passe « expiree » à la lecture suivante.
--   * Limites : 30 demandes par jour (jour d'Algérie) et par officine qui demande ; 20 demandes ouvertes au plus vers une même officine.
--   * Journal (cloud_journaliser) des deux officines à chaque étape, sans nom de produit ni d'employé.
--   * Conservation : une demande close (refusée, annulée, expirée, reçue) depuis plus de 90 jours est effacée à la relève.
--   Fonctions cloud_poste_confrere_* : rôle pharma_cloud_api seulement ; aucun droit direct sur la table.
--   Retour : retour/109_demandes_entre_officines_retour.sql (demandes perdues). Prérequis : 108 (et 046, 060, 062). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.materiel_demande') IS NULL OR to_regprocedure('cloud_reseau_groupe_officines(uuid)') IS NULL
       OR to_regclass('public.reseau_rs4_reglage') IS NULL OR to_regclass('public.reseau_officine') IS NULL THEN
        RAISE EXCEPTION 'Scripts 046, 060, 062 et 108 exigés avant 109. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Table ----
CREATE TABLE IF NOT EXISTS demande_officine (
    id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    emettrice       uuid        NOT NULL REFERENCES officine (id),
    destinataire    uuid        NOT NULL REFERENCES officine (id),
    numero          text        NOT NULL CONSTRAINT ck_demande_officine_numero CHECK (numero ~ '^DEM-[0-9]{4}-[0-9]{5,}$'),
    employe         text        NOT NULL CONSTRAINT ck_demande_officine_employe CHECK (char_length(employe) BETWEEN 2 AND 80 AND employe = btrim(employe) AND employe !~ '[[:cntrl:]<>]'),
    patient_attend  boolean     NOT NULL,
    lignes          jsonb       NOT NULL CONSTRAINT ck_demande_officine_lignes CHECK (jsonb_typeof(lignes) = 'array' AND jsonb_array_length(lignes) BETWEEN 1 AND 20),
    etat            text        NOT NULL DEFAULT 'envoyee'
                                CONSTRAINT ck_demande_officine_etat CHECK (etat IN ('envoyee', 'acceptee', 'refusee', 'remise', 'annulee', 'expiree', 'recue')),
    raison          text        CONSTRAINT ck_demande_officine_raison CHECK (raison IS NULL OR (char_length(raison) BETWEEN 3 AND 200 AND raison = btrim(raison) AND raison !~ '[[:cntrl:]<>]')),
    reponse         jsonb       CONSTRAINT ck_demande_officine_reponse CHECK (reponse IS NULL OR jsonb_typeof(reponse) = 'array'),
    remise          jsonb       CONSTRAINT ck_demande_officine_remise CHECK (remise IS NULL OR jsonb_typeof(remise) = 'array'),
    echeance        timestamptz NOT NULL,
    cree_le         timestamptz NOT NULL DEFAULT now(),
    modifie_le      timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ux_demande_officine_numero UNIQUE (emettrice, numero),
    CONSTRAINT ck_demande_officine_deux_officines CHECK (emettrice <> destinataire),
    CONSTRAINT ck_demande_officine_refus CHECK (etat NOT IN ('refusee', 'annulee') OR raison IS NOT NULL),
    CONSTRAINT ck_demande_officine_acceptee CHECK (etat NOT IN ('acceptee', 'remise', 'recue') OR reponse IS NOT NULL),
    CONSTRAINT ck_demande_officine_remise_etat CHECK (etat NOT IN ('remise', 'recue') OR remise IS NOT NULL)
);
CREATE INDEX IF NOT EXISTS ix_demande_officine_destinataire ON demande_officine (destinataire, modifie_le);
CREATE INDEX IF NOT EXISTS ix_demande_officine_emettrice ON demande_officine (emettrice, modifie_le);
CREATE INDEX IF NOT EXISTS ix_demande_officine_ouvertes ON demande_officine (echeance) WHERE etat IN ('envoyee', 'acceptee');
COMMENT ON TABLE demande_officine IS 'Lot 2c (script 109) : demandes d''un produit d''une officine à une officine de son groupe, par le central (24 heures) ; aucune donnée du patient ; aucun droit direct.';

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE demande_officine ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON demande_officine FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON demande_officine FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- ---- 2. Fonctions internes (jamais accordées) ----
-- Texte d'une ligne : espaces de bord retirés, vide = NULL
CREATE OR REPLACE FUNCTION cloud_confrere_texte(p text) RETURNS text
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$ SELECT nullif(btrim(p), '') $$;

-- Demandes échues : envoyées ou acceptées dont l'échéance est passée
CREATE OR REPLACE FUNCTION cloud_confrere_expirer() RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path = public, pg_temp AS $$
    UPDATE demande_officine SET etat = 'expiree', modifie_le = now() WHERE etat IN ('envoyee', 'acceptee') AND echeance <= now();
$$;

-- Lignes d'une demande, mises en forme ; NULL si une ligne est invalide.
-- Entrée : [{produit, num_enregistrement, code_barre, quantite}] ; sortie : [{rang, produit, num_enregistrement, code_barre, quantite}]
CREATE OR REPLACE FUNCTION cloud_confrere_lignes(p jsonb) RETURNS jsonb
LANGUAGE plpgsql IMMUTABLE SET search_path = public, pg_temp AS $$
DECLARE e jsonb; n int := 0; r jsonb := '[]'::jsonb; v_produit text; v_num text; v_code text; v_q int;
BEGIN
    IF p IS NULL OR jsonb_typeof(p) <> 'array' OR jsonb_array_length(p) NOT BETWEEN 1 AND 20 THEN RETURN NULL; END IF;
    FOR e IN SELECT x FROM jsonb_array_elements(p) x LOOP
        IF jsonb_typeof(e) <> 'object' OR jsonb_typeof(e -> 'quantite') IS DISTINCT FROM 'number' THEN RETURN NULL; END IF;
        n := n + 1;
        v_produit := cloud_confrere_texte(e ->> 'produit');
        v_num := cloud_confrere_texte(e ->> 'num_enregistrement');
        v_code := cloud_confrere_texte(e ->> 'code_barre');
        IF (e ->> 'quantite') !~ '^[0-9]{1,3}$' THEN RETURN NULL; END IF;
        v_q := (e ->> 'quantite')::int;
        IF v_produit IS NULL OR char_length(v_produit) > 120 OR v_produit ~ '[[:cntrl:]<>]' OR v_q NOT BETWEEN 1 AND 999
           OR (v_num IS NOT NULL AND (char_length(v_num) > 40 OR v_num ~ '[[:cntrl:]<>]'))
           OR (v_code IS NOT NULL AND (char_length(v_code) > 40 OR v_code !~ '^[0-9A-Za-z-]+$')) THEN
            RETURN NULL;
        END IF;
        r := r || jsonb_build_array(jsonb_build_object('rang', n, 'produit', v_produit, 'num_enregistrement', v_num, 'code_barre', v_code, 'quantite', v_q));
    END LOOP;
    RETURN r;
END $$;

-- Quantités accordées : [{rang, quantite}] ; chaque rang de la demande une fois, 0 à la quantité demandée, au moins une > 0
CREATE OR REPLACE FUNCTION cloud_confrere_accordees(p_demande jsonb, p jsonb) RETURNS jsonb
LANGUAGE plpgsql IMMUTABLE SET search_path = public, pg_temp AS $$
DECLARE d jsonb; e jsonb; v_q int; r jsonb := '[]'::jsonb; total int := 0;
BEGIN
    IF p IS NULL OR jsonb_typeof(p) <> 'array' THEN RETURN NULL; END IF;
    IF (SELECT count(*) FROM jsonb_array_elements(p)) <> jsonb_array_length(p_demande) THEN RETURN NULL; END IF;
    FOR d IN SELECT x FROM jsonb_array_elements(p_demande) x LOOP
        SELECT x INTO e FROM jsonb_array_elements(p) x WHERE x ->> 'rang' = d ->> 'rang';
        IF e IS NULL OR (e ->> 'quantite') !~ '^[0-9]{1,3}$' THEN RETURN NULL; END IF;
        v_q := (e ->> 'quantite')::int;
        IF v_q > (d ->> 'quantite')::int THEN RETURN NULL; END IF;
        total := total + v_q;
        r := r || jsonb_build_array(jsonb_build_object('rang', (d ->> 'rang')::int, 'quantite', v_q));
    END LOOP;
    RETURN CASE WHEN total > 0 THEN r END;
END $$;

-- Remise : [{rang, lot, peremption (AAAA-MM-JJ), quantite}] ; rangs accordés seulement, total par rang égal à la quantité accordée
CREATE OR REPLACE FUNCTION cloud_confrere_remise(p_accordees jsonb, p jsonb) RETURNS jsonb
LANGUAGE plpgsql STABLE SET search_path = public, pg_temp AS $$
DECLARE e jsonb; a jsonb; r jsonb := '[]'::jsonb; v_lot text; v_q int; v_date date;
BEGIN
    IF p IS NULL OR jsonb_typeof(p) <> 'array' OR jsonb_array_length(p) NOT BETWEEN 1 AND 60 THEN RETURN NULL; END IF;
    FOR e IN SELECT x FROM jsonb_array_elements(p) x LOOP
        v_lot := cloud_confrere_texte(e ->> 'lot');
        IF (e ->> 'quantite') !~ '^[0-9]{1,3}$' OR (e ->> 'peremption') !~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}$'
           OR v_lot IS NULL OR char_length(v_lot) > 40 OR v_lot ~ '[[:cntrl:]<>]' THEN RETURN NULL; END IF;
        BEGIN v_date := (e ->> 'peremption')::date; EXCEPTION WHEN others THEN RETURN NULL; END;
        v_q := (e ->> 'quantite')::int;
        IF v_q < 1 OR v_date <= current_date
           OR NOT EXISTS (SELECT 1 FROM jsonb_array_elements(p_accordees) x WHERE x ->> 'rang' = e ->> 'rang' AND (x ->> 'quantite')::int > 0) THEN
            RETURN NULL;
        END IF;
        r := r || jsonb_build_array(jsonb_build_object('rang', (e ->> 'rang')::int, 'lot', v_lot, 'peremption', v_date, 'quantite', v_q));
    END LOOP;
    -- Chaque rang accordé est remis en entier
    FOR a IN SELECT x FROM jsonb_array_elements(p_accordees) x WHERE (x ->> 'quantite')::int > 0 LOOP
        IF (SELECT coalesce(sum((x ->> 'quantite')::int), 0) FROM jsonb_array_elements(r) x WHERE x ->> 'rang' = a ->> 'rang') <> (a ->> 'quantite')::int THEN
            RETURN NULL;
        END IF;
    END LOOP;
    RETURN r;
END $$;

-- ---- 3. Poste : officines à qui demander (groupe du titulaire, groupe confirmé par les deux officines) ----
-- Garde de rejeu (2026-12-11) : définition remplacée par le script 121 (relations avec une officine légère) ; rejouer ce script
-- après 121 ne la ramène pas en arrière.
DO $rejeu$ BEGIN
    IF (SELECT p.prosrc FROM pg_proc p WHERE p.oid = to_regprocedure('public.cloud_poste_confrere_officines(text)')) LIKE '%relation_legere%' THEN
        RAISE NOTICE 'cloud_poste_confrere_officines : définition plus récente (script 121) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_confrere_officines(p_certificat text)
RETURNS TABLE (officine_id uuid, nom text, telephone text, wilaya_code text, commune text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
    SELECT g.g, coalesce(o.nom, f.libelle), o.telephone, o.wilaya_code, o.commune
    FROM cloud_reseau_groupe_officines(v_off) AS g(g)
    JOIN officine f ON f.id = g.g
    LEFT JOIN reseau_officine o ON o.officine_id = g.g
    ORDER BY lower(coalesce(o.nom, f.libelle)), g.g;
END $$
$def$;
    END IF;
END $rejeu$;

-- ---- 4. Poste : envoyer une demande ----
-- Statuts : ok (demande déposée, ou déjà déposée sous ce n° : même demande rendue), destinataire (officine inconnue ou la sienne),
-- indisponible_rs4, hors_groupe, numero, employe, lignes, limite (30 par jour), ouvertes (20 ouvertes vers cette officine).
-- Garde de rejeu (2026-12-11) : définition remplacée par le script 121 (relations avec une officine légère) ; rejouer ce script
-- après 121 ne la ramène pas en arrière.
DO $rejeu$ BEGIN
    IF (SELECT p.prosrc FROM pg_proc p WHERE p.oid = to_regprocedure('public.cloud_poste_confrere_demander(text,uuid,text,text,boolean,jsonb)')) LIKE '%cloud_relation_legere_acceptee%' THEN
        RAISE NOTICE 'cloud_poste_confrere_demander : définition plus récente (script 121) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_poste_confrere_demander(p_certificat text, p_destinataire uuid, p_numero text, p_employe text,
                                                         p_patient_attend boolean, p_lignes jsonb)
RETURNS TABLE (statut text, demande_id uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_lignes jsonb; v_id uuid; v_employe text := cloud_confrere_texte(p_employe);
        r text; v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    PERFORM cloud_confrere_expirer();
    SELECT d.id INTO v_id FROM demande_officine d WHERE d.emettrice = v_off AND d.numero = p_numero;
    IF v_id IS NOT NULL THEN RETURN QUERY SELECT 'ok'::text, v_id; RETURN; END IF;
    v_lignes := cloud_confrere_lignes(p_lignes);
    r := CASE
        WHEN p_destinataire IS NULL OR p_destinataire = v_off OR NOT EXISTS (SELECT 1 FROM officine o WHERE o.id = p_destinataire AND o.resiliee_le IS NULL) THEN 'destinataire'
        WHEN NOT EXISTS (SELECT 1 FROM cloud_reseau_groupe_officines(v_off) g WHERE g = p_destinataire)
            THEN CASE WHEN coalesce((SELECT s.active FROM reseau_rs4_reglage s WHERE s.id = 1), false) THEN 'hors_groupe' ELSE 'indisponible_rs4' END
        WHEN p_numero IS NULL OR p_numero !~ '^DEM-[0-9]{4}-[0-9]{5,}$' THEN 'numero'
        WHEN v_employe IS NULL OR char_length(v_employe) NOT BETWEEN 2 AND 80 OR v_employe ~ '[[:cntrl:]<>]' THEN 'employe'
        WHEN p_patient_attend IS NULL OR v_lignes IS NULL THEN 'lignes'
        WHEN (SELECT count(*) FROM demande_officine d WHERE d.emettrice = v_off AND (d.cree_le AT TIME ZONE 'Africa/Algiers')::date = v_jour) >= 30 THEN 'limite'
        WHEN (SELECT count(*) FROM demande_officine d WHERE d.emettrice = v_off AND d.destinataire = p_destinataire AND d.etat IN ('envoyee', 'acceptee', 'remise')) >= 20 THEN 'ouvertes'
    END;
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
END $$
$def$;
    END IF;
END $rejeu$;

-- ---- 5. Poste : file des demandes (reçues et envoyées) modifiées depuis p_depuis ----
-- sens : « recue » (l'officine du certificat est la destinataire) ou « envoyee ». L'autre officine : nom et téléphone (groupe).
-- Garde de rejeu (2026-12-11) : définition remplacée par le script 121 (relations avec une officine légère) ; rejouer ce script
-- après 121 ne la ramène pas en arrière.
DO $rejeu$ BEGIN
    IF (SELECT p.prosrc FROM pg_proc p WHERE p.oid = to_regprocedure('public.cloud_poste_confrere_file(text,timestamptz)')) LIKE '%officine_legere%' THEN
        RAISE NOTICE 'cloud_poste_confrere_file : définition plus récente (script 121) gardée';
    ELSE
        EXECUTE $def$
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
           a.id, coalesce(o.nom, a.libelle), o.telephone, o.wilaya_code,
           d.employe, d.patient_attend, d.lignes, d.etat, d.raison, d.reponse, d.remise, d.echeance, d.cree_le, d.modifie_le
    FROM demande_officine d
    JOIN officine a ON a.id = CASE WHEN d.destinataire = v_off THEN d.emettrice ELSE d.destinataire END
    LEFT JOIN reseau_officine o ON o.officine_id = a.id
    WHERE (d.emettrice = v_off OR d.destinataire = v_off) AND (p_depuis IS NULL OR d.modifie_le > p_depuis)
    ORDER BY d.modifie_le, d.id
    LIMIT 500;
END $$
$def$;
    END IF;
END $rejeu$;

-- ---- 6. Poste de l'officine destinataire : répondre ----
-- Statuts : ok, inconnu (pas une demande reçue par cette officine), fige (déjà répondue, close), expiree, raison (refus sans raison
-- de 3 à 200 caractères), quantites (accordées invalides : chaque ligne, 0 à la quantité demandée, au moins une boîte).
CREATE OR REPLACE FUNCTION cloud_poste_confrere_repondre(p_certificat text, p_demande uuid, p_accepte boolean, p_raison text, p_quantites jsonb)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); d record; v_raison text := cloud_confrere_texte(p_raison); v_q jsonb;
BEGIN
    PERFORM cloud_confrere_expirer();
    SELECT * INTO d FROM demande_officine x WHERE x.id = p_demande AND x.destinataire = v_off FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text; RETURN; END IF;
    IF d.etat = 'expiree' THEN RETURN QUERY SELECT 'expiree'::text; RETURN; END IF;
    IF d.etat <> 'envoyee' THEN RETURN QUERY SELECT 'fige'::text; RETURN; END IF;
    IF p_accepte IS DISTINCT FROM true THEN
        IF v_raison IS NULL OR char_length(v_raison) NOT BETWEEN 3 AND 200 OR v_raison ~ '[[:cntrl:]<>]' THEN RETURN QUERY SELECT 'raison'::text; RETURN; END IF;
        UPDATE demande_officine x SET etat = 'refusee', raison = v_raison, modifie_le = now() WHERE x.id = p_demande;
        PERFORM cloud_journaliser(v_off, p_certificat, 'confrere_demande_refusee_destinataire', format('demande %s refusée', d.numero));
        PERFORM cloud_journaliser(d.emettrice, NULL, 'confrere_demande_refusee_destinataire', format('demande %s refusée par le confrère', d.numero));
        RETURN QUERY SELECT 'ok'::text; RETURN;
    END IF;
    v_q := cloud_confrere_accordees(d.lignes, p_quantites);
    IF v_q IS NULL THEN RETURN QUERY SELECT 'quantites'::text; RETURN; END IF;
    UPDATE demande_officine x SET etat = 'acceptee', reponse = v_q, modifie_le = now() WHERE x.id = p_demande;
    PERFORM cloud_journaliser(v_off, p_certificat, 'confrere_demande_acceptee', format('demande %s acceptée', d.numero));
    PERFORM cloud_journaliser(d.emettrice, NULL, 'confrere_demande_acceptee', format('demande %s acceptée par le confrère', d.numero));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 7. Poste de l'officine destinataire : remise (échange donné validé chez elle, lots et péremptions) ----
-- Statuts : ok, inconnu, fige (pas acceptée), expiree, lots (remise invalide : lots, péremption à venir, quantités accordées en entier).
CREATE OR REPLACE FUNCTION cloud_poste_confrere_remettre(p_certificat text, p_demande uuid, p_lots jsonb)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); d record; v_r jsonb;
BEGIN
    PERFORM cloud_confrere_expirer();
    SELECT * INTO d FROM demande_officine x WHERE x.id = p_demande AND x.destinataire = v_off FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text; RETURN; END IF;
    IF d.etat = 'expiree' THEN RETURN QUERY SELECT 'expiree'::text; RETURN; END IF;
    IF d.etat = 'remise' THEN RETURN QUERY SELECT 'ok'::text; RETURN; END IF;   -- remise répétée (réponse perdue) : même résultat
    IF d.etat <> 'acceptee' THEN RETURN QUERY SELECT 'fige'::text; RETURN; END IF;
    v_r := cloud_confrere_remise(d.reponse, p_lots);
    IF v_r IS NULL THEN RETURN QUERY SELECT 'lots'::text; RETURN; END IF;
    UPDATE demande_officine x SET etat = 'remise', remise = v_r, modifie_le = now() WHERE x.id = p_demande;
    PERFORM cloud_journaliser(v_off, p_certificat, 'confrere_demande_remise', format('demande %s remise (%s lot(s))', d.numero, jsonb_array_length(v_r)));
    PERFORM cloud_journaliser(d.emettrice, NULL, 'confrere_demande_remise', format('demande %s remise par le confrère', d.numero));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 8. Poste de l'officine qui demande : annuler (envoyée ou acceptée) ou clore à l'arrivée (remise → reçue) ----
-- Statuts : ok, inconnu (pas une demande envoyée par cette officine), fige, raison (annulation : 3 à 200 caractères).
CREATE OR REPLACE FUNCTION cloud_poste_confrere_annuler(p_certificat text, p_demande uuid, p_raison text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); d record; v_raison text := cloud_confrere_texte(p_raison);
BEGIN
    PERFORM cloud_confrere_expirer();
    SELECT * INTO d FROM demande_officine x WHERE x.id = p_demande AND x.emettrice = v_off FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text; RETURN; END IF;
    IF d.etat = 'annulee' THEN RETURN QUERY SELECT 'ok'::text; RETURN; END IF;
    IF d.etat NOT IN ('envoyee', 'acceptee') THEN RETURN QUERY SELECT 'fige'::text; RETURN; END IF;
    IF v_raison IS NULL OR char_length(v_raison) NOT BETWEEN 3 AND 200 OR v_raison ~ '[[:cntrl:]<>]' THEN RETURN QUERY SELECT 'raison'::text; RETURN; END IF;
    UPDATE demande_officine x SET etat = 'annulee', raison = v_raison, modifie_le = now() WHERE x.id = p_demande;
    PERFORM cloud_journaliser(v_off, p_certificat, 'confrere_demande_annulee', format('demande %s annulée', d.numero));
    PERFORM cloud_journaliser(d.destinataire, NULL, 'confrere_demande_annulee', format('demande %s annulée par l''officine qui demandait', d.numero));
    RETURN QUERY SELECT 'ok'::text;
END $$;

CREATE OR REPLACE FUNCTION cloud_poste_confrere_cloturer(p_certificat text, p_demande uuid)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); d record;
BEGIN
    SELECT * INTO d FROM demande_officine x WHERE x.id = p_demande AND x.emettrice = v_off FOR UPDATE;
    IF NOT FOUND THEN RETURN QUERY SELECT 'inconnu'::text; RETURN; END IF;
    IF d.etat = 'recue' THEN RETURN QUERY SELECT 'ok'::text; RETURN; END IF;
    IF d.etat <> 'remise' THEN RETURN QUERY SELECT 'fige'::text; RETURN; END IF;
    UPDATE demande_officine x SET etat = 'recue', modifie_le = now() WHERE x.id = p_demande;
    PERFORM cloud_journaliser(v_off, p_certificat, 'confrere_demande_recue', format('demande %s reçue', d.numero));
    PERFORM cloud_journaliser(d.destinataire, NULL, 'confrere_demande_recue', format('demande %s reçue par l''officine qui demandait', d.numero));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 9. Droits : rien pour PUBLIC ; internes à personne ; poste à l'API des postes ----
DO $droits_fonctions$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_confrere\_%' LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
    END LOOP;
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_poste\_confrere\_%' LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f);
    END LOOP;
END $droits_fonctions$;

DO $rejeu$ BEGIN
    IF NOT coalesce((SELECT p.prosrc FROM pg_proc p WHERE p.oid = to_regprocedure('public.cloud_poste_confrere_officines(text)')) LIKE '%relation_legere%', false) THEN
        EXECUTE $com$COMMENT ON FUNCTION cloud_poste_confrere_officines(text) IS 'Lot 2c (script 109) : officines du groupe du titulaire à qui demander un produit (nom, téléphone, wilaya, commune).'$com$;
    END IF;
END $rejeu$;
DO $rejeu$ BEGIN
    IF NOT coalesce((SELECT p.prosrc FROM pg_proc p WHERE p.oid = to_regprocedure('public.cloud_poste_confrere_demander(text,uuid,text,text,boolean,jsonb)')) LIKE '%cloud_relation_legere_acceptee%', false) THEN
        EXECUTE $com$COMMENT ON FUNCTION cloud_poste_confrere_demander(text, uuid, text, text, boolean, jsonb) IS 'Lot 2c (script 109) : demande d''un produit à une officine du groupe (24 heures), idempotente par n° DEM.'$com$;
    END IF;
END $rejeu$;
DO $rejeu$ BEGIN
    IF NOT coalesce((SELECT p.prosrc FROM pg_proc p WHERE p.oid = to_regprocedure('public.cloud_poste_confrere_file(text,timestamptz)')) LIKE '%officine_legere%', false) THEN
        EXECUTE $com$COMMENT ON FUNCTION cloud_poste_confrere_file(text, timestamptz) IS 'Lot 2c (script 109) : demandes reçues et envoyées de l''officine du certificat, modifiées depuis une date ; demandes échues expirées, closes depuis 90 jours effacées.'$com$;
    END IF;
END $rejeu$;
COMMENT ON FUNCTION cloud_poste_confrere_repondre(text, uuid, boolean, text, jsonb) IS 'Lot 2c (script 109) : réponse de l''officine destinataire (quantités accordées, ou refus avec raison).';
COMMENT ON FUNCTION cloud_poste_confrere_remettre(text, uuid, jsonb) IS 'Lot 2c (script 109) : remise annoncée par l''officine destinataire (lots et péremptions de l''échange donné).';
COMMENT ON FUNCTION cloud_poste_confrere_annuler(text, uuid, text) IS 'Lot 2c (script 109) : annulation par l''officine qui demande (envoyée ou acceptée), raison obligatoire.';
COMMENT ON FUNCTION cloud_poste_confrere_cloturer(text, uuid) IS 'Lot 2c (script 109) : produit arrivé chez l''officine qui demande (remise → reçue).';
