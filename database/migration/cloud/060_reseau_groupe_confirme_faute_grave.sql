-- =====================================================================
-- 060 -- Réseaux d'officines : groupe confirmé par chaque officine (M3), rappel avant expulsion et faute grave prouvée (B2)
--   Décisions du titulaire du 2026-11-29.
--   * M3 : le groupe du titulaire n'existe que si CHAQUE officine l'a confirmé depuis son poste. Sans confirmation, aucune officine n'est
--     dans le groupe d'une autre (cloud_reseau_groupe_officines). reseau_groupe_confirmation : une ligne par officine qui a confirmé ;
--     cloud_poste_reseau_groupe_confirmer(certificat, confirme) et cloud_poste_reseau_groupe_etat(certificat) pour le poste (API centrale
--     des réseaux). TRANSITION : aucune confirmation n'existe au passage du script : les groupes existants sont INACTIFS tant que chaque
--     officine n'a pas confirmé.
--   * B2 : (1) un vote d'expulsion proposé par un membre est refusé (statut « rappel ») tant que le membre visé n'a pas reçu un rappel à
--     l'ordre (signalement de palier « rappel » dans ce réseau) ; (2) exception : « faute grave » (divulgation des données du réseau,
--     usurpation d'identité, fraude ou falsification) : le membre dépose une demande avec les faits (reseau_faute_grave) ; elle est
--     soumise à l'éditeur ; le vote d'expulsion ne s'ouvre qu'après sa décision « prouvée » ; « non prouvée » : demande refusée et
--     membre informé ; tout est journalisé.
--   * Un vote d'expulsion ne peut jamais être proposé directement avec la catégorie « faute_grave » (liste de catégories élargie
--     seulement pour les votes ouverts par cette décision de l'éditeur).
--   * Membres dont l'officine est résiliée : exclus du seuil de 3 membres (proposition de vote).
--   Droit d'ouverture des écrans du titulaire : « reseaux » (055). Prérequis : 059. Idempotent. À passer après 059.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_vote_votant') IS NULL THEN
        RAISE EXCEPTION 'Script 059 absent : le passer avant 060. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. M3 : confirmation du groupe par chaque officine ----
