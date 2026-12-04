-- =====================================================================
-- 200 -- Adresse de la pharmacie : une seule règle, aussi en base (revue de code du 2026-11-30, n° 106 ; règle validée par le titulaire
--   le 2026-11-30, déjà appliquée par le poste et l'API : RegleAdressePharmacie)
--   Espaces retirés en début et en fin, espaces et retours à la ligne répétés réduits à un seul espace, 1 à 1 000 caractères ; vide :
--   aucune adresse (NULL).
--   * Adresses existantes mises en forme une seule fois, avant la contrainte : seulement celles qui ne respectent pas déjà la règle
--     (nombre affiché) ; une adresse de plus de 1 000 caractères n'est JAMAIS tronquée : le script s'arrête et la signale.
--   * Contrainte ck_pharmacie_adresse sur pharmacie.adresse.
--   Retour arrière : database/migration/officine/retour/200_pharmacie_adresse_regle_unique_retour.sql (retire la contrainte ; les adresses mises en
--   forme le restent).
-- Idempotent et rejouable sur une base plus récente. A exécuter après 199_referentiel_commune_position_centrale.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

DO $adresse$
DECLARE
    n integer;
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_pharmacie_adresse' AND conrelid = 'pharmacie'::regclass) THEN
        RETURN;
    END IF;
    IF EXISTS (SELECT 1 FROM pharmacie WHERE char_length(btrim(regexp_replace(adresse, '\s+', ' ', 'g'))) > 1000) THEN
        RAISE EXCEPTION '200 : adresse de la pharmacie de plus de 1 000 caractères : à raccourcir dans « Langue et pharmacie » avant ce script (jamais tronquée)';
    END IF;
    UPDATE pharmacie SET adresse = NULLIF(btrim(regexp_replace(adresse, '\s+', ' ', 'g')), '')
    WHERE adresse IS DISTINCT FROM NULLIF(btrim(regexp_replace(adresse, '\s+', ' ', 'g')), '');
    GET DIAGNOSTICS n = ROW_COUNT;
    RAISE NOTICE '200 : % adresse(s) de pharmacie mise(s) en forme (espaces)', n;
    ALTER TABLE pharmacie ADD CONSTRAINT ck_pharmacie_adresse CHECK (
        adresse IS NULL OR (char_length(adresse) BETWEEN 1 AND 1000 AND adresse = btrim(regexp_replace(adresse, '\s+', ' ', 'g'))));
END $adresse$;
COMMENT ON COLUMN pharmacie.adresse IS 'Adresse de la pharmacie (rue, numéro, quartier), imprimée sur les factures ; saisie aussi dans Réseau d''officines (script 181), avec wilaya, daïra et commune du référentiel. Règle unique (script 200) : espaces retirés en début et fin, espaces répétés réduits à un seul, 1 à 1 000 caractères, vide = NULL.';
