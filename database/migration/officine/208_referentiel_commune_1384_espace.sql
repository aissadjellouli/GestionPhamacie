-- =====================================================================
-- 208 -- Référentiel des communes : espace en tête du nom arabe de la commune 1384 (Ain Beida Harriche, wilaya 43) retiré
--   (« go commune 1384 » du titulaire du 2026-12-01 ; défaut relevé par le lot C1 de Tracodex Qarib).
--   * nom_ar « ␠عين البيضاء أحريش » devient « عين البيضاء أحريش ». Seule ligne concernée (communes, daïras et wilayas vérifiées sur
--     pharmacie_dev, pharmacie_test et pharmacie_cloud_dev le 2026-12-01). Mise à jour écrite pour toute commune dont le nom (fr ou ar)
--     a des espaces en tête ou en fin : sans effet sur les autres aujourd'hui, et sûre si le défaut existe aussi ailleurs.
--   * Même correction au central (script central 081) : l'empreinte de la commune (referentiel_empreintes, script 183) redevient égale
--     des deux côtés quand les deux scripts sont passés ; entre les deux, la commune apparaît en écart au central (aucun effet métier).
--   * Table « commune » jamais synchronisée (sync_table : jamais) ; aucun déclencheur.
--   Retour : retour/208_referentiel_commune_1384_espace_retour.sql. Prérequis : 180. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.commune') IS NULL THEN
        RAISE EXCEPTION 'Table commune absente (script 180) : rien n''a été modifié.';
    END IF;
END $prerequis$;

UPDATE commune SET nom = btrim(nom), nom_ar = btrim(nom_ar)
WHERE nom <> btrim(nom) OR nom_ar <> btrim(nom_ar);
