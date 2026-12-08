-- =====================================================================
-- Retour du 106 -- service matériel, lot 4 : interventions et compte « technicien ». Les fonctions et les tables disparaissent (DONNÉES
-- PERDUES : interventions, rapports, historique) ; le rôle « technicien » est retiré des comptes. REFUSÉ s'il reste un compte technicien
-- (le désactiver ne suffit pas : le supprimer d'abord, à la console). Création de compte (039) et liste filtrée des comptes (089) remises
-- dans leur version d'avant. Parc installé (105) intact. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DO $garde$
BEGIN
    IF EXISTS (SELECT 1 FROM compte_distant WHERE role = 'technicien') THEN
        RAISE EXCEPTION 'Retour du 106 refusé : il reste un compte technicien. Rien n''a été modifié.';
    END IF;
END $garde$;
DO $retour$
DECLARE f regprocedure;
BEGIN
    FOR f IN SELECT p.oid::regprocedure FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace
             AND (p.proname LIKE 'cloud\_ecran\_matinter\_%' OR p.proname LIKE 'cloud\_ecran\_techinter\_%'
                  OR p.proname IN ('cloud_ecran_technicien', 'cloud_materiel_intervention_suivre', 'cloud_materiel_parc_libelle',
                                   'cloud_materiel_rapport_refus', 'cloud_materiel_rapport_ecrire')) LOOP
        EXECUTE format('DROP FUNCTION %s', f);
    END LOOP;
END $retour$;
DROP TABLE IF EXISTS materiel_intervention_suivi;
DROP TABLE IF EXISTS materiel_intervention;
DO $role$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'compte_distant'::regclass AND conname = 'ck_compte_distant_role') THEN
        ALTER TABLE compte_distant DROP CONSTRAINT ck_compte_distant_role;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'compte_distant'::regclass AND conname = 'compte_distant_role_check') THEN
        ALTER TABLE compte_distant ADD CONSTRAINT compte_distant_role_check CHECK (role IN ('editeur', 'titulaire'));
    END IF;
END $role$;

-- Versions d'avant le 106 (scripts 039 et 089), recopiées telles quelles
CREATE OR REPLACE FUNCTION cloud_ecran_compte_creer(p_empreinte_jeton text, p_empreinte_code text, p_identifiant text, p_nom text,
                                                    p_role text, p_telephone text, p_email text, p_empreinte_mdp text)
RETURNS TABLE (statut text, compte uuid)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
DECLARE v record; r text; v_id uuid;
        v_ident text := lower(btrim(coalesce(p_identifiant, '')));
        v_nom text := btrim(coalesce(p_nom, ''));
        v_tel text := nullif(replace(btrim(coalesce(p_telephone, '')), ' ', ''), '');
        v_email text := nullif(btrim(coalesce(p_email, '')), '');
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    IF p_empreinte_mdp IS NULL OR p_empreinte_mdp !~ '^\$2[aby]\$1[2-9]\$[./A-Za-z0-9]{53}$' THEN
        RAISE EXCEPTION 'empreinte BCrypt invalide (coût 12 au moins)' USING ERRCODE = '22023';
    END IF;
    r := CASE WHEN v_ident !~ '^[a-z0-9][a-z0-9._-]{2,59}$' THEN 'identifiant'
              WHEN EXISTS (SELECT 1 FROM compte_distant x WHERE x.identifiant = v_ident) THEN 'existe'
              WHEN length(v_nom) NOT BETWEEN 1 AND 120 THEN 'nom'
              WHEN p_role IS NULL OR p_role NOT IN ('editeur', 'titulaire') THEN 'role'
              WHEN v_tel IS NULL AND v_email IS NULL THEN 'contact'
              WHEN v_email IS NOT NULL AND (length(v_email) > 254 OR v_email !~ '^[^@[:space:]]+@[^@[:space:]]+\.[^@[:space:]]+$') THEN 'email'
              WHEN v_tel IS NOT NULL AND v_tel !~ '^\+?[0-9]{8,15}$' THEN 'telephone' END;
    IF r IS NOT NULL THEN
        PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'compte_cree', 'refus', r);
        RETURN QUERY SELECT r, NULL::uuid; RETURN;
    END IF;
    r := cloud_ecran_controler_code(v.session_id, 'action', p_empreinte_code);
    IF r <> 'ok' THEN
        PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'compte_cree', 'refus', r, NULL);
        RETURN QUERY SELECT r, NULL::uuid; RETURN;
    END IF;
    BEGIN
        INSERT INTO compte_distant (identifiant, nom, role, empreinte_mot_de_passe, telephone, email, cree_par)
        VALUES (v_ident, v_nom, p_role, p_empreinte_mdp, v_tel, v_email, 'écran : éditeur n° ' || left(v.compte_id::text, 8))
        RETURNING id INTO v_id;
    EXCEPTION WHEN unique_violation THEN
        -- Créé entre le contrôle et l'insertion (deux éditeurs en même temps) : le code est consommé, rien n'est créé
        RETURN QUERY SELECT 'existe'::text, NULL::uuid; RETURN;
    END;
    PERFORM cloud_ecran_journaliser(v_id, NULL, NULL, 'compte_cree', 'ok', 'editeur:' || p_role);
    PERFORM cloud_ecran_noter_action(v.compte_id, v.session_id, NULL, 'compte_cree', 'ok', 'compte:' || left(v_id::text, 8),
        'compte ' || p_role || ' n° ' || left(v_id::text, 8) || ' créé depuis l''écran (mot de passe provisoire, à changer à la première connexion)');
    RETURN QUERY SELECT 'ok'::text, v_id;
