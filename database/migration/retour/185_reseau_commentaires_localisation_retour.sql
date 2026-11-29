-- =====================================================================
-- Retour arrière du script 185 (commentaires de la localisation de la pharmacie)
--   Remet les commentaires posés par le script 178 (qui parlaient de coordonnées), seulement s'ils sont encore ceux du 185. Aucune
--   donnée ni structure ne change. Rejouable sans erreur. A lancer seul, hors de la suite numérotée : ce dossier n'est jamais lu par les
--   outils de mise à jour. Attention : tant que le 185 reste dans la suite, la garde du 178 gardera les commentaires du 185 au rejeu.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $retour$ BEGIN
    IF coalesce((SELECT col_description('public.pharmacie'::regclass, a.attnum) FROM pg_attribute a
                 WHERE a.attrelid = 'public.pharmacie'::regclass AND a.attname = 'wilaya_code'), '') LIKE '%script%185%' THEN
        COMMENT ON COLUMN pharmacie.wilaya_code IS 'Wilaya de la pharmacie (réseau d''officines, script 178) : recherche par zone, repli quand ni coordonnées ni commune.';
    END IF;
    IF coalesce((SELECT col_description('public.pharmacie'::regclass, a.attnum) FROM pg_attribute a
                 WHERE a.attrelid = 'public.pharmacie'::regclass AND a.attname = 'commune'), '') LIKE '%script%185%' THEN
        COMMENT ON COLUMN pharmacie.commune IS 'Commune de la pharmacie (texte, script 178) : recherche par zone, repli quand pas de coordonnées.';
    END IF;
END $retour$;
