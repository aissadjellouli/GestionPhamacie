-- =====================================================================
-- Retour arrière du script 202 (recherche ailleurs malgré un équivalent en stock)
--   * Anomalies du contrôle interne de type « ailleurs_malgre_equivalent » SUPPRIMÉES (la contrainte ne peut pas revenir sans cela) ;
--     ck_alerte_surveillance_type revient sans cette valeur (les autres valeurs, plus récentes comprises, sont gardées).
--   * Motifs de la liste « reseau_malgre_equivalent » supprimés et liste retirée de ck_motif_reglable_liste.
--   * Droit « caisse.chercher_malgre_equivalent » retiré des rôles ; le droit lui-même est supprimé seulement si le journal d'audit ne le
--     cite pas (journal non modifiable : sinon il reste, attribué à aucun rôle). Les raisons journalisées restent au journal.
--   À lancer avec une version de l'API d'avant 202. Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est
--   jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $retour$
DECLARE
    def      text;
    valeurs  text;
BEGIN
    SELECT pg_get_constraintdef(oid) INTO def FROM pg_constraint
    WHERE conrelid = 'alerte_surveillance'::regclass AND conname = 'ck_alerte_surveillance_type';
    IF def LIKE '%''ailleurs_malgre_equivalent''%' THEN
        DELETE FROM alerte_surveillance WHERE type = 'ailleurs_malgre_equivalent';
        -- Même écriture ARRAY['…'::text, …] (gardes des scripts antérieurs), même ordre
        SELECT string_agg(quote_literal(t.m[1]) || '::text', ', ' ORDER BY t.n) INTO valeurs
        FROM regexp_matches(def, '[''{,]([a-z0-9_]+)(?=[''},])', 'g') WITH ORDINALITY AS t(m, n) WHERE t.m[1] <> 'ailleurs_malgre_equivalent';
        ALTER TABLE alerte_surveillance DROP CONSTRAINT ck_alerte_surveillance_type;
        EXECUTE format('ALTER TABLE alerte_surveillance ADD CONSTRAINT ck_alerte_surveillance_type CHECK (type = ANY (ARRAY[%s]))', valeurs);
    END IF;
END $retour$;

DO $retour$
DECLARE
    def      text;
    valeurs  text[];
BEGIN
    SELECT pg_get_constraintdef(oid) INTO def FROM pg_constraint
    WHERE conrelid = 'motif_reglable'::regclass AND contype = 'c' AND conname = 'ck_motif_reglable_liste';
    DELETE FROM motif_reglable WHERE liste = 'reseau_malgre_equivalent';
    IF def ~ '[''{,]reseau_malgre_equivalent[''},]' THEN
        SELECT array_agg(DISTINCT t.m[1] ORDER BY t.m[1]) INTO valeurs
        FROM regexp_matches(def, '[''{,]([a-z0-9_]+)(?=[''},])', 'g') AS t(m) WHERE t.m[1] <> 'reseau_malgre_equivalent';
        ALTER TABLE motif_reglable DROP CONSTRAINT ck_motif_reglable_liste;
        EXECUTE format('ALTER TABLE motif_reglable ADD CONSTRAINT ck_motif_reglable_liste CHECK (liste = ANY (%L::text[]))', valeurs);
    END IF;
END $retour$;

DO $retour$
BEGIN
    IF EXISTS (SELECT 1 FROM permission WHERE code = 'caisse.chercher_malgre_equivalent') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM role_permission WHERE permission_code = 'caisse.chercher_malgre_equivalent';
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
        IF NOT EXISTS (SELECT 1 FROM journal_audit WHERE permission_code = 'caisse.chercher_malgre_equivalent') THEN
            DELETE FROM permission WHERE code = 'caisse.chercher_malgre_equivalent';
        END IF;
    END IF;
END $retour$;
