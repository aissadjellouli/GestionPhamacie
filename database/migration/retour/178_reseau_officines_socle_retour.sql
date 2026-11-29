-- =====================================================================
-- Retour arrière du script 178 (réseau d'officines, socle)
--   Retire la table reseau_adhesion (et son classement de synchronisation), le droit « reseau.regler » et les colonnes de localisation
--   de pharmacie (wilaya_code, commune, latitude, longitude). Le partage du stock s'arrête : à lancer avec une version de l'API d'avant
--   178. Les lignes déjà copiées au serveur central y restent (miroir) : les retirer par un script central si besoin.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DROP TABLE IF EXISTS reseau_adhesion;
DELETE FROM sync_table WHERE nom_table = 'reseau_adhesion';

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM permission WHERE code = 'reseau.regler') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM role_permission WHERE permission_code = 'reseau.regler';
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM permission WHERE code = 'reseau.regler';
    END IF;
END $$;

ALTER TABLE pharmacie DROP CONSTRAINT IF EXISTS fk_pharmacie_wilaya;
ALTER TABLE pharmacie DROP CONSTRAINT IF EXISTS ck_pharmacie_coordonnees;
ALTER TABLE pharmacie DROP CONSTRAINT IF EXISTS ck_pharmacie_commune;
ALTER TABLE pharmacie DROP COLUMN IF EXISTS longitude;
ALTER TABLE pharmacie DROP COLUMN IF EXISTS latitude;
ALTER TABLE pharmacie DROP COLUMN IF EXISTS commune;
ALTER TABLE pharmacie DROP COLUMN IF EXISTS wilaya_code;
