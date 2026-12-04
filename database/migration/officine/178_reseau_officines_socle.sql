-- =====================================================================
-- 178 -- Réseau d'officines, socle (lot RS1, décisions du titulaire des 2026-11-28 et 2026-11-29)
--   Le partage du stock passe uniquement par le serveur central (pack G « Multi-officines et accès à distance »).
--   * pharmacie : localisation pour la recherche par zone (Q3 : rayon en km, commune, wilaya, avec repli sur l'information
--     disponible) : wilaya_code (référentiel wilaya), commune (texte), latitude et longitude (les deux ou aucune).
--     Données : wilaya_code reprise de la wilaya de l'officine déjà réglée pour les psychotropes (script 118), si elle existe.
--   * reseau_adhesion : une ligne par cercle (groupe du titulaire, réseaux d'entraide, zone), adhésion volontaire, inactive par défaut.
--     Groupe du titulaire : aucune restriction par défaut (quantité exacte, sans plafond, sans réserve, sans limite de recherches) ;
--     le titulaire peut en ajouter. Réseaux d'entraide et zone : « disponible oui/non » seulement (jamais la quantité), plafond de
--     5 boîtes par recherche, réserve protégée (stock minimum du produit, sinon 2 boîtes), 50 recherches par jour, psychotropes et
--     produits sensibles exclus ; tout réglable par le titulaire dans des bornes. Table montante (copiée au serveur central).
--   * droit « reseau.regler » (titulaire) : régler la localisation et le partage du stock.
--   Retour arrière : database/migration/officine/retour/178_reseau_officines_socle_retour.sql.
-- Idempotent et rejouable sur une base plus récente.
-- A exécuter après 177_ventes_attente_reprise_depuis.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

-- ---- 1. Localisation de la pharmacie ----
ALTER TABLE pharmacie ADD COLUMN IF NOT EXISTS wilaya_code text;
ALTER TABLE pharmacie ADD COLUMN IF NOT EXISTS commune text;
-- Garde de rejeu (script 181) : les coordonnées GPS ont été retirées par le script 181 ; rejouer ce script ensuite ne les remet pas
-- (marqueur : commentaire de pharmacie.adresse posé par le 181).
DO $rejeu$ BEGIN
    IF coalesce((SELECT col_description('public.pharmacie'::regclass, a.attnum) FROM pg_attribute a
                 WHERE a.attrelid = 'public.pharmacie'::regclass AND a.attname = 'adresse'), '') LIKE '%script 181%' THEN
        RAISE NOTICE 'pharmacie.latitude et longitude : retirées par le script 181, gardées absentes';
    ELSE
        ALTER TABLE pharmacie ADD COLUMN IF NOT EXISTS latitude numeric(8,6);
        ALTER TABLE pharmacie ADD COLUMN IF NOT EXISTS longitude numeric(9,6);
    END IF;
END $rejeu$;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_pharmacie_wilaya') THEN
        ALTER TABLE pharmacie ADD CONSTRAINT fk_pharmacie_wilaya FOREIGN KEY (wilaya_code) REFERENCES wilaya (code);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_pharmacie_coordonnees')
       AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'pharmacie' AND column_name = 'latitude') THEN
        ALTER TABLE pharmacie ADD CONSTRAINT ck_pharmacie_coordonnees CHECK (
            (latitude IS NULL) = (longitude IS NULL)
            AND (latitude IS NULL OR latitude BETWEEN -90 AND 90)
            AND (longitude IS NULL OR longitude BETWEEN -180 AND 180));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_pharmacie_commune') THEN
        ALTER TABLE pharmacie ADD CONSTRAINT ck_pharmacie_commune CHECK (commune IS NULL OR char_length(commune) BETWEEN 1 AND 80);
    END IF;
END $$;
-- Commentaires : l'ancien texte (coordonnées) n'est posé que si le script 185 n'est pas passé ; ceux de latitude et longitude seulement si ces colonnes existent
DO $rejeu$ BEGIN
    IF coalesce((SELECT col_description('public.pharmacie'::regclass, a.attnum) FROM pg_attribute a
                 WHERE a.attrelid = 'public.pharmacie'::regclass AND a.attname = 'wilaya_code'), '') LIKE '%185%' THEN
        RAISE NOTICE 'commentaires de pharmacie.wilaya_code et commune : définition plus récente (script 185) gardée';
    ELSE
        COMMENT ON COLUMN pharmacie.wilaya_code IS 'Wilaya de la pharmacie (réseau d''officines, script 178) : recherche par zone, repli quand ni coordonnées ni commune.';
        COMMENT ON COLUMN pharmacie.commune IS 'Commune de la pharmacie (texte, script 178) : recherche par zone, repli quand pas de coordonnées.';
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'pharmacie' AND column_name = 'latitude') THEN
        COMMENT ON COLUMN pharmacie.latitude IS 'Latitude de la pharmacie en degrés (script 178) : recherche par rayon en km ; avec longitude, ou les deux vides.';
        COMMENT ON COLUMN pharmacie.longitude IS 'Longitude de la pharmacie en degrés (script 178) : recherche par rayon en km ; avec latitude, ou les deux vides.';
    END IF;
