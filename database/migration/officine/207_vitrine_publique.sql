-- =====================================================================
-- 207 -- Tracodex Qarib (vitrine publique), lot V1 : horaires publics, fiche publique et accord de publication de l'officine
--   (étape P0 de l'application patient, « go » du titulaire du 2026-12-01 ; plan validé « ok recommandations P0 »).
--   Nom technique « vitrine » (tables, droit, routes) ; nom affiché au public et au poste : « Tracodex Qarib ».
--   * vitrine_publication (une seule ligne, id = 1) : fiche publique propre (nom, adresse, 1 ou 2 téléphones), indépendante de
--     l'identité de la pharmacie (table pharmacie) ; règle des jours fériés (fermée / horaires normaux) ; accord du titulaire
--     (version et empreinte SHA-256 de la charte lue, date, auteur) et dernier retrait. Rien n'est publié sans accord (Q14) :
--     l'accord exige la fiche complète et la charte, et n'est donné que par un pharmacien titulaire (rôle système), contrôlé aussi
--     par la base (déclencheur). AUCUNE ligne n'est créée par ce script : elle naît au premier enregistrement depuis le poste.
--   * vitrine_horaire : semaine type, jour ISO (1 = lundi … 7 = dimanche) et plage (1 à 3), minutes depuis minuit à l'heure
--     d'Algérie (0 à 1440, fin > début ; 1440 = minuit) ; deux plages d'un même jour ne se chevauchent pas (contrainte d'exclusion
--     sur un intervalle d'entiers, sans extension, vérifiée en fin de transaction). Jour absent = fermé ce jour-là.
--   * vitrine_exception : fermeture exceptionnelle ou horaires particuliers du … au … (60 jours au plus, pas deux exceptions qui se
--     recouvrent : contrainte d'exclusion sur un intervalle de dates) ; plages = paires début/fin en minutes (1 à 3 paires, mêmes
--     règles que la semaine type), vides pour une fermeture ; note locale facultative JAMAIS envoyée (colonne exclue de l'envoi).
--   * Synchronisation : les trois tables sont MONTANTES (copiées au serveur central, qui seul décide de la publication : interrupteur
--     de l'éditeur coupé par défaut, script central 080 à venir) ; aucune famille nominative (données publiées volontairement).
--   * Droit « vitrine.regler » (« Tracodex Qarib : horaires et fiche ») : titulaire par défaut, délégable ; accord et retrait
--     restent au titulaire seul quel que soit le réglage des droits.
--   Aucune donnée existante modifiée. Retour arrière : database/migration/officine/retour/207_vitrine_publique_retour.sql.
-- Idempotent et rejouable sur une base plus récente. A exécuter après 206_chifa_officine_factures_signees_lues.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.sync_table') IS NULL OR to_regprocedure('public.officine_courante()') IS NULL
       OR to_regprocedure('public.sync_installer_declencheurs()') IS NULL THEN
        RAISE EXCEPTION 'Synchronisation absente (scripts 128 et suivants) : passer toute la suite avant 207. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Fiche publique, règle des jours fériés et accord ------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS vitrine_publication (
    id                integer     NOT NULL DEFAULT 1,
    nom_public        text,
    adresse_publique  text,
    telephone_1       text,
    telephone_2       text,
    feries            text        NOT NULL DEFAULT 'ferme',
    accord            boolean     NOT NULL DEFAULT false,
    charte_version    integer,
    charte_empreinte  text,
    accord_le         timestamptz,
    accord_par        bigint,
    retrait_le        timestamptz,
    modifie_le        timestamptz NOT NULL DEFAULT now(),
    modifie_par       bigint,
    officine_id       uuid        NOT NULL DEFAULT officine_courante(),
    CONSTRAINT vitrine_publication_pkey PRIMARY KEY (id),
    CONSTRAINT ck_vitrine_publication_id CHECK (id = 1),
    CONSTRAINT ck_vitrine_publication_nom CHECK (nom_public IS NULL OR (char_length(nom_public) BETWEEN 2 AND 120
        AND nom_public = btrim(regexp_replace(nom_public, '\s+', ' ', 'g')) AND nom_public !~ '[<>[:cntrl:]]')),
    CONSTRAINT ck_vitrine_publication_adresse CHECK (adresse_publique IS NULL OR (char_length(adresse_publique) BETWEEN 1 AND 300
        AND adresse_publique = btrim(regexp_replace(adresse_publique, '\s+', ' ', 'g')) AND adresse_publique !~ '[<>[:cntrl:]]')),
    CONSTRAINT ck_vitrine_publication_telephone_1 CHECK (telephone_1 IS NULL OR telephone_1 ~ '^0[0-9]{8,9}$'),
    CONSTRAINT ck_vitrine_publication_telephone_2 CHECK (telephone_2 IS NULL OR telephone_2 ~ '^0[0-9]{8,9}$'),
    CONSTRAINT ck_vitrine_publication_feries CHECK (feries IN ('ferme', 'normal')),
    CONSTRAINT ck_vitrine_publication_charte CHECK ((charte_version IS NULL OR charte_version >= 1)
        AND (charte_empreinte IS NULL OR charte_empreinte ~ '^[0-9a-f]{64}$')),
    -- Accord : fiche complète, charte lue (version et empreinte), date et auteur
    CONSTRAINT ck_vitrine_publication_accord CHECK (NOT accord OR (charte_version IS NOT NULL AND charte_empreinte IS NOT NULL
        AND accord_le IS NOT NULL AND accord_par IS NOT NULL AND telephone_1 IS NOT NULL AND nom_public IS NOT NULL
        AND adresse_publique IS NOT NULL)),
    CONSTRAINT fk_vitrine_publication_accord_par FOREIGN KEY (accord_par) REFERENCES utilisateur (id),
    CONSTRAINT fk_vitrine_publication_modifie_par FOREIGN KEY (modifie_par) REFERENCES utilisateur (id)
);
CREATE INDEX IF NOT EXISTS ix_vitrine_publication_accord_par ON vitrine_publication (accord_par) WHERE accord_par IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_vitrine_publication_modifie_par ON vitrine_publication (modifie_par) WHERE modifie_par IS NOT NULL;
COMMENT ON TABLE vitrine_publication IS 'Tracodex Qarib (script 207) : fiche publique de l''officine, règle des jours fériés, accord du titulaire (charte lue) et dernier retrait ; une ligne, copiée au serveur central';
COMMENT ON COLUMN vitrine_publication.nom_public IS 'Nom affiché au public (2 à 120 caractères, une ligne, sans balise) ; proposé depuis l''identité de la pharmacie, modifiable';
COMMENT ON COLUMN vitrine_publication.telephone_1 IS 'Téléphone public obligatoire pour publier : chiffres seuls, 9 ou 10 chiffres commençant par 0';
COMMENT ON COLUMN vitrine_publication.feries IS 'Jours fériés (liste tenue par l''éditeur au central) : ferme = fermée, normal = horaires de la semaine type';
COMMENT ON COLUMN vitrine_publication.charte_empreinte IS 'SHA-256 (hexadécimal) du texte de la charte affiché au titulaire au moment de l''accord';
COMMENT ON COLUMN vitrine_publication.accord_par IS 'Pharmacien titulaire (rôle système) qui a donné l''accord : contrôlé par l''application et par le déclencheur trg_vitrine_publication_accord';

-- Accord donné par un pharmacien titulaire seulement (rôle système actif), à chaque nouvel accord ou changement de son auteur
CREATE OR REPLACE FUNCTION vitrine_publication_accord_titulaire() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    -- Auteur absent : refusé par la contrainte ck_vitrine_publication_accord
    IF NEW.accord AND NEW.accord_par IS NOT NULL AND (TG_OP = 'INSERT' OR NOT OLD.accord OR NEW.accord_par IS DISTINCT FROM OLD.accord_par
                       OR NEW.charte_version IS DISTINCT FROM OLD.charte_version OR NEW.accord_le IS DISTINCT FROM OLD.accord_le) THEN
        IF NOT EXISTS (SELECT 1 FROM utilisateur u JOIN role r ON r.id = u.role_id WHERE u.id = NEW.accord_par AND u.actif AND r.systeme) THEN
            RAISE EXCEPTION 'Tracodex Qarib : l''accord de publication est donné par le pharmacien titulaire seulement.' USING ERRCODE = 'P0001';
        END IF;
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_vitrine_publication_accord ON vitrine_publication;
CREATE TRIGGER trg_vitrine_publication_accord BEFORE INSERT OR UPDATE ON vitrine_publication
    FOR EACH ROW EXECUTE FUNCTION vitrine_publication_accord_titulaire();

-- ---- 2. Semaine type ------------------------------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS vitrine_horaire (
    jour         smallint    NOT NULL,
    plage        smallint    NOT NULL,
    debut_min    smallint    NOT NULL,
    fin_min      smallint    NOT NULL,
    modifie_le   timestamptz NOT NULL DEFAULT now(),
    modifie_par  bigint,
    officine_id  uuid        NOT NULL DEFAULT officine_courante(),
    CONSTRAINT vitrine_horaire_pkey PRIMARY KEY (jour, plage),
    CONSTRAINT ck_vitrine_horaire_jour CHECK (jour BETWEEN 1 AND 7),
    CONSTRAINT ck_vitrine_horaire_plage CHECK (plage BETWEEN 1 AND 3),
    CONSTRAINT ck_vitrine_horaire_minutes CHECK (debut_min BETWEEN 0 AND 1439 AND fin_min BETWEEN 1 AND 1440 AND fin_min > debut_min),
    -- Deux plages d'un même jour ne se chevauchent pas : intervalle [jour × 1441 + début, jour × 1441 + fin) (aucune extension),
    -- contrôlé en fin de transaction (une semaine réécrite passe par des états intermédiaires)
    CONSTRAINT ex_vitrine_horaire_chevauchement EXCLUDE USING gist (int4range(jour * 1441 + debut_min, jour * 1441 + fin_min) WITH &&)
        DEFERRABLE INITIALLY DEFERRED,
    CONSTRAINT fk_vitrine_horaire_modifie_par FOREIGN KEY (modifie_par) REFERENCES utilisateur (id)
);
CREATE INDEX IF NOT EXISTS ix_vitrine_horaire_modifie_par ON vitrine_horaire (modifie_par) WHERE modifie_par IS NOT NULL;
COMMENT ON TABLE vitrine_horaire IS 'Tracodex Qarib (script 207) : horaires publics de la semaine type, 1 à 3 plages par jour (jour ISO 1 = lundi … 7 = dimanche), minutes depuis minuit à l''heure d''Algérie ; jour absent = fermé ; copiée au serveur central';
COMMENT ON COLUMN vitrine_horaire.fin_min IS 'Fin de la plage en minutes (1 à 1440 ; 1440 = minuit) ; une ouverture après minuit se saisit sur le jour suivant';

-- ---- 3. Exceptions (fermetures, horaires particuliers) --------------------------------------------------------------------------
-- Plages d'une exception : paires début/fin (minutes), 1 à 3 paires, croissantes et sans chevauchement
CREATE OR REPLACE FUNCTION vitrine_plages_valides(p smallint[]) RETURNS boolean
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT p IS NOT NULL AND array_ndims(p) = 1 AND cardinality(p) IN (2, 4, 6) AND array_position(p, NULL) IS NULL
       AND NOT EXISTS (SELECT 1 FROM generate_subscripts(p, 1) AS i
                       WHERE i % 2 = 1 AND (p[i] < 0 OR p[i] > 1439 OR p[i + 1] > 1440 OR p[i + 1] <= p[i]
                                            OR (i > 1 AND p[i] < p[i - 1])))
$$;
COMMENT ON FUNCTION vitrine_plages_valides(smallint[]) IS 'Tracodex Qarib (script 207) : plages d''une exception valides (1 à 3 paires début/fin en minutes, 0 à 1440, croissantes, sans chevauchement)';

CREATE TABLE IF NOT EXISTS vitrine_exception (
    id        bigint      GENERATED ALWAYS AS IDENTITY,
    du        date        NOT NULL,
    au        date        NOT NULL,
    nature    text        NOT NULL,
    plages    smallint[],
    note      text,
    cree_le   timestamptz NOT NULL DEFAULT now(),
    cree_par  bigint      NOT NULL,
    officine_id uuid      NOT NULL DEFAULT officine_courante(),
    CONSTRAINT vitrine_exception_pkey PRIMARY KEY (id),
    CONSTRAINT ck_vitrine_exception_periode CHECK (au >= du AND au - du <= 60),
    CONSTRAINT ck_vitrine_exception_nature CHECK ((nature = 'fermee' AND plages IS NULL)
                                                 OR (nature = 'horaires' AND vitrine_plages_valides(plages))),
    CONSTRAINT ck_vitrine_exception_note CHECK (note IS NULL OR char_length(btrim(note)) BETWEEN 1 AND 200),
    -- Pas deux exceptions qui se recouvrent (dates incluses ; aucune extension)
    CONSTRAINT ex_vitrine_exception_recouvrement EXCLUDE USING gist (daterange(du, au, '[]') WITH &&),
    CONSTRAINT fk_vitrine_exception_cree_par FOREIGN KEY (cree_par) REFERENCES utilisateur (id)
);
CREATE INDEX IF NOT EXISTS ix_vitrine_exception_au ON vitrine_exception (au, du);
CREATE INDEX IF NOT EXISTS ix_vitrine_exception_cree_par ON vitrine_exception (cree_par);
COMMENT ON TABLE vitrine_exception IS 'Tracodex Qarib (script 207) : fermetures exceptionnelles et horaires particuliers du … au … (60 jours au plus, sans recouvrement) ; copiée au serveur central SAUF la note locale';
COMMENT ON COLUMN vitrine_exception.plages IS 'Pour « horaires » : paires début/fin en minutes (1 à 3 paires) ; vide pour « fermee »';
COMMENT ON COLUMN vitrine_exception.note IS 'Motif local facultatif (1 à 200 caractères), jamais envoyé au serveur central ni publié (sync_table.colonnes_exclues)';

-- Une exception saisie ne commence pas dans le passé : sa fin est au plus tôt la veille (contrôle à la saisie seulement, pas au rejeu)
CREATE OR REPLACE FUNCTION vitrine_exception_saisie() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'INSERT' OR NEW.du IS DISTINCT FROM OLD.du OR NEW.au IS DISTINCT FROM OLD.au THEN
        IF NEW.au < current_date - 1 THEN
            RAISE EXCEPTION 'Tracodex Qarib : une exception terminée avant hier ne se saisit pas.' USING ERRCODE = 'P0001';
        END IF;
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_vitrine_exception_saisie ON vitrine_exception;
CREATE TRIGGER trg_vitrine_exception_saisie BEFORE INSERT OR UPDATE ON vitrine_exception
    FOR EACH ROW EXECUTE FUNCTION vitrine_exception_saisie();

-- ---- 4. Synchronisation : trois tables montantes (copiées au serveur central) ----------------------------------------------------
-- Déclencheurs posés après le classement (seulement sur une base qui synchronise)
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('vitrine_publication', 'montante', '{}', '{}', false, 'Tracodex Qarib : fiche publique, jours fériés et accord de publication, script 207'),
    ('vitrine_horaire', 'montante', '{}', '{}', false, 'Tracodex Qarib : horaires publics de la semaine type, script 207'),
    ('vitrine_exception', 'montante', '{note}', '{}', false, 'Tracodex Qarib : fermetures et horaires particuliers (note locale jamais envoyée), script 207')
ON CONFLICT (nom_table) DO NOTHING;
UPDATE sync_table SET cle_colonnes = '{jour,plage}' WHERE nom_table = 'vitrine_horaire' AND cle_colonnes IS DISTINCT FROM '{jour,plage}';
UPDATE sync_table SET colonnes_exclues = '{note}' WHERE nom_table = 'vitrine_exception' AND NOT ('note' = ANY (colonnes_exclues));
DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;

-- ---- 5. Droit « vitrine.regler » ----------------------------------------------------------------------------------------------
-- Accordé au seul rôle du titulaire (rôle système, que la matrice des droits ne modifie pas) ; les autres rôles le reçoivent du
-- titulaire dans la matrice des droits : une réexécution n'en donne ni n'en retire à aucun autre rôle.
INSERT INTO permission (code, module, libelle, sensible)
VALUES ('vitrine.regler', 'Administration', 'Tracodex Qarib : horaires et fiche publique de l''officine', true)
ON CONFLICT (code) DO NOTHING;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM role r WHERE r.code = 'titulaire'
               AND NOT EXISTS (SELECT 1 FROM role_permission rp WHERE rp.role_id = r.id AND rp.permission_code = 'vitrine.regler')) THEN
        -- Les droits du titulaire sont protégés par un déclencheur : levé le temps de cette transaction
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'vitrine.regler' FROM role r WHERE r.code = 'titulaire'
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
END $$;