END $$;

CREATE OR REPLACE FUNCTION cloud_ecran_comptes_liste_filtre(p_empreinte_jeton text, p_texte text, p_role text, p_etat text, p_page int, p_taille int)
RETURNS TABLE (total bigint, id uuid, identifiant text, role text, actif boolean, email_masque text, telephone_masque text,
               derniere_connexion_le timestamptz, mot_de_passe_etat text, provisoire_expire_le timestamptz)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $$
#variable_conflict use_column
DECLARE v record; v_taille int := least(greatest(coalesce(p_taille, 20), 10), 100); v_page int := least(greatest(coalesce(p_page, 1), 1), 10000);
        v_motif text := cloud_ecran_motif_contient(p_texte);
        v_role text := CASE WHEN p_role IN ('titulaire', 'editeur') THEN p_role END;
        v_etat text := CASE WHEN p_etat IN ('actif', 'inactif', 'provisoire', 'provisoire_expire') THEN p_etat END;
BEGIN
    SELECT * INTO v FROM cloud_ecran_editeur(p_empreinte_jeton);
    PERFORM cloud_ecran_journaliser(v.compte_id, v.session_id, NULL, 'liste_comptes', 'ok', NULL);
    RETURN QUERY
        WITH c AS (
            SELECT x.*, CASE WHEN NOT x.mot_de_passe_provisoire THEN NULL
                             WHEN cloud_compte_provisoire_echeance(x.mot_de_passe_change_le, x.cree_le) < now() THEN 'provisoire_expire'
                             ELSE 'provisoire' END AS etat_mdp
            FROM compte_distant x
            WHERE (v_motif IS NULL OR x.identifiant ILIKE v_motif ESCAPE '\' OR x.nom ILIKE v_motif ESCAPE '\')
              AND (v_role IS NULL OR x.role = v_role))
        SELECT count(*) OVER (), c.id, c.identifiant, c.role, c.actif,
               CASE WHEN c.email IS NOT NULL THEN left(c.email, 1) || '***' || substr(c.email, strpos(c.email, '@')) END,
               CASE WHEN c.telephone IS NOT NULL THEN '***' || right(c.telephone, 2) END,
               c.derniere_connexion_le, c.etat_mdp,
               CASE WHEN c.mot_de_passe_provisoire THEN cloud_compte_provisoire_echeance(c.mot_de_passe_change_le, c.cree_le) END
        FROM c
        WHERE v_etat IS NULL
           OR (v_etat = 'actif' AND c.actif AND c.etat_mdp IS NULL)
           OR (v_etat = 'inactif' AND NOT c.actif)
           OR (v_etat = c.etat_mdp)
        ORDER BY c.role, c.identifiant OFFSET (v_page - 1) * v_taille LIMIT v_taille;
END $$;
REVOKE ALL ON FUNCTION cloud_ecran_compte_creer(text, text, text, text, text, text, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_compte_creer(text, text, text, text, text, text, text, text) TO pharma_cloud_ecrans;
REVOKE ALL ON FUNCTION cloud_ecran_comptes_liste_filtre(text, text, text, text, int, int) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cloud_ecran_comptes_liste_filtre(text, text, text, text, int, int) TO pharma_cloud_ecrans;
COMMENT ON FUNCTION cloud_ecran_compte_creer(text, text, text, text, text, text, text, text) IS 'Compte distant (éditeur ou titulaire) créé par l''éditeur depuis l''écran « Comptes » (mot de passe provisoire, code de confirmation), script 039.';