END $rejeu$;

-- Wilaya de l'officine déjà connue (zone des psychotropes, script 118) : reprise une fois, jamais écrasée
UPDATE pharmacie p SET wilaya_code = z.wilaya
FROM zone_psychotrope_wilaya z
WHERE z.officine AND p.wilaya_code IS NULL AND EXISTS (SELECT 1 FROM wilaya w WHERE w.code = z.wilaya);

-- ---- 2. Adhésion aux cercles du réseau ----
CREATE TABLE IF NOT EXISTS reseau_adhesion (
    cercle               text PRIMARY KEY,
    actif                boolean NOT NULL DEFAULT false,
    niveau               text NOT NULL,
    exclure_psychotropes boolean NOT NULL,
    exclure_sensibles    boolean NOT NULL,
    plafond_boites       integer,
    reserve_boites       integer,
    recherches_jour      integer,
    modifie_le           timestamp with time zone NOT NULL DEFAULT now(),
    modifie_par          bigint REFERENCES utilisateur (id),
    officine_id          uuid NOT NULL DEFAULT officine_courante(),
    CONSTRAINT ck_reseau_adhesion_cercle CHECK (cercle IN ('groupe', 'sous_reseaux', 'zone')),
    CONSTRAINT ck_reseau_adhesion_niveau CHECK (niveau IN ('quantite', 'oui_non') AND (cercle = 'groupe' OR niveau = 'oui_non')),
    CONSTRAINT ck_reseau_adhesion_plafond CHECK (plafond_boites IS NULL OR plafond_boites BETWEEN 1 AND 20),
    CONSTRAINT ck_reseau_adhesion_reserve CHECK (reserve_boites IS NULL OR reserve_boites BETWEEN 0 AND 999),
    CONSTRAINT ck_reseau_adhesion_recherches CHECK (recherches_jour IS NULL OR recherches_jour BETWEEN 1 AND 500),
    -- Hors groupe du titulaire, les contrôles contre l'espionnage du stock restent toujours en place (décisions P1 et P4)
    CONSTRAINT ck_reseau_adhesion_hors_groupe CHECK (cercle = 'groupe' OR (plafond_boites IS NOT NULL AND recherches_jour IS NOT NULL))
);
COMMENT ON TABLE reseau_adhesion IS 'Réseau d''officines (script 178) : adhésion volontaire à chaque cercle et restrictions du partage du stock, réglées par le titulaire ; copiée au serveur central.';
COMMENT ON COLUMN reseau_adhesion.niveau IS 'quantite : quantité exacte (groupe du titulaire seulement) ; oui_non : « disponible oui/non » pour la quantité demandée.';
COMMENT ON COLUMN reseau_adhesion.plafond_boites IS 'Quantité demandable au plus par recherche (1 à 20) ; vide : sans plafond (groupe du titulaire seulement).';
COMMENT ON COLUMN reseau_adhesion.reserve_boites IS 'Boîtes jamais annoncées (gardées pour les patients de l''officine) ; vide : stock minimum du produit, sinon 2 ; 0 : aucune réserve.';
COMMENT ON COLUMN reseau_adhesion.recherches_jour IS 'Recherches au plus par jour et par officine qui cherche (1 à 500) ; vide : sans limite (groupe du titulaire seulement).';

-- Copiée au serveur central (miroir) : le central applique ces règles avant de répondre à une autre officine. Déclencheurs posés
-- avant les lignes de départ, pour qu'elles partent aussi au central.
INSERT INTO sync_table (nom_table, sens, colonnes_exclues, colonnes_patient, porteur, motif) VALUES
    ('reseau_adhesion', 'montante', '{}', '{}', false, 'Adhésion au réseau d''officines et restrictions du partage du stock, script 178')
ON CONFLICT (nom_table) DO NOTHING;
-- Clé de la table : le cercle (et non « id », valeur par défaut de sync_table)
UPDATE sync_table SET cle_colonnes = '{cercle}' WHERE nom_table = 'reseau_adhesion' AND cle_colonnes IS DISTINCT FROM '{cercle}';
DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;

INSERT INTO reseau_adhesion (cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour) VALUES
    ('groupe', false, 'quantite', false, false, NULL, 0, NULL),
    ('sous_reseaux', false, 'oui_non', true, true, 5, NULL, 50),
    ('zone', false, 'oui_non', true, true, 5, NULL, 50)
ON CONFLICT (cercle) DO NOTHING;

-- ---- 3. Droit « reseau.regler » ----
-- Posé à la première exécution seulement : une réexécution n'annule jamais un choix fait ensuite par le titulaire.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM permission WHERE code = 'reseau.regler') THEN
        INSERT INTO permission (code, module, libelle, sensible)
        VALUES ('reseau.regler', 'Administration', 'Régler la localisation de la pharmacie et le partage du stock avec le réseau d''officines', true)
        ON CONFLICT DO NOTHING;
        -- Les droits du titulaire sont protégés par un déclencheur : levé le temps de cette transaction
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'reseau.regler' FROM role r WHERE r.code = 'titulaire'
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
END $$;
