-- =====================================================================
-- 202 -- Recherche ailleurs malgré un équivalent en stock (« go alerte équivalent avec recommandations » du titulaire, 2026-12-01)
--   À la caisse, « Disponible ailleurs » sur un produit en rupture dont un équivalent (même DCI, dosage et forme) est en stock vendable
--   dans la pharmacie : le vendeur donne une raison, journalisée ; le titulaire est alerté (contrôle interne) ; seuls les ayants droit
--   poursuivent, les autres avec le code d'un responsable.
--   * motif_reglable : nouvelle liste « reseau_malgre_equivalent » admise par ck_motif_reglable_liste (garde : jamais recréée si la valeur
--     y est déjà) et ses cinq motifs de départ (« Autre (préciser) » indispensable, texte obligatoire) ;
--   * droit « caisse.chercher_malgre_equivalent » (« Chercher ailleurs malgré un équivalent en stock », sensible), attribué au titulaire et
--     au pharmacien assistant à la première exécution seulement (une réexécution n'annule jamais un choix fait ensuite par le titulaire) ;
--   * alerte_surveillance : type « ailleurs_malgre_equivalent » admis par ck_alerte_surveillance_type (garde, valeurs plus récentes gardées).
--   Aucune table ni colonne ajoutée : les raisons sont dans journal_audit (action « reseau_malgre_equivalent »).
--   Retour arrière : database/migration/officine/retour/202_ailleurs_malgre_equivalent_retour.sql.
-- Idempotent et rejouable sur une base plus récente. A exécuter après 201_cles_idempotence_dette_attente.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

-- ---- 1. Liste de motifs « reseau_malgre_equivalent » ----------------------------------------------------------------------------
DO $garde$
DECLARE
    c        text;
    def      text;
    valeurs  text[];
BEGIN
    SELECT conname, pg_get_constraintdef(oid) INTO c, def FROM pg_constraint
    WHERE conrelid = 'motif_reglable'::regclass AND contype = 'c' AND conname = 'ck_motif_reglable_liste';
    -- La contrainte s'écrit '{a,b}'::text[] depuis le script 100 (ARRAY['a'::text, …] avant) : valeurs lues dans les deux écritures
    IF def ~ '[''{,]reseau_malgre_equivalent[''},]' THEN
        RETURN;
    END IF;
    SELECT array_agg(DISTINCT v ORDER BY v) INTO valeurs FROM (
        SELECT (regexp_matches(COALESCE(def, ''), '[''{,]([a-z0-9_]+)(?=[''},])', 'g'))[1] AS v
        UNION SELECT liste FROM motif_reglable
        UNION SELECT 'reseau_malgre_equivalent'
    ) x;
    IF c IS NOT NULL THEN
        EXECUTE format('ALTER TABLE motif_reglable DROP CONSTRAINT %I', c);
    END IF;
    EXECUTE format('ALTER TABLE motif_reglable ADD CONSTRAINT ck_motif_reglable_liste CHECK (liste = ANY (%L::text[]))', valeurs);
END $garde$;

INSERT INTO motif_reglable (liste, code, libelle, systeme, ordre) VALUES
    ('reseau_malgre_equivalent', 'patient_refuse',              'Le patient refuse l''équivalent',            false, 10),
    ('reseau_malgre_equivalent', 'ordonnance_non_substituable', 'Ordonnance non substituable',                false, 20),
    ('reseau_malgre_equivalent', 'quantite_insuffisante',       'Quantité en stock insuffisante',             false, 30),
    ('reseau_malgre_equivalent', 'peremption_proche',           'Équivalent trop proche de la péremption',    false, 40),
    ('reseau_malgre_equivalent', 'autre',                       'Autre (préciser)',                           true,  999)
ON CONFLICT (liste, code) DO NOTHING;

-- ---- 2. Droit « caisse.chercher_malgre_equivalent » ---------------------------------------------------------------------------------
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM permission WHERE code = 'caisse.chercher_malgre_equivalent') THEN
        INSERT INTO permission (code, module, libelle, sensible)
        VALUES ('caisse.chercher_malgre_equivalent', 'Caisse', 'Chercher ailleurs malgré un équivalent en stock', true)
        ON CONFLICT DO NOTHING;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM role_permission WHERE permission_code = 'caisse.chercher_malgre_equivalent') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'caisse.chercher_malgre_equivalent' FROM role r WHERE r.code IN ('titulaire', 'assistant')
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
END $$;

-- ---- 3. Anomalie du contrôle interne « ailleurs_malgre_equivalent » -----------------------------------------------------------------
-- Écriture ARRAY['…'::text, …] gardée : les gardes des scripts antérieurs (168…) y cherchent leur valeur entre apostrophes
DO $garde$
DECLARE
    def      text;
    valeurs  text;
BEGIN
    SELECT pg_get_constraintdef(oid) INTO def FROM pg_constraint
    WHERE conrelid = 'alerte_surveillance'::regclass AND conname = 'ck_alerte_surveillance_type';
    IF def LIKE '%''ailleurs_malgre_equivalent''%' THEN
        RETURN;
    END IF;
    -- Ordre des valeurs de la contrainte gardé, la nouvelle à la fin ; type déjà présent en base gardé
    SELECT string_agg(quote_literal(v) || '::text', ', ' ORDER BY o) INTO valeurs FROM (
        SELECT v, min(o) AS o FROM (
            SELECT t.m[1] AS v, t.n AS o FROM regexp_matches(COALESCE(def, ''), '[''{,]([a-z0-9_]+)(?=[''},])', 'g') WITH ORDINALITY AS t(m, n)
            UNION ALL SELECT DISTINCT type, 100000 FROM alerte_surveillance
            UNION ALL SELECT 'ailleurs_malgre_equivalent', 200000
        ) x GROUP BY v
    ) y;
    ALTER TABLE alerte_surveillance DROP CONSTRAINT IF EXISTS ck_alerte_surveillance_type;
    EXECUTE format('ALTER TABLE alerte_surveillance ADD CONSTRAINT ck_alerte_surveillance_type CHECK (type = ANY (ARRAY[%s]))', valeurs);
END $garde$;
