-- =====================================================================
-- 128 -- Lot 6 H2-7 : invitation d'une pharmacie hors Tracodex depuis le poste d'une officine équipée (« go all H2 » du titulaire du
--        2026-12-11 ; plan docs/plan-confreres-hors-tracodex.md, Q9 validée : seulement les données de l'OFFICINE invitée).
-- Prérequis : 001 à 127.
--   * invitation_legere : une invitation par fiche confrère du poste (officine qui invite, n° de la fiche au poste) : nom de la pharmacie,
--     wilaya, commune (texte), téléphone de l'officine ; état nouvelle, traitee (l'éditeur l'a prise en charge), ecartee (raison).
--     Aucune donnée personnelle demandée (ni nom du pharmacien, ni courriel) ; aucun droit direct sur la table (RLS, rien pour les rôles).
--   * cloud_poste_legere_inviter (certificat, n° de fiche, nom, wilaya, commune, téléphone) : poste d'une officine équipée non résiliée
--     seulement ; statuts ok, deja (fiche déjà invitée), limite (10 invitations par jour et par officine), nom, wilaya, commune,
--     telephone, officine. Journal de l'officine : wilaya seulement.
--   * Écrans de l'éditeur : cloud_ecran_editeur_legere_invitations (liste filtrée par état, paginée, plus anciennes nouvelles d'abord) et
--     cloud_ecran_editeur_legere_invitation_traiter (traitee ou ecartee avec raison de 3 à 200 caractères ; une seule fois ; journal
--     des accès). L'éditeur crée ensuite l'officine légère par l'écran existant (script 111), après ses vérifications habituelles.
-- Aucune fonction existante n'est redéfinie. Idempotent. Retour : retour/128_invitation_officine_legere_retour.sql (refusé s'il existe
-- une invitation).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_poste_legere_reprise_noter(text,integer,integer)') IS NULL OR to_regclass('public.ref_wilaya') IS NULL THEN
        RAISE EXCEPTION 'Script central 128 : passer d''abord les scripts 001 à 127. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Invitations ----
CREATE TABLE IF NOT EXISTS invitation_legere (
    id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    officine        uuid        NOT NULL REFERENCES officine (id),
    poste_ref       bigint      NOT NULL,
    nom             text        NOT NULL,
    wilaya_code     text        NOT NULL REFERENCES ref_wilaya (code),
    commune         text,
    telephone       text        NOT NULL,
    etat            text        NOT NULL DEFAULT 'nouvelle',
    raison          text,
    cree_le         timestamptz NOT NULL DEFAULT now(),
    traitee_le      timestamptz,
    traitee_par     uuid        REFERENCES compte_distant (id)
);
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_invitation_legere' AND conrelid = 'invitation_legere'::regclass) THEN
        ALTER TABLE invitation_legere ADD CONSTRAINT ck_invitation_legere CHECK (
            poste_ref > 0 AND char_length(btrim(nom)) BETWEEN 2 AND 120 AND (commune IS NULL OR char_length(commune) <= 80)
            AND telephone ~ '^[0-9+][0-9 .]{5,19}$'
            AND etat IN ('nouvelle', 'traitee', 'ecartee')
            AND ((etat = 'nouvelle') = (traitee_le IS NULL AND traitee_par IS NULL))
            AND ((etat = 'ecartee') = (raison IS NOT NULL)) AND (raison IS NULL OR char_length(btrim(raison)) BETWEEN 3 AND 200));
    END IF;
END $garde$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_invitation_legere_fiche ON invitation_legere (officine, poste_ref);
CREATE INDEX IF NOT EXISTS ix_invitation_legere_etat ON invitation_legere (etat, cree_le);
COMMENT ON TABLE invitation_legere IS 'Lot 6 H2-7 (script 128) : pharmacie hors Tracodex invitée depuis le poste d''une officine équipée (données de l''officine seulement) ; traitée ou écartée par l''éditeur ; aucun droit direct.';

DO $droits$
DECLARE r text;
BEGIN
    ALTER TABLE invitation_legere ENABLE ROW LEVEL SECURITY;
    REVOKE ALL ON invitation_legere FROM PUBLIC;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('REVOKE ALL ON invitation_legere FROM %I', r);
        END IF;
    END LOOP;
END $droits$;

-- ---- 2. Poste d'une officine équipée (certificat) ----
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

-- ---- 3. Écrans de l'éditeur ----
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_legere_invitations(p_empreinte_jeton text, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, cree_le timestamptz, nom text, wilaya_code text, wilaya text, commune text, telephone text, etat text,
               raison text, traitee_le timestamptz, invitee_par text, invitee_par_wilaya text, invitations_meme_nom bigint)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 5), 50); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT count(*) OVER (), i.id, i.cree_le, i.nom, i.wilaya_code, w.nom, i.commune, i.telephone, i.etat, i.raison, i.traitee_le,
           coalesce(r.nom, o.libelle), r.wilaya_code,
           (SELECT count(*) FROM invitation_legere j WHERE lower(btrim(j.nom)) = lower(btrim(i.nom)) AND j.wilaya_code = i.wilaya_code)
    FROM invitation_legere i
    JOIN ref_wilaya w ON w.code = i.wilaya_code
    JOIN officine o ON o.id = i.officine
    LEFT JOIN reseau_officine r ON r.officine_id = i.officine
    WHERE p_etat IS NULL OR i.etat = p_etat
    ORDER BY i.etat = 'nouvelle' DESC, CASE WHEN i.etat = 'nouvelle' THEN i.cree_le END ASC, i.cree_le DESC, i.id
    OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Prise en charge (traitee) ou mise à l'écart (ecartee, raison) ; une seule fois. Statuts : ok, inconnu, etat, raison, deja.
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

-- ---- 4. Droits ----
DO $droits_fonctions$
DECLARE f text;
BEGIN
    FOREACH f IN ARRAY ARRAY['cloud_poste_legere_inviter(text,bigint,text,text,text,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f); END IF;
    END LOOP;
    FOREACH f IN ARRAY ARRAY['cloud_ecran_editeur_legere_invitations(text,text,integer,integer)',
                             'cloud_ecran_editeur_legere_invitation_traiter(text,uuid,text,text)'] LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f); END IF;
    END LOOP;
END $droits_fonctions$;

COMMENT ON FUNCTION cloud_poste_legere_inviter(text, bigint, text, text, text, text) IS 'Lot 6 H2-7 (script 128) : invitation d''une pharmacie hors Tracodex par le poste d''une officine équipée (nom, wilaya, commune, téléphone de l''officine ; une fois par fiche ; 10 par jour).';
COMMENT ON FUNCTION cloud_ecran_editeur_legere_invitations(text, text, integer, integer) IS 'Lot 6 H2-7 (script 128) : invitations reçues des postes (éditeur), filtre d''état, paginées.';
COMMENT ON FUNCTION cloud_ecran_editeur_legere_invitation_traiter(text, uuid, text, text) IS 'Lot 6 H2-7 (script 128) : invitation prise en charge ou écartée par l''éditeur (une fois, journal des accès).';
