-- =====================================================================
-- 110 -- Version légère, étape 1 : socle (« go étape 1 » du titulaire, 2026-12-10 ; plan docs/taches/2026-12-10-version-legere-etape1).
-- Prérequis : 001 à 109 (030 à 032 : comptes et écrans ; 047 : référentiels wilayas et communes ; 065 : codes par action).
--   * officine.type : 'equipee' (défaut, toutes les officines existantes) ou 'legere' ; type figé (le passage au logiciel complet n'est pas
--     étudié : aucun changement de type) ;
--   * officine.agrement_numero : n° d'agrément, sur toute officine (légère ou équipée) ; un même n° (sans espaces, en majuscules) ne
--     peut servir qu'à une officine (repérage des doublons) ;
--   * table officine_legere : vérification par l'éditeur (n° d'agrément, rappel au numéro officiel), fiche (nom, adresse, téléphone,
--     wilaya, commune ; saisie par l'éditeur SEUL), état (active, suspendue, resiliee) ;
--   * interrupteurs à deux niveaux, tous fermés par défaut : legere_service (général) et legere_service_officine (par officine) ;
--     cloud_legere_service_ouvert(officine, service) (interne) : vrai seulement si l'officine est légère, active et non résiliée ET les
--     deux interrupteurs sont ouverts ; toute fonction d'un service de la version légère (étapes suivantes) DOIT l'appeler ;
--   * garde-fous (déclencheurs) : jamais de code d'activation, de certificat ni de code de rattachement pour une officine légère ;
--     un seul compte actif par officine légère (celui du titulaire) ;
--   * écrans de l'éditeur (pharma_cloud_ecrans) : création de l'officine légère ET du compte de son titulaire (droit « consulter »
--     seulement), fiche, état, n° d'agrément, interrupteurs ; code de confirmation, motif, journal des accès et journal de sécurité ;
--   * écrans du titulaire : fiche en lecture et état des services de SON officine légère (droit « consulter »).
-- Idempotent. Retour : retour/110_version_legere_socle_retour.sql (refusé s'il existe une officine légère).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.ref_commune') IS NULL OR to_regclass('public.code_rattachement') IS NULL
       OR to_regprocedure('public.cloud_ecran_controler_code(bigint,text,text)') IS NULL
       OR to_regprocedure('public.cloud_ecran_ouvrir_titulaire(text,uuid,text,text)') IS NULL THEN
        RAISE EXCEPTION 'Script central 110 : passer d''abord les scripts 001 à 109. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Type d'officine et n° d'agrément ----
ALTER TABLE officine ADD COLUMN IF NOT EXISTS type text NOT NULL DEFAULT 'equipee';
ALTER TABLE officine ADD COLUMN IF NOT EXISTS agrement_numero text;
DO $contraintes$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_officine_type' AND conrelid = 'officine'::regclass) THEN
        ALTER TABLE officine ADD CONSTRAINT ck_officine_type CHECK (type IN ('equipee', 'legere'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_officine_agrement' AND conrelid = 'officine'::regclass) THEN
        ALTER TABLE officine ADD CONSTRAINT ck_officine_agrement
            CHECK (agrement_numero IS NULL OR (length(agrement_numero) BETWEEN 3 AND 40 AND agrement_numero !~ '[[:cntrl:]]'));
    END IF;
END $contraintes$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_officine_agrement ON officine (upper(regexp_replace(agrement_numero, '\s', '', 'g')))
    WHERE agrement_numero IS NOT NULL;
COMMENT ON COLUMN officine.type IS 'Script 110 : equipee (logiciel complet, par défaut) ou legere (version légère : ni certificat, ni code d''activation, ni rattachement) ; figé.';
COMMENT ON COLUMN officine.agrement_numero IS 'Script 110 : n° d''agrément de l''officine, saisi par l''éditeur ; unique sans espaces ni casse (repérage des doublons).';

-- ---- 2. Officine légère : vérification, fiche, état ----
CREATE TABLE IF NOT EXISTS officine_legere (
    officine_id      uuid        PRIMARY KEY REFERENCES officine (id) ON UPDATE CASCADE,
    rappel_fait      boolean     NOT NULL CONSTRAINT ck_officine_legere_rappel CHECK (rappel_fait),
    verifie_par      uuid        NOT NULL REFERENCES compte_distant (id),
    verifie_le       timestamptz NOT NULL DEFAULT now(),
    nom              text        NOT NULL CONSTRAINT ck_officine_legere_nom CHECK (length(btrim(nom)) BETWEEN 1 AND 200),
    adresse          text        NOT NULL CONSTRAINT ck_officine_legere_adresse CHECK (length(btrim(adresse)) BETWEEN 5 AND 300),
    telephone        text        NOT NULL CONSTRAINT ck_officine_legere_telephone CHECK (telephone ~ '^\+?[0-9]{8,15}$'),
    wilaya_code      text        NOT NULL REFERENCES ref_wilaya (code),
    commune_id       integer     NOT NULL REFERENCES ref_commune (id),
    accord_publication boolean   NOT NULL DEFAULT false,
    etat             text        NOT NULL DEFAULT 'active' CONSTRAINT ck_officine_legere_etat CHECK (etat IN ('active', 'suspendue', 'resiliee')),
    etat_motif       text        CONSTRAINT ck_officine_legere_etat_motif CHECK (etat_motif IS NULL OR length(etat_motif) BETWEEN 5 AND 300),
    etat_le          timestamptz NOT NULL DEFAULT now(),
    modifie_le       timestamptz
);
COMMENT ON TABLE officine_legere IS 'Script 110 : officine de la version légère (vérification par l''éditeur, fiche saisie par l''éditeur seul, état). Aucun droit direct.';

-- ---- 3. Interrupteurs des services (général, par officine) ----
CREATE TABLE IF NOT EXISTS legere_service (
    service     text        PRIMARY KEY CONSTRAINT ck_legere_service CHECK (service ~ '^[a-z_]{3,30}$'),
    libelle     text        NOT NULL,
    ordre       smallint    NOT NULL,
    ouvert      boolean     NOT NULL DEFAULT false,
    change_le   timestamptz,
    change_par  uuid        REFERENCES compte_distant (id)
);
INSERT INTO legere_service (service, libelle, ordre) VALUES
    ('reseaux', 'Réseaux d''officines', 1),
    ('echanges', 'Échanges entre confrères', 2),
    ('gardes', 'Pharmacies de garde', 3),
    ('recherche', 'Recherche d''un produit', 4),
    ('application_patient', 'Présence dans l''application patient', 5),
    ('annonces', 'Annonces et actualités', 6),
    ('ordonnances', 'Ordonnances des patients', 7)
ON CONFLICT (service) DO NOTHING;
COMMENT ON TABLE legere_service IS 'Script 110 : interrupteur GÉNÉRAL de chaque service de la version légère (fermé par défaut), réglé par l''éditeur. Aucun droit direct.';

CREATE TABLE IF NOT EXISTS legere_service_officine (
    officine_id uuid        NOT NULL REFERENCES officine_legere (officine_id) ON UPDATE CASCADE,
    service     text        NOT NULL REFERENCES legere_service (service),
    ouvert      boolean     NOT NULL DEFAULT false,
    change_le   timestamptz,
    change_par  uuid        REFERENCES compte_distant (id),
    PRIMARY KEY (officine_id, service)
);
COMMENT ON TABLE legere_service_officine IS 'Script 110 : interrupteur PAR OFFICINE de chaque service de la version légère (fermé par défaut). Aucun droit direct.';

-- Service ouvert pour une officine (interne, jamais accordé) : officine légère, active, non résiliée, interrupteurs général ET d'officine ouverts
CREATE OR REPLACE FUNCTION cloud_legere_service_ouvert(p_officine uuid, p_service text) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (
        SELECT 1 FROM officine o
        JOIN officine_legere l ON l.officine_id = o.id AND l.etat = 'active'
        JOIN legere_service s ON s.service = p_service AND s.ouvert
        JOIN legere_service_officine so ON so.officine_id = o.id AND so.service = p_service AND so.ouvert
        WHERE o.id = p_officine AND o.type = 'legere' AND o.resiliee_le IS NULL)
$$;

-- ---- 4. Garde-fous ----
CREATE OR REPLACE FUNCTION cloud_legere_garde_type() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF NEW.type IS DISTINCT FROM OLD.type THEN
        RAISE EXCEPTION 'type d''officine figé (%) : passage au logiciel complet non prévu', OLD.type USING ERRCODE = '42501';
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_officine_type_fige ON officine;
CREATE TRIGGER trg_officine_type_fige BEFORE UPDATE OF type ON officine FOR EACH ROW EXECUTE FUNCTION cloud_legere_garde_type();

-- Jamais de code d'activation, de certificat ni de code de rattachement pour une officine légère
CREATE OR REPLACE FUNCTION cloud_legere_garde_poste() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM officine o WHERE o.id = NEW.officine_id AND o.type = 'legere') THEN
        RAISE EXCEPTION 'officine_legere : % refusé pour une officine de la version légère', TG_TABLE_NAME USING ERRCODE = '42501';
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_code_activation_legere ON code_activation;
CREATE TRIGGER trg_code_activation_legere BEFORE INSERT OR UPDATE OF officine_id ON code_activation FOR EACH ROW EXECUTE FUNCTION cloud_legere_garde_poste();
DROP TRIGGER IF EXISTS trg_certificat_legere ON certificat;
CREATE TRIGGER trg_certificat_legere BEFORE INSERT OR UPDATE OF officine_id ON certificat FOR EACH ROW EXECUTE FUNCTION cloud_legere_garde_poste();
DROP TRIGGER IF EXISTS trg_code_rattachement_legere ON code_rattachement;
CREATE TRIGGER trg_code_rattachement_legere BEFORE INSERT OR UPDATE OF officine_id ON code_rattachement FOR EACH ROW EXECUTE FUNCTION cloud_legere_garde_poste();

-- Un seul compte actif par officine légère (celui du titulaire)
CREATE OR REPLACE FUNCTION cloud_legere_garde_compte() RETURNS trigger
LANGUAGE plpgsql SET search_path = public, pg_temp AS $$
BEGIN
    IF NEW.retire_le IS NULL AND EXISTS (SELECT 1 FROM officine o WHERE o.id = NEW.officine_id AND o.type = 'legere')
       AND EXISTS (SELECT 1 FROM compte_officine x WHERE x.officine_id = NEW.officine_id AND x.retire_le IS NULL AND x.compte_id <> NEW.compte_id) THEN
        RAISE EXCEPTION 'officine_legere : un seul compte (celui du titulaire) par officine de la version légère' USING ERRCODE = '42501';
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_compte_officine_legere ON compte_officine;
CREATE TRIGGER trg_compte_officine_legere BEFORE INSERT OR UPDATE ON compte_officine FOR EACH ROW EXECUTE FUNCTION cloud_legere_garde_compte();

-- ---- 5. Contrôles communs (internes) ----
-- N° d'agrément nettoyé (espaces de bord retirés, contrôles interdits) ou NULL s'il n'a pas la forme attendue
CREATE OR REPLACE FUNCTION cloud_legere_agrement(p text) RETURNS text
LANGUAGE sql IMMUTABLE SET search_path = public, pg_temp AS $$
    SELECT CASE WHEN length(btrim(coalesce(p, ''))) BETWEEN 3 AND 40 AND btrim(p) !~ '[[:cntrl:]]' THEN btrim(p) END
$$;
-- Le n° d'agrément sert-il déjà à une autre officine ?
CREATE OR REPLACE FUNCTION cloud_legere_agrement_pris(p text, p_sauf uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM officine o WHERE o.agrement_numero IS NOT NULL
                   AND upper(regexp_replace(o.agrement_numero, '\s', '', 'g')) = upper(regexp_replace(p, '\s', '', 'g'))
                   AND o.id IS DISTINCT FROM p_sauf)
$$;
-- Fiche : statut du premier champ refusé, NULL si tout va bien
CREATE OR REPLACE FUNCTION cloud_legere_fiche_refus(p_nom text, p_adresse text, p_telephone text, p_wilaya text, p_commune integer) RETURNS text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT CASE
        WHEN length(btrim(coalesce(p_nom, ''))) NOT BETWEEN 1 AND 200 THEN 'nom'
        WHEN length(btrim(coalesce(p_adresse, ''))) NOT BETWEEN 5 AND 300 THEN 'adresse'
        WHEN coalesce(replace(btrim(p_telephone), ' ', ''), '') !~ '^\+?[0-9]{8,15}$' THEN 'telephone'
        WHEN NOT EXISTS (SELECT 1 FROM ref_wilaya w WHERE w.code = p_wilaya) THEN 'wilaya'
        WHEN NOT EXISTS (SELECT 1 FROM ref_commune c WHERE c.id = p_commune AND c.wilaya_code = p_wilaya) THEN 'commune' END
$$;
-- Officine légère connue (pour les écrans de l'éditeur)
CREATE OR REPLACE FUNCTION cloud_legere_existe(p_officine uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT EXISTS (SELECT 1 FROM officine o JOIN officine_legere l ON l.officine_id = o.id WHERE o.id = p_officine AND o.type = 'legere')
$$;

-- ---- 6. Écrans de l'éditeur ----
-- Créer une officine légère ET le compte de son titulaire (droit « consulter » seulement). Statuts : ok, motif, agrement, agrement_pris,
-- rappel, nom, adresse, telephone, wilaya, commune, identifiant, existe, nom_titulaire, email, telephone_titulaire, statuts du code.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_creer(p_empreinte_jeton text, p_empreinte_code text, p_motif text, p_agrement text, p_rappel_fait boolean,
    p_nom text, p_adresse text, p_telephone text, p_wilaya text, p_commune integer,
    p_identifiant text, p_nom_titulaire text, p_telephone_titulaire text, p_email_titulaire text, p_empreinte_mdp text)
RETURNS TABLE (statut text, officine uuid, compte uuid)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; v_off uuid; v_cpt uuid;
        v_motif text := cloud_ecran_motif(p_motif);
        v_agr text := cloud_legere_agrement(p_agrement);
        v_ident text := lower(btrim(coalesce(p_identifiant, '')));
        v_nom_t text := btrim(coalesce(p_nom_titulaire, ''));
        v_tel_t text := nullif(replace(btrim(coalesce(p_telephone_titulaire, '')), ' ', ''), '');
        v_email text := nullif(btrim(coalesce(p_email_titulaire, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_empreinte_mdp IS NULL OR p_empreinte_mdp !~ '^\$2[aby]\$1[2-9]\$[./A-Za-z0-9]{53}$' THEN
        RAISE EXCEPTION 'empreinte BCrypt invalide (coût 12 au moins)' USING ERRCODE = '22023';
    END IF;
    r := CASE WHEN v_motif IS NULL THEN 'motif'
              WHEN v_agr IS NULL THEN 'agrement'
              WHEN cloud_legere_agrement_pris(v_agr, NULL) THEN 'agrement_pris'
              WHEN p_rappel_fait IS NOT TRUE THEN 'rappel' END;
    r := coalesce(r, cloud_legere_fiche_refus(p_nom, p_adresse, p_telephone, p_wilaya, p_commune));
    r := coalesce(r, CASE WHEN v_ident !~ '^[a-z0-9][a-z0-9._-]{2,59}$' THEN 'identifiant'
                          WHEN EXISTS (SELECT 1 FROM compte_distant x WHERE x.identifiant = v_ident) THEN 'existe'
                          WHEN length(v_nom_t) NOT BETWEEN 1 AND 120 THEN 'nom_titulaire'
                          WHEN v_email IS NULL OR length(v_email) > 254 OR v_email !~ '^[^@[:space:]]+@[^@[:space:]]+\.[^@[:space:]]+$' THEN 'email'
                          WHEN v_tel_t IS NOT NULL AND v_tel_t !~ '^\+?[0-9]{8,15}$' THEN 'telephone_titulaire' END);
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'legere_creee', 'refus', r);
        RETURN QUERY SELECT r, NULL::uuid, NULL::uuid; RETURN;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'legere_creee', 'refus', r, NULL);
        RETURN QUERY SELECT r, NULL::uuid, NULL::uuid; RETURN;
    END IF;
    BEGIN
        INSERT INTO officine (libelle, type, agrement_numero) VALUES (btrim(p_nom), 'legere', v_agr) RETURNING id INTO v_off;
        INSERT INTO officine_legere (officine_id, rappel_fait, verifie_par, nom, adresse, telephone, wilaya_code, commune_id)
        VALUES (v_off, true, v.compte_id, btrim(p_nom), btrim(regexp_replace(p_adresse, '[[:cntrl:]]', ' ', 'g')),
                replace(btrim(p_telephone), ' ', ''), p_wilaya, p_commune);
        INSERT INTO legere_service_officine (officine_id, service) SELECT v_off, s.service FROM legere_service s;
        INSERT INTO compte_distant (identifiant, nom, role, empreinte_mot_de_passe, telephone, email, cree_par)
        VALUES (v_ident, v_nom_t, 'titulaire', p_empreinte_mdp, v_tel_t, v_email, 'écran : éditeur n° ' || left(v.compte_id::text, 8) || ' (version légère)')
        RETURNING id INTO v_cpt;
        INSERT INTO compte_officine (compte_id, officine_id, accorde_par, droits)
        VALUES (v_cpt, v_off, 'éditeur : validation version légère', ARRAY['consulter']);
    EXCEPTION WHEN unique_violation THEN
        -- Identifiant ou n° d'agrément pris entre le contrôle et l'insertion : le code est consommé, rien n'est créé
        RETURN QUERY SELECT 'existe'::text, NULL::uuid, NULL::uuid; RETURN;
    END;
    PERFORM cloud_ecran_journaliser(v_cpt, NULL, v_off, 'compte_cree', 'ok', 'editeur:titulaire:legere');
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, v_off, 'legere_creee', 'ok', 'officine:' || left(v_off::text, 8),
        'officine de la version légère créée (agrément vérifié, rappel au numéro officiel fait), compte titulaire n° ' || left(v_cpt::text, 8)
        || ' (droit consulter, mot de passe provisoire) ; motif : ' || v_motif);
    RETURN QUERY SELECT 'ok'::text, v_off, v_cpt;
END $$;

-- Liste des officines légères (filtres : texte sur le nom ou l'agrément, état, wilaya ; page de 10 à 100)
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_legere_liste(text,text,text,text,integer,integer)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_legere_liste : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_legere_liste(p_empreinte_jeton text, p_texte text, p_etat text, p_wilaya text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, nom text, agrement text, wilaya_code text, wilaya text, commune text, etat text, titulaire text,
               services_ouverts bigint, cree_le timestamptz)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := greatest(coalesce(p_page, 1), 1);
        v_texte text := nullif(btrim(coalesce(p_texte, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    WITH f AS (
        SELECT o.id, l.nom, o.agrement_numero, l.wilaya_code, w.nom AS wilaya, c.nom AS commune, l.etat, o.cree_le
        FROM officine o JOIN officine_legere l ON l.officine_id = o.id
        JOIN ref_wilaya w ON w.code = l.wilaya_code JOIN ref_commune c ON c.id = l.commune_id
        WHERE o.type = 'legere'
          AND (v_texte IS NULL OR strpos(lower(l.nom), lower(v_texte)) > 0 OR strpos(lower(coalesce(o.agrement_numero, '')), lower(v_texte)) > 0)
          AND (p_etat IS NULL OR l.etat = p_etat)
          AND (p_wilaya IS NULL OR l.wilaya_code = p_wilaya))
    SELECT count(*) OVER (), f.id, f.nom, f.agrement_numero, f.wilaya_code, f.wilaya, f.commune, f.etat,
           (SELECT cd.identifiant FROM compte_officine x JOIN compte_distant cd ON cd.id = x.compte_id
            WHERE x.officine_id = f.id AND x.retire_le IS NULL LIMIT 1),
           (SELECT count(*) FROM legere_service_officine so JOIN legere_service s ON s.service = so.service
            WHERE so.officine_id = f.id AND so.ouvert AND s.ouvert),
           f.cree_le
    FROM f ORDER BY f.nom, f.id OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Fiche d'une officine légère (éditeur)
-- Garde de rejeu (script 139, carnet des opérations) : définition remplacée par le script 139 ; rejouer ce script ensuite
-- ne la ramène pas en arrière (marqueur : « Script 139 » dans la définition).
DO $rejeu139$ BEGIN
    IF pg_get_functiondef(to_regprocedure('public.cloud_ecran_legere_fiche(text,uuid)')) LIKE '%Script 139%' THEN
        RAISE NOTICE 'cloud_ecran_legere_fiche : définition plus récente (script 139) gardée';
    ELSE
        EXECUTE $def139$
CREATE OR REPLACE FUNCTION cloud_ecran_legere_fiche(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (id uuid, nom text, adresse text, telephone text, wilaya_code text, wilaya text, commune_id integer, commune text, agrement text,
               etat text, etat_motif text, etat_le timestamptz, verifie_le timestamptz, verifie_par text, cree_le timestamptz, modifie_le timestamptz,
               titulaire_identifiant text, titulaire_nom text, titulaire_email text, titulaire_telephone text, titulaire_actif boolean)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
    SELECT o.id, l.nom, l.adresse, l.telephone, l.wilaya_code, w.nom, l.commune_id, c.nom, o.agrement_numero, l.etat, l.etat_motif, l.etat_le,
           l.verifie_le, (SELECT e.nom FROM compte_distant e WHERE e.id = l.verifie_par), o.cree_le, l.modifie_le,
           t.identifiant, t.nom, t.email, t.telephone, t.actif
    FROM officine o JOIN officine_legere l ON l.officine_id = o.id
    JOIN ref_wilaya w ON w.code = l.wilaya_code JOIN ref_commune c ON c.id = l.commune_id
    LEFT JOIN LATERAL (SELECT cd.* FROM compte_officine x JOIN compte_distant cd ON cd.id = x.compte_id
                       WHERE x.officine_id = o.id AND x.retire_le IS NULL LIMIT 1) t ON true
    WHERE o.id = p_officine AND o.type = 'legere';
END $$
$def139$;
    END IF;
END $rejeu139$;

-- Modifier la fiche (éditeur seul). Anciennes valeurs gardées au journal de sécurité. Statuts : ok, inconnue, resiliee, motif, nom, adresse,
-- telephone, wilaya, commune, inchange (rien de changé : aucun code consommé), statuts du code.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_modifier(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid, p_motif text,
    p_nom text, p_adresse text, p_telephone text, p_wilaya text, p_commune integer)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; l officine_legere; r text; v_motif text := cloud_ecran_motif(p_motif);
        v_adr text := btrim(regexp_replace(coalesce(p_adresse, ''), '[[:cntrl:]]', ' ', 'g'));
        v_tel text := replace(btrim(coalesce(p_telephone, '')), ' ', '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO l FROM officine_legere x WHERE x.officine_id = p_officine FOR UPDATE;
    r := CASE WHEN l.officine_id IS NULL OR NOT cloud_legere_existe(p_officine) THEN 'inconnue'
              WHEN l.etat = 'resiliee' THEN 'resiliee'
              WHEN v_motif IS NULL THEN 'motif' END;
    r := coalesce(r, cloud_legere_fiche_refus(p_nom, p_adresse, p_telephone, p_wilaya, p_commune));
    IF r IS NULL AND (btrim(p_nom), v_adr, v_tel, p_wilaya, p_commune) = (l.nom, l.adresse, l.telephone, l.wilaya_code, l.commune_id) THEN
        r := 'inchange';
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'legere_fiche', 'refus', r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'legere_fiche', 'refus', r, NULL);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE officine_legere x SET nom = btrim(p_nom), adresse = v_adr, telephone = v_tel, wilaya_code = p_wilaya, commune_id = p_commune, modifie_le = now()
    WHERE x.officine_id = p_officine;
    UPDATE officine o SET libelle = btrim(p_nom) WHERE o.id = p_officine AND o.libelle <> btrim(p_nom);
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'legere_fiche', 'ok', 'officine:' || left(p_officine::text, 8),
        'fiche modifiée ; avant : ' || l.nom || ' | ' || l.adresse || ' | ' || l.telephone || ' | wilaya ' || l.wilaya_code || ' | commune ' || l.commune_id
        || ' ; motif : ' || v_motif);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Changer l'état : active, suspendue, resiliee (définitif : officine résiliée, compte du titulaire retiré de l'officine).
-- Statuts : ok, inconnue, etat, motif, inchange, resiliee (déjà résiliée), statuts du code.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_etat(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid, p_etat text, p_motif text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; l officine_legere; r text; v_motif text := cloud_ecran_motif(p_motif);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO l FROM officine_legere x WHERE x.officine_id = p_officine FOR UPDATE;
    r := CASE WHEN l.officine_id IS NULL OR NOT cloud_legere_existe(p_officine) THEN 'inconnue'
              WHEN l.etat = 'resiliee' THEN 'resiliee'
              WHEN p_etat IS NULL OR p_etat NOT IN ('active', 'suspendue', 'resiliee') THEN 'etat'
              WHEN l.etat = p_etat THEN 'inchange'
              WHEN v_motif IS NULL THEN 'motif' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'legere_etat', 'refus', r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'legere_etat', 'refus', r, NULL);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE officine_legere x SET etat = p_etat, etat_motif = v_motif, etat_le = now() WHERE x.officine_id = p_officine;
    IF p_etat = 'resiliee' THEN
        UPDATE officine o SET resiliee_le = now() WHERE o.id = p_officine AND o.resiliee_le IS NULL;
        UPDATE compte_officine x SET retire_le = now() WHERE x.officine_id = p_officine AND x.retire_le IS NULL;
    END IF;
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'legere_etat', 'ok', 'etat:' || l.etat || ':' || p_etat,
        'état de l''officine légère : ' || l.etat || ' → ' || p_etat || ' ; motif : ' || v_motif);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- N° d'agrément d'une officine (légère OU équipée). Statuts : ok, inconnue, motif, agrement, agrement_pris, inchange, statuts du code.
CREATE OR REPLACE FUNCTION cloud_ecran_officine_agrement(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid, p_agrement text, p_motif text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; o officine; r text; v_motif text := cloud_ecran_motif(p_motif); v_agr text := cloud_legere_agrement(p_agrement);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO o FROM officine x WHERE x.id = p_officine FOR UPDATE;
    r := CASE WHEN o.id IS NULL THEN 'inconnue'
              WHEN v_motif IS NULL THEN 'motif'
              WHEN v_agr IS NULL THEN 'agrement'
              WHEN o.agrement_numero IS NOT DISTINCT FROM v_agr THEN 'inchange'
              WHEN cloud_legere_agrement_pris(v_agr, p_officine) THEN 'agrement_pris' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'officine_agrement', 'refus', r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'officine_agrement', 'refus', r, NULL);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    BEGIN
        UPDATE officine x SET agrement_numero = v_agr WHERE x.id = p_officine;
    EXCEPTION WHEN unique_violation THEN
        RETURN QUERY SELECT 'agrement_pris'::text; RETURN;
    END;
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'officine_agrement', 'ok', 'officine:' || left(p_officine::text, 8),
        'n° d''agrément : ' || coalesce(o.agrement_numero, 'aucun') || ' → ' || v_agr || ' ; motif : ' || v_motif);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Interrupteurs : p_officine NULL = interrupteurs généraux ; sinon ceux de l'officine (avec l'état général à côté)
CREATE OR REPLACE FUNCTION cloud_ecran_legere_services(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (service text, libelle text, ordre smallint, ouvert_general boolean, ouvert_officine boolean, change_le timestamptz, change_par text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_officine IS NULL THEN
        RETURN QUERY SELECT s.service, s.libelle, s.ordre, s.ouvert, NULL::boolean, s.change_le, (SELECT e.nom FROM compte_distant e WHERE e.id = s.change_par)
            FROM legere_service s ORDER BY s.ordre;
    ELSE
        RETURN QUERY SELECT s.service, s.libelle, s.ordre, s.ouvert, so.ouvert, so.change_le, (SELECT e.nom FROM compte_distant e WHERE e.id = so.change_par)
            FROM legere_service s JOIN legere_service_officine so ON so.service = s.service AND so.officine_id = p_officine
            WHERE cloud_legere_existe(p_officine) ORDER BY s.ordre;
    END IF;
END $$;

-- Régler un interrupteur (général si p_officine est NULL). Statuts : ok, inconnue, resiliee, service, motif, inchange, statuts du code.
CREATE OR REPLACE FUNCTION cloud_ecran_legere_service_regler(p_empreinte_jeton text, p_empreinte_code text, p_officine uuid, p_service text,
    p_ouvert boolean, p_motif text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; v_motif text := cloud_ecran_motif(p_motif); v_avant boolean;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_officine IS NULL THEN
        SELECT s.ouvert INTO v_avant FROM legere_service s WHERE s.service = p_service FOR UPDATE;
    ELSE
        SELECT so.ouvert INTO v_avant FROM legere_service_officine so WHERE so.officine_id = p_officine AND so.service = p_service FOR UPDATE;
    END IF;
    r := CASE WHEN p_officine IS NOT NULL AND NOT cloud_legere_existe(p_officine) THEN 'inconnue'
              WHEN p_officine IS NOT NULL AND EXISTS (SELECT 1 FROM officine_legere l WHERE l.officine_id = p_officine AND l.etat = 'resiliee') THEN 'resiliee'
              WHEN v_avant IS NULL THEN 'service'
              WHEN p_ouvert IS NULL OR v_avant = p_ouvert THEN 'inchange'
              WHEN v_motif IS NULL THEN 'motif' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'legere_service', 'refus', r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'legere_service', 'refus', r, NULL);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    IF p_officine IS NULL THEN
        UPDATE legere_service s SET ouvert = p_ouvert, change_le = now(), change_par = v.compte_id WHERE s.service = p_service;
    ELSE
        UPDATE legere_service_officine so SET ouvert = p_ouvert, change_le = now(), change_par = v.compte_id
        WHERE so.officine_id = p_officine AND so.service = p_service;
    END IF;
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, p_officine, 'legere_service', 'ok',
        CASE WHEN p_officine IS NULL THEN 'general:' ELSE 'officine:' END || p_service || CASE WHEN p_ouvert THEN ':ouvert' ELSE ':ferme' END,
        CASE WHEN p_officine IS NULL THEN 'interrupteur général' ELSE 'interrupteur de l''officine' END || ' « ' || p_service || ' » '
        || CASE WHEN p_ouvert THEN 'ouvert' ELSE 'fermé' END || ' ; motif : ' || v_motif);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Destinataires d'un courriel de changement (éditeur) : titulaire de l'officine, ou de toutes les officines légères non résiliées (p_officine NULL)
CREATE OR REPLACE FUNCTION cloud_ecran_legere_destinataires(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (officine uuid, nom text, email text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT o.id, l.nom, cd.email
        FROM officine o JOIN officine_legere l ON l.officine_id = o.id
        JOIN compte_officine x ON x.officine_id = o.id AND x.retire_le IS NULL
        JOIN compte_distant cd ON cd.id = x.compte_id AND cd.actif AND cd.email IS NOT NULL
        WHERE o.type = 'legere' AND (p_officine IS NULL OR o.id = p_officine)
          AND (l.etat <> 'resiliee' OR o.id = p_officine)
        ORDER BY l.nom;
END $$;

-- ---- 7. Écrans des deux rôles ----
-- Type de chaque officine demandée : toutes pour l'éditeur, les siennes seulement pour un titulaire
CREATE OR REPLACE FUNCTION cloud_ecran_officines_types(p_empreinte_jeton text, p_officines uuid[])
RETURNS TABLE (id uuid, type text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_session_ouverte(p_empreinte_jeton);
    RETURN QUERY SELECT o.id, o.type FROM officine o
        WHERE o.id = ANY (coalesce(p_officines, '{}'))
          AND (v.role = 'editeur' OR EXISTS (SELECT 1 FROM compte_officine x WHERE x.compte_id = v.compte_id AND x.officine_id = o.id AND x.retire_le IS NULL));
END $$;

-- ---- 8. Écrans du titulaire (droit « consulter » sur SON officine légère) ----
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (id uuid, nom text, adresse text, telephone text, wilaya_code text, wilaya text, commune text, agrement text, etat text, etat_motif text,
               etat_le timestamptz, cree_le timestamptz)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_fiche_titulaire');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY SELECT o.id, l.nom, l.adresse, l.telephone, l.wilaya_code, w.nom, c.nom, o.agrement_numero, l.etat,
                        CASE WHEN l.etat <> 'active' THEN l.etat_motif END, l.etat_le, o.cree_le
        FROM officine o JOIN officine_legere l ON l.officine_id = o.id
        JOIN ref_wilaya w ON w.code = l.wilaya_code JOIN ref_commune c ON c.id = l.commune_id
        WHERE o.id = p_officine;
END $$;

-- État des services pour le titulaire : ouvert (utilisable), suspendu (fermé par l'éditeur pour son officine alors que le service est ouvert
-- en général, ou officine suspendue), a_venir (service pas encore ouvert en général)
CREATE OR REPLACE FUNCTION cloud_ecran_titulaire_legere_services(p_empreinte_jeton text, p_officine uuid)
RETURNS TABLE (service text, libelle text, ordre smallint, etat text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE t record;
BEGIN
    SELECT * INTO t FROM cloud_ecran_ouvrir_titulaire(p_empreinte_jeton, p_officine, 'consulter', 'legere_services_titulaire');
    IF NOT t.ouverte OR NOT cloud_legere_existe(p_officine) THEN RETURN; END IF;
    RETURN QUERY SELECT s.service, s.libelle, s.ordre,
                        CASE WHEN cloud_legere_service_ouvert(p_officine, s.service) THEN 'ouvert'
                             WHEN NOT s.ouvert THEN 'a_venir' ELSE 'suspendu' END
        FROM legere_service s ORDER BY s.ordre;
END $$;

-- ---- 9. Droits ----
DO $droits$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.proname LIKE 'cloud\_legere\_%' LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f);
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_api', f);
    END LOOP;
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
             AND (p.proname LIKE 'cloud\_ecran\_legere\_%' OR p.proname LIKE 'cloud\_ecran\_titulaire\_legere%'
                  OR p.proname IN ('cloud_ecran_officine_agrement', 'cloud_ecran_officines_types')) LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $droits$;
REVOKE ALL ON officine_legere, legere_service, legere_service_officine FROM PUBLIC;

COMMENT ON FUNCTION cloud_legere_service_ouvert(uuid, text) IS
    'Version légère (script 110) : service utilisable par l''officine (légère, active, interrupteurs général et d''officine ouverts) ; interne, à appeler dans chaque fonction d''un service.';
COMMENT ON FUNCTION cloud_ecran_legere_creer(text, text, text, text, boolean, text, text, text, text, integer, text, text, text, text, text) IS
    'Version légère (script 110) : officine légère et compte de son titulaire (droit consulter) créés par l''éditeur, après vérification ; code de confirmation.';
