-- =====================================================================
-- 179 -- Réseau d'officines, stock du groupe (lot RS2, décisions du titulaire des 2026-11-28 et 2026-11-29)
--   * droit « reseau.consulter » (titulaire) : chercher un produit dans le stock des autres officines du réseau (groupe du titulaire
--     pour ce lot) et voir qui a consulté le stock de l'officine. La recherche passe par le serveur central (script central 046).
--   Données : aucune autre. Retour arrière : database/migration/officine/retour/179_reseau_officines_consulter_retour.sql.
-- Idempotent et rejouable sur une base plus récente.
-- A exécuter après 178_reseau_officines_socle.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

-- Posé à la première exécution seulement : une réexécution n'annule jamais un choix fait ensuite par le titulaire.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM permission WHERE code = 'reseau.consulter') THEN
        INSERT INTO permission (code, module, libelle, sensible)
        VALUES ('reseau.consulter', 'Stock', 'Chercher un produit dans le stock des autres officines du réseau et voir qui a consulté le stock', false)
        ON CONFLICT DO NOTHING;
        -- Les droits du titulaire sont protégés par un déclencheur : levé le temps de cette transaction
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        INSERT INTO role_permission (role_id, permission_code)
        SELECT r.id, 'reseau.consulter' FROM role r WHERE r.code = 'titulaire'
        ON CONFLICT DO NOTHING;
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
    END IF;
END $$;
