-- =====================================================================
-- 080 -- Tracodex Qarib (vitrine publique), lot C1 : base centrale
--   (étape P0 de l'application patient ; « go C1 » du titulaire du 2026-12-01 ; plan validé « ok recommandations P0 » et
--   « ok recommandations V1 + S1 »). Nom technique « vitrine » (tables, fonctions) ; nom affiché : « Tracodex Qarib ».
--   Le central garde les copies envoyées par les officines (miroirs vitrine_publication, vitrine_horaire, vitrine_exception, script
--   002 régénéré après le script local 207), décide seul de ce qui est publié et prépare l'instantané « vitrine-v1 » que le lot C2
--   signera et enverra au service vitrine. AUCUNE donnée n'est publiée tant que l'interrupteur de l'éditeur est coupé (il l'est à
--   l'installation) : l'instantané est alors « fermee », sans officine ni garde.
--   1. Tables (aucun droit direct : ni l'API des postes, ni les écrans, ni PUBLIC ; lues et écrites par des fonctions SECURITY DEFINER,
--      search_path fixé) :
--      vitrine_reglage (une ligne : interrupteur FAUX par défaut, case « conditions R1, R4 et R7 levées », seuils), vitrine_charte
--      (versions de la charte de publication, ajout seul, version 1 provisoire à relire par le juriste), vitrine_jour_ferie (jours fériés
--      tenus par l'éditeur), vitrine_exclusion (retrait d'une officine par l'éditeur, ajout seul + levée datée), vitrine_envoi et
--      vitrine_envoi_essai (journal des envois, ajout seul, gardé 92 jours), vitrine_cle_publique (clés de signature connues ; la clé
--      privée n'est JAMAIS en base), vitrine_cle_id_public (clé secrète des identifiants publics, aucun droit).
--   2. Publication d'une officine (cloud_vitrine_evaluer, cloud_vitrine_publiable) : « ok » ou le premier motif parmi resiliee, exclue,
--      sans_accord, charte_ancienne, charte_incoherente, fiche_incomplete, sans_commune, donnees_invalides, silencieuse (aucun lot reçu
--      depuis officine_silence_jours, 15 par défaut : décision validée « retrait après 15 jours »). Les motifs charte_incoherente et
--      donnees_invalides s'ajoutent à la liste du plan : une copie altérée ne doit jamais faire refuser tout l'instantané par la vitrine.
--   3. Instantané (cloud_vitrine_instantane) : jsonb « vitrine-v1 » à liste fermée de colonnes (nom, adresse, téléphones, commune,
--      horaires, exceptions, fériés, référentiel des communes, gardes) ; numero = 0 et genereLe = maintenant : C2 pose le numéro
--      (cloud_vitrine_numero_suivant) puis signe. Une officine de garde SANS accord y figure avec nom, adresse, téléphone et horaires de
--      garde seulement (décision A4). Identifiant public = HMAC-SHA256 de l'identifiant interne, 12 caractères base32, stable.
--   4. Poste : cloud_poste_vitrine_etat et cloud_poste_vitrine_charte (certificat de l'officine). API centrale (C2) :
--      cloud_vitrine_instantane, cloud_vitrine_numero_suivant, cloud_vitrine_envoi_noter, cloud_vitrine_dernier_applique.
--      Écrans de l'éditeur (C3) : cloud_ecran_vitrine_* (code de confirmation, contrôles AVANT le code, journaux des accès et de sécurité).
--   5. Conservation : les 3 miroirs sont classés « garde » (paramètres) au catalogue du 071 ; index partiels ix_abs_ (036) repassés.
--   Aucune donnée existante modifiée. Prérequis : 079 et 002 régénéré après le script local 207. Retour : retour/080_vitrine_publique_retour.sql.
--   Idempotent et rejouable. À passer après 079.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.vitrine_publication') IS NULL OR to_regclass('public.vitrine_horaire') IS NULL OR to_regclass('public.vitrine_exception') IS NULL THEN
        RAISE EXCEPTION 'Miroirs vitrine_* absents : repasser 002_tables_miroir.sql (régénéré après le script local 207) avant 080. Rien n''a été modifié.';
    END IF;
    IF to_regclass('public.garde') IS NULL OR to_regclass('public.reseau_officine') IS NULL OR to_regclass('public.ref_commune') IS NULL
       OR to_regprocedure('public.cloud_ecran_controler_code(bigint,text,text)') IS NULL OR to_regprocedure('public.cloud_entraide_cle(text)') IS NULL
       OR to_regprocedure('public.cloud_reseau_exiger_certificat(text)') IS NULL OR to_regclass('public.cloud_conservation_miroir') IS NULL THEN
        RAISE EXCEPTION 'Scripts 001 à 079 exigés avant 080. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Charte de publication (versions, ajout seul) ----
CREATE TABLE IF NOT EXISTS vitrine_charte (
    version             integer     PRIMARY KEY CONSTRAINT ck_vitrine_charte_version CHECK (version >= 1),
    texte_fr            text        NOT NULL CONSTRAINT ck_vitrine_charte_fr CHECK (char_length(texte_fr) BETWEEN 20 AND 20000),
    texte_ar            text        NOT NULL CONSTRAINT ck_vitrine_charte_ar CHECK (char_length(texte_ar) BETWEEN 20 AND 20000),
    texte_en            text        NOT NULL CONSTRAINT ck_vitrine_charte_en CHECK (char_length(texte_en) BETWEEN 20 AND 20000),
    empreinte_fr        text        NOT NULL,
    empreinte_ar        text        NOT NULL,
    empreinte_en        text        NOT NULL,
    ajoute_obligation   boolean     NOT NULL DEFAULT false,
    publiee_le          timestamptz NOT NULL DEFAULT now(),
    publiee_par         uuid        REFERENCES compte_distant (id),
    -- Empreinte = SHA-256 (hexadécimal minuscule) des octets UTF-8 du texte tel que gardé : celle que le poste enregistre à l'accord
    CONSTRAINT ck_vitrine_charte_empreinte_fr CHECK (empreinte_fr = encode(sha256(convert_to(texte_fr, 'UTF8')), 'hex')),
    CONSTRAINT ck_vitrine_charte_empreinte_ar CHECK (empreinte_ar = encode(sha256(convert_to(texte_ar, 'UTF8')), 'hex')),
    CONSTRAINT ck_vitrine_charte_empreinte_en CHECK (empreinte_en = encode(sha256(convert_to(texte_en, 'UTF8')), 'hex'))
);
CREATE INDEX IF NOT EXISTS ix_vitrine_charte_publiee_par ON vitrine_charte (publiee_par) WHERE publiee_par IS NOT NULL;
COMMENT ON TABLE vitrine_charte IS 'Tracodex Qarib (script 080) : charte de publication versionnée en trois langues (le français fait foi), ajout seul ; empreinte SHA-256 de chaque texte ; aucun droit direct.';
COMMENT ON COLUMN vitrine_charte.ajoute_obligation IS 'Vrai : les officines qui n''ont pas accepté cette version sortent de Tracodex Qarib (charte_version_exigee monte) ; faux : leurs accords antérieurs restent valables.';

-- Version 1 : TEXTE PROVISOIRE, à relire par le juriste (français) et par un arabophone avant toute ouverture au public (À VÉRIFIER)
INSERT INTO vitrine_charte (version, texte_fr, texte_ar, texte_en, empreinte_fr, empreinte_ar, empreinte_en, ajoute_obligation)
SELECT 1, t.fr, t.ar, t.en,
       encode(sha256(convert_to(t.fr, 'UTF8')), 'hex'), encode(sha256(convert_to(t.ar, 'UTF8')), 'hex'), encode(sha256(convert_to(t.en, 'UTF8')), 'hex'), false
FROM (SELECT
$fr$Charte de publication de Tracodex Qarib (version 1, texte provisoire à relire par le juriste avant toute ouverture au public).

1. Objet. Tracodex Qarib montre au public le nom, l'adresse, les numéros de téléphone, les horaires et l'état (ouverte, fermée, de garde) des officines qui l'ont accepté. Rien d'autre n'est publié : aucune donnée de patient, de stock, de prix ni de comptabilité.

2. Accord. Seul le pharmacien titulaire donne l'accord, après avoir lu cette charte en entier. L'accord est daté et conservé avec la version lue.

3. Exactitude. L'officine s'engage à publier des informations exactes et à les tenir à jour : horaires, fermetures exceptionnelles, téléphones.

4. Retrait. L'officine peut retirer son accord à tout moment depuis son logiciel ; elle disparaît de Tracodex Qarib en quelques minutes.

5. Données publiques. Les informations publiées sont visibles de tous et peuvent être recopiées par des tiers que l'éditeur ne contrôle pas.

6. Aucune publicité. Tracodex Qarib ne contient aucune publicité et ne classe pas les officines contre rémunération.

7. Gardes. Les pharmacies de garde figurent dans les gardes avec leur nom, leur adresse, leur téléphone et leurs horaires de garde, même sans accord de publication.

8. Retrait par l'éditeur. L'éditeur peut retirer une officine dont les informations sont fausses ou abusives, et masque une officine qui n'a plus de contact avec le serveur depuis plusieurs jours (15 jours par défaut).$fr$::text AS fr,
$ar$ميثاق النشر في «تراكودكس قريب» (الإصدار 1، نص مؤقت يراجعه المستشار القانوني قبل أي فتح للجمهور).

1. الغرض. يعرض «تراكودكس قريب» للجمهور اسم الصيدلية وعنوانها وأرقام هاتفها ومواقيت عملها وحالتها (مفتوحة، مغلقة، مناوبة) متى وافقت على ذلك. لا يُنشر أي شيء آخر: لا معطيات المرضى ولا المخزون ولا الأسعار ولا المحاسبة.

2. الموافقة. لا يعطي الموافقة إلا الصيدلي المالك بعد قراءة هذا الميثاق كاملاً. تُسجَّل الموافقة بتاريخها ومعها الإصدار الذي قُرئ.

3. الدقة. تلتزم الصيدلية بنشر معلومات صحيحة وتحديثها: مواقيت العمل وحالات الغلق الاستثنائي وأرقام الهاتف.

4. السحب. يمكن للصيدلية سحب موافقتها في أي وقت من برنامجها، وتختفي من «تراكودكس قريب» في دقائق.

5. معطيات عمومية. المعلومات المنشورة مرئية للجميع ويمكن لأطراف لا يتحكم فيها الناشر نسخها.

6. لا إشهار. لا يتضمن «تراكودكس قريب» أي إشهار ولا يرتّب الصيدليات مقابل مال.

7. المناوبات. تظهر الصيدليات المناوبة في قائمة المناوبات باسمها وعنوانها وهاتفها ومواقيت مناوبتها، حتى دون موافقة على النشر.

8. السحب من الناشر. يمكن للناشر سحب صيدلية تكون معلوماتها خاطئة أو مسيئة، ويُخفي الصيدلية التي انقطع اتصالها بالخادم منذ عدة أيام (15 يوماً افتراضياً).$ar$::text AS ar,
$en$Tracodex Qarib publication charter (version 1, provisional text to be reviewed by the legal adviser before any opening to the public).

1. Purpose. Tracodex Qarib shows the public the name, address, phone numbers, opening hours and status (open, closed, on duty) of the pharmacies that have agreed to it. Nothing else is published: no patient data, no stock, no prices, no accounting.

2. Agreement. Only the owner pharmacist gives the agreement, after reading this charter in full. The agreement is dated and kept together with the version that was read.

3. Accuracy. The pharmacy undertakes to publish accurate information and to keep it up to date: opening hours, exceptional closures, phone numbers.

4. Withdrawal. The pharmacy may withdraw its agreement at any time from its software; it disappears from Tracodex Qarib within minutes.

5. Public data. Published information is visible to everyone and may be copied by third parties that the publisher does not control.

6. No advertising. Tracodex Qarib contains no advertising and does not rank pharmacies for payment.

7. Duty pharmacies. Pharmacies on duty appear in the duty list with their name, address, phone number and duty hours, even without a publication agreement.

8. Withdrawal by the publisher. The publisher may remove a pharmacy whose information is false or abusive, and hides a pharmacy that has had no contact with the server for several days (15 days by default).$en$::text AS en) t
ON CONFLICT (version) DO NOTHING;

-- Ajout seul : aucune modification ni suppression d'une version publiée
CREATE OR REPLACE FUNCTION cloud_vitrine_charte_ajout_seul() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'vitrine_charte : ajout seul (une version publiée ne se modifie ni ne se supprime ; publier une nouvelle version).';
END $$;
DROP TRIGGER IF EXISTS trg_vitrine_charte_ajout_seul ON vitrine_charte;
CREATE TRIGGER trg_vitrine_charte_ajout_seul BEFORE UPDATE OR DELETE ON vitrine_charte FOR EACH ROW EXECUTE FUNCTION cloud_vitrine_charte_ajout_seul();

-- ---- 2. Réglage de l'éditeur (une ligne) ----
CREATE TABLE IF NOT EXISTS vitrine_reglage (
    id                      smallint    PRIMARY KEY CONSTRAINT ck_vitrine_reglage_id CHECK (id = 1),
    active                  boolean     NOT NULL DEFAULT false,
    conditions_levees       boolean     NOT NULL DEFAULT false,
    active_le               timestamptz,
    active_par              uuid        REFERENCES compte_distant (id),
    charte_version_exigee   integer     NOT NULL DEFAULT 1 REFERENCES vitrine_charte (version),
    gardes_validite_heures  integer     NOT NULL DEFAULT 6 CONSTRAINT ck_vitrine_reglage_gardes CHECK (gardes_validite_heures BETWEEN 1 AND 48),
    officine_silence_jours  integer     NOT NULL DEFAULT 15 CONSTRAINT ck_vitrine_reglage_silence CHECK (officine_silence_jours BETWEEN 3 AND 90),
    modifie_le              timestamptz NOT NULL DEFAULT now(),
    modifie_par             uuid        REFERENCES compte_distant (id),
    CONSTRAINT ck_vitrine_reglage_conditions CHECK (NOT active OR conditions_levees)
);
CREATE INDEX IF NOT EXISTS ix_vitrine_reglage_active_par ON vitrine_reglage (active_par) WHERE active_par IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_vitrine_reglage_modifie_par ON vitrine_reglage (modifie_par) WHERE modifie_par IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_vitrine_reglage_charte ON vitrine_reglage (charte_version_exigee);
COMMENT ON TABLE vitrine_reglage IS 'Tracodex Qarib (script 080) : interrupteur de l''éditeur (FAUX par défaut ; l''activation exige la case « conditions R1, R4 et R7 levées » et un code de confirmation), version de charte exigée, seuils ; une seule ligne ; aucun droit direct.';
COMMENT ON COLUMN vitrine_reglage.gardes_validite_heures IS 'Validité des gardes (1 à 48 h, 6 par défaut). NON transmise dans vitrine-v1 : la vitrine applique son propre seuil (6 h) ; la transmettre demande un champ de plus (vitrine-v2).';
COMMENT ON COLUMN vitrine_reglage.officine_silence_jours IS 'Une officine sans aucun lot reçu depuis ce nombre de jours (3 à 90, 15 par défaut) est retirée de la publication (motif silencieuse).';
INSERT INTO vitrine_reglage (id) VALUES (1) ON CONFLICT (id) DO NOTHING;

-- ---- 3. Jours fériés tenus par l'éditeur ----
CREATE TABLE IF NOT EXISTS vitrine_jour_ferie (
    jour        date        PRIMARY KEY,
    libelle_fr  text        NOT NULL CONSTRAINT ck_vitrine_ferie_fr CHECK (char_length(libelle_fr) BETWEEN 1 AND 100),
    libelle_ar  text        NOT NULL CONSTRAINT ck_vitrine_ferie_ar CHECK (char_length(libelle_ar) BETWEEN 1 AND 100),
    libelle_en  text        NOT NULL CONSTRAINT ck_vitrine_ferie_en CHECK (char_length(libelle_en) BETWEEN 1 AND 100),
    ajoute_le   timestamptz NOT NULL DEFAULT now(),
    ajoute_par  uuid        REFERENCES compte_distant (id),
    retire_le   timestamptz,
    retire_par  uuid        REFERENCES compte_distant (id)
);
CREATE INDEX IF NOT EXISTS ix_vitrine_jour_ferie_ajoute_par ON vitrine_jour_ferie (ajoute_par) WHERE ajoute_par IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_vitrine_jour_ferie_retire_par ON vitrine_jour_ferie (retire_par) WHERE retire_par IS NOT NULL;
COMMENT ON TABLE vitrine_jour_ferie IS 'Tracodex Qarib (script 080) : jours fériés tenus par l''éditeur (dates des fêtes religieuses annoncées chaque année, À VÉRIFIER : source officielle) ; un retrait est une date, jamais un effacement ; aucun droit direct.';

CREATE OR REPLACE FUNCTION cloud_vitrine_ferie_garde() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'vitrine_jour_ferie : un jour férié se retire (date de retrait), il ne s''efface pas.';
    END IF;
    IF NEW.jour IS DISTINCT FROM OLD.jour THEN
        RAISE EXCEPTION 'vitrine_jour_ferie : la date d''un jour férié ne se change pas (retirer puis ajouter).';
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_vitrine_jour_ferie_garde ON vitrine_jour_ferie;
CREATE TRIGGER trg_vitrine_jour_ferie_garde BEFORE UPDATE OR DELETE ON vitrine_jour_ferie FOR EACH ROW EXECUTE FUNCTION cloud_vitrine_ferie_garde();

-- ---- 4. Exclusions d'une officine par l'éditeur (ajout seul + levée datée) ----
CREATE TABLE IF NOT EXISTS vitrine_exclusion (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    officine_id uuid        NOT NULL REFERENCES officine (id),
    motif       text        NOT NULL CONSTRAINT ck_vitrine_exclusion_motif CHECK (char_length(motif) BETWEEN 3 AND 300),
    exclue_le   timestamptz NOT NULL DEFAULT now(),
    exclue_par  uuid        REFERENCES compte_distant (id),
    levee_le    timestamptz,
    levee_par   uuid        REFERENCES compte_distant (id),
    CONSTRAINT ck_vitrine_exclusion_levee CHECK (levee_le IS NULL OR levee_le >= exclue_le)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_vitrine_exclusion_active ON vitrine_exclusion (officine_id) WHERE levee_le IS NULL;
CREATE INDEX IF NOT EXISTS ix_vitrine_exclusion_officine ON vitrine_exclusion (officine_id, exclue_le);
CREATE INDEX IF NOT EXISTS ix_vitrine_exclusion_exclue_par ON vitrine_exclusion (exclue_par) WHERE exclue_par IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_vitrine_exclusion_levee_par ON vitrine_exclusion (levee_par) WHERE levee_par IS NOT NULL;
COMMENT ON TABLE vitrine_exclusion IS 'Tracodex Qarib (script 080) : retrait d''une officine par l''éditeur (motif obligatoire) ; ajout seul, la levée est une date ; aucun droit direct.';

CREATE OR REPLACE FUNCTION cloud_vitrine_exclusion_garde() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'vitrine_exclusion : ajout seul (lever l''exclusion par sa date de levée).';
    END IF;
    IF OLD.levee_le IS NOT NULL OR NEW.levee_le IS NULL OR NEW.officine_id IS DISTINCT FROM OLD.officine_id OR NEW.motif IS DISTINCT FROM OLD.motif
       OR NEW.exclue_le IS DISTINCT FROM OLD.exclue_le OR NEW.exclue_par IS DISTINCT FROM OLD.exclue_par THEN
        RAISE EXCEPTION 'vitrine_exclusion : seule la levée (date et auteur) s''écrit, une seule fois.';
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_vitrine_exclusion_garde ON vitrine_exclusion;
CREATE TRIGGER trg_vitrine_exclusion_garde BEFORE UPDATE OR DELETE ON vitrine_exclusion FOR EACH ROW EXECUTE FUNCTION cloud_vitrine_exclusion_garde();

-- ---- 5. Journal des envois (ajout seul, gardé 92 jours) ----
CREATE SEQUENCE IF NOT EXISTS vitrine_envoi_numero_seq AS bigint MINVALUE 1;
CREATE TABLE IF NOT EXISTS vitrine_envoi (
    numero        bigint      PRIMARY KEY CONSTRAINT ck_vitrine_envoi_numero CHECK (numero >= 1),
    genere_le     timestamptz NOT NULL,
    empreinte     text        NOT NULL CONSTRAINT ck_vitrine_envoi_empreinte CHECK (empreinte ~ '^[0-9a-f]{64}$'),
    etat          text        NOT NULL CONSTRAINT ck_vitrine_envoi_etat CHECK (etat IN ('ouverte', 'fermee')),
    nb_officines  integer     NOT NULL CONSTRAINT ck_vitrine_envoi_officines CHECK (nb_officines >= 0),
    nb_gardes     integer     NOT NULL CONSTRAINT ck_vitrine_envoi_gardes CHECK (nb_gardes >= 0),
    octets        bigint      NOT NULL CONSTRAINT ck_vitrine_envoi_octets CHECK (octets >= 0),
    cree_le       timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_vitrine_envoi_genere ON vitrine_envoi (genere_le);
CREATE TABLE IF NOT EXISTS vitrine_envoi_essai (
    id         bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    numero     bigint      NOT NULL REFERENCES vitrine_envoi (numero),
    le         timestamptz NOT NULL DEFAULT now(),
    resultat   text        NOT NULL CONSTRAINT ck_vitrine_essai_resultat CHECK (resultat IN ('applique', 'deja_recu', 'refuse', 'echec')),
    code_http  integer     CONSTRAINT ck_vitrine_essai_http CHECK (code_http IS NULL OR code_http BETWEEN 100 AND 599),
    duree_ms   integer     NOT NULL CONSTRAINT ck_vitrine_essai_duree CHECK (duree_ms >= 0)
);
CREATE INDEX IF NOT EXISTS ix_vitrine_envoi_essai_numero ON vitrine_envoi_essai (numero, le DESC);
CREATE INDEX IF NOT EXISTS ix_vitrine_envoi_essai_le ON vitrine_envoi_essai (le DESC);
COMMENT ON TABLE vitrine_envoi IS 'Tracodex Qarib (script 080) : un instantané envoyé à la vitrine (numéro croissant, empreinte, état, nombres, taille) ; ajout seul ; gardé 92 jours (cloud_vitrine_envoi_purger) ; aucun droit direct.';
COMMENT ON TABLE vitrine_envoi_essai IS 'Tracodex Qarib (script 080) : essais d''envoi d''un instantané (résultat applique, deja_recu, refuse ou echec ; code HTTP ; durée) ; ajout seul ; aucun droit direct.';

CREATE OR REPLACE FUNCTION cloud_vitrine_envoi_garde() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' AND coalesce(current_setting('cloud.vitrine_purge', true), '') = 'oui' THEN
        RETURN OLD;
    END IF;
    RAISE EXCEPTION '% : ajout seul (seule la purge de 92 jours efface).', TG_TABLE_NAME;
END $$;
DROP TRIGGER IF EXISTS trg_vitrine_envoi_garde ON vitrine_envoi;
CREATE TRIGGER trg_vitrine_envoi_garde BEFORE UPDATE OR DELETE ON vitrine_envoi FOR EACH ROW EXECUTE FUNCTION cloud_vitrine_envoi_garde();
DROP TRIGGER IF EXISTS trg_vitrine_envoi_essai_garde ON vitrine_envoi_essai;
CREATE TRIGGER trg_vitrine_envoi_essai_garde BEFORE UPDATE OR DELETE ON vitrine_envoi_essai FOR EACH ROW EXECUTE FUNCTION cloud_vitrine_envoi_garde();

-- ---- 6. Clés publiques de signature (la clé PRIVÉE n'est jamais en base) ----
CREATE TABLE IF NOT EXISTS vitrine_cle_publique (
    cle_id        text        PRIMARY KEY,
    alg           text        NOT NULL DEFAULT 'ES256' CONSTRAINT ck_vitrine_cle_alg CHECK (alg = 'ES256'),
    cle_publique  text        NOT NULL CONSTRAINT ck_vitrine_cle_forme CHECK (cle_publique ~ '^[A-Za-z0-9+/]+={0,2}$' AND char_length(cle_publique) BETWEEN 60 AND 400),
    role          text        NOT NULL CONSTRAINT ck_vitrine_cle_role CHECK (role IN ('principale', 'secours')),
    ajoutee_le    timestamptz NOT NULL DEFAULT now(),
    retiree_le    timestamptz,
    -- Identifiant calculé, jamais choisi : 16 premiers caractères hexadécimaux (minuscules) du SHA-256 de la SubjectPublicKeyInfo
    -- (même calcul que SignatureInstantane.IdentifiantCle de Pharma.Shared)
    CONSTRAINT ck_vitrine_cle_id CHECK (cle_id = left(encode(sha256(decode(cle_publique, 'base64')), 'hex'), 16))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_vitrine_cle_role_active ON vitrine_cle_publique (role) WHERE retiree_le IS NULL;
COMMENT ON TABLE vitrine_cle_publique IS 'Tracodex Qarib (script 080) : clés publiques de signature des instantanés (ECDSA P-256, SubjectPublicKeyInfo en base64), une principale et une de secours actives au plus ; la clé privée reste dans un fichier protégé du serveur central ; aucun droit direct.';

-- ---- 7. Clé secrète des identifiants publics (aucun droit, tirée au premier passage) ----
CREATE TABLE IF NOT EXISTS vitrine_cle_id_public (
    id       smallint    PRIMARY KEY CONSTRAINT ck_vitrine_cle_id_public_id CHECK (id = 1),
    cle      bytea       NOT NULL CONSTRAINT ck_vitrine_cle_id_public_cle CHECK (octet_length(cle) = 32),
    cree_le  timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE vitrine_cle_id_public IS 'Tracodex Qarib (script 080) : clé secrète du HMAC des identifiants publics des officines ; tirée une seule fois, jamais rendue ; la changer change tous les identifiants publics (liens partagés) ; aucun droit.';
INSERT INTO vitrine_cle_id_public (id, cle) VALUES (1, gen_random_bytes(32)) ON CONFLICT (id) DO NOTHING;

-- ---- 8. Aucun droit direct sur ces tables ----
DO $droits$
DECLARE t text; r text;
BEGIN
    FOREACH t IN ARRAY ARRAY['vitrine_charte', 'vitrine_reglage', 'vitrine_jour_ferie', 'vitrine_exclusion', 'vitrine_envoi', 'vitrine_envoi_essai',
                             'vitrine_cle_publique', 'vitrine_cle_id_public'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('REVOKE ALL ON %I FROM PUBLIC', t);
        FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON %I FROM %I', t, r); END IF;
        END LOOP;
    END LOOP;
    FOREACH r IN ARRAY ARRAY['pharma_cloud_api', 'pharma_cloud_ecrans', 'pharma_cloud_etat'] LOOP
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN EXECUTE format('REVOKE ALL ON SEQUENCE vitrine_envoi_numero_seq FROM %I', r); END IF;
    END LOOP;
    REVOKE ALL ON SEQUENCE vitrine_envoi_numero_seq FROM PUBLIC;
END $droits$;

-- ---- 9. Classement des miroirs dans la conservation (071) : paramètres gardés sans limite ----
INSERT INTO cloud_conservation_miroir (nom_table, regle, mere, lien, ordre, colonne_date, motif) VALUES
    ('vitrine_publication', 'garde', NULL, NULL, NULL, NULL, 'paramètre : fiche publique et accord de publication (une ligne par officine ; script 080)'),
    ('vitrine_horaire',     'garde', NULL, NULL, NULL, NULL, 'paramètre : semaine type des horaires publics (script 080)'),
    ('vitrine_exception',   'garde', NULL, NULL, NULL, NULL, 'paramètre : fermetures et horaires particuliers, quelques lignes par officine et par an, gardés sans limite (script 080)')
ON CONFLICT (nom_table) DO UPDATE SET regle = EXCLUDED.regle, mere = EXCLUDED.mere, lien = EXCLUDED.lien, ordre = EXCLUDED.ordre,
    colonne_date = EXCLUDED.colonne_date, motif = EXCLUDED.motif;

-- ---- 10. Index partiels des lignes absentes (036) repassés : les 3 nouveaux miroirs en reçoivent un ----
DO $index$
DECLARE t text;
BEGIN
    FOR t IN SELECT m.nom_table FROM cloud_table_miroir m
             WHERE m.nom_table ~ '^[a-z_][a-z0-9_]{0,62}$'
               AND EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = to_regclass('public.' || quote_ident(m.nom_table))
                           AND a.attname = 'sync_absente_le' AND a.attnum > 0 AND NOT a.attisdropped)
               AND EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = to_regclass('public.' || quote_ident(m.nom_table))
                           AND a.attname = 'officine_id' AND a.attnum > 0 AND NOT a.attisdropped)
             ORDER BY m.nom_table LOOP
        EXECUTE format('CREATE INDEX IF NOT EXISTS %I ON public.%I (officine_id, sync_absente_le) WHERE sync_absente_le IS NOT NULL',
                       'ix_abs_' || left(t, 47) || '_' || left(md5(t), 8), t);
    END LOOP;
END $index$;

-- ---- 11. Fonctions internes (jamais accordées) ----
-- Texte d'une ligne valide pour la vitrine : longueur bornée, ni balise, ni caractère de contrôle, ni espace en bord (mêmes règles que ControleContenu)
CREATE OR REPLACE FUNCTION cloud_vitrine_texte_valide(p text, p_min int, p_max int) RETURNS boolean
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT p IS NOT NULL AND char_length(p) BETWEEN p_min AND p_max
       AND p !~ '[<>[:cntrl:]\u007F-\u009F  ‭‮]'
       AND p !~ '^[[:space:]\u0085   -   　]'
       AND p !~ '[[:space:]\u0085   -   　]$'
$$;

-- Texte nettoyé pour une garde (nom, adresse d'une officine sans accord) : caractères interdits remplacés par une espace, espaces
-- réduites ; NULL si le résultat n'est pas valide (jamais tronqué : une adresse coupée serait fausse)
CREATE OR REPLACE FUNCTION cloud_vitrine_texte_propre(p text, p_min int, p_max int) RETURNS text
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT CASE WHEN cloud_vitrine_texte_valide(x.c, p_min, p_max) THEN x.c END
    FROM (SELECT btrim(regexp_replace(coalesce(p, ''), '[<>[:cntrl:]\u007F-\u009F  ‭‮[:space:]\u0085   -   　]+', ' ', 'g')) AS c) x
$$;

-- Téléphone d'une garde : séparateurs usuels retirés ; NULL si ce n'est pas 0 suivi de 8 ou 9 chiffres (aucun préfixe international converti : À VÉRIFIER)
CREATE OR REPLACE FUNCTION cloud_vitrine_telephone(p text) RETURNS text
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT CASE WHEN x.c ~ '^0[0-9]{8,9}$' THEN x.c END FROM (SELECT regexp_replace(coalesce(p, ''), '[ .()/-]', '', 'g') AS c) x
$$;

-- Plages d'une exception : paires début/fin (1 à 3), croissantes, sans chevauchement (copie centrale de vitrine_plages_valides du script local 207, bornes de tableau en plus)
CREATE OR REPLACE FUNCTION cloud_vitrine_plages_valides(p smallint[]) RETURNS boolean
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT p IS NOT NULL AND array_ndims(p) = 1 AND array_lower(p, 1) = 1 AND cardinality(p) IN (2, 4, 6) AND array_position(p, NULL) IS NULL
       AND NOT EXISTS (SELECT 1 FROM generate_subscripts(p, 1) AS i
                       WHERE i % 2 = 1 AND (p[i] < 0 OR p[i] > 1439 OR p[i + 1] > 1440 OR p[i + 1] <= p[i]
                                            OR (i > 1 AND p[i] < p[i - 1])))
$$;

-- Identifiant public d'une officine : HMAC-SHA256 de son identifiant interne (clé secrète du central), 60 premiers bits en 12 caractères base32 (a-z, 2-7)
CREATE OR REPLACE FUNCTION cloud_vitrine_id_public(p_officine uuid) RETURNS text
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_h bytea; v_n bigint := 0; v_s text := ''; i int;
BEGIN
    SELECT hmac(convert_to(p_officine::text, 'UTF8'), k.cle, 'sha256') INTO v_h FROM vitrine_cle_id_public k WHERE k.id = 1;
    IF v_h IS NULL THEN
        RAISE EXCEPTION 'Clé des identifiants publics absente (script 080 à repasser).';
    END IF;
    FOR i IN 0..6 LOOP v_n := (v_n << 8) | get_byte(v_h, i); END LOOP;
    v_n := (v_n << 4) | (get_byte(v_h, 7) >> 4);
    FOR i IN REVERSE 11..0 LOOP
        v_s := v_s || substr('abcdefghijklmnopqrstuvwxyz234567', ((v_n >> (5 * i)) & 31)::int + 1, 1);
    END LOOP;
    RETURN v_s;
END $$;

-- Évaluation d'UNE officine : motif de publication et fiche publiée (sans effet de bord ; l'officine posée est rendue telle qu'elle était)
CREATE OR REPLACE FUNCTION cloud_vitrine_evaluer(p_officine uuid)
RETURNS TABLE (motif text, id_public text, fiche jsonb)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE
    v_prec text := current_setting('app.officine_id', true);
    o officine; v_reg vitrine_reglage; p vitrine_publication; v_commune ref_commune;
    v_motif text; v_id text; v_fiche jsonb; v_semaine jsonb; v_exceptions jsonb; v_maj timestamptz; v_dernier timestamptz;
    v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    SELECT * INTO o FROM officine x WHERE x.id = p_officine;
    IF NOT FOUND OR o.resiliee_le IS NOT NULL THEN
        RETURN QUERY SELECT 'resiliee'::text, NULL::text, NULL::jsonb; RETURN;
    END IF;
    IF EXISTS (SELECT 1 FROM vitrine_exclusion x WHERE x.officine_id = p_officine AND x.levee_le IS NULL) THEN
        RETURN QUERY SELECT 'exclue'::text, NULL::text, NULL::jsonb; RETURN;
    END IF;
    SELECT * INTO v_reg FROM vitrine_reglage x WHERE x.id = 1;

    -- Miroirs cloisonnés (FORCE ROW LEVEL SECURITY) : l'officine est posée le temps de la lecture
    PERFORM set_config('app.officine_id', p_officine::text, true);
    SELECT * INTO p FROM vitrine_publication x WHERE x.officine_id = p_officine AND x.id = 1 AND x.sync_absente_le IS NULL;
    v_motif := CASE
        WHEN p.officine_id IS NULL OR NOT coalesce(p.accord, false) THEN 'sans_accord'
        WHEN p.charte_version IS NULL OR p.charte_version < v_reg.charte_version_exigee THEN 'charte_ancienne'
        WHEN NOT EXISTS (SELECT 1 FROM vitrine_charte c WHERE c.version = p.charte_version
                         AND p.charte_empreinte IN (c.empreinte_fr, c.empreinte_ar, c.empreinte_en)) THEN 'charte_incoherente'
        WHEN p.nom_public IS NULL OR p.adresse_publique IS NULL OR p.telephone_1 IS NULL THEN 'fiche_incomplete'
    END;
    IF v_motif IS NULL THEN
        SELECT c.* INTO v_commune FROM reseau_officine r JOIN ref_commune c ON c.id = r.commune_id AND c.wilaya_code = r.wilaya_code
        WHERE r.officine_id = p_officine;
        IF NOT FOUND THEN v_motif := 'sans_commune'; END IF;
    END IF;
    IF v_motif IS NULL THEN
        IF NOT cloud_vitrine_texte_valide(p.nom_public, 2, 120) OR NOT cloud_vitrine_texte_valide(p.adresse_publique, 1, 300)
           OR p.telephone_1 !~ '^0[0-9]{8,9}$' OR (p.telephone_2 IS NOT NULL AND p.telephone_2 !~ '^0[0-9]{8,9}$')
           OR p.feries IS NULL OR p.feries NOT IN ('ferme', 'normal')
           -- Semaine : chaque plage valide, aucune plage d'un même jour ne chevauche une autre
           OR EXISTS (SELECT 1 FROM vitrine_horaire h WHERE h.officine_id = p_officine AND h.sync_absente_le IS NULL
                      AND (h.jour BETWEEN 1 AND 7 AND h.plage BETWEEN 1 AND 3 AND h.debut_min BETWEEN 0 AND 1439
                           AND h.fin_min BETWEEN 1 AND 1440 AND h.fin_min > h.debut_min) IS NOT TRUE)
           OR EXISTS (SELECT 1 FROM vitrine_horaire a JOIN vitrine_horaire b ON b.officine_id = a.officine_id AND b.jour = a.jour AND b.plage > a.plage
                      AND b.sync_absente_le IS NULL AND a.debut_min < b.fin_min AND b.debut_min < a.fin_min
                      WHERE a.officine_id = p_officine AND a.sync_absente_le IS NULL)
           -- Exceptions utiles (qui finissent aujourd'hui ou plus tard, 60 jours d'avance au plus) : valides et sans recouvrement
           OR EXISTS (SELECT 1 FROM vitrine_exception x WHERE x.officine_id = p_officine AND x.sync_absente_le IS NULL AND x.au >= v_jour AND x.du <= v_jour + 60
                      AND (x.au >= x.du AND x.au - x.du <= 60
                           AND ((x.nature = 'fermee' AND x.plages IS NULL) OR (x.nature = 'horaires' AND cloud_vitrine_plages_valides(x.plages)))) IS NOT TRUE)
           OR EXISTS (SELECT 1 FROM vitrine_exception a JOIN vitrine_exception b ON b.officine_id = a.officine_id AND b.id > a.id AND b.sync_absente_le IS NULL
                      AND b.au >= v_jour AND b.du <= v_jour + 60 AND a.du <= b.au AND b.du <= a.au
                      WHERE a.officine_id = p_officine AND a.sync_absente_le IS NULL AND a.au >= v_jour AND a.du <= v_jour + 60) THEN
            v_motif := 'donnees_invalides';
        END IF;
    END IF;
    IF v_motif IS NULL THEN
        SELECT max(e.dernier_recu_le) INTO v_dernier FROM officine_epoque e WHERE e.officine_id = p_officine;
        IF v_dernier IS NULL OR v_dernier < now() - make_interval(days => v_reg.officine_silence_jours) THEN
            v_motif := 'silencieuse';
        END IF;
    END IF;

    IF v_motif IS NULL THEN
        v_motif := 'ok';
        v_id := cloud_vitrine_id_public(p_officine);
        SELECT coalesce(jsonb_agg(jsonb_build_object('jour', j.jour, 'plages', j.plages) ORDER BY j.jour), '[]'::jsonb) INTO v_semaine
        FROM (SELECT h.jour, jsonb_agg(jsonb_build_array(h.debut_min, h.fin_min) ORDER BY h.debut_min, h.fin_min) AS plages
              FROM vitrine_horaire h WHERE h.officine_id = p_officine AND h.sync_absente_le IS NULL GROUP BY h.jour) j;
        SELECT coalesce(jsonb_agg(jsonb_build_object('du', to_char(x.du, 'YYYY-MM-DD'), 'au', to_char(x.au, 'YYYY-MM-DD'), 'nature', x.nature,
                                  'plages', CASE WHEN x.nature = 'fermee' THEN '[]'::jsonb
                                                 ELSE (SELECT jsonb_agg(jsonb_build_array(x.plages[i], x.plages[i + 1]) ORDER BY i)
                                                       FROM generate_series(1, cardinality(x.plages), 2) AS i) END) ORDER BY x.du, x.au), '[]'::jsonb) INTO v_exceptions
        FROM (SELECT y.* FROM vitrine_exception y WHERE y.officine_id = p_officine AND y.sync_absente_le IS NULL AND y.au >= v_jour AND y.du <= v_jour + 60
              ORDER BY y.du, y.au LIMIT 60) x;
        v_maj := greatest(coalesce(p.modifie_le, p.sync_recu_le),
                          (SELECT max(h.modifie_le) FROM vitrine_horaire h WHERE h.officine_id = p_officine AND h.sync_absente_le IS NULL),
                          (SELECT max(x.cree_le) FROM vitrine_exception x WHERE x.officine_id = p_officine AND x.sync_absente_le IS NULL));
        v_fiche := jsonb_build_object('id', v_id, 'nom', p.nom_public, 'adresse', p.adresse_publique,
                                      'telephones', CASE WHEN p.telephone_2 IS NULL THEN jsonb_build_array(p.telephone_1) ELSE jsonb_build_array(p.telephone_1, p.telephone_2) END,
                                      'commune', v_commune.id, 'feries', p.feries, 'semaine', v_semaine, 'exceptions', v_exceptions,
                                      'majLe', to_char(v_maj AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'));
    END IF;
    PERFORM set_config('app.officine_id', coalesce(v_prec, ''), true);
    RETURN QUERY SELECT v_motif, v_id, v_fiche;
END $$;

-- Motif de publication d'une officine : « ok » ou le premier motif qui l'écarte
CREATE OR REPLACE FUNCTION cloud_vitrine_publiable(p_officine uuid) RETURNS text
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT e.motif FROM cloud_vitrine_evaluer(p_officine) e
$$;

-- Toutes les officines inscrites (non résiliées) évaluées une fois
CREATE OR REPLACE FUNCTION cloud_vitrine_evaluer_toutes() RETURNS TABLE (officine_id uuid, motif text, id_public text, fiche jsonb)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT o.id, e.motif, e.id_public, e.fiche FROM officine o CROSS JOIN LATERAL cloud_vitrine_evaluer(o.id) e WHERE o.resiliee_le IS NULL ORDER BY o.id
$$;

-- ---- 12. Instantané « vitrine-v1 » (API centrale, lot C2) ----
-- Liste FERMÉE de colonnes : seules celles du contrat sont écrites. Les noms du référentiel sont nettoyés (espaces en bord, caractères de contrôle :
-- la commune 1384 a un espace en tête dans nom_ar au 2026-12-01) pour que le contrôle strict de la vitrine ne refuse jamais l'instantané entier. numero = 0 et genereLe = maintenant : C2 pose le numéro
-- (cloud_vitrine_numero_suivant), canonicalise, signe et envoie. L'empreinte de détection de changement se calcule en C2 avec
-- numero et genereLe fixes. Interrupteur coupé : état « fermee », aucune officine, aucune garde (référentiel et fériés restent).
-- Rejeu protégé : les scripts 085 et 087 redéfinissent cette fonction : rejouer le 080 seul ne doit jamais l'écraser (version en place reconnue à son commentaire, qui nomme les scripts qui l'ont définie)
DO $garde$
BEGIN
    IF (coalesce(obj_description(to_regprocedure('cloud_vitrine_instantane()'), 'pg_proc'), '') LIKE '%085%' OR coalesce(obj_description(to_regprocedure('cloud_vitrine_instantane()'), 'pg_proc'), '') LIKE '%087%') THEN
        RAISE NOTICE '080 : cloud_vitrine_instantane déjà redéfinie par un script plus récent, gardée telle quelle';
    ELSE
        EXECUTE $fn$CREATE OR REPLACE FUNCTION cloud_vitrine_instantane() RETURNS jsonb
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE
    v_active boolean; v_officines jsonb := '[]'::jsonb; v_gardes jsonb := '[]'::jsonb; v_referentiel jsonb; v_feries jsonb; v_version int;
    v_jour date := (now() AT TIME ZONE 'Africa/Algiers')::date;
BEGIN
    SELECT g.active INTO v_active FROM vitrine_reglage g WHERE g.id = 1;
    SELECT x.version INTO v_version FROM referentiel_version x WHERE x.id = 1;
    SELECT jsonb_build_object(
        'version', 'ref-' || coalesce(v_version, 0),
        'wilayas', (SELECT coalesce(jsonb_agg(jsonb_build_object('code', w.code, 'nom', coalesce(cloud_vitrine_texte_propre(w.nom, 1, 100), 'Wilaya ' || w.code), 'nomAr', NULL::text) ORDER BY w.code), '[]'::jsonb) FROM ref_wilaya w),
        'communes', (SELECT coalesce(jsonb_agg(jsonb_build_object('id', c.id, 'wilaya', c.wilaya_code, 'daira', c.daira_id, 'nom', coalesce(cloud_vitrine_texte_propre(c.nom, 1, 100), 'Commune ' || c.id),
                                                                  'nomAr', cloud_vitrine_texte_propre(c.nom_ar, 1, 100),
                                                                  'lat', c.latitude::float8, 'lon', c.longitude::float8,
                                                                  'approchee', coalesce(c.position_source, '') ILIKE '%approch%') ORDER BY c.id), '[]'::jsonb)
                     FROM ref_commune c)) INTO v_referentiel;
    SELECT coalesce(jsonb_agg(jsonb_build_object('jour', to_char(f.jour, 'YYYY-MM-DD'), 'fr', f.libelle_fr, 'ar', f.libelle_ar, 'en', f.libelle_en) ORDER BY f.jour), '[]'::jsonb)
    INTO v_feries FROM vitrine_jour_ferie f WHERE f.retire_le IS NULL AND f.jour >= v_jour - 1;

    IF coalesce(v_active, false) THEN
        WITH ev AS MATERIALIZED (
            SELECT t.officine_id, t.id_public, t.fiche, row_number() OVER (PARTITION BY t.id_public ORDER BY t.officine_id) AS rang
            FROM cloud_vitrine_evaluer_toutes() t WHERE t.motif = 'ok'),
        pub AS (SELECT e.officine_id, e.id_public, e.fiche FROM ev e WHERE e.rang = 1),
        gar AS (
            SELECT g.id AS garde_id, g.type, g.zone_niveau, g.debut, g.fin, c.id AS commune, u.id_public,
                   coalesce(u.fiche ->> 'nom', cloud_vitrine_texte_propre(r.nom, 2, 120), cloud_vitrine_texte_propre(o.libelle, 2, 120)) AS nom,
                   CASE WHEN u.id_public IS NOT NULL THEN u.fiche ->> 'adresse' ELSE cloud_vitrine_texte_propre(r.adresse, 1, 300) END AS adresse,
                   CASE WHEN u.id_public IS NOT NULL THEN u.fiche -> 'telephones' ->> 0 ELSE cloud_vitrine_telephone(r.telephone) END AS telephone
            FROM garde g
            JOIN officine o ON o.id = g.officine_id AND o.resiliee_le IS NULL
            JOIN reseau_officine r ON r.officine_id = g.officine_id
            JOIN ref_commune c ON c.id = r.commune_id AND c.wilaya_code = r.wilaya_code
            LEFT JOIN pub u ON u.officine_id = g.officine_id
            WHERE g.retiree_le IS NULL AND g.fin > now() - interval '1 day' AND g.debut < now() + interval '8 days')
        SELECT (SELECT coalesce(jsonb_agg(u.fiche ORDER BY u.id_public), '[]'::jsonb) FROM pub u),
               (SELECT coalesce(jsonb_agg(jsonb_build_object('officine', x.id_public, 'nom', x.nom, 'adresse', x.adresse, 'telephone', x.telephone, 'commune', x.commune,
                                                             'type', x.type, 'zone', x.zone_niveau,
                                                             'debut', to_char(x.debut AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'),
                                                             'fin', to_char(x.fin AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"')) ORDER BY x.debut, x.fin, x.garde_id), '[]'::jsonb)
                FROM gar x WHERE x.nom IS NOT NULL)
        INTO v_officines, v_gardes;
    END IF;

    RETURN jsonb_build_object('format', 'vitrine-v1', 'numero', 0, 'genereLe', to_char(now() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'),
                              'etat', CASE WHEN coalesce(v_active, false) THEN 'ouverte' ELSE 'fermee' END, 'fuseau', 'Africa/Algiers',
                              'referentiel', v_referentiel, 'feries', v_feries, 'officines', v_officines, 'gardes', v_gardes);
END $$$fn$;
    END IF;
END $garde$;

-- Numéro d'envoi suivant (séquence : croissant, des trous sont permis)
CREATE OR REPLACE FUNCTION cloud_vitrine_numero_suivant() RETURNS bigint
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT nextval('vitrine_envoi_numero_seq')
$$;

-- Journal d'un essai d'envoi (crée la ligne de l'instantané au premier essai ; une même empreinte est exigée ensuite)
CREATE OR REPLACE FUNCTION cloud_vitrine_envoi_noter(p_numero bigint, p_genere_le timestamptz, p_empreinte text, p_etat text, p_nb_officines int,
                                                     p_nb_gardes int, p_octets bigint, p_resultat text, p_code_http int, p_duree_ms int) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_empreinte text;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_envoi', p_numero));
    SELECT e.empreinte INTO v_empreinte FROM vitrine_envoi e WHERE e.numero = p_numero;
    IF NOT FOUND THEN
        INSERT INTO vitrine_envoi (numero, genere_le, empreinte, etat, nb_officines, nb_gardes, octets)
        VALUES (p_numero, p_genere_le, p_empreinte, p_etat, p_nb_officines, p_nb_gardes, p_octets);
    ELSIF v_empreinte IS DISTINCT FROM p_empreinte THEN
        RAISE EXCEPTION 'Envoi % : une autre empreinte est déjà notée pour ce numéro.', p_numero;
    END IF;
    INSERT INTO vitrine_envoi_essai (numero, resultat, code_http, duree_ms) VALUES (p_numero, p_resultat, p_code_http, p_duree_ms);
END $$;

-- Dernier instantané reçu par la vitrine (appliqué, ou déjà reçu) : reprise et détection de changement
CREATE OR REPLACE FUNCTION cloud_vitrine_dernier_applique() RETURNS TABLE (numero bigint, empreinte text, etat text, genere_le timestamptz, applique_le timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT e.numero, e.empreinte, e.etat, e.genere_le, max(s.le)
    FROM vitrine_envoi e JOIN vitrine_envoi_essai s ON s.numero = e.numero AND s.resultat IN ('applique', 'deja_recu')
    GROUP BY e.numero ORDER BY e.numero DESC LIMIT 1
$$;

-- Purge du journal des envois (92 jours au moins, 30 minimum) ; le dernier instantané appliqué est toujours gardé (propriétaire, appelée par C2)
CREATE OR REPLACE FUNCTION cloud_vitrine_envoi_purger(p_jours integer DEFAULT 92) RETURNS bigint
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_garde bigint; n bigint;
BEGIN
    IF p_jours IS NULL OR p_jours < 30 THEN
        RAISE EXCEPTION 'Purge du journal des envois : 30 jours au moins.';
    END IF;
    SELECT coalesce(max(d.numero), 0) INTO v_garde FROM cloud_vitrine_dernier_applique() d;
    PERFORM set_config('cloud.vitrine_purge', 'oui', true);
    DELETE FROM vitrine_envoi_essai s USING vitrine_envoi e
    WHERE e.numero = s.numero AND e.numero <> v_garde AND e.genere_le < now() - make_interval(days => p_jours);
    DELETE FROM vitrine_envoi e WHERE e.numero <> v_garde AND e.genere_le < now() - make_interval(days => p_jours);
    GET DIAGNOSTICS n = ROW_COUNT;
    PERFORM set_config('cloud.vitrine_purge', '', true);
    RETURN n;
END $$;

-- Clés de signature (propriétaire, console de C2) : l'identifiant est calculé, la clé privée n'est jamais en base
CREATE OR REPLACE FUNCTION cloud_vitrine_cle_enregistrer(p_cle_publique text, p_role text) RETURNS text
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v_spki bytea; v_id text;
BEGIN
    IF p_role IS NULL OR p_role NOT IN ('principale', 'secours') THEN RAISE EXCEPTION 'Rôle de clé : principale ou secours.'; END IF;
    BEGIN
        v_spki := decode(btrim(coalesce(p_cle_publique, '')), 'base64');
    EXCEPTION WHEN OTHERS THEN
        RAISE EXCEPTION 'Clé publique illisible (SubjectPublicKeyInfo en base64 attendue).';
    END;
    IF octet_length(v_spki) NOT BETWEEN 50 AND 200 THEN RAISE EXCEPTION 'Clé publique illisible (SubjectPublicKeyInfo ECDSA P-256 attendue).'; END IF;
    v_id := left(encode(sha256(v_spki), 'hex'), 16);
    IF EXISTS (SELECT 1 FROM vitrine_cle_publique k WHERE k.cle_id = v_id AND k.retiree_le IS NOT NULL) THEN
        RAISE EXCEPTION 'Cette clé a été retirée : une clé retirée ne se réutilise pas (en générer une autre).';
    END IF;
    IF EXISTS (SELECT 1 FROM vitrine_cle_publique k WHERE k.role = p_role AND k.retiree_le IS NULL AND k.cle_id <> v_id) THEN
        RAISE EXCEPTION 'Une clé % est déjà active : la retirer d''abord (cloud_vitrine_cle_retirer).', p_role;
    END IF;
    INSERT INTO vitrine_cle_publique (cle_id, cle_publique, role) VALUES (v_id, regexp_replace(encode(v_spki, 'base64'), '[[:space:]]', '', 'g'), p_role)
    ON CONFLICT (cle_id) DO NOTHING;
    PERFORM cloud_journaliser(NULL, NULL, 'vitrine_cle_enregistree', left(format('clé publique de signature enregistrée (%s) : %s', p_role, v_id), 500));
    RETURN v_id;
END $$;

CREATE OR REPLACE FUNCTION cloud_vitrine_cle_retirer(p_cle_id text) RETURNS boolean
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
BEGIN
    UPDATE vitrine_cle_publique SET retiree_le = now() WHERE cle_id = p_cle_id AND retiree_le IS NULL;
    IF NOT FOUND THEN RETURN false; END IF;
    PERFORM cloud_journaliser(NULL, NULL, 'vitrine_cle_retiree', left(format('clé publique de signature retirée : %s', p_cle_id), 500));
    RETURN true;
END $$;

-- ---- 13. Poste : état de publication et texte de la charte (certificat de l'officine, comme cloud_poste_garde_etat) ----
-- Une ligne : service ouvert (interrupteur de l'éditeur), publiée (ouvert et motif ok : l'officine part au prochain envoi), motif (ok ou
-- motif du retrait), version de charte exigée et courante, dernier envoi reçu par la vitrine.
CREATE OR REPLACE FUNCTION cloud_poste_vitrine_etat(p_certificat text)
RETURNS TABLE (service_ouvert boolean, publiee boolean, motif text, charte_version_exigee integer, charte_version_courante integer,
               dernier_envoi_numero bigint, dernier_envoi_le timestamptz)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_reg vitrine_reglage; v_motif text;
BEGIN
    SELECT * INTO v_reg FROM vitrine_reglage x WHERE x.id = 1;
    SELECT e.motif INTO v_motif FROM cloud_vitrine_evaluer(v_off) e;
    RETURN QUERY
        SELECT v_reg.active, v_reg.active AND v_motif = 'ok', v_motif, v_reg.charte_version_exigee, (SELECT max(c.version) FROM vitrine_charte c),
               d.numero, d.applique_le
        FROM (SELECT 1) un LEFT JOIN cloud_vitrine_dernier_applique() d ON true;
END $$;

-- Texte de la version courante de la charte (langue fr, ar ou en ; toute autre : français, qui fait foi) et son empreinte SHA-256
CREATE OR REPLACE FUNCTION cloud_poste_vitrine_charte(p_certificat text, p_langue text)
RETURNS TABLE (version integer, langue text, texte text, empreinte text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v_off uuid := cloud_reseau_exiger_certificat(p_certificat); v_langue text := CASE WHEN p_langue IN ('ar', 'en') THEN p_langue ELSE 'fr' END;
BEGIN
    RETURN QUERY
        SELECT c.version, v_langue,
               CASE v_langue WHEN 'ar' THEN c.texte_ar WHEN 'en' THEN c.texte_en ELSE c.texte_fr END,
               CASE v_langue WHEN 'ar' THEN c.empreinte_ar WHEN 'en' THEN c.empreinte_en ELSE c.empreinte_fr END
        FROM vitrine_charte c ORDER BY c.version DESC LIMIT 1;
END $$;

-- ---- 14. Écrans de l'éditeur (C3) : session de l'éditeur exigée (cloud_ecran_editeur), contrôles AVANT le code ----
-- Tuiles : interrupteur, seuils, charte, dernier envoi (nombres du dernier instantané noté), gardes sans commune (écartées de l'instantané)
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_etat(p_empreinte_jeton text)
RETURNS TABLE (active boolean, conditions_levees boolean, active_le timestamptz, active_par text, charte_version_exigee integer, charte_version_courante integer,
               gardes_validite_heures integer, officine_silence_jours integer, modifie_le timestamptz,
               dernier_numero bigint, dernier_genere_le timestamptz, dernier_etat text, dernier_nb_officines integer, dernier_nb_gardes integer,
               dernier_resultat text, dernier_code_http integer, dernier_essai_le timestamptz, dernier_succes_le timestamptz, alerte_envoi boolean,
               gardes_sans_commune bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; g vitrine_reglage; e vitrine_envoi; s vitrine_envoi_essai; v_succes timestamptz; v_par text; v_sans bigint;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT * INTO g FROM vitrine_reglage x WHERE x.id = 1;
    SELECT c.nom INTO v_par FROM compte_distant c WHERE c.id = g.active_par;
    SELECT * INTO e FROM vitrine_envoi x ORDER BY x.numero DESC LIMIT 1;
    SELECT * INTO s FROM vitrine_envoi_essai x ORDER BY x.le DESC, x.id DESC LIMIT 1;
    SELECT max(x.le) INTO v_succes FROM vitrine_envoi_essai x WHERE x.resultat IN ('applique', 'deja_recu');
    SELECT count(*) INTO v_sans FROM garde x JOIN officine o ON o.id = x.officine_id AND o.resiliee_le IS NULL
        LEFT JOIN reseau_officine r ON r.officine_id = x.officine_id LEFT JOIN ref_commune c ON c.id = r.commune_id AND c.wilaya_code = r.wilaya_code
        WHERE x.retiree_le IS NULL AND x.fin > now() - interval '1 day' AND x.debut < now() + interval '8 days' AND c.id IS NULL;
    RETURN QUERY SELECT g.active, g.conditions_levees, g.active_le, v_par, g.charte_version_exigee, (SELECT max(c.version) FROM vitrine_charte c),
        g.gardes_validite_heures, g.officine_silence_jours, g.modifie_le,
        e.numero, e.genere_le, e.etat, e.nb_officines, e.nb_gardes, s.resultat, s.code_http, s.le, v_succes,
        -- Alerte : le dernier essai a échoué et aucun envoi n'a abouti depuis plus de 30 minutes
        coalesce(s.resultat IN ('refuse', 'echec') AND coalesce(v_succes, e.cree_le, s.le) < now() - interval '30 minutes', false), v_sans;
END $$;

-- Officines par motif (évaluation de toutes les officines : nombres seulement)
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_motifs(p_empreinte_jeton text) RETURNS TABLE (motif text, nombre bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT CASE WHEN t.motif = 'ok' THEN 'publiee' ELSE t.motif END, count(*) FROM cloud_vitrine_evaluer_toutes() t GROUP BY 1 ORDER BY 1;
END $$;

-- Interrupteur. Statuts : ok, format (valeur absente), inchange (déjà dans cet état : aucun code consommé), conditions (ACTIVATION sans la
-- case « conditions R1, R4 et R7 levées » : refusée ; la DÉSACTIVATION ne l'exige pas et la remet à faux), puis ceux du code (faux, expire, epuise, aucun).
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_regler(p_empreinte_jeton text, p_active boolean, p_conditions boolean, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_actuel boolean;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_reglage', 0));
    SELECT g.active INTO v_actuel FROM vitrine_reglage g WHERE g.id = 1;
    r := CASE WHEN p_active IS NULL THEN 'format' WHEN p_active = v_actuel THEN 'inchange'
              WHEN p_active AND NOT coalesce(p_conditions, false) THEN 'conditions' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_interrupteur', 'refus', 'reglage:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE vitrine_reglage SET active = p_active, conditions_levees = p_active, active_le = CASE WHEN p_active THEN now() ELSE active_le END,
        active_par = CASE WHEN p_active THEN v.compte_id ELSE active_par END, modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_interrupteur', 'ok', CASE WHEN p_active THEN 'active' ELSE 'desactive' END);
    PERFORM cloud_journaliser(NULL, NULL, CASE WHEN p_active THEN 'vitrine_activee' ELSE 'vitrine_desactivee' END,
        CASE WHEN p_active THEN 'Tracodex Qarib activé par l''éditeur, conditions R1, R4 et R7 déclarées levées' ELSE 'Tracodex Qarib désactivé par l''éditeur' END);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Seuils. Statuts : ok, format (valeur absente), gardes (1 à 48 heures), silence (3 à 90 jours), inchange (aucune valeur changée : aucun code
-- consommé), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_seuils(p_empreinte_jeton text, p_gardes_heures integer, p_silence_jours integer, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; g vitrine_reglage;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_reglage', 0));
    SELECT * INTO g FROM vitrine_reglage x WHERE x.id = 1;
    r := CASE WHEN p_gardes_heures IS NULL OR p_silence_jours IS NULL THEN 'format'
              WHEN p_gardes_heures NOT BETWEEN 1 AND 48 THEN 'gardes'
              WHEN p_silence_jours NOT BETWEEN 3 AND 90 THEN 'silence'
              WHEN p_gardes_heures = g.gardes_validite_heures AND p_silence_jours = g.officine_silence_jours THEN 'inchange' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_seuils', 'refus', 'reglage:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE vitrine_reglage SET gardes_validite_heures = p_gardes_heures, officine_silence_jours = p_silence_jours, modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_seuils', 'ok', 'reglage');
    PERFORM cloud_journaliser(NULL, NULL, 'vitrine_seuils', left(format('seuils de Tracodex Qarib changés par l''éditeur : gardes %s h, silence %s jours', p_gardes_heures, p_silence_jours), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Officines : liste paginée et filtrée (wilaya, commune, nom, motif ; motif « publiee » ou un motif de retrait). Page bornée 1 à 10 000, taille 10 à 100.
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_officines(p_empreinte_jeton text, p_wilaya text, p_commune integer, p_nom text, p_motif text, p_page int, p_taille int)
RETURNS TABLE (total bigint, officine_id uuid, libelle text, nom text, wilaya_code text, commune_id integer, commune text, motif text, id_public text, exclue boolean)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_cle text := cloud_entraide_cle(left(coalesce(p_nom, ''), 60));
        v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_motif text := nullif(btrim(coalesce(p_motif, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF v_motif IS NOT NULL AND v_motif NOT IN ('publiee', 'resiliee', 'exclue', 'sans_accord', 'charte_ancienne', 'charte_incoherente', 'fiche_incomplete', 'sans_commune', 'donnees_invalides', 'silencieuse') THEN
        RETURN;
    END IF;
    RETURN QUERY
    WITH cand AS (
        SELECT o.id, o.libelle AS libelle, coalesce(nullif(btrim(r.nom), ''), o.libelle) AS nom, r.wilaya_code, r.commune_id, c.nom AS commune
        FROM officine o LEFT JOIN reseau_officine r ON r.officine_id = o.id LEFT JOIN ref_commune c ON c.id = r.commune_id AND c.wilaya_code = r.wilaya_code
        WHERE (nullif(p_wilaya, '') IS NULL OR r.wilaya_code = p_wilaya) AND (p_commune IS NULL OR r.commune_id = p_commune)
          AND (v_cle = '' OR position(v_cle IN cloud_entraide_cle(coalesce(nullif(btrim(r.nom), ''), o.libelle))) > 0)),
    pagee AS (
        SELECT count(*) OVER () AS total, k.* FROM cand k ORDER BY k.nom, k.id OFFSET (v_page - 1) * v_taille LIMIT v_taille)
    SELECT p.total, p.id, p.libelle, p.nom, p.wilaya_code, p.commune_id, p.commune, CASE WHEN e.motif = 'ok' THEN 'publiee' ELSE e.motif END, e.id_public,
           EXISTS (SELECT 1 FROM vitrine_exclusion x WHERE x.officine_id = p.id AND x.levee_le IS NULL)
    FROM pagee p CROSS JOIN LATERAL cloud_vitrine_evaluer(p.id) e
    WHERE v_motif IS NULL
    UNION ALL
    SELECT count(*) OVER (), z.id, z.libelle, z.nom, z.wilaya_code, z.commune_id, z.commune, z.motif, z.id_public, z.exclue
    FROM (
        SELECT k.id, k.libelle, k.nom, k.wilaya_code, k.commune_id, k.commune, CASE WHEN e.motif = 'ok' THEN 'publiee' ELSE e.motif END AS motif, e.id_public,
               EXISTS (SELECT 1 FROM vitrine_exclusion x WHERE x.officine_id = k.id AND x.levee_le IS NULL) AS exclue
        FROM cand k CROSS JOIN LATERAL cloud_vitrine_evaluer(k.id) e WHERE v_motif IS NOT NULL) z
    WHERE z.motif = v_motif
    ORDER BY 4, 2 OFFSET (CASE WHEN v_motif IS NULL THEN 0 ELSE (v_page - 1) * v_taille END) LIMIT v_taille;
END $$;

-- Exclusion d'une officine. Statuts : ok, officine (inconnue ou résiliée), motif (3 à 300 caractères, une ligne, sans balise), existe (déjà exclue),
-- puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_exclure(p_empreinte_jeton text, p_officine uuid, p_motif text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_motif text := btrim(regexp_replace(coalesce(p_motif, ''), '\s+', ' ', 'g'));
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_exclusion', 0));
    r := CASE WHEN p_officine IS NULL OR NOT EXISTS (SELECT 1 FROM officine o WHERE o.id = p_officine AND o.resiliee_le IS NULL) THEN 'officine'
              WHEN NOT cloud_vitrine_texte_valide(v_motif, 3, 300) THEN 'motif'
              WHEN EXISTS (SELECT 1 FROM vitrine_exclusion x WHERE x.officine_id = p_officine AND x.levee_le IS NULL) THEN 'existe' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_exclusion', 'refus', 'exclusion:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    INSERT INTO vitrine_exclusion (officine_id, motif, exclue_par) VALUES (p_officine, v_motif, v.compte_id);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'vitrine_exclusion', 'ok', 'exclusion');
    PERFORM cloud_journaliser(p_officine, NULL, 'vitrine_exclusion', 'officine retirée de Tracodex Qarib par l''éditeur');
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Levée de l'exclusion. Statuts : ok, aucune (officine non exclue), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_lever(p_empreinte_jeton text, p_officine uuid, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_id bigint;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_exclusion', 0));
    SELECT x.id INTO v_id FROM vitrine_exclusion x WHERE x.officine_id = p_officine AND x.levee_le IS NULL;
    r := CASE WHEN v_id IS NULL THEN 'aucune' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_exclusion', 'refus', 'levee:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE vitrine_exclusion SET levee_le = now(), levee_par = v.compte_id WHERE id = v_id;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'vitrine_exclusion', 'ok', 'levee');
    PERFORM cloud_journaliser(p_officine, NULL, 'vitrine_exclusion_levee', 'exclusion de Tracodex Qarib levée par l''éditeur');
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Jours fériés : liste d'une année (année absente : l'année courante d'Algérie), paginée
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_feries(p_empreinte_jeton text, p_annee integer, p_page int, p_taille int)
RETURNS TABLE (total bigint, jour date, libelle_fr text, libelle_ar text, libelle_en text, ajoute_le timestamptz, par text, retire_le timestamptz)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_annee int := coalesce(p_annee, extract(year FROM (now() AT TIME ZONE 'Africa/Algiers'))::int);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), f.jour, f.libelle_fr, f.libelle_ar, f.libelle_en, f.ajoute_le, coalesce(c.nom, 'script d''installation'), f.retire_le
        FROM vitrine_jour_ferie f LEFT JOIN compte_distant c ON c.id = f.ajoute_par
        WHERE extract(year FROM f.jour) = v_annee ORDER BY f.jour OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;

-- Ajout d'un jour férié (un jour retiré se rajoute : libellés remplacés). Statuts : ok, jour (absent, passé ou à plus de 3 ans), libelle (1 à 100
-- caractères, une ligne, sans balise, dans les trois langues), existe, puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_ferie_ajouter(p_empreinte_jeton text, p_jour date, p_fr text, p_ar text, p_en text, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_aujourdhui date := (now() AT TIME ZONE 'Africa/Algiers')::date;
        v_fr text := btrim(regexp_replace(coalesce(p_fr, ''), '\s+', ' ', 'g')); v_ar text := btrim(regexp_replace(coalesce(p_ar, ''), '\s+', ' ', 'g'));
        v_en text := btrim(regexp_replace(coalesce(p_en, ''), '\s+', ' ', 'g')); f vitrine_jour_ferie;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_jour_ferie', 0));
    SELECT * INTO f FROM vitrine_jour_ferie x WHERE x.jour = p_jour;
    r := CASE WHEN p_jour IS NULL OR p_jour < v_aujourdhui OR p_jour > v_aujourdhui + 1096 THEN 'jour'
              WHEN NOT (cloud_vitrine_texte_valide(v_fr, 1, 100) AND cloud_vitrine_texte_valide(v_ar, 1, 100) AND cloud_vitrine_texte_valide(v_en, 1, 100)) THEN 'libelle'
              WHEN f.jour IS NOT NULL AND f.retire_le IS NULL THEN 'existe' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_ferie', 'refus', 'ajout:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    IF f.jour IS NOT NULL THEN
        UPDATE vitrine_jour_ferie SET libelle_fr = v_fr, libelle_ar = v_ar, libelle_en = v_en, ajoute_le = now(), ajoute_par = v.compte_id, retire_le = NULL, retire_par = NULL WHERE jour = p_jour;
    ELSE
        INSERT INTO vitrine_jour_ferie (jour, libelle_fr, libelle_ar, libelle_en, ajoute_par) VALUES (p_jour, v_fr, v_ar, v_en, v.compte_id);
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_ferie', 'ok', 'ajout');
    PERFORM cloud_journaliser(NULL, NULL, 'vitrine_ferie_ajoute', left(format('jour férié ajouté à Tracodex Qarib : %s', p_jour), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Retrait d'un jour férié. Statuts : ok, inconnu (absent ou déjà retiré), puis ceux du code.
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_ferie_retirer(p_empreinte_jeton text, p_jour date, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_jour_ferie', 0));
    r := CASE WHEN p_jour IS NULL OR NOT EXISTS (SELECT 1 FROM vitrine_jour_ferie x WHERE x.jour = p_jour AND x.retire_le IS NULL) THEN 'inconnu' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_ferie', 'refus', 'retrait:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE vitrine_jour_ferie SET retire_le = now(), retire_par = v.compte_id WHERE jour = p_jour;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_ferie', 'ok', 'retrait');
    PERFORM cloud_journaliser(NULL, NULL, 'vitrine_ferie_retire', left(format('jour férié retiré de Tracodex Qarib : %s', p_jour), 500));
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Charte : versions publiées (texte exclu), la plus récente d'abord
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_chartes(p_empreinte_jeton text)
RETURNS TABLE (version integer, publiee_le timestamptz, par text, ajoute_obligation boolean, exigee boolean, empreinte_fr text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT c.version, c.publiee_le, coalesce(a.nom, 'script d''installation'), c.ajoute_obligation, c.version = (SELECT g.charte_version_exigee FROM vitrine_reglage g WHERE g.id = 1), c.empreinte_fr
        FROM vitrine_charte c LEFT JOIN compte_distant a ON a.id = c.publiee_par ORDER BY c.version DESC;
END $$;

-- Publication d'une nouvelle version. Statuts : ok (avec la version), format (texte absent), texte (chaque texte de 20 à 20 000 caractères, sans caractère de
-- contrôle autre que le retour à la ligne et la tabulation), identique (trois textes identiques à la version courante), puis ceux du code. Avec
-- « ajoute une obligation », les officines qui n'ont pas accepté cette version sortent de Tracodex Qarib ; sinon leurs accords restent valables.
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_charte_publier(p_empreinte_jeton text, p_fr text, p_ar text, p_en text, p_ajoute_obligation boolean, p_empreinte_code text)
RETURNS TABLE (statut text, version integer)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; n integer; c vitrine_charte;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('vitrine_charte', 0));
    SELECT * INTO c FROM vitrine_charte x ORDER BY x.version DESC LIMIT 1;
    r := CASE WHEN p_fr IS NULL OR p_ar IS NULL OR p_en IS NULL OR p_ajoute_obligation IS NULL THEN 'format'
              WHEN NOT (char_length(p_fr) BETWEEN 20 AND 20000 AND char_length(p_ar) BETWEEN 20 AND 20000 AND char_length(p_en) BETWEEN 20 AND 20000)
                   OR p_fr ~ '[\x01-\x08\x0B\x0C\x0E-\x1F\x7F]' OR p_ar ~ '[\x01-\x08\x0B\x0C\x0E-\x1F\x7F]' OR p_en ~ '[\x01-\x08\x0B\x0C\x0E-\x1F\x7F]' THEN 'texte'
              WHEN p_fr = c.texte_fr AND p_ar = c.texte_ar AND p_en = c.texte_en THEN 'identique' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_charte', 'refus', 'publication:' || r);
        RETURN QUERY SELECT r, NULL::integer; RETURN;
    END IF;
    n := c.version + 1;
    INSERT INTO vitrine_charte (version, texte_fr, texte_ar, texte_en, empreinte_fr, empreinte_ar, empreinte_en, ajoute_obligation, publiee_par)
    VALUES (n, p_fr, p_ar, p_en, encode(sha256(convert_to(p_fr, 'UTF8')), 'hex'), encode(sha256(convert_to(p_ar, 'UTF8')), 'hex'),
            encode(sha256(convert_to(p_en, 'UTF8')), 'hex'), p_ajoute_obligation, v.compte_id);
    IF p_ajoute_obligation THEN
        UPDATE vitrine_reglage SET charte_version_exigee = n, modifie_le = now(), modifie_par = v.compte_id WHERE id = 1;
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'vitrine_charte', 'ok', 'version:' || n);
    PERFORM cloud_journaliser(NULL, NULL, 'vitrine_charte_publiee',
        left(format('charte de Tracodex Qarib : version %s publiée par l''éditeur (%s)', n, CASE WHEN p_ajoute_obligation THEN 'obligation ajoutée' ELSE 'sans nouvelle obligation' END), 500));
    RETURN QUERY SELECT 'ok'::text, n;
END $$;

-- Journal des envois, paginé (empreinte abrégée à 12 caractères ; le dernier essai donne le résultat, le code HTTP et la durée)
-- Garde de rejeu (2026-12-02, refonte des écrans du central) : définition remplacée par le script 089 (listes filtrées) ; rejouer ce
-- script après le 089 ne la ramène pas en arrière (marqueur : fonction cloud_ecran_vitrine_envois_filtre, posée par 089).
DO $rejeu$ BEGIN
    IF to_regprocedure('public.cloud_ecran_vitrine_envois_filtre(text,text,date,date,integer,integer)') IS NOT NULL THEN
        RAISE NOTICE 'cloud_ecran_vitrine_envois : définition plus récente (script 089) gardée';
    ELSE
        EXECUTE $def$
CREATE OR REPLACE FUNCTION cloud_ecran_vitrine_envois(p_empreinte_jeton text, p_page int, p_taille int)
RETURNS TABLE (total bigint, numero bigint, genere_le timestamptz, empreinte_abregee text, etat text, nb_officines integer, nb_gardes integer, octets bigint,
               resultat text, code_http integer, duree_ms integer, essais bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY
        SELECT count(*) OVER (), e.numero, e.genere_le, left(e.empreinte, 12), e.etat, e.nb_officines, e.nb_gardes, e.octets,
               d.resultat, d.code_http, d.duree_ms, (SELECT count(*) FROM vitrine_envoi_essai s WHERE s.numero = e.numero)
        FROM vitrine_envoi e
        LEFT JOIN LATERAL (SELECT s.resultat, s.code_http, s.duree_ms FROM vitrine_envoi_essai s WHERE s.numero = e.numero ORDER BY s.le DESC, s.id DESC LIMIT 1) d ON true
        ORDER BY e.numero DESC OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
$def$;
    END IF;
END $rejeu$;

-- ---- 15. Droits : rien pour PUBLIC ; l'API des postes n'exécute que ses fonctions, les écrans les leurs ----
REVOKE ALL ON FUNCTION cloud_vitrine_charte_ajout_seul(), cloud_vitrine_ferie_garde(), cloud_vitrine_exclusion_garde(), cloud_vitrine_envoi_garde(),
    cloud_vitrine_texte_valide(text, int, int), cloud_vitrine_texte_propre(text, int, int), cloud_vitrine_telephone(text), cloud_vitrine_plages_valides(smallint[]),
    cloud_vitrine_id_public(uuid), cloud_vitrine_evaluer(uuid), cloud_vitrine_publiable(uuid), cloud_vitrine_evaluer_toutes(),
    cloud_vitrine_instantane(), cloud_vitrine_numero_suivant(), cloud_vitrine_envoi_noter(bigint, timestamptz, text, text, int, int, bigint, text, int, int),
    cloud_vitrine_dernier_applique(), cloud_vitrine_envoi_purger(integer), cloud_vitrine_cle_enregistrer(text, text), cloud_vitrine_cle_retirer(text),
    cloud_poste_vitrine_etat(text), cloud_poste_vitrine_charte(text, text),
    cloud_ecran_vitrine_etat(text), cloud_ecran_vitrine_motifs(text), cloud_ecran_vitrine_regler(text, boolean, boolean, text),
    cloud_ecran_vitrine_seuils(text, integer, integer, text), cloud_ecran_vitrine_officines(text, text, integer, text, text, int, int),
    cloud_ecran_vitrine_exclure(text, uuid, text, text), cloud_ecran_vitrine_lever(text, uuid, text), cloud_ecran_vitrine_feries(text, integer, int, int),
    cloud_ecran_vitrine_ferie_ajouter(text, date, text, text, text, text), cloud_ecran_vitrine_ferie_retirer(text, date, text),
    cloud_ecran_vitrine_chartes(text), cloud_ecran_vitrine_charte_publier(text, text, text, text, boolean, text), cloud_ecran_vitrine_envois(text, int, int) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_vitrine_instantane(), cloud_vitrine_numero_suivant(),
    cloud_vitrine_envoi_noter(bigint, timestamptz, text, text, int, int, bigint, text, int, int), cloud_vitrine_dernier_applique(),
    cloud_poste_vitrine_etat(text), cloud_poste_vitrine_charte(text, text) TO pharma_cloud_api;
GRANT EXECUTE ON FUNCTION cloud_ecran_vitrine_etat(text), cloud_ecran_vitrine_motifs(text), cloud_ecran_vitrine_regler(text, boolean, boolean, text),
    cloud_ecran_vitrine_seuils(text, integer, integer, text), cloud_ecran_vitrine_officines(text, text, integer, text, text, int, int),
    cloud_ecran_vitrine_exclure(text, uuid, text, text), cloud_ecran_vitrine_lever(text, uuid, text), cloud_ecran_vitrine_feries(text, integer, int, int),
    cloud_ecran_vitrine_ferie_ajouter(text, date, text, text, text, text), cloud_ecran_vitrine_ferie_retirer(text, date, text),
    cloud_ecran_vitrine_chartes(text), cloud_ecran_vitrine_charte_publier(text, text, text, text, boolean, text), cloud_ecran_vitrine_envois(text, int, int) TO pharma_cloud_ecrans;

DO $garde$ BEGIN IF NOT ((coalesce(obj_description(to_regprocedure('cloud_vitrine_instantane()'), 'pg_proc'), '') LIKE '%085%' OR coalesce(obj_description(to_regprocedure('cloud_vitrine_instantane()'), 'pg_proc'), '') LIKE '%087%')) THEN EXECUTE $c$COMMENT ON FUNCTION cloud_vitrine_instantane() IS 'Tracodex Qarib (script 080) : instantané vitrine-v1 en jsonb à liste fermée de colonnes ; numero = 0 (C2 le pose) ; interrupteur coupé : etat fermee sans officine ni garde ; lecture seule.'$c$; END IF; END $garde$;
COMMENT ON FUNCTION cloud_vitrine_evaluer(uuid) IS 'Tracodex Qarib (script 080) : motif de publication d''une officine (ok, resiliee, exclue, sans_accord, charte_ancienne, charte_incoherente, fiche_incomplete, sans_commune, donnees_invalides, silencieuse) et fiche publiée ; interne.';
COMMENT ON FUNCTION cloud_poste_vitrine_etat(text) IS 'Tracodex Qarib (script 080) : état de publication de l''officine du certificat (service ouvert, publiée ou motif, charte exigée, dernier envoi) pour le poste.';
