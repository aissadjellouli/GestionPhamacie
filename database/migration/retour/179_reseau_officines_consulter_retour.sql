-- =====================================================================
-- Retour arrière du script 179 (réseau d'officines : droit « reseau.consulter »)
--   Retire le droit et ses attributions. À lancer avec une version de l'API d'avant 179.
--   Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les outils de mise à jour.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM permission WHERE code = 'reseau.consulter') THEN
        ALTER TABLE role_permission DISABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM role_permission WHERE permission_code = 'reseau.consulter';
        ALTER TABLE role_permission ENABLE TRIGGER trg_proteger_role_systeme;
        DELETE FROM permission WHERE code = 'reseau.consulter';
    END IF;
END $$;
