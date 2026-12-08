-- =====================================================================
-- Retour du 107 -- droit « voit les prix d'achat et marges » par compte éditeur. Les fonctions d'origine (scripts 102 à 104) reprennent leur nom
-- et leurs droits ; les fonctions qui masquaient et celles du droit sont supprimées ; la colonne compte_distant.voit_prix_achat est supprimée
-- (DONNÉES PERDUES : le réglage de chaque compte ; tous les éditeurs revoient les prix). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DO $retour$
DECLARE f record;
BEGIN
    FOR f IN SELECT * FROM (VALUES
            ('articles', 'cloud_ecran_materiel_articles', 'text, text, text, bigint, text, int, int'),
            ('formules', 'cloud_ecran_materiel_formules', 'text, text, int, int'),
            ('commandes', 'cloud_ecran_matcommande_liste', 'text, text, text, text, int, int'),
            ('commande_fiche', 'cloud_ecran_matcommande_fiche', 'text, bigint'),
            ('commande_lignes', 'cloud_ecran_matcommande_lignes', 'text, bigint'),
            ('article_enregistrer', 'cloud_ecran_materiel_article_enregistrer', 'text, bigint, text, text, text, bigint, numeric, text, numeric, integer, date, boolean, text'),
            ('commande_ligne', 'cloud_ecran_matcommande_ligne', 'text, bigint, bigint, integer, text, numeric, text')) t(court, nom, sig) LOOP
        IF to_regprocedure(format('cloud_materiel_brut_%s(%s)', f.court, f.sig)) IS NOT NULL THEN
            EXECUTE format('DROP FUNCTION IF EXISTS %s(%s)', f.nom, f.sig);
            EXECUTE format('ALTER FUNCTION cloud_materiel_brut_%s(%s) RENAME TO %s', f.court, f.sig, f.nom);
            EXECUTE format('REVOKE ALL ON FUNCTION %s(%s) FROM PUBLIC', f.nom, f.sig);
            EXECUTE format('GRANT EXECUTE ON FUNCTION %s(%s) TO pharma_cloud_ecrans', f.nom, f.sig);
        END IF;
    END LOOP;
END $retour$;
DROP FUNCTION IF EXISTS cloud_ecran_prixachat_regler(text, uuid, boolean, text);
DROP FUNCTION IF EXISTS cloud_ecran_prixachat_lire(text, uuid);
DROP FUNCTION IF EXISTS cloud_ecran_prixachat_voit(text);
DROP FUNCTION IF EXISTS cloud_materiel_voit_prix(uuid);
ALTER TABLE compte_distant DROP COLUMN IF EXISTS voit_prix_achat;
