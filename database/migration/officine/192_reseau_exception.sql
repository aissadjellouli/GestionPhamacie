-- =====================================================================
-- 192 -- Réseau d'officines : réglage réseau par réseau, en EXCEPTION (décision du titulaire du 2026-11-29, « go réseaux sur poste »)
--   Le réglage par catégorie (table reseau_adhesion, script 178 : groupe du titulaire, réseaux d'entraide, réseaux par défaut) reste la
--   valeur par défaut. Chaque réseau d'entraide ou par défaut peut recevoir UNE exception : on ne règle que ce qui diffère de la catégorie
--   (une valeur vide = « comme la catégorie »), et l'on revient au réglage de la catégorie en supprimant la ligne.
--   * reseau_exception : une ligne par réseau, clé « defaut:<niveau> » (national, region, wilaya, daira, commune) ou « entraide:<uuid> »
--     (même clé que la recherche du script central 062). Colonnes réglables : actif, exclure_psychotropes, exclure_sensibles,
--     plafond_boites (1 à 20), reserve_boites (0 à 999), recherches_jour (1 à 500) ; au moins une valeur réglée. La réponse reste
--     « disponible oui/non » (la quantité exacte est réservée au groupe du titulaire) : aucune colonne de niveau.
--   * Table montante (copiée au serveur central, miroir réécrit par le générateur du script 002), comme reseau_adhesion : le central
--     applique l'exception du réseau concerné avant de répondre à une autre officine (script central 066).
--   * Les contrôles contre l'espionnage du stock restent en place : une exception ne peut pas lever le plafond ni la limite de recherches
--     (valeurs vides = celles de la catégorie, jamais « sans limite »).
--   Retour arrière : database/migration/officine/retour/192_reseau_exception_retour.sql.
-- Idempotent et rejouable sur une base plus récente.
-- A exécuter après 190_rapport_reprise.sql (le numéro 191 est réservé à un autre lot).
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.reseau_adhesion') IS NULL THEN
        RAISE EXCEPTION 'Script 178 absent : le passer avant 192. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Exceptions par réseau ----
CREATE TABLE IF NOT EXISTS reseau_exception (
    reseau               text PRIMARY KEY,
    actif                boolean,
    exclure_psychotropes boolean,
    exclure_sensibles    boolean,
    plafond_boites       integer,
    reserve_boites       integer,
    recherches_jour      integer,
    modifie_le           timestamp with time zone NOT NULL DEFAULT now(),
    modifie_par          bigint REFERENCES utilisateur (id),
    officine_id          uuid NOT NULL DEFAULT officine_courante(),
    CONSTRAINT ck_reseau_exception_reseau CHECK (reseau ~ '^(entraide:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|defaut:(national|region|wilaya|daira|commune))$'),
    CONSTRAINT ck_reseau_exception_plafond CHECK (plafond_boites IS NULL OR plafond_boites BETWEEN 1 AND 20),
    CONSTRAINT ck_reseau_exception_reserve CHECK (reserve_boites IS NULL OR reserve_boites BETWEEN 0 AND 999),
    CONSTRAINT ck_reseau_exception_recherches CHECK (recherches_jour IS NULL OR recherches_jour BETWEEN 1 AND 500),
    CONSTRAINT ck_reseau_exception_non_vide CHECK (num_nonnulls(actif, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour) > 0)
);
COMMENT ON TABLE reseau_exception IS 'Réseau d''officines (script 192) : exception de réglage d''UN réseau (« defaut:<niveau> » ou « entraide:<uuid> ») au réglage de sa catégorie (reseau_adhesion) ; valeur vide = comme la catégorie ; copiée au serveur central.';
COMMENT ON COLUMN reseau_exception.reseau IS 'Clé du réseau : defaut:national|region|wilaya|daira|commune, ou entraide:<identifiant du réseau d''entraide> (même clé que la recherche du central).';
COMMENT ON COLUMN reseau_exception.plafond_boites IS 'Quantité demandable au plus par recherche dans ce réseau (1 à 20) ; vide : celle de la catégorie.';
COMMENT ON COLUMN reseau_exception.reserve_boites IS 'Boîtes jamais annoncées dans ce réseau (0 à 999) ; vide : celle de la catégorie.';
COMMENT ON COLUMN reseau_exception.recherches_jour IS 'Recherches au plus par jour et par officine qui cherche dans ce réseau (1 à 500) ; vide : celle de la catégorie.';

-- ---- 2. Synchronisation : table montante, clé « reseau » (et non « id », valeur par défaut de sync_table) ----
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('reseau_exception', 'montante', '{}', '{}', false, 'Exception de réglage d''un réseau d''officines au réglage de sa catégorie, script 192')
ON CONFLICT (nom_table) DO NOTHING;
UPDATE sync_table SET cle_colonnes = '{reseau}' WHERE nom_table = 'reseau_exception' AND cle_colonnes IS DISTINCT FROM '{reseau}';
DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
