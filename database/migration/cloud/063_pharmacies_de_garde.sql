-- =====================================================================
-- 063 -- Pharmacies de garde : tableau de garde par zone (lot RSG, décisions du titulaire du 2026-11-29)
--   * Types de garde : nuit, week_end, ferie. Zone : la commune ou la wilaya de l'officine (une garde « de wilaya » couvre toute la wilaya).
--     Une garde = une officine, une zone, un type, un début et une fin (heure d'Algérie, Africa/Algiers). Aucune durée type n'est supposée :
--     le début et la fin sont saisis ; seule borne de bon sens, 7 jours au plus (faute de frappe sur la date).
--   * DEUX sources du tableau (décisions Q11 et Q15) : (1) le RESPONSABLE DE ZONE saisit le tableau de sa commune, daïra ou wilaya : un compte
--     titulaire désigné par l'éditeur, ou l'éditeur lui-même ; (2) import d'une liste officielle, contrôlée par l'éditeur avant publication
--     (script 064). Chaque officine voit le tableau de sa zone et CONFIRME ses propres gardes (écrans du titulaire, droit « reseaux »).
--   * Ouvert à toutes les officines inscrites au central, même sans partage de stock (décision Q14) : rien ici ne dépend d'une adhésion.
--   * Le poste lit, par son certificat, les gardes du jour de sa zone et les siennes à venir (cloud_poste_garde_etat) : ticket de caisse,
--     afficheur client, écran du poste et rappel la veille (e-mail et poste ; pas de SMS, aucun fournisseur) sont faits par le poste.
--   Tables sans aucun droit direct ; fonctions cloud_ecran_garde_* pour les écrans (rôle pharma_cloud_ecrans), une fonction pour l'API des
--   postes (pharma_cloud_api). Chaque refus et chaque décision au journal des accès ; contrôles AVANT le code de confirmation (une erreur
--   ne consomme pas le code). Codes : action « editeur » (désignation) et action « garde » (saisie, retrait, confirmation).
--   Adresse des officines : colonne reseau_officine.adresse, tenue par un déclencheur propre à ce script (aucune fonction existante
--   redéfinie : pas de garde de rejeu).
--   Prérequis : 061. Idempotent. À passer après 061 (les numéros 062 et 063 sont réservés à d'autres lots, 064 suit).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_poste_reseau_mes_reseaux(text)') IS NULL OR to_regclass('public.ref_commune') IS NULL
       OR to_regprocedure('public.cloud_ecran_ouvrir_titulaire(text,uuid,text,text)') IS NULL THEN
        RAISE EXCEPTION 'Script 063 : passer d''abord les scripts 001 à 061. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Tables ----
CREATE TABLE IF NOT EXISTS garde_responsable (
    id         bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    compte_id  uuid NOT NULL REFERENCES compte_distant (id),
    niveau     text NOT NULL CHECK (niveau IN ('commune', 'daira', 'wilaya')),
    code       text NOT NULL CHECK (code ~ '^[0-9]{1,6}$'),
    designe_le timestamptz NOT NULL DEFAULT now(),
    designe_par uuid REFERENCES compte_distant (id),
    retire_le  timestamptz,
    retire_par uuid REFERENCES compte_distant (id)
);
COMMENT ON TABLE garde_responsable IS 'Pharmacies de garde (script 063) : responsables de zone désignés par l''éditeur (compte titulaire, commune, daïra ou wilaya) ; retrait = date de retrait, jamais d''effacement.';
CREATE UNIQUE INDEX IF NOT EXISTS ux_garde_responsable_actif ON garde_responsable (compte_id, niveau, code) WHERE retire_le IS NULL;

CREATE TABLE IF NOT EXISTS garde (
    id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    officine_id  uuid NOT NULL REFERENCES officine (id),
    zone_niveau  text NOT NULL CHECK (zone_niveau IN ('commune', 'wilaya')),
    zone_code    text NOT NULL CHECK (zone_code ~ '^[0-9]{1,6}$'),
    type         text NOT NULL CHECK (type IN ('nuit', 'week_end', 'ferie')),
    debut        timestamptz NOT NULL,
    fin          timestamptz NOT NULL,
    source       text NOT NULL CHECK (source IN ('saisie', 'import')),
    lot_id       bigint,
    saisie_par   uuid REFERENCES compte_distant (id),
    cree_le      timestamptz NOT NULL DEFAULT now(),
    retiree_le   timestamptz,
    retiree_par  uuid REFERENCES compte_distant (id),
    confirmee_le timestamptz,
    confirmee_par uuid REFERENCES compte_distant (id),
    CONSTRAINT ck_garde_periode CHECK (fin > debut AND fin <= debut + interval '7 days')
);
COMMENT ON TABLE garde IS 'Pharmacies de garde (script 063) : une garde par officine, zone (commune ou wilaya), type, début et fin ; retrait = date de retrait ; confirmation par l''officine (titulaire).';
CREATE UNIQUE INDEX IF NOT EXISTS ux_garde_officine_type_debut ON garde (officine_id, type, debut) WHERE retiree_le IS NULL;
CREATE INDEX IF NOT EXISTS ix_garde_zone ON garde (zone_niveau, zone_code, fin) WHERE retiree_le IS NULL;
CREATE INDEX IF NOT EXISTS ix_garde_officine ON garde (officine_id, fin) WHERE retiree_le IS NULL;

ALTER TABLE reseau_officine ADD COLUMN IF NOT EXISTS adresse text;
COMMENT ON COLUMN reseau_officine.adresse IS 'Adresse de l''officine (script 063), tenue par le miroir pharmacie ; lue seulement pour les pharmacies de garde.';

DO $droits$
DECLARE r text;
BEGIN
    FOREACH r IN ARRAY ARRAY['garde_responsable', 'garde'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', r);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_api') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_api', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_ecrans', r); END IF;
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_etat') THEN EXECUTE format('REVOKE ALL ON %I FROM pharma_cloud_etat', r); END IF;
    END LOOP;
