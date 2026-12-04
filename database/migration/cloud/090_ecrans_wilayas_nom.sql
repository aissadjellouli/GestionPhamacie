-- =====================================================================
-- 090 — Référentiel des wilayas pour les écrans du central (2026-12-04, « go wilaya central » du titulaire)
--
-- Décision du titulaire (2026-12-04) : partout où le logiciel montre une wilaya, son NOM accompagne son code (« 16 · Alger »).
-- Les écrans du central (Entraide, Dossiers du réseau, Votes, Tracodex Qarib › Officines) recevaient le code seul de leurs fonctions.
-- Plutôt que de changer la forme de ces fonctions, une seule lecture du référentiel, faite une fois par l'écran :
--   cloud_ecran_wilayas(jeton) → (wilaya_code, wilaya_nom) de ref_wilaya (noms de colonnes : « code » et « nom » sont interdits aux écrans, test 031), triés par code, pour toute session d'écran OUVERTE (éditeur ou titulaire).
-- Donnée publique (Journal officiel) : aucune journalisation, aucun filtre par officine.
--
-- Idempotent (CREATE OR REPLACE). Aucune donnée modifiée. Retour arrière : database/migration/cloud/retour/090_ecrans_wilayas_nom_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

CREATE OR REPLACE FUNCTION cloud_ecran_wilayas(p_empreinte_jeton text) RETURNS TABLE (wilaya_code text, wilaya_nom text)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
BEGIN
    PERFORM cloud_ecran_session_ouverte(p_empreinte_jeton);   -- session absente, échue ou incomplète : refus (28000)
    RETURN QUERY SELECT w.code, w.nom FROM ref_wilaya w ORDER BY w.code;
END $$;

COMMENT ON FUNCTION cloud_ecran_wilayas(text) IS
    'Script 090 : code et nom des wilayas (ref_wilaya) pour afficher « 16 · Alger » dans les écrans du central ; session d''écran ouverte exigée.';

REVOKE ALL ON FUNCTION cloud_ecran_wilayas(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_wilayas(text) TO pharma_cloud_ecrans;
