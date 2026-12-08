-- =====================================================================
-- Retour arrière du script central 104 (service matériel : référentiel des marques et des modèles)
--   Ramène la base à l'état qu'elle avait AVANT le script 104. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord) ; ce dossier n'est jamais lu par les outils de mise à jour ni par 00_creer_base_centrale.ps1.
--   Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : le référentiel des marques et modèles (liste de départ et ajouts de l'éditeur) et le lien des articles vers leur modèle.
--   Les articles gardent leur marque et leur modèle en texte. La fonction d'enregistrement d'un article redevient celle du 102 (copiée ci-dessous).
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_matref_marques(text);
DROP FUNCTION IF EXISTS cloud_ecran_matref_modeles(text, text);

DO $retour$
BEGIN
    IF to_regclass('public.materiel_article') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS tg_materiel_article_modele ON materiel_article;
        ALTER TABLE materiel_article DROP COLUMN IF EXISTS modele_id;
    END IF;
END $retour$;
DROP FUNCTION IF EXISTS cloud_materiel_article_modele();
DROP TABLE IF EXISTS materiel_modele;
DROP TABLE IF EXISTS materiel_marque;

-- Fonction d'enregistrement d'un article telle que le 102 l'a écrite (seulement si le catalogue du 102 est encore là)
DO $fonction$
BEGIN
    IF to_regclass('public.materiel_article') IS NULL THEN RETURN; END IF;
    EXECUTE $corps$
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_article_enregistrer(p_empreinte_jeton text, p_article bigint, p_type text, p_marque text, p_modele text,
    p_fournisseur bigint, p_prix_achat numeric, p_marge_type text, p_marge_valeur numeric, p_garantie_mois integer, p_essaye_le date, p_actif boolean,
    p_empreinte_code text)
RETURNS TABLE (statut text, article bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; r text; v_id bigint := p_article; v_marque text := cloud_materiel_texte(p_marque); v_modele text := cloud_materiel_texte(p_modele);
        v_ancien materiel_article;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM pg_advisory_xact_lock(hashtextextended('materiel_article', 0));
    SELECT * INTO v_ancien FROM materiel_article a WHERE a.id = p_article;
    r := CASE WHEN p_article IS NOT NULL AND v_ancien.id IS NULL THEN 'inconnu'
              WHEN p_type IS NULL OR p_type NOT IN ('ordinateur', 'imprimante_ticket', 'imprimante_etiquettes', 'scanner_douchette', 'tiroir_caisse',
                                                    'afficheur_client', 'onduleur', 'monnayeur', 'lecteur_carte') THEN 'type'
              WHEN v_marque IS NULL OR length(v_marque) > 60 OR v_marque ~ '[<>[:cntrl:]]' THEN 'marque'
              WHEN v_modele IS NULL OR length(v_modele) > 80 OR v_modele ~ '[<>[:cntrl:]]' THEN 'modele'
              WHEN p_fournisseur IS NULL OR NOT EXISTS (SELECT 1 FROM materiel_fournisseur f WHERE f.id = p_fournisseur) THEN 'fournisseur'
              WHEN p_fournisseur IS DISTINCT FROM v_ancien.fournisseur_id
                   AND EXISTS (SELECT 1 FROM materiel_fournisseur f WHERE f.id = p_fournisseur AND f.statut = 'arrete') THEN 'fournisseur'
              WHEN p_prix_achat IS NULL OR p_prix_achat < 0 OR p_prix_achat > 9999999999.99 OR p_prix_achat <> round(p_prix_achat, 2) THEN 'prix'
              WHEN p_marge_type IS NULL OR p_marge_type NOT IN ('montant', 'pourcentage') OR p_marge_valeur IS NULL OR p_marge_valeur < 0
                   OR p_marge_valeur > 9999999999.99 OR p_marge_valeur <> round(p_marge_valeur, 2)
                   OR (p_marge_type = 'pourcentage' AND p_marge_valeur > 1000) THEN 'marge'
              WHEN p_garantie_mois IS NULL OR p_garantie_mois NOT BETWEEN 0 AND 120 THEN 'garantie'
              WHEN p_essaye_le IS NOT NULL AND p_essaye_le > (now() AT TIME ZONE 'Africa/Algiers')::date THEN 'essai'
              WHEN EXISTS (SELECT 1 FROM materiel_article a WHERE a.fournisseur_id = p_fournisseur AND a.type_materiel = p_type
                           AND lower(a.marque) = lower(v_marque) AND lower(a.modele) = lower(v_modele) AND a.id IS DISTINCT FROM p_article) THEN 'existe' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_article', 'refus', 'enregistrer:' || r);
        RETURN QUERY SELECT r, NULL::bigint; RETURN;
    END IF;
    IF p_article IS NULL THEN
        INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois, essaye_le, actif, cree_par)
        VALUES (p_type, v_marque, v_modele, p_fournisseur, p_prix_achat, p_marge_type, p_marge_valeur, p_garantie_mois, p_essaye_le, coalesce(p_actif, true), v.compte_id)
        RETURNING materiel_article.id INTO v_id;
    ELSE
        UPDATE materiel_article a SET type_materiel = p_type, marque = v_marque, modele = v_modele, fournisseur_id = p_fournisseur, prix_achat = p_prix_achat,
            marge_type = p_marge_type, marge_valeur = p_marge_valeur, garantie_mois = p_garantie_mois, essaye_le = p_essaye_le,
            actif = coalesce(p_actif, true), modifie_le = now(), modifie_par = v.compte_id
        WHERE a.id = p_article;
    END IF;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_article', 'ok', CASE WHEN p_article IS NULL THEN 'cree:' ELSE 'modifie:' END || v_id);
    -- Journal de sécurité : jamais un prix ni une marge, seulement le fait qu'ils ont changé
    PERFORM cloud_journaliser(NULL, NULL, CASE WHEN p_article IS NULL THEN 'materiel_article_cree' ELSE 'materiel_article_modifie' END,
        format('article du catalogue de matériel n° %s (%s)%s', v_id, p_type,
               CASE WHEN p_article IS NOT NULL AND (v_ancien.prix_achat, v_ancien.marge_type, v_ancien.marge_valeur) IS DISTINCT FROM (p_prix_achat, p_marge_type, p_marge_valeur)
                    THEN ' : prix d''achat ou marge modifié' ELSE '' END));
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$
    $corps$;
    EXECUTE $c$COMMENT ON FUNCTION cloud_ecran_materiel_article_enregistrer(text, bigint, text, text, text, bigint, numeric, text, numeric, integer, date, boolean, text) IS
    'Service matériel (script 102) : création ou modification d''un article du catalogue ; éditeur, contrôles avant le code de confirmation, journalisée sans prix ni marge.'$c$;
END $fonction$;
