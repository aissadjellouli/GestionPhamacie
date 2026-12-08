-- =====================================================================
-- Service matériel, lot 4 (suite) : droit « voit les prix d'achat et marges » par compte éditeur (« go 107 » du titulaire, 2026-12-08 ;
-- décision : « Oui, case par compte »). Prérequis : 102 à 106.
--   * colonne compte_distant.voit_prix_achat (vraie par défaut : les comptes existants gardent le droit) ;
--   * sans le droit, les écrans ne reçoivent plus le prix d'achat, la marge (type et valeur) ni le total d'achat (catalogue, formules,
--     commandes, lignes de commande) ; le prix de vente reste visible ;
--   * sans le droit : création d'un article refusée (« prix_droit ») ; modification d'un article : prix d'achat et marge gardés tels quels ;
--     marge d'une ligne de commande : refusée si elle est saisie (« prix_droit ») ;
--   * le droit d'un compte éditeur se change à l'écran « Comptes », par un éditeur qui a lui-même le droit, avec un code de confirmation ;
--     jamais le dernier compte éditeur actif qui l'a.
-- Méthode : les fonctions d'origine (scripts 102 à 104) sont RENOMMÉES cloud_materiel_brut_* (plus accordées aux écrans) et remplacées par
-- des fonctions de même nom et de même signature qui les appellent et masquent. Idempotent. Retour : retour/107_materiel_droit_prix_achat_retour.sql.
-- =====================================================================
SET client_encoding = 'UTF8';

ALTER TABLE compte_distant ADD COLUMN IF NOT EXISTS voit_prix_achat boolean NOT NULL DEFAULT true;
COMMENT ON COLUMN compte_distant.voit_prix_achat IS 'Script 107 : le compte éditeur voit les prix d''achat et les marges du service matériel (vrai par défaut).';