END $droits$;

-- ---- 2. Adresse des officines (déclencheur propre, après trg_reseau_pharmacie) ----
-- Garde de rejeu (script 075) : fonction réécrite par le script 075 (règle unique de l'adresse, jamais tronquée) ; rejouer ce script
-- ensuite la réécrit dans sa forme du 075 (cloud_reseau_adresse_declencheurs), jamais dans l'ancienne.
DO $rejeu$ BEGIN
    IF to_regprocedure('public.cloud_reseau_adresse_declencheurs()') IS NOT NULL THEN
        PERFORM cloud_reseau_adresse_declencheurs();
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_garde_pharmacie_change() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    UPDATE reseau_officine SET adresse = nullif(btrim(NEW.adresse), '') WHERE officine_id = NEW.officine_id AND adresse IS DISTINCT FROM nullif(btrim(NEW.adresse), '');
    RETURN NULL;
END $$;
$def$;
    END IF;
END $rejeu$;
DROP TRIGGER IF EXISTS trg_reseau_pharmacie_garde ON pharmacie;
CREATE TRIGGER trg_reseau_pharmacie_garde AFTER INSERT OR UPDATE ON pharmacie FOR EACH ROW EXECUTE FUNCTION cloud_garde_pharmacie_change();

-- Remplissage initial (miroirs lus officine par officine : RLS forcée)
DO $remplissage$
DECLARE o uuid;
BEGIN
    FOR o IN SELECT id FROM officine LOOP
        PERFORM set_config('app.officine_id', o::text, true);
        -- Garde de rejeu (script 075) : règle unique de l'adresse (jamais tronquée) quand le 075 est passé
        IF to_regprocedure('public.cloud_reseau_adresse_appliquer(uuid,text)') IS NOT NULL THEN
            PERFORM cloud_reseau_adresse_appliquer(o, p.adresse) FROM pharmacie p WHERE p.officine_id = o;
        ELSE
            UPDATE reseau_officine r SET adresse = nullif(btrim(p.adresse), '') FROM pharmacie p
            WHERE r.officine_id = o AND p.officine_id = o AND r.adresse IS DISTINCT FROM nullif(btrim(p.adresse), '');
        END IF;
    END LOOP;
    PERFORM set_config('app.officine_id', '', true);
END $remplissage$;

-- ---- 3. Fonctions internes (jamais accordées) ----
-- Code de zone de l'officine pour un niveau : commune du référentiel (de la bonne wilaya) ou code de wilaya ; NULL si non renseigné
CREATE OR REPLACE FUNCTION cloud_garde_zone_officine(p_officine uuid, p_niveau text) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT CASE p_niveau
        WHEN 'commune' THEN (SELECT c.id::text FROM reseau_officine r JOIN ref_commune c ON c.id = r.commune_id AND c.wilaya_code = r.wilaya_code WHERE r.officine_id = p_officine)
        WHEN 'wilaya' THEN (SELECT w.code FROM reseau_officine r JOIN ref_wilaya w ON w.code = r.wilaya_code WHERE r.officine_id = p_officine)
    END;
$$;

-- Libellé d'une pharmacie pour les listes et les formulaires : « Nom · Commune »
CREATE OR REPLACE FUNCTION cloud_garde_libelle(p_officine uuid) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce(nullif(btrim(r.nom), ''), o.libelle) || ' · ' || coalesce(c.nom, nullif(btrim(r.commune), ''), 'commune non renseignée')
    FROM officine o LEFT JOIN reseau_officine r ON r.officine_id = o.id LEFT JOIN ref_commune c ON c.id = r.commune_id AND c.wilaya_code = r.wilaya_code
    WHERE o.id = p_officine;
$$;

-- Libellé d'une zone de responsabilité (wilaya, daïra ou commune)
CREATE OR REPLACE FUNCTION cloud_garde_libelle_zone(p_niveau text, p_code text) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT CASE p_niveau
        WHEN 'wilaya' THEN (SELECT 'Wilaya ' || w.code || ' · ' || w.nom FROM ref_wilaya w WHERE w.code = p_code)
        WHEN 'daira' THEN (SELECT 'Daïra ' || d.wilaya_code || ' · ' || d.nom FROM ref_daira d WHERE d.id::text = p_code)
        WHEN 'commune' THEN (SELECT 'Commune ' || c.wilaya_code || ' · ' || c.nom FROM ref_commune c WHERE c.id::text = p_code)
    END;
$$;

-- Zone de responsabilité désignée par son libellé ; rien si le libellé est inconnu ou désigne plusieurs zones
CREATE OR REPLACE FUNCTION cloud_garde_zone_depuis_libelle(p_libelle text) RETURNS TABLE (niveau text, code text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_l text := lower(btrim(regexp_replace(coalesce(p_libelle, ''), '\s+', ' ', 'g')));
BEGIN
    IF v_l = '' OR length(v_l) > 200 THEN RETURN; END IF;
    RETURN QUERY
        SELECT x.niveau, x.code FROM (
            SELECT 'wilaya'::text AS niveau, w.code AS code FROM ref_wilaya w WHERE lower('Wilaya ' || w.code || ' · ' || w.nom) = v_l
            UNION ALL SELECT 'daira', d.id::text FROM ref_daira d WHERE lower('Daïra ' || d.wilaya_code || ' · ' || d.nom) = v_l
            UNION ALL SELECT 'commune', c.id::text FROM ref_commune c WHERE lower('Commune ' || c.wilaya_code || ' · ' || c.nom) = v_l) x
        WHERE (SELECT count(*) FROM (
            SELECT 1 FROM ref_wilaya w WHERE lower('Wilaya ' || w.code || ' · ' || w.nom) = v_l
            UNION ALL SELECT 1 FROM ref_daira d WHERE lower('Daïra ' || d.wilaya_code || ' · ' || d.nom) = v_l
            UNION ALL SELECT 1 FROM ref_commune c WHERE lower('Commune ' || c.wilaya_code || ' · ' || c.nom) = v_l) n) = 1;
END $$;

-- Le compte est responsable d'une zone qui couvre (niveau commune ou wilaya, code) : wilaya → sa wilaya et ses communes ; daïra → ses
-- communes ; commune → elle seule
CREATE OR REPLACE FUNCTION cloud_garde_compte_couvre(p_compte uuid, p_niveau text, p_code text) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (
        SELECT 1 FROM garde_responsable r JOIN compte_distant c ON c.id = r.compte_id AND c.actif AND c.role = 'titulaire'
        WHERE r.compte_id = p_compte AND r.retire_le IS NULL AND (
            (r.niveau = 'wilaya' AND p_niveau = 'wilaya' AND r.code = p_code)
            OR (r.niveau = 'wilaya' AND p_niveau = 'commune' AND EXISTS (SELECT 1 FROM ref_commune k WHERE k.id::text = p_code AND k.wilaya_code = r.code))
            OR (r.niveau = 'daira' AND p_niveau = 'commune' AND EXISTS (SELECT 1 FROM ref_commune k WHERE k.id::text = p_code AND k.daira_id::text = r.code))
            OR (r.niveau = 'commune' AND p_niveau = 'commune' AND r.code = p_code)));
$$;

-- Contrôle commun d'une garde (saisie, import, publication) : NULL si elle peut être enregistrée, sinon le motif
--   zone (niveau inconnu), type, periode (début ou fin absente, fin avant le début, plus de 7 jours), passee (déjà terminée),
--   localisation (officine sans commune ou wilaya du référentiel), hors_zone (le responsable ne couvre pas la zone), existe
CREATE OR REPLACE FUNCTION cloud_garde_verifier(p_officine uuid, p_zone text, p_type text, p_debut timestamptz, p_fin timestamptz, p_compte uuid, p_editeur boolean)
RETURNS text
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_code text;
BEGIN
    IF p_zone IS NULL OR p_zone NOT IN ('commune', 'wilaya') THEN RETURN 'zone'; END IF;
    IF p_type IS NULL OR p_type NOT IN ('nuit', 'week_end', 'ferie') THEN RETURN 'type'; END IF;
    IF p_debut IS NULL OR p_fin IS NULL OR p_fin <= p_debut OR p_fin > p_debut + interval '7 days' THEN RETURN 'periode'; END IF;
    IF p_fin <= now() THEN RETURN 'passee'; END IF;
    v_code := cloud_garde_zone_officine(p_officine, p_zone);
    IF v_code IS NULL THEN RETURN 'localisation'; END IF;
    IF NOT coalesce(p_editeur, false) AND NOT cloud_garde_compte_couvre(p_compte, p_zone, v_code) THEN RETURN 'hors_zone'; END IF;
    IF EXISTS (SELECT 1 FROM garde g WHERE g.officine_id = p_officine AND g.type = p_type AND g.debut = p_debut AND g.retiree_le IS NULL) THEN RETURN 'existe'; END IF;
    RETURN NULL;
END $$;

-- Acteur d'un écran de saisie : l'éditeur, ou un compte titulaire désigné responsable d'au moins une zone ; sinon erreur 42501
CREATE OR REPLACE FUNCTION cloud_ecran_garde_acteur(p_empreinte_jeton text, OUT session_id bigint, OUT compte_id uuid, OUT editeur boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_session_ouverte(p_empreinte_jeton);
    IF v.role = 'editeur' THEN
        editeur := true;
    ELSIF v.role = 'titulaire' AND EXISTS (SELECT 1 FROM garde_responsable r WHERE r.compte_id = v.compte_id AND r.retire_le IS NULL) THEN
        editeur := false;
    ELSE
        RAISE EXCEPTION 'écran réservé à l''éditeur et aux responsables de zone' USING ERRCODE = '42501';
    END IF;
    session_id := v.session_id; compte_id := v.compte_id;
END $$;

-- ---- 4. Écrans de l'éditeur : désignation des responsables de zone ----
CREATE OR REPLACE FUNCTION cloud_ecran_garde_zones(p_empreinte_jeton text) RETURNS TABLE (libelle text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT 'Wilaya ' || w.code || ' · ' || w.nom FROM ref_wilaya w
        UNION ALL SELECT 'Daïra ' || d.wilaya_code || ' · ' || d.nom FROM ref_daira d
        UNION ALL SELECT 'Commune ' || c.wilaya_code || ' · ' || c.nom FROM ref_commune c
        ORDER BY 1;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_garde_responsables(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, identifiant text, nom text, niveau text, zone text, designe_le timestamptz, par text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), r.id, c.identifiant, c.nom, r.niveau, cloud_garde_libelle_zone(r.niveau, r.code), r.designe_le, coalesce(p.nom, 'propriétaire de la base')
        FROM garde_responsable r JOIN compte_distant c ON c.id = r.compte_id LEFT JOIN compte_distant p ON p.id = r.designe_par
        WHERE r.retire_le IS NULL
        ORDER BY lower(c.identifiant), r.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Désignation. Statuts : ok, compte (inconnu, inactif ou non titulaire), zone (libellé inconnu ou ambigu), existe, puis ceux du code
CREATE OR REPLACE FUNCTION cloud_ecran_garde_responsable_designer(p_empreinte_jeton text, p_identifiant text, p_zone text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; c compte_distant; z record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('garde_responsable', 0));
    SELECT * INTO c FROM compte_distant x WHERE x.identifiant = lower(btrim(coalesce(p_identifiant, ''))) AND x.role = 'titulaire' AND x.actif;
    SELECT * INTO z FROM cloud_garde_zone_depuis_libelle(p_zone);
    r := CASE WHEN c.id IS NULL THEN 'compte'
              WHEN z.niveau IS NULL THEN 'zone'
              WHEN EXISTS (SELECT 1 FROM garde_responsable g WHERE g.compte_id = c.id AND g.niveau = z.niveau AND g.code = z.code AND g.retire_le IS NULL) THEN 'existe' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde_responsable', 'refus', 'designation:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO garde_responsable (compte_id, niveau, code, designe_par) VALUES (c.id, z.niveau, z.code, v.compte_id);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde_responsable', 'ok', 'designation:' || z.niveau);
    PERFORM cloud_journaliser(NULL, NULL, 'garde_responsable_designe', left(format('responsable de zone désigné (%s) : %s', z.niveau, c.identifiant), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Retrait. Statuts : ok, inconnu, puis ceux du code
CREATE OR REPLACE FUNCTION cloud_ecran_garde_responsable_retirer(p_empreinte_jeton text, p_id bigint, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; g garde_responsable;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('garde_responsable', 0));
    SELECT * INTO g FROM garde_responsable x WHERE x.id = p_id AND x.retire_le IS NULL;
    r := CASE WHEN g.id IS NULL THEN 'inconnu' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde_responsable', 'refus', 'retrait:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE garde_responsable x SET retire_le = now(), retire_par = v.compte_id WHERE x.id = g.id;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde_responsable', 'ok', 'retrait:' || g.niveau);
    PERFORM cloud_journaliser(NULL, NULL, 'garde_responsable_retire', left(format('responsable de zone retiré (%s)', g.niveau), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 5. Écrans du responsable de zone et de l'éditeur : tableau de garde ----
-- Zones du responsable (les siennes ; toutes pour l'éditeur) : libellés, pour l'en-tête de l'écran
CREATE OR REPLACE FUNCTION cloud_ecran_garde_mes_zones(p_empreinte_jeton text) RETURNS TABLE (editeur boolean, zone text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_garde_acteur(p_empreinte_jeton);
    IF v.editeur THEN
        RETURN QUERY SELECT true, NULL::text;
    ELSE
        RETURN QUERY SELECT false, cloud_garde_libelle_zone(r.niveau, r.code) FROM garde_responsable r
            WHERE r.compte_id = v.compte_id AND r.retire_le IS NULL ORDER BY 2;
    END IF;
END $$;

-- Pharmacies que l'acteur peut inscrire (celles de ses zones ; toutes pour l'éditeur), 500 au plus, pour la liste de choix du formulaire
CREATE OR REPLACE FUNCTION cloud_ecran_garde_pharmacies(p_empreinte_jeton text) RETURNS TABLE (libelle text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_garde_acteur(p_empreinte_jeton);
    RETURN QUERY
        SELECT cloud_garde_libelle(o.id) FROM officine o
        WHERE o.resiliee_le IS NULL AND cloud_garde_zone_officine(o.id, 'commune') IS NOT NULL
          AND (v.editeur OR cloud_garde_compte_couvre(v.compte_id, 'commune', cloud_garde_zone_officine(o.id, 'commune'))
               OR cloud_garde_compte_couvre(v.compte_id, 'wilaya', cloud_garde_zone_officine(o.id, 'wilaya')))
        ORDER BY 1 LIMIT 500;
END $$;

-- Tableau des zones de l'acteur, du jour p_du (aujourd'hui par défaut) au jour p_au inclus (30 jours par défaut), type facultatif
CREATE OR REPLACE FUNCTION cloud_ecran_garde_zone_liste(p_empreinte_jeton text, p_du date, p_au date, p_type text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, pharmacie text, zone_niveau text, type text, debut timestamptz, fin timestamptz, source text, confirmee_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
        v_du date := coalesce(p_du, (now() AT TIME ZONE 'Africa/Algiers')::date); v_au date;
BEGIN
    SELECT * INTO v FROM cloud_ecran_garde_acteur(p_empreinte_jeton);
    v_au := least(coalesce(p_au, v_du + 30), v_du + 366);
    RETURN QUERY
        SELECT count(*) OVER (), g.id, cloud_garde_libelle(g.officine_id), g.zone_niveau, g.type, g.debut, g.fin, g.source, g.confirmee_le
        FROM garde g
        WHERE g.retiree_le IS NULL AND g.fin >= (v_du::timestamp AT TIME ZONE 'Africa/Algiers') AND g.debut < ((v_au + 1)::timestamp AT TIME ZONE 'Africa/Algiers')
          AND (p_type IS NULL OR p_type = '' OR g.type = p_type)
          AND (v.editeur OR cloud_garde_compte_couvre(v.compte_id, g.zone_niveau, g.zone_code))
        ORDER BY g.debut, g.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Ajout d'une garde. p_pharmacie : « Nom · Commune » de la liste de choix ; p_zone : commune ou wilaya ; début et fin : heure d'Algérie.
-- Statuts : ok, pharmacie (inconnue), ambigue (plusieurs pharmacies de même libellé), zone, type, periode, passee, localisation,
-- hors_zone, existe, puis ceux du code
CREATE OR REPLACE FUNCTION cloud_ecran_garde_ajouter(p_empreinte_jeton text, p_pharmacie text, p_zone text, p_type text, p_debut timestamp, p_fin timestamp,
                                                      p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; v_off uuid; v_n int; v_debut timestamptz := p_debut AT TIME ZONE 'Africa/Algiers'; v_fin timestamptz := p_fin AT TIME ZONE 'Africa/Algiers';
        v_label text := btrim(regexp_replace(coalesce(p_pharmacie, ''), '\s+', ' ', 'g'));
BEGIN
    SELECT * INTO v FROM cloud_ecran_garde_acteur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('garde', 0));
    SELECT count(*), min(o.id::text)::uuid INTO v_n, v_off FROM officine o WHERE o.resiliee_le IS NULL AND length(v_label) BETWEEN 3 AND 300 AND lower(cloud_garde_libelle(o.id)) = lower(v_label);
    r := CASE WHEN v_n = 0 THEN 'pharmacie' WHEN v_n > 1 THEN 'ambigue' END;
    IF r IS NULL THEN r := cloud_garde_verifier(v_off, p_zone, p_type, v_debut, v_fin, v.compte_id, v.editeur); END IF;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde', 'refus', 'ajout:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO garde (officine_id, zone_niveau, zone_code, type, debut, fin, source, saisie_par)
    VALUES (v_off, p_zone, cloud_garde_zone_officine(v_off, p_zone), p_type, v_debut, v_fin, 'saisie', v.compte_id);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, v_off, 'garde', 'ok', 'ajout:' || p_type);
    PERFORM cloud_journaliser(v_off, NULL, 'garde_ajoutee', left(format('garde %s (%s) inscrite au tableau, à confirmer par l''officine', p_type, p_zone), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Retrait d'une garde (non terminée). Statuts : ok, inconnue, terminee, hors_zone, puis ceux du code
CREATE OR REPLACE FUNCTION cloud_ecran_garde_retirer(p_empreinte_jeton text, p_garde bigint, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; g garde;
BEGIN
    SELECT * INTO v FROM cloud_ecran_garde_acteur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('garde', 0));
    SELECT * INTO g FROM garde x WHERE x.id = p_garde AND x.retiree_le IS NULL;
    r := CASE WHEN g.id IS NULL THEN 'inconnue'
              WHEN g.fin <= now() THEN 'terminee'
              WHEN NOT v.editeur AND NOT cloud_garde_compte_couvre(v.compte_id, g.zone_niveau, g.zone_code) THEN 'hors_zone' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'garde', 'refus', 'retrait:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE garde x SET retiree_le = now(), retiree_par = v.compte_id WHERE x.id = g.id;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, g.officine_id, 'garde', 'ok', 'retrait:' || g.type);
    PERFORM cloud_journaliser(g.officine_id, NULL, 'garde_retiree', left(format('garde %s (%s) retirée du tableau', g.type, g.zone_niveau), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 6. Écrans du titulaire (droit « reseaux » sur l'officine) : ses gardes, le tableau de sa zone, confirmation ----
-- Gardes de l'officine : celles qui ne sont pas terminées depuis plus de 7 jours, la plus proche d'abord
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_gardes(p_empreinte_jeton text, p_officine uuid, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, zone_niveau text, type text, debut timestamptz, fin timestamptz, source text, confirmee_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'gardes_titulaire');
    IF NOT v.ouverte THEN RETURN; END IF;
    RETURN QUERY
        SELECT count(*) OVER (), g.id, g.zone_niveau, g.type, g.debut, g.fin, g.source, g.confirmee_le
        FROM garde g WHERE g.officine_id = p_officine AND g.retiree_le IS NULL AND g.fin > now() - interval '7 days'
        ORDER BY g.debut, g.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Tableau de la zone de l'officine (sa commune et sa wilaya) pour les 30 jours à venir : nom, adresse, téléphone et horaires ; informations publiques
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_garde_tableau(p_empreinte_jeton text, p_officine uuid, p_page int, p_taille int)
RETURNS TABLE (total bigint, nom text, adresse text, telephone text, zone_niveau text, type text, debut timestamptz, fin timestamptz, moi boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
        v_commune text; v_wilaya text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'garde_tableau');
    IF NOT v.ouverte THEN RETURN; END IF;
    v_commune := cloud_garde_zone_officine(p_officine, 'commune'); v_wilaya := cloud_garde_zone_officine(p_officine, 'wilaya');
    RETURN QUERY
        SELECT count(*) OVER (), coalesce(nullif(btrim(r.nom), ''), o.libelle), r.adresse, r.telephone, g.zone_niveau, g.type, g.debut, g.fin, g.officine_id = p_officine
        FROM garde g JOIN officine o ON o.id = g.officine_id AND o.resiliee_le IS NULL LEFT JOIN reseau_officine r ON r.officine_id = g.officine_id
        WHERE g.retiree_le IS NULL AND g.fin > now() AND g.debut < now() + interval '30 days'
          AND ((g.zone_niveau = 'commune' AND g.zone_code = v_commune) OR (g.zone_niveau = 'wilaya' AND g.zone_code = v_wilaya))
        ORDER BY g.debut, g.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Confirmation d'une garde de l'officine par son titulaire. Statuts : ok, inconnue (pas une garde de cette officine), terminee, deja, puis ceux du code
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_garde_confirmer(p_empreinte_jeton text, p_officine uuid, p_garde bigint, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; r text; g garde;
BEGIN
    SELECT * INTO v FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'reseaux', 'garde_confirmer');
    IF NOT v.ouverte THEN RETURN QUERY SELECT 'refuse'::text; RETURN; END IF;
    PERFORM pg_advisory_xact_lock(hashtextextended('garde', 0));
    SELECT * INTO g FROM garde x WHERE x.id = p_garde AND x.officine_id = p_officine AND x.retiree_le IS NULL;
    r := CASE WHEN g.id IS NULL THEN 'inconnue' WHEN g.fin <= now() THEN 'terminee' WHEN g.confirmee_le IS NOT NULL THEN 'deja' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'garde', 'refus', 'confirmation:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE garde x SET confirmee_le = now(), confirmee_par = v.compte_id WHERE x.id = g.id;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'garde', 'ok', 'confirmation:' || g.type);
    PERFORM cloud_journaliser(p_officine, NULL, 'garde_confirmee', left(format('garde %s (%s) confirmée par le titulaire', g.type, g.zone_niveau), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- ---- 7. Poste : gardes du jour de la zone de l'officine et gardes à venir de l'officine (lecture seule, officine du certificat) ----
-- genre « jour » : gardes de la commune et de la wilaya de l'officine qui ne sont pas terminées et commencent avant la fin du jour d'Algérie
-- (200 au plus) ; genre « mienne » : gardes de l'officine dans les 30 jours (60 au plus). Informations publiques (nom, adresse, téléphone).
CREATE OR REPLACE FUNCTION cloud_poste_garde_etat(p_certificat text)
RETURNS TABLE (genre text, zone_niveau text, nom text, adresse text, telephone text, type text, debut timestamptz, fin timestamptz, confirmee boolean, moi boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_commune text; v_wilaya text;
        v_fin_jour timestamptz := (((now() AT TIME ZONE 'Africa/Algiers')::date + 1)::timestamp AT TIME ZONE 'Africa/Algiers');
BEGIN
    v_commune := cloud_garde_zone_officine(v_off, 'commune'); v_wilaya := cloud_garde_zone_officine(v_off, 'wilaya');
    RETURN QUERY
        (SELECT 'jour'::text, g.zone_niveau, coalesce(nullif(btrim(r.nom), ''), o.libelle), r.adresse, r.telephone, g.type, g.debut, g.fin,
                g.confirmee_le IS NOT NULL, g.officine_id = v_off
         FROM garde g JOIN officine o ON o.id = g.officine_id AND o.resiliee_le IS NULL LEFT JOIN reseau_officine r ON r.officine_id = g.officine_id
         WHERE g.retiree_le IS NULL AND g.fin > now() AND g.debut < v_fin_jour
           AND ((g.zone_niveau = 'commune' AND g.zone_code = v_commune) OR (g.zone_niveau = 'wilaya' AND g.zone_code = v_wilaya))
         ORDER BY g.debut, g.id LIMIT 200)
        UNION ALL
        (SELECT 'mienne'::text, g.zone_niveau, NULL::text, NULL::text, NULL::text, g.type, g.debut, g.fin, g.confirmee_le IS NOT NULL, true
         FROM garde g WHERE g.officine_id = v_off AND g.retiree_le IS NULL AND g.fin > now() AND g.debut < now() + interval '30 days'
         ORDER BY g.debut, g.id LIMIT 60);
END $$;

-- ---- 8. Droits : rien pour PUBLIC ; les écrans n'exécutent que leurs fonctions, l'API des postes une seule ----
REVOKE ALL ON FUNCTION cloud_garde_pharmacie_change(), cloud_garde_zone_officine(uuid, text), cloud_garde_libelle(uuid), cloud_garde_libelle_zone(text, text),
    cloud_garde_zone_depuis_libelle(text), cloud_garde_compte_couvre(uuid, text, text),
    cloud_garde_verifier(uuid, text, text, timestamptz, timestamptz, uuid, boolean), cloud_ecran_garde_acteur(text),
    cloud_ecran_garde_zones(text), cloud_ecran_garde_responsables(text, int, int), cloud_ecran_garde_responsable_designer(text, text, text, text),
    cloud_ecran_garde_responsable_retirer(text, bigint, text), cloud_ecran_garde_mes_zones(text), cloud_ecran_garde_pharmacies(text),
    cloud_ecran_garde_zone_liste(text, date, date, text, int, int), cloud_ecran_garde_ajouter(text, text, text, text, timestamp, timestamp, text),
    cloud_ecran_garde_retirer(text, bigint, text), cloud_ecran_titulaire_gardes(text, uuid, int, int), cloud_ecran_titulaire_garde_tableau(text, uuid, int, int),
    cloud_ecran_titulaire_garde_confirmer(text, uuid, bigint, text), cloud_poste_garde_etat(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_garde_zones(text), cloud_ecran_garde_responsables(text, int, int), cloud_ecran_garde_responsable_designer(text, text, text, text),
    cloud_ecran_garde_responsable_retirer(text, bigint, text), cloud_ecran_garde_mes_zones(text), cloud_ecran_garde_pharmacies(text),
    cloud_ecran_garde_zone_liste(text, date, date, text, int, int), cloud_ecran_garde_ajouter(text, text, text, text, timestamp, timestamp, text),
    cloud_ecran_garde_retirer(text, bigint, text), cloud_ecran_titulaire_gardes(text, uuid, int, int), cloud_ecran_titulaire_garde_tableau(text, uuid, int, int),
    cloud_ecran_titulaire_garde_confirmer(text, uuid, bigint, text) TO pharma_cloud_ecrans;
GRANT EXECUTE ON FUNCTION cloud_poste_garde_etat(text) TO pharma_cloud_api;
COMMENT ON FUNCTION cloud_poste_garde_etat(text) IS 'Pharmacies de garde pour le poste (script 063) : gardes du jour de la zone de l''officine du certificat et gardes à venir de l''officine ; lecture seule, informations publiques.';