CREATE TABLE IF NOT EXISTS reseau_groupe_confirmation (
    officine_id  uuid PRIMARY KEY REFERENCES officine (id),
    confirmee_le timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE reseau_groupe_confirmation IS 'Réseau (script 060) : officines qui ont confirmé, depuis leur poste, leur appartenance au groupe du titulaire ; le groupe n''existe que si chacune a confirmé.';

-- Autres officines du groupe : même compte titulaire actif, rattachements en cours, officines non parties, ET confirmation des deux officines
CREATE OR REPLACE FUNCTION cloud_reseau_groupe_officines(p_officine uuid) RETURNS SETOF uuid
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT DISTINCT b.officine_id
    FROM compte_officine a
    JOIN compte_distant c ON c.id = a.compte_id AND c.role = 'titulaire' AND c.actif
    JOIN compte_officine b ON b.compte_id = a.compte_id AND b.retire_le IS NULL AND b.officine_id <> p_officine
    JOIN officine o ON o.id = b.officine_id AND o.resiliee_le IS NULL
    WHERE a.officine_id = p_officine AND a.retire_le IS NULL
      AND EXISTS (SELECT 1 FROM reseau_groupe_confirmation k WHERE k.officine_id = p_officine)
      AND EXISTS (SELECT 1 FROM reseau_groupe_confirmation k WHERE k.officine_id = b.officine_id)
$$;

-- Confirmation (ou retrait de la confirmation) depuis le poste. Statuts : ok. Journal de l'officine.
CREATE OR REPLACE FUNCTION cloud_poste_reseau_groupe_confirmer(p_certificat text, p_confirme boolean)
RETURNS TABLE (statut text, confirme boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    IF p_confirme IS NULL THEN
        RETURN QUERY SELECT 'format'::text, false; RETURN;
    END IF;
    IF p_confirme THEN
        INSERT INTO reseau_groupe_confirmation (officine_id) VALUES (v_off) ON CONFLICT (officine_id) DO NOTHING;
    ELSE
        DELETE FROM reseau_groupe_confirmation WHERE officine_id = v_off;
    END IF;
    PERFORM cloud_journaliser(v_off, p_certificat, 'reseau_groupe_confirmation',
        CASE WHEN p_confirme THEN 'appartenance au groupe du titulaire confirmée depuis le poste' ELSE 'confirmation du groupe du titulaire retirée depuis le poste' END);
    RETURN QUERY SELECT 'ok'::text, p_confirme;
END $$;

-- État pour le poste : cette officine a-t-elle confirmé, combien d'autres officines du même titulaire, combien ont confirmé
CREATE OR REPLACE FUNCTION cloud_poste_reseau_groupe_etat(p_certificat text)
RETURNS TABLE (confirme boolean, confirmee_le timestamptz, autres_officines integer, autres_confirmees integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat);
BEGIN
    RETURN QUERY
        SELECT EXISTS (SELECT 1 FROM reseau_groupe_confirmation k WHERE k.officine_id = v_off),
               (SELECT k.confirmee_le FROM reseau_groupe_confirmation k WHERE k.officine_id = v_off),
               (SELECT count(DISTINCT b.officine_id)::int FROM compte_officine a
                JOIN compte_distant c ON c.id = a.compte_id AND c.role = 'titulaire' AND c.actif
                JOIN compte_officine b ON b.compte_id = a.compte_id AND b.retire_le IS NULL AND b.officine_id <> v_off
                JOIN officine o ON o.id = b.officine_id AND o.resiliee_le IS NULL
                WHERE a.officine_id = v_off AND a.retire_le IS NULL),
               (SELECT count(DISTINCT b.officine_id)::int FROM compte_officine a
                JOIN compte_distant c ON c.id = a.compte_id AND c.role = 'titulaire' AND c.actif
                JOIN compte_officine b ON b.compte_id = a.compte_id AND b.retire_le IS NULL AND b.officine_id <> v_off
                JOIN officine o ON o.id = b.officine_id AND o.resiliee_le IS NULL
                JOIN reseau_groupe_confirmation k ON k.officine_id = b.officine_id
                WHERE a.officine_id = v_off AND a.retire_le IS NULL);
END $$;

-- ---- 2. B2 : faute grave soumise à l'éditeur ----
DO $$
DECLARE v_nom text;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'reseau_vote'::regclass AND contype = 'c' AND pg_get_constraintdef(oid) LIKE '%faute_grave%') THEN
        FOR v_nom IN SELECT conname FROM pg_constraint WHERE conrelid = 'reseau_vote'::regclass AND contype = 'c' AND pg_get_constraintdef(oid) LIKE '%comportement_signale%' LOOP
            EXECUTE format('ALTER TABLE reseau_vote DROP CONSTRAINT %I', v_nom);
        END LOOP;
        ALTER TABLE reseau_vote ADD CONSTRAINT ck_reseau_vote_raison_categorie
            CHECK (raison_categorie IN ('comportement_signale', 'accord_non_respecte', 'autre', 'faute_grave'));
    END IF;
END $$;

CREATE TABLE IF NOT EXISTS reseau_faute_grave (
    id               bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    entraide_id      uuid NOT NULL REFERENCES reseau_entraide (id),
    vise_officine    uuid NOT NULL REFERENCES officine (id),
    demande_officine uuid NOT NULL REFERENCES officine (id),
    demande_compte   uuid NOT NULL REFERENCES compte_distant (id),
    motif            text NOT NULL CHECK (motif IN ('divulgation_donnees', 'usurpation_identite', 'fraude_falsification')),
    faits            text NOT NULL CHECK (length(faits) BETWEEN 10 AND 500),
    deposee_le       timestamptz NOT NULL DEFAULT now(),
    statut           text NOT NULL DEFAULT 'ouverte' CHECK (statut IN ('ouverte', 'prouvee', 'non_prouvee')),
    decide_le        timestamptz,
    decide_compte    uuid REFERENCES compte_distant (id),
    decision_texte   text CHECK (length(decision_texte) <= 300),
    vote_id          bigint REFERENCES reseau_vote (id),
    CHECK (vise_officine <> demande_officine)
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_reseau_faute_grave_ouverte ON reseau_faute_grave (entraide_id, vise_officine) WHERE statut = 'ouverte';
CREATE INDEX IF NOT EXISTS ix_reseau_faute_grave_demande ON reseau_faute_grave (demande_officine, deposee_le);
COMMENT ON TABLE reseau_faute_grave IS 'Réseau (script 060) : demandes d''expulsion pour faute grave (divulgation, usurpation, fraude), soumises à l''éditeur ; le vote ne s''ouvre qu''après la décision « prouvée ».';

DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['reseau_groupe_confirmation', 'reseau_faute_grave'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', r);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', r); END IF;
    END LOOP;
END $droits$;

CREATE OR REPLACE FUNCTION cloud_reseau_faute_motif_libelle(p_motif text) RETURNS text
LANGUAGE sql IMMUTABLE AS $$
    SELECT CASE p_motif WHEN 'divulgation_donnees' THEN 'divulgation des données du réseau' WHEN 'usurpation_identite' THEN 'usurpation d''identité'
                        WHEN 'fraude_falsification' THEN 'fraude ou falsification' ELSE p_motif END
$$;

-- Proposition d'un vote par un membre (053) : rappel à l'ordre préalable exigé pour une expulsion (statut « rappel ») ; la catégorie
-- « faute_grave » passe seulement par la demande à l'éditeur. Statuts : ok, refuse, reseau, petit, objet, vise, rappel, raison, deja_ce_mois,
-- deja_ouvert, intitule, nom_refuse, intitule_indisponible (F6 : nom d'une officine non membre ou réseau déjà nommé, sans les distinguer), visibilite, meme, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_proposer_vote(p_empreinte_jeton text, p_officine uuid, p_entraide uuid, p_objet text,
    p_vise uuid, p_valeur text, p_categorie text, p_texte text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; e reseau_entraide; v_val text := btrim(regexp_replace(coalesce(p_valeur, ''), '\s+', ' ', 'g'));
        v_txt text := nullif(btrim(regexp_replace(coalesce(p_texte, ''), '\s+', ' ', 'g')), ''); v_cle text; v_id bigint;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_vote');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    PERFORM cloud_reseau_clore_votes();
    SELECT * INTO e FROM reseau_entraide x WHERE x.id = p_entraide AND x.dissous_le IS NULL;
    v_cle := cloud_entraide_cle(v_val);
    r := CASE WHEN e.id IS NULL OR NOT cloud_reseau_membre(p_officine, p_entraide) THEN 'reseau'
              WHEN cloud_entraide_membres_actifs(p_entraide) < 3 THEN 'petit'
              WHEN p_objet IS NULL OR p_objet NOT IN ('expulsion', 'intitule', 'visibilite') THEN 'objet'
              WHEN p_objet = 'expulsion' AND (p_vise IS NULL OR p_vise = p_officine OR NOT cloud_reseau_membre(p_vise, p_entraide)) THEN 'vise'
              WHEN p_objet = 'expulsion' AND NOT EXISTS (SELECT 1 FROM reseau_signalement s WHERE s.officine_id = p_vise
                   AND s.reseau = 'entraide:' || p_entraide AND s.palier = 'rappel') THEN 'rappel'
              WHEN p_objet = 'expulsion' AND (p_categorie IS NULL OR p_categorie NOT IN ('comportement_signale', 'accord_non_respecte', 'autre')
                   OR (p_categorie = 'autre' AND v_txt IS NULL) OR length(v_txt) > 300 OR v_txt ~ '[<>[:cntrl:]]') THEN 'raison'
              WHEN p_objet = 'expulsion' AND EXISTS (SELECT 1 FROM reseau_vote x WHERE x.entraide_id = p_entraide AND x.objet = 'expulsion'
                   AND x.vise_officine = p_vise AND x.demande_officine = p_officine AND x.ouvert_le > now() - interval '1 month') THEN 'deja_ce_mois'
              WHEN EXISTS (SELECT 1 FROM reseau_vote x WHERE x.entraide_id = p_entraide AND x.objet = p_objet AND x.statut = 'ouvert'
                   AND x.vise_officine IS NOT DISTINCT FROM CASE WHEN p_objet = 'expulsion' THEN p_vise END) THEN 'deja_ouvert'
              WHEN p_objet = 'intitule' AND (length(v_val) NOT BETWEEN 3 AND 60 OR v_val ~ '[<>[:cntrl:]]' OR length(v_cle) < 3) THEN 'intitule'
              WHEN p_objet = 'intitule' AND v_cle = e.intitule_cle THEN 'meme'
              WHEN p_objet = 'intitule' AND EXISTS (SELECT 1 FROM reseau_nom_refuse n WHERE position(n.nom_cle IN v_cle) > 0) THEN 'nom_refuse'
              WHEN p_objet = 'intitule' AND (EXISTS (SELECT 1 FROM officine o WHERE NOT cloud_reseau_membre(o.id, p_entraide)
                   AND cloud_entraide_cle(cloud_entraide_libelle(o.id)) = v_cle)
                   OR EXISTS (SELECT 1 FROM reseau_entraide x WHERE x.intitule_cle = v_cle AND x.dissous_le IS NULL AND x.id <> p_entraide)) THEN 'intitule_indisponible'
              WHEN p_objet = 'visibilite' AND v_val NOT IN ('public', 'prive') THEN 'visibilite'
              WHEN p_objet = 'visibilite' AND v_val = e.visibilite THEN 'meme' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_vote', 'refus', 'proposition:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    v_id := cloud_reseau_ouvrir_vote(p_entraide, p_objet, CASE WHEN p_objet = 'expulsion' THEN p_vise END,
        CASE WHEN p_objet <> 'expulsion' THEN v_val END, CASE WHEN p_objet = 'expulsion' THEN p_categorie END,
        CASE WHEN p_objet = 'expulsion' THEN v_txt END, 'membre', p_officine, v.compte_id);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_vote', 'ok', 'proposition:' || p_objet || ':' || v_id);
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_vote_propose',
        format('vote « %s » proposé dans le réseau d''entraide %s, 72 heures, compte n° %s', p_objet, left(p_entraide::text, 8), left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Demande d'expulsion pour faute grave (membre). Statuts : ok, refuse, reseau (non membre ou dissous), petit (moins de 3 membres), vise,
-- motif (liste fermée : divulgation_donnees, usurpation_identite, fraude_falsification), texte (faits : 10 à 500 caractères, texte simple),
-- deja_ouverte (une demande ouverte par membre visé et par réseau), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_faute_grave(p_empreinte_jeton text, p_officine uuid, p_entraide uuid, p_vise uuid,
    p_motif text, p_faits text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; v_txt text := btrim(regexp_replace(coalesce(p_faits, ''), '\s+', ' ', 'g')); v_id bigint;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_faute_grave');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    r := CASE WHEN NOT cloud_reseau_membre(p_officine, p_entraide) THEN 'reseau'
              WHEN cloud_entraide_membres_actifs(p_entraide) < 3 THEN 'petit'
              WHEN p_vise IS NULL OR p_vise = p_officine OR NOT cloud_reseau_membre(p_vise, p_entraide) THEN 'vise'
              WHEN p_motif IS NULL OR p_motif NOT IN ('divulgation_donnees', 'usurpation_identite', 'fraude_falsification') THEN 'motif'
              WHEN length(v_txt) NOT BETWEEN 10 AND 500 OR v_txt ~ '[<>[:cntrl:]]' THEN 'texte'
              WHEN EXISTS (SELECT 1 FROM reseau_faute_grave f WHERE f.entraide_id = p_entraide AND f.vise_officine = p_vise AND f.statut = 'ouverte') THEN 'deja_ouverte' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_faute_grave', 'refus', 'faute:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO reseau_faute_grave (entraide_id, vise_officine, demande_officine, demande_compte, motif, faits)
    VALUES (p_entraide, p_vise, p_officine, v.compte_id, p_motif, v_txt) RETURNING id INTO v_id;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_faute_grave', 'ok', 'faute:' || v_id || ':' || p_motif);
    PERFORM cloud_journaliser(p_officine, NULL, 'reseau_faute_grave',
        format('demande d''expulsion pour faute grave n° %s (%s) soumise à l''éditeur, réseau d''entraide %s, compte n° %s', v_id,
               cloud_reseau_faute_motif_libelle(p_motif), left(p_entraide::text, 8), left(v.compte_id::text, 8)));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Demandes pour faute grave déposées par l'officine, avec la décision de l'éditeur
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_reseau_fautes(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (faute_id bigint, intitule text, vise text, motif_faute text, faits text, deposee_le timestamptz, statut text, decide_le timestamptz,
               decision_texte text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'reseau_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY
        SELECT f.id, e.intitule, cloud_entraide_libelle(f.vise_officine), cloud_reseau_faute_motif_libelle(f.motif), f.faits, f.deposee_le, f.statut,
               f.decide_le, f.decision_texte
        FROM reseau_faute_grave f JOIN reseau_entraide e ON e.id = f.entraide_id
        WHERE f.demande_officine = p_officine
        ORDER BY f.deposee_le DESC LIMIT 50;
END $$;

-- Éditeur : demandes pour faute grave
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_editeur_reseau_fautes(text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_editeur_reseau_fautes : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_fautes(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, faute_id bigint, intitule text, demandeur text, vise text, motif_faute text, faits text, deposee_le timestamptz, statut text,
               decide_le timestamptz, decision_texte text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), f.id, e.intitule, cloud_entraide_libelle(f.demande_officine), cloud_entraide_libelle(f.vise_officine),
               cloud_reseau_faute_motif_libelle(f.motif), f.faits, f.deposee_le, f.statut, f.decide_le, f.decision_texte
        FROM reseau_faute_grave f JOIN reseau_entraide e ON e.id = f.entraide_id
        ORDER BY (f.statut = 'ouverte') DESC, f.deposee_le DESC
        OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Éditeur : décision. « prouvee » ouvre le vote d'expulsion (72 heures, motif « faute grave » + faits) ; « non_prouvee » refuse la demande et en
-- informe le membre. Statuts : ok, faute (inconnue ou déjà décidée), decision, texte (5 à 300 caractères), reseau (réseau dissous, visé non
-- membre ou moins de 3 membres : décider « non_prouvee » reste possible), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_editeur_reseau_faute_decider(p_empreinte_jeton text, p_faute bigint, p_decision text, p_texte text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; f reseau_faute_grave; v_txt text := btrim(regexp_replace(coalesce(p_texte, ''), '\s+', ' ', 'g')); v_vote bigint;
        v_libelle text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('reseau_entraide', 0));
    SELECT * INTO f FROM reseau_faute_grave x WHERE x.id = p_faute FOR UPDATE;
    r := CASE WHEN f.id IS NULL OR f.statut <> 'ouverte' THEN 'faute'
              WHEN p_decision IS NULL OR p_decision NOT IN ('prouvee', 'non_prouvee') THEN 'decision'
              WHEN length(v_txt) NOT BETWEEN 5 AND 300 OR v_txt ~ '[<>[:cntrl:]]' THEN 'texte'
              WHEN p_decision = 'prouvee' AND (NOT EXISTS (SELECT 1 FROM reseau_entraide e WHERE e.id = f.entraide_id AND e.dissous_le IS NULL)
                   OR NOT cloud_reseau_membre(f.vise_officine, f.entraide_id) OR cloud_entraide_membres_actifs(f.entraide_id) < 3) THEN 'reseau' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, f.demande_officine, 'reseau_faute_grave', 'refus', 'decision:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    v_libelle := cloud_reseau_libelle('entraide:' || f.entraide_id);
    IF p_decision = 'prouvee' THEN
        v_vote := cloud_reseau_ouvrir_vote(f.entraide_id, 'expulsion', f.vise_officine, NULL, 'faute_grave',
            left('faute grave prouvée par l''éditeur (' || cloud_reseau_faute_motif_libelle(f.motif) || ') : ' || f.faits, 300), 'membre', f.demande_officine, f.demande_compte);
        UPDATE reseau_faute_grave SET statut = 'prouvee', decide_le = now(), decide_compte = v.compte_id, decision_texte = v_txt, vote_id = v_vote WHERE id = f.id;
        PERFORM cloud_reseau_notifier(f.demande_officine, 'dossier', left(format('Faute grave prouvée par l''éditeur (%s) dans le %s : le vote d''expulsion %s. Détail dans les écrans du serveur central.',
            cloud_reseau_faute_motif_libelle(f.motif), v_libelle, CASE WHEN v_vote IS NULL THEN 'est déjà ouvert' ELSE 'est ouvert pour 72 heures' END), 400));
    ELSE
        UPDATE reseau_faute_grave SET statut = 'non_prouvee', decide_le = now(), decide_compte = v.compte_id, decision_texte = v_txt WHERE id = f.id;
        PERFORM cloud_reseau_notifier(f.demande_officine, 'dossier', left(format('Faute grave non prouvée (%s, %s) : votre demande d''expulsion est refusée par l''éditeur. Détail dans les écrans du serveur central.',
            cloud_reseau_faute_motif_libelle(f.motif), v_libelle), 400));
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, f.demande_officine, 'reseau_faute_grave', 'ok', 'decision:' || f.id || ':' || p_decision);
    PERFORM cloud_journaliser(f.demande_officine, NULL, 'reseau_faute_grave', left(format('demande pour faute grave n° %s décidée par l''éditeur : %s ; %s', f.id, p_decision, v_txt), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 3. Droits ----
REVOKE ALL ON FUNCTION cloud_reseau_groupe_officines(uuid), cloud_poste_reseau_groupe_confirmer(text, boolean), cloud_poste_reseau_groupe_etat(text),
    cloud_reseau_faute_motif_libelle(text), cloud_ecran_titulaire_reseau_proposer_vote(text, uuid, uuid, text, uuid, text, text, text, text),
    cloud_ecran_titulaire_reseau_faute_grave(text, uuid, uuid, uuid, text, text, text), cloud_ecran_titulaire_reseau_fautes(text, uuid),
    cloud_ecran_editeur_reseau_fautes(text, int, int), cloud_ecran_editeur_reseau_faute_decider(text, bigint, text, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_poste_reseau_groupe_confirmer(text, boolean), cloud_poste_reseau_groupe_etat(text) TO pharma_cloud_api;
GRANT EXECUTE ON FUNCTION cloud_ecran_titulaire_reseau_proposer_vote(text, uuid, uuid, text, uuid, text, text, text, text),
    cloud_ecran_titulaire_reseau_faute_grave(text, uuid, uuid, uuid, text, text, text), cloud_ecran_titulaire_reseau_fautes(text, uuid),
    cloud_ecran_editeur_reseau_fautes(text, int, int), cloud_ecran_editeur_reseau_faute_decider(text, bigint, text, text, text) TO pharma_cloud_ecrans;