-- Droit du compte (interne) : un éditeur actif qui a la case
CREATE OR REPLACE FUNCTION cloud_materiel_voit_prix(p_compte uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
    SELECT coalesce((SELECT c.voit_prix_achat FROM compte_distant c WHERE c.id = p_compte AND c.role = 'editeur' AND c.actif), false)
$$;

DO $renommer$
BEGIN
    IF to_regprocedure('cloud_materiel_brut_articles(text, text, text, bigint, text, int, int)') IS NULL THEN
        ALTER FUNCTION cloud_ecran_materiel_articles(text, text, text, bigint, text, int, int) RENAME TO cloud_materiel_brut_articles;
    END IF;
    IF to_regprocedure('cloud_materiel_brut_formules(text, text, int, int)') IS NULL THEN
        ALTER FUNCTION cloud_ecran_materiel_formules(text, text, int, int) RENAME TO cloud_materiel_brut_formules;
    END IF;
    IF to_regprocedure('cloud_materiel_brut_commandes(text, text, text, text, int, int)') IS NULL THEN
        ALTER FUNCTION cloud_ecran_matcommande_liste(text, text, text, text, int, int) RENAME TO cloud_materiel_brut_commandes;
    END IF;
    IF to_regprocedure('cloud_materiel_brut_commande_fiche(text, bigint)') IS NULL THEN
        ALTER FUNCTION cloud_ecran_matcommande_fiche(text, bigint) RENAME TO cloud_materiel_brut_commande_fiche;
    END IF;
    IF to_regprocedure('cloud_materiel_brut_commande_lignes(text, bigint)') IS NULL THEN
        ALTER FUNCTION cloud_ecran_matcommande_lignes(text, bigint) RENAME TO cloud_materiel_brut_commande_lignes;
    END IF;
    IF to_regprocedure('cloud_materiel_brut_article_enregistrer(text, bigint, text, text, text, bigint, numeric, text, numeric, integer, date, boolean, text)') IS NULL THEN
        ALTER FUNCTION cloud_ecran_materiel_article_enregistrer(text, bigint, text, text, text, bigint, numeric, text, numeric, integer, date, boolean, text) RENAME TO cloud_materiel_brut_article_enregistrer;
    END IF;
    IF to_regprocedure('cloud_materiel_brut_commande_ligne(text, bigint, bigint, integer, text, numeric, text)') IS NULL THEN
        ALTER FUNCTION cloud_ecran_matcommande_ligne(text, bigint, bigint, integer, text, numeric, text) RENAME TO cloud_materiel_brut_commande_ligne;
    END IF;
END $renommer$;

-- Lecture : cloud_ecran_materiel_articles (prix d'achat, marges et total d'achat masqués sans le droit)
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_articles(p_empreinte_jeton text, p_texte text, p_type text, p_fournisseur bigint, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, type_materiel text, marque text, modele text, fournisseur_id bigint, fournisseur text, prix_achat numeric, marge_type text, marge_valeur numeric, prix_vente numeric, garantie_mois integer, essaye_le date, actif boolean)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_voit boolean;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    v_voit := cloud_materiel_voit_prix(v.compte_id);
    RETURN QUERY SELECT b.total, b.id, b.type_materiel, b.marque, b.modele, b.fournisseur_id, b.fournisseur, CASE WHEN v_voit THEN b.prix_achat END, CASE WHEN v_voit THEN b.marge_type END, CASE WHEN v_voit THEN b.marge_valeur END, b.prix_vente, b.garantie_mois, b.essaye_le, b.actif
        FROM cloud_materiel_brut_articles(p_empreinte_jeton, p_texte, p_type, p_fournisseur, p_etat, p_page, p_taille) b;
END $$;

-- Lecture : cloud_ecran_materiel_formules (prix d'achat, marges et total d'achat masqués sans le droit)
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_formules(p_empreinte_jeton text, p_type text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, type_formule text, libelle text, active boolean, nb_articles bigint, prix_achat_total numeric, prix_vente_total numeric)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_voit boolean;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    v_voit := cloud_materiel_voit_prix(v.compte_id);
    RETURN QUERY SELECT b.total, b.id, b.type_formule, b.libelle, b.active, b.nb_articles, CASE WHEN v_voit THEN b.prix_achat_total END, b.prix_vente_total
        FROM cloud_materiel_brut_formules(p_empreinte_jeton, p_type, p_page, p_taille) b;
END $$;

-- Lecture : cloud_ecran_matcommande_liste (prix d'achat, marges et total d'achat masqués sans le droit)
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_liste(p_empreinte_jeton text, p_texte text, p_etape text, p_mode text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id bigint, numero text, officine text, mode_vente text, etape text, valide_jusqu_au date, nb_lignes bigint, total_achat numeric, total_vente numeric, cree_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_voit boolean;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    v_voit := cloud_materiel_voit_prix(v.compte_id);
    RETURN QUERY SELECT b.total, b.id, b.numero, b.officine, b.mode_vente, b.etape, b.valide_jusqu_au, b.nb_lignes, CASE WHEN v_voit THEN b.total_achat END, b.total_vente, b.cree_le
        FROM cloud_materiel_brut_commandes(p_empreinte_jeton, p_texte, p_etape, p_mode, p_page, p_taille) b;
END $$;

-- Lecture : cloud_ecran_matcommande_fiche (prix d'achat, marges et total d'achat masqués sans le droit)
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_fiche(p_empreinte_jeton text, p_commande bigint)
RETURNS TABLE (id bigint, numero text, officine text, mode_vente text, valide_jusqu_au date, etape text, envoye_le date, accepte_le date, paye_le date, reglement_mode text, commande_le date, livre_le date, installe_le date, monteur text, installation_prevue_le date, annule_le timestamptz, annule_motif text, nb_lignes bigint, total_achat numeric, total_vente numeric, cree_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_voit boolean;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    v_voit := cloud_materiel_voit_prix(v.compte_id);
    RETURN QUERY SELECT b.id, b.numero, b.officine, b.mode_vente, b.valide_jusqu_au, b.etape, b.envoye_le, b.accepte_le, b.paye_le, b.reglement_mode, b.commande_le, b.livre_le, b.installe_le, b.monteur, b.installation_prevue_le, b.annule_le, b.annule_motif, b.nb_lignes, CASE WHEN v_voit THEN b.total_achat END, b.total_vente, b.cree_le
        FROM cloud_materiel_brut_commande_fiche(p_empreinte_jeton, p_commande) b;
END $$;

-- Lecture : cloud_ecran_matcommande_lignes (prix d'achat, marges et total d'achat masqués sans le droit)
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_lignes(p_empreinte_jeton text, p_commande bigint)
RETURNS TABLE (article_id bigint, designation text, fournisseur text, quantite integer, prix_achat numeric, marge_type text, marge_valeur numeric, prix_vente numeric, total_vente numeric, garantie_mois integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_voit boolean;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    v_voit := cloud_materiel_voit_prix(v.compte_id);
    RETURN QUERY SELECT b.article_id, b.designation, b.fournisseur, b.quantite, CASE WHEN v_voit THEN b.prix_achat END, CASE WHEN v_voit THEN b.marge_type END, CASE WHEN v_voit THEN b.marge_valeur END, b.prix_vente, b.total_vente, b.garantie_mois
        FROM cloud_materiel_brut_commande_lignes(p_empreinte_jeton, p_commande) b;
END $$;
-- Écriture : article du catalogue. Sans le droit : création refusée, modification sans toucher au prix d'achat ni à la marge.
CREATE OR REPLACE FUNCTION cloud_ecran_materiel_article_enregistrer(p_empreinte_jeton text, p_article bigint, p_type text, p_marque text, p_modele text,
    p_fournisseur bigint, p_prix_achat numeric, p_marge_type text, p_marge_valeur numeric, p_garantie_mois integer, p_essaye_le date, p_actif boolean,
    p_empreinte_code text)
RETURNS TABLE (statut text, article bigint)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; a record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF cloud_materiel_voit_prix(v.compte_id) THEN
        RETURN QUERY SELECT * FROM cloud_materiel_brut_article_enregistrer(p_empreinte_jeton, p_article, p_type, p_marque, p_modele, p_fournisseur, p_prix_achat,
            p_marge_type, p_marge_valeur, p_garantie_mois, p_essaye_le, p_actif, p_empreinte_code);
        RETURN;
    END IF;
    IF p_article IS NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_catalogue', 'refus', 'article:prix_droit');
        RETURN QUERY SELECT 'prix_droit'::text, NULL::bigint; RETURN;
    END IF;
    SELECT x.prix_achat, x.marge_type, x.marge_valeur INTO a FROM materiel_article x WHERE x.id = p_article;
    RETURN QUERY SELECT * FROM cloud_materiel_brut_article_enregistrer(p_empreinte_jeton, p_article, p_type, p_marque, p_modele, p_fournisseur, a.prix_achat,
        a.marge_type, a.marge_valeur, p_garantie_mois, p_essaye_le, p_actif, p_empreinte_code);
END $$;

-- Écriture : ligne d'un devis. Sans le droit : marge saisie refusée (laissée vide : celle de l'article, ou celle de la ligne gardée).
CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_ligne(p_empreinte_jeton text, p_commande bigint, p_article bigint, p_quantite integer,
    p_marge_type text, p_marge_valeur numeric, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF (p_marge_type IS NOT NULL OR p_marge_valeur IS NOT NULL) AND NOT cloud_materiel_voit_prix(v.compte_id) THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'materiel_commande', 'refus', 'ligne:prix_droit');
        RETURN QUERY SELECT 'prix_droit'::text; RETURN;
    END IF;
    RETURN QUERY SELECT * FROM cloud_materiel_brut_commande_ligne(p_empreinte_jeton, p_commande, p_article, p_quantite, p_marge_type, p_marge_valeur,
        p_empreinte_code);
END $$;

-- L'éditeur connecté voit-il les prix d'achat ? (affichage des colonnes et des champs)
CREATE OR REPLACE FUNCTION cloud_ecran_prixachat_voit(p_empreinte_jeton text) RETURNS boolean
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN cloud_materiel_voit_prix(v.compte_id);
END $$;

-- Droit d'un compte (écran « Comptes ») : rôle et case
CREATE OR REPLACE FUNCTION cloud_ecran_prixachat_lire(p_empreinte_jeton text, p_compte uuid)
RETURNS TABLE (role text, voit_prix_achat boolean)
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    RETURN QUERY SELECT c.role, c.voit_prix_achat FROM compte_distant c WHERE c.id = p_compte;
END $$;

-- Changer le droit d'un compte éditeur. Statuts : ok, inconnu, role (pas un éditeur), droit (l'auteur n'a pas lui-même le droit),
-- dernier (aucun autre éditeur actif ne l'aurait), statuts du code.
CREATE OR REPLACE FUNCTION cloud_ecran_prixachat_regler(p_empreinte_jeton text, p_compte uuid, p_voit boolean, p_empreinte_code text)
RETURNS TABLE (statut text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_variable
DECLARE v record; c record; r text;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    SELECT x.id, x.role, x.actif, x.voit_prix_achat INTO c FROM compte_distant x WHERE x.id = p_compte FOR UPDATE;
    PERFORM 1 FROM compte_distant x WHERE x.role = 'editeur' FOR UPDATE;
    r := CASE WHEN c.id IS NULL THEN 'inconnu'
              WHEN c.role <> 'editeur' THEN 'role'
              WHEN NOT cloud_materiel_voit_prix(v.compte_id) THEN 'droit'
              WHEN NOT coalesce(p_voit, false) AND NOT EXISTS (SELECT 1 FROM compte_distant x WHERE x.role = 'editeur' AND x.actif AND x.voit_prix_achat
                                                              AND x.id <> p_compte) THEN 'dernier' END;
    IF r IS NULL THEN
        r := nullif(cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code), 'ok');
    END IF;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'compte_droit_prix', 'refus', 'compte:' || r);
        RETURN QUERY SELECT r; RETURN;
    END IF;
    UPDATE compte_distant x SET voit_prix_achat = coalesce(p_voit, false) WHERE x.id = p_compte;
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'compte_droit_prix', 'ok',
        'compte:' || p_compte || CASE WHEN coalesce(p_voit, false) THEN ':donne' ELSE ':retire' END);
    RETURN QUERY SELECT 'ok'::text;
END $$;

-- Droits : les fonctions d'origine et la fonction interne à personne ; les nouvelles fonctions aux écrans seulement
DO $droits$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
             AND (p.proname LIKE 'cloud\_materiel\_brut\_%' OR p.proname = 'cloud_materiel_voit_prix') LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM pharma_cloud_ecrans', f);
    END LOOP;
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
             AND (p.proname LIKE 'cloud\_ecran\_prixachat\_%' OR p.proname IN ('cloud_ecran_materiel_articles', 'cloud_ecran_materiel_formules',
                  'cloud_ecran_matcommande_liste', 'cloud_ecran_matcommande_fiche', 'cloud_ecran_matcommande_lignes',
                  'cloud_ecran_materiel_article_enregistrer', 'cloud_ecran_matcommande_ligne')) LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);
    END LOOP;
END $droits$;
COMMENT ON FUNCTION cloud_ecran_prixachat_regler(text, uuid, boolean, text) IS
    'Service matériel (script 107) : donne ou retire à un compte éditeur le droit de voir les prix d''achat et marges ; éditeur qui a le droit, code de confirmation, jamais le dernier.';
